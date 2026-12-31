using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using Playnite.SDK;
using Playnite.SDK.Models;
using UniPlaySong.Common;
using UniPlaySong.Models;
using UniPlaySong.Players;
using UniPlaySong.Services;

namespace UniPlaySong.Services
{
    // High-level service for managing music playback for games
    public class MusicPlaybackService : IMusicPlaybackService
    {
        private static readonly ILogger Logger = global::UniPlaySong.Common.GatedLogger.Get();

        // Static Random instance to avoid allocations and duplicate sequences
        private static readonly Random _random = new Random();

        private IMusicPlayer _musicPlayer; // replaced by ReplacePlayer on a backend swap
        private readonly GameMusicFileService _fileService;
        private readonly FileLogger _fileLogger;
        private readonly ErrorHandlerService _errorHandler;
        private readonly ITrailerAudioService _trailerAudioService;
        private readonly Dictionary<string, bool> _primarySongPlayed = new Dictionary<string, bool>();

        // Cached native music path to avoid repeated method calls in IsDefaultMusicPath()
        
        public event Action<UniPlaySongSettings> OnMusicStopped; // Fired when music stops (for native music restoration)

        public event Action<UniPlaySongSettings> OnMusicStarted; // Fired when music starts (for native music suppression)

        // Fired when a song reaches its natural end (before looping/randomizing).
        // Used by batch download to queue next random game's music.
        public event Action OnSongEnded;

        // Fired when playback state changes (play/pause/resume). Used by UI controls to update state.
        public event Action OnPlaybackStateChanged;

        // Fired when current game or song count changes. Used by UI for skip button visibility.
        public event Action OnSongCountChanged;

        public event Action<string> OnSongChanged; // Fired when current song changes (for UI song info display)

        public event Action<string> OnNeedsPlayerSwitch; // Fired when a file requires NAudio but current player is SDL2

        // When true, suppresses loop/restart in OnMediaEnded. Set by batch download to take over playback.
        public bool SuppressAutoLoop { get; set; }

        private int _currentGameSongCount = 0;
        public int CurrentGameSongCount => _currentGameSongCount;

        // PNS-style state tracking for default music (single-player approach)
        private bool _isPlayingDefaultMusic = false;
        private string _lastDefaultMusicPath = null;
        private TimeSpan _defaultMusicPausedOnTime = default;

        // Per-song version of _defaultMusicPausedOnTime, for ResumeGameMusicPosition. Session-only:
        // one entry per track left part-way through, dropped with the process.
        //
        // Keyed by song path, not by game: shuffle picks freely and any track it lands on resumes if it
        // has been heard before, so Switch Mode shuffle and resume compose instead of fighting.
        private readonly Dictionary<string, GameMusicResumePolicy.Mark> _songResumeMarks =
            new Dictionary<string, GameMusicResumePolicy.Mark>(StringComparer.OrdinalIgnoreCase);

        // Provider for pool-based default music sources (CustomFolder, RandomGame, CustomRotation)
        private Func<DefaultMusicSource, UniPlaySongSettings, List<string>> _defaultSongPoolProvider;
        private Func<string> _themeMusicProvider; // ActiveThemeMusic: theme pack override, else the theme's file (null when none)

        // Provider that returns true when a Playnite filter preset is active (for Filter Mode)
        private Func<bool> _filterActiveProvider;

        // Raises a user-visible warning. MusicPlaybackService has no Playnite API of its own,
        // so the host supplies this the same way it supplies _filterActiveProvider.
        private Action<string, string> _userWarning;
        private Action _windowStateVerifier;

        // Provider for Radio Mode pool sources (injected from UniPlaySong.cs)
        private Func<RadioMusicSource, UniPlaySongSettings, List<string>> _radioSongPoolProvider;

        // Radio Mode state
        private bool _isInRadioMode = false;
        private string _lastRadioSongPath = null;

        // Initialization gate to prevent music playback until OnApplicationStarted completes
        // This ensures window state is checked before any music can play
        private bool _initializationComplete = false;

        // Deferred playback request - stores the game/settings to play after initialization
        private Game _deferredGame = null;
        private UniPlaySongSettings _deferredSettings = null;
        private bool _deferredForceReload = false;

        // Preview mode state tracking
        private DateTime _songStartTime = DateTime.MinValue;
        private UniPlaySongSettings _currentSettings;
        private System.Windows.Threading.DispatcherTimer _previewTimer;
        private System.Windows.Threading.DispatcherTimer _songEndFadeTimer;
        private CrossfadeCoordinator _crossfadeCoordinator;

        private bool _songEndFadeHasFired;
        private DateTime _songEndFadeScheduledAt = DateTime.MinValue;
        private double _songEndFadeExpectedFireSeconds;

        private MusicFader _fader;
        private double _targetVolume = Constants.DefaultTargetVolume;
        private double _volumeMultiplier = 1.0;
        private bool _muted;

        // Mute: a factor in every volume UPS sets (fades, resumes, song changes, Calm Down), so nothing brings the sound
        // back while it is on - zeroing the player's live volume instead was undone by the next fade. Session only.
        public bool IsMuted
        {
            get => _muted;
            set
            {
                if (_muted == value) return;
                _muted = value;
                if (_musicPlayer != null && !_isPaused && _musicPlayer.IsActive)
                    _musicPlayer.Volume = _targetVolume * _volumeMultiplier * _idleVolumeMultiplier * Audible;
                OnPlaybackStateChanged?.Invoke();
            }
        }

        private double Audible => _muted ? 0.0 : 1.0;
        private double _idleVolumeMultiplier = 1.0;
        private double _fadeInDuration = Constants.DefaultFadeInDuration;
        private double _fadeOutDuration = Constants.DefaultFadeOutDuration;

        private string _currentGameId;
        private string _currentSongPathBacking;
        private string _previousSongPath;
        private Game _currentGame;

        // Cached result of IsDefaultMusicPath(_currentSongPath) - updated automatically when _currentSongPath changes
        private bool _isCurrentSongDefaultMusic = false;

        // Gets/sets current song path, fires OnSongChanged when changed
        private string _currentSongPath
        {
            get => _currentSongPathBacking;
            set
            {
                if (_currentSongPathBacking != value)
                {
                    _currentSongPathBacking = value;
                    if (value != null && value != _requestedFile) _requestedFile = null; // another song took over

                    // Update cached default music check whenever path changes
                    _isCurrentSongDefaultMusic = IsDefaultMusicPath(value, _currentSettings);

                    if (!string.IsNullOrEmpty(value))
                    {
                        OnSongChanged?.Invoke(value);
                    }
                }
            }
        }

        public string CurrentSongPath => _currentSongPath;

        public Game CurrentGame => _currentGame;

        // Multi-source pause tracking (replaces simple bool _isPaused)
        private readonly HashSet<PauseSource> _activePauseSources = new HashSet<PauseSource>();
        private bool _isPaused => _activePauseSources.Count > 0;

        // Sources that survive ClearAllPauseSources(): environmental/session state owned by their own handlers (window
        // events, session lock/suspend, external-audio + idle detectors, video, theme overlay, dashboard). Only those
        // handlers know when the condition ends, so a transient song-start clear must NOT drop them. SystemLock is
        // included so a game switch or deferred-play while the machine is locked can't wipe the lock-pause
        // and resume audio behind the lock screen.
        private static readonly HashSet<PauseSource> PreservedOnClear = new HashSet<PauseSource>
        {
            PauseSource.FocusLoss, PauseSource.Minimized, PauseSource.SystemTray,
            PauseSource.Manual, PauseSource.ExternalAudio, PauseSource.Idle,
            PauseSource.Video, PauseSource.ThemeOverlay, PauseSource.Dashboard,
            PauseSource.SystemLock, PauseSource.Suspended,
        };

        // Window-state subset (used by HasWindowStatePauseSources()).
        private static readonly HashSet<PauseSource> WindowStateSources = new HashSet<PauseSource>
        {
            PauseSource.FocusLoss, PauseSource.Minimized, PauseSource.SystemTray,
        };

        // Session-scoped flag: set true on first manual-play action (top panel,
        // media key, dashboard, external control). Reset only by service disposal
        // (Playnite restart). Used by MusicPlaybackCoordinator's Desktop auto-play lock.
        private bool _userHasManuallyStartedThisSession = false;

        // The game that is launching or running, null when none is. Set from Playnite's game lifecycle
        // events, independent of PauseOnGameStart, so the radio play-through exception and
        // the external-audio game-exclusion both work regardless of that setting.
        private Guid? _sessionGameId;

        public bool IsPlaying => _musicPlayer?.IsActive ?? false;
        public bool IsPaused => _isPaused;
        public bool IsLoaded => _musicPlayer?.IsLoaded ?? false;

        // Set from PlayGameMusic's radio-yield decision on every call, so it tracks the current
        // browsing-vs-selected state: Details view with a game that has songs -> true (Spotify ducks),
        // back to List / radio resumes -> false (Spotify resumes, since UPS owns that pause).
        private bool _radioYieldedToGameMusic;
        public bool IsRadioYieldedToGameMusic => _radioYieldedToGameMusic;

        // Bumped by every call that changes what SHOULD be playing (PlayGameMusic, Stop, FadeOutAndStop). A deferred
        // start captures the value at schedule time and aborts if it no longer matches — so a warm-up that lands
        // after the user has already moved on is dropped instead of stomping the newer song.
        private int _playbackGeneration;

        public bool IsGameSessionActive => _sessionGameId.HasValue;

        public void SetGameSession(Guid? gameId)
        {
            if (_sessionGameId == gameId) return;
            _sessionGameId = gameId;
            _fileLogger?.Debug($"Game session {(gameId.HasValue ? "started" : "ended")}");
        }

        // A settings save replaces the whole settings object, so the copy cached by the last PlayGameMusic goes stale
        // — readers like the radio play-through guard would keep consulting the pre-save values until the next game
        // selection. Re-point it here. Assignment only: no playback restart, no pause-set change, no PlayGameMusic.
        public void RefreshSettings(UniPlaySongSettings settings)
        {
            if (settings == null) return;
            _currentSettings = settings;
        }

        public TimeSpan? CurrentTime => _musicPlayer?.CurrentTime;

        public TimeSpan? GetCurrentSongTotalTime() => _musicPlayer?.TotalTime;

        public TimeSpan? GetCurrentSongCurrentTime() => _musicPlayer?.CurrentTime;

        public bool CanSeek => _musicPlayer?.CanSeek == true && _musicPlayer.TotalTime.HasValue;

        // Kept a second short of the end: a seek onto the last samples would just end the song.
        public void Seek(TimeSpan position)
        {
            if (!CanSeek) return;
            var total = _musicPlayer.TotalTime.Value;
            var target = TimeSpan.FromTicks(Math.Max(0, Math.Min(position.Ticks, (total - TimeSpan.FromSeconds(1)).Ticks)));
            _musicPlayer.Seek(target);
            _fileLogger?.Debug($"Seek: {target.TotalSeconds:F1} s of {total.TotalSeconds:F1} s");
        }

        // Toggle play/pause for the unified controller. Uses the Manual pause source so it
        // composes with the existing multi-source pause model (does not fight FocusLoss etc.).
        public void TogglePlayPauseInternal()
        {
            if (_isPaused)
            {
                NotifyManualStart();
                // Explicit user play (top panel / media key) also clears a stale FocusLoss: if window activation landed in a
                // sibling/WebView2 HWND, OnApplicationActivate's main-window guard never removes FocusLoss — removing only
                // Manual would leave _isPaused true and make the play button look dead. Same precedent as the controller
                // dialog's post-download clear. Order matters: remove FocusLoss first (no-op resume while Manual still holds),
                // then Manual triggers the actual resume.
                RemovePauseSource(PauseSource.FocusLoss);
                RemovePauseSource(PauseSource.Manual);
            }
            else
            {
                AddPauseSource(PauseSource.Manual);
            }
        }

        public double GetInternalVolume() => _musicPlayer?.Volume ?? 0.0;

        public void SetInternalVolume(double volume0to1)
        {
            if (_musicPlayer != null) _musicPlayer.Volume = volume0to1;
        }

        public void StartCrossfadeIntoNext(string nextPath, double durationSeconds)
        {
            if (_musicPlayer is NAudioMusicPlayer naudio)
            {
                naudio.StartCrossfadeIntoNext(nextPath, durationSeconds);
            }
            else
            {
                _fileLogger?.Warn("[Crossfade] StartCrossfadeIntoNext called but current backend is not NAudio — ignoring.");
            }
        }
        public bool IsPlayingDefaultMusic => _isPlayingDefaultMusic;
        public bool IsInRadioMode => _isInRadioMode;
        public bool IsPlayingBundledPreset => _isPlayingDefaultMusic && !_isInRadioMode &&
            _currentSettings?.DefaultMusicSourceOption == DefaultMusicSource.BundledPreset;
        public bool IsPlayingPoolBasedDefault => _isPlayingDefaultMusic &&
            (_currentSettings?.DefaultMusicSourceOption.IsPoolBased() == true || _isInRadioMode);

        public bool UserHasManuallyStartedThisSession => _userHasManuallyStartedThisSession;

        public void NotifyManualStart()
        {
            if (_userHasManuallyStartedThisSession) return;
            _userHasManuallyStartedThisSession = true;
            _fileLogger?.Debug("NotifyManualStart: session auto-play lock unlocked");
        }

        // Optional, and null in most tests. Owned by the plugin and passed in.
        private readonly ListeningTracker _listening;

        public MusicPlaybackService(IMusicPlayer musicPlayer, GameMusicFileService fileService, FileLogger fileLogger = null, ErrorHandlerService errorHandler = null, ITrailerAudioService trailerAudioService = null, ListeningTracker listeningTracker = null)
        {
            _musicPlayer = musicPlayer ?? throw new ArgumentNullException(nameof(musicPlayer));
            _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
            _fileLogger = fileLogger;
            _errorHandler = errorHandler;
            _trailerAudioService = trailerAudioService;
            _listening = listeningTracker;

            AttachPlayer();

            _crossfadeCoordinator = new CrossfadeCoordinator(this, () => _currentSettings, _fileLogger,
                (path, songSeconds, crossfade) => Audio.SongAnalysisCache.TryGetCached(path, out var analysis)
                    ? Audio.PhraseBoundary.FirePoint(analysis, songSeconds, crossfade) : null);

            _previewTimer = new System.Windows.Threading.DispatcherTimer();
            _previewTimer.Interval = TimeSpan.FromSeconds(1);
            _previewTimer.Tick += OnPreviewTimerTick;
        }

        // Swaps the backend; the caller disposes the old player afterwards. Pause sources, radio state, volume and
        // subscribers carry over because the service itself stays, and so does the loaded song, at its position: a
        // theme's Night Mode (Calm Down) toggle swaps backends, and restarting there meant a new Radio Mode pick.
        public void ReplacePlayer(IMusicPlayer player)
        {
            if (player == null) throw new ArgumentNullException(nameof(player));

            var song = _musicPlayer.IsLoaded ? _currentSongPath : null;
            // CanSeek is false for PSF, Genesis chiptunes, multi-track HES and mid-crossfade: those restart.
            var position = _musicPlayer.CanSeek ? _musicPlayer.CurrentTime ?? TimeSpan.Zero : TimeSpan.Zero;

            Shutdown();
            _musicPlayer.Stop();
            _musicPlayer.Close();
            _musicPlayer.MediaEnded -= OnMediaEnded;
            if (_musicPlayer is NAudioMusicPlayer oldNaudio)
                oldNaudio.CrossfadePromoted -= OnCrossfadePromoted;
            _fader?.Dispose();

            _musicPlayer = player;
            AttachPlayer();

            if (song != null && File.Exists(song)) ResumeAfterSwap(song, position);
        }

        private void ResumeAfterSwap(string song, TimeSpan position)
        {
            _musicPlayer.Load(song);
            _musicPlayer.Volume = 0;
            _musicPlayer.Play(position);
            MarkSongStart();
            if (_isPaused)
            {
                // Same state an instant pause leaves, so removing the last source resumes through the fader
                _listening?.Suspend();
                _musicPlayer.Pause();
                _fader.MarkPaused();
            }
            else
            {
                _fader.FadeIn();
            }
            _fileLogger?.Debug($"Backend swap: carried {Path.GetFileName(song)} over at {position:mm\\:ss}{(_isPaused ? " (paused)" : "")}");
        }

        private void AttachPlayer()
        {
            _fader = new MusicFader(
                _musicPlayer,
                () => _targetVolume * _volumeMultiplier * _idleVolumeMultiplier * Audible,
                () => _fadeInDuration,
                () => _fadeOutDuration,
                _errorHandler,
                _fileLogger
            );

            _musicPlayer.MediaEnded += OnMediaEnded;

            // NAudio-only event; SDL2 players don't have it.
            if (_musicPlayer is NAudioMusicPlayer naudio)
            {
                naudio.CrossfadePromoted += OnCrossfadePromoted;
            }
        }

        #region Multi-Source Pause Management

        // Pauses (fader fade-out) when this is the first active pause source; sources stack independently.
        public void AddPauseSource(PauseSource source)
        {
            if (RadioPlayThroughPolicy.ShouldSuppress(source, _sessionGameId, _isInRadioMode, _currentSettings))
            {
                _fileLogger?.Debug($"Pause: {source} suppressed — Radio Mode plays through game session");
                return;
            }

            bool wasPlaying = !_isPaused;
            _activePauseSources.Add(source);

            if (wasPlaying && _isPaused)
            {
                _fileLogger?.Debug($"Pause: {source} (fading out)");
                // Stops the listening clock. Pause sources stack, but only the first one is a real
                // transition - this branch is already gated on that.
                _listening?.Suspend();
                _fader?.Pause();
                OnPlaybackStateChanged?.Invoke();
            }
        }

        // Radio turned on mid-game: drops the game-session sources it now plays through (RadioPlayThroughPolicy). The
        // policy only filters sources as they are added, so ones raised before radio came on kept IsPaused true, and
        // SpotifyControlService read that as a lifecycle pause and re-paused Spotify on every play (issue #93). Removed
        // silently: radio owns the audio, so game music must not resume; the state event lets Spotify control re-evaluate.
        public void DropSourcesNowSuppressed(UniPlaySongSettings settings)
        {
            bool wasPaused = _isPaused;
            int dropped = _activePauseSources.RemoveWhere(s =>
                RadioPlayThroughPolicy.ShouldSuppress(s, _sessionGameId, _isInRadioMode, settings));
            if (dropped == 0) return;

            _fileLogger?.Debug($"Pause: dropped {dropped} game-session source(s) — Radio Mode now plays through");
            if (wasPaused && !_isPaused) OnPlaybackStateChanged?.Invoke();
        }

        // Atomically replaces one pause source with another without triggering resume/pause.
        // Used for FocusLoss → Manual conversion to avoid audible blip.
        public void ConvertPauseSource(PauseSource from, PauseSource to)
        {
            if (_activePauseSources.Contains(from))
            {
                _activePauseSources.Remove(from);
                _activePauseSources.Add(to);
                _fileLogger?.Debug($"Convert: {from} → {to}");
            }
        }

        // Resumes only once no pause sources remain; if music isn't loaded but a game was deferred, plays it.
        public void RemovePauseSource(PauseSource source)
        {
            bool wasPaused = _isPaused;
            _activePauseSources.Remove(source);

            if (wasPaused && !_isPaused)
            {
                // Interrupted switch: pause arrived during a song-switch fade-out, orphaning
                // the play action. Resume the fader to execute the pending load+play.
                if (TryResumePendingPlayAction(source, logSuffix: ""))
                {
                    return;
                }
                else if (_musicPlayer?.IsLoaded == true && _musicPlayer.IsActive)
                {
                    // Player is loaded and actively playing (was paused mid-playback) — resume via fader
                    _fileLogger?.Debug($"Resume: {source} removed (no pause sources remaining)");
                    // Restarts the listening clock on the SAME track. The other two branches below
                    // reach MarkSongStart instead, which begins a fresh span of its own.
                    _listening?.Resume();
                    _fader.Resume();
                    OnPlaybackStateChanged?.Invoke();
                }
                else if (_musicPlayer?.IsLoaded == true && !_musicPlayer.IsActive)
                {
                    // Player is loaded but not playing (was loaded during manual pause) — start playback
                    _fileLogger?.Debug($"Resume: {source} removed, starting loaded song with fade-in");
                    _musicPlayer.Volume = 0;
                    _musicPlayer.Play();
                    MarkSongStart();
                    _fader.FadeIn();
                    OnPlaybackStateChanged?.Invoke();
                }
                else
                {
                    TryTriggerDeferredPlayback(logSuffix: "");
                }
            }
        }

        // Adds a pause source and pauses playback instantly (no fade).
        // Cancels any in-progress fade to avoid state conflicts.
        public void AddPauseSourceImmediate(PauseSource source)
        {
            if (RadioPlayThroughPolicy.ShouldSuppress(source, _sessionGameId, _isInRadioMode, _currentSettings))
            {
                _fileLogger?.Debug($"Pause (immediate): {source} suppressed — Radio Mode plays through game session");
                return;
            }

            bool wasPlaying = !_isPaused;
            _activePauseSources.Add(source);

            if (wasPlaying && _isPaused)
            {
                _fileLogger?.Debug($"Pause (instant): {source}");
                _listening?.Suspend();
                _fader?.CancelFade();
                if (_musicPlayer?.IsLoaded == true && _musicPlayer.IsActive)
                {
                    _musicPlayer.Volume = 0;
                    _musicPlayer.Pause();
                    // The fader has to know: a manual play resumes through RemovePauseSource -> _fader.Resume(), which
                    // only restarts the player when the fader is paused. Otherwise it ramps the volume of a paused
                    // player - silence, and after an idle/lock device release the play button does nothing.
                    _fader?.MarkPaused();
                }
                OnPlaybackStateChanged?.Invoke();
            }
        }

        // Removes a pause source and resumes playback instantly (no fade) if all sources cleared.
        public void RemovePauseSourceImmediate(PauseSource source)
        {
            bool wasPaused = _isPaused;
            _activePauseSources.Remove(source);

            if (wasPaused && !_isPaused)
            {
                // Interrupted switch: fader has orphaned play action from a paused song switch
                if (TryResumePendingPlayAction(source, logSuffix: " (instant)"))
                {
                    return;
                }
                else if (_musicPlayer?.IsLoaded == true && _musicPlayer.IsActive)
                {
                    _fileLogger?.Debug($"Resume (instant): {source} removed (no pause sources remaining)");
                    _listening?.Resume();
                    // A faded pause may have left the fader in its paused state; clear it so it
                    // doesn't later report a stale HasPendingPlayAction (we resume without it here).
                    _fader?.CancelFade();
                    _musicPlayer.Resume();
                    _musicPlayer.Volume = _targetVolume * _volumeMultiplier * Audible;
                    OnPlaybackStateChanged?.Invoke();
                }
                else if (_musicPlayer?.IsLoaded == true && !_musicPlayer.IsActive)
                {
                    _fileLogger?.Debug($"Resume (instant): {source} removed, starting loaded song");
                    _musicPlayer.Volume = _targetVolume * _volumeMultiplier * Audible;
                    _musicPlayer.Play();
                    MarkSongStart();
                    OnPlaybackStateChanged?.Invoke();
                }
                else
                {
                    TryTriggerDeferredPlayback(logSuffix: " (instant)");
                }
            }
        }

        // Interrupted-switch recovery: a pause arrived during a song-switch fade-out and orphaned the fader's pending
        // play action. Resume the fader to run the pending load+play. Identical for faded and instant removal — only
        // the log suffix differs. Returns true if it handled the resume.
        private bool TryResumePendingPlayAction(PauseSource source, string logSuffix)
        {
            if (_fader?.HasPendingPlayAction == true)
            {
                _fileLogger?.Debug($"Resume{logSuffix}: {source} removed — fader has pending play action (interrupted switch)");
                _fader.Resume();
                OnPlaybackStateChanged?.Invoke();
                return true;
            }
            return false;
        }

        // Music isn't loaded but a game was deferred while paused — trigger its playback now.
        // Identical for faded and instant removal — only the log suffix differs.
        // Returns true if it triggered deferred playback.
        private bool TryTriggerDeferredPlayback(string logSuffix)
        {
            if (_deferredGame != null && _initializationComplete)
            {
                var game = _deferredGame;
                var settings = _deferredSettings;
                var forceReload = _deferredForceReload;

                _deferredGame = null;
                _deferredSettings = null;
                _deferredForceReload = false;

                _fileLogger?.Debug($"Triggering deferred playback for {game.Name} (pause sources cleared{logSuffix})");
                PlayGameMusic(game, settings, forceReload);
                return true;
            }
            return false;
        }

        // Read-only peek into the active pause-source set, for callers that need to gate behavior on whether a specific
        // source is currently holding playback paused. No callers in src/; kept as public interface surface.
        public bool HasPauseSource(PauseSource source) => _activePauseSources.Contains(source);

        // Clears transient pause sources (song-start bookkeeping) but keeps PreservedOnClear: owned by their own handlers,
        // they keep playback paused while minimized/in tray/unfocused, external audio or idle, video or theme overlay,
        // dashboard, or session lock is active.
        public void ClearAllPauseSources()
        {
            if (_activePauseSources.Count > 0)
            {
                var beforeCount = _activePauseSources.Count;
                _activePauseSources.RemoveWhere(s => !PreservedOnClear.Contains(s));
                var clearedCount = beforeCount - _activePauseSources.Count;

                if (clearedCount > 0)
                {
                    _fileLogger?.Debug($"Cleared {clearedCount} pause sources (preserved {_activePauseSources.Count}: {string.Join(", ", _activePauseSources)})");
                }

                // Only resume if no pause sources remain (including preserved ones)
                if (_activePauseSources.Count == 0 && _musicPlayer?.IsLoaded == true)
                {
                    _fader.Resume();
                }
                OnPlaybackStateChanged?.Invoke();
            }
        }

        // Checks if any window-state pause sources are active (FocusLoss, Minimized, SystemTray)
        private bool HasWindowStatePauseSources()
        {
            return _activePauseSources.Overlaps(WindowStateSources);
        }

        // Called after CheckInitialWindowState. Processes any deferred playback request.
        public void MarkInitializationComplete()
        {
            _initializationComplete = true;

            // Process deferred playback if we have one
            if (_deferredGame != null)
            {
                var game = _deferredGame;
                var settings = _deferredSettings;
                var forceReload = _deferredForceReload;

                // Clear deferred state
                _deferredGame = null;
                _deferredSettings = null;
                _deferredForceReload = false;

                // Now attempt to play - this will check pause sources
                _fileLogger?.Debug($"Processing deferred playback for {game.Name}");
                PlayGameMusic(game, settings, forceReload);
            }
        }

        #endregion

        // Checks if path is default music. Used to determine if same default music can continue playing.
        // Records where the outgoing game track had reached, so landing on it again resumes there.
        // Must be called while the player still holds it: Close() wipes CurrentTime.
        //
        // The outgoing PATH decides whether this is default music, not the flag pair
        // (_isPlayingDefaultMusic && _isCurrentSongDefaultMusic). Those are not set on every route
        // that plays default music - the hover-settle interim clears a game's songs and plays a
        // default track without setting both - so trusting them would record bundled ambient tracks as
        // though they were game music. Asking the path is true on every route by construction.
        private void RememberOutgoingSongPosition(string outgoingSongPath, UniPlaySongSettings settings, bool wasDefaultOnEntry)
        {
            if (string.IsNullOrEmpty(outgoingSongPath)) return;
            if (_musicPlayer == null) return;

            var resumeEnabled = (_currentSettings ?? settings)?.ResumeGameMusicPosition == true;
            if (wasDefaultOnEntry || IsDefaultMusicPath(outgoingSongPath, settings)) return;

            var position = _musicPlayer.CurrentTime ?? default(TimeSpan);
            if (GameMusicResumePolicy.ShouldRemember(resumeEnabled, outgoingSongPath, position, _musicPlayer.TotalTime))
            {
                _songResumeMarks[outgoingSongPath] = new GameMusicResumePolicy.Mark
                {
                    SongPath = outgoingSongPath,
                    Position = position
                };
                _fileLogger?.Debug($"Remembered {Path.GetFileName(outgoingSongPath)} at {position.TotalSeconds:F2}s");
            }
            else
            {
                // Near the end, a chiptune, or the feature is off - drop any older mark rather than
                // letting a stale position outlive the play that set it.
                _songResumeMarks.Remove(outgoingSongPath);
                _fileLogger?.Debug($"Not remembering {Path.GetFileName(outgoingSongPath)} (pos={position.TotalSeconds:F2}s, total={_musicPlayer.TotalTime?.TotalSeconds ?? -1:F2}s, enabled={resumeEnabled})");
            }
        }

        private bool IsDefaultMusicPath(string path, UniPlaySongSettings settings)
        {
            if (string.IsNullOrWhiteSpace(path) || settings == null || !settings.EnableDefaultMusic)
            {
                return false;
            }

            switch (settings.DefaultMusicSourceOption)
            {
                // NativeTheme is deprecated; this legacy handler no-ops.
                // Settings migration on load rewrites NativeTheme → BundledPreset, so this case should never fire. If
                // hand-edited settings bypass the migration, returning false here means the path is treated as "not the default
                // music path" — harmless fall-through to the regular game-music logic.
#pragma warning disable CS0618
                case DefaultMusicSource.NativeTheme:
                    return false;
#pragma warning restore CS0618

                // ActiveThemeMusic may play a theme pack's copy (ThemeMusicCopy) instead of the theme's file, so it is
                // tracked like the trailer audio: the play case records the path in _lastDefaultMusicPath.
                case DefaultMusicSource.ActiveThemeMusic:
                case DefaultMusicSource.DeferToTrailerAudio:
                    // The extracted trailer-audio file is tracked via _lastDefaultMusicPath when
                    // the play case adds it (same as the other pool sources). This also covers the
                    // .mp3 transcode-fallback path, which GetCachedPath (.m4a only) would miss.
                    return !string.IsNullOrWhiteSpace(_lastDefaultMusicPath) &&
                           string.Equals(path, _lastDefaultMusicPath, StringComparison.OrdinalIgnoreCase);

                case DefaultMusicSource.BundledPreset:
                    // Honor RandomizeBundledTrackOnStartup — the effective preset
                    // is either the session-random pick or the manual SelectedBundledPreset.
                    var presetPath = BundledPresetService.ResolvePresetPath(
                        BundledPresetService.GetEffectivePresetFilename(settings));
                    return presetPath != null &&
                           string.Equals(path, presetPath, StringComparison.OrdinalIgnoreCase);

                case DefaultMusicSource.CustomFolder:
                case DefaultMusicSource.RandomGame:
                case DefaultMusicSource.CustomRotation:
                case DefaultMusicSource.CompletionStatusPool:
                    // For pool-based sources, match against the last default music path we set
                    return !string.IsNullOrWhiteSpace(_lastDefaultMusicPath) &&
                           string.Equals(path, _lastDefaultMusicPath, StringComparison.OrdinalIgnoreCase);

                case DefaultMusicSource.Spotify:
                    // Spotify default music has no local file path — Spotify plays its own audio.
                    return false;

                case DefaultMusicSource.CustomFile:
                default:
                    return !string.IsNullOrWhiteSpace(settings.DefaultMusicPath) &&
                           string.Equals(path, settings.DefaultMusicPath, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Resumes default music from saved position when switching back from game music (PNS-style pattern).
        // defaultMusicPath can be either native or custom, checked by path equality.
        private void ResumeDefaultMusic(string defaultMusicPath, UniPlaySongSettings settings)
        {
            if (!_isPlayingDefaultMusic &&
                string.Equals(_lastDefaultMusicPath, defaultMusicPath, StringComparison.OrdinalIgnoreCase) &&
                _isPaused &&
                _musicPlayer?.IsLoaded == true &&
                string.Equals(_musicPlayer.Source, defaultMusicPath, StringComparison.OrdinalIgnoreCase))
            {
                _fileLogger?.Info($"Resuming paused default music from position {_defaultMusicPausedOnTime.TotalSeconds:F2}s: {Path.GetFileName(defaultMusicPath)}");
                RemovePauseSource(PauseSource.DefaultMusicPreservation);
                _isPlayingDefaultMusic = true;
                OnMusicStarted?.Invoke(settings);
            }
            else
            {
                _fileLogger?.Info($"Loading and playing default music from position {_defaultMusicPausedOnTime.TotalSeconds:F2}s: {Path.GetFileName(defaultMusicPath)}");
                _lastDefaultMusicPath = defaultMusicPath;
                _isPlayingDefaultMusic = true;

                if (_musicPlayer?.IsActive == true || _musicPlayer?.IsLoaded == true)
                {
                    _musicPlayer.Stop();
                }

                _musicPlayer.Load(defaultMusicPath);
                _musicPlayer.Volume = 0;

                // Respect active pause sources before starting playback: going from a theme overlay (welcome hub / login)
                // straight to a game card must not Play + FadeIn while ThemeOverlay is still active. The
                // DefaultMusicPreservation source is about to be removed below, so we ignore it when computing "other sources
                // active".
                bool otherSourcesActive = _activePauseSources.Count > 0 &&
                    !(_activePauseSources.Count == 1 && _activePauseSources.Contains(PauseSource.DefaultMusicPreservation));

                if (otherSourcesActive)
                {
                    _fileLogger?.Debug($"ResumeDefaultMusic: pause sources active ({string.Join(",", _activePauseSources)}) — loaded but not playing; RemovePauseSource will trigger fade-in when overlays clear");
                    RemovePauseSource(PauseSource.DefaultMusicPreservation);
                    OnMusicStarted?.Invoke(settings);
                    return;
                }

                var startFrom = _defaultMusicPausedOnTime;
                StartDefaultMusicAfterTrailerDelay(defaultMusicPath, settings, () =>
                {
                    _musicPlayer.Play(startFrom);
                    _fader.FadeIn();
                });
                RemovePauseSource(PauseSource.DefaultMusicPreservation);
                OnMusicStarted?.Invoke(settings);
            }
        }

        // "Audio from game trailer (ExtraMetadataLoader)" can wait TrailerAudioDelaySeconds before it starts, so it lines up with
        // themes that start the trailer video a moment after selection. Every other source, and a delay of 0, runs
        // startsNow (or start) at once. A newer play decision (another game, a stop) cancels the wait, the same
        // generation check StartWithFadeIn's deferred start uses.
        private void StartDefaultMusicAfterTrailerDelay(string path, UniPlaySongSettings settings, Action start, Action startsNow = null)
        {
            var s = _currentSettings ?? settings;
            double delay = s?.DefaultMusicSourceOption == DefaultMusicSource.DeferToTrailerAudio ? s.TrailerAudioDelaySeconds : 0;
            var dispatcher = Application.Current?.Dispatcher;
            if (delay <= 0 || dispatcher == null)
            {
                (startsNow ?? start)();
                return;
            }

            int generation = System.Threading.Volatile.Read(ref _playbackGeneration);
            var player = _musicPlayer;
            _fileLogger?.Debug($"Trailer audio starts in {delay:0.0}s: {Path.GetFileName(path)}");
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(delay) };
            timer.Tick += (o, e) =>
            {
                timer.Stop();
                if (System.Threading.Volatile.Read(ref _playbackGeneration) != generation
                    || !ReferenceEquals(_musicPlayer, player)
                    || !string.Equals(_currentSongPath, path, StringComparison.OrdinalIgnoreCase))
                {
                    _fileLogger?.Debug($"Trailer audio delay superseded: {Path.GetFileName(path)}");
                    return;
                }
                start();
                // Paused while waiting (a video, focus loss...): start in step, then hold it the way an instant pause
                // does, so the pause's own release resumes it.
                if (_isPaused)
                {
                    _musicPlayer.Pause();
                    _fader?.MarkPaused();
                }
            };
            timer.Start();
        }

        // True only for the duration of a PlayDefaultMusicInterim call. Routes PlayGameMusic into
        // the default-music fall-through without touching the theme-owned ForceDefaultMusicOverride
        // flag - this is UPS asking for default music, not the theme.
        private bool _forceDefaultInterim;

        // Hover settle: while a wait is pending, the coordinator bridges from the old game's track
        // back to the default music, so a scroll rides the ambient instead of the abandoned track.
        // Runs the full PlayGameMusic pipeline with the song list treated as empty, which is the
        // same proven fall-through the theme override uses.
        // Playnite's current mode, read through the plugin instance. False (Desktop) when it can't be read, as in tests.
        private bool IsFullscreenMode()
        {
            try
            {
                if (Application.Current?.Properties?.Contains("UniPlaySongPlugin") == true)
                {
                    var plugin = Application.Current.Properties["UniPlaySongPlugin"] as UniPlaySong;
                    return plugin?.PlayniteApi?.ApplicationInfo?.Mode == ApplicationMode.Fullscreen;
                }
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"PlayGameMusic: mode check failed: {ex.Message}");
            }
            return false;
        }

        public void PlayDefaultMusicInterim(Game game, UniPlaySongSettings settings)
        {
            _forceDefaultInterim = true;
            try { PlayGameMusic(game, settings, false); }
            finally { _forceDefaultInterim = false; }
        }

        public void PlayGameMusic(Game game) => PlayGameMusic(game, null, false);
        public void PlayGameMusic(Game game, UniPlaySongSettings settings) => PlayGameMusic(game, settings, false);

        public void PlayGameMusic(Game game, UniPlaySongSettings settings, bool forceReload)
        {
            // Playnite repeats this call for the same game (window restored, video stopped, view changed). None of those
            // may cut off a requested file; picking another game does.
            if (_requestedFile != null)
            {
                bool filePlaying = _musicPlayer?.IsLoaded == true || _fader?.IsSwitchInFlight == true;
                if (filePlaying && !forceReload && (game == null || game.Id == _requestedFileGame?.Id))
                {
                    _fileLogger?.Debug("PlayGameMusic: a requested file is playing - left alone");
                    return;
                }
                _requestedFile = null;
            }

            // Any decision about what to play supersedes a deferred start still in flight.
            System.Threading.Interlocked.Increment(ref _playbackGeneration);

            if (game == null)
            {
                // Default music is session-persistent — a null-game call must not wipe it. The coordinator's
                // HandleGameSelected guard is the primary defense; this is the safety net for callers that bypass the
                // coordinator (settings handlers, theme overlay recovery paths, etc.).
                if (_isPlayingDefaultMusic && settings?.AllowsDefaultMusicInMode(IsFullscreenMode()) == true)
                {
                    _fileLogger?.Debug("PlayGameMusic(null): default music playing — preserving (skip fade-out)");
                    _deferredGame = null;
                    _deferredSettings = null;
                    return;
                }

                // Clear any deferred playback
                _deferredGame = null;
                _deferredSettings = null;
                FadeOutAndStop();
                // Reset song count when no game
                if (_currentGameSongCount != 0)
                {
                    _currentGameSongCount = 0;
                    OnSongCountChanged?.Invoke();
                }
                // Notify that we stopped music (for native music restoration)
                OnMusicStopped?.Invoke(settings);
                return;
            }

            // Defensive sweep: NsfPreview is a modal-dialog pause source that must not survive a game switch. If the dialog
            // closed via an unusual path (e.g. host window force-close), the source can leak and silently block all future
            // auto-advance via OnMediaEnded's _isPaused early-return. Clearing here on every game switch acts as a safety
            // net without affecting normal flow.
            if (_activePauseSources.Contains(PauseSource.NsfPreview))
            {
                _fileLogger?.Debug("PlayGameMusic: clearing leaked NsfPreview pause source");
                RemovePauseSource(PauseSource.NsfPreview);
            }

            // Wait for initialization to complete before playing music
            // This ensures CheckInitialWindowState has run and added any necessary pause sources
            if (!_initializationComplete)
            {
                _fileLogger?.Debug($"Deferring playback for {game.Name} (waiting for initialization)");
                _deferredGame = game;
                _deferredSettings = settings;
                _deferredForceReload = forceReload;
                return;
            }

            // Don't start playback if window-state pause sources are active
            // This prevents music from playing when Playnite is minimized/in tray/unfocused
            // Store game info so we can play when pause sources are cleared
            //
            // Re-read the window first. These sources are added from events AND from the startup
            // poll, and a poll-added source has no event guaranteed to release it — WPF raises
            // IsVisibleChanged/StateChanged only on a CHANGE, so a source added from a reading WPF
            // never agreed with is never taken back. Stale, it silently blocks every play including
            // the transport buttons, so it is verified here, at the one moment it matters.
            _windowStateVerifier?.Invoke();

            if (HasWindowStatePauseSources())
            {
                _fileLogger?.Debug($"Playback blocked for {game.Name} (window state pause sources active) - storing for later");
                _deferredGame = game;
                _deferredSettings = settings;
                _deferredForceReload = forceReload;
                return;
            }

            if (settings != null)
            {
                _fadeInDuration = settings.FadeInDuration;
                _fadeOutDuration = settings.FadeOutDuration;
                _targetVolume = settings.MusicVolume / Constants.VolumeDivisor;
                _currentSettings = settings;

                // Note: We don't check EnableMusic here for default music fallback.
                // Default music should work even if EnableMusic is false (it's a fallback).
                // But we still respect it for regular game music.
            }

            // NOTE: Spotify default-source suppression is NOT done here. Doing it from a flag
            // (SpotifyActive) at this point races: switching from a no-music game (Spotify active) to a
            // game WITH music would read the previous game's SpotifyActive=true and suppress the new game's music before
            // SpotifyControlService recomputes. Instead, suppression is driven purely by THIS game's song count: a game
            // with songs plays them (and SpotifyControlService pauses Spotify on its next recompute); a game with no songs
            // falls through to the default-music switch, whose DefaultMusicSource.Spotify case marks the gap and plays
            // nothing. So a with-music game is never wrongly suppressed.

            // Spotify Radio Mode: Spotify REPLACES all game music (the audio is Spotify's, conducted by
            // SpotifyControlService). Fires for EVERY game — including games with their own songs — so UPS never plays
            // a competing track. SpotifyRadioMode is a DERIVED expression (RadioModeEnabled && RadioMusicSource ==
            // Spotify), so it is true only when RadioMode is also on; StartRadioPlayback's Spotify guard ensures the pool
            // never starts for this source. "Play Only on Game Select" + Radio Mode: in Fullscreen Details view the user
            // has explicitly opened a game, so the radio yields to that game's own music — exactly the role default music
            // plays when radio is off. Returning to List view resumes the radio (the radio branch restarts it; for Spotify,
            // SpotifyControlService owns the resume). Both radio branches below return early, so without this the setting
            // would be unreachable whenever radio is on. Fullscreen-only: GetActiveFullscreenView() is null in Desktop.
            bool radioYieldsToSelectedGame = RadioGameSelectPolicy.ShouldYieldToSelectedGame(
                isFullscreenDetailsView: GetActiveFullscreenView() == FullscreenView.Details,
                selectedGameSongCount: settings?.PlayOnlyOnGameSelect == true && settings?.RadioModeEnabled == true
                    ? _fileService.GetAvailableSongs(game).Count   // only pay for the lookup when it can matter
                    : 0,
                settings: settings);
            // A song picked by name (the Music Info Card) yields too: Spotify Radio ducks while it plays
            _radioYieldedToGameMusic = radioYieldsToSelectedGame || _requestedSong != null;

            if (settings?.SpotifyRadioMode == true)
            {
                // A song picked by name (the Music Info Card) also yields: the user asked for that track. The card hands
                // back to Spotify when it closes (MusicInfoCardPlayerHost.LeavePlayer).
                if (_radioYieldedToGameMusic)
                {
                    // Fall through to normal playback. UPS starting its own audio flips IsPlaying true,
                    // which SpotifyControlService reads as a lifecycle pause and pauses Spotify — it
                    // OWNS that pause, so it resumes Spotify once UPS goes quiet again on List return.
                    _fileLogger?.Debug($"SpotifyRadioMode: yielding to selected game {game.Name} (PlayOnlyOnGameSelect, Details view)");
                    goto playNormal;
                }

                // Idempotency (freeze guard): Playnite calls PlayGameMusic repeatedly for the SAME game
                // (launch, video-stop, minimize-restore, manual play). If we are already suppressed for
                // this same game (it's current AND UPS is silent), return without doing anything.
                bool alreadySuppressed = _currentGameId == game.Id.ToString()
                    && !(_musicPlayer?.IsLoaded ?? false)
                    && !(_musicPlayer?.IsActive ?? false);
                if (alreadySuppressed)
                {
                    return;
                }

                // Genuine transition: fade out any current UPS track and stay silent. We deliberately fire NO state-change
                // events (OnPlaybackStateChanged/OnSongChanged/OnMusicStarted) — each such event synchronously drives
                // SpotifyControlService.Recompute, and the flood from repeated PlayGameMusic calls would freeze Playnite.
                // SpotifyControlService picks up SpotifyRadioMode via its own triggers (client events + timer), and Spotify
                // (the user's open app) keeps playing; UPS's only job here is to not play a competing game track.
                _fileLogger?.Debug($"SpotifyRadioMode: suppressing game music for {game.Name} — Spotify is the source");
                RememberTrackBeforeRadio(settings);
                _currentGameId = game.Id.ToString();
                _currentGame = game;
                if (_isInRadioMode) { _isInRadioMode = false; _lastRadioSongPath = null; }
                // A Manual pause paused UPS's own song (one from the Music Info Card), which stops here. Left in place it
                // kept UPS "paused", and SpotifyControlService holds Spotify paused while UPS is: Spotify stopped and Play
                // couldn't start it. Removed directly, not via RemovePauseSource, which would resume the outgoing song.
                if (_activePauseSources.Remove(PauseSource.Manual))
                    _fileLogger?.Debug("SpotifyRadioMode: dropped the Manual pause on the outgoing game song");
                if ((_musicPlayer?.IsLoaded ?? false) || (_musicPlayer?.IsActive ?? false))
                {
                    StopPreviewTimer();
                    CancelSongEndFade();
                    _fader?.FadeOutAndStop(() =>
                    {
                        _musicPlayer?.Close();
                        _currentSongPath = null;
                    });
                }
                // Clear the now-playing metadata so it doesn't stay stuck on the last game song while Spotify is the source
                // (and, critically, so turning radio OFF later re-reads a CLEARED SongMetadataService rather than republishing
                // the stale pre-radio song). OnMusicStopped is flood-safe here: SpotifyControlService subscribes to
                // OnPlaybackStateChanged/OnSongChanged (which we deliberately do NOT fire), NOT to OnMusicStopped — so this
                // clears metadata + refreshes icons without re-entering Recompute.
                OnMusicStopped?.Invoke(settings);
                return;
            }

            // Radio Mode: plays from the radio pool, but yields to installed games with their own music.
            if (settings?.RadioModeEnabled == true && !forceReload)
            {
                if (radioYieldsToSelectedGame)
                {
                    // Clearing radio state is what lets the radio RESTART when the user backs out to
                    // List view: that call re-enters this branch with !_isInRadioMode, so the
                    // StartRadioPlayback below fires again.
                    _fileLogger?.Debug($"RadioMode: yielding to selected game {game.Name} (PlayOnlyOnGameSelect, Details view)");
                    _isInRadioMode = false;
                    _lastRadioSongPath = null;
                    goto playNormal;
                }

                // Installed game with music overrides radio — fall through to normal playback
                if (settings?.MusicOnlyForInstalledGames == true && game.IsInstalled == true)
                {
                    var gameSongs = _fileService.GetAvailableSongs(game);
                    if (gameSongs.Count > 0)
                    {
                        _fileLogger?.Debug($"RadioMode: yielding to installed game {game.Name} ({gameSongs.Count} songs)");
                        _isInRadioMode = false;
                        _lastRadioSongPath = null;
                        goto playNormal;
                    }
                }

                if (_isPaused)
                {
                    _fileLogger?.Debug($"RadioMode: not starting — paused ({string.Join(", ", _activePauseSources)})");
                }
                else if (!_isInRadioMode || !IsPlaying)
                {
                    // Fall through rather than return when the radio cannot play. Returning here would
                    // turn "radio has nothing to play" into "nothing plays at all", because
                    // default music lives below this point.
                    if (!StartRadioPlayback(settings))
                    {
                        _isInRadioMode = false;
                        _lastRadioSongPath = null;
                        goto playNormal;
                    }
                }
                else
                {
                    _fileLogger?.Debug($"RadioMode: ignoring game switch to {game.Name} — radio continues");
                }
                return;
            }

            playNormal:

            // If we were in radio mode but settings changed, stop radio state
            if (_isInRadioMode)
            {
                _isInRadioMode = false;
                _lastRadioSongPath = null;
            }

            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var gameId = game.Id.ToString();
                var songs = _fileService.GetAvailableSongs(game);
                _fileLogger?.Debug(() => $"[Perf] PlayGameMusic: GetAvailableSongs took {sw.ElapsedMilliseconds}ms ({songs.Count} songs for {game.Name})");

                // Hover-settle interim: the coordinator asked for default music while a wait is
                // pending. It gates on Fullscreen itself, so no mode probe here.
                if (songs.Count > 0 && _forceDefaultInterim)
                {
                    _fileLogger?.Debug($"PlayGameMusic: hover-settle interim — clearing {songs.Count} game songs to play default music");
                    songs.Clear();
                }

                // INVARIANT (not a leak-patch): the override is a Fullscreen Welcome-Hub concept and must NEVER suppress game
                // music in Desktop, even when the flag is legitimately true. This is independent of the override's lifecycle
                // correctness; keep it permanently. Mode is resolved the same way as the PlayOnlyOnGameSelect block
                // below.
                bool isFullscreenMode = IsFullscreenMode();
                if (songs.Count > 0 && settings?.ForceDefaultMusicOverride == true)
                {
                    if (isFullscreenMode)
                    {
                        _fileLogger?.Debug($"PlayGameMusic: ForceDefaultMusicOverride active — clearing {songs.Count} game songs to play default music");
                        songs.Clear();
                    }
                    else
                    {
                        _fileLogger?.Debug("PlayGameMusic: ForceDefaultMusicOverride is true but mode is Desktop — ignoring (Fullscreen-only feature)");
                    }
                }

                // "Play Only on Game Select" — in Fullscreen List view, clear game songs to play default music.
                // Game music only plays when the user is in the Details view (explicitly selected a game).
                // Uses ActiveFullscreenView from the Playnite API — no button interception needed.
                bool clearedForListView = false;
                if (songs.Count > 0 && settings?.PlayOnlyOnGameSelect == true)
                {
                    var fsView = GetActiveFullscreenView();
                    _fileLogger?.Debug($"PlayGameMusic: PlayOnlyOnGameSelect check — FullscreenView={fsView}, Songs={songs.Count}");
                    if (fsView == FullscreenView.List)
                    {
                        _fileLogger?.Debug($"PlayGameMusic: PlayOnlyOnGameSelect — List view active, clearing {songs.Count} game songs for default music");
                        songs.Clear();
                        clearedForListView = true;
                    }
                }

                // Skip game-specific music for uninstalled games — fall through to default music.
                // forceReload bypasses this (used by Random Picker to preview uninstalled games).
                if (songs.Count > 0 && !forceReload && settings?.MusicOnlyForInstalledGames == true && game.IsInstalled != true)
                {
                    _fileLogger?.Info($"PlayGameMusic: {game.Name} is not installed, skipping game music (MusicOnlyForInstalledGames enabled)");
                    songs.Clear();
                }

                // Nostalgia Mode: skip game-specific music for games whose completion status
                // isn't in the allowed list — fall through to default music.
                if (songs.Count > 0 && !forceReload && settings?.NostalgiaMode == true
                    && settings.NostalgiaStatusIds?.Count > 0)
                {
                    bool statusMatches = settings.NostalgiaStatusIds.Contains(game.CompletionStatusId);
                    if (!statusMatches)
                    {
                        _fileLogger?.Info($"PlayGameMusic: {game.Name} completion status not in Nostalgia Mode filter, skipping game music");
                        songs.Clear();
                    }
                }

                // Game Property Filter: skip game-specific music if the game doesn't match
                // any of the selected platforms, genres, or sources (OR logic across all three).
                if (songs.Count > 0 && !forceReload && settings?.GamePropFilterEnabled == true)
                {
                    bool hasPlatformFilter = settings.GamePropFilterPlatformIds?.Count > 0;
                    bool hasGenreFilter = settings.GamePropFilterGenreIds?.Count > 0;
                    bool hasSourceFilter = settings.GamePropFilterSourceIds?.Count > 0;

                    // If no filters configured at all, don't block music
                    if (hasPlatformFilter || hasGenreFilter || hasSourceFilter)
                    {
                        bool matches = false;
                        if (hasPlatformFilter && game.PlatformIds != null)
                            matches = matches || game.PlatformIds.Any(id => settings.GamePropFilterPlatformIds.Contains(id));
                        if (hasGenreFilter && game.GenreIds != null)
                            matches = matches || game.GenreIds.Any(id => settings.GamePropFilterGenreIds.Contains(id));
                        if (hasSourceFilter && game.SourceId != Guid.Empty)
                            matches = matches || settings.GamePropFilterSourceIds.Contains(game.SourceId);

                        if (!matches)
                        {
                            _fileLogger?.Info($"PlayGameMusic: {game.Name} doesn't match Game Property Filter, skipping game music");
                            songs.Clear();
                        }
                    }
                }

                // Filter Mode: skip game-specific music when no Playnite filter preset is active.
                if (songs.Count > 0 && !forceReload && settings?.FilterModeEnabled == true && _filterActiveProvider != null)
                {
                    if (!_filterActiveProvider())
                    {
                        _fileLogger?.Info($"PlayGameMusic: {game.Name} — Filter Mode active but no filter preset applied, skipping game music");
                        songs.Clear();
                    }
                }

                // Game and default music each have their own "where it plays" setting. Game music off, or not allowed in
                // this mode, while default music is: skip game music so the default-music fallback below can fire. Without
                // this, a game with its own music folder swallows default music entirely.
                bool gameMusicAllowed = settings == null || settings.AllowsGameMusicInMode(isFullscreenMode);
                bool defaultMusicAllowed = settings?.AllowsDefaultMusicInMode(isFullscreenMode) == true;
                if (songs.Count > 0 && !gameMusicAllowed && defaultMusicAllowed)
                {
                    _fileLogger?.Info($"PlayGameMusic: {game.Name} — game music off in this mode, falling through to default music");
                    songs.Clear();
                }

                // Default music fallback when no game music found, only where default music is allowed in this mode.
                // Six sources driven by DefaultMusicSourceOption.
                // UseNativeMusicAsDefault kept in sync for backward compatibility.
                if (songs.Count == 0 && defaultMusicAllowed)
                {
                    // A source the user never finished configuring produces nothing, and default
                    // music is the last thing standing between an empty radio pool and total
                    // silence - so it must not be the second layer to fail quietly.
                    // Checked on every play, not only when a Quick Start profile is applied, since the
                    // source can be changed in settings afterwards.
                    //
                    // BundledPreset ships with the plugin and is the one source guaranteed to make
                    // sound on any install.
                    var effectiveDefaultSource = settings.DefaultMusicSourceOption;
                    if (!QuickStartProfiles.DefaultSourceIsUsable(settings))
                    {
                        _fileLogger?.Warn($"Default music source {settings.DefaultMusicSourceOption} is not configured (no path/selection). Using the bundled preset instead so this is not silence.");
                        effectiveDefaultSource = DefaultMusicSource.BundledPreset;

                        // Substituting silently would leave the user hearing music from a source they
                        // did not pick, with their real setting quietly dead - so say which setting,
                        // and say it where they are rather than only in a log they do not know exists.
                        _userWarning?.Invoke(
                            $"ups-default-source-unconfigured-{settings.DefaultMusicSourceOption}",
                            $"Your default music source is set to \"{DescribeDefaultSource(settings.DefaultMusicSourceOption)}\", " +
                            "but it has not been given anything to play yet. UniPlaySong is using the bundled preset " +
                            "instead so games without their own music are not silent." + Environment.NewLine + Environment.NewLine +
                            "Finish setting it up under UniPlaySong Settings → Library → Default Music, or pick a different source there.");
                    }

                    switch (effectiveDefaultSource)
                    {
                        // NativeTheme is deprecated; this legacy handler no-ops.
                        // Settings migration rewrites NativeTheme → BundledPreset on load, so this case should never fire. If
                        // hand-edited settings bypass the migration, adding nothing to `songs` results in silence (no default music)
                        // rather than a crash — user can fix by re-selecting a source in Settings → Playback.
#pragma warning disable CS0618
                        case DefaultMusicSource.NativeTheme:
#pragma warning restore CS0618
                            _fileLogger?.Warn("NativeTheme is deprecated since v1.5.0 — migration should have run on settings load. " +
                                              "If you see this, your settings file may have been hand-edited. " +
                                              "Pick a different source in Settings -> Playback.");
                            break;

                        case DefaultMusicSource.ActiveThemeMusic:
                            // A theme pack's music if one is applied, else the theme's own; re-checked on every play. A pack
                            // that swapped its music gives a new copy path, which plays as a new song (crossfade, from 0:00).
                            var themeMusicPath = _themeMusicProvider?.Invoke();
                            if (!string.IsNullOrWhiteSpace(themeMusicPath) && File.Exists(themeMusicPath))
                            {
                                _fileLogger?.Info($"No game music for {game.Name}, using active theme UPS audio: {Path.GetFileName(themeMusicPath)}");
                                if (_lastDefaultMusicPath != null &&
                                    !string.Equals(_lastDefaultMusicPath, themeMusicPath, StringComparison.OrdinalIgnoreCase))
                                    _defaultMusicPausedOnTime = default;
                                // Before songs.Add, so IsDefaultMusicPath() recognizes it downstream
                                _lastDefaultMusicPath = themeMusicPath;
                                songs.Add(themeMusicPath);
                            }
                            else
                            {
                                _fileLogger?.Warn("ActiveThemeMusic selected but UPS_BackgroundAudio.* not found in active theme. " +
                                                  "Theme dev must add the file, or user can run the copy helper in " +
                                                  "Settings -> Playback -> Active Theme Music.");
                            }
                            break;

                        case DefaultMusicSource.DeferToTrailerAudio:
                            // Extract and play the game's EML trailer audio as default music.
                            // Service returns null (→ silence) if no full trailer, FFmpeg
                            // unavailable, or extraction fails. Only reached for no-music games.
                            // NOTE: GetOrExtractAudio is intentionally synchronous. On a cache miss
                            // the first play of a game briefly blocks the UI while FFmpeg extracts
                            // (cached forever after). This is an accepted trade-off for this
                            // experimental feature; the setting's help text warns it "might be slow".
                            var trailerAudioPath = _trailerAudioService?.GetOrExtractAudio(game);
                            if (!string.IsNullOrWhiteSpace(trailerAudioPath) && File.Exists(trailerAudioPath))
                            {
                                _lastDefaultMusicPath = trailerAudioPath;
                                songs.Add(trailerAudioPath);
                                _fileLogger?.Info($"No game music for {game.Name}, using trailer audio: {Path.GetFileName(trailerAudioPath)}");
                            }
                            break;

                        case DefaultMusicSource.BundledPreset:
                            // GetEffectivePresetFilename returns session-random pick
                            // if RandomizeBundledTrackOnStartup is on, otherwise the manual pick.
                            var effectivePreset = BundledPresetService.GetEffectivePresetFilename(settings);
                            var presetPath = BundledPresetService.ResolvePresetPath(effectivePreset);
                            if (presetPath != null)
                            {
                                var pickSource = settings.RandomizeBundledTrackOnStartup ? "random session pick" : "user selection";
                                _fileLogger?.Info($"No game music for {game.Name}, using bundled preset ({pickSource}): {Path.GetFileName(presetPath)}");
                                songs.Add(presetPath);
                            }
                            else
                            {
                                _fileLogger?.Warn($"BundledPreset selected but preset file not found: {effectivePreset}");
                            }
                            break;

                        case DefaultMusicSource.CustomFolder:
                        case DefaultMusicSource.RandomGame:
                        case DefaultMusicSource.CustomRotation:
                        case DefaultMusicSource.CompletionStatusPool:
                            // "Continue same song" — reuse the previous default song even after
                            // switching to game music and back (session-persistent)
                            if (settings.DefaultMusicContinueSameSong &&
                                !string.IsNullOrWhiteSpace(_lastDefaultMusicPath) &&
                                File.Exists(_lastDefaultMusicPath))
                            {
                                _fileLogger?.Debug($"Continuing same default song: {Path.GetFileName(_lastDefaultMusicPath)}");
                                songs.Add(_lastDefaultMusicPath);
                            }
                            else if (_defaultSongPoolProvider != null)
                            {
                                var pool = _defaultSongPoolProvider(settings.DefaultMusicSourceOption, settings);
                                if (pool.Count > 0)
                                {
                                    var picked = pool[_random.Next(pool.Count)];
                                    _fileLogger?.Info($"No game music for {game.Name}, using {settings.DefaultMusicSourceOption}: {Path.GetFileName(picked)}");
                                    // Set _lastDefaultMusicPath BEFORE adding to songs so that
                                    // IsDefaultMusicPath() recognizes it as default music downstream.
                                    // Without this, the first pool-based song is treated as game music.
                                    _lastDefaultMusicPath = picked;
                                    songs.Add(picked);
                                }
                                else
                                {
                                    _fileLogger?.Warn($"{settings.DefaultMusicSourceOption} selected but no songs found in pool.");
                                }
                            }
                            break;

                        case DefaultMusicSource.Spotify:
                            // Spotify is the default-music source: there is no local file to play.
                            // Mark UPS as "in a default-music gap" so SpotifyControlService computes
                            // SpotifyActive=true and conducts the Spotify desktop app. UPS itself
                            // plays nothing. We set the flag and return early so the no-songs path below does not FadeOutAndStop+reset it.
                            // If Spotify is unavailable, SpotifyControlService leaves SpotifyActive false and UPS stays silent for this
                            // game (graceful — same as any default source with nothing to play).
                            _fileLogger?.Debug($"No game music for {game.Name}; Spotify is the default source — marking default-music gap (Spotify conducts).");
                            // Gracefully fade out UPS's own current track (if any) so Spotify becomes
                            // the only audio. Entering the gap from a game that HAD music would
                            // otherwise leave the prior song playing — this case returns early and
                            // never reaches the play path. We do NOT use FadeOutAndStop() here because
                            // its async completion callback nulls _currentGame and resets
                            // _isPlayingDefaultMusic=false, which would clobber the gap state below.
                            // Instead we fade the audio out via the fader and close the player in a
                            // callback that re-asserts the gap flags, so the order can't break the
                            // load-bearing invariant (IsPlayingDefaultMusic must end true).
                            CancelSongEndFade();
                            // Establish the default-music gap FLAGS synchronously (before any re-entrant PlayGameMusic), but defer the
                            // Spotify-resume trigger until UPS audio has finished fading out, so Spotify doesn't blast in over the
                            // still-fading game track. SpotifyControlService computes SpotifyActive=true from IsPlayingDefaultMusic;
                            // subsequent PlayGameMusic calls hit the SpotifyActive suppression guard and stay silent.
                            _currentGameId = gameId;
                            _currentGame = game;
                            _isPlayingDefaultMusic = true;
                            // Reuses OnPlaybackStateChanged (its other subscribers are read-only UI
                            // updaters) because setting _isPlayingDefaultMusic alone does not raise it.
                            if ((_musicPlayer?.IsLoaded ?? false) || (_musicPlayer?.IsActive ?? false))
                            {
                                StopPreviewTimer();
                                // Fade UPS's track out first; only when the fade-out completes do we close the player AND trigger the recompute
                                // that resumes Spotify — a clean handoff (UPS fades down, then Spotify comes in, no overlap). We do NOT use
                                // FadeOutAndStop()'s own callback semantics that null _currentGame / reset _isPlayingDefaultMusic, so the gap
                                // flags above survive (IsPlayingDefaultMusic must end true).
                                _fader?.FadeOutAndStop(() =>
                                {
                                    _musicPlayer?.Close();
                                    _currentSongPath = null;
                                    OnPlaybackStateChanged?.Invoke();
                                });
                            }
                            else
                            {
                                // Nothing audible to fade (entering the gap from another gap or at
                                // startup) — resume Spotify immediately.
                                OnPlaybackStateChanged?.Invoke();
                            }
                            return;

                        case DefaultMusicSource.CustomFile:
                        default:
                            if (!string.IsNullOrWhiteSpace(settings.DefaultMusicPath) &&
                                File.Exists(settings.DefaultMusicPath))
                            {
                                _fileLogger?.Info($"No game music for {game.Name}, using custom default: {Path.GetFileName(settings.DefaultMusicPath)}");
                                songs.Add(settings.DefaultMusicPath);
                            }
                            break;
                    }
                }
                
                _fileLogger?.Debug($"PlayGameMusic: {game.Name} (ID: {gameId}) - Found {songs.Count} songs, CurrentGameId: {_currentGameId ?? "null"}, CurrentSongPath: {_currentSongPath ?? "null"}");

                if (songs.Count == 0)
                {
                    _fileLogger?.Info($"No game music or default music available, stopping playback");
                    _currentGameId = gameId;
                    _currentGame = null;
                    FadeOutAndStop();
                    OnMusicStopped?.Invoke(settings);
                    return;
                }
                
                // Check if we have default music in the songs list
                bool hasDefaultMusic = settings?.EnableDefaultMusic == true && 
                    (songs.Any(s => IsDefaultMusicPath(s, settings)));
                
                // Game music off (or not allowed in this mode) and no default music to play instead: stop.
                if (settings != null && !gameMusicAllowed && !hasDefaultMusic)
                {
                    _fileLogger?.Info($"Game music off in this mode and no default music - stopping playback");
                    _currentGameId = gameId;
                    _currentGame = null;
                    FadeOutAndStop();
                    OnMusicStopped?.Invoke(settings);
                    return;
                }
                
                if (settings != null && !gameMusicAllowed && hasDefaultMusic)
                {
                    _fileLogger?.Info($"Game music off in this mode but default music is available - allowing default music to play");
                }
                
                // Calculate isNewGame BEFORE updating _currentGameId (critical - compare with PREVIOUS game ID)
                var previousGameId = _currentGameId;
                var isNewGame = previousGameId == null || previousGameId != gameId;

                // The song we are leaving, captured here because the isNewGame branch below nulls
                // _currentSongPath to force a fresh selection - long before the fade-out that reads
                // the position off the player. Reading _currentSongPath at that point yields null,
                // and a mark with no track is discarded, so resume would silently restart.
                var outgoingSongPath = _currentSongPath;

                // When PlayOnlyOnGameSelect cleared game songs because we're in List view, this call is a "prep" call that
                // plays default music until the user enters Details view. Skip updating _currentGameId so the subsequent
                // Details-view call still sees this game as "new" and the RandomizeOnEverySelect path can fire. Otherwise, the
                // first alphabetical game song plays every time (no randomization on Details-view entry).
                if (!clearedForListView)
                {
                    _currentGameId = gameId;
                    _currentGame = game;
                }

                // Update song count and notify UI for skip button visibility
                // Fire event if count changed, new game, or forceReload (after download)
                var newSongCount = songs.Count;
                var songCountChanged = _currentGameSongCount != newSongCount;
                _currentGameSongCount = newSongCount;
                if (songCountChanged || isNewGame || forceReload)
                {
                    _fileLogger?.Debug($"Song count updated: {newSongCount} songs (changed: {songCountChanged}, newGame: {isNewGame}, forceReload: {forceReload})");
                    OnSongCountChanged?.Invoke();
                }
                
                // If switching to new game, clear current song path to force new song selection.
                // EXCEPTION: Don't clear if current song is default music - preserve it when switching between games with no music.
                if (isNewGame && !_isCurrentSongDefaultMusic)
                {
                    _fileLogger?.Debug($"New game detected (previous: {previousGameId ?? "null"}, current: {gameId}), clearing current song path (was: {_currentSongPath ?? "null"})");
                    _currentSongPath = null;
                }
                else if (isNewGame && _isCurrentSongDefaultMusic)
                {
                    _fileLogger?.Debug($"New game detected but current song is default music - preserving to continue playback: {Path.GetFileName(_currentSongPath)}");
                }
                
                // Update settings for game music (important when switching from default music to game music)
                if (settings != null)
                {
                    _fadeInDuration = settings.FadeInDuration;
                    _fadeOutDuration = settings.FadeOutDuration;
                    _targetVolume = settings.MusicVolume / Constants.VolumeDivisor;
                    _fileLogger?.Debug($"PlayGameMusic: Updated settings (TargetVolume: {_targetVolume}, FadeInDuration: {_fadeInDuration}, FadeOutDuration: {_fadeOutDuration})");
                }

                // "Play Only on Game Select" — when the user enters Details view for a game they were just browsing in List
                // view, we're currently playing default music for THIS game. Treat that as a fresh selection for randomization
                // purposes: each Details-view entry is a deliberate act and should pick a new random song, even when the game
                // ID hasn't changed. Without this, repeat Details-entries for the same game would fall through to the
                // alphabetical FirstOrDefault() branch in SelectSongToPlay. radioYieldsToSelectedGame covers the radio
                // equivalent: while browsing, the RADIO is the ambient layer (not default music), so _isPlayingDefaultMusic is
                // false and this would otherwise never arm.
                // Entering Details from radio is the same deliberate act, so randomize. RandomizeOnEverySelect still gates the
                // actual pick inside SelectSongToPlay.
                bool forceRandomizeOnDetailsEntry =
                    ((_isPlayingDefaultMusic && _currentGameId == gameId) || radioYieldsToSelectedGame)
                    && songs.Count > 1
                    && !clearedForListView;

                string songToPlay = SelectSongToPlay(game, songs, isNewGame, forceRandomizeOnDetailsEntry);

                if (string.IsNullOrWhiteSpace(songToPlay) || !File.Exists(songToPlay))
                {
                    _fileLogger?.Warn($"Song not found: {songToPlay}");
                    FadeOutAndStop();
                    return;
                }

                // Emulated formats have no SDL2 decoder. The switch replaces this service with one on
                // the NAudio player and plays the file there; it is sticky, so later songs ride it too.
                if (Audio.EmulatedFormats.Contains(Path.GetExtension(songToPlay)) && !(_musicPlayer is NAudioMusicPlayer))
                {
                    _fileLogger?.Info($"Emulated format ({Path.GetExtension(songToPlay)}), requesting NAudio player switch");
                    OnNeedsPlayerSwitch?.Invoke(songToPlay);
                    return;
                }

                // PNS PATTERN: Check if this is default music (native or custom).
                // UseNativeMusicAsDefault and DefaultMusicPath are mutually exclusive at playback time.
                bool isDefaultMusic = IsDefaultMusicPath(songToPlay, settings);

                // Captured HERE, before the Spotify-gap reset a few lines below clears
                // _isPlayingDefaultMusic. The fade-out block further down needs to know whether
                // default music was playing on the way in, so it can bank its position before
                // Close() wipes it; read there, the flag is already reset and default music
                // would restart from zero every time a game's own track takes over.
                bool wasPlayingDefaultOnEntry = _isPlayingDefaultMusic && _isCurrentSongDefaultMusic;

                // Bank the outgoing track's position HERE, before any branch below returns.
                //
                // Leaving a game FOR default music takes the isDefaultMusic branch, and every exit from
                // that branch returns early. Reading it once, up front, is the only placement that
                // covers every route out of this method.
                RememberOutgoingSongPosition(outgoingSongPath, settings, wasPlayingDefaultOnEntry);

                // A real game track is about to play → we are NOT in a default-music gap. Reset the flag unconditionally
                // here. The later reset (in the shouldFadeOut block) is gated on UPS's own player being active, which is FALSE
                // when the previous "default music" was a Spotify gap (UPS's player was closed while Spotify played). Without
                // this, _isPlayingDefaultMusic would stay true after a Spotify-gap → game-with-music switch, so
                // SpotifyControlService would keep Spotify active and playing over the game's music.
                if (!isDefaultMusic)
                {
                    bool wasSpotifyGap = _isPlayingDefaultMusic && settings?.SpotifyActive == true;
                    _isPlayingDefaultMusic = false;
                    // A real game track is taking over from a Spotify gap. Spotify is the OUTGOING
                    // source, so pause it INSTANTLY (before the game track fades in) rather than
                    // letting it stay audible during the fade-in or wait for the 7s safety timer.
                    // Firing OnPlaybackStateChanged now makes SpotifyControlService recompute
                    // immediately: SpotifyActive→false → it pauses Spotify at once. (Asymmetric with
                    // entering the gap, where Spotify is incoming and waits for UPS's fade-out.)
                    if (wasSpotifyGap) OnPlaybackStateChanged?.Invoke();
                }

                if (isDefaultMusic)
                {
                    _fileLogger?.Debug($"Playing default music: {Path.GetFileName(songToPlay)} (CurrentSongPath: {_currentSongPath ?? "null"}, IsPlayingDefaultMusic: {_isPlayingDefaultMusic}, IsLoaded: {_musicPlayer?.IsLoaded}, IsActive: {IsPlaying})");
                    
                    // Check if default music is already playing - if so, continue (preserve position).
                    // Handles switching between games with no music (both use default music).
                    // Use case-insensitive path comparison to handle path variations (native music file paths).
                    if (string.Equals(_currentSongPath, songToPlay, StringComparison.OrdinalIgnoreCase) &&
                        _isPlayingDefaultMusic &&
                        _musicPlayer?.IsLoaded == true &&
                        string.Equals(_musicPlayer.Source, songToPlay, StringComparison.OrdinalIgnoreCase) &&
                        IsPlaying)
                    {
                        _fileLogger?.Debug($"Default music already playing - continuing: {Path.GetFileName(songToPlay)}");
                        return;
                    }
                    
                    // Check if default music is paused (from switching to game music) - resume from saved position.
                    // Use case-insensitive path comparison to handle path variations (native music file paths).
                    if (string.Equals(_currentSongPath, songToPlay, StringComparison.OrdinalIgnoreCase) && 
                        _isPaused && 
                        string.Equals(_lastDefaultMusicPath, songToPlay, StringComparison.OrdinalIgnoreCase) &&
                        _musicPlayer?.IsLoaded == true &&
                        string.Equals(_musicPlayer.Source, songToPlay, StringComparison.OrdinalIgnoreCase))
                    {
                        _fileLogger?.Debug($"Default music is paused - resuming from position: {_defaultMusicPausedOnTime.TotalSeconds:F2}s");
                        RemovePauseSource(PauseSource.DefaultMusicPreservation);
                        _isPlayingDefaultMusic = true;
                        return;
                    }
                    
                    // Switching from game music to default music - use Switch() for proper fade-out
                    if (_musicPlayer?.IsActive == true || _musicPlayer?.IsLoaded == true)
                    {
                        // Only fade out if it's not already the default music
                        // Use case-insensitive path comparison to handle path variations (native music file paths)
                        if (!string.Equals(_currentSongPath, songToPlay, StringComparison.OrdinalIgnoreCase))
                        {
                            _fileLogger?.Debug($"Switching from game music to default music: {Path.GetFileName(songToPlay)}");
                            
                            _fader.Switch(
                                // The hover-settle bridge ducks the abandoned track fast so the
                                // ambient arrives almost immediately; every other route to default
                                // music keeps the configured fade.
                                fadeOutOverride: _forceDefaultInterim
                                    ? (double?)Constants.HoverBridgeFadeOutSeconds : null,
                                stopAction: () =>
                                {
                                    StopPreviewTimer();
                                    CancelSongEndFade();
                                    _musicPlayer.Close();
                                    _currentSongPath = null;
                                    ClearAllPauseSources();
                                },
                                preloadAction: () =>
                                {
                                    SchedulePreload(songToPlay);
                                },
                                playAction: () =>
                                {
                                    _musicPlayer.Load(songToPlay);
                                    _musicPlayer.Volume = 0;
                                    // Set _lastDefaultMusicPath BEFORE _currentSongPath so the
                                    // setter's IsDefaultMusicPath() check recognizes it as default music
                                    _lastDefaultMusicPath = songToPlay;
                                    _isPlayingDefaultMusic = true;
                                    _currentSongPath = songToPlay;
                                    ClearAllPauseSources();
                                    _songStartTime = DateTime.MinValue;

                                    if (_isPaused)
                                    {
                                        _fileLogger?.Debug($"Loaded default music (manual pause active): {Path.GetFileName(songToPlay)}");
                                        OnMusicStarted?.Invoke(settings);
                                        return;
                                    }

                                    // Off means default music restarts each time it takes over.
                                    var defaultStart = (_currentSettings ?? settings)?.ResumeDefaultMusicPosition == false
                                        ? TimeSpan.Zero
                                        : _defaultMusicPausedOnTime;
                                    StartDefaultMusicAfterTrailerDelay(songToPlay, settings, () =>
                                    {
                                        _musicPlayer.Volume = 0;
                                        _musicPlayer.Play(defaultStart);
                                        _fader.FadeIn();
                                    }, startsNow: () => _musicPlayer.Play(defaultStart));
                                    _fileLogger?.Debug($"Playing default music at position {defaultStart.TotalSeconds:F2}s");
                                    OnMusicStarted?.Invoke(settings);
                                }
                            );
                            return;
                        }
                    }
                    
                    ResumeDefaultMusic(songToPlay, settings);
                    _currentSongPath = songToPlay;
                    return;
                }

                // Skip if same song already playing for same game (but always switch if it's a new game).
                // Use case-insensitive path comparison to handle path variations (native music file paths).
                if (!forceReload && !isNewGame && string.Equals(_currentSongPath, songToPlay, StringComparison.OrdinalIgnoreCase) && IsPlaying)
                {
                    _fileLogger?.Debug($"Same song playing for same game, skipping: {Path.GetFileName(songToPlay)}");
                    return;
                }

                // PNS PATTERN: If switching from default music to game music, save position BEFORE fading out.
                //
                // Uses the value captured on entry, not a fresh read. Reading the flags here gives
                // the wrong answer whenever the incoming track is game music, because the
                // Spotify-gap guard above has already set _isPlayingDefaultMusic to false by then -
                // which is precisely the case this branch exists to handle.
                bool wasDefaultMusic = wasPlayingDefaultOnEntry;
                
                if (isNewGame)
                {
                    _fileLogger?.Debug($"New game detected (previous: {previousGameId ?? "null"}, current: {gameId}), switching to: {Path.GetFileName(songToPlay)}");
                }

                var newSongPath = songToPlay;

                // Where this game's own track should start. Zero unless the same track is being
                // picked up again, which is every case with the setting off.
                bool resumeEnabled = (_currentSettings ?? settings)?.ResumeGameMusicPosition == true;
                var resumeFrom = TimeSpan.Zero;
                if (resumeEnabled && !isDefaultMusic && !string.IsNullOrEmpty(newSongPath))
                {
                    GameMusicResumePolicy.Mark mark;
                    _songResumeMarks.TryGetValue(newSongPath, out mark);
                    resumeFrom = GameMusicResumePolicy.ResumeFrom(true, newSongPath, mark);
                    if (resumeFrom > TimeSpan.Zero)
                    {
                        _fileLogger?.Debug($"Resuming {Path.GetFileName(newSongPath)} at {resumeFrom.TotalSeconds:F2}s");
                    }
                }

                bool shouldFadeOut = (_musicPlayer?.IsActive == true || _musicPlayer?.IsLoaded == true) &&
                                     _currentSongPath != newSongPath;

                if (shouldFadeOut)
                {
                    // Save default music position if switching from default to game music
                    if (wasDefaultMusic && !isDefaultMusic)
                    {
                        _defaultMusicPausedOnTime = _musicPlayer.CurrentTime ?? default;
                        _fileLogger?.Debug($"Switching from default to game music. Saved position: {_defaultMusicPausedOnTime.TotalSeconds:F2}s");
                        _isPlayingDefaultMusic = false;
                    }


                    _fileLogger?.Debug($"Switching to: {Path.GetFileName(newSongPath)}");

                    // Fire song changed early so UI can update immediately (before fade completes)
                    OnSongChanged?.Invoke(newSongPath);

                    _fader.Switch(
                        stopAction: () =>
                        {
                            StopPreviewTimer();
                            CancelSongEndFade();
                            _musicPlayer.Close();
                            _currentSongPath = null;
                            ClearAllPauseSources();
                        },
                        preloadAction: () =>
                        {
                            SchedulePreload(newSongPath);
                        },
                        playAction: () =>
                        {
                            var loadSw = System.Diagnostics.Stopwatch.StartNew();
                            _musicPlayer.Load(newSongPath);
                            var loadMs = loadSw.ElapsedMilliseconds;
                            _musicPlayer.Volume = 0;
                            _currentSongPath = newSongPath;
                            ClearAllPauseSources();

                            if (_isPaused)
                            {
                                _fileLogger?.Debug($"Loaded (manual pause active): {Path.GetFileName(newSongPath)}");
                                OnMusicStarted?.Invoke(settings);
                                return;
                            }

                            if (resumeFrom > TimeSpan.Zero) _musicPlayer.Play(resumeFrom);
                            else _musicPlayer.Play();
                            MarkSongStart();
                            loadSw.Stop();
                            _fileLogger?.Debug(() => $"[Perf] SongSwitch: Load={loadMs}ms, Total={loadSw.ElapsedMilliseconds}ms, File={Path.GetFileName(newSongPath)}");
                            OnMusicStarted?.Invoke(settings);
                        }
                    );
                }
                else if (_isPaused && wasDefaultMusic)
                {
                    _fileLogger?.Debug($"Switching from paused default to game music: {Path.GetFileName(newSongPath)}");

                    _musicPlayer?.Close();
                    _currentSongPath = null;
                    ClearAllPauseSources();

                    _musicPlayer.Load(newSongPath);
                    _musicPlayer.Volume = 0;
                    _currentSongPath = newSongPath;

                    if (_isPaused)
                    {
                        _fileLogger?.Debug($"Loaded (manual pause active): {Path.GetFileName(newSongPath)}");
                        OnMusicStarted?.Invoke(settings);
                    }
                    else
                    {
                        if (resumeFrom > TimeSpan.Zero) _musicPlayer.Play(resumeFrom);
                        else _musicPlayer.Play();
                        MarkSongStart();
                        _fader.FadeIn();
                        _fileLogger?.Debug($"Playing game music (from paused default): {Path.GetFileName(newSongPath)}");
                        OnMusicStarted?.Invoke(settings);
                    }
                }
                else
                {
                    _fileLogger?.Debug($"Initial playback with fade-in: {Path.GetFileName(newSongPath)}");

                    _currentSongPath = null;

                    StartWithFadeIn(newSongPath, settings, resumeFrom);
                }
            }
            catch (Exception ex)
            {
                _errorHandler?.HandleError(
                    ex,
                    context: $"playing music for game '{game?.Name}'",
                    showUserMessage: false
                );
                _fileLogger?.Error($"Error: {ex.Message}", ex);
            }
        }

        // Stops every timer this service owns, at application exit and before ReplacePlayer swaps the backend.
        // A started DispatcherTimer still ticking would keep driving a player that has been disposed.
        public void Shutdown()
        {
            try
            {
                System.Threading.Interlocked.Increment(ref _playbackGeneration);

                // Banks whatever was playing. This runs both at application exit and whenever the
                // backend is swapped (Live Effects toggled), so a song playing across a swap is
                // recorded as two spans rather than one - the total time stays right, which is the
                // figure that matters.
                _listening?.Abandon();

                StopPreviewTimer();
                CancelSongEndFade();
                _crossfadeCoordinator?.Cancel();
                _fader?.CancelFade();

                _fileLogger?.Debug("MusicPlaybackService: shutdown — timers stopped");
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"MusicPlaybackService shutdown error: {ex.Message}", ex);
            }
        }

        public void Stop()
        {
            try
            {
                System.Threading.Interlocked.Increment(ref _playbackGeneration);
                DropRequestedFile();
                // Banked before Close() below wipes the player's Source - and as an early exit,
                // because nothing about a stop says the track had finished.
                _listening?.Abandon();
                _crossfadeCoordinator?.Cancel();
                StopPreviewTimer();
                CancelSongEndFade();
                _musicPlayer?.Stop();
                _musicPlayer?.Close();
                _currentSongPath = null;
                _currentGameId = null;
                _currentGame = null;
                ClearAllPauseSources();

                _isPlayingDefaultMusic = false;
                _lastDefaultMusicPath = null;
                _defaultMusicPausedOnTime = default;

                _songStartTime = DateTime.MinValue;
            }
            catch (Exception ex)
            {
                _errorHandler?.HandleError(
                    ex,
                    context: "stopping music playback",
                    showUserMessage: false
                );
            }
        }

        private void FadeOutAndStop()
        {
            System.Threading.Interlocked.Increment(ref _playbackGeneration);
            DropRequestedFile();
            CancelSongEndFade();
            bool playerActive = (_musicPlayer?.IsLoaded ?? false) || (_musicPlayer?.IsActive ?? false);

            if (playerActive)
            {
                StopPreviewTimer();
                CancelSongEndFade();
                // Banked at the START of the fade, not in the callback below. The callback runs a
                // second or more later, after Close() has already wiped the track it belonged to.
                _listening?.Abandon();
                _fader.FadeOutAndStop(() =>
                {
                    _musicPlayer?.Close();
                    _currentSongPath = null;
                    _currentGameId = null;
                    _currentGame = null;
                    ClearAllPauseSources();

                    _isPlayingDefaultMusic = false;
                    _lastDefaultMusicPath = null;
                    _defaultMusicPausedOnTime = default;

                    _songStartTime = DateTime.MinValue;
                });
            }
            else
            {
                Stop();
            }
        }

        public void Pause()
        {
            if (_musicPlayer?.IsLoaded == true)
            {
                bool wasPlaying = !_isPaused;
                StopPreviewTimer();
                CancelSongEndFade();
                _fileLogger?.Debug("Pause: Calling fader.Pause()");
                _fader?.Pause();
                _activePauseSources.Add(PauseSource.Manual);

                // Fire event if state changed from playing to paused
                if (wasPlaying)
                {
                    OnPlaybackStateChanged?.Invoke();
                }
            }
        }

        public void Resume()
        {
            if (_musicPlayer?.IsLoaded == true)
            {
                bool wasPaused = _isPaused;
                _fileLogger?.Debug("Resume: Calling fader.Resume()");
                _activePauseSources.Remove(PauseSource.Manual);

                // Only resume fader and fire event if all pause sources are cleared
                if (wasPaused && !_isPaused)
                {
                    _fader?.Resume();
                    OnPlaybackStateChanged?.Invoke();
                }
            }
        }

        public void PauseImmediate()
        {
            if (_musicPlayer?.IsLoaded == true && _musicPlayer.IsActive)
            {
                _fader?.CancelFade();
                _musicPlayer.Pause();
                _activePauseSources.Add(PauseSource.Manual);
            }
        }

        public void ResumeImmediate()
        {
            if (_musicPlayer?.IsLoaded == true)
            {
                _activePauseSources.Remove(PauseSource.Manual);
                if (!_isPaused)
                {
                    _musicPlayer.Resume();
                    _musicPlayer.Volume = _targetVolume * _volumeMultiplier * Audible;
                }
            }
        }

        // Pauses main music instantly for jingle playback (dedicated Jingle pause source).
        public void PauseForJingle()
        {
            if (_musicPlayer?.IsLoaded == true)
            {
                _fader?.CancelFade();
                _musicPlayer.Volume = 0;  // Silence immediately (NAudio logical pause doesn't mute)
                _musicPlayer.Pause();
            }
            // Always add source so ResumeFromJingle knows to fade back in
            _activePauseSources.Add(PauseSource.Jingle);
        }

        // Resumes music after jingle ends with a smooth fade-in. For GME, Resume is async (gme_seek can take seconds on
        // a long track); the onReady callback defers FadeIn until the seek completes and the mixer input is back, so
        // the fade-in ramp actually corresponds to audible audio instead of ramping volume against a silent mixer.
        public void ResumeFromJingle()
        {
            _activePauseSources.Remove(PauseSource.Jingle);
            if (!_isPaused && _musicPlayer?.IsLoaded == true)
            {
                _musicPlayer.Volume = 0;
                _musicPlayer.Resume(onReady: () => _fader?.FadeIn());
            }
        }

        public List<string> GetAvailableSongs(Game game)
        {
            return _fileService?.GetAvailableSongs(game) ?? new List<string>();
        }

        public void RefreshSongCount()
        {
            if (_currentGame == null) return;

            var songs = _fileService?.GetAvailableSongs(_currentGame) ?? new List<string>();
            var newCount = songs.Count;

            if (_currentGameSongCount != newCount)
            {
                _fileLogger?.Info($"RefreshSongCount: Song count changed from {_currentGameSongCount} to {newCount}");
                _currentGameSongCount = newCount;
                OnSongCountChanged?.Invoke();
            }
        }

        public void SkipToNextSong()
        {
            _listening?.Skip(); // banked before the next song starts (Begin would otherwise bank it as an ordinary change)
            _crossfadeCoordinator?.Cancel();

            // Also tear down any in-flight crossfade on the player side. The coordinator cancel above only stops polling;
            // if the crossfade has already fired, the secondary input is live in the mixer and needs explicit cleanup
            // before we load a new song — otherwise the secondary keeps ramping over the new song.
            if (_musicPlayer is NAudioMusicPlayer naudioForSkip)
            {
                naudioForSkip.CancelCrossfade();
            }

            if (_requestedFile != null)
            {
                RemovePauseSource(Models.PauseSource.Manual);
                EndRequestedFile();
                return;
            }

            // Radio Mode: skip within the radio pool
            if (_isInRadioMode && _currentSettings?.RadioModeEnabled == true && _radioSongPoolProvider != null)
            {
                RemovePauseSource(Models.PauseSource.Manual);
                StartRadioPlayback(_currentSettings);
                return;
            }

            // Pool-based default music: skip within the default music pool
            if (IsPlayingPoolBasedDefault && _defaultSongPoolProvider != null)
            {
                var pool = _defaultSongPoolProvider(_currentSettings.DefaultMusicSourceOption, _currentSettings);
                if (pool.Count < 2)
                {
                    _fileLogger?.Info($"SkipToNextSong: Only {pool.Count} song(s) in default pool, cannot skip");
                    return;
                }

                string nextSong = PickRandomOther(pool, _currentSongPath);

                _fileLogger?.Info($"SkipToNextSong (default pool): '{Path.GetFileName(_currentSongPath)}' → '{Path.GetFileName(nextSong)}'");
                _previousSongPath = _currentSongPath;
                _lastDefaultMusicPath = nextSong;

                bool wasPaused = _isPaused;
                RemovePauseSource(Models.PauseSource.Manual);

                if (wasPaused)
                {
                    _musicPlayer?.Load(nextSong);
                    _musicPlayer?.Play();
                    _fader?.FadeIn();
                    MarkSongStart();
                    _currentSongPath = nextSong;
                    OnPlaybackStateChanged?.Invoke();
                }
                else
                {
                    OnSongChanged?.Invoke(nextSong);
                    _fader?.Switch(
                        stopAction: () => { _musicPlayer?.Close(); },
                        preloadAction: () => { SchedulePreload(nextSong); },
                        playAction: () =>
                        {
                            _musicPlayer?.Load(nextSong);
                            _musicPlayer?.Play();
                            MarkSongStart();
                            _currentSongPathBacking = nextSong;
                            OnPlaybackStateChanged?.Invoke();
                        }
                    );
                }
                return;
            }

            if (_currentGame == null)
            {
                _fileLogger?.Info("SkipToNextSong: No current game, cannot skip");
                return;
            }

            var songs = _fileService?.GetAvailableSongs(_currentGame) ?? new List<string>();
            if (songs.Count < 2)
            {
                _fileLogger?.Info($"SkipToNextSong: Only {songs.Count} song(s) available, cannot skip");
                return;
            }

            // Select random song, avoiding current song
            string nextGameSong = PickRandomOther(songs, _currentSongPath);

            _fileLogger?.Info($"SkipToNextSong: Skipping from '{Path.GetFileName(_currentSongPath)}' to '{Path.GetFileName(nextGameSong)}'");

            _previousSongPath = _currentSongPath;

            // Skipping is an explicit user action — clear manual pause so the new song plays
            bool gamePaused = _isPaused;
            RemovePauseSource(Models.PauseSource.Manual);

            if (gamePaused)
            {
                // Already silent — skip the fade and load immediately
                _musicPlayer?.Load(nextGameSong);
                _musicPlayer?.Play();
                _fader?.FadeIn();
                MarkSongStart();
                _currentSongPath = nextGameSong;
                OnPlaybackStateChanged?.Invoke();
            }
            else
            {
                // Fire song changed early so UI (Now Playing text, visualizer) updates immediately
                OnSongChanged?.Invoke(nextGameSong);

                // Playing — use Switch() for smooth crossfade with preloading
                _fader?.Switch(
                    stopAction: () =>
                    {
                        _musicPlayer?.Close();
                    },
                    preloadAction: () =>
                    {
                        SchedulePreload(nextGameSong);
                    },
                    playAction: () =>
                    {
                        _musicPlayer?.Load(nextGameSong);
                        _musicPlayer?.Play();
                        MarkSongStart();
                        _currentSongPathBacking = nextGameSong; // Set backing field directly (OnSongChanged already fired)
                        OnPlaybackStateChanged?.Invoke();
                    }
                );
            }
        }

        public void RestartCurrentSong()
        {
            if (_musicPlayer?.IsLoaded != true || string.IsNullOrEmpty(_currentSongPath)) return;

            _crossfadeCoordinator?.Cancel();

            // Also tear down any in-flight crossfade on the player side. The coordinator cancel above only stops polling;
            // if the crossfade has already fired, the secondary input is live in the mixer and needs explicit cleanup
            // before we load a new song — otherwise the secondary keeps ramping over the new song.
            if (_musicPlayer is NAudioMusicPlayer naudioForRestart)
            {
                naudioForRestart.CancelCrossfade();
            }

            _fileLogger?.Debug($"RestartCurrentSong: Restarting '{Path.GetFileName(_currentSongPath)}'");

            // Restarting is an explicit user action — clear manual pause so it plays
            RemovePauseSource(Models.PauseSource.Manual);

            _musicPlayer.Play(TimeSpan.Zero);
            MarkSongStart();
        }

        public void SetVolume(double volume)
        {
            _targetVolume = Math.Max(0.0, Math.Min(1.0, volume));

            if (_musicPlayer != null && !_isPaused && _musicPlayer.IsActive)
            {
                _musicPlayer.Volume = _targetVolume * _volumeMultiplier * _idleVolumeMultiplier * Audible;
            }
        }

        public double GetVolume() => _targetVolume;

        public void SetVolumeMultiplier(double multiplier)
        {
            _volumeMultiplier = Math.Max(0.0, Math.Min(1.0, multiplier));

            // Handed to the external (Spotify effects) input separately: it lives on the output
            // mixer, past the master fader the write below drives, so nothing else carries this to
            // it. Unconditional - that input plays while the game player is idle, which is precisely
            // when the guard below is false.
            if (_musicPlayer is NAudioMusicPlayer externalHost)
                externalHost.ExternalVolumeMultiplier = _volumeMultiplier;

            if (_musicPlayer != null && !_isPaused && _musicPlayer.IsActive)
            {
                _musicPlayer.Volume = _targetVolume * _volumeMultiplier * _idleVolumeMultiplier * Audible;
            }
        }

        public void SetIdleVolumeMultiplier(double multiplier)
        {
            _idleVolumeMultiplier = Math.Max(0.0, Math.Min(1.0, multiplier));

            if (_musicPlayer != null && !_isPaused && _musicPlayer.IsActive)
            {
                _musicPlayer.Volume = _targetVolume * _volumeMultiplier * _idleVolumeMultiplier * Audible;
            }
        }

        public void SetDefaultSongPoolProvider(Func<DefaultMusicSource, UniPlaySongSettings, List<string>> provider)
        {
            _defaultSongPoolProvider = provider;
        }

        public void SetThemeMusicProvider(Func<string> provider)
        {
            _themeMusicProvider = provider;
        }

        // Theme-fired (playnite://uniplaysong/reloadthememusic) after a theme pack swaps its music.
        // Only acts while theme music is the default music playing now; otherwise the next play picks it up.
        public void ReloadThemeMusic()
        {
            var settings = _currentSettings;
            if (!_isPlayingDefaultMusic || _currentGame == null ||
                settings?.DefaultMusicSourceOption != DefaultMusicSource.ActiveThemeMusic)
                return;
            _fileLogger?.Info("ReloadThemeMusic: re-checking the theme's music");
            PlayGameMusic(_currentGame, settings);
        }

        public void SetFilterActiveProvider(Func<bool> provider)
        {
            _filterActiveProvider = provider;
        }

        // Names the source the way the settings UI does, so the warning points at something the user
        // can actually find.
        private static string DescribeDefaultSource(DefaultMusicSource source)
        {
            switch (source)
            {
                case DefaultMusicSource.CustomFile: return "a specific file";
                case DefaultMusicSource.CustomFolder: return "a folder of your own";
                case DefaultMusicSource.CustomRotation: return "a rotation of chosen games";
                case DefaultMusicSource.CompletionStatusPool: return "music from games by completion status";
                default: return source.ToString();
            }
        }

        public void SetUserWarningHandler(Action<string, string> handler)
        {
            _userWarning = handler;
        }

        // Injected the same way as the warning handler: this service has no window to read, and the
        // host does. Called immediately before a window-state source is allowed to refuse playback.
        public void SetWindowStateVerifier(Action verifier)
        {
            _windowStateVerifier = verifier;
        }

        public void SetRadioSongPoolProvider(Func<RadioMusicSource, UniPlaySongSettings, List<string>> provider)
        {
            _radioSongPoolProvider = provider;
        }

        // Picks a song from the radio pool and starts playing it.
        // Called on first game selection after Radio Mode is enabled, and on song-end auto-advance.
        // Returns false when the radio could not start, so the caller can fall through to normal
        // playback instead of returning into silence. That keeps the Jukebox Quick Start profile's
        // safety net working: it leaves default music ON so an empty radio pool still produces sound.
        public bool StartRadioPlayback(UniPlaySongSettings settings)
        {
            // Spotify is the radio source → UPS plays no pool; SpotifyControlService conducts Spotify.
            // Defensive: PlayGameMusic's SpotifyRadioMode suppression branch already returns before
            // reaching here on the normal path, but guard any other caller (auto-advance/OnMediaEnded).
            if (settings?.RadioMusicSource == RadioMusicSource.Spotify)
            {
                _fileLogger?.Debug("StartRadioPlayback: source is Spotify — not starting a UPS pool.");
                return true;   // Spotify IS playing; UPS staying quiet is correct, not a failure.
            }

            // Radio draws from pools rather than being game or default music, so it plays only where one of those is on
            // and allowed in this mode. Every way radio starts (startup, toggles, PlayGameMusic, auto-advance) comes
            // through here; PlayGameMusic's fallback for false is mode-gated the same way, so this means silence.
            if (settings != null && !settings.AllowsAnyMusicInMode(IsFullscreenMode()))
            {
                _fileLogger?.Debug("StartRadioPlayback: neither game nor default music is allowed in this mode — not starting.");
                return false;
            }

            // Radio started at Playnite startup never goes through PlayGameMusic, so record the settings here too: Next,
            // crossfade and the radio play-through guard all read them.
            if (settings != null) _currentSettings = settings;

            if (_radioSongPoolProvider == null)
            {
                _fileLogger?.Warn("RadioMode: no pool provider registered, cannot start radio");
                return false;
            }

            var pool = _radioSongPoolProvider(settings.RadioMusicSource, settings);
            if (pool == null || pool.Count == 0)
            {
                _fileLogger?.Warn($"RadioMode: pool empty for source {settings.RadioMusicSource}. Falling back to default music so this is not silence.");
                return false;
            }

            string nextSong = TakeNextRadioSong(pool, settings.RadioMusicSource, _lastRadioSongPath);

            _fileLogger?.Info($"RadioMode: starting — {System.IO.Path.GetFileName(nextSong)} (source: {settings.RadioMusicSource})");
            RememberTrackBeforeRadio(settings);
            _previousSongPath = _currentSongPath;

            // Smooth transition: if music is currently playing, fade out then fade in the new song
            if (_musicPlayer?.IsActive == true && !string.Equals(_currentSongPath, nextSong, StringComparison.OrdinalIgnoreCase))
            {
                // Set radio state before switch to prevent re-entry during fade
                _isInRadioMode = true;
                _lastRadioSongPath = nextSong;
                OnSongChanged?.Invoke(nextSong);

                _fader.Switch(
                    stopAction: () =>
                    {
                        StopPreviewTimer();
                        CancelSongEndFade();
                        _musicPlayer.Close();
                        _currentSongPath = null;
                        ClearAllPauseSources();
                    },
                    preloadAction: () =>
                    {
                        SchedulePreload(nextSong);
                    },
                    playAction: () =>
                    {
                        _musicPlayer.Load(nextSong);
                        _musicPlayer.Volume = 0;
                        _musicPlayer.Play();
                        _lastDefaultMusicPath = nextSong;
                        _isPlayingDefaultMusic = true;
                        _currentSongPath = nextSong;
                        ClearAllPauseSources();
                        MarkSongStart();
                    });
            }
            else
            {
                // Cold start: no music playing, start immediately
                _isInRadioMode = true;
                _lastRadioSongPath = nextSong;
                _lastDefaultMusicPath = nextSong;
                _isPlayingDefaultMusic = true;
                LoadAndPlayFile(nextSong);
                _currentSongPath = nextSong;
                MarkSongStart();
            }

            return true;
        }

        // A song picked by name (the Music Info Card's song list). SelectSongToPlay plays it once, ahead of every
        // other rule; PlayGameMusic does the rest, so a pick for another game switches games like a selection would.
        private string _requestedSong;

        public void PlaySong(Game game, string songPath)
        {
            if (game == null || string.IsNullOrEmpty(songPath)) return;
            _fileLogger?.Info($"PlaySong: '{Path.GetFileName(songPath)}' for {game.Name}");
            _requestedSong = songPath;
            RemovePauseSource(Models.PauseSource.Manual); // an explicit pick, like Skip
            PlayGameMusic(game, _currentSettings, forceReload: true);
            _requestedSong = null; // unused (e.g. radio kept playing): never leak into a later selection
        }

        private string _requestedFile;    // set while a file asked for by path is the current song (PlayFile)
        private Game _requestedFileGame;  // selected when it was asked for
        private bool _returnAfterFile;    // false: nothing was playing before it, so stop when it ends

        public bool PlayFile(string path, Game selectedGame)
        {
            _windowStateVerifier?.Invoke();

            // An explicit request, like the "play" URI: it lifts a manual pause and a focus loss (the program asking has the
            // focus), but never the pauses that mean "not now".
            var holding = _activePauseSources.Where(s => s != PauseSource.Manual && s != PauseSource.FocusLoss).ToList();
            if (!_initializationComplete || holding.Count > 0)
            {
                _fileLogger?.Debug($"PlayFile: not now ({(_initializationComplete ? string.Join(", ", holding) : "still starting")})");
                return false;
            }

            _fileLogger?.Info($"PlayFile: '{Path.GetFileName(path)}'");
            bool hadMusic = !HasPauseSource(PauseSource.Manual)
                && (_currentSongPath != null || _deferredGame != null || _isPlayingDefaultMusic || _currentSettings?.SpotifyRadioMode == true);
            _deferredGame = null; // or lifting the focus loss would start it
            _deferredSettings = null;
            NotifyManualStart();
            RemovePauseSource(PauseSource.FocusLoss);

            // UPS's own radio takes it as its next song and carries on from there
            if (_isInRadioMode && _currentSettings?.RadioModeEnabled == true && _radioSongPoolProvider != null)
                return PlayRadioQueued(path);

            RemovePauseSource(PauseSource.Manual);
            System.Threading.Interlocked.Increment(ref _playbackGeneration);
            _crossfadeCoordinator?.Cancel();
            (_musicPlayer as NAudioMusicPlayer)?.CancelCrossfade();

            // A second file while one plays keeps what the first one interrupted
            if (_requestedFile == null)
            {
                _returnAfterFile = hadMusic;
                if (_isPlayingDefaultMusic && _isCurrentSongDefaultMusic)
                    _defaultMusicPausedOnTime = _musicPlayer.CurrentTime ?? default;
                RememberTrackBeforeRadio(_currentSettings);
            }
            _requestedFile = path;
            _requestedFileGame = selectedGame;
            _isPlayingDefaultMusic = false;
            _radioYieldedToGameMusic = true; // Spotify ducks while it plays

            if (_musicPlayer.IsActive || _musicPlayer.IsLoaded)
            {
                OnSongChanged?.Invoke(path); // the UI follows at once, not after the fade
                _fader.Switch(
                    stopAction: () =>
                    {
                        StopPreviewTimer();
                        CancelSongEndFade();
                        _musicPlayer.Close();
                        _currentSongPath = null;
                        ClearAllPauseSources();
                    },
                    preloadAction: () => SchedulePreload(path),
                    playAction: () =>
                    {
                        _musicPlayer.Load(path);
                        _musicPlayer.Volume = 0;
                        _currentSongPath = path;
                        ClearAllPauseSources();
                        if (!_isPaused) // a pause can arrive during the fade; lifting it starts the song
                        {
                            _musicPlayer.Play();
                            MarkSongStart();
                        }
                        OnMusicStarted?.Invoke(_currentSettings);
                    });
            }
            else
            {
                LoadAndPlayFile(path);
                _currentSongPath = path;
                MarkSongStart();
                OnMusicStarted?.Invoke(_currentSettings);
            }
            OnPlaybackStateChanged?.Invoke();
            return true;
        }

        // The requested file ended or was skipped: back to what the selected game would play now, radio included.
        private void EndRequestedFile()
        {
            var game = _returnAfterFile ? _requestedFileGame : null;
            DropRequestedFile();
            if (game != null)
            {
                _currentSongPath = null; // so a song that happens to be this same file starts again
                PlayGameMusic(game, _currentSettings);
            }
            else
            {
                FadeOutAndStop();
                OnMusicStopped?.Invoke(_currentSettings);
            }
            OnPlaybackStateChanged?.Invoke(); // Spotify Radio takes over again without waiting for its timer
        }

        private void DropRequestedFile()
        {
            if (_requestedFile == null) return;
            _requestedFile = null;
            _radioYieldedToGameMusic = false;
        }

        // The game track radio interrupted, so turning radio off returns to it instead of making a fresh pick
        // (which shuffles under RandomizeOnEverySelect). Its position is banked too, for ResumeGameMusicPosition.
        private string _trackBeforeRadio;

        private void RememberTrackBeforeRadio(UniPlaySongSettings settings)
        {
            if (_isInRadioMode || _isPlayingDefaultMusic || string.IsNullOrEmpty(_currentSongPath)) return;
            _trackBeforeRadio = _currentSongPath;
            RememberOutgoingSongPosition(_currentSongPath, settings, wasDefaultOnEntry: false);
        }

        public void StopRadioMode()
        {
            _isInRadioMode = false;
            _lastRadioSongPath = null;
            ClearRadioUpNext();
            FadeOutAndStop();
        }

        // Radio's next songs (RadioUpNextQueue). A source switch starts a fresh queue: the old picks came from another pool.
        private RadioUpNextQueue _radioUpNext;
        private RadioMusicSource? _radioUpNextSource;

        public event Action<IReadOnlyList<string>> OnRadioUpNextChanged;

        public IReadOnlyList<string> RadioUpNext => _radioUpNext?.Paths ?? (IReadOnlyList<string>)new string[0];

        private RadioUpNextQueue UpNext =>
            _radioUpNext ?? (_radioUpNext = new RadioUpNextQueue(PickForRadio, File.Exists));

        // A radio pick. With "Match tempo and key" on and the previous song's tempo known, draws RadioMatch.Candidates songs
        // as usual and keeps the one that follows it best (RadioMatch); otherwise, and for the candidates' first, the
        // usual single random draw. Memory only (SongTempoIndex), no file reads.
        private string PickForRadio(IList<string> pool, string previous)
        {
            string first = PickRandomOther(pool, previous);
            if (_currentSettings?.RadioMatchTempo != true || pool == null || pool.Count <= 2
                || !Audio.SongTempoIndex.TryGet(previous, out var before)) return first;
            var candidates = new List<string> { first };
            for (int tries = 0; candidates.Count < Audio.RadioMatch.Candidates && tries < Audio.RadioMatch.Candidates * 3; tries++)
            {
                string c = PickRandomOther(pool, previous);
                if (!candidates.Contains(c)) candidates.Add(c);
            }
            var keys = candidates.Select(c => Audio.SongTempoIndex.TryGet(c, out var k) ? k : (Audio.TempoKey?)null).ToList();
            int best = Audio.RadioMatch.Best(before, keys);
            _fileLogger?.Debug($"[RadioMatch] after {Path.GetFileName(previous)} ({Describe(before)}): picked {Path.GetFileName(candidates[best])} of "
                + string.Join(", ", candidates.Select((c, i) => $"{Path.GetFileName(c)} ({(keys[i] == null ? "not analysed" : Describe(keys[i].Value))})")));
            return candidates[best];
        }

        private static readonly string[] NoteNames = { "C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" };

        private static string Describe(Audio.TempoKey k) => $"{k.Bpm:0} BPM, {NoteNames[((k.Root % 12) + 12) % 12]}{(k.Minor ? " minor" : " major")}";

        private string TakeNextRadioSong(IList<string> pool, RadioMusicSource source, string avoid)
        {
            if (_radioUpNextSource != source) { UpNext.Clear(); _radioUpNextSource = source; }
            var next = UpNext.Take(pool, avoid) ?? PickRandomOther(pool, avoid);
            OnRadioUpNextChanged?.Invoke(UpNext.Paths);
            return next;
        }

        // "Play Next in Radio": one of the game's songs goes to the front of the queue. False when the game has none.
        public bool PlayNextInRadio(Game game)
        {
            var songs = game == null ? null : _fileService.GetAvailableSongs(game);
            if (songs == null || songs.Count == 0) return false;
            var song = PickRandomOther(songs, _currentSongPath);
            UpNext.PlayNext(song);
            _fileLogger?.Info($"RadioMode: '{Path.GetFileName(song)}' ({game.Name}) plays next");
            OnRadioUpNextChanged?.Invoke(UpNext.Paths);
            return true;
        }

        // An Up Next song picked on the Now Playing card: it leaves its place in the queue and plays now.
        public bool PlayRadioQueued(string path)
        {
            if (!_isInRadioMode || string.IsNullOrEmpty(path)) return false;
            UpNext.Remove(path);
            UpNext.PlayNext(path);
            OnRadioUpNextChanged?.Invoke(UpNext.Paths);
            SkipToNextSong();
            return true;
        }

        public void ClearRadioUpNext()
        {
            if (_radioUpNext == null || _radioUpNext.Paths.Count == 0) return;
            _radioUpNext.Clear();
            OnRadioUpNextChanged?.Invoke(_radioUpNext.Paths);
        }

        public void ClearLastDefaultMusicPath()
        {
            _lastDefaultMusicPath = null;
        }

        public void LoadAndPlayFile(string filePath)
        {
            LoadAndPlayFileFrom(filePath, TimeSpan.Zero);
        }

        public void LoadAndPlayFileFrom(string filePath, TimeSpan startFrom)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                _fileLogger?.Warn($"Cannot load file: {filePath ?? "null"}");
                return;
            }

            try
            {
                // Emulated formats require NAudio — SDL2 can't decode them
                var ext = Path.GetExtension(filePath);
                if (Audio.EmulatedFormats.Contains(ext) && !(_musicPlayer is NAudioMusicPlayer))
                {
                    _fileLogger?.Info($"Emulated format ({ext}), requesting NAudio player switch");
                    OnNeedsPlayerSwitch?.Invoke(filePath);
                    return;
                }

                _fileLogger?.Info($"LoadAndPlayFileFrom: {filePath} at {startFrom:mm\\:ss\\.fff}");
                _musicPlayer.Load(filePath);
                _musicPlayer.Volume = 0;
                _musicPlayer.Play(startFrom);
                _fader.FadeIn();
                ClearAllPauseSources();
            }
            catch (Exception ex)
            {
                _errorHandler?.HandleError(
                    ex,
                    context: "loading and playing file",
                    showUserMessage: false
                );
            }
        }

        public void PlayPreview(string filePath, double volume)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                Logger.Warn($"[PlayPreview] Cannot load file: {filePath ?? "null"}");
                return;
            }

            try
            {
                // Clamp volume to valid range
                volume = Math.Max(0.0, Math.Min(1.0, volume));

                Logger.Debug($"[PlayPreview] {Path.GetFileName(filePath)} at volume {volume:F2}");

                // Cancel any ongoing fade operation first
                _fader.CancelFade();

                // Stop current playback completely (no fading)
                _musicPlayer.Stop();
                _musicPlayer.Close();

                // Load and play immediately (no fading)
                _musicPlayer.Load(filePath);
                _musicPlayer.Volume = volume;
                _musicPlayer.Play();

                // Update internal state to match what we just set
                _currentSongPath = filePath;
                _targetVolume = volume;
                _isPlayingDefaultMusic = false;
                ClearAllPauseSources();
            }
            catch (Exception ex)
            {
                _errorHandler?.HandleError(
                    ex,
                    context: "playing preview",
                    showUserMessage: false
                );
            }
        }

        // Picks the song path to play (primary song, randomization, default-music continuation), or null if none.
        // forceRandomize randomizes even when isNewGame is false (e.g. Details-view re-entry under PlayOnlyOnGameSelect).
        private string SelectSongToPlay(Game game, List<string> songs, bool isNewGame, bool forceRandomize = false)
        {
            if (songs.Count == 0) return null;

            if (_requestedSong != null)
            {
                var requested = _requestedSong;
                _requestedSong = null;
                if (songs.Contains(requested)) return requested;
            }

            // PNS PATTERN: Check if current song is still valid (same directory or same default music).
            // Allows default music to continue playing when switching between games with no music.
            // Also allows resuming paused default music (check happens in caller).
            if (!string.IsNullOrWhiteSpace(_currentSongPath) && songs.Contains(_currentSongPath))
            {
                return _currentSongPath;
            }

            // Coming back from radio: the track it interrupted, once. Any other game just drops it.
            if (_trackBeforeRadio != null)
            {
                var interrupted = _trackBeforeRadio;
                _trackBeforeRadio = null;
                if (songs.Contains(interrupted)) return interrupted;
            }

            // Check for primary song (only for game music, not default music)
            var gameDirectory = _fileService.GetGameMusicDirectory(game);
            if (!string.IsNullOrEmpty(gameDirectory))
            {
                var primarySong = PrimarySongManager.GetPrimarySong(gameDirectory, null);
                // Primary song plays once on first selection
                if (isNewGame && primarySong != null && songs.Contains(primarySong))
                {
                    var primaryPlayed = _primarySongPlayed.ContainsKey(gameDirectory) && _primarySongPlayed[gameDirectory];
                    if (!primaryPlayed)
                    {
                        _primarySongPlayed[gameDirectory] = true;
                        _previousSongPath = primarySong;
                        return primarySong;
                    }
                }
            }

            // Resume deliberately does NOT pin the track here: pinning would stop Switch Mode shuffling
            // for any game whose track had a remembered position. Positions are keyed by song instead, so shuffle stays free to pick anything
            // and whichever track it lands on resumes if that track has been heard before.

            // PNS PATTERN: Randomization logic (similar to PlayniteSound)
            if (songs.Count > 1 && _currentSettings != null)
            {
                bool shouldRandomize = false;

                if ((isNewGame || forceRandomize) && _currentSettings.RandomizeOnEverySelect)
                {
                    shouldRandomize = true;
                }

                if (shouldRandomize)
                {
                    // Select random song, avoiding immediate repeat (max 10 attempts to prevent infinite loops)
                    string selected = PickRandomOther(songs, _previousSongPath);

                    _previousSongPath = selected;
                    _fileLogger?.Debug($"Randomized song selection: {Path.GetFileName(selected)}");
                    return selected;
                }
            }

            var firstSong = songs.FirstOrDefault();
            _previousSongPath = firstSong;
            return firstSong;
        }

        // Marks song start time and starts preview timer if preview mode is enabled for game music Active Fullscreen
        // view, or null in Desktop mode / when the API isn't reachable. Used by the "Play Only on Game Select" paths,
        // which are Fullscreen-only concepts — a null result means the feature does not apply, which is why Desktop
        // never yields or clears.
        private FullscreenView? GetActiveFullscreenView()
        {
            try
            {
                if (Application.Current?.Properties?.Contains("UniPlaySongPlugin") == true)
                {
                    var plugin = Application.Current.Properties["UniPlaySongPlugin"] as UniPlaySong;
                    var api = plugin?.PlayniteApi;
                    if (api?.ApplicationInfo?.Mode == ApplicationMode.Fullscreen)
                        return api.MainView.ActiveFullscreenView;
                }
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"GetActiveFullscreenView failed: {ex.Message}");
            }
            return null;
        }

        // Warms the next song's decoder on a WORKER thread during the fade-out. Building the reader costs ~57ms of file
        // I/O that Load() otherwise pays ON THE UI THREAD at the moment of the switch — the hitch felt while
        // navigating a Fullscreen library. MusicFader fires this on its first fade tick (~50ms in), so with the default
        // 0.3s fade-out the worker has ~250ms of runway before the deferred Load() wants the reader.
        //
        // Purely an optimisation and never load-bearing: if the worker is slow, fails, or the user
        // navigates on to a different game, Load() just builds the reader itself
        // (and disposes any preload that no longer matches). Nothing here can break playback.
        private void SchedulePreload(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;
            var player = _musicPlayer;
            if (player == null) return;

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { player.PreLoad(filePath); }
                catch (Exception ex) { _fileLogger?.Debug($"Preload skipped for {Path.GetFileName(filePath)}: {ex.Message}"); }
            });
        }

        // Starts a song that has NO outgoing track to fade out — first play after silence, and the radio's yield to a
        // selected game in Fullscreen Details view. Because there is no fade-out, there is no window for
        // SchedulePreload to warm the decoder in, and a cold Load() on the UI thread can cost ~192ms of reader-build
        // for a long mp3 (measured). That block tears the Spotify live-effects output (the capture and its replay both
        // need the UI thread to stay responsive) and stalls Fullscreen navigation.
        //
        // So build the reader on a worker first, then come back to the UI thread to do the mixer
        // wiring and start playback — Load() then finds the preloaded reader and costs ~0ms.
        // Everything observable stays in order; only the file I/O moves off-thread.
        private void StartWithFadeIn(string newSongPath, UniPlaySongSettings settings, TimeSpan startFrom = default(TimeSpan))
        {
            var player = _musicPlayer;
            var dispatcher = Application.Current?.Dispatcher;

            // No dispatcher (tests, headless) — start synchronously.
            if (player == null || dispatcher == null)
            {
                StartWithFadeInCore(newSongPath, settings, startFrom);
                return;
            }

            int generation = System.Threading.Volatile.Read(ref _playbackGeneration);

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { player.PreLoad(newSongPath); }
                catch (Exception ex) { _fileLogger?.Debug($"Preload skipped for {Path.GetFileName(newSongPath)}: {ex.Message}"); }

                dispatcher.BeginInvoke(new Action(() =>
                {
                    // The user moved on (new game, stop, fade-out) while we were warming up, or the
                    // backend was swapped underneath us — the newer decision owns playback now.
                    if (System.Threading.Volatile.Read(ref _playbackGeneration) != generation)
                    {
                        _fileLogger?.Debug($"Deferred start superseded: {Path.GetFileName(newSongPath)}");
                        return;
                    }
                    if (!ReferenceEquals(_musicPlayer, player)) return;

                    StartWithFadeInCore(newSongPath, settings, startFrom);
                }));
            });
        }

        // The synchronous body. Load() is cheap here when the warm-up landed, and falls
        // back to building the reader itself when it didn't — same result either way.
        private void StartWithFadeInCore(string newSongPath, UniPlaySongSettings settings, TimeSpan startFrom = default(TimeSpan))
        {
            _musicPlayer.Load(newSongPath);
            _musicPlayer.Volume = 0;
            _currentSongPath = newSongPath;
            ClearAllPauseSources();

            if (_isPaused)
            {
                _fileLogger?.Debug($"Loaded (manual pause active): {Path.GetFileName(newSongPath)}");
                OnMusicStarted?.Invoke(settings);
                return;
            }

            if (startFrom > TimeSpan.Zero) _musicPlayer.Play(startFrom);
            else _musicPlayer.Play();
            MarkSongStart();
            _fader.FadeIn();
            _fileLogger?.Debug($"Playing (initial): {Path.GetFileName(newSongPath)}");
            OnMusicStarted?.Invoke(settings);
        }

        private void MarkSongStart()
        {
            _songStartTime = DateTime.Now;

            /* The one hook the listening history needs.

               Every path in this service that actually begins audible playback calls MarkSongStart
               immediately after Play() - fourteen of them, across all three backends - so this is
               the single place that sees every start. Begin() banks whatever was in flight, which
               is why a track change needs no separate call.

               Deliberately NOT hooked lower down: the backends raise their end-of-song events on
               the SDL2 audio callback thread and the NAudio mixer thread respectively, and both
               marshal to the dispatcher before anything here runs. */
            // A requested file is not the selected game's music: no game credit, no preview cut, no crossfade into its songs
            bool isRequestedFile = _requestedFile != null;
            bool noGame = _isPlayingDefaultMusic || isRequestedFile;
            _listening?.Begin(
                _currentSongPath,
                noGame ? null : _currentGame?.Id.ToString(),
                noGame ? null : _currentGame?.Name);

            if (_currentSettings?.EnablePreviewMode == true && !isRequestedFile &&
                !_isPlayingDefaultMusic &&
                !_isCurrentSongDefaultMusic)
            {
                _previewTimer.Start();
                _fileLogger?.Debug($"Preview timer started: {Path.GetFileName(_currentSongPath)} ({_currentSettings.PreviewDuration}s)");
            }

            // Dispatch between sequential fade-out-before-end (EnableTrueCrossfade off) and true crossfade. When the
            // setting is off, the sequential path is untouched — the isolation contract.
            if (_currentSettings?.EnableTrueCrossfade == true && !isRequestedFile && _musicPlayer is NAudioMusicPlayer)
            {
                _crossfadeCoordinator?.ScheduleCrossfade(PickNextSongForCrossfade);
            }
            else
            {
                ScheduleSongEndFade();
            }
        }

        // Picks the next song for a crossfade transition based on the current auto-advance
        // context. Returns null if no auto-advance is currently applicable (in which case
        // crossfade is skipped and normal sequential behavior runs).
        //
        // Mirrors the three auto-advance branches that OnMediaEnded uses:
        //   1. Radio Mode       → _radioSongPoolProvider
        //   2. Default pool     → _defaultSongPoolProvider (when _isCurrentSongDefaultMusic + RandomizeDefaultMusicOnEnd)
        //   3. Game-music random → _fileService.GetAvailableSongs (when RandomizeOnMusicEnd + has >=2 songs)
        private string PickNextSongForCrossfade()
        {
            try
            {
                if (_isInRadioMode && _currentSettings?.RadioModeEnabled == true && _radioSongPoolProvider != null)
                {
                    var pool = _radioSongPoolProvider(_currentSettings.RadioMusicSource, _currentSettings);
                    if (pool != null && pool.Count > 0)
                    {
                        return TakeNextRadioSong(pool, _currentSettings.RadioMusicSource, _currentSongPath);
                    }
                }

                if (_isCurrentSongDefaultMusic && IsPlayingPoolBasedDefault
                    && _defaultSongPoolProvider != null
                    && _currentSettings?.RandomizeDefaultMusicOnEnd == true)
                {
                    var pool = _defaultSongPoolProvider(_currentSettings.DefaultMusicSourceOption, _currentSettings);
                    if (pool != null && pool.Count > 1)
                    {
                        return PickRandomOther(pool, _currentSongPath);
                    }
                }

                if (_currentSettings?.RandomizeOnMusicEnd == true && _currentGame != null && !_isCurrentSongDefaultMusic)
                {
                    var songs = _fileService.GetAvailableSongs(_currentGame);
                    if (songs != null && songs.Count > 1)
                    {
                        return PickRandomOther(songs, _currentSongPath);
                    }
                }

                _fileLogger?.Debug("[Crossfade] PickNextSongForCrossfade: no auto-advance applies — returning null.");
                return null;
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"[Crossfade] PickNextSongForCrossfade threw: {ex.Message}");
                return null;
            }
        }

        private string PickRandomOther(IList<string> pool, string avoid) => PickRandomOther(pool, avoid, _random);

        // A random song from the pool other than `avoid` (the current, previous or last radio song), so a pick never
        // repeats what just played. Gives up after 10 draws and keeps the last one; a one-song pool returns that song,
        // an empty one null. Every random pick in this class goes through here.
        internal static string PickRandomOther(IList<string> pool, string avoid, Random random)
        {
            if (pool == null || pool.Count == 0) return null;
            if (pool.Count == 1) return pool[0];

            string candidate = null;
            for (int attempts = 0; attempts < 10; attempts++)
            {
                candidate = pool[random.Next(pool.Count)];
                if (candidate != avoid) return candidate;
            }
            return candidate;
        }

        // Fires on the UI thread when a crossfade completes and the secondary song has taken over as primary. Unlike
        // OnMediaEnded, we don't pick a NEXT song here — the promoted song IS the "new current." Just update state
        // and schedule the crossfade for the song AFTER this one.
        private void OnCrossfadePromoted(object sender, EventArgs e)
        {
            try
            {
                if (sender != _musicPlayer) return;
                if (_musicPlayer == null) return;

                _previousSongPath = _currentSongPath;

                if (_musicPlayer is NAudioMusicPlayer naudio && !string.IsNullOrEmpty(naudio.Source))
                {
                    _currentSongPath = naudio.Source;
                }

                _fileLogger?.Info($"[Crossfade] Promoted: now playing {Path.GetFileName(_currentSongPath)}");

                // Schedule the NEXT crossfade for the newly-promoted primary.
                MarkSongStart();
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"[Crossfade] OnCrossfadePromoted error: {ex.Message}");
            }
        }

        private void StopPreviewTimer()
        {
            if (_previewTimer.IsEnabled)
            {
                _previewTimer.Stop();
                _fileLogger?.Debug("Preview timer stopped");
            }
        }

        // Schedules a one-shot timer to fade out the current song before it ends.
        // Only created when: FadeOutBeforeSongEnd is on AND auto-advance is active AND TotalTime is known.
        private void ScheduleSongEndFade()
        {
            CancelSongEndFade();

            if (_currentSettings?.FadeOutBeforeSongEnd != true)
                return;

            bool autoAdvanceActive = (_currentSettings.RadioModeEnabled && _isInRadioMode)
                || (_currentSettings.RandomizeOnMusicEnd && !_isCurrentSongDefaultMusic);
            if (!autoAdvanceActive)
                return;

            var totalTime = _musicPlayer?.TotalTime;
            double fadeDuration = _currentSettings.FadeOutBeforeSongEndDuration;
            double minSongLength = fadeDuration + 2.0; // don't bother on very short songs

            if (totalTime == null || totalTime.Value.TotalSeconds < minSongLength)
                return;

            double delay = totalTime.Value.TotalSeconds - fadeDuration;

            _songEndFadeTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(delay)
            };
            _songEndFadeTimer.Tick += (s, e) =>
            {
                _songEndFadeTimer.Stop();
                _songEndFadeTimer = null;
                if (_musicPlayer?.IsActive == true && !_isPaused)
                {
                    // Ramp duration = remaining time to EOF, so the fade finishes AT the song's natural end, not several seconds
                    // before it. Without the override, the fader uses the global FadeOutDuration (for game-switch fades) which can
                    // be much shorter than FadeOutBeforeSongEndDuration, leaving a silent tail — or longer, cutting the ramp off
                    // past EOF.
                    var posNow = _musicPlayer?.CurrentTime?.TotalSeconds ?? -1;
                    var totalNow = _musicPlayer?.TotalTime?.TotalSeconds ?? -1;
                    _fileLogger?.Debug($"[SongEndFade] Fading out {Path.GetFileName(_currentSongPath)} over {fadeDuration}s (ramp ends at song EOF) — timer fired at pos={posNow:F2}s / total={totalNow:F2}s");
                    _songEndFadeHasFired = true;
                    _fader.FadeOut(fadeDuration);
                }
                else
                {
                    _fileLogger?.Debug($"[SongEndFade] Timer fired but player inactive or paused — skipping fade (IsActive={_musicPlayer?.IsActive}, IsPaused={_isPaused})");
                }
            };
            _songEndFadeTimer.Start();
            _songEndFadeHasFired = false;
            _songEndFadeScheduledAt = DateTime.Now;
            _songEndFadeExpectedFireSeconds = delay;
            _fileLogger?.Debug($"[SongEndFade] Scheduled fade in {delay:F1}s for {Path.GetFileName(_currentSongPath)} (total={totalTime.Value.TotalSeconds:F2}s, fadeDuration={fadeDuration}s)");
        }

        private void CancelSongEndFade()
        {
            if (_songEndFadeTimer != null)
            {
                _songEndFadeTimer.Stop();
                _songEndFadeTimer = null;
            }
        }

        // Preview timer tick: checks if preview duration reached, then either randomizes or restarts song
        private void OnPreviewTimerTick(object sender, EventArgs e)
        {
            try
            {
                // !_isPaused: never restart/randomize a preview while any pause source holds
                // playback (focus loss leaves this timer running, unlike manual Pause) — and with
                // logical pause both backends report IsActive while paused.
                if (ShouldRestartForPreview() && _musicPlayer?.IsActive == true && !_isPaused)
                {
                    _previewTimer.Stop();

                    // Stop after preview ends instead of restarting
                    if (_currentSettings?.StopAfterSongEnds == true)
                    {
                        _fileLogger?.Info($"Preview ended (StopAfterSongEnds): {Path.GetFileName(_currentSongPath)}");
                        FadeOutAndStop();
                        OnMusicStopped?.Invoke(_currentSettings);
                        return;
                    }

                    // Check if we should randomize to a different song
                    string nextSong = _currentSongPath;
                    bool shouldRandomize = _currentSettings?.RandomizeOnMusicEnd == true && _currentGame != null;

                    if (shouldRandomize)
                    {
                        var songs = _fileService.GetAvailableSongs(_currentGame);
                        if (songs.Count > 1)
                        {
                            // Select random song (avoiding immediate repeat, max 10 attempts)
                            nextSong = PickRandomOther(songs, _currentSongPath);

                            _fileLogger?.Debug($"Preview: randomizing to {Path.GetFileName(nextSong)}");
                        }
                        else
                        {
                            _fileLogger?.Debug($"Preview: restarting (single song): {Path.GetFileName(nextSong)}");
                        }
                    }
                    else
                    {
                        _fileLogger?.Debug($"Preview: restarting with fade: {Path.GetFileName(nextSong)}");
                    }

                    var songToPlay = nextSong;

                    // Use fader to create smooth fade-out/fade-in transition
                    _fader.Switch(
                        stopAction: () =>
                        {
                            _musicPlayer.Stop();
                        },
                        preloadAction: () =>
                        {
                            SchedulePreload(songToPlay);
                        },
                        playAction: () =>
                        {
                            _previousSongPath = _currentSongPath;
                            _currentSongPath = songToPlay;

                            _musicPlayer.Load(songToPlay);
                            _musicPlayer.Volume = 0; // Ensure volume starts at 0 before fade-in
                            _musicPlayer.Play(TimeSpan.Zero);

                            MarkSongStart();

                            _fileLogger?.Debug($"Preview: now playing {Path.GetFileName(songToPlay)}");
                        }
                    );
                }
            }
            catch (Exception ex)
            {
                _errorHandler?.HandleError(
                    ex,
                    context: "preview timer tick",
                    showUserMessage: false
                );
            }
        }

        // Checks if preview mode is active and song has exceeded preview duration
        private bool ShouldRestartForPreview()
        {
            // Preview mode only applies to game music (not default music)
            if (_isPlayingDefaultMusic || _isCurrentSongDefaultMusic || _requestedFile != null)
            {
                return false;
            }

            // Check if preview mode is enabled
            if (_currentSettings == null || !_currentSettings.EnablePreviewMode)
            {
                return false;
            }

            // Check if we've been playing long enough to restart
            if (_songStartTime == DateTime.MinValue)
            {
                return false; // No start time recorded
            }

            var elapsed = DateTime.Now - _songStartTime;
            var previewDuration = TimeSpan.FromSeconds(_currentSettings.PreviewDuration);

            return elapsed >= previewDuration;
        }

        // Handles media ended: randomization on song end, preview restart, or normal looping.
        // Threading is handled at the player level (NAudioMusicPlayer/SDL2MusicPlayer).
        private void OnMediaEnded(object sender, EventArgs e)
        {
            if (sender == _musicPlayer && !string.IsNullOrWhiteSpace(_currentSongPath) && File.Exists(_currentSongPath))
            {
                try
                {
                    // A song-switch is mid-flight — its deferred play will start the next song. This EOF is the OLD song ending
                    // inside the switch's fade window; advancing here too would double-load (one song starts, is immediately
                    // closed, another loads — the "song starts then instantly ends" loop). The switch owns the transition.
                    if (_fader?.IsSwitchInFlight == true)
                    {
                        _fileLogger?.Debug("OnMediaEnded: Ignoring — song switch in flight (fader will start next song)");
                        return;
                    }

                    // Diagnostic: did the scheduled song-end fade actually fire before EOF?
                    var posAtEof = _musicPlayer?.CurrentTime?.TotalSeconds ?? -1;
                    var totalAtEof = _musicPlayer?.TotalTime?.TotalSeconds ?? -1;
                    var elapsedSinceSchedule = _songEndFadeScheduledAt == DateTime.MinValue
                        ? -1
                        : (DateTime.Now - _songEndFadeScheduledAt).TotalSeconds;
                    _fileLogger?.Debug($"[SongEndFade/EOF] {Path.GetFileName(_currentSongPath)}: EOF fired at pos={posAtEof:F2}s / total={totalAtEof:F2}s, fadeFired={_songEndFadeHasFired}, elapsedSinceSchedule={elapsedSinceSchedule:F2}s, expectedFireAt={_songEndFadeExpectedFireSeconds:F2}s");

                    /* The track reached its own end. Banked as a COMPLETED play, which is the only
                       way a short track can ever count as one - a twelve-second chiptune loop heard
                       in full is a play, and a twelve-second skip out of a long track is not.

                       After the switch-in-flight guard above on purpose: that EOF belongs to the
                       outgoing song dying inside a fade window, and the incoming Begin() will bank
                       it as the early exit it actually was. */
                    _listening?.Complete();

                    // Fire OnSongEnded event before handling looping/randomization
                    OnSongEnded?.Invoke();

                    // If paused (logical pause — WaveOutEvent reached EOF at vol=0), don't advance.
                    // The song will restart from the saved position when resumed.
                    if (_isPaused)
                    {
                        _fileLogger?.Debug($"OnMediaEnded: Ignoring — music is paused");
                        return;
                    }

                    // If SuppressAutoLoop is set, an external handler manages playback
                    if (SuppressAutoLoop)
                    {
                        return;
                    }

                    if (_requestedFile != null)
                    {
                        EndRequestedFile();
                        return;
                    }

                    // Stop after song ends: fade out and stop instead of looping/randomizing
                    if (_currentSettings?.StopAfterSongEnds == true)
                    {
                        _fileLogger?.Info($"Song ended (StopAfterSongEnds): {Path.GetFileName(_currentSongPath)}");
                        StopPreviewTimer();
                        CancelSongEndFade();
                        FadeOutAndStop();
                        OnMusicStopped?.Invoke(_currentSettings);
                        return;
                    }

                    // Radio Mode auto-advance: pick next song from radio pool on song end
                    if (_isInRadioMode && _currentSettings?.RadioModeEnabled == true && _radioSongPoolProvider != null)
                    {
                        StartRadioPlayback(_currentSettings);
                        return;
                    }

                    // Auto-advance for pool-based default music (radio mode). Gated on RandomizeDefaultMusicOnEnd — when false,
                    // the user wants the initially-picked default track to persist (loop) instead of hopping between games on every
                    // song end. Falls through to the loop path below, which restarts the current track.
                    if (_isCurrentSongDefaultMusic && IsPlayingPoolBasedDefault && _defaultSongPoolProvider != null
                        && _currentSettings?.RandomizeDefaultMusicOnEnd == true)
                    {
                        var pool = _defaultSongPoolProvider(_currentSettings.DefaultMusicSourceOption, _currentSettings);
                        if (pool.Count > 1)
                        {
                            string nextPoolSong = PickRandomOther(pool, _currentSongPath);

                            _previousSongPath = _currentSongPath;
                            _lastDefaultMusicPath = nextPoolSong;
                            LoadAndPlayFile(nextPoolSong);
                            _currentSongPath = nextPoolSong;
                            // Re-arm song-end fade + preview timer for the newly-loaded track.
                            // Without this, auto-advanced songs never get their fade-before-end scheduled.
                            MarkSongStart();
                            _fileLogger?.Info($"Auto-advanced default pool: {Path.GetFileName(nextPoolSong)}");
                            return;
                        }
                    }

                    // PNS PATTERN: Check for randomization on song end (similar to PlayniteSound)
                    //
                    // Four things have to hold, and when any of them does not the track simply loops
                    // with nothing said about why - which is indistinguishable from the setting
                    // being broken. State the reason instead.
                    if (_currentSettings?.RandomizeOnMusicEnd != true || _currentGame == null || _isCurrentSongDefaultMusic)
                    {
                        _fileLogger?.Debug($"[LoopMode] Not picking a new song: RandomizeOnMusicEnd={_currentSettings?.RandomizeOnMusicEnd}, "
                            + $"game={_currentGame?.Name ?? "(none)"}, isDefaultMusic={_isCurrentSongDefaultMusic} "
                            + $"(default music never randomizes as game music; no game means the selection was cleared, "
                            + $"which PlayOnlyOnGameSelect does in Fullscreen List view)");
                    }

                    if (_currentSettings?.RandomizeOnMusicEnd == true && _currentGame != null)
                    {
                        // Only randomize for game music (not default music)
                        if (!_isCurrentSongDefaultMusic)
                        {
                            var songs = _fileService.GetAvailableSongs(_currentGame);
                            if (songs.Count <= 1)
                            {
                                _fileLogger?.Debug($"[LoopMode] Not picking a new song: {_currentGame.Name} has {songs.Count} song(s) - "
                                    + "there has to be more than one to pick a different one, so it loops");
                            }
                            if (songs.Count > 1)
                            {
                                // Select random song (avoiding immediate repeat, max 10 attempts)
                                string nextSong = PickRandomOther(songs, _currentSongPath);

                                _previousSongPath = _currentSongPath;
                                LoadAndPlayFile(nextSong);
                                _currentSongPath = nextSong; // Set after LoadAndPlayFile so IsPlaying is true when OnSongChanged fires
                                // Re-arm song-end fade + preview timer for the newly-loaded track.
                                // Without this, auto-advanced songs never get their fade-before-end scheduled.
                                MarkSongStart();
                                _fileLogger?.Info($"Randomized to next song on end: {Path.GetFileName(nextSong)} (RandomizeOnMusicEnd)");
                                return;
                            }
                        }
                    }

                    // Loop / preview-restart paths below: If SongEndFade fired right before natural EOF, the fader is mid-fade-out
                    // when we hit this branch. The fade-out ramp keeps running on the audio thread and parks volume at 0. We must
                    // cancel the pending SongEndFade timer AND tell the fader to transition back to fade-in, otherwise the
                    // restarted song plays against a volume provider stuck at 0 (inaudible until Pause→Play recovers).
                    CancelSongEndFade();

                    if (ShouldRestartForPreview())
                    {
                        // Preview mode: Song ended after preview duration - restart from beginning
                        _musicPlayer.Play(TimeSpan.Zero);
                        _fader.FadeIn();
                        MarkSongStart();
                        _fileLogger?.Info($"Preview mode: Song ended, restarting from beginning: {Path.GetFileName(_currentSongPath)}");
                    }
                    else
                    {
                        _musicPlayer.Play();
                        _fader.FadeIn();
                        /* Begin(), NOT MarkSongStart().

                           This start path has never marked, and a track left looping all evening
                           would otherwise bank as one span that only closes when something else
                           finally stops it. But MarkSongStart also starts the preview timer and
                           SCHEDULES A CROSSFADE, and scheduling a crossfade on a track that is
                           looping would move playback to a different song - it would fix the
                           bookkeeping by breaking the playback. The listening clock is the only
                           part of it this path wants.

                           Complete() has already banked the finished loop just above, so this
                           opens a fresh span for the repeat. */
                        _listening?.Begin(
                            _currentSongPath,
                            _isPlayingDefaultMusic ? null : _currentGame?.Id.ToString(),
                            _isPlayingDefaultMusic ? null : _currentGame?.Name);
                        _fileLogger?.Info($"Looping music: {Path.GetFileName(_currentSongPath)}");
                    }
                }
                catch (Exception ex)
                {
                    _errorHandler?.HandleError(
                        ex,
                        context: "handling song end",
                        showUserMessage: false
                    );
                }
            }
        }
    }
}
