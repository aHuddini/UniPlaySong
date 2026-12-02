using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using UniPlaySong.Common;
using UniPlaySong.Services.Spotify;

namespace UniPlaySong.Services
{
    // Publishes live now-playing data (title, artist, album-art path) onto UniPlaySongSettings so theme devs can
    // bind it via {PluginSettings}. A thin coordination layer (like SpotifyControlService): observes existing
    // now-playing events, resolves the active source, writes the art file, and sets the three settings properties.
    // Owns nothing else.
    public class NowPlayingPublisher : IDisposable
    {
        private readonly SongMetadataService _metadata;
        private readonly SpotifyControlService _spotify;
        private readonly ISpotifyClient _spotifyClient;
        private readonly NowPlayingArtWriter _artWriter;
        private readonly Func<UniPlaySongSettings> _getSettings;
        private readonly Func<string, string> _getGameCoverArtPath;
        private readonly Func<string, string> _getGameName;   // a track's file path to its game's name, for the recent tracks
        private readonly RecentTrackArtCache _recentArt;        // the recent tracks' thumbnails, kept across restarts
        private readonly FileLogger _fileLogger;
        private readonly object _publishLock = new object();
        private bool _disposed;

        // The UPS art step (TagLib + hashing + a file write) runs here, never on the UI thread Refresh is
        // called from. Injected so tests can run it inline.
        private readonly Action<Action> _runInBackground;

        // Where the settings object is changed: the UI thread, via BeginInvoke (inline when already on it).
        // Injected so tests can prove nothing is published from anywhere else.
        private readonly Action<Action> _runOnUi;

        // Bumped by every Refresh. A background art step publishes only if it is still the latest, so a
        // slow read for the previous song can never overwrite the current one.
        private int _publishGeneration;

        // The art resolved for the last UPS song, reused while the same song is refreshed again: the
        // metadata service reports every song twice (filename, then tags), and pause/resume refresh too.
        private readonly object _artLock = new object();
        private string _lastArtSongPath;
        private string _lastArtPath;
        private bool _lastArtIsCover;

        // "Track just changed" pulse: remember the last published identity so a re-publish of the
        // same track (Spotify re-publishes every couple seconds) does NOT re-fire, and a one-shot
        // UI-thread timer that flips IsMusicChanged back to false shortly after each real change.
        private string _lastPublishedKey;
        // Spotify-track dedup key (title\nartist\nalbum). Separate from _lastPublishedKey, which
        // Publish() overwrites in its own format for the IsMusicChanged pulse.
        private string _lastSpotifyTrackKey;
        private DispatcherTimer _musicChangedResetTimer;
        // Short by design: only the true→false edge matters (a theme runs its own visible-duration
        // timer). Long enough that the true state is observed, short enough to re-arm quickly.
        private static readonly TimeSpan MusicChangedPulse = TimeSpan.FromMilliseconds(750);

        // getGameCoverArtPath: takes the playing track's file path (null for Spotify) and returns a
        // game cover-art file path (or null/""), used as a fallback when the track has no embedded art or Spotify
        // exposes no album art. The resolver prefers the game that OWNS the track (parsed from its ...\Games\{GameId}\
        // path — so pool/radio songs get THEIR game's cover), then the selected game. Resolved at the composition
        // root (where the Playnite API lives) so the publisher stays decoupled. Optional — null disables the fallback
        // (♪ placeholder shows).
        public NowPlayingPublisher(
            SongMetadataService metadata,
            SpotifyControlService spotify,
            ISpotifyClient spotifyClient,
            NowPlayingArtWriter artWriter,
            Func<UniPlaySongSettings> getSettings,
            FileLogger fileLogger,
            Func<string, string> getGameCoverArtPath = null,
            Action<Action> runInBackground = null,
            Action<Action> runOnUi = null,
            Func<string, string> getGameName = null,
            RecentTrackArtCache recentArt = null)
        {
            _getGameName = getGameName;
            _recentArt = recentArt;
            _runInBackground = runInBackground ?? (work => Task.Run(work));
            _runOnUi = runOnUi ?? OnUi;
            _metadata = metadata;
            _spotify = spotify;
            _spotifyClient = spotifyClient;
            _artWriter = artWriter;
            _getSettings = getSettings;
            _getGameCoverArtPath = getGameCoverArtPath;
            _fileLogger = fileLogger;

            if (_metadata != null) _metadata.OnSongInfoChanged += OnUpsSongInfoChanged;
            if (_spotify != null) _spotify.NowPlayingChanged += Refresh;
        }

        private void OnUpsSongInfoChanged(SongInfo info) => Refresh();

        // A settings save swapped the settings object: the new one has none of the live values. Forget what was sent, so
        // the same track and art go out again, into it.
        public void Republish()
        {
            if (_disposed) return;
            lock (_publishLock) _lastSpotifyTrackKey = null;
            _runOnUi(() => _colourArt = null);
            Refresh();
        }

        // Recompute the active source and publish title/artist/art onto the settings object.
        // Idempotent; safe to call from any thread (events arrive on UI thread + threadpool).
        public void Refresh()
        {
            if (_disposed) return;
            lock (_publishLock)
            {
                if (_disposed) return;
                var s = _getSettings?.Invoke();
                if (s == null) return;

                try
                {
                    // Any UPS art step still in flight belongs to an older state now.
                    Interlocked.Increment(ref _publishGeneration);

                    if (_spotify != null && _spotify.IsSpotifyTheSource)
                    {
                        // Fetch Spotify metadata OFF the UI thread (worker); publish when it lands.
                        // Two chained requests: now-playing then album art. The final callback
                        // re-acquires the publish lock (Refresh's lock was released on return).
                        _spotifyClient?.RequestNowPlaying(np =>
                        {
                            if (_disposed) return;
                            // Dedupe BEFORE the album-art fetch (a COM stream copy per call). Own
                            // field — Publish() overwrites _lastPublishedKey in a different format.
                            {
                                var t = np.IsEmpty ? string.Empty : (np.Title ?? string.Empty);
                                var a = np.IsEmpty ? string.Empty : (np.Artist ?? string.Empty);
                                var al = np.IsEmpty ? string.Empty : (np.Album ?? string.Empty);
                                if (t + "\n" + a + "\n" + al == _lastSpotifyTrackKey) return;
                            }
                            _spotifyClient?.RequestAlbumArt(artBytes =>
                            {
                                if (_disposed) return;
                                // Only publish if Spotify is still the active source (state may
                                // have changed while the async fetch was in flight).
                                if (_spotify == null || !_spotify.IsSpotifyTheSource) return;

                                var title = np.IsEmpty ? string.Empty : (np.Title ?? string.Empty);
                                var artist = np.IsEmpty ? string.Empty : (np.Artist ?? string.Empty);
                                var album = np.IsEmpty ? string.Empty : (np.Album ?? string.Empty);
                                var genre = np.IsEmpty ? string.Empty : (np.Genre ?? string.Empty);
                                var duration = (np.IsEmpty || np.Duration <= TimeSpan.Zero)
                                    ? string.Empty
                                    : DeskMediaControl.SongTitleCleaner.FormatDuration(np.Duration);

                                // Same track since last publish => skip the PNG write + republish. The lock
                                // covers only this check-and-set; nothing inside it calls out of the class.
                                var key = title + "\n" + artist + "\n" + album;
                                lock (_publishLock)
                                {
                                    if (key == _lastSpotifyTrackKey) return;
                                    _lastSpotifyTrackKey = key;
                                }

                                var artPath = _artWriter?.WriteBytes(artBytes) ?? string.Empty;
                                bool noArt = string.IsNullOrEmpty(artPath);
                                if (noArt)
                                {
                                    // No Spotify album art — fall back to the selected game's cover
                                    // so the now-playing slot isn't empty (same fallback as game music).
                                    // Null path: a Spotify track has no owning-game folder.
                                    var cover = TryGetGameCoverPath(null);
                                    if (!string.IsNullOrEmpty(cover))
                                    {
                                        _artWriter?.Clear(); // point at the cover directly
                                        artPath = cover;
                                    }
                                }
                                // no art of Spotify's own: Spotify's colours, not the stand-in cover's
                                Publish(title, artist, artPath, album, genre, duration, colourFrom: noArt ? SpotifyColours : null);
                                var thumb = RecentTracks.Thumb(artBytes);   // decoded here, off the UI thread
                                _runOnUi(() =>
                                {
                                    if (!_disposed) RecentTracks.Spotify.Add(title, artist, album, key, thumb);
                                });
                                _artWriter?.Sweep();
                            });
                        });
                        return; // publish happens in the async callbacks above
                    }

                    // Not the Spotify path: clear the Spotify dedup key so the next Spotify
                    // activation always publishes fresh.
                    _lastSpotifyTrackKey = null;

                    // Spotify is the radio but its app isn't up (not yet opened, or quit mid-session): say so. UPS's own
                    // song is suppressed and stale, and a blank title would hide what Play now does.
                    if (s.SpotifyRadioMode && _spotify?.IsRadioYielded != true)
                    {
                        _artWriter?.Clear();
                        bool starting = Common.SpotifyLauncher.IsSpotifyRunning();
                        Publish(starting ? Constants.SpotifyStartingTitle : Constants.SpotifyClosedTitle,
                            starting ? string.Empty : Constants.SpotifyClosedHint, string.Empty);
                        return;
                    }

                    var song = _metadata?.CurrentSongInfo;
                    if (song != null && !song.IsEmpty)
                    {
                        // Title and art publish together once the art is resolved, so a theme never shows
                        // the new title over the old picture.
                        int generation = Volatile.Read(ref _publishGeneration);
                        _runInBackground(() => PublishUpsSong(song, generation));
                        return;
                    }

                    // Nothing is the active music.
                    _artWriter?.Clear();
                    Publish(string.Empty, string.Empty, string.Empty);
                }
                catch (Exception ex)
                {
                    _fileLogger?.Debug($"[NowPlaying] Refresh failed: {ex.Message}");
                }
            }
        }

        // Background half of a UPS refresh: resolve the art, then publish title + art unless a newer Refresh
        // has happened meanwhile.
        private void PublishUpsSong(SongInfo song, int generation)
        {
            try
            {
                if (_disposed || generation != Volatile.Read(ref _publishGeneration)) return;

                var artPath = ResolveUpsArt(song.FilePath);

                // Expose UPS song duration too (like Spotify) when the track carries it. The generation is
                // checked again on the UI thread, right before the values are applied.
                var upsDuration = song.HasDuration ? song.DurationText : string.Empty;
                Publish(song.Title ?? string.Empty, song.Artist ?? string.Empty, artPath,
                    duration: upsDuration, generation: generation);

                // Game music's recent tracks: the game's name as the album, the cover thumbnail made here, off the UI thread
                var game = _getGameName?.Invoke(song.FilePath) ?? string.Empty;
                var thumb = RecentTracks.Thumb(artPath);

                // Kept for the list after a restart: a game song's picture, and other music's own embedded art only -
                // its fallback is the selected game's cover, which is not its own
                bool embedded = !string.IsNullOrEmpty(artPath) && _artWriter != null
                    && artPath.StartsWith(_artWriter.ArtDirectory, StringComparison.OrdinalIgnoreCase);
                if (thumb != null && (embedded || RecentTrackArtCache.IsGameSong(song.FilePath)))
                    _recentArt?.Save(song.FilePath, thumb);

                _runOnUi(() =>
                {
                    if (_disposed || generation != Volatile.Read(ref _publishGeneration)) return;
                    RecentTracks.Games.Add(song.Title, song.Artist, game, song.FilePath, thumb);
                    if (_recentArt == null) return;
                    var inList = RecentTracks.Games.Items.Select(t => t.Key).ToList();
                    _runInBackground(() => _recentArt.Prune(inList));
                });

                _artWriter?.Sweep();
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"[NowPlaying] UPS publish failed: {ex.Message}");
            }
        }

        // The track's embedded picture, else a game cover: the track's OWNING game (parsed from its
        // Games\{GameId}\ path — right cover for pool/radio songs, and works when CurrentGame is null),
        // else the selected game. Held under _artLock for the whole resolve, so the two refreshes the
        // metadata service raises per song read the tags once: the second waits and reuses the first.
        private string ResolveUpsArt(string songPath)
        {
            lock (_artLock)
            {
                if (string.Equals(songPath, _lastArtSongPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (_lastArtIsCover)
                    {
                        if (File.Exists(_lastArtPath))
                        {
                            _artWriter?.Clear();
                            return _lastArtPath;
                        }
                    }
                    else if (string.IsNullOrEmpty(_lastArtPath))
                    {
                        return string.Empty; // known to have no art
                    }
                    else
                    {
                        var reused = _artWriter?.Reuse(_lastArtPath) ?? string.Empty;
                        if (!string.IsNullOrEmpty(reused)) return reused;
                    }
                }

                var artPath = _artWriter?.WriteFromAudioFile(songPath) ?? string.Empty;
                bool isCover = false;
                if (string.IsNullOrEmpty(artPath))
                {
                    var cover = TryGetGameCoverPath(songPath);
                    _fileLogger?.Debug($"[NowPlaying] UPS art: embedded=none, file='{songPath}', coverFallback='{cover}'");
                    if (!string.IsNullOrEmpty(cover))
                    {
                        _artWriter?.Clear(); // no written art for this track; we point at the cover directly
                        artPath = cover;
                        isCover = true;
                    }
                    else
                    {
                        _fileLogger?.Debug("[NowPlaying] UPS art: FINAL empty (no embedded art AND no game cover resolved)");
                    }
                }
                else
                {
                    _fileLogger?.Debug($"[NowPlaying] UPS art: embedded='{artPath}'");
                }

                _lastArtSongPath = songPath;
                _lastArtPath = artPath;
                _lastArtIsCover = isCover;
                return artPath;
            }
        }

        // Resolve a game cover for the given track path (null for Spotify) via the injected resolver.
        // Returns "" when no resolver, no game/cover, or the file is missing. Fail-safe (never throws).
        private string TryGetGameCoverPath(string songFilePath)
        {
            if (_getGameCoverArtPath == null) return string.Empty;
            try
            {
                var path = _getGameCoverArtPath(songFilePath);
                return (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path)) ? path : string.Empty;
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"[NowPlaying] game-cover fallback failed: {ex.Message}");
                return string.Empty;
            }
        }

        // album/genre are Spotify-only; duration is populated for both Spotify AND UPS game music.
        // The nothing-playing call site omits them (default ""), clearing any stale prior values.
        //
        // The ONLY place the settings object is changed, and it always runs on the UI thread, asynchronously:
        // setting a property raises PropertyChanged into UPS's own handlers, one of which reads Playnite's
        // MainView.SelectedGames - a synchronous Dispatcher.Invoke. Raised from a worker that holds a lock the
        // UI thread is waiting on, that is a deadlock that freezes Playnite.
        // Never call this under a lock expecting it to have run on return.
        //
        // generation: a UPS art result carries the Refresh generation it was started for, and is dropped here
        // if a newer Refresh has happened since.
        private void Publish(string title, string artist, string artPath,
            string album = "", string genre = "", string duration = "", int? generation = null, string colourFrom = null)
        {
            _runOnUi(() =>
            {
                if (_disposed) return;
                if (generation.HasValue && generation.Value != Volatile.Read(ref _publishGeneration)) return;
                var s = _getSettings?.Invoke();
                if (s == null) return;
                Apply(s, title, artist, artPath, album, genre, duration);
                PublishArtColours(colourFrom ?? artPath);
            });
        }

        // The art's two colours, worked out off the UI thread (a file decode) when the art changes. UI thread only, so
        // _colourArt needs no lock; a result for art that has since changed is dropped. SpotifyColours in place of a path:
        // Spotify's own dark and green.
        private const string SpotifyColours = "\0spotify";
        private string _colourArt;
        private void PublishArtColours(string artPath)
        {
            if (artPath == _colourArt) return;
            _colourArt = artPath;
            _runInBackground(() =>
            {
                Color a = Colors.Black, b = Colors.Black;
                if (artPath == SpotifyColours) { a = Color.FromRgb(0x12, 0x12, 0x12); b = Color.FromRgb(0x1D, 0xB9, 0x54); }
                else if (!string.IsNullOrEmpty(artPath))
                {
                    try { (a, b) = Audio.VisualizerStripColors.FromFile(artPath); }
                    catch (Exception ex) { _fileLogger?.Debug($"[NowPlaying] Art colours failed: {ex.Message}"); }
                }
                _runOnUi(() =>
                {
                    if (_disposed || artPath != _colourArt) return;
                    var s = _getSettings?.Invoke();
                    if (s == null) return;
                    s.NowPlayingArtColor1 = a;
                    s.NowPlayingArtColor2 = b;
                });
            });
        }

        private void Apply(UniPlaySongSettings s, string title, string artist, string artPath,
            string album, string genre, string duration)
        {
            _fileLogger?.Debug($"[NowPlaying] Publish: title='{title}', artPath='{artPath}'");
            s.NowPlayingTitle = title;
            s.NowPlayingArtist = artist;
            s.NowPlayingAlbumArtPath = artPath;
            s.NowPlayingAlbum = album;
            s.NowPlayingGenre = genre;
            s.NowPlayingDuration = duration;

            // Pulse IsMusicChanged only when the track identity actually changed (not on a re-publish
            // of the same song). Identity = title + U+0001 + artist (a control char that cannot occur in
            // real metadata, so "A"+"" stays distinct from ""+"A". Start and stop both count.
            var key = (title ?? string.Empty) + "" + (artist ?? string.Empty);
            bool bothEmpty = string.IsNullOrEmpty(title) && string.IsNullOrEmpty(artist);
            bool firstEmptyAtStartup = _lastPublishedKey == null && bothEmpty;
            bool changed = key != _lastPublishedKey && !firstEmptyAtStartup;
            _lastPublishedKey = key;
            if (changed) PulseMusicChanged(s);
        }

        // Flip IsMusicChanged true now, then back to false after a short delay. The reset runs on a UI-thread
        // DispatcherTimer so the property change is raised on the UI thread (this method may be called from an
        // off-thread Spotify callback); both the initial set and the timer arming are marshalled via the dispatcher.
        // Re-arming restarts the window so rapid changes still end false.
        private void PulseMusicChanged(UniPlaySongSettings s)
        {
            if (s == null) return;
            OnUi(() =>
            {
                if (_disposed) return;
                s.IsMusicChanged = true;

                if (_musicChangedResetTimer == null)
                {
                    _musicChangedResetTimer = new DispatcherTimer { Interval = MusicChangedPulse };
                    _musicChangedResetTimer.Tick += (sender, e) =>
                    {
                        _musicChangedResetTimer.Stop();
                        var cur = _getSettings?.Invoke();
                        if (cur != null) cur.IsMusicChanged = false;
                    };
                }
                _musicChangedResetTimer.Stop();   // restart the window on each change
                _musicChangedResetTimer.Start();
            });
        }

        // Marshal to the UI thread (BeginInvoke, never sync Invoke — the established deadlock-fix rule).
        private static void OnUi(Action a)
        {
            var d = Application.Current?.Dispatcher;
            if (d != null && !d.CheckAccess()) d.BeginInvoke(a);
            else a();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_metadata != null) _metadata.OnSongInfoChanged -= OnUpsSongInfoChanged;
            if (_spotify != null) _spotify.NowPlayingChanged -= Refresh;
            try { _musicChangedResetTimer?.Stop(); } catch { }
            _musicChangedResetTimer = null;
        }
    }
}
