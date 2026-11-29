using System;
using System.Collections.Generic;

namespace UniPlaySong.Common
{
    // Centralized constants for UniPlaySong
    public static class Constants
    {
        #region Fade Durations

        public const double DefaultFadeInDuration = 0.5;
        public const double DefaultFadeOutDuration = 0.3;
        public const double MinFadeDuration = 0.10;
        public const double MaxFadeDuration = 5.0;

        // Hover settle delay: how long the selection must rest on a game before its music starts.
        // 3s is roughly the PS5 dashboard's feel - long enough to scroll a row without triggering,
        // short enough that resting on a game does not feel broken.
        public const double DefaultHoverSettleSeconds = 3.0;
        public const double MinHoverSettleSeconds = 1.0;
        public const double MaxHoverSettleSeconds = 8.0;

        // The bridge's outgoing fade. When a scroll leaves a game, its abandoned track ducks away
        // at this rate rather than the configured FadeOutDuration, so the ambient arrives almost
        // immediately - the PS5's quick cut-away. The ambient's own fade-in stays as configured.
        public const double HoverBridgeFadeOutSeconds = 0.25;

        #endregion
        
        #region Volume

        public const double DefaultTargetVolume = 0.5;

        public const double VolumeDivisor = 100.0; // percentage (0-100) to decimal (0.0-1.0)
        // Now Playing while Spotify is the radio source but its app isn't up: shown instead of a blank, which would hide
        // the panel, the hover card on it and the hint that Play opens Spotify
        public const string SpotifyClosedTitle = "Spotify isn't open";
        public const string SpotifyStartingTitle = "Starting Spotify…";
        public const string SpotifyClosedHint = "Press Play to open it";
        public const int SpotifyReleaseGraceMs = 3000; // after UPS stops conducting Spotify, its fading sound isn't "external audio" this long
        public const int VolumeShortcutStep = 5; // Music Volume change per Volume up/down keyboard shortcut press

        public const int DefaultMusicVolume = 50;
        public const int MinMusicVolume = 0;
        public const int MaxMusicVolume = 100;

        // Loudness of jingles and notification sounds. An independent level, NOT a proportion of
        // MusicVolume. Defaulted to the same value as DefaultMusicVolume so a fresh install sounds
        // exactly as it did when the two were multiplied together (50% x 100% = 50%).
        public const int DefaultJingleVolume = 50;

        #endregion

        #region Audio Device

        // SDL2 output buffer in samples. Sets output latency directly (a chunk must fill before
        // anything is audible): at 44100Hz, 2048 measured ~45ms to first audible sample, 1024 ~19ms,
        // 4096 ~90ms. Lower is more responsive, higher is safer against dropouts on a loaded machine.
        public const int DefaultAudioBufferSamples = 2048;

        #endregion

        #region Preview Duration

        public const int DefaultPreviewDuration = 30;

        public const int MinPreviewDuration = 15;  // seconds
        public const int MaxPreviewDuration = 300; // seconds (5 minutes)

        // Maximum preview duration in seconds for NSF Track Manager dialog
        public const int NsfPreviewMaxSeconds = 30;

        #endregion

        #region File Extensions

        public const string DefaultAudioExtension = ".mp3";

        // Output container for extracted trailer audio (AAC in an MP4/M4A wrapper).
        public const string TrailerAudioExtension = ".m4a";

        public static readonly string[] SupportedAudioExtensions =
        {
            ".mp3", ".wav", ".ogg", ".flac", ".wma", ".aif", ".m4a", ".aac", ".mid",
            ".vgm", ".vgz", ".spc", ".nsf", ".nsfe", ".gbs", ".gym", ".hes", ".kss", ".sap", ".ay",
            ".psf", ".minipsf"
        };

        // Pre-computed lowercase HashSet for O(1) lookups (avoids ToLowerInvariant() allocations)
        public static readonly HashSet<string> SupportedAudioExtensionsLowercase = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".wav", ".ogg", ".flac", ".wma", ".aif", ".m4a", ".aac", ".mid",
            ".vgm", ".vgz", ".spc", ".nsf", ".nsfe", ".gbs", ".gym", ".hes", ".kss", ".sap", ".ay",
            ".psf", ".minipsf"
        };

        // OpenFileDialog filter for picking a song: every format UPS plays, built from the list above
        // so a new format shows up in the pickers without anyone remembering to edit them.
        public static readonly string AudioFileDialogFilter =
            "Audio files|" + string.Join(";", Array.ConvertAll(SupportedAudioExtensions, e => "*" + e));

        #endregion
        
        #region Directory Names

        public const string ExtraMetadataFolderName = "ExtraMetadata";
        public const string ExtensionFolderName = "UniPlaySong";
        public const string GamesFolderName = "Games";
        public const string VisualAnalysisFolderName = "VisualAnalysis"; // the Jukebox Fountain's song analyses: in each game's music folder, and beside Games for other music
        public const string TempFolderName = "Temp";

        // <Config>\ExtraMetadata\UniPlaySong, the extension's data folder. configPath is Playnite's ConfigurationPath -
        // portable installs keep it elsewhere, so never a hard-coded %AppData%.
        public static string ExtensionDataPath(string configPath) =>
            System.IO.Path.Combine(configPath, ExtraMetadataFolderName, ExtensionFolderName);
        public const string DefaultMusicFolderName = "DefaultMusic";
        public const string TrailerAudioCacheFolderName = "TrailerAudioCache";

        public const string PreservedOriginalsFolderName = "PreservedOriginals";
        public const string PlayniteFolderName = "Playnite";
        public const string PlayniteExtensionsFolderName = "Extensions";
        
        #endregion
        
        #region File Names

        public const string LogFileName = "UniPlaySong.log";

        // ExtraMetadataLoader trailer videos, stored at
        // <Config>\ExtraMetadata\Games\{GameId}\. Used by the DeferToTrailerAudio
        // default-music source to detect whether a trailer exists for a game.
        public const string VideoTrailerFileName = "VideoTrailer.mp4";
        public const string VideoMicrotrailerFileName = "VideoMicrotrailer.mp4";

        // Folder (under ExtraMetadata\UniPlaySong) holding the current-track album art written by
        // NowPlayingPublisher and exposed to themes via UniPlaySongSettings.NowPlayingAlbumArtPath.
        public const string NowPlayingArtFolderName = "NowPlayingArt";
        // Recently played list thumbnails (RecentTrackArtCache): Games\ for game songs, OtherMusic\ for the rest
        public const string RecentTrackArtFolderName = "RecentTrackArt";
        public const string RecentTrackArtOtherFolderName = "OtherMusic";

        // Naming of the art files earlier versions wrote straight into ExtraMetadata\UniPlaySong
        // (nowplaying_art_<n>.png). Only used to find and delete them.
        public const string LegacyNowPlayingArtFileName = "nowplaying_art.png";

        #endregion
        
        #region UI
        
        public const string MenuSectionName = "UniPlaySong";
        
        #endregion
        
        #region Download Settings

        public const int MaxPreviewSongLengthMinutes = 8;  // songs longer than this get penalized in scoring
        public const int MaxAllowedSongDurationMinutes = 30; // songs exceeding this are rejected entirely

        public static readonly List<string> PreferredSongEndings = new List<string>
        {
            "Theme",
            "Title",
            "Menu",
            "Main Theme"
        };

        #endregion

        #region Music Status Tags

        public const string TagHasMusic = "[UPS] Has Music";
        public const string TagNoMusic = "[UPS] No Music";

        #endregion

        #region Radio Mode

        // "Favour games you haven't played in a while"
        public const int RadioRediscoverMonths = 6;   // a game last played this long ago (or never) is favoured
        public const int RadioRediscoverWeight = 3;   // its songs come up about this many times as often

        #endregion

        #region Song Analysis

        // Background analysis of the songs about to play (SongAnalysisQueue)
        public const int AnalysisTimeoutSeconds = 60;      // the renderer is killed after this (a song takes ~1-3 s)
        public const double PhraseWindowSeconds = 8;       // a crossfade may start this much earlier, to begin on a phrase
        public const double CrossfadeMarginSeconds = 2;    // the crossfade's last safe start is this long before it must end
        public const double PhraseFinePollSeconds = 3;     // this close to a phrase boundary, the crossfade looks every...
        public const int PhraseFinePollMs = 100;           // ...this often, so it starts on the boundary
        public const int SongAnalysisCacheSize = 16;       // analyses kept in memory (the playing song and those queued)
        public const int RadioMatchCandidates = 3;          // "Match tempo and key": songs drawn, the best kept
        public const double RadioMatchKeyWeight = 0.3;      // a clashing key counts as this much tempo distance (octaves)
        public const double RadioMatchNeutralScore = 0.5;   // a song with no analysis scores as an average analysed one:
                                                            // mean tempo gap 0.25 + most key pairs clash (5/6 x 0.3)

        #endregion

        #region Controller Rumble

        // The Fullscreen controller rumble pulses on the bass hits as they are heard (BassOnsets, BassKickTap,
        // BeatRumbleDriver). Hops are BassKickTap's ~10 ms energy steps. Tuned offline against bass onsets found from
        // whole songs: precision ~0.97, recall ~0.89 across 8 library songs, against ~0.65 / ~0.10 for the beat grid.
        public const double HapticBassHz = 150;            // the bass band: below this
        public const double HapticEnergyFloor = 1e-6;      // quieter than this is silence
        public const double HapticRelease = 0.75;          // per 15 ms tick: how fast the motor eases off after a hit
        public const double RumbleLeadSeconds = 0.02;      // apply a pulse this early: the motor takes a moment to spin up
        public const double RumblePulseFloor = 0.3;        // the lightest pulse a hit gives
        public const int OnsetLookaheadHops = 3;           // a hit must be the biggest rise this far after it...
        public const int OnsetLookbackHops = 6;            // ...and this far before it
        public const int OnsetHistoryHops = 150;           // and clearly above the rises of the last 1.5 s:
        public const double OnsetSpread = 1.5;             // their mean + this many standard deviations
        public const double OnsetMinRiseDb = 2;            // and at least this big
        public const int OnsetMinGapHops = 10;             // hits closer than 100 ms are one hit
        public const int OnsetPeakHops = 1000;             // the song's loud bass fades over ~10 s, for...
        public const double OnsetQuietRatio = 1e-3;        // ...a quiet passage: 30 dB below it, no hits
        public const int OnsetStrongCount = 32;            // a hit's pulse is sized against the last this many hits':
        public const double OnsetStrongPercentile = 0.8;   // this percentile is a full pulse

        #endregion

        #region Music Info Card

        // The Fullscreen card as a player (Features/MusicInfoCard/Player)
        public const double MusicInfoCardSeekStepSeconds = 10.0; // LT/RT seek step
        public const int MusicInfoCardSeekRepeatMs = 180;        // LT/RT held: one more step this often
        public const double MusicInfoCardHeightFraction = 0.85;  // window height, of the screen's
        public const double MusicInfoCardMaxHeight = 1000;       // ...capped so tall screens don't stretch it
        public const int MusicInfoCardPositionRefreshMs = 250;   // ring, line and toggles refresh while open
        public const int MusicInfoCardLoaderGraceMs = 200;       // "Reading metadata" shows only if reading takes longer
        public const int MusicInfoCardDirectionDebounceMs = 150; // a D-pad press arrives twice: controller event + arrow key
        public const double MusicInfoCardStickDeadzone = 0.25;   // right-stick tilt before it scrolls
        public const double MusicInfoCardStickPixelsPerSecond = 1400; // scroll speed at full tilt
        public const int MusicInfoCardScrubSeekMs = 150;         // mouse drag on the ring: the audio follows this often
        public const int MusicInfoCardScrubSettleMs = 800;       // after letting go, the knob holds while the audio catches up
        public const int MusicInfoCardOpenMs = 200;              // opening: the card fades in
        public const int MusicInfoCardPageFadeOutMs = 120;       // LB/RB: the current page fades out...
        public const int MusicInfoCardPageFadeInMs = 160;        // ...then the new one fades in
        public const int MusicInfoCardCloseMs = 140;             // closing: the card fades out, then the window closes

        #endregion
    }

}

