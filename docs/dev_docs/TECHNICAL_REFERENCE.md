# UniPlaySong - Technical Reference

## Overview

This document provides detailed technical references for key variables, logic, and feature implementations in UniPlaySong. Use this as a reference when debugging, extending, or modifying the codebase.

## Table of Contents

1. [Music Playback State Variables](#music-playback-state-variables)
2. [Native Music Suppression](#native-music-suppression)
3. [Primary Song Selection](#primary-song-selection)
4. [Song Randomization Logic](#song-randomization-logic)
5. [Default Music Fallback](#default-music-fallback)
6. [Skip Logic and State Management](#skip-logic-and-state-management)
7. [Preview Mode](#preview-mode)
8. [Volume and Fade Control](#volume-and-fade-control)
9. [Controller Input Handling](#controller-input-handling)
10. [Keyboard Shortcuts](#keyboard-shortcuts)
11. [Audio Normalization](#audio-normalization)
12. [Download Manager](#download-manager)
13. [Seeking](#seeking)
14. [Theme Integration](#theme-integration)
15. [Theme Integration Internals (UPS_MusicControl)](#theme-integration-internals-ups_musiccontrol)
16. [Debugging Tips](#debugging-tips)

> Theme **developer** documentation (XAML you put in a theme) lives in
> [THEME_INTEGRATION_GUIDE.md](Theme%20Support/THEME_INTEGRATION_GUIDE.md). This file documents UPS internals.

---

## Music Playback State Variables

### MusicPlaybackService State

**Location**: `Services/MusicPlaybackService.cs`

#### Core State Variables

```csharp
// Current playback state
private string _currentGameId;              // Currently selected game ID (Guid.ToString())
private string _currentSongPath;            // Full path to currently playing song
private string _previousSongPath;           // Last played song (for randomization avoidance)
private Game _currentGame;                   // Current game object (for randomization on song end)
private bool _isPaused;                     // Whether playback is paused

// Default music state (PNS-style position preservation)
private bool _isPlayingDefaultMusic;        // Whether default music is currently playing
private string _lastDefaultMusicPath;       // Path to last default music file
private TimeSpan _defaultMusicPausedOnTime; // Saved position when default music was paused

// Preview mode state
private DateTime _songStartTime;            // When current song started (for preview mode)
private UniPlaySongSettings _currentSettings; // Current settings reference
private System.Windows.Threading.DispatcherTimer _previewTimer; // Timer for preview mode

// Primary song tracking
private Dictionary<string, bool> _primarySongPlayed; // Tracks if primary song played per directory

// Fade control
private MusicFader _fader;                 // Volume fade controller
private double _targetVolume;               // Target volume (0.0-1.0)
private double _fadeInDuration;             // Fade-in duration in seconds
private double _fadeOutDuration;            // Fade-out duration in seconds
```

#### State Transitions

**Game Selection:**
```
_currentGameId = null → game.Id.ToString()
_currentSongPath = null → selected song path
_isPaused = false (when new song starts)
```

**Default Music:**
```
_isPlayingDefaultMusic = false → true (when default music starts)
_defaultMusicPausedOnTime = saved position (when switching to game music)
```

**Preview Mode:**
```
_songStartTime = DateTime.MinValue → DateTime.Now (when song starts)
_previewTimer.Start() (if preview mode enabled)
```

### MusicPlaybackCoordinator State

**Location**: `Services/MusicPlaybackCoordinator.cs`

```csharp
// Skip logic state
private bool _firstSelect;                  // First game selection flag
private bool _loginSkipActive;              // Login skip is active
private bool _skipFirstSelectActive;        // Skip first select window is active
private bool _hasSeenFullscreen;            // Track if fullscreen mode entered
private Game _currentGame;                  // Currently selected game
```

#### State Flow

**First Selection:**
```
_firstSelect = true (initial state)
→ HandleGameSelected() called
→ If SkipFirstSelectionAfterModeSwitch: _skipFirstSelectActive = true
→ If ThemeCompatibleSilentSkip: _loginSkipActive = true
→ _firstSelect = false (after processing)
```

**Login Dismiss:**
```
_loginSkipActive = true
→ HandleLoginDismiss() called
→ _loginSkipActive = false
→ _skipFirstSelectActive = false
→ _firstSelect = false
→ Music starts playing
```

---

## Native Music Suppression

### Implementation

**Location**: `UniPlaySong.cs` (lines 618-693)

### Key Variables

```csharp
// Native music suppression state
private System.Windows.Threading.DispatcherTimer _nativeMusicSuppressionTimer;
private bool _isNativeMusicSuppressionActive = false;
private bool _hasLoggedSuppression = false;
```

### Suppression Logic

**When to Suppress:**
```csharp
bool shouldSuppress = _settings?.SuppressPlayniteBackgroundMusic == true ||
                     (_settings?.EnableDefaultMusic == true && 
                      _settings?.UseNativeMusicAsDefault == true);
```

**Suppression Method:**
```csharp
private void SuppressNativeMusic()
{
    // 1. Get Playnite's BackgroundMusic property via reflection
    var mainModel = GetMainModel();
    var appType = mainModel.App.GetType();
    
    // 2. Walk up inheritance chain to find FullscreenApplication
    while (appType != null && appType.Name != "FullscreenApplication")
    {
        appType = appType.BaseType;
    }
    
    // 3. Get BackgroundMusic static property
    var backgroundMusicProperty = appType.GetProperty("BackgroundMusic", 
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
    
    // 4. Get current music pointer
    IntPtr currentMusic = (IntPtr)(backgroundMusicProperty.GetValue(null) ?? IntPtr.Zero);
    
    // 5. Stop and free music
    if (currentMusic != IntPtr.Zero)
    {
        SDL_mixer.Mix_HaltMusic();              // Stop playback
        SDL_mixer.Mix_FreeMusic(currentMusic);   // Free resource
        backgroundMusicProperty.GetSetMethod(true)?.Invoke(null, new object[] { IntPtr.Zero });
    }
    else
    {
        // Set to Zero to prevent loading
        backgroundMusicProperty.GetSetMethod(true)?.Invoke(null, new object[] { IntPtr.Zero });
    }
}
```

### Suppression Timing

**Startup Suppression:**
- Triggered in `OnApplicationStarted()` if in fullscreen mode
- Runs for 15 seconds with 50ms polling interval
- Catches native music that starts at different times

**Event-Based Suppression:**
- Triggered when extension music starts (`OnMusicStarted` event)
- Immediate suppression when music begins

### SDL2_mixer Integration

**P/Invoke Declarations:**
```csharp
[DllImport("SDL2_mixer", CallingConvention = CallingConvention.Cdecl)]
public static extern int Mix_HaltMusic();

[DllImport("SDL2_mixer", CallingConvention = CallingConvention.Cdecl)]
public static extern void Mix_FreeMusic(IntPtr music);
```

**Usage:**
- Direct native calls to SDL2_mixer
- No managed wrapper needed for simple operations
- Thread-safe (SDL2 handles thread safety)

---

## Primary Song Selection

### Implementation

**Location**: `Common/PrimarySongManager.cs`, `Services/MusicPlaybackService.cs`

### Primary Song File Format

**Metadata File**: `.primarysong.json`
```json
{
    "PrimarySongFileName": "Main Theme.mp3",
    "SetDate": "2025-01-15T10:30:00"
}
```

**Location**: `{GameMusicDirectory}/.primarysong.json`

### Selection Logic

**In MusicPlaybackService.SelectSongToPlay():**
```csharp
// 1. Check if current song is still valid
if (!string.IsNullOrWhiteSpace(_currentSongPath) && songs.Contains(_currentSongPath))
{
    return _currentSongPath; // Continue playing current song
}

// 2. Check for primary song (only for game music, not default music)
var gameDirectory = _fileService.GetGameMusicDirectory(game);
if (!string.IsNullOrEmpty(gameDirectory))
{
    var primarySong = PrimarySongManager.GetPrimarySong(gameDirectory, null);
    
    // Primary song plays once on first selection
    if (isNewGame && primarySong != null && songs.Contains(primarySong))
    {
        var primaryPlayed = _primarySongPlayed.ContainsKey(gameDirectory) && 
                           _primarySongPlayed[gameDirectory];
        if (!primaryPlayed)
        {
            _primarySongPlayed[gameDirectory] = true; // Mark as played
            _previousSongPath = primarySong;          // Track for randomization
            return primarySong;
        }
    }
}

// 3. Fall back to first song or randomization
return songs.FirstOrDefault();
```

### Primary Song Tracking

**State Variable:**
```csharp
private Dictionary<string, bool> _primarySongPlayed;
// Key: Game music directory path
// Value: Whether primary song has been played this session
```

**Behavior:**
- Primary song plays **once per session** on first game selection
- After primary song plays, randomization/normal selection takes over
- State is **not persisted** - resets when extension restarts

---

## Song Randomization Logic

### Implementation

**Location**: `Services/MusicPlaybackService.cs` (lines 661-725, 839-904)

### Randomization Settings

```csharp
// Settings properties
public bool RandomizeOnEverySelect { get; set; }  // Randomize when selecting different game
public bool RandomizeOnMusicEnd { get; set; }    // Randomize when current song ends
```

### Selection Randomization

**When Selecting Game:**
```csharp
// In SelectSongToPlay()
if (songs.Count > 1 && _currentSettings != null)
{
    bool shouldRandomize = false;
    
    // Randomize on every select (when game changes)
    if (isNewGame && _currentSettings.RandomizeOnEverySelect)
    {
        shouldRandomize = true;
    }
    
    if (shouldRandomize)
    {
        // Select random song, avoiding immediate repeat
        var random = new Random();
        string selected;
        int attempts = 0;
        do
        {
            selected = songs[random.Next(songs.Count)];
            attempts++;
        }
        while (selected == _previousSongPath && songs.Count > 1 && attempts < 10);
        
        _previousSongPath = selected;
        return selected;
    }
}
```

### End-of-Song Randomization

**When Song Ends:**
```csharp
// In OnMediaEnded()
if (_currentSettings?.RandomizeOnMusicEnd == true && _currentGame != null)
{
    // Only randomize for game music (not default music)
    bool isDefaultMusic = IsDefaultMusicPath(_currentSongPath, _currentSettings);
    if (!isDefaultMusic)
    {
        // Get available songs for current game
        var songs = _fileService.GetAvailableSongs(_currentGame);
        if (songs.Count > 1)
        {
            // Select random song (avoiding immediate repeat)
            var random = new Random();
            string nextSong;
            int attempts = 0;
            do
            {
                nextSong = songs[random.Next(songs.Count)];
                attempts++;
            }
            while (nextSong == _currentSongPath && songs.Count > 1 && attempts < 10);
            
            // Play the new random song
            _previousSongPath = _currentSongPath;
            _currentSongPath = nextSong;
            LoadAndPlayFile(nextSong);
            return;
        }
    }
}
```

### Randomization Avoidance

Every random pick goes through `PickRandomOther(pool, avoid)`: a random song other than `avoid` (the current, previous or last radio song). It gives up after 10 draws and keeps the last one; a one-song pool returns that song. `_previousSongPath` records the song a skip or song end left.

### Radio Mode queue (1.9.5+)

Radio doesn't pick at the moment a song ends. `RadioUpNextQueue` holds the next 5 picks, and `TakeNextRadioSong` is the single consumer: `StartRadioPlayback` (first start, song end, Next) and the crossfade pick in `PickNextSongForCrossfade` both take its head. That is why the `RadioUpNext` theme list is always what actually plays.

- **Take** drops queued files that no longer exist, takes the head, then refills from the pool, each fill avoiding the song before it.
- **Play Next** (`PlayNextInRadio(game)`) inserts one of the game's songs at the head. A pick stays queued even if its game leaves the pool, since the user asked for it.
- **Clear**: `StopRadioMode`, radio turned off (including while it has yielded to a game), and a switch to Spotify radio. A change of `RadioMusicSource` also starts a fresh queue on the next take.
- **Display**: `OnRadioUpNextChanged` fires on the UI thread. `UniPlaySong.OnRadioUpNextChanged` reads tags off the UI thread under a generation counter, then replaces `RecentTracks.RadioUpNext`.
- Spotify radio has no queue: SMTC can't read or add to Spotify's.

### Requested file (`playfile` URI, 1.9.8+)

`MusicPlaybackService.PlayFile(path, selectedGame)` plays one file and goes back to what it interrupted.

- **UPS radio on**: `PlayRadioQueued` plays it as the next radio song. None of the state below is used.
- **Otherwise** `_requestedFile` is set while it plays. `PlayGameMusic` ignores repeat calls for the same game (or null)
  in that time; another game, a forced reload or `Stop` drops it. Spotify ducks through `_radioYieldedToGameMusic`.
- **End or skip**: `EndRequestedFile` runs `PlayGameMusic` for the game selected at the request. If nothing was playing
  before (`_returnAfterFile` false), it stops instead. A second file keeps what the first one interrupted.
- **Pauses**: lifts `Manual` and `FocusLoss`. Any other active source returns false, and the caller shows a notification.
- Left out for this file: preview cut, crossfade and listening credit for the game.

---

## Default Music Fallback

### Implementation

**Location**: `Services/MusicPlaybackService.cs` (lines 211-397)

### Default Music Types

**1. Custom Default Music:**
- Path: `UniPlaySongSettings.DefaultMusicPath`
- User-selected music file
- Plays when no game music found

**2. Native Playnite Music:**
- Path: Retrieved via `PlayniteThemeHelper.FindBackgroundMusicFile()`
- Playnite's default theme background music
- Enabled when `UseNativeMusicAsDefault = true`

### Fallback Logic

**In PlayGameMusic():**
```csharp
// Get game music files
var songs = _fileService.GetAvailableSongs(game);

// If no game music, add default music to songs list
if (songs.Count == 0 && settings?.EnableDefaultMusic == true)
{
    if (settings.UseNativeMusicAsDefault == true)
    {
        // Using native Playnite music
        var nativeMusicPath = PlayniteThemeHelper.FindBackgroundMusicFile(null);
        if (!string.IsNullOrWhiteSpace(nativeMusicPath) && File.Exists(nativeMusicPath))
        {
            songs.Add(nativeMusicPath);
        }
    }
    else
    {
        // Using custom default music file
        if (!string.IsNullOrWhiteSpace(settings.DefaultMusicPath) &&
            File.Exists(settings.DefaultMusicPath))
        {
            songs.Add(settings.DefaultMusicPath);
        }
    }
}
```

### Position Preservation (PNS Pattern)

**Pausing Default Music:**
```csharp
private void PauseDefaultMusic(UniPlaySongSettings settings)
{
    if (_isPlayingDefaultMusic && 
        IsDefaultMusicPath(_currentSongPath, settings) &&
        _musicPlayer?.IsLoaded == true)
    {
        // CRITICAL: Save position BEFORE pausing
        _defaultMusicPausedOnTime = _musicPlayer.CurrentTime ?? default;
        _isPlayingDefaultMusic = false;
        _musicPlayer.Pause();
        _isPaused = true;
    }
}
```

**Resuming Default Music:**
```csharp
private void ResumeDefaultMusic(string defaultMusicPath, UniPlaySongSettings settings)
{
    // Check if we can resume (same file, paused, already loaded)
    if (!_isPlayingDefaultMusic && 
        string.Equals(_lastDefaultMusicPath, defaultMusicPath, StringComparison.OrdinalIgnoreCase) &&
        _isPaused &&
        _musicPlayer?.IsLoaded == true &&
        string.Equals(_musicPlayer.Source, defaultMusicPath, StringComparison.OrdinalIgnoreCase))
    {
        // Resume from paused state
        _fader.Resume();
        _isPaused = false;
        _isPlayingDefaultMusic = true;
    }
    else
    {
        // Load and play from saved position
        _musicPlayer.Load(defaultMusicPath);
        _musicPlayer.Volume = 0;
        _musicPlayer.Play(_defaultMusicPausedOnTime); // Resume from saved position
        _fader.FadeIn();
        _isPlayingDefaultMusic = true;
    }
}
```

### Default Music Detection

**Helper Method:**
```csharp
private bool IsDefaultMusicPath(string path, UniPlaySongSettings settings)
{
    if (string.IsNullOrWhiteSpace(path) || settings == null || !settings.EnableDefaultMusic)
    {
        return false;
    }
    
    if (settings.UseNativeMusicAsDefault == true)
    {
        // Check against native music path
        var nativeMusicPath = PlayniteThemeHelper.FindBackgroundMusicFile(null);
        return !string.IsNullOrWhiteSpace(nativeMusicPath) &&
               string.Equals(path, nativeMusicPath, StringComparison.OrdinalIgnoreCase);
    }
    else
    {
        // Check against custom default music path
        return !string.IsNullOrWhiteSpace(settings.DefaultMusicPath) &&
               string.Equals(path, settings.DefaultMusicPath, StringComparison.OrdinalIgnoreCase);
    }
}
```

---

## Skip Logic and State Management

### Implementation

**Location**: `Services/MusicPlaybackCoordinator.cs`

### Skip Types

**1. SkipFirstSelectionAfterModeSwitch:**
- Skips first game selection after switching to fullscreen mode
- State: `_skipFirstSelectActive`
- Cleared: After first selection is processed

**2. ThemeCompatibleSilentSkip:**
- Waits for keyboard/controller input before playing music
- State: `_loginSkipActive`
- Cleared: When Enter/Space/Escape pressed or view changes

### Skip Logic Flow

**ShouldPlayMusic() Gatekeeper:**
```csharp
public bool ShouldPlayMusic(Game game)
{
    // Basic checks
    if (_settings == null || !_settings.EnableMusic) return false;
    if (_playbackService == null) return false;
    if (_settings.MusicVolume <= 0) return false;
    if (_settings.VideoIsPlaying) return false;
    if (game == null) return false;
    
    // Login skip check
    if (_loginSkipActive) return false;
    
    // First select skip check
    if ((_firstSelect || _skipFirstSelectActive) && 
        _settings.SkipFirstSelectionAfterModeSwitch)
    {
        return false;
    }
    
    // Mode-based checks — the rule itself lives on the settings object (v1.8.7+) so the
    // Random Game Picker can apply the same one without inheriting the skip logic below.
    if (_isFullscreen() && !_settings.AllowsMusicInMode(isFullscreen: true))
        return false;
    if (_isDesktop() && !_settings.AllowsMusicInMode(isFullscreen: false))
        return false;

    // Session auto-play lock (Desktop) — v1.4.3+
    // Even when MusicState allows Desktop, suppress auto-play until the user
    // has manually started music at least once this session (sticky-on).
    if (_isDesktop()
        && !_settings.AutoPlayOnFirstLaunchDesktop
        && !_playbackService.UserHasManuallyStartedThisSession)
        return false;

    return true;
}
```

**Session Auto-Play Lock (v1.4.3+):**

A session-scoped flag on `MusicPlaybackService` (`_userHasManuallyStartedThisSession`, exposed via `IMusicPlaybackService.UserHasManuallyStartedThisSession`) gates Desktop auto-play when `Settings.AutoPlayOnFirstLaunchDesktop` is `false`. The flag is set `true` by `NotifyManualStart()` calls placed at every manual-play UI path:

- `TopPanelMediaControlViewModel.OnPlayPauseActivated` — Resume + Start-from-Stopped branches
- `UniPlaySong.OnMediaKeyPlayPause` — Resume branch (taskbar thumbnail and the Play/Pause keyboard shortcut share this handler)
- `ExternalControlService` — `play` and `playpausetoggle` (Resume branch)
- `MusicLibraryViewModel.OnPlayPause` — Resume + Start-from-Stopped branches (main playback service only)
- `DownloadDialogService.OnMusicPausePlayRequested` — Resume branch

Automatic paths (coordinator, `HandleGameSelected`, Radio auto-advance, pause-source removal timers, post-download restores, NSF Track Manager post-commit, theme events) deliberately do NOT call `NotifyManualStart()`. Flag resets only on `MusicPlaybackService` disposal (Playnite restart). Sticky-on: manual Pause does NOT re-lock.

**HandleGameSelected() Processing:**

> **The Random Game Picker guard must stay the first statement.** While the picker dialog is open it
> owns playback, but Playnite keeps raising selection events — so any branch that runs before the
> guard acts on playback underneath it. Until 1.8.7 the guard sat *after* `ShouldPlayMusic`, which
> left the `EnableMusic=off` route into `PlayGameMusic`, the null-game fade-out, and
> `ShouldPlayMusic`'s own `Stop()` all free to fire mid-picker: heard as the picker's track and the
> library's track playing at once. Anything added to this method goes *after* the guard.

```csharp
public void HandleGameSelected(Game game, bool isFullscreen)
{
    // Picker owns all playback while its dialog is open — must be first
    if (RandomPickerMonitor.IsActive) { _firstSelect = false; return; }

    // Reset skip state when entering fullscreen for first time
    if (isFullscreen && !_hasSeenFullscreen && 
        _settings?.SkipFirstSelectionAfterModeSwitch == true)
    {
        _firstSelect = true;
        _skipFirstSelectActive = false;
        _hasSeenFullscreen = true;
    }
    
    // SkipFirstSelectionAfterModeSwitch - takes precedence
    if (wasFirstSelect && _settings.SkipFirstSelectionAfterModeSwitch)
    {
        _skipFirstSelectActive = true;
        _firstSelect = false;
        return; // Don't play music
    }
    
    // ThemeCompatibleSilentSkip - only if SkipFirstSelectionAfterModeSwitch is disabled
    if (wasFirstSelect && _settings.ThemeCompatibleSilentSkip && 
        isFullscreen && !_settings.SkipFirstSelectionAfterModeSwitch)
    {
        _loginSkipActive = true;
        return; // Don't play music yet
    }
    
    // Clear skip flags
    if (_loginSkipActive) _loginSkipActive = false;
    if (_skipFirstSelectActive) _skipFirstSelectActive = false;
    
    // Play music if should play
    if (ShouldPlayMusic(game))
    {
        _playbackService?.PlayGameMusic(game, _settings, false);
    }
}
```

### Login Dismiss Handling

**Keyboard Input:**
```csharp
// In UniPlaySong.cs
private void OnLoginDismissKeyPress(object sender, KeyEventArgs e)
{
    if (e.Key == Key.Enter || e.Key == Key.Space || e.Key == Key.Escape || e.Key == Key.Return)
    {
        _coordinator.HandleLoginDismiss();
    }
}
```

**Controller Input:**
```csharp
// In UniPlaySong.cs - XInput monitoring
private void CheckLoginBypassButtonPresses(XINPUT_GAMEPAD currentState, XINPUT_GAMEPAD lastState)
{
    ushort newlyPressed = (ushort)(currentState.wButtons & ~lastState.wButtons);
    
    if ((newlyPressed & XINPUT_GAMEPAD_A) != 0 || 
        (newlyPressed & XINPUT_GAMEPAD_START) != 0)
    {
        _coordinator.HandleLoginDismiss();
    }
}
```

**HandleLoginDismiss() Implementation:**
```csharp
public void HandleLoginDismiss()
{
    if (!_loginSkipActive) return;
    
    _loginSkipActive = false;
    _skipFirstSelectActive = false;
    _firstSelect = false;
    
    // Short delay then attempt to play
    var timer = new System.Timers.Timer(150) { AutoReset = false };
    timer.Elapsed += (s, args) =>
    {
        timer.Dispose();
        Application.Current?.Dispatcher?.Invoke(() =>
        {
            var game = _getSelectedGame();
            if (game != null && ShouldPlayMusic(game))
            {
                _playbackService?.PlayGameMusic(game, _settings, false);
            }
        });
    };
    timer.Start();
}
```

---

## Preview Mode

### Implementation

**Location**: `Services/MusicPlaybackService.cs` (lines 727-837)

### Preview Mode Settings

```csharp
public bool EnablePreviewMode { get; set; }      // Enable preview mode
public int PreviewDuration { get; set; }         // Duration in seconds (15-300)
```

### Preview Mode Logic

**Song Start Tracking:**
```csharp
private void MarkSongStart()
{
    _songStartTime = DateTime.Now;
    
    // Start preview timer if preview mode enabled for game music
    if (_currentSettings?.EnablePreviewMode == true &&
        !_isPlayingDefaultMusic &&
        !IsDefaultMusicPath(_currentSongPath, _currentSettings))
    {
        _previewTimer.Start();
    }
}
```

**Preview Timer Tick:**
```csharp
private void OnPreviewTimerTick(object sender, EventArgs e)
{
    if (ShouldRestartForPreview() && _musicPlayer?.IsActive == true)
    {
        _previewTimer.Stop();
        
        var songToRestart = _currentSongPath;
        
        // Use fader for smooth fade-out/fade-in transition
        _fader.Switch(
            stopAction: () => _musicPlayer.Stop(),
            preloadAction: () => _musicPlayer.PreLoad(songToRestart),
            playAction: () =>
            {
                _musicPlayer.Load(songToRestart);
                _musicPlayer.Play(TimeSpan.Zero); // Restart from beginning
                MarkSongStart(); // Reset timer for next cycle
            }
        );
    }
}
```

**Should Restart Check:**
```csharp
private bool ShouldRestartForPreview()
{
    // Preview mode only applies to game music (not default music)
    if (_isPlayingDefaultMusic || IsDefaultMusicPath(_currentSongPath, _currentSettings))
    {
        return false;
    }
    
    if (_currentSettings == null || !_currentSettings.EnablePreviewMode)
    {
        return false;
    }
    
    if (_songStartTime == DateTime.MinValue)
    {
        return false; // No start time recorded
    }
    
    var elapsed = DateTime.Now - _songStartTime;
    var previewDuration = TimeSpan.FromSeconds(_currentSettings.PreviewDuration);
    
    return elapsed >= previewDuration;
}
```

### Preview Mode Behavior

- **Applies Only To**: Game music (not default music)
- **Timer Interval**: 1 second (checks every second)
- **Restart Method**: Fade-out current playback, fade-in from beginning
- **Duration Range**: 15-300 seconds (configurable)

---

## Volume and Fade Control

### Implementation

**Location**: `Players/MusicFader.cs`, `Audio/SmoothVolumeSampleProvider.cs`, `Services/MusicPlaybackService.cs`

Full technical details: [NAudio Pipeline Documentation](features/NAUDIO_PIPELINE.md)

### Volume Management

**Volume Conversion:**
```csharp
// Settings: 0-100 (percentage)
// Player: 0.0-1.0 (decimal)
_targetVolume = settings.MusicVolume / Constants.VolumeDivisor; // 100.0
```

**SDL2 Volume:**
```csharp
// SDL2 uses 0-128 range
int mixerVolume = (int)(_volume * 128);
SDL2Mixer.Mix_VolumeMusic(mixerVolume);
```

### Fade Control

**Fade Durations:**
```csharp
private double _fadeInDuration;   // Fade-in duration (0.05-10.0 seconds)
private double _fadeOutDuration;  // Fade-out duration (0.05-10.0 seconds)
```

**Fade Methods:**
```csharp
// Fade in from 0 to target volume
_fader.FadeIn();

// Fade out from current volume to 0, then stop
_fader.FadeOutAndStop(() => { /* cleanup */ });

// Switch: Fade out current, fade in new
_fader.Switch(
    stopAction: () => { /* stop current */ },
    preloadAction: () => { /* preload new */ },
    playAction: () => { /* play new */ }
);

// Pause with fade out
_fader.Pause();

// Resume with fade in
_fader.Resume();
```

### Fade Implementation

**MusicFader** (`Players/MusicFader.cs`):
- `DispatcherTimer` at 50ms polls for ramp completion — does NOT step volume
- Calls `player.SetVolumeRamp(target, duration)` once per fade phase
- Polls `player.Volume` to detect completion, then fires stop/play/pause actions
- Song-switch completion deferred to `Dispatcher.BeginInvoke(Background)` to avoid UI blocking
- `HasPendingPlayAction`: detects orphaned play actions from interrupted song switches

**Backend Volume Ramping:**

| Backend | Ramp Method | Rate | Artifacts |
|---------|-------------|------|-----------|
| **NAudio** | `SmoothVolumeSampleProvider` — per-sample curve on audio thread | 44,100 steps/sec | None (smooth through reverb) |
| **SDL2** | Own `DispatcherTimer` at 16ms with exponential curve | ~60 steps/sec | None (no reverb to amplify) |

**NAudio Fade Curves** (configurable in Experimental settings):
- Linear, Quadratic (default in), Cubic (default out), S-Curve, Logarithmic
- Independently selectable for fade-in and fade-out
- Snapshotted at ramp start — mid-fade setting changes are safe

---

## Controller Input Handling

### Implementation

**Location**: `Services/Controller/ControllerInputService.cs`, `UniPlaySong.cs`

### XInput Integration

**P/Invoke Declarations:**
```csharp
[DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
private static extern int XInputGetState_1_4(int dwUserIndex, ref XINPUT_STATE pState);

[DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
private static extern int XInputGetState_1_3(int dwUserIndex, ref XINPUT_STATE pState);

[DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
private static extern int XInputGetState_9_1_0(int dwUserIndex, ref XINPUT_STATE pState);
```

**Button Constants:**
```csharp
private const ushort XINPUT_GAMEPAD_A = 0x1000;
private const ushort XINPUT_GAMEPAD_START = 0x0010;
```

### Controller Monitoring

**Login Bypass Monitoring:**
```csharp
// Polls controller every 50ms
Task.Run(async () =>
{
    while (!_controllerLoginMonitoringCancellation.Token.IsCancellationRequested)
    {
        XINPUT_STATE state = new XINPUT_STATE();
        int result = XInputGetState(0, ref state); // Controller 0
        
        if (result == 0) // Success
        {
            // Check for button presses (only on state change)
            if (_hasLastLoginState && 
                state.dwPacketNumber != _lastControllerLoginState.dwPacketNumber)
            {
                CheckLoginBypassButtonPresses(state.Gamepad, _lastControllerLoginState.Gamepad);
            }
            
            _lastControllerLoginState = state;
            _hasLastLoginState = true;
        }
        
        await Task.Delay(50, _controllerLoginMonitoringCancellation.Token);
    }
});
```

**Button Press Detection:**
```csharp
private void CheckLoginBypassButtonPresses(XINPUT_GAMEPAD currentState, XINPUT_GAMEPAD lastState)
{
    // Get newly pressed buttons
    ushort newlyPressed = (ushort)(currentState.wButtons & ~lastState.wButtons);
    
    if (newlyPressed == 0) return; // No new button presses
    
    // Check for A button or Start button
    if ((newlyPressed & XINPUT_GAMEPAD_A) != 0 || 
        (newlyPressed & XINPUT_GAMEPAD_START) != 0)
    {
        // Trigger login dismiss on UI thread
        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            _coordinator.HandleLoginDismiss();
        }));
    }
}
```

---

## Keyboard Shortcuts

System-wide shortcuts (1.9.5+) set on General → Keyboard Shortcuts: Play/Pause, Next, Calm Down, Volume up, Volume down.

- **`GlobalHotkeyService`** — `RegisterHotKey` on a hidden `HwndSource`; knows keys, not music. `Apply(bindings)` unregisters then re-registers (a held combo would otherwise be refused as in use); `Refused` lists combos another app owns; `IsAvailable` trial-registers for the page's live warning.
- **Suspended while the settings window is open** (`BeginEdit` → `EndEdit`/`CancelEdit`): a Calm Down or volume press would save a settings copy behind the dialog, and the recorder must receive a bound combo instead of firing it. `Apply` during suspension only stores the bindings.
- **`KeyCombo`** — saved text (`Ctrl+Alt+P`, `MediaPlayPause`) ↔ Win32 modifiers/VK. Typing keys need a modifier; F-keys and media/browser/volume keys work alone.
- **Actions** (`UniPlaySong.OnShortcutPressed`): Play/Pause and Next reuse `OnMediaKeyPlayPause`/`OnMediaKeyNext`; Calm Down and volume (`MusicVolume` ± `Constants.VolumeShortcutStep`) go through `UpdateSettingsFromMenu`, so they save and their diff event applies them.
- Replaced the Experimental `EnableMediaKeyControl`; `SettingsService.MigrateMediaKeys` binds media Play/Pause and Next once for users who had it on.

---

## Audio Normalization

### Implementation

**Location**: `Services/AudioNormalizationService.cs`

### Normalization Parameters

**EBU R128 Standard:**
```csharp
public double NormalizationTargetLoudness { get; set; }  // -16.0 LUFS (default)
public double NormalizationTruePeak { get; set; }        // -1.5 dBTP (default)
public double NormalizationLoudnessRange { get; set; }    // 11.0 LU (default)
```

**FFmpeg Command:**
```bash
ffmpeg -i input.mp3 -af "loudnorm=I=-16:TP=-1.5:LRA=11" output.mp3
```

### Normalization Process

**Bulk Normalization:**
```csharp
public async Task<NormalizationResult> NormalizeBulkAsync(
    List<string> musicFiles,
    NormalizationSettings settings,
    IProgress<NormalizationProgress> progress,
    CancellationToken cancellationToken)
{
    // 1. Validate FFmpeg
    if (!ValidateFFmpegAvailable(settings.FFmpegPath))
    {
        throw new InvalidOperationException("FFmpeg not available");
    }
    
    // 2. Process each file
    foreach (var file in musicFiles)
    {
        cancellationToken.ThrowIfCancellationRequested();
        
        // 3. Check if already normalized
        if (settings.SkipAlreadyNormalized && 
            file.Contains(settings.NormalizationSuffix))
        {
            continue; // Skip
        }
        
        // 4. Preserve original (if enabled)
        if (!settings.DoNotPreserveOriginals)
        {
            // Move original to PreservedOriginals folder
        }
        
        // 5. Normalize file
        await NormalizeFileAsync(file, settings, progress);
    }
}
```

**File Normalization:**
```csharp
private async Task NormalizeFileAsync(
    string inputFile,
    NormalizationSettings settings,
    IProgress<NormalizationProgress> progress)
{
    // 1. Generate output filename
    string outputFile = GenerateNormalizedFileName(inputFile, settings.NormalizationSuffix);
    
    // 2. Build FFmpeg command
    string arguments = $"-i \"{inputFile}\" " +
                      $"-af \"loudnorm=I={settings.TargetLoudness}:TP={settings.TruePeak}:LRA={settings.LoudnessRange}\" " +
                      $"-c:a {settings.AudioCodec} " +
                      $"\"{outputFile}\"";
    
    // 3. Execute FFmpeg
    var process = Process.Start(new ProcessStartInfo
    {
        FileName = settings.FFmpegPath,
        Arguments = arguments,
        // ...
    });
    
    await process.WaitForExitAsync();
    
    // 4. Replace original if DoNotPreserveOriginals is true
    if (settings.DoNotPreserveOriginals)
    {
        File.Delete(inputFile);
        File.Move(outputFile, inputFile);
    }
}
```

### Normalization File Management

**Preserved Originals:**
- Location: `{BasePath}/PreservedOriginals/{GameId}/{OriginalFileName}`
- Created when `DoNotPreserveOriginals = false`
- Can be restored via `RestoreFromBackupsAsync()`

**Normalized Files:**
- Suffix: `-normalized` (configurable)
- Example: `song.mp3` → `song-normalized.mp3`
- Original file preserved unless `DoNotPreserveOriginals = true`

---

## Download Manager

### Overview

The Download Manager handles bulk music downloads with Review Mode for correcting wrong album picks and Auto-Add Songs for expanding music libraries.

### Key Classes

**Location**: `Services/DownloadDialogService.cs`

#### Review Mode State

```csharp
// Review mode tracking
private bool _isReviewMode = false;              // Whether review mode is active
private List<GameDownloadResult> _downloadResults; // Results from batch download

// In BatchDownloadItem (Models/NormalizationSettings.cs)
public bool WasRedownloaded { get; set; }        // Orange highlight for corrected games
public bool HadSongsAdded { get; set; }          // Purple highlight for games with new songs
```

#### GameDownloadResult

**Location**: `Services/BatchDownloadService.cs`

```csharp
public class GameDownloadResult
{
    public Game Game { get; set; }
    public bool Success { get; set; }
    public string AlbumName { get; set; }
    public string AlbumId { get; set; }           // Preserved for hint-based re-downloads
    public string SourceName { get; set; }        // "KHInsider", "YouTube", "Zophar"
    public string SongPath { get; set; }
    public string ErrorMessage { get; set; }
    public bool WasSkipped { get; set; }
    public string SkipReason { get; set; }
}
```

### Auto-Add Songs Flow

```
HandleAutoAddMoreSongs():
├── Show song count picker dialog (1, 2, or 3 songs per game)
├── For each game in parallel (SemaphoreSlim limit 4):
│   ├── If AlbumId exists:
│   │   └── Create Album directly from stored ID (skip search)
│   ├── Else if AlbumName exists:
│   │   ├── Search using game name (NOT album name)
│   │   ├── Match album by name or fuzzy match
│   │   └── Use matched album for download
│   ├── Else (skipped game):
│   │   ├── Search for albums using game name
│   │   └── Use BestAlbumPick to select
│   ├── Get song list from album
│   ├── Filter out already-downloaded songs
│   ├── Pick N random songs
│   └── Download songs (play each as completed)
└── Update UI with purple highlighting for games that got songs
```

### Album ID Preservation

UPS Search Hints store album identifiers (YouTube playlist IDs, KHInsider slugs) that must be preserved for reliable re-downloads:

```csharp
// In BatchDownloadService.DownloadMusicForGameInternal():
result.AlbumName = bestAlbum.Name;
result.AlbumId = bestAlbum.Id;    // Preserve ID for Auto-Add Songs

// In HandleAutoAddMoreSongs():
if (!string.IsNullOrEmpty(albumId))
{
    // Use ID directly - no search needed
    matchingAlbum = new Album
    {
        Id = albumId,
        Name = albumName,
        Source = source
    };
}
```

### Parallel Processing

Downloads use `SemaphoreSlim` for controlled parallelism:

```csharp
private static readonly SemaphoreSlim _downloadSemaphore = new SemaphoreSlim(4, 4);

// Downloads start immediately as albums are found (no waiting for all searches)
var downloadTasks = games.Select(async game =>
{
    await _downloadSemaphore.WaitAsync(cancellationToken);
    try
    {
        return await DownloadMusicForGameInternal(game, settings, ...);
    }
    finally
    {
        _downloadSemaphore.Release();
    }
});
```

### Search Cache Optimization

**Location**: `Services/SearchCacheService.cs`

Cache stores only essential fields to reduce file size (~90% reduction):

```csharp
// Cached per album (v2.0 format):
public class CachedAlbum
{
    public string Id { get; set; }      // Album/playlist ID for downloading
    public string Name { get; set; }    // Album name for display
    public string Source { get; set; }  // "KHInsider", "YouTube"
    public string Year { get; set; }    // Release year
}
// Maximum 10 albums per source per game
```

Old v1.0 caches are automatically cleared on first access.

---

## Constants Reference

**Location**: `Common/Constants.cs`

Shared values and outside-world facts only. Tuning that one class owns (timings, thresholds, sizes) is a `private const` at
the top of that class under `// Tuning` - e.g. the Music Info Card's fades, controller rumble, radio matching.

### Volume Constants
```csharp
public const double DefaultTargetVolume = 0.5;        // 0.0-1.0
public const int DefaultMusicVolume = 50;            // 0-100
public const double VolumeDivisor = 100.0;            // Convert % to decimal
```

### Fade Constants
```csharp
public const double DefaultFadeInDuration = 0.5;     // seconds
public const double DefaultFadeOutDuration = 0.3;   // seconds
public const double MinFadeDuration = 0.05;          // seconds
public const double MaxFadeDuration = 10.0;          // seconds
```

### Preview Constants
```csharp
public const int DefaultPreviewDuration = 30;        // seconds
public const int MinPreviewDuration = 15;            // seconds
public const int MaxPreviewDuration = 300;           // seconds (5 minutes)
```

### Directory Constants
```csharp
public const string ExtraMetadataFolderName = "ExtraMetadata";
public const string ExtensionFolderName = "UniPlaySong";
public const string GamesFolderName = "Games";
public const string TempFolderName = "Temp";
public const string PreservedOriginalsFolderName = "PreservedOriginals";
```

---

## Seeking

Moves the current song to another point — UPS music files and Spotify. Not chiptunes or PSF: GME seeks by replaying
emulation (seconds on a long track) and PSF can only restart, so their readers report `CanSeek = false`.

Every input converges on `IActiveMediaService`, which picks the source. All of it runs on the UI thread except the
Spotify call itself.

```
Mouse on a timeline ............ TimelineSeek ──────────────┐
Theme Slider (two-way binding) . ActiveMediaViewModel ──────┤ RequestSeek (throttled) ─► SeekTo(percent)
seekto URI ..................... ExternalControlService ────┘
Right-stick tilt on a timeline . TimelineSeek ──────────────┐
Disc turn (mouse / right stick)  SeekDisc ──────────────────┤ RelativeSeeker (batched) ─► SeekBy(seconds)
seek URI ....................... ExternalControlService ────┘
                                          │
                     ActiveMediaService ──┤ Spotify is the source ─► SpotifySmtcClient.RequestSeek (SMTC worker)
                                          └ otherwise ─────────────► current IMusicPlaybackService.Seek ─► IMusicPlayer.Seek
```

### Players — `IMusicPlayer.CanSeek` / `Seek(TimeSpan)`

| Player | How | `CanSeek` false when |
|---|---|---|
| `NAudioMusicPlayer` | Sets the reader's `CurrentTime` while it stays in the mixer. A paused song also moves `_pausedPosition`, which `Resume` seeks back to. | No reader, emulated reader (`GmeReader`, `PsfReader`), crossfading, or the song already ended (out of the mixer and not paused). |
| `SDL2MusicPlayer` | `Mix_SetMusicPosition`. Works paused too. | Not this player's song: the SDL_mixer music stream is process-global and shared with Playnite's own background music. A format SDL refuses logs `SDL2 seek ... refused`. |
| `MusicPlayer` (WPF fallback) | `Clock.Controller.Seek`. | No clock. |

Thread safety: the audio thread reads while the UI thread seeks. `AudioFileReader` locks internally; `OggFileReader`
takes its own lock around `ReadSamples` and `TimePosition` (it had none, and `Resume` already set the position
concurrently).

### `MusicPlaybackService.Seek`

Clamps the target to `[0, length − 1 s]` — a seek onto the last samples just ends the song — and logs
`Seek: x s of y s`. `CanSeek` also requires a known length.

### `ActiveMediaService` — `CanSeek`, `SeekTo(percent)`, `SeekBy(seconds)`

- **Source:** Spotify when `SpotifyControlService.IsSpotifyActive`, otherwise UPS music.
- **Current playback.** Seeks go through an optional `Func<IMusicPlaybackService>` passed at construction. A backend
  swap (Live Effects toggle, chiptune switch) keeps the one playback service and replaces only its player
  (`MusicPlaybackService.ReplacePlayer`), so the `Func` and the reference held at construction are the same object.
- **Spotify:** `SeekTo` scales Spotify's SMTC duration; `SeekBy` starts from its position. Spotify applies a seek
  ~100 ms after the request and its timeline only moves when it pushes an update, so relative seeks within 1.5 s of
  the last one build on that **target** (plus elapsed time if playing) instead of the reported position, which would
  lose steps mid-scrub. Targets are clamped a second short of the end — past it, Spotify skips to the next track.
  Details: [SPOTIFY_INTEGRATION.md](features/SPOTIFY_INTEGRATION.md#seeking).
- After a seek the service raises `Changed`, so timelines show the new position at once rather than at the next 1 s
  poll. For Spotify that happens when the worker has made the call.

### Timelines — `Controls/TimelineSeek.cs`

Class handlers on **every** `ProgressBar` in the process; only UPS timelines are touched. A bar is a UPS timeline when
its `Value` binding path ends in `ActiveMediaProgress` (a theme's `{PluginSettings}` binds `Settings.ActiveMediaProgress`)
or is `Progress` on an `ActiveMediaViewModel` data context (UPS's own media elements).

- **Mouse:** preview down/move/up, with mouse capture for the drag, call `ActiveMediaViewModel.RequestSeek(percent)`.
- **Right stick (tilt):** bars are tracked when their **value changes**, not on `Loaded`. Fullscreen builds its main
  view before extensions load, and themes build views at different times; Aniki ReMake's player was missed by both a
  `Loaded` class handler and a startup visual-tree walk. A bound timeline updates every second while music plays, and
  `RangeBase.ValueChanged` reaches the class handler however and whenever the bar was built. `IsVisibleChanged` on each
  tracked bar starts a 16 ms poll only while one is visible. `TimelineSeekMath.TiltSecondsPerSecond`: dead zone 0.35,
  then 4–40 s/s on the square of the tilt; mostly-vertical is ignored. Suspended while any `SeekDisc` is visible
  (`SeekDisc.VisibleCount`).

### Two-way theme writes — `Controls/ActiveMediaViewModel.cs`

UPS itself writes `ActiveMediaProgress` every second (`MirrorToSettings`). A theme `Slider` bound two-way writes it too.
`_mirroring` is set around UPS's own write, so `OnSettingsChanged` treats any other write (differing from the snapshot
by more than 0.05) as a seek. `RequestSeek` is shared with the mouse path: the first value lands at once, later ones at
most every 100 ms through a `DispatcherTimer`, the last always; an identical repeat within a burst is dropped (a click
with a hair of mouse movement sent the same point twice).

### Disc — `Controls/SeekDisc.cs` (`UPS_SeekDisc`)

A transparent, unfocusable overlay. Mouse drag and right-stick circling both turn it: the angle around the centre
(`SeekDiscMath`, y-down so clockwise grows) is followed one-to-one, and `WrapDegrees` keeps the ±180° seam from
reading as a full turn back. 30 s per turn. `ScrubAngle` (a dependency property) accumulates the degrees so a theme's
disc can follow. Stick dead zone 0.6 — nearer the centre the angle is noise.

### Batching relative seeks — `Controls/RelativeSeeker.cs`

Disc turns and tilt send a step every frame. Steps add up and reach `SeekBy` at most every 120 ms; `Flush` lands the
rest when the gesture ends. Decoders and Spotify don't want a seek per frame.

### Right stick — `Controls/RightStick.cs`

Analog values come from `IPlayniteAPI.GetConnectedControllers2()` (SDK 6.18), which returns `IGamepad` objects with an
`AnalogInputState` dictionary keyed by `ControllerInput.RightStickX/Y` (`short`). UPS builds against SDK 6.16 so it
keeps loading on older Playnite, so the method is found by reflection — **on the interface**, not the API object's
class, since an explicit interface implementation has no public method of that name on the class. On a Playnite
without it, seeking is mouse-only and the log says why. Reads are ignored unless a Playnite window is active, so the
stick in a game never scrubs the music. With several controllers, the stick pushed furthest wins (`TryFurthest`): a
stream's virtual controller can be listed behind an idle real one.

### URIs — `ExternalControlService`

`seek/{seconds}` (signed, decimals allowed) → `SeekBy`; `seekto/{0-100}` → `SeekTo`. Parsed with the invariant culture;
a missing or invalid number shows a notification, like `volume`.

### Debugging

With debug logging on, `UniPlaySong.log` shows:

| Line | Means |
|---|---|
| `[Seek] Right stick available for timelines` / `unavailable: <reason>` | Whether the analog stick API was found. |
| `[Seek] Progress bar bound to <path>: a UPS timeline / not ours` | Once per distinct binding: what the timeline detection saw. |
| `[Seek] Tracking a timeline (n tracked, visible=…)` | A bar was picked up for the stick. |
| `[Seek] Timeline on screen: right stick active` / `idle` | Stick polling started / stopped. |
| `[Seek] Controllers found: n, right sticks readable: m` | What Playnite lists, logged when it changes. `Controllers can't be read: <error>` if the call threw. |
| `[Seek] Tilt x=… y=… -> … s/s, canSeek=…` | Start of each tilt. |
| `Seek: x s of y s` | A UPS-music seek reached the playback service. |
| `[Spotify] Seek to … failed` | The SMTC call threw. |

Tests: `MusicPlaybackServiceSeekTests`, `ActiveMediaSeekTests`, `ActiveMediaViewModelTests` (two-way writes, throttle),
`TimelineSeekTests` (binding detection, tilt), `RightStickTests`, `SeekDiscMathTests`, `SeekUriTests`.

---

## Theme Integration

UPS supports two complementary theme-integration mechanisms:

| Mechanism | Use case | Added in |
|---|---|---|
| `{PluginSettings}` markup (preferred for settings) | Bind theme CheckBox/ToggleButton state to UPS settings (`EnableMusic`, `EnableDefaultMusic`, `RadioModeEnabled`, `PlayOnlyOnGameSelect`). No element required in the visual tree. | v1.4.6 |
| `UPS_MusicControl` element (preferred for pause/resume) | Pause/resume music while a theme overlay is active (intro video, login screen, modal panel). Driven by `Tag` binding to the overlay's visibility. | v1.0.0 |

Themes can use either or both. The two paths are independent.

### `{PluginSettings}` Markup (v1.4.6+)

#### Overview

Themes bind directly to `UniPlaySongSettings` properties from XAML using Playnite's first-class `{PluginSettings}` markup extension. No custom UPS element is needed in the theme's visual tree, the binding is deferred until plugins load (theme XAML parses cleanly even when UPS isn't installed), and the syntax matches the pattern used by `AnikiHelper`, `ExtraMetadataLoader`, `Theme Options`, etc.

#### Architecture

**Plugin-side registration** (in `UniPlaySong.cs`, `InitializeServices`):
```csharp
AddSettingsSupport(new AddSettingsSupportArgs
{
    SourceName = "UniPlaySong",
    SettingsRoot = nameof(Settings)
});
```

**Public Settings property** (top of the `UniPlaySong` class):
```csharp
public UniPlaySongSettings Settings => _settings;
```

This is a thin alias of the private `_settings => _settingsService?.Current` field. Themes never reassign the whole object — only individual properties on it. PropertyChanged comes from `UniPlaySongSettings`'s own `INotifyPropertyChanged` implementation.

**Theme-side binding**:
```xml
<CheckBox IsChecked="{PluginSettings Plugin=UniPlaySong,
                                     Path=EnableMusic,
                                     Mode=TwoWay}"/>
```

#### How Playnite resolves `{PluginSettings}`

Implementation: `source/Playnite/Extensions/Markup/PluginSettings.cs`. Sequence:

1. Playnite reads `Plugin=UniPlaySong` and looks up the `SettingsSupportList` entry where `SourceName == "UniPlaySong"`.
2. It prepends `pSource.SettingsRoot + "."` to the user's `Path` — so `Path=EnableMusic` becomes effective path `Settings.EnableMusic` against the plugin instance.
3. It returns a normal WPF `Binding` against the plugin object, with `Mode` and other parameters passed through.
4. If the plugin isn't loaded yet (theme XAML parses before plugin DLLs), the markup hooks `ExtensionsLoaded` and rebinds when the plugin appears. If the plugin never loads (uninstalled), the binding silently no-ops.

This is the load-order safety net that `<UPS:MusicControl xmlns:UPS=clr-namespace:UniPlaySong.Controls;assembly=UniPlaySong>` doesn't have — that pattern crashes themes with `Cannot create unknown type` because WPF resolves `clr-namespace` before plugin assemblies are loaded.

#### Recommended bindable settings

| Property | Type | Behavior when set false |
|---|---|---|
| `EnableMusic` | bool | Game-specific music stops; default music continues if `EnableDefaultMusic` is true |
| `EnableDefaultMusic` | bool | Fallback ambient/Bundled Ambient music stops |
| `RadioModeEnabled` | bool | Disables continuous pool-based playback |
| `PlayOnlyOnGameSelect` | bool | Music plays whenever browsing, not just on game selection |

`EnableMusic` and `EnableDefaultMusic` are deliberately separate layers. Toggle only `EnableMusic` off → game music stops, default ambient continues (UPS's longstanding fallback). Toggle both off → full silence. Themes can offer "music while browsing" toggles independently from "any music at all" toggles.

Any other public property on `UniPlaySongSettings` is also bindable, but the four above are the canonical theme-integration surface.

#### Debugging

If a theme's `{PluginSettings}` binding doesn't work:

1. **Check plugin source name**: theme must use `Plugin=UniPlaySong` (matches `SourceName` in `AddSettingsSupport`). Case-sensitive.
2. **Check path**: must be the property name only (`EnableMusic`), no `Settings.` prefix — Playnite prepends `SettingsRoot` automatically.
3. **Check UPS version**: `AddSettingsSupport` was added in v1.4.6. Older UPS won't expose any settings.
4. **Check binding mode**: theme toggles need `Mode=TwoWay` to write back; one-way bindings only read.
5. **WPF binding diagnostics**: enable PresentationTraceSources in the theme XAML (`<CheckBox PresentationTraceSources.TraceLevel="High" .../>`) and check Playnite's `extensions.log` for `BindingExpression path error`.

#### `PlayGameMusic` Decision Matrix (v1.4.6+)

`MusicPlaybackService.PlayGameMusic` is the canonical entry point for all playback decisions. After v1.4.6's settings-routing fixes, every settings-change handler routes through `PlayGameMusic` (rather than calling `Stop()` directly), letting it decide what should play based on the full settings state:

| Game music allowed here | Default music allowed here | Game has music? | Result |
|---|---|---|---|
| ✓ | ✓ | yes | Game music plays |
| ✓ | ✓ | no  | Default music (Bundled / Native / Pool / CustomFile) plays |
| ✓ | ✗ | yes | Game music plays |
| ✓ | ✗ | no  | Silence (no fallback configured) |
| ✗ | ✓ | yes | **Default music plays** (game songs cleared in the pre-default block) |
| ✗ | ✓ | no  | Default music plays |
| ✗ | ✗ | yes | Silence |
| ✗ | ✗ | no  | Silence |

"Allowed here" (1.9.4+): game music is `AllowsGameMusicInMode` (`EnableMusic` + `MusicState`), default music is `AllowsDefaultMusicInMode` (`EnableDefaultMusic` + `DefaultMusicState`), each for the current Desktop/Fullscreen mode. Radio follows `AllowsAnyMusicInMode` (either one), checked in `StartRadioPlayback`.

**`UniPlaySongSettings.AllowsMusicInMode(bool)` is the single mode-state rule.** `ShouldPlayMusic`
and `RandomPickerMonitor` both read it, so "Where Music Plays" cannot come to mean different things
in different places — which is exactly how the picker came to ignore it before 1.8.7. Only the
mode-state half is shared: the rest of `ShouldPlayMusic` (first-select skip, login skip, the Desktop
auto-play lock) describes how a library *selection* arrived and does not apply to a modal dialog the
user opened deliberately.

**Don't call `Stop()` directly from settings or game-selection handlers** — always go through `PlayGameMusic`. `Stop()` is for "no playback should be happening at all" (e.g., no music allowed in this mode - `AllowsAnyMusicInMode` false - or theme overlay active). The handler doesn't know that combination of facts; only `PlayGameMusic` does.

**Same rule applies to `HandleGameSelected`**: game music off or not allowed in this mode still calls `PlayGameMusic(game, ...)` (when default music is allowed and the Desktop auto-play lock is open) so the default-music fallback can fire — game music being off doesn't mean no audio should play. Only the `game == null` case justifies a direct fade-out path.

#### Overlay-Blocked Game Stash (v1.4.6+)

When `HandleGameSelected` fires while `ThemeOverlayActive=true`, `ShouldPlayMusic` returns false and music gets stopped. The user later dismisses the overlay, but by that time `SelectedGames` may be empty (Aniki ReMake's welcome hub flow: user navigates the hub, no game card has focus). Recovery silently no-ops because `_getSelectedGame()` returns null.

**Mechanism** (`MusicPlaybackCoordinator.cs`):

```csharp
private Game _gameBlockedByOverlay;

// In HandleGameSelected:
if (!ShouldPlayMusic(game))
{
    if (_settings?.ThemeOverlayActive == true)
    {
        _gameBlockedByOverlay = game;  // stash for later
    }
    _playbackService?.Stop();
    return;
}

// In HandleThemeOverlayChange(false):
if (_playbackService?.IsLoaded != true)
{
    var selected = _getSelectedGame();
    var game = selected ?? _gameBlockedByOverlay;
    var consumedFromStash = (selected == null && _gameBlockedByOverlay != null);
    _gameBlockedByOverlay = null;  // single-shot consumption
    if (game != null && ShouldPlayMusic(game))
    {
        _playbackService?.PlayGameMusic(game, _settings, false);
    }
}
```

**Properties of the stash**:
- **Single-shot**: cleared after read, even if not consumed. Prevents stale stash from leaking into a future unrelated overlay-clear.
- **Gated by `ThemeOverlayActive`**: only stashes when the block reason was specifically the overlay. Other block reasons (`EnableMusic=false`, `MusicState` mismatch, login skip) shouldn't auto-resume on overlay clear.
- **Defense in depth**: even when the upstream theme fixes its timing (e.g. Aniki's `IsWelcomeHubOpen=false` at hub-start-close instead of fully-closed), the stash still handles edge cases like interrupted transitions or future timing regressions.

#### `IsLoaded` vs `IsPaused`/`IsPlaying` for Recovery Guards

`HandleThemeOverlayChange(false)` and `HandleVideoStateChange(false)` need to decide whether to start music after their pause source is removed. The right question is **"is there no song open?"** (`IsLoaded == false`), not "is the player not currently playing?" (`IsPlaying == false && IsPaused == false`).

Why: the multi-source pause stack often holds unrelated pause sources when overlay/video clears. If `Video` pause is still active when `ThemeOverlay` is removed, `IsPaused == true` and the recovery would skip — but the music could still be loaded fine and just need the multi-source stack to drain naturally. `IsLoaded == false` correctly identifies "no song open, fresh start needed" without conflating it with pause state.

---

## Theme Integration Internals (UPS_MusicControl)

### Overview

UniPlaySong exposes a PluginControl called `UPS_MusicControl` that allows themes to pause/resume music through XAML bindings. This uses a multi-source pause system to prevent conflicts with other pause reasons.

### Architecture

**Location**: `Controls/MusicControl.xaml.cs`

**Control Registration** (in `UniPlaySong.cs`):
```csharp
AddCustomElementSupport(new AddCustomElementSupportArgs
{
    SourceName = "UPS",
    ElementList = new List<string> { "MusicControl" }
});
```

**Control Creation**:
```csharp
public override Control GetGameViewControl(GetGameViewControlArgs args)
{
    if (args.Name == "MusicControl")
    {
        return new Controls.MusicControl(_settings);
    }
    return null;
}
```

### State Variables

**MusicControl State**:
```csharp
private static UniPlaySongSettings _settings;           // Shared settings reference
private static readonly List<MusicControl> _musicControls;  // All active instances
```

**Settings Properties**:
```csharp
// UniPlaySongSettings.cs
public bool VideoIsPlaying { get; set; }      // Set by MediaElementsMonitor
public bool ThemeOverlayActive { get; set; }  // Set by MusicControl
```

**Video-detection condition (`MediaElementsMonitor.Timer_Tick`)**: a theme `MediaElement` only counts as "playing" — i.e. only sets `VideoIsPlaying = true` and pauses UPS music — when it is *audible*:

```csharp
bool isPlaying = mediaElement.HasAudio && !mediaElement.IsMuted && mediaElement.Volume > 0;
```

This is why a theme dev can keep UPS music playing over a decorative video simply by muting it (`IsMuted="True"` or `Volume="0"`): the monitor skips muted/silent video, so it never raises the `Video` pause source. Documented for theme devs in `THEME_INTEGRATION_GUIDE.md` ("Keep music playing during decorative videos"). Note this is `MediaElement.IsMuted` (a WPF property on the theme's own video element), *not* Playnite's `ApplicationSettings.Fullscreen.IsMusicMuted` (which UPS sets in `SuppressNativeMusic` to mute Playnite's native background music).

### Data Flow

**Theme sets Tag="True"**:
```
1. TagProperty.OnTagChanged() fires
2. MusicControl.UpdateMute() aggregates all Tag values
3. _settings.ThemeOverlayActive = true
4. PropertyChanged event fires
5. UniPlaySong.OnSettingsChanged() receives event
6. MusicPlaybackCoordinator.HandleThemeOverlayChange(true)
7. MusicPlaybackService.AddPauseSource(PauseSource.ThemeOverlay)
8. MusicFader.Pause() - smooth fade-out
```

**Theme sets Tag="False"**:
```
1. TagProperty.OnTagChanged() fires
2. MusicControl.UpdateMute() aggregates all Tag values
3. _settings.ThemeOverlayActive = false
4. PropertyChanged event fires
5. UniPlaySong.OnSettingsChanged() receives event
6. MusicPlaybackCoordinator.HandleThemeOverlayChange(false)
7. MusicPlaybackService.RemovePauseSource(PauseSource.ThemeOverlay)
8. If no other pause sources: MusicFader.Resume() - smooth fade-in
9. If music not loaded: PlayGameMusic() starts fresh
```

### Multi-Source Pause System

**Location**: `Services/MusicPlaybackService.cs`

```csharp
// Pause source enum (Models/PauseSource.cs)
public enum PauseSource
{
    Video,                    // MediaElementsMonitor detected video
    Manual,                   // User manually paused via top panel button
    Settings,                 // Settings being changed
    ViewChange,               // Mode switching (desktop ↔ fullscreen)
    DefaultMusicPreservation, // Default music position saved during switch
    ThemeOverlay,             // Theme MusicControl Tag=True
    FocusLoss,                // Playnite window lost focus (PauseOnFocusLoss setting)
    Minimized,                // Playnite window minimized (PauseOnMinimize setting)
    SystemTray,               // Playnite hidden in system tray (PauseWhenInSystemTray setting)
    GameStarting,             // Game is launching (PauseOnGameStart setting)
    SystemLock,               // Windows session locked via Win+L (PauseOnSystemLock setting)
    ExternalAudio,            // Another app is producing audio (PauseOnExternalAudio setting)
    Idle                      // No keyboard/mouse input for configured duration (PauseOnIdle setting)
}

// Active sources tracking
private readonly HashSet<PauseSource> _activePauseSources;
private bool _isPaused => _activePauseSources.Count > 0;
```

**Source categories**:
- **Transient sources** (`Video`, `Settings`, `ViewChange`, `DefaultMusicPreservation`, `ThemeOverlay`) — cleared automatically by `ClearAllPauseSources()` during game music transitions.
- **Preserved sources** (`Manual`, `FocusLoss`, `Minimized`, `SystemTray`, `ExternalAudio`, `Idle`) — survive `ClearAllPauseSources()` and must be cleared by their own handlers (user press play, window events, poll timer, etc.).

**Key methods**:

| Method | Behavior |
|--------|----------|
| `AddPauseSource(source)` | Adds source to set; calls `_fader.Pause()` if this is the first source (transitions from playing to paused). |
| `RemovePauseSource(source)` | Removes source from set; if all sources cleared and player is actively playing, calls `_fader.Resume()`. If player is loaded but not active (song loaded during manual pause), starts playback with `Play()` + `FadeIn()`. |
| `AddPauseSourceImmediate(source)` | Like `AddPauseSource`, but cancels any active fade and pauses the player directly (no fade-out). Used by external audio detection when instant mode is enabled. |
| `RemovePauseSourceImmediate(source)` | Like `RemovePauseSource`, but resumes at full volume instantly (no fade-in). Handles all three resume paths: active player, loaded-but-inactive, and deferred game. |
| `ClearAllPauseSources()` | Clears all **transient** sources. Preserves `Manual`, `FocusLoss`, `Minimized`, `SystemTray`, `ExternalAudio`, and `Idle`. Only calls `_fader.Resume()` if zero sources remain after clearing. |

**Radio Mode playing through games**: `SetGameSession(Guid?)` records which game is running. While Radio Mode is what's playing, `RadioPlayThroughPolicy.ShouldSuppress` ignores the six sources a game session raises (`GameStarting`, `FocusLoss`, `Minimized`, `SystemTray`, `Idle`, `ExternalAudio`) for every game (`RadioPlaysThroughGames`) or only the listed ones (`RadioPlayThroughGameIds`, 1.9.8+). Every other source still pauses.

**Manual pause and game switching**: When the user manually pauses and then switches games, `PlayGameMusic()` loads the new song (updating `CurrentSongPath` and firing `OnSongChanged` for Now Playing), but checks `_isPaused` after `ClearAllPauseSources()`. Since `Manual` is preserved, `_isPaused` remains true and `Play()`/`FadeIn()` are skipped. The song is loaded but silent. When the user presses play, `RemovePauseSource(Manual)` detects the loaded-but-not-active state and starts playback with fade-in.

### External Audio Detection

Polls Windows audio sessions via NAudio `CoreAudioApi` to detect when other applications produce audio. Implementation in `UniPlaySong.OnExternalAudioPollTick()`.

**Detection flow** (per poll tick):
1. `MMDeviceEnumerator.GetDefaultAudioEndpoint(Render, Multimedia)` → default output device
2. `device.AudioSessionManager.Sessions` → enumerate all active sessions
3. Skip: own PID (Playnite), PID 0, `IsSystemSoundsSession`, excluded app process names
4. Check `AudioMeterInformation.MasterPeakValue > threshold` — if any session is producing audio, `audioFound = true`
5. Debounce via consecutive-poll counters before pausing or resuming

**Two operating modes** (controlled by `IsExternalAudioInstantMode` — true when debounce=0 or instant pause toggle is on):

| Parameter | Normal Mode | Instant Mode |
|-----------|-------------|--------------|
| Poll interval | 1000ms | 500ms |
| Peak threshold | 0.01 | 0.005 |
| Pause/resume | `AddPauseSource` (faded) | `AddPauseSourceImmediate` (instant) |

**Instant pause tracking**: `_externalAudioPausedInstantly` field records which mode was used for the current pause. Resume always uses the matching method, preventing fader state desync if the user toggles the setting mid-pause.

**App exclusion list**: Comma-separated process names in `ExternalAudioExcludedApps` setting, parsed into a `HashSet<string>` (case-insensitive). Cache rebuilt only when the setting string changes. Process names resolved via `Process.GetProcessById()` inside the session loop. OBS (`obs64, obs32`) excluded by default — screen recorders mirror system audio through their own sessions, causing feedback loops.

**Settings** (Pauses → External Audio):
- `PauseOnExternalAudio` (bool, default false) — master toggle
- `ExternalAudioDebounceSeconds` (int, default 0) — 0-10 seconds of external audio before pausing, 0 = instant
- `ExternalAudioResumeDelaySeconds` (int, default 2) — 0-15 seconds of unbroken silence before resuming; any sound restarts the count (issue #78). `ExternalAudioResumeDelayMigrated` copies an existing non-zero debounce into it once
- `ExternalAudioInstantPause` (bool, default false) — bypass fade transitions
- `ExternalAudioExcludedApps` (string, default "obs64, obs32") — comma-separated process names

### Idle / AFK Detection

Polls keyboard/mouse inactivity via Win32 `GetLastInputInfo()` P/Invoke. One timer,
`UniPlaySong.OnIdlePollTick()`, drives **three independent features**; each has its own toggle and
its own timeout, and each is evaluated from the same `idleMs` reading.

**Detection flow** (per poll tick, every 10 seconds):
1. `GetLastInputInfo()` → returns `LASTINPUTINFO.dwTime` (tick count of last input event)
2. `(uint)Environment.TickCount - dwTime` → milliseconds since last input (unsigned arithmetic handles 24.8-day wrap)
3. Compare against each enabled feature's own `* 60 * 1000` threshold
4. Fast-exits before any of this when all three toggles are off, clearing anything it had applied

**The three features and how each acts:**

| Feature | Settings | Page | What it does when idle |
|---|---|---|---|
| Pause | `PauseOnIdle`, `IdleTimeoutMinutes` (15) | Pauses → Common Events | `AddPauseSource(Idle)` / `RemovePauseSource(Idle)`, faded |
| Lower volume | `LowerVolumeOnIdle`, `IdleVolumeTimeoutMinutes` (10) | Live Effects → Volume | Steps a multiplier to 0.25 over ~2.5s via `_idleVolumeFadeTimer`; `RestoreIdleVolume()` on input |
| Calm Down | `CalmDownOnIdle`, `CalmDownIdleTimeoutMinutes` (10) | Live Effects → Calm Down | Sets `CalmDownIdleActive`; `CalmDownProcessor` ramps on the audio thread |

All three default **off**.

**Calm Down on idle does not touch `CalmDownModeEnabled`.** That is a persisted setting; writing it
would save to disk, tick the settings checkbox, and — the real hazard — releasing on input would
switch off a Calm Down the user had turned on themselves. Idle instead sets the runtime-only
`CalmDownIdleActive`, and `CalmDownProcessor` reads `CalmDownModeEnabled || CalmDownIdleActive`, so
the two are independent routes to the same ramp.

That flag is `[JsonIgnore]`, which means a settings save — which round-trips through a JSON clone —
drops it. The poll therefore **re-asserts it every tick** rather than setting it once on the
transition; otherwise an unrelated save during an idle stretch would quietly lift Calm Down until
the next keypress. The write is guarded on a value change so it does not raise `PropertyChanged`
every 10 seconds. The flag is filed in `SettingsGroups.NeverReset`, not a reset group.

Enabling `CalmDownOnIdle` also forces the NAudio backend in `CreateMusicPlayer()`, the same way
`CalmDownModeEnabled` does — deciding it at idle time would mean swapping the player mid-idle, which
restarts the song.

**Known limitation — gamepad input does not count as activity.** `GetLastInputInfo` tracks only keyboard and mouse, so a controller-only session reads as idle while the user is actively browsing. This affects **all three** features that share `OnIdlePollTick`: `PauseOnIdle`, `LowerVolumeOnIdle` and `CalmDownOnIdle`.

*Why the key-simulation does not save us.* Playnite does translate some controller input into key presses, but via `User32.SendMessage(hwnd, WM_KEYDOWN, ...)` — see `Playnite/Input/GameController.cs`, `SendKeyInput`. `SendMessage` posts straight to one window's message queue and bypasses the raw input stack, so the OS input timer never sees it; only `SendInput`/`keybd_event` would update `GetLastInputInfo`. The translation is also conditional (`SimulateAllKeys`, or `SimulateNavigationKeys` for D-pad directions only), so face buttons produce no key at all. This matches Windows' general behaviour — gamepads do not hold off the screensaver either.

*Already observed once.* The v1.6.x fix for the audio device being torn down mid-game notes it was "worst with controller-only sessions, which read as idle to Windows' keyboard/mouse-only idle detection". That was patched by holding the device open while a game runs — a workaround for one symptom, not for the blindness itself.

*Fix path when it is picked up.* `ControllerDetectionService` already carries the XInput P/Invoke with multi-DLL fallback, and `XINPUT_STATE.dwPacketNumber` — declared but currently unused — increments on every state change. Polling it in `OnIdlePollTick` and treating a changed packet number as input would clear all three features at once. Worth gating on a connected controller (or on Fullscreen) so unconnected slots are not polled 1–2×/sec forever. Note this changes behaviour for the two existing features, not just Calm Down.

### Integration Points

**UniPlaySong.cs Event Handlers**:
```csharp
private void OnSettingsChanged(object sender, PropertyChangedEventArgs e)
{
    if (e.PropertyName == nameof(UniPlaySongSettings.VideoIsPlaying))
    {
        _coordinator.HandleVideoStateChange(_settings.VideoIsPlaying);
    }
    else if (e.PropertyName == nameof(UniPlaySongSettings.ThemeOverlayActive))
    {
        _coordinator.HandleThemeOverlayChange(_settings.ThemeOverlayActive);
    }
}
```

### Theme Usage

Theme-facing XAML for `UPS_MusicControl` — quick start, `DataTrigger`/`MultiDataTrigger` styles,
Radio Mode gating, and the ANIKI REMAKE reference — lives in
[THEME_INTEGRATION_GUIDE.md](Theme%20Support/THEME_INTEGRATION_GUIDE.md). That guide is the one kept current for
theme developers; this section covers only how UPS implements the control internally.

### Debugging Theme Integration

**Check MusicControl Creation**:
```
[GetGameViewControl] Creating MusicControl instance for theme
[MusicControl] Instance created
[MusicControl] Loaded (total instances: 1)
```

**Check Tag Changes**:
```
[MusicControl] Tag changed: False -> True
[MusicControl] Setting ThemeOverlayActive=true (was false)
HandleThemeOverlayChange: ThemeOverlayActive=true - adding ThemeOverlay pause source
Pause added: ThemeOverlay (total sources: 1) - fading out
```

**Check Resume**:
```
[MusicControl] Tag changed: True -> False
[MusicControl] Setting ThemeOverlayActive=false (was true)
HandleThemeOverlayChange: ThemeOverlayActive=false - removing ThemeOverlay pause source
Pause removed: ThemeOverlay - resuming playback (no pause sources remaining)
```

---

## Audio Capture: Approaches Ruled Out

Getting one application's isolated audio on Windows has four obvious-looking answers that do not
work for a no-admin Playnite plugin. All four were verified against primary Microsoft documentation
before `SpotifyLoopback.dll` was written. **Do not revisit them** — this list exists so the dead ends
are not re-derived.

| Approach | Why it fails |
|---|---|
| Register our own virtual audio device at runtime | Impossible. Virtual endpoints are created by **SysAudio (kernel-mode)**, and `KSCATEGORY_AUDIO_DEVICE` is reserved exclusively for it. SysVAD needs test-signing, a trusted cert and a reboot. |
| Classic WASAPI render loopback | Captures the **full system mix** only. Cannot isolate one application. |
| Bundle VB-Cable / VoiceMeeter | The licence permits redistribution, but it is still a **driver install** and a worse experience than the native API. Fallback only. |
| Equalizer APO | System- or device-wide effects, requires install plus reboot, and cannot be scoped to one app. |

**The working answer is Process Loopback Capture** (`ActivateAudioInterfaceAsync` with
`AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS` and `INCLUDE_TARGET_PROCESS_TREE`), which needs no cable, no
driver and no admin.

**Why a native shim is unavoidable.** NAudio's `WasapiLoopbackCapture` is system-mix-only and does
not support process loopback ([NAudio issue #878](https://github.com/naudio/NAudio/issues/878), still
open). The API requires an async COM completion handler and an activation-params blob, which is
impractical from .NET Framework 4.6.2 P/Invoke — hence `native/SpotifyLoopback/`, an ordinary DLL
shipped in the extension folder rather than a driver.

The OS floor and the dry-output mute invariant that follow from this live in
[SPOTIFY_INTEGRATION.md](features/SPOTIFY_INTEGRATION.md#live-effects--visualizer-on-spotify-v165-experimental).

---

## Debugging Tips

### State Inspection

**Check Current State:**
```csharp
// In MusicPlaybackService
_fileLogger?.Info($"CurrentGameId: {_currentGameId}");
_fileLogger?.Info($"CurrentSongPath: {_currentSongPath}");
_fileLogger?.Info($"IsPlayingDefaultMusic: {_isPlayingDefaultMusic}");
_fileLogger?.Info($"IsPaused: {_isPaused}");
```

**Check Coordinator State:**
```csharp
// In MusicPlaybackCoordinator
_fileLogger?.Info($"FirstSelect: {_firstSelect}");
_fileLogger?.Info($"LoginSkipActive: {_loginSkipActive}");
_fileLogger?.Info($"SkipFirstSelectActive: {_skipFirstSelectActive}");
```

### Common Issues

**Music Not Playing:**
1. Check `ShouldPlayMusic()` return value
2. Check skip flags (`_loginSkipActive`, `_skipFirstSelectActive`)
3. Check `EnableMusic` setting
4. Check `MusicVolume > 0`
5. Check `VideoIsPlaying` (should be false)

**Default Music Not Resuming:**
1. Check `_isPlayingDefaultMusic` state
2. Check `_defaultMusicPausedOnTime` value
3. Check `_lastDefaultMusicPath` matches current path
4. Check `_isPaused` state

**Randomization Not Working:**
1. Check `RandomizeOnEverySelect` or `RandomizeOnMusicEnd` settings
2. Check `songs.Count > 1` (need multiple songs)
3. Check `_previousSongPath` tracking

