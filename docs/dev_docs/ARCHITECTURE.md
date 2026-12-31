# UniPlaySong - Architecture Documentation

## Overview

UniPlaySong is a Playnite extension that provides console-like game music preview functionality. The architecture attempts to follow a **service-oriented design pattern** with clear separation of concerns, dependency injection, and centralized state management. Most of the architecture was modeled off of PlayNiteSound as a foundation/

## Architecture Principles

1. **Service-Oriented Design**: Core functionality is organized into services with well-defined interfaces
2. **Dependency Injection**: Services receive dependencies through constructors for testability
3. **Centralized State Management**: `MusicPlaybackCoordinator` centralizes all playback decision logic
4. **Event-Driven Communication**: Services communicate via events and callbacks
5. **Interface-Based Design**: Services implement interfaces for flexibility and testability

## Project Structure

All C# source lives under `src/`. Counts below are indicative of relative weight, not exact —
this map is deliberately directory-level, because the per-file tree it replaced had drifted out
of date (it was missing five directories that had existed for months). Use it to find the right
neighbourhood, then let the compiler and search tell you the rest.

| Directory | Scale | What lives there |
|---|---|---|
| `Services/` | ~74 files | The bulk of the plugin. Playback (`MusicPlaybackService`, `MusicPlaybackCoordinator`), both audio backends (`NAudioMusicPlayer`, `SDL2MusicPlayer`), Spotify (`Services/Spotify/`), downloads, normalization, trimming, settings. |
| `Common/` | ~34 files | Shared utilities: `Constants`, `FileLogger`, `DialogHelper`, `PlayniteThemeHelper`, WASAPI/COM helpers. |
| `Views/` | 19 + 18 XAML | Dialogs. Desktop and controller-first variants are currently separate implementations (e.g. `AmplifyDialog` vs `ControllerAmplifyDialog`). |
| `Models/` | ~15 files | Data structures and enums, including `PauseSource`. |
| `Audio/` | ~14 files | DSP: `EffectsChain`, sample providers, and the native shim binding under `Audio/Native/`. |
| `Controls/` | 11 + 7 XAML | Theme-facing custom elements registered via `AddCustomElementSupport` — `UPS_MusicControl` and friends. |
| `DeskMediaControl/` | 11 + 1 XAML | Desktop top-panel media controls and the Music Library Dashboard. |
| `Downloaders/` | ~8 files | KHInsider and YouTube sources behind `IDownloader`. |
| `Handlers/` | ~8 files | Playnite event handling split out of the plugin entry point. |
| `Features/` | 6 + 2 XAML | Self-contained features (e.g. `MusicInfoCard/`) with their own Views/ViewModels. |
| `IconGlow/` | ~6 files | Sidebar and list hover glow effects. |
| `ViewModels/` | ~5 files | MVVM view models for the larger dialogs. |
| `Monitors/` | ~6 files | External-state watchers: the video detector, external audio (`ExternalAudioMonitor`), idle/AFK (`IdleMonitor`), the Random Game Picker. |
| `Players/` | ~3 files | `MusicFader` and playback-timing helpers. |
| `Menus/` | ~3 files | Game and main-menu item construction; `GameMenuBuilder` builds the game right-click menu. |
| `Localization/` | 1 XAML | `en_US.xaml` string resources (extraction still pending). |
| `DefaultMusic/`, `Jingles/`, `Images/` | assets | Bundled audio and image assets, no code. |

**Entry point:** `src/UniPlaySong.cs` — the `GenericPlugin` subclass. At ~4,900 lines it is the
largest single file in the project; its `#region` blocks act as de-facto module boundaries.

**Root files:** `UniPlaySong.sln`, `extension.yaml` (manifest — generated, do not hand-edit),
`version.txt` (version single source of truth), `scripts/` (build and packaging).

## Core Architecture Components

### 1. Plugin Entry Point (`UniPlaySong.cs`)

The main plugin class that:
- Initializes all services in dependency order
- Subscribes to Playnite events (`OnGameSelected`, `OnApplicationStarted`, etc.)
- Manages native music suppression
- Provides public API for other extensions
- Handles controller login bypass monitoring
- Delegates dialog operations to specialized handlers

**Key Responsibilities:**
- Service initialization and lifecycle management
- Event subscription and delegation to coordinator
- Native music suppression (SDL2_mixer integration)
- Controller input monitoring for login screens
- Menu registration and action delegation

**Refactored Structure (v1.1.0+):**
The main plugin file has been refactored for maintainability. Large code blocks have been extracted to dedicated handler classes in the `Handlers/` folder:
- `ControllerDialogHandler`: Controller-friendly dialog operations (set/clear primary song, delete songs, download)
- `NormalizationDialogHandler`: Audio normalization progress dialogs and operations
- `TrimDialogHandler`: Audio trimming progress dialogs and operations

Public methods in `UniPlaySong.cs` now delegate to these handlers, keeping the main file focused on initialization, event handling, and coordination.

Later moves out of the plugin follow the same shape: built once, given their dependencies, reading settings live through a `Func` (a settings save replaces the whole settings object):
- `Menus/GameMenuBuilder`: the game right-click menu (`GetGameMenuItems` forwards to it)
- `Services/AutoDownloadService`: auto-download and auto-tag on library update and on install
- `Monitors/ExternalAudioMonitor` and `Monitors/IdleMonitor`: the external-audio and idle/AFK polls
- `Services/Spotify/SpotifyAutoLauncher`: "Launch Spotify on startup"
- `UniPlaySongSettings.Presets.cs`: the reverb, style and icon-glow preset tables (a partial class)
- `Services/PlayniteFullscreenSettings`: Playnite's private Fullscreen settings (Background Volume, Swap
  Confirm/Cancel) through reflection, and a change event. No UPS logic; the volume rule stays in the plugin
- `Common/OneTimeWarnings`: once-per-session notifications, withdrawn when their condition clears
- `ControllerEventRouter.Route`: where every controller press goes (login bypass, embedded theme buttons,
  the UPS dialog stack); the plugin's SDK overrides are one-liners

### 2. Music Playback Coordinator (`MusicPlaybackCoordinator`)

**Central decision-making component** that:
- Determines when music should play (`ShouldPlayMusic()`)
- Manages skip logic (first selection, login skip)
- Coordinates between settings and playback service
- Handles view changes and video state changes

**State Management:**
- `_firstSelect`: Tracks if this is the first game selection
- `_loginSkipActive`: Tracks if login skip is active
- `_skipFirstSelectActive`: Tracks if skip window is active
- `_hasSeenFullscreen`: Tracks if fullscreen mode has been entered

**Key Methods:**
- `ShouldPlayMusic(Game game)`: Central gatekeeper for all playback decisions
- `HandleGameSelected(Game game, bool isFullscreen)`: Processes game selection
- `HandleLoginDismiss()`: Handles login screen dismissal
- `HandleVideoStateChange(bool isPlaying)`: Pauses/resumes on video playback

### 3. Music Playback Service (`MusicPlaybackService`)

**High-level playback orchestration** that:
- Manages song selection (primary songs, randomization)
- Handles fade-in/fade-out transitions
- Manages default music fallback
- Tracks playback state (current game, current song, pause state)
- Implements preview mode (restart songs after duration)

**One instance per session.** A backend swap (Live Effects toggle, chiptune switch) keeps the service and calls `ReplacePlayer`, which stops playback, moves the `MediaEnded`/`CrossfadePromoted` hooks and rebuilds the fader. Pause sources, radio state and the idle multiplier survive, and every consumer that holds the service keeps working.

**Key Features:**
- **Primary Song Support**: Plays designated primary song first, then randomizes
- **Default Music Fallback**: Plays default music when games have no music files
- **Position Preservation**: Saves/resumes default music position when switching games
- **Preview Mode**: Restarts songs after configured duration (15-300 seconds)
- **Randomization**: Random song selection on game change or song end

**State Tracking:**
- `_currentGameId`: Currently selected game ID
- `_currentSongPath`: Currently playing song path
- `_previousSongPath`: Last played song (for randomization avoidance)
- `_isPlayingDefaultMusic`: Tracks if default music is playing
- `_defaultMusicPausedOnTime`: Saved position for default music resume

### 4. Settings Service (`SettingsService`)

**Centralized settings management** that:
- Loads/saves settings from Playnite's settings storage
- Provides automatic settings change notifications via events
- Manages settings versioning and migration
- Provides thread-safe settings access

**Event System:**
- `SettingsChanged`: Fired when settings are reloaded
- `SettingPropertyChanged`: Fired when individual properties change

**Benefits:**
- Single source of truth for settings
- Automatic propagation to all subscribers
- No manual `UpdateSettings()` calls needed

### 5. File Service (`GameMusicFileService`)

**File system operations** for:
- Locating game music directories
- Enumerating available songs for games
- Managing primary song files
- File existence and validation

**Directory Structure:**
```
%APPDATA%\Playnite\ExtraMetadata\UniPlaySong\Games\{GameId}\
```

### 6. Download Manager (`DownloadManager`)

**Download orchestration** that:
- Coordinates between download sources (KHInsider, YouTube)
- Manages download queue and retry logic
- Handles failed download tracking
- Provides search result caching

**Download Sources:**
- **KHInsider**: Direct album/song downloads from khinsider.com
- **YouTube**: YouTube playlist/track downloads via yt-dlp

### 7. Audio Normalization Service (`AudioNormalizationService`)

**EBU R128 audio normalization** that:
- Normalizes audio files to consistent loudness levels
- Uses FFmpeg for audio processing
- Preserves original files (optional)
- Provides progress reporting
- **Parallel bulk processing** for faster operations (v1.1.3+)

**Normalization Parameters:**
- Target Loudness: -16.0 LUFS (EBU R128 standard)
- True Peak: -1.5 dBTP
- Loudness Range: 11.0 LU

**Parallel Processing (v1.1.3+):**
- Bulk normalization processes up to 3 files simultaneously
- Bulk silence trimming also processes up to 3 files simultaneously
- Uses `Math.Min(Environment.ProcessorCount, 3)` for safe parallelism cap
- Thread-safe counters with `Interlocked.Increment`
- Thread-safe failed files collection with `ConcurrentBag<string>`
- Playback stopped once at start, not per-file

### 8. Waveform Trim Service (`WaveformTrimService`)

**Precise audio trimming with visual waveform editing** that:
- Generates waveform data for visual display using NAudio
- Applies precise trim points using FFmpeg
- Preserves original files in `PreservedOriginals/` folder
- Supports both desktop (mouse) and controller (D-pad) interfaces

**Key Features:**
- **Waveform Generation**: Uses NAudio `AudioFileReader` to extract ~1000 samples for smooth display
- **Precise Trimming**: FFmpeg handles format-aware trimming with codec-specific encoding
- **Two Interface Modes**:
  - Desktop: Canvas-based waveform with draggable markers
  - Controller: Two-step flow (file selection → waveform adjustment via D-pad)

**Fullscreen/Controller Support:**
The Precise Trim feature is **fully usable in Playnite's Fullscreen Mode** with complete Xbox controller support. Users can trim audio files from the couch without needing a keyboard or mouse. The controller dialog provides:
- Large, controller-friendly UI optimized for TV viewing
- Visual feedback with button prompts and sound cues
- Continuous D-pad input with smooth, consistent marker movement

**Controller Scheme (Waveform Editor Step):**
| Input | Action |
|-------|--------|
| D-Pad Left | Move start marker earlier (0.5s steps) |
| D-Pad Right | Move start marker later (0.5s steps) |
| D-Pad Up | Move end marker later / extend (0.5s steps) |
| D-Pad Down | Move end marker earlier / shorten (0.5s steps) |
| Left Bumper (LB) | Contract window (move both edges inward) |
| Right Bumper (RB) | Expand window (move both edges outward) |
| A Button | Preview the kept portion |
| B Button | Go back to file selection |
| X Button | Apply trim and save |
| Y Button | Reset to full duration |

**Continuous D-Pad Navigation:**
When holding D-pad directions, the markers move continuously with:
- Initial delay: 200ms before continuous movement begins
- Repeat interval: 50ms for smooth, precise control
- Fixed 0.5 second increments for predictable, clean adjustments

**Settings:**
- `PreciseTrimSuffix`: Suffix for trimmed files (default: `-ptrimmed`)

### 9. Dialog Handlers (`Handlers/`)

**Extracted dialog operation handlers** that encapsulate complex UI operations:

#### ControllerDialogHandler
Handles controller-friendly (fullscreen mode) dialog operations:
- `ShowSetPrimarySong(Game)`: File picker for setting primary song
- `ClearPrimarySong(Game)`: Clears primary song with notification
- `ShowDeleteSongs(Game)`: Multi-select dialog for deleting songs
- `ShowDownloadDialog(Game)`: Controller-optimized download dialog
- `ShowNormalizeIndividualSong(Game)`: File picker for normalizing single song
- `ShowTrimIndividualSong(Game)`: File picker for silence-trimming single song

#### NormalizationDialogHandler
Handles audio normalization operations:
- `NormalizeAllMusicFiles()`: Bulk normalize entire library
- `NormalizeSelectedGames(List<Game>)`: Normalize selected games
- `NormalizeSingleFile(Game, string)`: Normalize individual file
- `DeletePreservedOriginals()`: Delete backup files
- `RestoreNormalizedFiles()`: Restore from backups

#### TrimDialogHandler
Handles silence trimming operations:
- `TrimAllMusicFiles()`: Bulk trim silence from library
- `TrimSelectedGames(List<Game>)`: Trim selected games
- `TrimSingleFile(Game, string)`: Trim individual file

#### WaveformTrimDialogHandler
Handles precise waveform-based trim operations:
- `ShowPreciseTrimDialog(Game)`: Desktop waveform editor with mouse interaction
- `ShowControllerPreciseTrimDialog(Game)`: Controller-friendly two-step dialog

### 10. Desktop Top Panel Media Controls (`DeskMediaControl/`)

**Desktop mode media control buttons** in Playnite's top panel bar:

#### Components

**MediaControlIcons.cs**: Centralized IcoFont unicode constants for media control icons:
- `Play` (`\uECA6`): Play arrow icon
- `Pause` (`\uECA5`): Pause bars icon
- `Next` (`\uEC6E`): Skip/next icon
- Additional icons for future features (Stop, Previous, Shuffle, Volume)

**TopPanelMediaControlViewModel.cs**: ViewModel managing the top panel buttons. Every item is always
registered with Playnite and shown or hidden through `Visible`, decided by one pure rule, `Decide`
(per-button settings, auto-hide when nothing is loaded or Skip has one song, the Now Playing default-music
rule), so toggles apply live:
- **Play/Pause Button**: Always visible, toggles playback state
  - Shows pause icon (⏸) when music is playing (click to pause)
  - Shows play icon (▶) when music is paused/stopped (click to play)
- **Skip Button**: Skips to random different song
  - Greyed out (30% opacity) when only one song available
  - Full opacity and functional when 2+ songs available
  - Updates automatically after downloads/normalization

**NowPlayingPanel.cs / CompositionTicker.cs** (1.9.5+): the Now Playing title. A title wider than the panel scrolls,
animated by the system compositor (`Windows.UI.Composition`, a topmost `DesktopWindowTarget` on Playnite's window):
WPF draws the title once into a composition surface and a looping key-frame animation slides it at the display's
native refresh, with no per-frame work in Playnite (#55: 6.1% → 1.4% GPU at 120 Hz, 0% while paused). Because the
layer draws above all WPF content, `PlaceTicker` trims it to what WPF would show: every ancestor clip
(`VisualTreeHelper.GetClip`, layout clipping included) and the run of the strip that hit-tests to the panel, so a
theme button over its end cuts it there; the scroll distance is measured to that visible edge. Nothing moves while
the music is paused, the panel is hidden, Playnite is inactive or the title is hovered. Where the compositor is
unavailable (pre-1809, no D3D), or the user turns on "Use legacy scroll animation" (`UseLegacyNowPlayingAnimation`,
switched live through `SetLegacyAnimation`), the old `CompositionTarget.Rendering` loop runs instead. The panel no longer
overrides `Timeline.DesiredFrameRate` globally (that capped every theme's and add-on's animations).

**NowPlayingCard (.xaml/.cs), NowPlayingCardModel, NowPlayingCardTracks, CompositionBars, CompositionLayer** (1.9.5+): the
card that opens under Now Playing on hover (0.4 s, Normal-priority timer) or click. Its own window, owned through
`WindowInteropHelper.Owner` (WPF ownership would set Playnite's `HasChildWindow` and themes dim the main window),
`WS_EX_NOACTIVATE`, frosted with the compositor's blur-behind (`DialogHelper.EnableBlurBehind`; Windows 11's system
backdrop only draws for active windows). It reaches the rest of UniPlaySong only through `NowPlayingCardHost` delegates
built in `UniPlaySong.cs`; `NowPlayingCardTracks.Build` decides the list (game songs, Radio Up Next with the playing song
first, Spotify history read-only, none for default music). Placement: centred on Now Playing, top on the first visible
element below Playnite's `TopPanel` (hit-test walk; `CardTopEdge`). The playing row's bouncing bars are drawn by
`CompositionBars` over the row's still WPF bars; `CompositionLayer` is the compositor plumbing the ticker shares.
Since 1.9.6 the card also opens from the visualizer and peak meter (`ShowNowPlayingCardOnVisualizer`, independent of
`ShowNowPlayingCard`): the view model maps each item to its top-panel button and hangs the card from the item last
hovered or clicked (`CardAnchor`); placement, the hover corridor and window-follow all use that anchor.
`BannerLook` holds the card's looks (art blur and colour, tint, vignette, rim, glass tint), all bitmaps and brushes, no
WPF effects: Glass (D2) by default, Art (F) with `ShowNowPlayingCardArt`, D when the game has no art; the rest are kept,
unused, for the pop-out player. Hidden for look work: right-click the banner cycles every look, Ctrl+right-click hides
the art layers (`DevIndex`, `GlassBanner`, not persisted).
Right-clicking one of the game's songs (game-songs context only) offers Set/Clear primary song and Move to Recycle Bin:
`SongRecycler` lets the player go of the playing song (skip, or stop for a game's only song), waits for the file to be
free, then uses the shell's recycle; the host clears the primary song if needed and calls `InvalidateCacheForGame`. The
primary song's row is tinted (`PrimaryTint`), not starred: a star or heart is kept for a future "liked songs".

#### Key Features

- **Service Getter Pattern**: Uses `Func<IMusicPlaybackService>` instead of storing service directly, allowing proper resubscription when service is recreated (e.g., Live Effects toggle)
- **Event-Driven Updates**: Subscribes to `OnMusicStarted`, `OnMusicStopped`, `OnPlaybackStateChanged`, and `OnSongCountChanged` events
- **Dispatcher-Safe UI Updates**: All UI updates wrapped in `Application.Current?.Dispatcher?.Invoke()`

#### Integration with MusicPlaybackService

New interface members added for skip functionality:
- `void SkipToNextSong()`: Selects and plays a random different song
- `int CurrentGameSongCount`: Returns number of songs for current game
- `event Action OnSongCountChanged`: Fired when song count changes
- `void RefreshSongCount()`: Manually refreshes song count (called after downloads)

#### Usage

The controls are automatically registered via `GetTopPanelItems()` override in `UniPlaySong.cs`:
```csharp
public override IEnumerable<TopPanelItem> GetTopPanelItems()
{
    if (!IsDesktop) return Enumerable.Empty<TopPanelItem>();
    return _topPanelMediaControl?.GetTopPanelItems() ?? Enumerable.Empty<TopPanelItem>();
}
```

### 11. Music Library Dashboard (`DeskMediaControl/`)

**Full-page music library browser** accessible from the Playnite sidebar. Replaces the original narrow dashboard panel.

#### Architecture

- **MusicLibraryView.xaml/.cs**: Full-page WPF UserControl with three vertical sections: persistent now-playing bar (top), tab bar, scrollable content area. Returned by `GetSidebarItems()` as a `SiderbarItemType.View`.
- **MusicLibraryViewModel.cs**: Top-level ViewModel using the Func<> closure injection pattern. Manages now-playing state, game list, tab switching, search filtering, and delegates playback to `IDashboardPlaybackService`.
- **DashboardPlaybackService.cs**: Independent playback service with its own `NAudioMusicPlayer` instance. Coordinates with the main `MusicPlaybackService` via `PauseSource.Dashboard`. Supports single file, playlist (game songs), and radio mode (all library shuffle). Player is created lazily and disposed when dashboard closes.
- **IDashboardPlaybackService.cs**: Clean interface for dashboard playback operations.
- **GameCardItem.cs**: Display model for game grid cards (name, icon, song count, duration, playing state).
- **SongListItem.cs**: Display model for track lists (title, artist, game name, duration, playing state).

#### Key Design Decisions

- **Decoupled Player**: Dashboard owns its own NAudioMusicPlayer, never touches the main player directly. Only interaction is via `PauseSource.Dashboard` on the main service.
- **VisualizationDataProvider Swap**: When dashboard plays, it becomes `VisualizationDataProvider.Current`. On stop, restores the main player's provider.
- **Lazy Player Lifecycle**: NAudioMusicPlayer created on first play, fully disposed (WaveOutEvent, audio device, buffers) on dashboard close. No resources held when not in use.
- **Game-to-Directory Matching**: Game music directories use `game.Id.ToString()` as folder names. Dashboard resolves these to Playnite Game objects for cover art and display names.
- **Two-Phase Loading**: Game list appears immediately with names/song counts, cover art and durations load progressively in background.

### 12. Cleanup Operations (`UniPlaySong.cs`)

**Plugin data management** operations accessible via Settings → Cleanup tab:

**Methods:**
- `GetStorageInfo()`: Returns storage statistics (game count, file count, bytes, preserved files count/size)
- `DeleteAllMusic()`: Removes all game music folders and preserved originals, preserves settings
- `ResetSettingsToDefaults()`: Resets all settings to defaults while preserving tool paths (FFmpeg, yt-dlp)
- `FactoryReset()`: Complete reset - deletes all music, clears search cache, resets settings

**Storage Locations Cleaned:**
- `%APPDATA%\Playnite\ExtraMetadata\UniPlaySong\Games\*` - All game music folders
- `%APPDATA%\Playnite\ExtraMetadata\UniPlaySong\PreservedOriginals\` - Backup files
- `%APPDATA%\Playnite\ExtraMetadata\UniPlaySong\Temp\` - Temporary files (factory reset only)
- Search cache cleared (factory reset only)

**Safety Features:**
- Double-confirmation dialogs for destructive operations
- Music playback is stopped before any deletion
- Tool paths (FFmpeg, yt-dlp) preserved during settings reset (system-specific)
- Detailed logging of all operations

**Handler Pattern Benefits:**
- Reduces main plugin file size for better maintainability
- Encapsulates related operations together
- Uses `Func<UniPlaySongSettings>` for settings access (avoids stale references)
- Shares common helper methods (focus management, playback stopping)

### 9. Dialog Helper (`Common/DialogHelper.cs`)

**Centralized dialog window creation** that provides:
- Consistent window styling across all dialogs
- Common default settings (size, position, taskbar visibility)
- Focus management when dialogs close

**Key Methods:**
- `CreateStandardDialog()`: Resizable dialog with maximize button
- `CreateFixedDialog()`: Non-resizable dialog (for progress dialogs, etc.)
- `CreateFullscreenDialog()`: Dialog with Topmost and dark background for fullscreen mode
- `CreateDialog()`: Full customization via `DialogOptions`
- `AddFocusReturnHandler()`: Adds handler to return focus to main window on close
- `ReturnFocusToMainWindow()`: Static helper for focus management

**Usage Example:**
```csharp
var dialog = new Views.MyDialog();
var window = DialogHelper.CreateStandardDialog(
    _playniteApi,
    "Dialog Title",
    dialog,
    width: 600,
    height: 500);

DialogHelper.AddFocusReturnHandler(window, _playniteApi, "my dialog close");
window.ShowDialog();
```

**Benefits:**
- Single point of customization for all dialog appearances
- Eliminates duplicate window creation code (~8-12 lines per dialog)
- Consistent focus behavior in fullscreen mode
- Easy theming adjustments in the future

**Taskbar Visibility (v1.1.3+):**
- Default `ShowInTaskbar = true` for Desktop mode - dialogs appear in Windows taskbar
- Fullscreen mode: `ShowInTaskbar = false` (topmost handles visibility)
- Users can easily find and click back to dialogs when switching applications

### 10. XInput Wrapper (`Common/XInputWrapper.cs`)

**Single source of truth for Xbox controller input** that provides:
- P/Invoke declarations for XInput DLLs (1.4, 1.3, 9.1.0 fallback chain)
- `XINPUT_STATE` and `XINPUT_GAMEPAD` structs
- Button constants (`XINPUT_GAMEPAD_A`, `XINPUT_GAMEPAD_B`, etc.)

**Key Methods:**
- `XInputGetState(int, ref XINPUT_STATE)`: Get controller state with automatic DLL fallback

**Usage:**
All controller dialogs (`ControllerFilePickerDialog`, `ControllerDeleteSongsDialog`, `SimpleControllerDialog`) use `XInputWrapper` instead of duplicating P/Invoke code.

```csharp
XInputWrapper.XINPUT_STATE state = new XInputWrapper.XINPUT_STATE();
int result = XInputWrapper.XInputGetState(0, ref state);
if (result == 0) // Success
{
    if ((state.Gamepad.wButtons & XInputWrapper.XINPUT_GAMEPAD_A) != 0)
    {
        // A button pressed
    }
}
```

**D-Pad Debouncing:**
Controller dialogs implement D-pad debouncing to prevent double-input when both WPF (which processes D-pad as arrow keys) and XInput process the same input:

```csharp
private DateTime _lastDpadNavigationTime = DateTime.MinValue;
private const int DpadDebounceMs = 150; // Minimum ms between D-pad navigations

private bool TryDpadNavigation()
{
    var now = DateTime.Now;
    if ((now - _lastDpadNavigationTime).TotalMilliseconds < DpadDebounceMs)
        return false; // Too soon, ignore this input
    _lastDpadNavigationTime = now;
    return true;
}
```

### 11. Game Menu System (`Menus/GameMenuBuilder`)

**Mode-specific menu organization** that adapts to Playnite's display mode:

#### Fullscreen Mode Structure
Organized with subfolders for controller navigation:
- **🎮 Download Music** - Controller-optimized download (parent level)
- **Primary Song** subfolder - 🎮 Set/Clear Primary Song
- **Audio Processing** subfolder:
  - 🎮 Normalize Individual Song, 🎮 Silence Trim - Single Song
  - Normalize Music Directory, Silence Trim - Audio Folder
  - 🎮 Precise Trim (waveform-based visual trimming)
- **Manage Music** subfolder - 🎮 Delete Songs, Open Music Folder
- **🖥️ PC Mode** subfolder - Desktop dialogs for keyboard/mouse users

#### Desktop Mode Structure
Flat layout with PC options at parent level:
- Download Music, Download From URL
- Set/Clear Primary Song
- Normalize Individual Song, Silence Trim - Single Song
- Normalize Music Directory, Silence Trim - Audio Folder
- Precise Trim (waveform-based visual trimming)
- Open Music Folder
- **🎮 Controller Mode** subfolder - Controller-friendly versions (including 🎮 Precise Trim)

#### Multi-Game Selection
When multiple games are selected (Desktop mode only):
- **Download All** - Bulk download for all selected games
- **Normalize All** - Bulk normalize selected games
- **Trim All** - Bulk trim selected games

**Visual Indicators:**
- 🎮 emoji prefix = Controller-optimized dialog (large buttons, D-pad navigation)
- 🖥️ emoji prefix = Desktop dialog (standard Windows UI)
- No emoji = Works with both modes

### 12. External Control Service (`ExternalControlService`)

Enables external tools to control playback via Playnite's `playnite://` URI protocol.

**URI Format:** `playnite://uniplaysong/{command}[/{argument}]`

**Command Set:**

| Command | Action |
|---------|--------|
| `play` | Resume playback |
| `pause` | Pause playback |
| `playpausetoggle` | Toggle play/pause based on `IsPlaying` |
| `skip` | Skip to next song |
| `restart` | Restart current song from beginning |
| `stop` | Stop playback entirely |
| `volume/{0-100}` | Set volume (divided by `Constants.VolumeDivisor` for 0.0–1.0 range) |
| `playfile/{path}` | Play one audio file, then return to the interrupted music (`MusicPlaybackService.PlayFile`) |
| `thememusic/{path}`, `thememusic/clear`, `reloadthememusic` | Set, drop or re-check the active theme's music — see [THEME_PACK_INTEGRATION_GUIDE.md](Theme%20Support/THEME_PACK_INTEGRATION_GUIDE.md) |

Every command: [EXTERNAL_CONTROL.md](../EXTERNAL_CONTROL.md).

**File paths from a URI:** any web page can open a `playnite://` link, so `PlayniteThemeHelper.IsAllowedFile` checks a path before the file system is touched; even `File.Exists` on a UNC path sends the user's Windows credentials to that host. `playfile` goes by file type, anywhere on a drive letter. `thememusic` also requires Playnite's own data folders, because its pick is saved and replayed every session.

**Lifecycle:**
- Registered in `OnApplicationStarted()` via `PlayniteApi.UriHandler.RegisterSource("uniplaysong", ...)`
- Unregistered in `OnApplicationStopped()` via `PlayniteApi.UriHandler.RemoveSource("uniplaysong")`
- Always on — no settings toggle

**Error Handling:** Invalid commands or out-of-range values show Playnite notifications via `Notifications.Add()`. Valid commands execute silently. Uses a single notification ID (`UniPlaySong_ExtCtrl`) so errors don't stack.

**Integration:** Delegates entirely to `IMusicPlaybackService` — no direct player or state management.

### 13. Audio Conversion Service (`AudioConversionService` + `ConversionDialogHandler`)

Bulk converts all music files in the library to a target format (OGG or MP3) at selectable bitrate (128/192/256 kbps).

**Flow:** `ConversionDialogHandler` validates FFmpeg, collects files, shows confirmation → `AudioConversionService.ConvertBulkAsync()` processes files in parallel (max 3 workers) → reuses `NormalizationProgressDialog` for progress display.

**Safety:** FFmpeg outputs to a `.converting.{ext}` temp file. Original is only touched after FFmpeg confirms success (exit code 0 + non-empty output). On failure, temp file is cleaned up and original is untouched.

**Backup:** Optional `-preconvert` suffix on originals (off by default). Controlled by `ConversionKeepOriginals` setting.

**Reporting:** Completion dialog shows converted/failed counts, original size, new size, and space saved (or increased) with percentage.

**Settings:** `ConversionTargetFormat` (default: `"ogg"`), `ConversionBitrate` (default: `"192"`), `ConversionKeepOriginals` (default: `false`). UI in Editing tab > Bulk Actions > Format Conversion.

### 14. Song Analysis, Radio Transitions and Controller Rumble (1.9.6)

**Background analysis** (`Audio/SongAnalysisQueue`): the playing song and Radio's whole Up Next queue are analysed one at a time off the UI thread, through the shipped visualizer renderer's headless `--analyze`. `VabWriter` writes the result as the visualizer's own `.vab`, byte-identical, so both share one file. The song is copied through a `FileShare.Delete` handle before decoding, so normalize, trim or delete never meet a locked file. `SongAnalysisCache` holds recent analyses; `SongTempoIndex` keeps every song's tempo and key in memory for radio.

**Radio transitions:** `CrossfadeCoordinator` asks `PhraseBoundary` for a start point on an analysed song, so a crossfade begins on a phrase (else a bar) up to 8 s early. With "Match tempo and key" on, `MusicPlaybackService.PickForRadio` draws three candidates and keeps the one `RadioMatch` scores nearest the last song; each match is logged as `[RadioMatch]`.

**Controller rumble** (experimental, Fullscreen, off by default): each song's `EffectsChain` hands its audio to `BassKickTap` through the `Dry` hook, after Slow sets the speed and before any effect, tagged with the song's `VisualizationDataProvider` so only the song being played is heard. `BassOnsets` finds bass hits with a 30 ms look-ahead (the output queue plays each block 150+ ms after it is read) and sizes each pulse against the song's recent strong hits. `BeatRumbleDriver` applies pulses through XInput when the device plays that frame, only while the selected game's own music plays (`IsGameMusic`). Tuned offline against whole-song bass onsets: precision ~0.97, recall ~0.89.

## Design Patterns

### 1. Service Locator Pattern
Services are initialized in `UniPlaySong.cs` and passed to dependent services via constructor injection.

### 2. Coordinator Pattern
`MusicPlaybackCoordinator` centralizes all playback decision logic, preventing scattered conditionals throughout the codebase.

### 3. Strategy Pattern
Three music player backends implement `IMusicPlayer`: `SDL2MusicPlayer` (default), `NAudioMusicPlayer` (Live Effects/Visualizer/GME retro formats), and `MusicPlayer` (WPF fallback). Selected at runtime based on settings. Also auto-switches to NAudio when a GME retro format file is loaded — `MusicPlaybackService.LoadAndPlayFileFrom()` detects GME extensions and raises `OnNeedsPlayerSwitch`, which `UniPlaySong.HandlePlayerSwitchForFormat()` handles by recreating the player (see [SUPPORTED_FILE_FORMATS.md](SUPPORTED_FILE_FORMATS.md)).

### 4. Observer Pattern
Settings changes are propagated via events (`SettingsChanged`, `SettingPropertyChanged`).

### 5. Factory Pattern
`GameContextBindingFactory` creates game context bindings for UI integration.

### 6. Static Helper Pattern
`DialogHelper` provides centralized, reusable functionality as a static class for dialog creation. Controller input is handled by the SDK-based `ControllerEventRouter` (stack-based event dispatch to `IControllerInputReceiver` dialogs).

## Data Flow

### Game Selection Flow

```
1. User selects game in Playnite
   ↓
2. Playnite fires OnGameSelected event
   ↓
3. UniPlaySong.OnGameSelected() receives event
   ↓
4. Delegates to MusicPlaybackCoordinator.HandleGameSelected()
   ↓
5. Coordinator checks ShouldPlayMusic() (skip logic, settings, etc.)
   ↓
6. If should play, calls MusicPlaybackService.PlayGameMusic()
   ↓
7. Service selects song (primary, random, or default)
   ↓
8. Service loads song via IMusicPlayer (SDL2 or WPF)
   ↓
9. MusicFader handles fade-in transition
   ↓
10. Music plays
```

### Settings Change Flow

```
1. User changes setting in UI
   ↓
2. SettingsService saves to disk
   ↓
3. SettingsService fires SettingsChanged event
   ↓
4. All subscribers receive event (Coordinator, PlaybackService, etc.)
   ↓
5. Subscribers update their internal state
   ↓
6. Changes take effect immediately
```

### Download Flow

```
1. User requests download via menu
   ↓
2. Source Selection Dialog (KHInsider/YouTube)
   ↓ (Cancel exits, Back N/A)
3. Album Selection Dialog
   ↓ (Cancel exits, Back → Source Selection)
4. Song Selection Dialog
   ↓ (Cancel exits, Back → Album Selection)
5. DownloadManager coordinates download
   ↓
6. IDownloader implementation (KHInsiderDownloader/YouTubeDownloader) downloads
   ↓
7. File saved to game music directory
   ↓
8. PlaybackService automatically picks up new file
```

**Back Button Navigation:**
- Desktop mode dialogs support Back button to navigate through the flow
- Uses `Album.BackSignal` sentinel to distinguish Back from Cancel
- `GameMenuHandler` uses nested loops to enable re-selection at each level

## Threading Model

- **UI Thread**: All WPF operations, event handlers, and service calls
- **Background Threads**: 
  - Download operations (async/await)
  - Audio normalization (Task.Run)
  - Controller input monitoring (Task.Run with polling)

**Thread Safety:**
- Settings access is thread-safe via `SettingsService`
- File operations use proper locking
- UI updates use `Dispatcher.BeginInvoke()` for cross-thread access

## Error Handling

**Centralized Error Handling** via `ErrorHandlerService`:
- Logs errors to both Playnite logger and file logger
- Provides user-friendly error messages
- Handles exceptions gracefully without crashing extension

**Error Recovery:**
- Download failures are tracked and can be retried
- Audio player failures fall back to alternative implementation
- File access errors are logged and skipped

## Extension Points

### Adding New Download Sources

1. Implement `IDownloader` interface
2. Register in `DownloadManager` constructor
3. Add source enum to `Models.Source`
4. Update UI to show new source option

### Adding New Music Players

1. Implement `IMusicPlayer` interface
2. Add initialization logic in `UniPlaySong.InitializeServices()`
3. Fallback chain: SDL2 → WPF MediaPlayer

### Adding New Settings

1. Add property to `UniPlaySongSettings.cs`
2. Update settings UI XAML
3. Subscribe to `SettingPropertyChanged` event in services that need it

## Performance Considerations

1. **Search Caching**: `SearchCacheService` caches search results to avoid repeated API calls
2. **Lazy Loading**: Services are initialized only when needed
3. **Preloading**: Both SDL2 and NAudio players preload the next song's file reader during fade-out
4. **File Enumeration**: Cached file lists to avoid repeated directory scans
5. **Persistent Mixer (NAudio)**: `WaveOutEvent` + `MixingSampleProvider` created once — songs swapped via `AddMixerInput()`/`RemoveMixerInput()`. Eliminates ~70ms UI-thread freeze from WaveOutEvent lifecycle per song switch
6. **Per-Sample Volume Ramp (NAudio)**: `SmoothVolumeSampleProvider` ramps on the audio thread (44,100 steps/sec) instead of the UI thread (~60 steps/sec), eliminating reverb-amplified tremolo artifacts
7. **Deferred Song Switch**: MusicFader defers Close+Load+Play to `Dispatcher.BeginInvoke(Background)` so the timer tick never blocks UI

## Testing Considerations

The architecture supports testing through:
- **Interface-Based Design**: Services implement interfaces for mocking
- **Dependency Injection**: Dependencies passed via constructors
- **Functional Delegates**: Coordinator uses `Func<>` delegates for testability
- **Event-Driven**: State changes via events can be tested

## Settings Structure

The settings window (`UniPlaySongSettingsView.xaml`) is a **two-level rail**, not a flat tab strip:
an outer group down the left, and a page strip (`NavStrip`) inside each group. Every page is its own
`UserControl` under `src/Controls/Settings/`, so a page is edited without touching the others.

Each outer group's `Tag` is also its **reset key** — the per-group Reset button clears exactly the
properties `SettingsGroups.Map` files under that key. A setting whose reset group disagrees with the
page it appears on will be cleared by a button the user never associated with it, and
`SettingsResetCoverageTests` will NOT catch that (it only checks a setting is filed *somewhere*). See
[SETTINGS_DESIGN.md](SETTINGS_DESIGN.md).

| Group | Pages |
|---|---|
| **About** | Overview (What's New, Troubleshooting), Credits, Links, Donate |
| **Quick Start** | Profiles, Equalizer (EQ), Keyboard Shortcuts |
| **Setup** | Tools, Downloads, Automations |
| **General** | Media Controls, Keyboard Shortcuts, Now Playing, Listening Behavior, Tagging, Performance, Miscellaneous |
| **Playback** | Startup, Music Mode, Default Music, Randomization, Trigger Methods, Global Override |
| **Pauses** | Common Events, External Audio |
| **Live Effects** | Volume, Fade Transitions, Live Effects, Equalizer (EQ), Calm Down, Visualizers |
| **Gamification** | Library Events, Achievements (Legacy), ControlUp, Miscellaneous |
| **Library** | Statistics, Audio Editing, Audio Management |
| **UI** | Desktop UI, Fullscreen UI (which menu entries and panel buttons appear; the top panel, sidebar and taskbar toggles are shared with their original pages and stay filed in those groups) |
| **Advanced** | Theme Support, Backup, Migration, Cleanup, Debug, Experimental |

Notes worth knowing before moving anything:

- **Graduating a feature out of Experimental is a three-part move**: the XAML block, the reset-group
  entry (`Advanced` → the new group), and the description. Miss the second and the setting resets
  from the wrong button.
- **Runtime-only state goes in `SettingsGroups.NeverReset`**, not a group — `[JsonIgnore]` properties
  are false at every launch, so there is nothing for a reset to restore.
- **Sidebar and top-panel items are not settings pages.** Playnite calls `GetSidebarItems` once at
  startup, so a sidebar entry gated on a setting needs a restart prompt; top-panel items yielded
  unconditionally with `Visible` toggled update live, and `OnSettingsServiceChanged` refreshes them.
- **`StaticResource` and `ControlTemplate` faults are runtime, not build, errors.** A green build
  proves nothing about a page. Settings pages can be rendered headlessly to check —
  `Assembly.LoadFrom` the built DLL, `CreateInstance` the page type, then Measure/Arrange (and
  `RenderTargetBitmap` for a PNG). Set the page's DataContext to an object whose `Settings` is a
  `UniPlaySongSettings` to see real on/off states; ViewModel-only bindings stay empty. Render one page
  per process.

## Related Documentation

- [NAudio Pipeline](features/NAUDIO_PIPELINE.md) — Persistent mixer, volume ramping, visualization, fade curves
- [NAudio Audio Artifact Fix](../archive/plans/2026-02-22-naudio-smooth-volume-design.md) — Design doc for the per-sample ramp that eliminated tremolo artifacts (archived)

## Future Architecture Improvement Ideas

1. **Dependency Injection Container**: Consider using a DI container (e.g., Autofac) for service management
2. **Configuration Management**: Separate configuration from settings for build-time configuration
3. **Plugin API**: Formalize public API for other extensions
4. **Unit Tests**: Add unit test project with service mocks

