using System;
using System.Windows.Threading;
using UniPlaySong.Common;

namespace UniPlaySong.Services.Spotify
{
    // Policy layer ("the conductor"). Observes the music engine's audible state and conducts the Spotify client to
    // match, without modifying the engine. Computes SpotifyActive (radio = always; default-source = only in a
    // default-music gap). When Spotify is the active music UPS drives it: PLAY when active and not
    // lifecycle-paused; PAUSE when a game with its own music takes over, the mode turns off, or a lifecycle pause
    // (game launch, video, focus loss, lock) is in effect.
    public class SpotifyControlService : IDisposable
    {
        private readonly IMusicPlaybackService _playback;
        private readonly ISpotifyClient _client;
        private readonly Func<UniPlaySongSettings> _getSettings;
        private readonly FileLogger _fileLogger;
        private readonly Func<bool> _isAppReady;

        // True once UPS has taken control of Spotify playback (the first time Spotify needs to play for UPS's
        // purposes). While true, UPS drives Spotify play/pause to match "is Spotify the active music + not
        // lifecycle-paused". Released when Spotify stops being the active music, so the user regains free control until
        // UPS next needs it.
        private bool _drivingSpotify;
        private bool _isActive;
        private bool _disposed;
        private SpotifyRadioState _radioState;
        private bool _radioWasOn; // edge-detect radio engage

        // User pressed Pause via the menu while Spotify was the active music. While this holds, UPS goes hands-off
        // (issues no play/pause commands) so the user's pause sticks instead of being instantly auto-resumed. Cleared
        // when the user toggles back to play, when Spotify stops being the active music, or when the mode changes
        // (radio engaging or disengaging): each of those is a fresh takeover that should start playing again.
        // A hold set by an integration (ManualPause over a URI: themes, FullReel) survives the mode change: that
        // integration owns its pause and ends it with ManualResume.
        private bool _manualPauseHold;
        private bool _holdFromIntegration;

        // Serializes Recompute() across the event (UI thread), AvailabilityChanged
        // (threadpool, from SMTC/WinRT callbacks), and the periodic timer.
        private readonly object _recomputeLock = new object();

        // Low-frequency safety refresh. The SMTC library's change events are unreliable
        // (a missed Spotify-close event can strand SpotifyActive=true), so re-poll periodically.
        private readonly DispatcherTimer _refreshTimer;

        // Spotify is engaged (the radio, or default music filling a gap). Not the same as being heard: see IsSpotifyTheSource.
        public bool IsSpotifyActive => _isActive;

        // The radio stepped aside for a game song: one picked on the Music Info Card, or the game's own in Details view.
        public bool IsRadioYielded => _playback?.IsRadioYieldedToGameMusic == true;

        // Spotify is what plays, so what Now Playing names and transport controls. Engaged but yielded, Spotify is paused
        // under the game song, and showing it kept the paused track's title on screen.
        public bool IsSpotifyTheSource => _isActive && !IsRadioYielded;

        // Which mode Playnite runs in, for "Where music plays" (null = not gated: tests)
        private readonly Func<bool> _isFullscreen;

        // Cached, non-blocking: is Spotify currently playing (per SMTC)? Used by the Top Panel to show
        // the correct play/pause icon while Spotify is the active source. Reads the client's cached
        // volatile state — never a blocking SMTC round-trip.
        public bool IsSpotifyPlaying => _client?.IsPlaying ?? false;

        // Raised whenever now-playing should be refreshed (active state or track may have changed).
        public event Action NowPlayingChanged;

        // isAppReady: gates the radio engage-Resume until the app is visible (OnApplicationStarted).
        // Without it the engage fires during the startup window BEFORE the theme-overlay/login pause
        // sources register, so Spotify plays for ~1s and is then paused (pause->play->pause churn
        // on a Desktop<->Fullscreen switch). null = always ready (tests, no gating).
        public SpotifyControlService(
            IMusicPlaybackService playbackService,
            ISpotifyClient spotifyClient,
            Func<UniPlaySongSettings> getSettings,
            FileLogger fileLogger,
            Func<bool> isAppReady = null,
            Func<bool> isFullscreen = null)
        {
            _playback = playbackService;
            _client = spotifyClient;
            _getSettings = getSettings;
            _fileLogger = fileLogger;
            _isAppReady = isAppReady;
            _isFullscreen = isFullscreen;

            if (_playback != null) _playback.OnPlaybackStateChanged += Recompute;
            if (_client != null) _client.AvailabilityChanged += Recompute;

            // Spec-mandated periodic refresh: ticks on the UI thread (DispatcherTimer), catching missed availability/close
            // events. Recompute() is idempotent. 2s: the SMTC library's events are unreliable around app startup, so this
            // poll bounds how late Spotify radio engages once Spotify becomes available. Each tick is cheap (lock + cached
            // volatile reads; commands are non-blocking worker posts).
            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _refreshTimer.Tick += (s, e) => Recompute();
            _refreshTimer.Start();
        }

        private bool ComputeActive(UniPlaySongSettings s)
        {
            if (s == null || _client == null || !_client.IsAvailable) return false;
            // SpotifyRadioMode is derived (RadioModeEnabled=true AND RadioMusicSource=Spotify). When it is true the
            // pool-radio branch in MusicPlaybackService does not run because a guard in StartRadioPlayback prevents the
            // pool from starting while Spotify is the active radio source — Spotify alone is the source.
            if (s.SpotifyRadioMode) return true;
            // A UPS radio POOL is playing (RadioModeEnabled with a non-Spotify source): UPS owns the music, so Spotify is
            // NOT active even if the default-music source happens to be Spotify. Without this, switching radio Spotify->UPS
            // pool sets IsPlayingDefaultMusic=true and the gap-fill below would immediately RESUME the Spotify we just
            // paused on disengage.
            if (_playback?.IsInRadioMode == true) return false;
            if (s.DefaultMusicSourceOption == DefaultMusicSource.Spotify
                && _playback?.IsPlayingDefaultMusic == true) return true;
            return false;
        }

        // Recomputes SpotifyActive and conducts Spotify. Safe to call repeatedly.
        // Locked because it's invoked from the playback event (UI thread),
        // AvailabilityChanged (threadpool), and the periodic timer.
        public void Recompute()
        {
            if (_disposed) return;

            bool raiseNowPlaying;
            lock (_recomputeLock)
            {
                raiseNowPlaying = RecomputeCore();

                // Mirror on every recompute, not only when _isActive flips: Playnite saves SpotifyActive despite
                // [JsonIgnore], and _isActive starts false, so a value saved true would otherwise outlive startup.
                var s = _getSettings?.Invoke();
                if (s != null && s.SpotifyActive != _isActive) s.SpotifyActive = _isActive;
            }
            // Raised OUTSIDE the lock. Subscribers marshal to the UI thread (some synchronously);
            // raising while _recomputeLock is held deadlocks against a UI thread that is itself
            // entering Recompute (playback event / timer) — the launch freeze with Spotify radio on.
            if (raiseNowPlaying) NowPlayingChanged?.Invoke();
        }

        // A freshly launched Spotify registers its media session before it can play, and ignores the engage's single
        // Play; Decide then reads "not playing, not UPS's pause" as the user's pause and never sends another. The launcher
        // calls this until Spotify is heard playing: UPS takes the start back, as at the engage edge, so the next Decide
        // sends Play again. Not while a manual pause is held, or once Spotify plays.
        public void ReassertRadioStart()
        {
            if (_disposed) return;
            lock (_recomputeLock)
            {
                var s = _getSettings?.Invoke();
                if (s == null || !s.SpotifyRadioMode || !_radioWasOn || _manualPauseHold || _client?.IsPlaying == true) return;
                _radioState = new SpotifyRadioState { LifecyclePausedByUps = true, UserPausedExternally = false };
            }
            Recompute();
        }

        // The Recompute body. Runs under _recomputeLock and returns whether NowPlayingChanged
        // should be raised — by Recompute, AFTER the lock is released. Never raise events here.
        private bool RecomputeCore()
        {
            if (_disposed) return false;
            bool raiseNowPlaying = false;
            var s = _getSettings?.Invoke();

            // ---- RADIO PATH: minimal two-flag state machine, off-thread. ----
            if (s != null && s.SpotifyRadioMode)
            {
                bool radioActive = _client != null && _client.IsAvailable;
                if (radioActive != _isActive)
                {
                    _isActive = radioActive;
                    raiseNowPlaying = true;
                }

                // Engage edge: radio just turned on (toggled on, or a fresh process started with it on — e.g. a
                // Desktop↔Fullscreen switch). Seed "UPS owns a pause" so the first Decide issues a single Resume to START the
                // radio, even if Spotify is currently paused — enabling radio / entering a mode with it on means "I want
                // music now". The ownership resume clears the flags, so AFTER this initial start, a pause the user makes in the
                // Spotify app (or via the Top Panel button) is tracked as UserPausedExternally and respected (radio won't
                // auto-resume it) until the user resumes.
                if (!_radioWasOn)
                {
                    _radioWasOn = true;
                    _radioState = new SpotifyRadioState { LifecyclePausedByUps = true, UserPausedExternally = false };
                    ReleaseUserHold();
                }

                if (radioActive)
                {
                    // Manual pause hold (URI pause from FullReel, or an explicit ManualPause): fully hands-off — the lifecycle
                    // state machine below would otherwise convert an external-audio blip into a "UPS-owned pause" and dutifully
                    // RESUME Spotify when the blip ends (e.g. the user pausing a FullReel video), trampling the held pause.
                    // ManualResume clears the hold and restarts playback itself.
                    if (_manualPauseHold)
                    {
                        // Intentionally no Decide/act this tick.
                    }
                    else
                    {
                        // Not-yet-started counts as a lifecycle pause: holds the engage seed (Pause +
                        // LifecyclePausedByUps) until OnApplicationStarted, so the radio starts exactly
                        // once when the app is actually visible instead of during startup churn.
                        // The radio yielding to a selected game's own music also counts as a lifecycle
                        // pause: Spotify must duck out rather than play over the game track, and because
                        // UPS owns this pause Decide issues the Resume automatically on List return. Uses the EXPLICIT yield flag,
                        // never IsPlaying — IsPlaying maps to IMusicPlayer.IsActive, which counts a paused-mid-playback song as
                        // active, so a stale loaded song would hold Spotify paused indefinitely.
                        // "Where music plays" covers Spotify radio as it covers UPS's own radio (StartRadioPlayback):
                        // where neither game nor default music is allowed, UPS holds Spotify paused, and owning that
                        // pause, resumes it in a mode where music is allowed.
                        bool lifecyclePaused = _playback?.IsPaused == true || _isAppReady?.Invoke() == false
                                               || _playback?.IsRadioYieldedToGameMusic == true
                                               || (_isFullscreen != null && !s.AllowsAnyMusicInMode(_isFullscreen()));
                        bool spotifyPlaying = _client.IsPlaying;
                        var (action, next) = SpotifyRadioDecision.Decide(
                            radioOn: true, lifecyclePaused: lifecyclePaused,
                            spotifyIsPlaying: spotifyPlaying, prev: _radioState);
                        _radioState = next;
                        if (action == SpotifyRadioAction.Play) _client.TryResume();   // non-blocking post
                        else if (action == SpotifyRadioAction.Pause) _client.TryPause();
                    }
                }
                raiseNowPlaying = raiseNowPlaying || radioActive;

                return raiseNowPlaying; // radio handled — do NOT run the gap-fill machinery
            }

            // Radio (Spotify) just turned off — the user disabled Radio Mode or switched the source away from Spotify. If
            // UPS was driving Spotify, PAUSE it so it doesn't keep playing alongside whatever takes over (pool radio, game
            // music). This is a deliberate disengage, so pausing is correct (distinct from the "respect external pause"
            // rule, which governs pauses DURING active Spotify radio). All SMTC calls are non-blocking posts.
            if (_radioWasOn)
            {
                _radioWasOn = false;
                _radioState = default(SpotifyRadioState);
                ReleaseUserHold();
                _drivingSpotify = false;
                _fileLogger?.Debug($"[Spotify] radio disengage: _isActive={_isActive}, IsPlaying={_client?.IsPlaying} — pausing Spotify");
                // Pause Spotify whenever UPS was driving radio and Spotify is still playing — NOT gated on the internal
                // _isActive flag, which an intervening gap-fill Recompute may have already cleared (leaving Spotify playing on
                // after a source switch). If Spotify is audibly playing on our way out of radio, stop it so it doesn't overlap
                // the pool.
                if (_isActive || _client?.IsPlaying == true)
                {
                    _client?.TryPause();
                    _isActive = false;
                    raiseNowPlaying = true;
                }
            }

            // ---- GAP-FILL PATH (unchanged) ----
            bool active = ComputeActive(s);

            // Spotify should be PLAYING when it is the active music AND UPS isn't in a pause state (game launch, video,
            // focus loss, lock, etc.). Otherwise it should be PAUSED — either because a game with its own music took over
            // (active=false) or because a lifecycle pause is in effect.
            bool wantSpotifyPlaying = active && _playback?.IsPaused != true;

            // "Entering the gap" edge: Spotify is becoming the active music this tick (false→true). Captured BEFORE
            // _isActive is mutated below. Used to fire the skip-on-gap behavior exactly once per game switch into the gap,
            // not on every periodic recompute while already active.
            bool enteringActive = active && !_isActive;

            if (active != _isActive)
            {
                _isActive = active;
                raiseNowPlaying = true;
            }

            // Manual pause hold: the user paused Spotify from the menu while it was the active music. Go fully hands-off
            // — issue NO play/pause this tick — so their pause sticks instead of being auto-resumed. We keep
            // _drivingSpotify (we still own the music slot), and the hold is cleared on the !active transition below (a
            // fresh takeover plays again) or when the user toggles back to play.
            if (_manualPauseHold && active)
            {
                // Hands off — issue no command this tick (see field comment). Intentionally empty.
            }
            // Drive Spotify toward the desired state. We only command Spotify while we are (or were) the one driving it
            // (_drivingSpotify) so we never fight a user's own manual Spotify control before UPS has taken the wheel: the
            // first time Spotify needs to PLAY for our purposes, we take the wheel.
            else if (wantSpotifyPlaying)
            {
                // SpotifySkipOnGap: advance Spotify to a new track — a fresh song — only when
                // Spotify is FRESHLY taking over the music from a non-Spotify state (a game with its own music, or startup).
                // The guard is !_drivingSpotify: that flag stays true the whole time Spotify is the active music, INCLUDING
                // across consecutive no-music games, and is only released when a game-with-music or a lifecycle pause takes the
                // wheel away. So no-music → no-music does NOT skip (we were already driving Spotify); only game-with-music
                // → no-music does. TrySkipNext also starts playback if paused; if skip is unavailable (end of queue, no
                // autoplay) we fall back to resume so the gap is never silent.
                if (enteringActive && !_drivingSpotify && s?.SpotifySkipOnGap == true)
                {
                    bool skipped = _client?.TrySkipNext() ?? false;
                    if (!skipped && _client?.IsPlaying != true) _client?.TryResume();
                }
                // Spotify is the active music and nothing should pause it → ensure playing.
                else if (_client?.IsPlaying != true)
                {
                    _client?.TryResume();
                }
                _drivingSpotify = true;
            }
            else if (_drivingSpotify)
            {
                // Spotify should be paused (game music took over, mode off, or a lifecycle pause). We pause UNCONDITIONALLY —
                // NOT gated on _client.IsPlaying — because gating races: when a no-music game (gap) is immediately
                // followed by a game WITH music (e.g. on a Fullscreen→Desktop mode switch), our just-issued TryResume may not
                // have flipped Spotify's SMTC status to Playing yet. A gated pause would be skipped while the wheel is
                // released, and Spotify would then start with nothing driving it, playing over the game forever.
                // TryPause() self-guards via IsPauseEnabled, so calling it when Spotify isn't (yet) playing is a safe no-op;
                // SMTC serializes our resume+pause and the pause wins because it is issued last.
                _client?.TryPause();
                // When Spotify is no longer the active music at all, release the wheel so the user can freely control Spotify
                // again until UPS next needs it. Also clear any manual pause hold so the NEXT time Spotify becomes the active
                // music it starts playing (a fresh takeover shouldn't inherit a stale held-pause).
                if (!active) { _drivingSpotify = false; _manualPauseHold = false; }
            }

            if (active) raiseNowPlaying = true;
            return raiseNowPlaying;
        }


        // Mode change (radio engaging or disengaging): a pause the user made from the menu or Top Panel doesn't carry
        // into the new mode; one an integration made does, until it resumes.
        private void ReleaseUserHold()
        {
            if (!_holdFromIntegration) _manualPauseHold = false;
        }

        public SpotifyNowPlaying GetNowPlaying()
            => _isActive ? (_client?.GetNowPlaying() ?? SpotifyNowPlaying.Empty) : SpotifyNowPlaying.Empty;

        // Off-thread now-playing request: forwards to the client's worker-backed fetch. The callback
        // is invoked on the UI thread (the client marshals it). Returns Empty synchronously via the
        // callback when Spotify isn't the active music. Used by UI consumers so they never block.
        public void RequestNowPlaying(Action<SpotifyNowPlaying> onResult)
        {
            if (onResult == null) return;
            if (_disposed || !_isActive) { onResult(SpotifyNowPlaying.Empty); return; }
            _client?.RequestNowPlaying(onResult);
        }

        // Manual Play/Pause from the menu. Routes through the SERVICE (not the client directly) so we can manage the
        // manual-pause hold: pausing while Spotify is the active music would otherwise be auto-resumed on the next
        // recompute. Toggling to PAUSE sets the hold (UPS goes hands-off); toggling back to PLAY clears it and resumes.
        // When Spotify is NOT the active music, there's no hold to manage — just toggle.
        public void ToggleManualPlayPause()
        {
            if (_disposed || _client == null) return;
            lock (_recomputeLock)
            {
                bool wasPlaying = _client.IsPlaying;
                _client.TryTogglePlayPause();
                // If it was playing we just paused it → hold (only meaningful while Spotify is the
                // active music; harmless otherwise since the hold is checked alongside `active`).
                // If it was paused we just resumed → release any hold.
                _manualPauseHold = wasPlaying && _isActive;
                _holdFromIntegration = false;
            }
        }

        // Explicit manual pause/resume (URI integrations like FullReel — a toggle would flip the
        // wrong way if the state already matches). Same manual-pause-hold semantics as the toggle:
        // pausing sets the hold so radio recompute won't auto-resume; resuming clears it.
        public void ManualPause()
        {
            if (_disposed || _client == null) return;
            lock (_recomputeLock)
            {
                _client.TryPause();
                _manualPauseHold = _isActive;
                _holdFromIntegration = _isActive;
                // Sync the radio machine: this is a user pause, NOT a UPS lifecycle pause — so
                // when the hold clears, the machine doesn't think it owes anyone a resume.
                _radioState = new SpotifyRadioState { LifecyclePausedByUps = false, UserPausedExternally = true };
                _fileLogger?.Debug($"[Spotify] ManualPause (URI): hold={_manualPauseHold}, active={_isActive}");
            }
        }

        public void ManualResume()
        {
            if (_disposed || _client == null) return;
            lock (_recomputeLock)
            {
                _manualPauseHold = false;
                _holdFromIntegration = false;
                _client.TryResume();
                // Playing again with no pending pauses — reset the radio machine to a clean state.
                _radioState = new SpotifyRadioState { LifecyclePausedByUps = false, UserPausedExternally = false };
                _fileLogger?.Debug("[Spotify] ManualResume (URI): hold cleared");
            }
        }

        // Manual Skip from the menu. Skipping implies "play this track," so it clears any manual
        // pause hold. Routes through the service for the same single-source-of-truth reason.
        public void SkipNext()
        {
            if (_disposed || _client == null) return;
            lock (_recomputeLock)
            {
                _manualPauseHold = false;
                _client.TrySkipNext();
            }
        }

        public void SkipPrevious()
        {
            if (_disposed || _client == null) return;
            lock (_recomputeLock)
            {
                _manualPauseHold = false;
                _client.TrySkipPrevious();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _refreshTimer?.Stop();
            if (_playback != null) _playback.OnPlaybackStateChanged -= Recompute;
            if (_client != null) _client.AvailabilityChanged -= Recompute;
        }
    }
}
