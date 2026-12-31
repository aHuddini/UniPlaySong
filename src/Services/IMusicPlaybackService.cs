using System;
using System.Collections.Generic;
using Playnite.SDK.Models;
using UniPlaySong.Models;

namespace UniPlaySong.Services
{
    // High-level music playback service for games
    public interface IMusicPlaybackService
    {
        void PlayGameMusic(Game game);
        void PlayGameMusic(Game game, UniPlaySongSettings settings);
        void PlayGameMusic(Game game, UniPlaySongSettings settings, bool forceReload);
        void PlaySong(Game game, string songPath); // this game's song, now (Music Info Card); later selections play as normal

        // Any audio file, once, then back to what was playing (playnite://uniplaysong/playfile). selectedGame is the game to
        // go back to. False when something is holding the music paused (a running game, lock, video, minimized...).
        bool PlayFile(string path, Game selectedGame);

        // Plays the default music for the current selection as if the game had no songs of its
        // own. Used by the hover settle wait to bridge a game-to-game switch through the ambient.
        void PlayDefaultMusicInterim(Game game, UniPlaySongSettings settings);
        void Stop();

        // Stops every timer this service owns. Called at application exit.
        void Shutdown();

        // Swaps the audio backend under the service (Live Effects / Calm Down / EQ toggles, the chiptune
        // switch). The service itself lives for the whole session, so everything holding it keeps working.
        void ReplacePlayer(IMusicPlayer player);
        void Pause();
        void Resume();
        void PauseImmediate(); // Instant pause (no fade), for notification sounds
        void ResumeImmediate(); // Instant resume (no fade), for notification sounds
        void PauseForJingle();     // Instant pause for celebration jingle (dedicated PauseSource.Jingle)
        void ResumeFromJingle();   // Resume after jingle ends with fade-in

        void AddPauseSource(PauseSource source); // pauses if first source
        void RemovePauseSource(PauseSource source); // resumes if all sources cleared
        void ConvertPauseSource(PauseSource from, PauseSource to); // atomic swap without triggering resume/pause
        void AddPauseSourceImmediate(PauseSource source);    // Instant pause (no fade), tracks source
        void RemovePauseSourceImmediate(PauseSource source);  // Instant resume (no fade), tracks source
        bool HasPauseSource(PauseSource source);              // Peek the active pause-source set without mutating it
        void DropSourcesNowSuppressed(UniPlaySongSettings settings); // Radio turned on mid-game: drop the sources it plays through

        // True while a game is launching or running. Tracked independently of
        // PauseSource.GameStarting, which may be suppressed (radio play-through) or
        // never added at all (PauseOnGameStart off).
        bool IsGameSessionActive { get; }
        void SetGameSession(Guid? gameId); // the launching or running game; null when it ends

        // Re-points the service's cached settings object after a settings save (Playnite
        // hands out a brand-new instance). Assignment only — never touches playback state.
        void RefreshSettings(UniPlaySongSettings settings);

        List<string> GetAvailableSongs(Game game);
        void SetVolume(double volume);
        double GetVolume();
        bool IsMuted { get; set; }   // a factor in every volume UPS sets; session only

        // Sets a volume multiplier on top of base volume (for Playnite fullscreen BackgroundVolume)
        void SetVolumeMultiplier(double multiplier);

        // Sets an idle volume multiplier (composes with base volume and fullscreen multiplier)
        void SetIdleVolumeMultiplier(double multiplier);

        // Sets a provider for pool-based default music sources (CustomFolder, RandomGame, CustomRotation)
        void SetDefaultSongPoolProvider(System.Func<DefaultMusicSource, UniPlaySongSettings, System.Collections.Generic.List<string>> provider);

        // Sets a provider for the ActiveThemeMusic source: a theme pack's music, else the theme's own
        void SetThemeMusicProvider(System.Func<string> provider);

        // Re-checks the theme's music now, when theme music is playing (theme packs fire this after a swap)
        void ReloadThemeMusic();

        // Sets a provider that returns true when a Playnite filter preset is currently active (for Filter Mode)
        void SetFilterActiveProvider(System.Func<bool> provider);
        void SetUserWarningHandler(System.Action<string, string> handler);
        // Re-reads the real window state; called before window-state pause sources refuse playback
        void SetWindowStateVerifier(System.Action verifier);

        // Sets a provider for Radio Mode pool sources (FullLibrary, CustomFolder, CustomRotation, CompletionStatusPool)
        void SetRadioSongPoolProvider(System.Func<RadioMusicSource, UniPlaySongSettings, System.Collections.Generic.List<string>> provider);

        // Starts Radio Mode playback from the configured pool source
        // Returns false when the radio could not start (empty pool, no provider), so callers can fall
        // through to normal playback rather than returning into silence.
        bool StartRadioPlayback(UniPlaySongSettings settings);

        // Stops Radio Mode playback and clears radio state
        void StopRadioMode();

        // Radio's next songs, head first; raised whenever they change (on the UI thread)
        System.Collections.Generic.IReadOnlyList<string> RadioUpNext { get; }
        event System.Action<System.Collections.Generic.IReadOnlyList<string>> OnRadioUpNextChanged;

        // Puts one of the game's songs at the front of radio's queue; false when the game has no music
        bool PlayNextInRadio(Playnite.SDK.Models.Game game);

        void ClearRadioUpNext();

        // Plays an Up Next song now, taking it out of the queue. False outside Radio Mode.
        bool PlayRadioQueued(string path);

        // True when Radio Mode is actively running (radio pool selected and playing).
        // Distinct from settings.RadioModeEnabled (the user preference) — this reflects
        // whether the player is currently in a radio playback state.
        bool IsInRadioMode { get; }

        // Clears the cached default music path so the next fallback picks a fresh song
        void ClearLastDefaultMusicPath();

        bool IsPlaying { get; }
        bool IsPaused { get; }
        bool IsLoaded { get; }

        // True while Radio Mode has yielded to a selected game's own music (PlayOnlyOnGameSelect in Fullscreen Details
        // view). SpotifyControlService treats this as a lifecycle pause so Spotify ducks out instead of playing over
        // the game track. Must be an EXPLICIT flag: it cannot be inferred from IsPlaying, which by the
        // IMusicPlayer.IsActive invariant counts a paused-mid-playback song as active — a stale loaded song would
        // then pause Spotify forever.
        bool IsRadioYieldedToGameMusic { get; }

        // True when the user has explicitly started music at least once in the current Playnite session via any
        // manual-play path (top panel, media key, dashboard, external control). Resets on Playnite restart. Used by
        // MusicPlaybackCoordinator to gate the Desktop session auto-play lock.
        bool UserHasManuallyStartedThisSession { get; }

        // Marks the session-flag true. Call from manual-play UI paths ONLY.
        // Must NOT be called from automatic paths (coordinator → PlayGameMusic).
        // Idempotent — calling when already true is a no-op.
        void NotifyManualStart();

        void LoadAndPlayFile(string filePath);
        void LoadAndPlayFileFrom(string filePath, System.TimeSpan startFrom);

        void PlayPreview(string filePath, double volume); // no fading

        event System.Action<UniPlaySongSettings> OnMusicStopped;
        event System.Action<UniPlaySongSettings> OnMusicStarted;
        event System.Action OnSongEnded;
        event System.Action OnPlaybackStateChanged;

        bool SuppressAutoLoop { get; set; } // suppresses auto-loop on song end

        void SkipToNextSong();
        void RestartCurrentSong();
        int CurrentGameSongCount { get; }
        event System.Action OnSongCountChanged;
        void RefreshSongCount();
        string CurrentSongPath { get; }
        Game CurrentGame { get; }
        event System.Action<string> OnSongChanged;
        event System.Action<string> OnNeedsPlayerSwitch;

        System.TimeSpan? CurrentTime { get; } // Current playback position (for progress indicator)

        // Returns the currently-playing song's total duration, or null if no song is loaded.
        // Used by CrossfadeCoordinator to compute remaining time.
        System.TimeSpan? GetCurrentSongTotalTime();

        // Returns the currently-playing song's elapsed position, or null if no song is loaded.
        // Used by CrossfadeCoordinator to compute remaining time.
        System.TimeSpan? GetCurrentSongCurrentTime();

        // Whether the current song can jump to another position (regular audio files; not chiptunes, PSF or Spotify).
        bool CanSeek { get; }

        // Moves the current song to the given position, kept inside the song. No-op when CanSeek is false.
        void Seek(System.TimeSpan position);

        // Starts a crossfade from the currently-playing song into the next song, with both audible simultaneously over
        // the crossfade duration. No-op if the current backend doesn't support crossfade (SDL2) or if already
        // crossfading. Called by CrossfadeCoordinator only; user-facing code should not call this directly.
        void StartCrossfadeIntoNext(string nextPath, double durationSeconds);

        bool IsPlayingDefaultMusic { get; } // true if playing default/fallback music
        bool IsPlayingBundledPreset { get; } // true if the current default music is a bundled preset (show metadata)
        bool IsPlayingPoolBasedDefault { get; } // true if default music is from a pool source (enables radio-mode UI)

        // Called when app init is complete; processes any deferred playback if window state allows
        void MarkInitializationComplete();

        // Unified-media pass-throughs. Thin wrappers over the internal IMusicPlayer.
        // Toggle play/pause on the internal player (used by unified PlayPause for UPS).
        void TogglePlayPauseInternal();

        // Internal player volume, 0.0–1.0.
        double GetInternalVolume();
        void SetInternalVolume(double volume0to1);
    }
}

