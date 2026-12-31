using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using Playnite.SDK.Events;
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HtmlAgilityPack;
using UniPlaySong.Downloaders;
using UniPlaySong.Monitors;
using UniPlaySong.Services;
using UniPlaySong.Common;
using UniPlaySong.Menus;
using UniPlaySong.Models;
using UniPlaySong.Audio;
using UniPlaySong.DeskMediaControl;

namespace UniPlaySong
{
    // UniPlaySong - Console-like game music preview extension for Playnite Plays game-specific music when
    // browsing your library
    public class UniPlaySong : GenericPlugin, INotifyPropertyChanged
    {
        private static readonly ILogger Logger = global::UniPlaySong.Common.GatedLogger.Get();
        private readonly IPlayniteAPI _api;
        private readonly FileLogger _fileLogger;
        
        // Xbox controller monitoring for login bypass
        
        // Assembly resolution handler for Material Design and other dependencies
        static UniPlaySong()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                try
                {
                    string assemblyName = new AssemblyName(args.Name).Name;
                    string extensionPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                    
                    if (string.IsNullOrEmpty(extensionPath))
                    {
                        return null;
                    }
                    
                    // Try to load from extension directory
                    string dllPath = Path.Combine(extensionPath, $"{assemblyName}.dll");
                    if (File.Exists(dllPath))
                    {
                        // Resolving assembly dependency
                        return Assembly.LoadFrom(dllPath);
                    }

                    // Also try with .exe extension (for some dependencies)
                    string exePath = Path.Combine(extensionPath, $"{assemblyName}.exe");
                    if (File.Exists(exePath))
                    {
                        // Resolving assembly dependency
                        return Assembly.LoadFrom(exePath);
                    }
                }
                catch (Exception ex)
                {
                    Logger?.Error(ex, $"Error resolving assembly {args.Name}");
                }
                
                return null;
            };
        }
        
        private IMusicPlaybackService _playbackService;
        private IDownloadManager _downloadManager;
        private GameMusicFileService _fileService;
        private Services.SongPoolProvider _songPoolProvider;
        private Services.LibraryMaintenanceService _maintenance;
        private Services.MigrationProgressRunner _migrationRunner;
        private Services.ITrailerAudioService _trailerAudioService;
        private ErrorHandlerService _errorHandler;
        private GameMenuHandler _gameMenuHandler;
        private MainMenuHandler _mainMenuHandler;
        private Handlers.ControllerDialogHandler _controllerDialogHandler;
        private Features.MusicInfoCard.MusicInfoCardHandler _musicInfoCardHandler;
        private Handlers.NormalizationDialogHandler _normalizationDialogHandler;
        private Handlers.ConversionDialogHandler _conversionDialogHandler;
        private Handlers.TrimDialogHandler _trimDialogHandler;
        private Handlers.WaveformTrimDialogHandler _waveformTrimDialogHandler;
        private Services.IWaveformTrimService _waveformTrimService;
        private DownloadDialogService _downloadDialogService;
        private SettingsService _settingsService;
        private SearchCacheService _cacheService;
        private Services.ListeningHistoryStore _listeningStore;
        private Services.ListeningTracker _listeningTracker;
        private Audio.BeatRumbleDriver _beatRumble;   // Fullscreen controller rumble on the beat
        private Audio.SongAnalysisQueue _songAnalysis; // analyses the playing and next radio song in the background
        private SearchHintsService _hintsService;
        private Services.INormalizationService _normalizationService;
        private Services.ITrimService _trimService;
        private Services.AudioRepairService _repairService;
        private Services.MigrationService _migrationService;
        private Services.GameMusicTagService _tagService;
        private Services.AudioAmplifyService _amplifyService;
        private Handlers.AmplifyDialogHandler _amplifyDialogHandler;
        private Handlers.NsfTrackManagerHandler _nsfTrackManagerHandler;
        private Handlers.HesSplitHandler _hesSplitHandler;
        private Menus.GameMenuBuilder _gameMenuBuilder;
        private Services.AutoDownloadService _autoDownload;
        private Services.GlobalHotkeyService _hotkeyService;
        private Services.TaskbarMediaControls _taskbarMediaControls;
        private IMusicPlaybackCoordinator _coordinator;
        private Services.Spotify.SpotifySmtcClient _spotifyClient;
        private Services.Spotify.SpotifyControlService _spotifyControlService;
        private Services.Spotify.SpotifyLiveEffectsHost _spotifyEffectsHost;
        private volatile bool _appStarted; // gates the Spotify radio engage until OnApplicationStarted
        private Services.NowPlayingPublisher _nowPlayingPublisher;
        private Services.SongMetadataService _publisherMetadata;
        private Services.ActiveMedia.ActiveMediaService _activeMediaService;
        private Controls.ActiveMediaViewModel _activeMediaViewModel;
        private System.Windows.Threading.DispatcherTimer _activeMediaPollTimer;
        // Opens the Spotify app at startup, and whenever Spotify then becomes the radio source, when that option is on
        private Services.Spotify.SpotifyAutoLauncher _spotifyAutoLauncher;
        private Services.Controller.ControllerEventRouter _controllerEventRouter;
        private Services.ExternalControlService _externalControlService;
        private IMusicPlayer _currentMusicPlayer;
        private bool _isUsingLiveEffectsPlayer;
        private bool _needsNAudioForFormat; // True when current song requires NAudio (GME retro formats)
        private bool _calmDownUsedThisSession; // latched: Calm Down off stays on NAudio, no swap back to SDL2
        private Services.JingleService _jingleService;
        private Services.ThemePackAudioWatcher _themePackWatcher; // exists only while theme music is the default source
        private Services.AudioDeviceRegistry _audioDeviceRegistry;
        private Services.SleepCoordinator _sleepCoordinator;

        // Gate for events that could start music during or after OnApplicationStopped. Playnite's teardown sequence can
        // fire late events (theme overlay changes from a dismiss-animation, video state from an unloading MediaElement,
        // etc.) AFTER OnApplicationStopped has run. Without this gate, those events call through to the coordinator
        // which loads a new song — audibly, for ~1s before the process terminates. Repro: user in Fullscreen on a
        // game with default music, exits to Desktop; theme's exit animation clears its overlay post-shutdown, UPS loads
        // the game's music and plays the fade-in intro during process exit.
        private volatile bool _isShuttingDown;
        private IconGlow.IconGlowManager _iconGlowManager;
        private IconGlow.ListHoverGlowManager _listHoverGlowManager;
        private IconGlow.SidebarGlowManager _sidebarGlowManager;
        private DynamicColorCache _dynamicColorCache;
        private string _gamesPath;

        // Playnite's own Fullscreen settings (Background Volume, Swap Confirm/Cancel), read via reflection.
        private Services.PlayniteFullscreenSettings _fullscreenSettings;
        private double _playniteFullscreenVolume = 1.0; // cached Background Volume, what the multiplier is built from
        private OneTimeWarnings _warnings;

        private Monitors.ExternalAudioMonitor _externalAudioMonitor;
        private Monitors.IdleMonitor _idleMonitor;

        // Task switcher detection — checks foreground window class to distinguish alt-tab overlay from real focus loss
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        // Window.WindowState is WPF's own bookkeeping and can disagree with the window Windows is
        // actually showing - a process started minimized by its shortcut ("Run: minimized", which is
        // how people hide things that launch at boot) is iconic from the moment it appears, without
        // WPF ever having been asked for it. IsIconic/IsWindowVisible read the window itself.
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        // Known task switcher window class names across Windows versions
        private static readonly HashSet<string> _taskSwitcherClassNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MultitaskingViewFrame",           // Windows 10 alt-tab
            "TaskSwitcherWnd",                 // Legacy alt-tab
            "TaskSwitcherOverlayWnd",          // Legacy alt-tab overlay
            "Windows.UI.Core.CoreWindow",      // UWP shell windows (Win10 alt-tab in some builds)
            "XamlExplorerHostIslandWindow",    // Windows 11 Task View (Win+Tab)
            "ForegroundStaging",               // Transitional foreground window during alt-tab
        };

        private System.Windows.Threading.DispatcherTimer _focusVerifyTimer;
        private IntPtr _mainWindowHandle;
        // Activate-side verify (counterpart of _focusVerifyTimer): when Application.Activated fires while
        // GetForegroundWindow() still reports another HWND (foreground-transfer race after a long absence, or
        // activation landing on a Playnite-owned sibling window), briefly re-poll for the main window instead of
        // bailing — Application.Activated will NOT re-fire for within-app focus moves, so a one-shot bail strands
        // FocusLoss.
        private System.Windows.Threading.DispatcherTimer _activateVerifyTimer;
        private int _activateVerifyTicks;
        private Window _mainWindowForActivate; // kept for unsubscribe on dispose
        // Game-exit window-state verify: game exit (Steam BPM, borderless, driver hitches) doesn't
        // always settle focus/visibility in one tick, so a single re-poll can miss and leave a stale
        // FocusLoss/Minimized/SystemTray pinning music silent. Retry briefly until the window settles.
        private System.Windows.Threading.DispatcherTimer _gameStopVerifyTimer;
        private int _gameStopVerifyTicks;
        // Startup window-state verify: a Playnite told to start minimized or in the tray reaches that
        // state AFTER OnApplicationStarted samples it, and a window BORN hidden raises no
        // StateChanged/IsVisibleChanged to correct the sample later. Poll briefly so the state is
        // observed rather than assumed.
        private System.Windows.Threading.DispatcherTimer _startupWindowVerifyTimer;
        private int _startupWindowVerifyTicks;
        private Window _windowStateHandlerTarget; // the window StateChanged/IsVisibleChanged are attached to
        private readonly System.Text.StringBuilder _classNameBuffer = new System.Text.StringBuilder(256);

        // Desktop top panel media control (play/pause button)
        private TopPanelMediaControlViewModel _topPanelMediaControl;

        // Desktop sidebar Music Library panel
        private MusicLibraryViewModel _libraryViewModel;
        private MusicLibraryView _libraryView;
        private SidebarItem _dashboardSidebarItem;
        private SidebarItem _settingsSidebarItem;
        private DashboardPlaybackService _dashboardPlaybackService;

        // Cached settings ViewModel - ensures GetSettings and GetSettingsView use the same instance
        // Critical: Without this, GetSettingsView creates a separate ViewModel and changes aren't saved
        private UniPlaySongSettingsViewModel _settingsViewModel;

        private UniPlaySongSettings _settings => _settingsService?.Current;

        // Public alias of _settings exposed for Playnite's {PluginSettings Plugin=UniPlaySong, Path=...}
        // markup extension. Themes bind against plugin.Settings.<Property> via the SettingsRoot prefix configured in
        // AddSettingsSupport (see InitializeServices). Read-only — themes never reassign the whole object, only
        // individual properties on it. Setter not needed; the property itself raises PropertyChanged via
        // UniPlaySongSettings's INotifyPropertyChanged.
        public UniPlaySongSettings Settings => _settings;

        // Raised for Settings when a save swaps the settings object (OnSettingsServiceChanged)
        public event PropertyChangedEventHandler PropertyChanged;

        // Direct in-process entry point for other plugins, as an alternative to the
        // playnite://uniplaysong/... URI. Same handler, same debounce, same settings gate — only the
        // transport differs: this skips Process.Start and Windows' shell resolution of the
        // playnite:// scheme, measured at ~10-16ms warm and ~80ms on the first fire of a session.
        //
        // Intended to be called by reflection, so the caller needs no reference to this assembly and
        // the two plugins stay independently versioned:
        //
        //   var ups = PlayniteApi.Addons.Plugins
        //       .FirstOrDefault(p => p.Id == Guid.Parse("a1b2c3d4-e5f6-7890-abcd-ef1234567890"));
        //   ups?.GetType().GetMethod("TriggerExternalEvent", new[] { typeof(string), typeof(string) })
        //       ?.Invoke(ups, new object[] { "controlup", "detecttrigger" });
        //
        // Returns true if the event was recognised and handled (including when the user's setting for
        // it is off — "handled" means routed, not "made a sound"), false if the source/event is
        // unknown to this build, so a caller can fall back to the URI against an older UniPlaySong.
        //
        // Signature is deliberately (string, string) of primitives: no custom types to bind, nothing
        // to keep in sync, and a caller compiled against any version can invoke it.
        public bool TriggerExternalEvent(string source, string eventName)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(source) || _externalControlService == null)
                    return false;

                return _externalControlService.HandleExternalEvent(source, eventName);
            }
            catch (Exception ex)
            {
                // Never throw into a caller's event path — it may be on their UI thread.
                _fileLogger?.Warn($"TriggerExternalEvent({source}/{eventName}) failed: {ex.Message}");
                return false;
            }
        }

        private readonly HttpClient _httpClient;
        private readonly HtmlWeb _htmlWeb;

        public override Guid Id { get; } = Guid.Parse("a1b2c3d4-e5f6-7890-abcd-ef1234567890");
        
        private IEnumerable<Game> SelectedGames => _api.MainView.SelectedGames;
        private bool IsFullscreen => _api.ApplicationInfo.Mode == ApplicationMode.Fullscreen;
        private bool IsDesktop => _api.ApplicationInfo.Mode == ApplicationMode.Desktop;

        public UniPlaySong(IPlayniteAPI api) : base(api)
        {
            _api = api;
            _httpClient = new HttpClient();
            _htmlWeb = new HtmlWeb();
            // Needs nothing but the API, and the settings dialog can invoke it at any time.
            _migrationRunner = new Services.MigrationProgressRunner(_api);

            try
            {
                var extensionPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                // Pass the SDK ConfigurationPath so FileLogger's fallback log locations
                // resolve under Playnite's real data root on portable installs (data folder
                // next to the .exe) instead of a hardcoded %AppData%\Playnite.
                _fileLogger = new FileLogger(extensionPath, _api.Paths.ConfigurationPath);
                var version = Assembly.GetExecutingAssembly().GetName().Version;
                // Lifecycle, not Info: this line survives the debug gate so a log from a user
                // running without debug logging still identifies the build it came from.
                _fileLogger.Lifecycle($"=== UniPlaySong v{version} Starting ===");

                // Initialize bundled preset and jingle services
                Services.BundledPresetService.Initialize(extensionPath);
                Services.BundledPresetService.SetPersistSettingsCallback(s => SavePluginSettings(s));
                Services.BundledJingleService.Initialize(extensionPath);
                Services.BundledImageService.Initialize(extensionPath);
            }
            catch
            {
                // File logger initialization failed - continue without it
            }

            // Absolute first suppression — before settings, before anything.
            // Process-wide SDL2 mixer halt kills whatever Playnite is playing right now.
            if (IsFullscreen)
            {
                try { SDL2MixerWrapper.Mix_HaltMusic(); } catch { }
            }

            Properties = new GenericPluginProperties { HasSettings = true };

            Common.PlayniteThemeHelper.Initialize(_api);

            _settingsService = new SettingsService(_api, Logger, _fileLogger, this);
            _settingsService.SettingsChanged += OnSettingsServiceChanged;

            // Run one-time migrations BEFORE ViewModel init so it loads migrated values from disk
            MigrateBundledPresetSettings();

            // Initialize settings ViewModel once - cached for GetSettings/GetSettingsView
            // Following PlayniteSound pattern: cache in constructor, not in GetSettings
            _settingsViewModel = new UniPlaySongSettingsViewModel(this);

            // Wire up debug logging setting to FileLogger (both instance and global static)
            // This allows DEBUG-level logs to be conditional based on user preference
            if (_settings != null)
            {
                // Apply the audio buffer BEFORE any player is built: SDL2's device is process-wide
                // and Mix_OpenAudio takes the buffer as an argument, so whatever is set at the first
                // device open is what the whole session uses.
                Services.SDL2MusicPlayer.SetAudioBufferSamples(_settings.AudioBufferSamples);

                // Set the global static so all classes can check it
                FileLogger.GlobalDebugEnabled = () => _settings.EnableDebugLogging;

                // Also set the instance property if FileLogger was initialized
                if (_fileLogger != null)
                {
                    _fileLogger.IsDebugEnabled = () => _settings.EnableDebugLogging;
                }
            }

            // Suppress native music after settings loaded
            if (IsFullscreen)
            {
                try { SuppressNativeMusic(); } catch { }
            }

            InitializeServices();
            _controllerEventRouter = new Services.Controller.ControllerEventRouter(
                _fileLogger, GetFullscreenConfirmButton, () => _coordinator?.HandleLoginDismiss());

            InitializeMenuHandlers();

            // Register custom elements for theme integration
            // SourceName + "_" + ElementName = "UPS_MusicControl", "UPS_SpectrumVisualizer",
            // "UPS_MusicControl_PauseGamePlayDefault"
            AddCustomElementSupport(new AddCustomElementSupportArgs
            {
                SourceName = "UPS",
                ElementList = new List<string> { "MusicControl", "SpectrumVisualizer", "MusicControl_PauseGamePlayDefault", "NowPlayingMiniPlayer", "NowPlayingMiniPlayerCompact", "MediaControllerBar", "MediaControllerOverlay", "MediaControllerCompact", "MediaControllerTransport", "SeekDisc", "MusicVisualControl", "MusicPlayerControlVisual", "MusicVisualStrip", "SpotifyRecentTracks", "GameRecentTracks", "RadioUpNext" }
            });

            // Register settings support for theme integration via Playnite's {PluginSettings} markup extension.
            // Themes bind any UniPlaySongSettings property directly without needing a custom <UPS:MusicControl> element in
            // the visual tree:
            //
            //   <CheckBox IsChecked="{PluginSettings Plugin=UniPlaySong,
            //                                       Path=EnableMusic,
            //                                       Mode=TwoWay}"/>
            //
            // Playnite resolves Plugin=UniPlaySong against SourceName below,
            // prepends SettingsRoot ("Settings") to the Path, then binds to
            // plugin.Settings.<Path> on this plugin instance. The public
            // Settings property is declared at the top of this class. Same
            // pattern as Mike Aniki's AnikiHelper plugin, ExtraMetadataLoader,
            // and Theme Options — works deferred (theme XAML loads before
            // plugins, but PluginSettings re-binds when ExtensionsLoaded fires)
            // and gracefully no-ops if UPS isn't installed.
            AddSettingsSupport(new AddSettingsSupportArgs
            {
                SourceName = "UniPlaySong",
                SettingsRoot = nameof(Settings)
            });

            // Initialize MusicControl static services
            Controls.MusicControl.UpdateServices(_settings);
            Controls.MusicControlPauseGamePlayDefault.UpdateServices(_settings);

            WindowMonitor.Attach(_playbackService, _errorHandler);

            if (_settings != null)
            {
                _settings.PropertyChanged += OnSettingsChanged;

                if (_settings.PauseOnTrailer)
                {
                    MediaElementsMonitor.Attach(_api, _settings);
                }

                // Sync toast settings to DialogHelper at startup
                DialogHelper.SyncToastSettings(_settings);
            }

            _settingsService.SettingPropertyChanged += OnSettingsServicePropertyChanged;

            // Reset transient state that should never persist across restarts.
            // ThemeOverlayActive/VideoIsPlaying are runtime flags set by MusicControl/themes.
            // If persisted as true (e.g. Playnite closed during overlay), they block all music on next launch.
            if (_settings != null)
            {
                _settings.ThemeOverlayActive = false;
                _settings.VideoIsPlaying = false;
            }

            SubscribeToMainModel();

            var assemblyVersion = Assembly.GetExecutingAssembly().GetName().Version;
            Logger.Info($"UniPlaySong v{assemblyVersion} loaded");
        }

        #region Playnite Events

        // Handles game selection events from Playnite. Delegates all logic to the music playback coordinator.
        public override void OnGameSelected(OnGameSelectedEventArgs args)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var game = args?.NewValue?.FirstOrDefault();
            _coordinator.HandleGameSelected(game, IsFullscreen);
            var coordinatorMs = sw.ElapsedMilliseconds;

            if (IsDesktop)
            {
                UpdateDynamicVisualizerColors(game);
                _iconGlowManager?.OnGameSelected(game);
                _listHoverGlowManager?.OnGameSelected(game);
                _sidebarGlowManager?.OnGameSelected(game);
            }

            sw.Stop();
            _fileLogger?.Debug(() => $"[Perf] OnGameSelected: {sw.ElapsedMilliseconds}ms total (coordinator: {coordinatorMs}ms, mode: {(IsFullscreen ? "FS" : "DT")}, game: {game?.Name ?? "null"})");
        }

        // Handles game state changes at the database level.
        // Uses ItemUpdated instead of OnGameStarting to avoid plugin execution order issues
        // (e.g. Splash Screen blocks in OnGameStarting, delaying other plugins' hooks).
        private void OnGameItemUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            // A completion status change moves the game in or out of the radio's status pool; playing it (last activity)
            // moves it out of "not played in a while"
            if (args.UpdatedItems.Any(u => u.OldData?.CompletionStatusId != u.NewData?.CompletionStatusId
                                           || u.OldData?.LastActivity != u.NewData?.LastActivity))
                _songPoolProvider?.InvalidateRadioPool();
            foreach (var update in args.UpdatedItems)
            {
                if (update.NewData.IsLaunching && !update.OldData.IsLaunching)
                {
                    // Unconditional: the session flag is independent of PauseOnGameStart so
                    // radio play-through and game-audio exclusion work either way.
                    _playbackService?.SetGameSession(update.NewData.Id);
                    if (_settings?.PauseOnGameStart == true)
                        _playbackService?.AddPauseSource(Models.PauseSource.GameStarting);
                    return;
                }

                if (!update.NewData.IsRunning && update.OldData.IsRunning)
                {
                    _playbackService?.SetGameSession(null);
                    _playbackService?.RemovePauseSource(Models.PauseSource.GameStarting);
                    ResyncWindowStatePauseSources();
                    return;
                }

                // Launch aborted: Playnite clears IsLaunching without ever setting IsRunning (an extension cancelled startup,
                // or the play action threw) and raises no OnGameStopped. Unlike GameStarting, which ClearAllPauseSources
                // sweeps, nothing else clears the session flag, so a stuck flag would disable external-audio pausing for the
                // session. A normal launch is safe: Playnite sets IsRunning=true and IsLaunching=false in a single update, so
                // the !IsRunning term is false and this branch can't misfire.
                if (!update.NewData.IsLaunching && update.OldData.IsLaunching && !update.NewData.IsRunning)
                {
                    _playbackService?.SetGameSession(null);
                    _playbackService?.RemovePauseSource(Models.PauseSource.GameStarting);
                    ResyncWindowStatePauseSources();
                    return;
                }

                // Re-evaluate music when a game's install state changes (for MusicOnlyForInstalledGames)
                if (update.NewData.IsInstalled != update.OldData.IsInstalled &&
                    _settings?.MusicOnlyForInstalledGames == true)
                {
                    var currentGame = SelectedGames?.FirstOrDefault();
                    if (currentGame != null && currentGame.Id == update.NewData.Id)
                    {
                        _coordinator.HandleGameSelected(currentGame, IsFullscreen);
                    }
                }

                // Auto-download music when a game is newly installed
                if (update.NewData.IsInstalled && !update.OldData.IsInstalled &&
                    _settings?.AutoDownloadOnGameInstall == true)
                {
                    var gameForDownload = update.NewData;
                    if (!_fileService.HasMusic(gameForDownload))
                    {
                        _fileLogger?.Debug($"Install-aware auto-download: '{gameForDownload.Name}' installed, starting download");
                        Task.Run(async () =>
                        {
                            await _autoDownload.AutoDownloadMusicForGamesAsync(new List<Game> { gameForDownload });

                            // Play the newly downloaded music if this game is still selected
                            if (_fileService.HasMusic(gameForDownload))
                            {
                                Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                                {
                                    var currentGame = SelectedGames?.FirstOrDefault();
                                    if (currentGame != null && currentGame.Id == gameForDownload.Id)
                                    {
                                        _fileLogger?.Debug($"Install-aware auto-download: Playing newly downloaded music for '{gameForDownload.Name}'");
                                        _coordinator.HandleGameSelected(currentGame, IsFullscreen);
                                    }
                                }));
                            }
                        });
                    }
                }

                // Completion celebration: play sound when game marked as "Completed"
                // (and optionally "Beaten" — Playnite's built-in status for story-finished games)
                // and an independent "Abandoned" trigger with its own sound/toast pipeline.
                if (update.NewData.CompletionStatusId != update.OldData.CompletionStatusId)
                {
                    var newStatus = _api.Database.CompletionStatuses?.FirstOrDefault(
                        s => s.Id == update.NewData.CompletionStatusId);
                    if (newStatus != null)
                    {
                        bool isCelebratedStatus = _settings?.EnableCompletionCelebration == true &&
                            (newStatus.Name.Equals("Completed", StringComparison.OrdinalIgnoreCase) ||
                             (_settings.CelebrateBeaten && newStatus.Name.Equals("Beaten", StringComparison.OrdinalIgnoreCase)));

                        bool isAbandonedStatus = _settings?.EnableAbandonedSound == true &&
                            newStatus.Name.Equals("Abandoned", StringComparison.OrdinalIgnoreCase);

                        // Defer the jingle + toast to a Background dispatch so this ItemUpdated handler
                        // returns immediately. Firing inline blocks the UI thread while the jingle
                        // player cold-loads the sound (~1-2s), which stalls the completion-status change.
                        var gameName = update.NewData.Name;
                        if (isCelebratedStatus)
                        {
                            Application.Current?.Dispatcher?.BeginInvoke(
                                System.Windows.Threading.DispatcherPriority.Background,
                                new Action(() =>
                                {
                                    _jingleService.PlayForEvent(Services.JingleEvent.Completion, _settings);
                                    if (_settings.ShowCelebrationToast)
                                        Common.DialogHelper.ShowCelebrationToast(_api, gameName);
                                }));
                        }
                        else if (isAbandonedStatus)
                        {
                            Application.Current?.Dispatcher?.BeginInvoke(
                                System.Windows.Threading.DispatcherPriority.Background,
                                new Action(() =>
                                {
                                    _jingleService.PlayForEvent(Services.JingleEvent.Abandoned, _settings);
                                    if (_settings.ShowAbandonedToast)
                                        Common.DialogHelper.ShowAbandonedToast(_api, gameName);
                                }));
                        }
                    }
                }
            }
        }

        // Fallback: ensures GameStarting pause source is removed even if ItemUpdated misses it
        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            _playbackService?.SetGameSession(null);
            _playbackService?.RemovePauseSource(Models.PauseSource.GameStarting);
            ResyncWindowStatePauseSources();

            // Playnite sets IsMusicMuted=false when a game stops (GamesEditor.Controllers_Stopped).
            // Re-assert our suppression so native music doesn't come back after game exit.
            if (IsFullscreen && _settings?.SuppressPlayniteBackgroundMusic == true)
            {
                _api.ApplicationSettings.Fullscreen.IsMusicMuted = true;
            }

            // Defensive: game exit doesn't always produce a clean OnApplicationActivate
            // (Steam BPM, fullscreen-borderless games, sound-driver hitches, focus-verify timer races). Re-poll window
            // state on the next UI tick and drop any window-state pause sources whose condition no longer applies. Without
            // this, a stale FocusLoss/Minimized/SystemTray can survive past game exit and silence music until the user
            // changes selection or restarts Playnite.
            StartGameStopVerify();
        }

        // Bounded retry (200ms × up to ~15 ticks ≈ 3s) that drops window-state pause sources once
        // the main window genuinely settles active/visible/un-minimized after a game exits. A single
        // next-tick re-poll could miss a slow focus/window settle and strand a pause.
        private void StartGameStopVerify()
        {
            if (_gameStopVerifyTimer == null)
            {
                _gameStopVerifyTimer = new System.Windows.Threading.DispatcherTimer(
                    System.Windows.Threading.DispatcherPriority.Background)
                { Interval = TimeSpan.FromMilliseconds(200) };
                _gameStopVerifyTimer.Tick += OnGameStopVerifyTick;
            }
            _gameStopVerifyTicks = 0;
            _gameStopVerifyTimer.Stop();
            _gameStopVerifyTimer.Start();
        }

        private void OnGameStopVerifyTick(object sender, EventArgs e)
        {
            var window = Application.Current?.MainWindow;
            if (window == null || _playbackService == null) { _gameStopVerifyTimer?.Stop(); return; }

            if (window.IsActive)
                _playbackService.RemovePauseSource(Models.PauseSource.FocusLoss);
            if (window.IsVisible)
                _playbackService.RemovePauseSource(Models.PauseSource.SystemTray);
            if (window.WindowState != WindowState.Minimized)
                _playbackService.RemovePauseSource(Models.PauseSource.Minimized);

            // Stop once the window is fully settled (all three conditions true) or after ~3s — the
            // user may have legitimately alt-tabbed away, in which case we leave the pause in place.
            bool settled = window.IsActive && window.IsVisible && window.WindowState != WindowState.Minimized;
            if (settled || ++_gameStopVerifyTicks >= 15)
                _gameStopVerifyTimer?.Stop();
        }

        // Attaches everything that hangs off Playnite's main window, to whichever window is available.
        //
        // MainWindow can be null at OnApplicationStarted, so the startup verify timer calls this until a
        // window exists; otherwise minimize/tray pausing would be dead for the rest of the session.
        //
        // The window handle and the window's own Activated hook are captured here for the same reason.
        // A missed handle is worse than a missed event: _mainWindowHandle stays IntPtr.Zero, so every
        // `GetForegroundWindow() != _mainWindowHandle` test reads as "Playnite is not in front" for
        // the rest of the session, and the focus-loss pause has no way back.
        private void AttachWindowStateHandlers(Window window)
        {
            if (window == null || ReferenceEquals(window, _windowStateHandlerTarget)) return;

            if (_windowStateHandlerTarget != null)
            {
                _windowStateHandlerTarget.StateChanged -= OnWindowStateChanged;
                _windowStateHandlerTarget.IsVisibleChanged -= OnWindowVisibilityChanged;
            }

            window.StateChanged += OnWindowStateChanged;
            window.IsVisibleChanged += OnWindowVisibilityChanged;
            _windowStateHandlerTarget = window;

            _mainWindowHandle = new System.Windows.Interop.WindowInteropHelper(window).Handle;

            // Application.Activated only fires on app-level inactive→active transitions, so returning
            // to the main window from a Playnite-owned sibling (overlay/dialog/WebView2) never re-fires
            // it — FocusLoss stayed stuck and music silently never resumed. Window.Activated does fire
            // for within-app focus moves; the handler's own guard + verify timer keep it safe.
            if (_mainWindowForActivate != null)
                _mainWindowForActivate.Activated -= OnApplicationActivate;
            _mainWindowForActivate = window;
            _mainWindowForActivate.Activated += OnApplicationActivate;
        }

        // What Windows is showing, which is not always what WPF thinks it asked for. A window the
        // shell started minimized (a "Run: minimized" startup shortcut) is iconic before WPF has an
        // opinion, and WindowState can still read Normal.
        //
        // Falls back to the WPF property whenever there is no handle yet - during startup the handle
        // arrives with AttachWindowStateHandlers, and a window without one is not on screen anyway.
        private bool WindowIsMinimized(Window window)
        {
            if (window == null) return false;
            if (window.WindowState == WindowState.Minimized) return true;
            return _mainWindowHandle != IntPtr.Zero && IsIconic(_mainWindowHandle);
        }

        private bool WindowIsHidden(Window window)
        {
            if (window == null) return false;
            if (!window.IsVisible) return true;
            return _mainWindowHandle != IntPtr.Zero && !IsWindowVisible(_mainWindowHandle);
        }

        // Polls the window state briefly after startup, mirroring OnGameStopVerifyTick - which solves
        // the same "one sample is not enough" problem at game exit, only by removing sources where
        // this one adds them.
        private void StartStartupWindowVerify()
        {
            if (_startupWindowVerifyTimer == null)
            {
                _startupWindowVerifyTimer = new System.Windows.Threading.DispatcherTimer(
                    System.Windows.Threading.DispatcherPriority.Background)
                { Interval = TimeSpan.FromMilliseconds(200) };
                _startupWindowVerifyTimer.Tick += OnStartupWindowVerifyTick;
            }
            _startupWindowVerifyTicks = 0;
            _startupWindowVerifyTimer.Stop();
            _startupWindowVerifyTimer.Start();
        }

        // Additive only: ResyncWindowStatePauseSources gates every source on its own setting, and
        // re-adding a source already present is a HashSet no-op, so ticking repeatedly cannot pause
        // anything the user did not ask to be paused.
        //
        // Deliberately does NOT stop early on "window looks settled". A window that starts normal and
        // is hidden to the tray a moment later is the exact case this exists for.
        //
        // Two budgets, because the two halves fail differently:
        //
        //   Attachment is the one that must not give up. Once StateChanged/IsVisibleChanged are
        //   attached, every later transition is caught by events and this timer stops mattering. If
        //   attachment never happens, minimize and tray pausing are dead for the whole session.
        //   Playnite assigns MainWindow AFTER MainModel.OpenView() returns, and OpenView is what
        //   raises OnApplicationStarted, so being early here is normal rather than exceptional.
        //
        //   Resync only needs to cover the gap before attachment plus the window's own settling. It
        //   is capped, but generously: at machine boot, Playnite launches from a Startup shortcut
        //   against a contended disk and its Visibility/WindowState bindings can take far longer to
        //   propagate than on a warm manual launch.
        private const int StartupVerifyResyncTicks = 50;   // ~10s of ticks
        private const int StartupVerifyMaxTicks = 150;     // ~30s hard stop, so the timer cannot leak

        private void OnStartupWindowVerifyTick(object sender, EventArgs e)
        {
            _startupWindowVerifyTicks++;

            var window = Application.Current?.MainWindow;
            if (window != null)
            {
                bool firstAttach = _windowStateHandlerTarget == null;
                AttachWindowStateHandlers(window);

                // Self-guarded: retries until it lands, then no-ops. Losing this subscription freezes
                // the Playnite volume UniPlaySong scales by at its startup value for the session.
                _fullscreenSettings?.Subscribe(window);
                if (firstAttach)
                {
                    _fileLogger?.Debug($"[StartupVerify] Window available after {_startupWindowVerifyTicks} tick(s) — " +
                                       $"wpf state={window.WindowState}, visible={window.IsVisible}, active={window.IsActive}; " +
                                       $"win32 hwnd={_mainWindowHandle.ToInt64():X}, iconic={IsIconic(_mainWindowHandle)}, " +
                                       $"shown={IsWindowVisible(_mainWindowHandle)}, foreground={(GetForegroundWindow() == _mainWindowHandle)}");
                }

                // Bidirectional: the poll owns what it adds during startup, so a reading that turns
                // out to be wrong corrects itself on the next tick rather than stranding.
                if (_startupWindowVerifyTicks <= StartupVerifyResyncTicks)
                    ResyncWindowStatePauseSources(bidirectional: true);
            }

            bool attached = _windowStateHandlerTarget != null;
            if ((attached && _startupWindowVerifyTicks >= StartupVerifyResyncTicks)
                || _startupWindowVerifyTicks >= StartupVerifyMaxTicks)
            {
                _startupWindowVerifyTimer?.Stop();
            }
        }

        // A radio play-through session suppressed the window-state pause sources, so they were
        // never added. Re-add whatever is genuinely true now that normal pausing resumes.
        // Mirror of OnGameStopVerifyTick, which only ever removes.
        // bidirectional=false is the original radio play-through case: only ever ADD, because the
        // sources it re-asserts were suppressed deliberately and nothing else is wrong.
        //
        // bidirectional=true also RELEASES a source whose condition no longer holds, and that is what
        // makes the startup poll and the Win32 reading safe to have at all. WPF raises StateChanged
        // and IsVisibleChanged only on a CHANGE, so a source added from a reading WPF never agreed
        // with has no event coming to take it back — it just sits there refusing every play,
        // transport buttons included, until something unrelated clears it.
        //
        // Callable from ANY thread. Playnite raises ItemUpdated from library imports and install-size
        // scans on a background task (GameDatabase.EndBufferUpdate -> OnItemUpdated), and anything
        // updating game records — PlayniteAchievements writing unlock data, for one — arrives the same
        // way. Touching Window.WindowState/IsVisible/IsActive there throws
        // InvalidOperationException from Dispatcher.VerifyAccess inside Playnite's import pipeline,
        // which surfaces as Playnite's "unrecoverable error" dialog.
        //
        // A synchronous Dispatcher.Invoke back to the UI thread would fix the access and introduce a
        // deadlock instead: this runs inside Playnite's database write path, which the UI thread can
        // be waiting on. So off-thread readings come from Win32 (IsIconic / IsWindowVisible /
        // GetForegroundWindow), which are callable from any thread and describe the same window.
        private void ResyncWindowStatePauseSources(bool bidirectional = false)
        {
            if (_playbackService == null) return;

            bool onUiThread = Application.Current?.Dispatcher?.CheckAccess() ?? false;
            var window = onUiThread ? Application.Current?.MainWindow : null;
            bool haveHandle = _mainWindowHandle != IntPtr.Zero;

            // Nothing readable: no window on the UI thread, and no handle to fall back on.
            if (window == null && !haveHandle) return;

            bool inactive  = window != null ? !window.IsActive          : GetForegroundWindow() != _mainWindowHandle;
            bool minimized = window != null ? WindowIsMinimized(window) : IsIconic(_mainWindowHandle);
            bool hidden    = window != null ? WindowIsHidden(window)    : !IsWindowVisible(_mainWindowHandle);

            Apply(Models.PauseSource.FocusLoss, inactive && _settings?.PauseOnFocusLoss == true);
            Apply(Models.PauseSource.Minimized, minimized && _settings?.PauseOnMinimize == true);
            Apply(Models.PauseSource.SystemTray, hidden && _settings?.PauseWhenInSystemTray == true);

            void Apply(Models.PauseSource source, bool conditionHolds)
            {
                if (conditionHolds)
                {
                    _playbackService.AddPauseSource(source);
                }
                else if (bidirectional && _playbackService.HasPauseSource(source))
                {
                    _fileLogger?.Debug($"ResyncWindowStatePauseSources: releasing stale {source} — " +
                                       $"thread={(onUiThread ? "ui" : "background")}, " +
                                       $"wpf state={(window != null ? window.WindowState.ToString() : "not read off-thread")}, " +
                                       $"win32 iconic={(haveHandle ? IsIconic(_mainWindowHandle).ToString() : "no handle")}, " +
                                       $"shown={(haveHandle ? IsWindowVisible(_mainWindowHandle).ToString() : "no handle")}");
                    _playbackService.RemovePauseSource(source);
                }
            }
        }

        // Handles application startup events from Playnite. Initializes skip state, login detection, and
        // native music suppression.
        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            _fileLogger?.Debug($"Application started - Mode: {_api.ApplicationInfo.Mode}");

            // App is visible: release the Spotify radio engage gate and recompute immediately so
            // the radio starts now (not on the next poll). Without the gate, the engage fires in the
            // startup window before the overlay/login pause registers -> pause/play/pause churn.
            _appStarted = true;

            // Controller rumble on the beat (Fullscreen only): the driver idles until its setting is on
            if (IsFullscreen && _beatRumble == null)
                _beatRumble = new Audio.BeatRumbleDriver(() => _settingsService?.Current ?? _settings,
                    // Fullscreen's window isn't Application.MainWindow: any of Playnite's windows being active counts
                    () => Application.Current?.Windows.OfType<Window>().Any(w => w.IsActive) == true,
                    // only the selected game's own music rumbles
                    () => _fileService?.GetGameMusicDirectory(SelectedGames?.FirstOrDefault()), _fileLogger);
            _spotifyControlService?.Recompute();
            _spotifyAutoLauncher = new Services.Spotify.SpotifyAutoLauncher(_api, _fileLogger, () => _settings, () => _spotifyClient,
                () => _spotifyControlService, () => IsFullscreen, () => _mainWindowHandle);
            _spotifyAutoLauncher.TryAutoLaunchSpotify();
            UpdateThemePackWatcher(_settingsService?.Current ?? _settings);
            // After every plugin's startup has run, so patches applied in their OnApplicationStarted are in place
            Application.Current?.Dispatcher.BeginInvoke(new Action(() => LogHarmonyPatches("startup")),
                System.Windows.Threading.DispatcherPriority.ContextIdle);

            // Establish the Spotify effects state once at startup (Spotify may already be the active source with
            // effects/visualizer on). Idempotent — safe if nothing applies. Armed here (not earlier): settings-load
            // events during InitializeServices would otherwise start effected output seconds before the theme binds its
            // overlay flags, making Spotify audible during login views. Same gate as the radio engage above.
            //
            // Off the UI thread: the first Evaluate can start capture, whose native handshake (ActivateAudioInterfaceAsync)
            // blocks up to several seconds — on the UI thread that stalls fullscreen theme load. The coordinator is
            // already lock-serialized and safe to drive from any thread (the SMTC worker + watchdog already do).
            if (_spotifyEffectsHost != null)
            {
                _spotifyEffectsHost.Armed = true;
                EvaluateSpotifyEffectsAsync();
            }

            // Recompute the theme-override flag from the controls actually loaded in the theme we started in. Switching
            // Desktop<->Fullscreen is a separate process launch and theme changes require a restart, so this fires fresh
            // each time. A theme with no override control resolves the flag to false (game music plays — prevents a stale
            // true leaking in from a previous theme like PS5-Experience → Aniki); a theme whose control already loaded
            // keeps its Tag, so the Welcome Hub's "play default music" intent is preserved.
            Controls.MusicControlPauseGamePlayDefault.SyncOverrideFromLiveControls();

            LoadLocalization();

            // Register plugin instance for access from dialogs and services
            Application.Current.Properties["UniPlaySongPlugin"] = this;

            if (_settings == null)
            {
                _fileLogger?.Warn("OnApplicationStarted: Settings are null, reloading...");
                _settingsService?.LoadSettings();
            }

            // ResetSkipStateForModeSwitch removed from here — the reset is already handled inside HandleGameSelected
            // (first-time fullscreen detection). Calling it again in OnApplicationStarted caused a double-skip: the
            // auto-select consumed the first skip, then this reset re-armed _firstSelect, forcing users to select twice.

            if (_settings?.ThemeCompatibleSilentSkip == true && IsFullscreen)
            {
                AttachLoginInputHandler();
            }

            // In fullscreen mode: suppress native music (final authoritative call) and
            // integrate with Playnite's BackgroundVolume slider.
            if (IsFullscreen)
            {
                SuppressNativeMusic();

                // Initialize fullscreen volume integration (PlayniteSound-proven pattern). The
                // subscription is attempted here and retried by the startup verify loop — it needs a
                // window that may not exist yet, and losing it silences the whole session.
                InitializeFullscreenSettings();
                _fullscreenSettings.Subscribe(Application.Current?.MainWindow);
                _playbackService?.SetVolumeMultiplier(GetFullscreenVolumeMultiplier());

                // Pause FFT processing — desktop visualizer is not visible in fullscreen.
                // The provider is created per-song, so also gate at creation time (see NAudioMusicPlayer).
                PauseFftProcessing(true);
            }
            else
            {
                // Desktop mode does not apply the multiplier - Playnite's Background Volume governs
                // Fullscreen only, and desktop playback is untouched by it. No warning here either:
                // a value that changes nothing in the mode you are standing in is not worth a
                // notification, and Playnite draws no slider for it in Desktop to act on anyway.
                //
                // The handle is still taken, so the change-watch below can report a value going to 0
                // from wherever it happens.
                InitializeFullscreenSettings();
            }

            // Playnite's Background Volume is reported from GetFullscreenVolumeMultiplier, which only
            // runs in Fullscreen. UniPlaySong's own Music Volume silences it in both modes, so it is
            // checked in both.
            WarnIfUpsVolumeIsZero();

            // "Play Only on Game Select" is handled by the OnFullscreenViewChanged SDK override.
            // See that override for the List ↔ Details transition logic.

            // Subscribe to game collection changes for auto-cleanup of music on game removal
            _api.Database.Games.ItemCollectionChanged += OnGamesCollectionChanged;

            // Subscribe to game state changes for PauseOnGameStart feature
            _api.Database.Games.ItemUpdated += OnGameItemUpdated;

            // Subscribe to application focus/minimize events for PauseOnDeactivate feature
            Application.Current.Deactivated += OnApplicationDeactivate;
            Application.Current.Activated += OnApplicationActivate;
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
            // The window handle and the main window's own Activated hook are attached by
            // AttachWindowStateHandlers, below, which retries until a window exists.

            _externalAudioMonitor = new Monitors.ExternalAudioMonitor(() => _settings, _playbackService, _fileLogger, () => IsDesktop);
            _idleMonitor = new Monitors.IdleMonitor(() => _settings, _playbackService, _fileLogger,
                RewarmJinglePlayerIfEnabled, () => _isUsingLiveEffectsPlayer);
            Monitors.RandomPickerMonitor.Attach(_playbackService, _settings, _fileLogger, () => IsFullscreen);

            // Keyboard shortcuts (General -> Keyboard Shortcuts), system-wide. Re-applied on every settings save.
            try
            {
                _hotkeyService = new Services.GlobalHotkeyService(_fileLogger);
                _hotkeyService.Pressed += OnShortcutPressed;
                _hotkeyService.Apply(_settings?.ShortcutBindings);
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"Keyboard shortcuts failed to start: {ex.Message}");
            }

            // Taskbar thumbnail media controls (Desktop only)
            if (IsDesktop && _settings?.ShowTaskbarMediaControls == true)
            {
                try
                {
                    _taskbarMediaControls = new Services.TaskbarMediaControls(_fileLogger);
                    _taskbarMediaControls.PlayPauseClicked += OnMediaKeyPlayPause;
                    _taskbarMediaControls.NextClicked += OnMediaKeyNext;
                    _taskbarMediaControls.PreviousClicked += OnMediaKeyPrevious;
                    bool isPlaying = IsSpotifyTheActiveMediaSource()
                        ? _spotifyControlService?.IsSpotifyPlaying == true
                        : (_playbackService?.IsPlaying == true && _playbackService?.IsPaused != true);
                    _taskbarMediaControls.Attach(isPlaying);
                    _playbackService.OnPlaybackStateChanged += OnTaskbarPlaybackStateChanged;
                    _playbackService.OnMusicStarted += OnTaskbarMusicStarted;
                    _playbackService.OnMusicStopped += OnTaskbarMusicStopped;
                    // Spotify's own play/pause never touches UPS's playback state, so with only the
                    // subscriptions above the thumbnail icon refreshed just when some UNRELATED UPS
                    // event happened to fire — the icon lagged badly behind Spotify. Track Spotify's
                    // state too. (_spotifyControlService exists here: InitializeServices runs in the
                    // constructor, well before OnApplicationStarted.)
                    if (_spotifyControlService != null)
                        _spotifyControlService.NowPlayingChanged += OnSpotifyStateChangedForTaskbar;
                }
                catch (Exception ex)
                {
                    _fileLogger?.Debug($"TaskbarMediaControls failed to attach: {ex.Message}");
                }
            }

            AttachWindowStateHandlers(Application.Current.MainWindow);

            // Check initial window state and add pause sources if starting minimized/in tray/unfocused
            // This must be called AFTER event handlers are registered but BEFORE music can start playing
            CheckInitialWindowState();

            // ...and keep checking briefly, because that single sample can be taken before the window
            // has reached the state Playnite was told to start it in. See StartStartupWindowVerify.
            StartStartupWindowVerify();

            // Mark initialization complete - this allows deferred playback to proceed
            // Any game selection that happened during startup will now be processed
            _playbackService?.MarkInitializationComplete();

            // Prewarm the jingle audio device so the first sound doesn't pay the cold device-open.
            // Deferred 3s off the startup path; only when some sound feature is actually enabled.
            if (AnySoundFeatureWantsPrewarm())
            {
                System.Threading.Tasks.Task.Delay(3000).ContinueWith(_ =>
                    Application.Current?.Dispatcher?.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Background,
                        new Action(() => _jingleService?.PrewarmJinglePlayer())));
            }

            // DISABLED: GitHub hints update check not run in this build
            // if (_settings?.AutoCheckHintsOnStartup == true)
            // {
            //     CheckForHintsUpdatesAsync();
            // }

            // Icon glow effect (Desktop only) — always create, checks setting dynamically
            if (IsDesktop)
            {
                _iconGlowManager = new IconGlow.IconGlowManager(_settingsService, _fileLogger);

                // Apply glow to the already-selected game on startup.
                // Delayed 1s so Playnite's visual tree is fully rendered before TileFinder runs.
                var selectedGame = _api.MainView.SelectedGames?.FirstOrDefault();
                if (selectedGame != null)
                {
                    System.Threading.Tasks.Task.Delay(1000).ContinueWith(_ =>
                        Application.Current?.Dispatcher?.BeginInvoke(
                            System.Windows.Threading.DispatcherPriority.Loaded,
                            new Action(() => _iconGlowManager?.OnGameSelected(selectedGame))));
                }

                // Hover glow for game list icons — lightweight DropShadowEffect on mouse hover
                _listHoverGlowManager = new IconGlow.ListHoverGlowManager(_settingsService, _iconGlowManager.ColorExtractor);
                System.Threading.Tasks.Task.Delay(1500).ContinueWith(_ =>
                    Application.Current?.Dispatcher?.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Loaded,
                        new Action(() => _listHoverGlowManager?.Attach())));

                // Audio-reactive sidebar background color
                _sidebarGlowManager = new IconGlow.SidebarGlowManager(
                    _iconGlowManager.ColorExtractor, _settingsService, _api);
                System.Threading.Tasks.Task.Delay(2000).ContinueWith(_ =>
                    Application.Current?.Dispatcher?.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Loaded,
                        new Action(() => _sidebarGlowManager?.Attach())));
            }

            // Radio Mode: kick off playback on startup, but respect active pause sources
            // (ThemeOverlay from login screens, Video from intros, etc.)
            if (_settings?.RadioModeEnabled == true && _playbackService?.IsPaused != true)
            {
                _playbackService?.StartRadioPlayback(_settings);
            }

            // Register URI handler for external playback control (playnite://uniplaysong/...)
            _api.UriHandler.RegisterSource("uniplaysong", uriArgs => _externalControlService?.HandleCommand(uriArgs));

        }

        // Asynchronously checks for search hints database updates from GitHub. Runs in the background to
        // avoid blocking startup.
        private void CheckForHintsUpdatesAsync()
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var hintsService = GetSearchHintsService();
                    if (hintsService == null)
                    {
                        _fileLogger?.Warn("CheckForHintsUpdatesAsync: Hints service not available");
                        return;
                    }

                    var (hasUpdate, gitHubCount, currentCount) = hintsService.CheckForHintsUpdates();

                    if (hasUpdate)
                    {
                        _fileLogger?.Debug($"CheckForHintsUpdatesAsync: Update available - GitHub has {gitHubCount} entries, current has {currentCount} entries");

                        // Show notification on UI thread
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            var result = _api.Dialogs.ShowMessage(
                                $"A newer version of the search hints database is available on GitHub.\n\n" +
                                $"Current: {currentCount} entries\n" +
                                $"GitHub: {gitHubCount} entries ({gitHubCount - currentCount} new)\n\n" +
                                $"The search hints database helps auto-download find correct soundtracks for games with problematic names.\n\n" +
                                $"Would you like to download the update now?",
                                "Search Hints Update Available",
                                System.Windows.MessageBoxButton.YesNo);

                            if (result == System.Windows.MessageBoxResult.Yes)
                            {
                                var success = hintsService.DownloadHintsFromGitHub();
                                if (success)
                                {
                                    _api.Dialogs.ShowMessage(
                                        "Search hints database updated successfully.",
                                        "Update Complete");
                                }
                                else
                                {
                                    _api.Dialogs.ShowErrorMessage(
                                        "Failed to download search hints from GitHub.\n\nPlease check your internet connection and try again from the settings menu.",
                                        "Download Failed");
                                }
                            }
                        });
                    }
                    else
                    {
                        _fileLogger?.Debug($"CheckForHintsUpdatesAsync: No update available (GitHub: {gitHubCount}, Current: {currentCount})");
                    }
                }
                catch (Exception ex)
                {
                    _fileLogger?.Warn($"CheckForHintsUpdatesAsync: Error checking for updates - {ex.Message}");
                }
            });
        }

        // Auto-download and auto-tag on library update live in AutoDownloadService.
        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args) => _autoDownload.OnLibraryUpdated(args);

        // Handles application shutdown events from Playnite. Cleans up resources and stops all monitoring
        // systems.
        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            // Set BEFORE any teardown work — late events (theme overlay dismiss, video
            // unload, deferred playback) can still fire after this method starts, and
            // they must be prevented from loading/starting music during process exit.
            _isShuttingDown = true;
            _beatRumble?.Dispose();
            _beatRumble = null;
            _songAnalysis?.Dispose();

            // Recorded so "my Background Volume keeps resetting to 0" can be settled from one log
            // instead of argued: compare it with the InitializeFullscreenSettingsRef line at the NEXT
            // startup. Same value means nothing touched it between sessions. Different means the file
            // was written while Playnite was closed - or a second Playnite process saved its own
            // older copy of fullscreenConfig.json over it on exit, which needs no plugin at all.
            _fileLogger?.Lifecycle($"Shutdown: Playnite BackgroundVolume = {(_fullscreenSettings?.BackgroundVolume ?? 1.0):F2}");
            LogHarmonyPatches("shutdown"); // again, for patches a plugin applied later in the session

            _playbackService?.Stop();
            _api.UriHandler.RemoveSource("uniplaysong");
            _externalControlService = null;
            _dashboardPlaybackService?.Dispose();
            _jingleService?.Cleanup();
            _themePackWatcher?.Dispose();
            _themePackWatcher = null;
            _downloadManager?.Cleanup();
            _httpClient?.Dispose();

            // Unsubscribe from game database events
            _api.Database.Games.ItemCollectionChanged -= OnGamesCollectionChanged;
            _api.Database.Games.ItemUpdated -= OnGameItemUpdated;

            // Unsubscribe from focus/minimize/lock events
            Application.Current.Deactivated -= OnApplicationDeactivate;
            Application.Current.Activated -= OnApplicationActivate;
            if (_mainWindowForActivate != null)
            {
                _mainWindowForActivate.Activated -= OnApplicationActivate;
                _mainWindowForActivate = null;
            }
            _activateVerifyTimer?.Stop();
            _activateVerifyTimer = null;
            _gameStopVerifyTimer?.Stop();
            _gameStopVerifyTimer = null;
            _startupWindowVerifyTimer?.Stop();
            _startupWindowVerifyTimer = null;
            if (_windowStateHandlerTarget != null)
            {
                _windowStateHandlerTarget.StateChanged -= OnWindowStateChanged;
                _windowStateHandlerTarget.IsVisibleChanged -= OnWindowVisibilityChanged;
                _windowStateHandlerTarget = null;
            }
            _fullscreenSettings?.Unsubscribe();
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _sleepCoordinator?.Stop();
            _externalAudioMonitor?.Dispose();
            _externalAudioMonitor = null;
            _idleMonitor?.Stop();
            _idleMonitor = null;
            _focusVerifyTimer?.Stop();
            _focusVerifyTimer = null;
            Monitors.RandomPickerMonitor.Detach();
            _hotkeyService?.Dispose();
            _hotkeyService = null;
            _nowPlayingPublisher?.Dispose();
            _nowPlayingPublisher = null;
            _publisherMetadata = null;
            _activeMediaPollTimer?.Stop();
            _activeMediaViewModel?.Detach();
            // Shut the effects host down BEFORE disposing the control service (unsubscribe first so
            // no late NowPlayingChanged re-engages it) — stops capture, unmutes Spotify, drops the
            // external source + pump thread. Guards against a stuck-muted Spotify across restarts.
            if (_spotifyControlService != null)
                _spotifyControlService.NowPlayingChanged -= OnSpotifyStateChangedForEffects;
            _spotifyEffectsHost?.Shutdown();
            // Safety net: hand Spotify back to Windows unmuted + at normal volume regardless of
            // coordinator state — the theme mute button can mute independently of the effects duck,
            // and a state desync must never leave Spotify silent after Playnite closes.
            _spotifyEffectsHost?.RestoreSpotifyForExit();
            _spotifyEffectsHost = null;
            _spotifyControlService?.Dispose();
            _spotifyControlService = null;
            _spotifyClient?.Dispose();
            _spotifyClient = null;
            _controllerEventRouter = null;
            _iconGlowManager?.Destroy();
            _iconGlowManager = null;
            _sidebarGlowManager?.Detach();
            _sidebarGlowManager = null;
            _listHoverGlowManager?.Detach();
            _listHoverGlowManager = null;
            if (_taskbarMediaControls != null)
            {
                _playbackService.OnPlaybackStateChanged -= OnTaskbarPlaybackStateChanged;
                _playbackService.OnMusicStarted -= OnTaskbarMusicStarted;
                _playbackService.OnMusicStopped -= OnTaskbarMusicStopped;
                if (_spotifyControlService != null)
                    _spotifyControlService.NowPlayingChanged -= OnSpotifyStateChangedForTaskbar;
                _taskbarMediaControls.Detach();
                _taskbarMediaControls = null;
            }
            if (Application.Current.MainWindow != null)
            {
                Application.Current.MainWindow.StateChanged -= OnWindowStateChanged;
                Application.Current.MainWindow.IsVisibleChanged -= OnWindowVisibilityChanged;
            }

            // Remove plugin instance registration
            if (Application.Current?.Properties?.Contains("UniPlaySongPlugin") == true)
            {
                Application.Current.Properties.Remove("UniPlaySongPlugin");
            }

            _fullscreenSettings?.Unsubscribe();

            _dynamicColorCache?.Save();

            // Bank the track that was playing when Playnite closed, then write. Without the
            // Abandon the final stretch of the session - often the longest one - is simply lost.
            _listeningTracker?.Abandon();
            _listeningStore?.Flush();

            _fileLogger?.Debug("Application stopped");
        }

        // The controller button that means "confirm" in Fullscreen — A normally, B when the user
        // enables Swap Confirm/Cancel (read from Playnite's fullscreen settings); A on any failure.
        // Matches GameControllerGesture.ConfirmationBinding.
        private ControllerInput GetFullscreenConfirmButton() =>
            _fullscreenSettings?.SwapsConfirmCancel == true ? ControllerInput.B : ControllerInput.A;

        // "Play Only on Game Select" — fires on every Fullscreen List ↔ Details toggle. Event-driven (SDK 6.16.0+),
        // replaces the previous 200ms polling DispatcherTimer. Playnite invokes this synchronously from the
        // GameDetailsVisible property setter (FullscreenAppViewModel), so the work here must stay lightweight — we
        // just call PlayGameMusic, which does its own async/dispatcher work internally.
        public override void OnFullscreenViewChanged(OnFullscreenViewChangedArgs args)
        {
            // Same defense as OnSettingsServicePropertyChanged: don't start music from a
            // late SDK event fired during teardown.
            if (_isShuttingDown) return;

            if (_settings?.PlayOnlyOnGameSelect != true)
                return;

            _fileLogger?.Debug($"[PlayOnSelect] View changed: {args.NewView}");

            var game = SelectedGames?.FirstOrDefault();
            if (game != null && _coordinator?.ShouldPlayMusic(game) == true)
            {
                // PlayGameMusic checks ActiveFullscreenView internally —
                // List view clears game songs (default music), Details view plays game music.
                _playbackService?.PlayGameMusic(game, _settings, false);
            }
        }

        // Where each press goes (login bypass, embedded theme buttons, UPS dialogs) is ControllerEventRouter's call.
        public override void OnControllerButtonStateChanged(OnControllerButtonStateChangedArgs args)
            => _controllerEventRouter?.Route(args);

        public override void OnDesktopControllerButtonStateChanged(OnControllerButtonStateChangedArgs args)
            => _controllerEventRouter?.Route(args);

        #endregion

        #region Music Playback

        // Extracts dominant colors from a game's artwork for the Dynamic visualizer themes. V1 (Game Art): v6 simple
        // histogram, user-configurable slider params. Alt Algo: v7 advanced algorithm (center-weighted + bucket merging
        // + diversity bonus). Vibrant Vibes: v7 + vivid mode with hardcoded aggressive params.
        private void UpdateDynamicVisualizerColors(Game game)
        {
            bool isV1 = _settings?.VizColorTheme == (int)VizColorTheme.Dynamic;
            bool isAlt = _settings?.VizColorTheme == (int)VizColorTheme.DynamicAlt;
            bool isV2 = _settings?.VizColorTheme == (int)VizColorTheme.DynamicVivid;
            if ((!isV1 && !isAlt && !isV2) || game == null)
                return;

            // Resolve image path — prefer background, fall back to cover
            var imageId = game.BackgroundImage ?? game.CoverImage;
            if (string.IsNullOrEmpty(imageId))
                return;

            string imagePath;
            try
            {
                imagePath = _api.Database.GetFullFilePath(imageId);
            }
            catch
            {
                return;
            }

            if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath))
                return;

            var gameId = game.Id.ToString();
            var pathHash = imagePath.GetHashCode().ToString();

            // V1: v6 algo, user slider params. Alt: v7 algo, user slider params. Vivid: v7 + hardcoded vivid params.
            int mbb, mbt, msb, mst;
            bool useAdvancedAlgo;
            bool vividMode;
            if (isV2)
            {
                mbb = 200; mbt = 180; msb = 70; mst = 75;
                useAdvancedAlgo = true;
                vividMode = true;
            }
            else if (isAlt)
            {
                mbb = _settings.DynMinBrightnessBottom;
                mbt = _settings.DynMinBrightnessTop;
                msb = _settings.DynMinSatBottom;
                mst = _settings.DynMinSatTop;
                useAdvancedAlgo = true;
                vividMode = false;
            }
            else
            {
                mbb = _settings.DynMinBrightnessBottom;
                mbt = _settings.DynMinBrightnessTop;
                msb = _settings.DynMinSatBottom;
                mst = _settings.DynMinSatTop;
                useAdvancedAlgo = false;
                vividMode = false;
            }

            // Algo variant for cache differentiation: 0=v6 simple, 1=v7 advanced, 2=v7+vivid
            int algoVariant = vividMode ? 2 : (useAdvancedAlgo ? 1 : 0);

            // Check cache first — instant if already extracted with same params
            if (_dynamicColorCache.TryGetColors(gameId, pathHash, mbb, mbt, msb, mst, algoVariant, out var cachedBottom, out var cachedTop))
            {
                _settings.DynamicColorBottom = cachedBottom;
                _settings.DynamicColorTop = cachedTop;
                return;
            }

            // Extract on background thread to avoid blocking game selection
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var (bottom, top) = GameColorExtractor.ExtractDominantColors(
                        imagePath, mbb, mbt, msb / 100f, mst / 100f, useAdvancedAlgo, vividMode);
                    _dynamicColorCache.SetColors(gameId, pathHash, mbb, mbt, msb, mst, algoVariant, bottom, top);
                    _dynamicColorCache.Save();

                    Application.Current?.Dispatcher?.Invoke(() =>
                    {
                        if (_settings != null)
                        {
                            _settings.DynamicColorBottom = bottom;
                            _settings.DynamicColorTop = top;
                        }
                    });
                }
                catch (Exception ex)
                {
                    _fileLogger?.Debug($"Dynamic color extraction failed for {game.Name}: {ex.Message}");
                }
            });
        }

        #endregion

        #region Event Handlers

        // Handles changes to the games database collection. When games are removed, deletes their associated
        // music directories if the setting is enabled.
        private void OnGamesCollectionChanged(object sender, ItemCollectionChangedEventArgs<Game> args)
        {
            _songPoolProvider?.InvalidateRadioPool(); // games came or went: the library-wide pools change
            if (_settings?.AutoDeleteMusicOnGameRemoval != true)
            {
                return;
            }

            if (args.RemovedItems == null || args.RemovedItems.Count == 0)
            {
                return;
            }

            foreach (var removedGame in args.RemovedItems)
            {
                try
                {
                    var gameId = removedGame.Id.ToString();
                    var musicDir = Path.Combine(_gamesPath, gameId);

                    if (!Directory.Exists(musicDir))
                    {
                        continue;
                    }

                    // Stop playback if the removed game is currently playing
                    if (_playbackService?.CurrentGame?.Id == removedGame.Id)
                    {
                        _fileLogger?.Debug($"OnGamesCollectionChanged: Stopping playback for removed game '{removedGame.Name}'");
                        _playbackService.Stop();
                    }

                    var fileCount = Directory.GetFiles(musicDir, "*.*", SearchOption.AllDirectories).Length;
                    Directory.Delete(musicDir, true);
                    _fileLogger?.Debug($"OnGamesCollectionChanged: Deleted music directory for removed game '{removedGame.Name}' (ID: {gameId}, {fileCount} files)");
                }
                catch (Exception ex)
                {
                    _fileLogger?.Warn($"OnGamesCollectionChanged: Failed to delete music for removed game '{removedGame.Name}' - {ex.Message}");
                    Logger.Warn($"Failed to delete music directory for removed game '{removedGame.Name}': {ex.Message}");
                }
            }
        }

        // Spotify active/inactive (or now-playing) changed — re-evaluate the effects invariant.
        // Raised from SpotifyControlService.Recompute, which runs on the UI THREAD (DispatcherTimer
        // + playback events). Evaluate can start capture, whose native handshake blocks for up to
        // several seconds — on the UI thread that stalls the theme when Spotify is opened
        // mid-session. Run it off-thread; the host is lock-serialized and thread-safe.
        private void OnSpotifyStateChangedForEffects()
        {
            EvaluateSpotifyEffectsAsync();
        }

        // Runs the effects-host Evaluate off the UI thread. Every Evaluate can start capture whose
        // native handshake blocks for seconds; on the UI thread that stalls the theme. The host is
        // lock-serialized (already driven from the SMTC/watchdog threads), so any thread is safe.
        private void EvaluateSpotifyEffectsAsync()
        {
            var host = _spotifyEffectsHost;
            if (host != null) System.Threading.ThreadPool.QueueUserWorkItem(_ => host.Evaluate());
        }

        private void OnSettingsChanged(object sender, PropertyChangedEventArgs e)
        {
            // VideoIsPlaying and ThemeOverlayActive are handled by OnSettingsServicePropertyChanged
            // (via SettingsService relay) — not here, to avoid double-firing HandleVideoStateChange
            // and HandleThemeOverlayChange which causes inconsistent pause state.

            // Reapply the fullscreen volume multiplier so the boost slider responds live
            // when the user drags it in Settings (instead of waiting for the next game
            // select or Playnite BackgroundVolume change to pick it up).
            if (e.PropertyName == nameof(UniPlaySongSettings.FullscreenVolumeBoostPercent) && IsFullscreen)
            {
                _playbackService?.SetVolumeMultiplier(GetFullscreenVolumeMultiplier());
            }
        }

        // Handles SettingsService property change events. Forwards video state and theme overlay changes to
        // the coordinator.
        private void OnSettingsServicePropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // Ignore late theme-overlay / video-state events fired during Playnite's
            // teardown after OnApplicationStopped. Otherwise UPS loads a new song and
            // plays the first second of its fade-in audibly while the process is dying.
            if (_isShuttingDown) return;

            if (e.PropertyName == nameof(UniPlaySongSettings.VideoIsPlaying))
            {
                _coordinator?.HandleVideoStateChange(_settings.VideoIsPlaying);
                return;
            }
            if (e.PropertyName == nameof(UniPlaySongSettings.ThemeOverlayActive))
            {
                _coordinator?.HandleThemeOverlayChange(_settings.ThemeOverlayActive);
                return;
            }
            if (e.PropertyName == nameof(UniPlaySongSettings.ForceDefaultMusicOverride))
            {
                _coordinator?.HandleForceDefaultMusicOverrideChange(_settings.ForceDefaultMusicOverride);
                return;
            }

            // Spotify effects settings via a theme {PluginSettings} write (bypasses the whole- settings diff in
            // OnSettingsServiceChanged). ApplyLiveEffectsToSpotify needs no backend swap (already-NAudio player), so a
            // direct re-evaluate is correct. A theme write of LiveEffectsEnabled/ShowSpectrumVisualizer can't trigger the
            // backend swap here (that lives in the diff path), but re-evaluating is still safe + idempotent.
            if (e.PropertyName == nameof(UniPlaySongSettings.ApplyLiveEffectsToSpotify) ||
                e.PropertyName == nameof(UniPlaySongSettings.LiveEffectsEnabled) ||
                e.PropertyName == nameof(UniPlaySongSettings.ShowSpectrumVisualizer))
            {
                EvaluateSpotifyEffectsAsync();
                return;
            }

            // Per-property writes from theme {PluginSettings} markup bypass UpdateSettings()
            // entirely — they mutate _currentSettings.<Prop> directly via INotifyPropertyChanged, so
            // OnSettingsServiceChanged (the whole-settings-replaced diff event) never fires and its handlers for
            // EnableMusic/RadioMode/etc. are unreachable from theme toggles. Mirror the relevant diff-event logic here for
            // the four settings the {PluginSettings} integration exposes (EnableMusic, EnableDefaultMusic,
            // RadioModeEnabled, PlayOnlyOnGameSelect) so theme checkboxes round-trip correctly.
            //
            // The desktop settings dialog still flows through OnSettingsServiceChanged
            // (BeginEdit + EndEdit + UpdateSettings), so this code path is theme-only —
            // there's no double-firing.
            if (_playbackService == null) return;
            var game = SelectedGames?.FirstOrDefault() ?? _playbackService.CurrentGame;

            if (e.PropertyName == nameof(UniPlaySongSettings.EnableMusic))
            {
                _fileLogger?.Debug($"OnSettingsServicePropertyChanged: EnableMusic={_settings.EnableMusic} (theme write)");
                if (_settings.EnableMusic)
                {
                    // OFF -> ON: re-react. ShouldPlayMusic re-checks state with new flag.
                    if (game != null && _coordinator?.ShouldPlayMusic(game) == true && _playbackService.IsLoaded != true)
                    {
                        _playbackService.PlayGameMusic(game, _settings, true);
                    }
                }
                else
                {
                    // ON -> OFF: route through PlayGameMusic so the default-music
                    // fallback can fire (when EnableDefaultMusic=true). PlayGameMusic's
                    // EnableMusic=off branch clears
                    // game songs and adds the configured default source. If both EnableMusic and EnableDefaultMusic are off,
                    // PlayGameMusic stops playback on its own. Just calling Stop() here would skip the default fallback
                    // entirely, silencing ambient music too.
                    if (game != null)
                    {
                        _playbackService.PlayGameMusic(game, _settings, true);
                    }
                    else
                    {
                        _playbackService.Stop();
                    }
                }
                return;
            }

            if (e.PropertyName == nameof(UniPlaySongSettings.EnableDefaultMusic))
            {
                _fileLogger?.Debug($"OnSettingsServicePropertyChanged: EnableDefaultMusic={_settings.EnableDefaultMusic} (theme write)");
                _playbackService.ClearLastDefaultMusicPath();
                if (game != null)
                {
                    _playbackService.PlayGameMusic(game, _settings, true);
                }
                return;
            }

            if (e.PropertyName == nameof(UniPlaySongSettings.RadioModeEnabled))
            {
                _fileLogger?.Debug($"OnSettingsServicePropertyChanged: RadioModeEnabled={_settings.RadioModeEnabled} (theme write)");
                if (_settings.RadioModeEnabled)
                {
                    // OFF -> ON: enter radio directly. PlayGameMusic with forceReload=true would skip the radio branch entirely
                    // (`&& !forceReload`), so we'd just reload game music and never enter the pool. Calling
                    // StartRadioPlayback bypasses that conflict and matches what game- switch entry does internally.
                    //
                    // Honor MusicOnlyForInstalledGames yield: if the user is on an
                    // installed game with its own music, radio should defer to game music
                    // (same rule as the game-switch path in PlayGameMusic).
                    bool yieldToGameMusic = false;
                    if (game != null && _settings.MusicOnlyForInstalledGames && game.IsInstalled)
                    {
                        var songCount = _playbackService.CurrentGameSongCount;
                        if (songCount > 0)
                        {
                            yieldToGameMusic = true;
                            _fileLogger?.Debug($"RadioMode toggled ON, but yielding to {game.Name} ({songCount} songs)");
                        }
                    }
                    if (!yieldToGameMusic)
                    {
                        if (_settings.RadioMusicSource == RadioMusicSource.Spotify)
                        {
                            // Spotify is the radio source: there is no UPS pool to start — instead the currently-playing game music must
                            // STOP so Spotify plays alone. Routing through PlayGameMusic (no forceReload) hits the SpotifyRadioMode
                            // suppression branch (fade-out + suppress). Without this, toggling the theme's Radio Mode ON leaves game music
                            // playing alongside Spotify.
                            if (game != null) _playbackService.PlayGameMusic(game, _settings);
                            else _playbackService.Stop(); // no game context — just silence UPS
                            _playbackService.DropSourcesNowSuppressed(_settings); // turned on mid-game (#93)
                            _spotifyControlService?.Recompute(); // engage Spotify now, not on the next poll
                            _spotifyAutoLauncher?.TryAutoLaunchSpotify(); // just became the source: open the app if that's on
                        }
                        else
                        {
                            _playbackService.StartRadioPlayback(_settings);
                            _playbackService.DropSourcesNowSuppressed(_settings); // turned on mid-game (#93)
                        }
                    }
                }
                else
                {
                    // ON -> OFF: leave radio, fall back to whatever fits the current game.
                    if (_playbackService.IsInRadioMode) _playbackService.StopRadioMode();
                    _playbackService.ClearRadioUpNext(); // radio may have yielded to a game: not "in radio", queue still full
                    if (game != null) _playbackService.PlayGameMusic(game, _settings, true);
                }
                return;
            }

            // "Switch Radio Mode": a theme flipped the radio SOURCE (UPS pool <-> Spotify)
            // live via {PluginSettings Path=SwitchRadioMode / RadioMusicSource}. Re-route ONLY when
            // Radio Mode is already ON — this switches the source, it does not turn radio on/off. When
            // radio is off, the new source is just stored and takes effect the next time it turns on.
            // Uses the SAME proven sub-logic as the RadioModeEnabled ON path above (branching on
            // RadioMusicSource == Spotify) to avoid the both-playing / engage-timing bugs.
            if (e.PropertyName == nameof(UniPlaySongSettings.RadioMusicSource))
            {
                _fileLogger?.Debug($"OnSettingsServicePropertyChanged: RadioMusicSource={_settings.RadioMusicSource} (theme write)");
                if (!_settings.RadioModeEnabled) return; // source stored; applied when radio turns on

                if (_settings.RadioMusicSource == RadioMusicSource.Spotify)
                {
                    // Switching TO Spotify: stop the UPS radio pool so Spotify plays alone. Routing
                    // through PlayGameMusic (no forceReload) hits the SpotifyRadioMode suppression
                    // branch (fade-out + suppress); Recompute engages Spotify now, not on the next poll.
                    if (_playbackService.IsInRadioMode) _playbackService.StopRadioMode();
                    _playbackService.ClearRadioUpNext(); // radio may have yielded to a game: not "in radio", queue still full
                    if (game != null) _playbackService.PlayGameMusic(game, _settings);
                    else _playbackService.Stop();
                    _spotifyControlService?.Recompute();
                    _spotifyAutoLauncher?.TryAutoLaunchSpotify(); // just became the source: open the app if that's on
                }
                else
                {
                    // Switching TO a UPS pool: disengage Spotify (Recompute sees SpotifyRadioMode now
                    // false and releases control) and start the UPS radio pool.
                    _spotifyControlService?.Recompute();
                    _playbackService.StartRadioPlayback(_settings);
                }
                return;
            }

            if (e.PropertyName == nameof(UniPlaySongSettings.PlayOnlyOnGameSelect))
            {
                _fileLogger?.Debug($"OnSettingsServicePropertyChanged: PlayOnlyOnGameSelect={_settings.PlayOnlyOnGameSelect} (theme write)");
                // Replay so the new flag's List/Details view gating is applied.
                if (game != null) _playbackService.PlayGameMusic(game, _settings, true);
                return;
            }

            // Calm Down Mode theme binding. The CalmDownProcessor self-reacts
            // to setting changes by reading CalmDownModeEnabled in its audio Read() — so the per-song chain doesn't need
            // rebuilding. The backend is rebuilt only when the toggle changes which one is needed (NeedsNAudio), e.g. Calm
            // Down turned on over SDL2. Mirrors the diff-event logic in OnSettingsServiceChanged.
            if (e.PropertyName == nameof(UniPlaySongSettings.CalmDownModeEnabled))
            {
                _fileLogger?.Debug($"OnSettingsServicePropertyChanged: CalmDownModeEnabled={_settings.CalmDownModeEnabled} (theme write)");
                if (NeedsNAudio(_settings) != _isUsingLiveEffectsPlayer)
                {
                    _fileLogger?.Debug("OnSettingsServicePropertyChanged: CalmDownMode toggle requires backend swap, recreating player");
                    RecreateMusicPlayerForLiveEffects();
                }
                // Calm Down alone can drive the Spotify effects path (duck + calmed copy), so
                // re-evaluate the effects host on toggle even when no backend swap was needed.
                EvaluateSpotifyEffectsAsync();
                return;
            }

            // Same for the equalizer: switched on while SDL2 is playing, it would do nothing until the dialog's Save.
            // The settings dialog edits the live object, so this fires as the box is ticked.
            if (e.PropertyName == nameof(UniPlaySongSettings.EqualizerEnabled))
            {
                if (NeedsNAudio(_settings) != _isUsingLiveEffectsPlayer)
                {
                    _fileLogger?.Debug($"OnSettingsServicePropertyChanged: EqualizerEnabled={_settings.EqualizerEnabled} requires backend swap, recreating player");
                    RecreateMusicPlayerForLiveEffects();
                }
                return;
            }
        }

        // Handles SettingsService settings changed events. Manages plugin-level concerns: volume updates,
        // media monitor, and PropertyChanged subscriptions. Coordinator subscribes directly to
        // SettingsService, so no manual UpdateSettings() needed.
        // Other plugins' Harmony patches on UPS methods change how UPS behaves, so they go in the log ungated: a bug
        // report from a patched UPS must say so. Nothing patched: one debug-only line.
        private void LogHarmonyPatches(string when)
        {
            var patches = HarmonyPatchReport.PatchesOn(typeof(UniPlaySong).Assembly);
            if (patches.Count == 0)
            {
                _fileLogger?.Info($"Harmony patches on UPS ({when}): none");
                return;
            }
            _fileLogger?.Lifecycle($"Harmony patches on UPS ({when}): {patches.Count}");
            foreach (var line in patches) _fileLogger?.Lifecycle("  " + line);
        }

        // playnite://uniplaysong/thememusic/<path> (null = clear): stores the pick for the active theme, saves, and
        // plays it now if theme music is playing. Runs on the UI thread, where the URI handler is called.
        private void SetThemeMusicOverride(string path)
        {
            var themeId = PlayniteThemeHelper.GetActiveFullscreenThemeId();
            var settings = _settingsService?.Current ?? _settings;
            if (themeId == null || settings == null) return;

            if (path == null) settings.ThemeMusicOverrides.Remove(themeId);
            else settings.ThemeMusicOverrides[themeId] = path;
            SavePluginSettings(settings);
            _fileLogger?.Info($"Theme music for {themeId}: {path ?? "(cleared, theme's own file)"}");
            _playbackService?.ReloadThemeMusic();
        }

        // Watches the theme's audio folder for theme pack music only while default music is on and its source is Active
        // Theme Music; any other setting disposes the watcher. Playnite applies a theme change at restart, so the folder
        // is fixed for the session.
        private void UpdateThemePackWatcher(UniPlaySongSettings settings)
        {
            if (_isShuttingDown) return;
            if (settings?.EnableDefaultMusic != true || settings.DefaultMusicSourceOption != DefaultMusicSource.ActiveThemeMusic)
            {
                _themePackWatcher?.Dispose();
                _themePackWatcher = null;
                return;
            }

            if (_themePackWatcher == null)
            {
                _themePackWatcher = new Services.ThemePackAudioWatcher(() =>
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!_isShuttingDown) _playbackService?.ReloadThemeMusic();
                    })));
            }
            _themePackWatcher.Watch(PlayniteThemeHelper.ActiveThemeAudioDirectory(),
                PlayniteThemeHelper.ThemePackAudioBaseName + "*");
        }

        private void OnSettingsServiceChanged(object sender, SettingsChangedEventArgs e)
        {
            // Stage the buffer for the NEXT device open. Usually that means a Playnite restart (the
            // UI says so), but it also lands without one when the device is reopened after idle
            // teardown — no reason to make that case wait.
            if (_settings != null)
                Services.SDL2MusicPlayer.SetAudioBufferSamples(_settings.AudioBufferSamples);

            _hotkeyService?.Apply(e.NewSettings?.ShortcutBindings);

            // Read live rather than captured, so turning listening history off stops recording at
            // once instead of at the next restart. A settings save swaps the whole settings object,
            // so anything holding the old one by reference would keep the old answer forever.
            if (_listeningStore != null && _settings != null)
                _listeningStore.Enabled = _settings.EnableListeningHistory;

            // Refresh the top panel so items whose visibility is a setting appear or disappear now.
            // TopPanelItem.Visible is observable, so flipping it updates Playnite's panel live - but
            // nothing was calling UpdateIcons on a settings change, only on playback events. The
            // visualizer and peak meter got away with it because their toggles force a player
            // rebuild, which raises music events as a side effect; the Calm Down button changes no
            // audio state, so its toggle produced nothing visible until the next song change and
            // read as "needs a restart".
            _topPanelMediaControl?.UpdateIcons();

            // Coordinator subscribes directly to SettingsService - no manual update needed

            // Resolve the game to re-react against. Prefer Playnite's current selection (covers the typical "user is
            // browsing the library" case), but fall back to whatever game UPS is currently playing music for. Without the
            // fallback, every settings flip silently no-ops in Fullscreen until the user manually focuses a game card —
            // which made the new theme {PluginSettings} toggles feel broken (toggle did nothing on the home view, only
            // "woke up" after the user navigated to a game). _playbackService.CurrentGame is the most recent game music was
            // started for, so it's a sensible substitute when SelectedGames is empty.
            Game ResolveContextGame()
            {
                var sel = SelectedGames?.FirstOrDefault();
                if (sel != null) return sel;
                return _playbackService?.CurrentGame;
            }

            // Check if MusicState or EnableMusic changed - if so, re-react against playback
            // MusicVolume gates playback, it does not merely scale it: ShouldPlayMusic refuses outright
            // at 0. So dropping to 0 lets playback stop, and raising it again would leave the user in
            // silence until the next game switch called PlayGameMusic. Crossing zero belongs with the
            // other gate changes below.
            //
            // Only the CROSSING counts. Treating every volume change as a gate change would restart the
            // song on each drag of the slider.
            bool volumeGateOpened = e.OldSettings != null && e.NewSettings != null &&
                e.OldSettings.MusicVolume <= 0 && e.NewSettings.MusicVolume > 0;

            bool musicSettingsChanged = e.OldSettings != null && e.NewSettings != null &&
                (e.OldSettings.MusicState != e.NewSettings.MusicState ||
                 e.OldSettings.DefaultMusicState != e.NewSettings.DefaultMusicState ||
                 e.OldSettings.EnableMusic != e.NewSettings.EnableMusic);

            // Nothing to restart if the track survived the silent spell - SetVolume below simply makes it
            // audible again. Replaying regardless would jump a song that was playing all along.
            if (volumeGateOpened && _playbackService?.IsPlaying != true)
            {
                musicSettingsChanged = true;
                _fileLogger?.Debug("OnSettingsServiceChanged: music volume raised above 0 with nothing playing - restarting playback");
            }

            // Either zero silences everything, so both get said out loud and both get taken back.
            WarnIfUpsVolumeIsZero();

            if (musicSettingsChanged)
            {
                var game = ResolveContextGame();
                if (game != null && _coordinator != null)
                {
                    // Route through PlayGameMusic, which applies both "where it plays" settings for this mode:
                    //   game music allowed here    → game music (or default if the game has none and default is allowed)
                    //   game music not allowed here → default music if allowed here, else stop
                    // Calling Stop() directly here would silence the ambient when only game music was turned off.
                    _fileLogger?.Debug($"OnSettingsServiceChanged: music mode settings changed - replaying for {game.Name} (Game: {e.NewSettings.MusicState}, Default: {e.NewSettings.DefaultMusicState}, Enable: {e.NewSettings.EnableMusic})");
                    _playbackService?.PlayGameMusic(game, e.NewSettings, true);
                }
                else if (e.NewSettings?.AllowsAnyMusicInMode(IsFullscreen) == false)
                {
                    // No game selected and no music allowed in this mode - stop any default music
                    _fileLogger?.Debug("OnSettingsServiceChanged: Music disabled - stopping all playback");
                    _playbackService?.Stop();
                }
            }

            // Update playback service volume if needed
            if (_playbackService != null && e.NewSettings != null)
            {
                _playbackService.SetVolume(e.NewSettings.MusicVolume / Constants.VolumeDivisor);

                // Re-point the service's cached settings. A save hands out a new settings object; without this the service
                // keeps reading the pre-save values until the next PlayGameMusic, which made toggles like
                // RadioPlaysThroughGames apply only intermittently. Pointer swap only — no playback side effects.
                _playbackService.RefreshSettings(e.NewSettings);
            }

            // Always update MediaElementsMonitor's settings reference on every settings change.
            // Without this, the monitor writes VideoIsPlaying to a stale settings object
            // after any plugin's settings are saved (Playnite creates a new settings instance).
            MediaElementsMonitor.UpdateSettings(e.NewSettings);

            // Attach media monitor if pause on trailer setting was just enabled
            if (e.OldSettings?.PauseOnTrailer != e.NewSettings?.PauseOnTrailer)
            {
                if (e.NewSettings?.PauseOnTrailer == true)
                {
                    MediaElementsMonitor.Attach(_api, e.NewSettings);
                }
            }

            // Start/stop external audio poll timer based on setting
            if (e.OldSettings?.PauseOnExternalAudio != e.NewSettings?.PauseOnExternalAudio)
            {
                _externalAudioMonitor?.SetEnabled(e.NewSettings?.PauseOnExternalAudio == true);
            }

            // Recreate DownloadManager if download settings changed (so YouTubeDownloader gets new settings)
            if (e.OldSettings != null && e.NewSettings != null)
            {
                bool downloadSettingsChanged =
                    e.OldSettings.YtDlpPath != e.NewSettings.YtDlpPath ||
                    e.OldSettings.FFmpegPath != e.NewSettings.FFmpegPath ||
                    e.OldSettings.CookieMode != e.NewSettings.CookieMode ||
                    e.OldSettings.CustomCookiesFilePath != e.NewSettings.CustomCookiesFilePath ||
                    e.OldSettings.YtDlpExtraOptions != e.NewSettings.YtDlpExtraOptions;

                if (downloadSettingsChanged && _downloadManager != null)
                {
                    // Live-update the existing DownloadManager instead of recreating it. Dialog handlers (DownloadDialogService,
                    // ControllerDialogHandler) hold a reference to THIS _downloadManager instance, so replacing it would leave
                    // those handlers downloading with a stale YtDlpPath / cookie config.
                    _downloadManager.UpdateSettings(
                        e.NewSettings?.YtDlpPath,
                        e.NewSettings?.FFmpegPath,
                        e.NewSettings?.CookieMode ?? CookieMode.None,
                        e.NewSettings?.CustomCookiesFilePath ?? string.Empty,
                        e.NewSettings?.YtDlpExtraOptions);
                }

                // Check if player backend needs switching (Live Effects, Visualizer, Peak Meter, True Crossfade, or Calm Down require NAudio)
                bool liveEffectsChanged = e.OldSettings.LiveEffectsEnabled != e.NewSettings.LiveEffectsEnabled;
                bool vizToggled = e.OldSettings.ShowSpectrumVisualizer != e.NewSettings.ShowSpectrumVisualizer;
                bool peakMeterToggled = e.OldSettings.ShowPeakMeter != e.NewSettings.ShowPeakMeter;
                bool crossfadeToggled = e.OldSettings.EnableTrueCrossfade != e.NewSettings.EnableTrueCrossfade;
                // Live Effects, Calm Down (and CalmDownOnIdle) and the equalizer need NAudio but any NAudio player hosts them
                // (the effects chain reads LiveEffectsEnabled live), so they rebuild the backend only when they change which
                // one is needed - toggling effects on an NAudio player applies in place without restarting the song. The
                // theme-write path may already have swapped as the box was ticked; then nothing is left to do here.
                bool calmDownChanged = e.OldSettings.CalmDownModeEnabled != e.NewSettings.CalmDownModeEnabled
                    || e.OldSettings.CalmDownOnIdle != e.NewSettings.CalmDownOnIdle;
                bool equalizerChanged = e.OldSettings.EqualizerEnabled != e.NewSettings.EqualizerEnabled;
                bool rumbleChanged = e.OldSettings.VisualizerBeatRumble != e.NewSettings.VisualizerBeatRumble;
                bool backendSwap = vizToggled || peakMeterToggled || crossfadeToggled
                    || ((liveEffectsChanged || calmDownChanged || equalizerChanged || rumbleChanged)
                        && NeedsNAudio(e.NewSettings) != _isUsingLiveEffectsPlayer);
                bool applyToSpotifyChanged = e.OldSettings.ApplyLiveEffectsToSpotify != e.NewSettings.ApplyLiveEffectsToSpotify;

                if (backendSwap)
                {
                    // Carry-forward A/B: recreating the player disposes the current NAudio backend and its external-source chain
                    // WITHOUT the coordinator knowing. Shut the host down first (unmutes Spotify + drops the now-dead external
                    // source / stale viz .Current) so we never leave Spotify muted against a disposed player. Re-evaluate after the
                    // new player exists so effected output/pump re-attach to it.
                    _spotifyEffectsHost?.Shutdown();

                    _fileLogger?.Debug($"Player backend change: LiveEffects={e.NewSettings.LiveEffectsEnabled}, Visualizer={e.NewSettings.ShowSpectrumVisualizer}, PeakMeter={e.NewSettings.ShowPeakMeter}, Crossfade={e.NewSettings.EnableTrueCrossfade}, CalmDown={e.NewSettings.CalmDownModeEnabled} - recreating music player");
                    RecreateMusicPlayerForLiveEffects();
                }

                // Re-evaluate the Spotify effects invariant whenever a relevant setting changed (a backend swap re-attaches;
                // Live Effects or ApplyToSpotify can flip in place).
                if (backendSwap || liveEffectsChanged || applyToSpotifyChanged)
                {
                    EvaluateSpotifyEffectsAsync();
                }

                // A live-effects preset change (Style / Reverb / chain-order) rewrites the effect chain but does NOT swap the
                // backend, so the block above won't rebuild — and while effecting Spotify the effected-output chain is baked
                // at start, so the new preset can't apply and the output goes silent until a Playnite restart. Rebuild the
                // effected output in place (Spotify stays ducked) so the new preset takes effect now.
                bool effectPresetChanged = e.OldSettings.SelectedStylePreset != e.NewSettings.SelectedStylePreset
                    || e.OldSettings.SelectedReverbPreset != e.NewSettings.SelectedReverbPreset
                    || e.OldSettings.EffectChainPreset != e.NewSettings.EffectChainPreset;
                if (!backendSwap && effectPresetChanged && _spotifyEffectsHost?.IsEffecting == true)
                {
                    System.Threading.ThreadPool.QueueUserWorkItem(_ => _spotifyEffectsHost?.RebuildEffectedOutput());
                }
            }

            // Reload default music when source, folder, or rotation list changes
            if (e.OldSettings != null && e.NewSettings != null)
            {
                bool defaultMusicChanged =
                    e.OldSettings.DefaultMusicSourceOption != e.NewSettings.DefaultMusicSourceOption ||
                    e.OldSettings.DefaultMusicPath != e.NewSettings.DefaultMusicPath ||
                    !FolderListsEqual(e.OldSettings.DefaultMusicFolderPaths, e.NewSettings.DefaultMusicFolderPaths) ||
                    !FolderListsEqual(e.OldSettings.RadioCustomFolderPaths, e.NewSettings.RadioCustomFolderPaths) ||
                    e.OldSettings.SelectedBundledPreset != e.NewSettings.SelectedBundledPreset ||
                    e.OldSettings.RandomizeBundledTrackOnStartup != e.NewSettings.RandomizeBundledTrackOnStartup ||
                    e.OldSettings.EnableDefaultMusic != e.NewSettings.EnableDefaultMusic ||
                    !RotationIdsEqual(e.OldSettings.CustomRotationGameIds, e.NewSettings.CustomRotationGameIds);

                if (defaultMusicChanged && _playbackService != null)
                {
                    _fileLogger?.Debug($"Default music settings changed (source: {e.OldSettings.DefaultMusicSourceOption} → {e.NewSettings.DefaultMusicSourceOption}), reloading");
                    // Spotify just became the default source: open the app if that's on, as switching Radio to it does
                    if (e.NewSettings.DefaultMusicSourceOption == DefaultMusicSource.Spotify
                        && e.OldSettings.DefaultMusicSourceOption != DefaultMusicSource.Spotify)
                        _spotifyAutoLauncher?.TryAutoLaunchSpotify();
                    // If the randomize flag changed, clear the session pick so a fresh
                    // roll happens on the next GetEffectivePresetFilename call. Without this,
                    // toggling OFF then ON would re-use the stale cached random pick.
                    if (e.OldSettings.RandomizeBundledTrackOnStartup != e.NewSettings.RandomizeBundledTrackOnStartup)
                    {
                        Services.BundledPresetService.ResetSessionRandomPick();
                    }
                    // Clear cached default song so a fresh pick happens
                    _playbackService.ClearLastDefaultMusicPath();
                    // Replay for current/last-played game with new settings
                    var game = ResolveContextGame();
                    if (game != null)
                    {
                        _playbackService.PlayGameMusic(game, e.NewSettings, true);
                    }
                }

                // Radio Mode toggle handler — when flipped mid-playback (theme {PluginSettings}
                // binding or Fullscreen Extensions menu), the player must react. Without this, the current track keeps playing
                // until natural end, then silence (no auto- advance because _isInRadioMode was never set true). PlayGameMusic
                // only enters the radio branch on game switch, so settings-driven flips need their own kick. Mirrors the radio
                // entry/exit logic from PlayGameMusic.
                bool radioModeChanged = e.OldSettings.RadioModeEnabled != e.NewSettings.RadioModeEnabled;
                // Source switch while radio stays on (e.g. pool → Spotify in the dialog) must also
                // re-enter: without it the old source keeps playing alongside the new one.
                bool radioSourceChanged = e.NewSettings.RadioModeEnabled
                    && e.OldSettings.RadioMusicSource != e.NewSettings.RadioMusicSource;
                if ((radioModeChanged || radioSourceChanged) && _playbackService != null)
                {
                    var game = ResolveContextGame();
                    if (e.NewSettings.RadioModeEnabled)
                    {
                        // false → true: enter radio directly. PlayGameMusic with
                        // forceReload=true skips the radio branch (its check is
                        // `RadioModeEnabled && !forceReload`), so we'd reload game
                        // music instead of starting radio. Call StartRadioPlayback
                        // directly, honoring the MusicOnlyForInstalledGames yield rule.
                        bool yieldToGameMusic = false;
                        if (game != null && e.NewSettings.MusicOnlyForInstalledGames && game.IsInstalled)
                        {
                            var songCount = _playbackService.CurrentGameSongCount;
                            if (songCount > 0)
                            {
                                yieldToGameMusic = true;
                                _fileLogger?.Debug($"RadioMode toggled ON via dialog, yielding to {game.Name} ({songCount} songs)");
                            }
                        }
                        if (!yieldToGameMusic)
                        {
                            if (e.NewSettings.RadioMusicSource == RadioMusicSource.Spotify)
                            {
                                // Spotify is the radio source: no UPS pool to start — the playing game/pool music must STOP so Spotify plays
                                // alone. PlayGameMusic (no forceReload) hits the SpotifyRadioMode suppression branch (fade-out + suppress).
                                // Same as the theme-toggle path.
                                _fileLogger?.Debug("RadioMode ON via dialog (Spotify source) — suppressing UPS music");
                                if (game != null) _playbackService.PlayGameMusic(game, e.NewSettings);
                                else _playbackService.Stop();
                                _playbackService.DropSourcesNowSuppressed(e.NewSettings); // turned on mid-game (#93)
                                _spotifyControlService?.Recompute(); // engage now, not on the next poll
                                _spotifyAutoLauncher?.TryAutoLaunchSpotify(); // just became the source: open the app if that's on
                            }
                            else
                            {
                                _fileLogger?.Debug("RadioMode toggled ON via dialog — starting radio");
                                // Also covers Spotify → pool: the pool starts here and the control
                                // service's disengage pauses Spotify.
                                _playbackService.StartRadioPlayback(e.NewSettings);
                                _playbackService.DropSourcesNowSuppressed(e.NewSettings); // turned on mid-game (#93)
                            }
                        }
                    }
                    else
                    {
                        // true → false: stop radio if active, then fall back to whatever
                        // would normally play for the current game (game music or default).
                        _fileLogger?.Debug("RadioMode toggled OFF mid-playback — leaving radio");
                        if (_playbackService.IsInRadioMode)
                        {
                            _playbackService.StopRadioMode();
                        }
                        _playbackService.ClearRadioUpNext();
                        if (game != null)
                        {
                            _playbackService.PlayGameMusic(game, e.NewSettings, true);
                        }
                    }
                }
            }

            // Re-subscribe to PropertyChanged for backward compatibility
            if (e.OldSettings != null)
            {
                e.OldSettings.PropertyChanged -= OnSettingsChanged;
            }
            if (e.NewSettings != null)
            {
                e.NewSettings.PropertyChanged += OnSettingsChanged;
            }

            // Themes bind {PluginSettings} through this plugin's Settings property: without this they keep the previous
            // object for good, and every live value they show (now playing, progress, art) freezes at the save. The new
            // object starts with none of the live values, so the now-playing ones are published into it again.
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Settings)));
            _nowPlayingPublisher?.Republish();
            UpdateThemePackWatcher(e.NewSettings);

            // Hand the new settings object to the consumers that CAPTURE it rather than reading it
            // live, or they go on using the previous one for the rest of the session.
            //
            // Saving settings replaces the whole object; components that read through
            // _settingsService.Current pick that up for free, but these three keep a static
            // reference taken at startup. They were pointed at the new object exactly once, during
            // initialization (see the UpdateServices calls there), and never again - so every save
            // left the theme's media controls bound to a settings instance nobody was updating any
            // more. The symptom is a theme control that stops responding after the user visits
            // settings, and keeps working perfectly until they do.
            if (e.NewSettings != null)
            {
                try
                {
                    Controls.MusicControl.UpdateServices(e.NewSettings);
                    Controls.MusicControlPauseGamePlayDefault.UpdateServices(e.NewSettings);

                    // Attach is idempotent - it reassigns state and guards its class-handler
                    // registration - so this refreshes the captured settings without re-hooking.
                    Monitors.RandomPickerMonitor.Attach(_playbackService, e.NewSettings, _fileLogger, () => IsFullscreen);
                }
                catch (Exception ex)
                {
                    _fileLogger?.Error($"Failed to hand new settings to captured consumers: {ex.Message}", ex);
                }
            }
        }

        // The Recently played rows' pictures from the last session, read off the UI thread and set in one go on it
        private static void LoadRecentTrackArt(Services.RecentTrackArtCache cache)
        {
            var keys = Services.RecentTracks.Games.Items.Select(t => t.Key).ToList();
            var dispatcher = Application.Current?.Dispatcher;
            if (keys.Count == 0 || dispatcher == null) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                var art = keys.Select(k => new KeyValuePair<string, System.Windows.Media.ImageSource>(k, cache.Load(k)))
                              .Where(a => a.Value != null).ToList();
                if (art.Count > 0) dispatcher.BeginInvoke((Action)(() => Services.RecentTracks.Games.SetArt(art)));
            });
        }

        // The Fullscreen Music Info Card's player controls. Read live: services and the settings object are replaced over a
        // session, so nothing here is captured.
        private Features.MusicInfoCard.Player.MusicInfoCardPlayerHost BuildMusicInfoCardPlayerHost()
            => new Features.MusicInfoCard.Player.MusicInfoCardPlayerHost
            {
                Snapshot = () => _activeMediaService?.GetSnapshot(),
                PlayingPath = () => IsSpotifyTheActiveMediaSource() ? null : _playbackService?.CurrentSongPath,
                NowPlaying = () => (_settings?.NowPlayingTitle, _settings?.NowPlayingArtist),
                PrimaryPath = game => game == null ? null : _fileService?.GetPrimarySong(game),
                PlayPause = () => _activeMediaService?.PlayPause(),
                Next = () => _activeMediaService?.Next(),
                Previous = () => _activeMediaService?.Previous(),
                SeekBy = seconds => _activeMediaService?.SeekBy(seconds),
                SeekTo = percent => _activeMediaService?.SeekTo(percent),
                PlaySong = (game, path) => _playbackService?.PlaySong(game, path),
                // Radio Mode (local or Spotify) yielded to the picked song until the card closes; the normal path then puts
                // the radio back (a fresh radio pick, or Spotify resuming). A pause made on the card paused the picked
                // song, not the radio: dropped once the radio is back, so the fresh pick starts instead of loading paused.
                // After PlayGameMusic, not before: removed first, it would resume the outgoing card song for a moment.
                LeavePlayer = game =>
                {
                    if (game == null || _settings?.RadioModeEnabled != true || _playbackService == null) return;
                    _playbackService.PlayGameMusic(game, _settings);
                    _playbackService.RemovePauseSource(Models.PauseSource.Manual);
                },
                CalmDownOn = () => _settings?.CalmDownModeEnabled == true,
                LiveEffectsOn = () => _settings?.LiveEffectsEnabled == true,
                ToggleCalmDown = () => UpdateSettingsFromMenu(s => s.CalmDownModeEnabled = !s.CalmDownModeEnabled, "MusicInfoCard"),
                ToggleLiveEffects = () => UpdateSettingsFromMenu(s => s.LiveEffectsEnabled = !s.LiveEffectsEnabled, "MusicInfoCard"),
                Listening = () => _listeningStore?.Snapshot(),
                GameMusicFolder = game => game == null ? null : _fileService?.GetGameMusicDirectory(game),
                GameActivity = game => game == null ? null
                    : Features.MusicInfoCard.Player.GameActivityText.Line(game.LastActivity, DateTime.Now),
            };

        // Same folders in the same order (case ignored, as Windows paths are)
        private static bool FolderListsEqual(List<string> a, List<string> b) =>
            (a ?? new List<string>()).SequenceEqual(b ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

        private static bool RotationIdsEqual(List<Guid> a, List<Guid> b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        // One-time migration: converts old boolean default music settings to the new enum-based DefaultMusicSourceOption.
        // Existing users who had UseNativeMusicAsDefault=true → NativeTheme, else with a custom path → CustomFile, else → BundledPreset.
        // New installs already default to BundledPreset and this is a no-op.
        private void MigrateBundledPresetSettings()
        {
            if (_settings == null) return;

            bool changed = false;

            if (!_settings.BundledPresetMigrated)
            {
                // All existing users migrate to bundled presets
                _settings.DefaultMusicSourceOption = DefaultMusicSource.BundledPreset;
                _settings.BundledPresetMigrated = true;
                changed = true;
            }

            // Silent migration of the deprecated NativeTheme source: UPS and Playnite would both play the same
            // background.mp3. Shades of Orange (the track Playnite's default Fullscreen theme uses) ships as a bundled
            // preset, so routing through BundledPreset keeps the "vanilla-theme ambient" intent. SelectedBundledPreset is
            // left untouched — a user's own pick is kept; otherwise the validation block below ensures a sensible fallback.
#pragma warning disable CS0618
            if (_settings.DefaultMusicSourceOption == DefaultMusicSource.NativeTheme)
            {
                _settings.DefaultMusicSourceOption = DefaultMusicSource.BundledPreset;
                _fileLogger?.Info("MigrateBundledPresetSettings: NativeTheme (deprecated v1.5.0) → BundledPreset");
                changed = true;
            }
#pragma warning restore CS0618

            // Always validate: if preset is blank or doesn't resolve to a real file, fix it
            if (string.IsNullOrEmpty(_settings.SelectedBundledPreset) ||
                Services.BundledPresetService.ResolvePresetPath(_settings.SelectedBundledPreset) == null)
            {
                _settings.SelectedBundledPreset = Services.BundledPresetService.GetDefaultPresetFilename();
                changed = true;
            }

            if (changed && _settingsService?.SettingsLoadedFromDisk == true)
            {
                // Guarded like the OnLibraryUpdated save: never persist over a file that didn't load.
                SavePluginSettings(_settings);
                _fileLogger?.Debug($"BundledPreset migration: source={_settings.DefaultMusicSourceOption}, preset={_settings.SelectedBundledPreset}");
            }
        }

        // Called when settings are saved in the settings UI. Reloads settings via SettingsService, which
        // automatically notifies all subscribers.
        public void OnSettingsSaved()
        {
            // Reload settings from disk via SettingsService
            // SettingsService will automatically notify all subscribers via SettingsChanged event
            _settingsService.LoadSettings();

            // Stop at once when no music at all is allowed in this mode any more. Only then: game music being off here
            // leaves default music free to play, and stopping on that alone silenced the default ambient on every save.
            var currentSettings = _settingsService.Current;
            if (currentSettings != null && _coordinator != null && !currentSettings.AllowsAnyMusicInMode(IsFullscreen))
            {
                _fileLogger?.Debug($"OnSettingsSaved: Stopping music immediately (Game: {currentSettings.MusicState}, Default: {currentSettings.DefaultMusicState}, Mode: {(IsFullscreen ? "Fullscreen" : "Desktop")})");
                _playbackService?.Stop();
            }
        }

        private void OnMainModelChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != "ActiveView") return;
            _coordinator.HandleViewChange();
        }

        // Handles window state changes (minimize/restore). Pauses music when minimized if PauseOnMinimize is
        // enabled.
        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            var windowState = Application.Current?.MainWindow?.WindowState;
            switch (windowState)
            {
                case WindowState.Normal:
                case WindowState.Maximized:
                    // Always remove — if the source isn't present, HashSet.Remove is a no-op
                    _playbackService?.RemovePauseSource(Models.PauseSource.Minimized);
                    // Restore is a wake path now that minimize releases: re-open the jingle device
                    // so the first sound after coming back doesn't pay the cold open. Matches what
                    // unlock, resume and idle-exit already do.
                    RewarmJinglePlayerIfEnabled();
                    break;
                case WindowState.Minimized:
                    if (_settings?.PauseOnMinimize == true)
                        _playbackService?.AddPauseSource(Models.PauseSource.Minimized);
                    // Out of the way — release now rather than waiting out the idle countdown.
                    // No-ops while anything is still audible, so minimizing with PauseOnMinimize
                    // off keeps playing.
                    _sleepCoordinator?.OnWindowHidden("Minimized");
                    break;
            }
        }

        // Handles window visibility changes (show/hide in system tray). Pauses music when hidden in system
        // tray if PauseWhenInSystemTray is enabled.
        private void OnWindowVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            var isVisible = (bool)e.NewValue;
            if (isVisible)
            {
                // Always remove — if the source isn't present, HashSet.Remove is a no-op
                _playbackService?.RemovePauseSource(Models.PauseSource.SystemTray);
                RewarmJinglePlayerIfEnabled(); // see the window-state sibling
            }
            else
            {
                if (_settings?.PauseWhenInSystemTray == true)
                    _playbackService?.AddPauseSource(Models.PauseSource.SystemTray);
                _sleepCoordinator?.OnWindowHidden("Hidden to tray");
            }
        }

        // Handles application losing focus. If ignore-brief is enabled, checks if focus went to the task switcher
        // overlay. ForegroundStaging is transitional (appears while alt-tab overlay is visible), so we poll every 100ms
        // until the foreground resolves to a real window.
        private void OnApplicationDeactivate(object sender, EventArgs e)
        {
            // A genuine deactivation supersedes any pending activate re-check — without this,
            // a stale verify tick could resume music right after the user left again.
            _activateVerifyTimer?.Stop();

            if (_settings?.PauseOnFocusLoss != true)
                return;

            // Skip P/Invoke work if already paused (e.g., game running, idle, manual pause)
            if (_playbackService?.IsPaused == true)
            {
                _playbackService.AddPauseSource(Models.PauseSource.FocusLoss);
                return;
            }

            if (_settings?.FocusLossIgnoreBrief == true && IsForegroundTaskSwitcher())
            {
                // Alt-tab overlay detected — poll until it resolves
                if (_focusVerifyTimer == null)
                {
                    _focusVerifyTimer = new System.Windows.Threading.DispatcherTimer(
                        System.Windows.Threading.DispatcherPriority.Normal);
                    _focusVerifyTimer.Interval = TimeSpan.FromMilliseconds(100);
                    _focusVerifyTimer.Tick += OnFocusVerifyTick;
                }
                _focusVerifyTimer.Stop();
                _focusVerifyTimer.Start();
                return;
            }

            // Real focus loss (non-switcher window, or ignore-brief disabled)
            _playbackService?.AddPauseSource(Models.PauseSource.FocusLoss);
            _dashboardPlaybackService?.PauseForSystem();
        }

        // Polls until the foreground window is no longer a task switcher overlay.
        // Once resolved: if it's our window → aborted alt-tab (no pause). Otherwise → real switch (pause).
        private void OnFocusVerifyTick(object sender, EventArgs e)
        {
            if (IsForegroundTaskSwitcher())
                return; // Still in task switcher — keep polling

            // Resolved — stop polling and decide
            _focusVerifyTimer?.Stop();

            if (GetForegroundWindow() != _mainWindowHandle)
                _playbackService?.AddPauseSource(Models.PauseSource.FocusLoss);
            // Else: aborted alt-tab — focus returned to Playnite, no pause needed
        }

        // Checks if the current foreground window is a known task switcher overlay.
        // Reuses a single StringBuilder to avoid allocations on every poll tick.
        private bool IsForegroundTaskSwitcher()
        {
            var foreground = GetForegroundWindow();
            _classNameBuffer.Clear();
            GetClassName(foreground, _classNameBuffer, _classNameBuffer.Capacity);
            return _taskSwitcherClassNames.Contains(_classNameBuffer.ToString());
        }

        // Handles application gaining focus.
        // Cancels pending verification if alt-tab was aborted.
        // If StayPaused is enabled, converts FocusLoss → Manual so play button can clear it naturally.
        private void OnApplicationActivate(object sender, EventArgs e)
        {
            // Cancel pending focus verification — focus returned before the check fired
            _focusVerifyTimer?.Stop();

            // Application.Activated fires when ANY window owned by Playnite gets focus, not just
            // the main window. The Keyboard Launcher (a global hotkey-triggered Spotlight-style overlay) is a sibling
            // window that activates while Playnite's main window stays in the background. Same goes for any Playnite-owned
            // modal dialog opened from another app. Without this guard, music would resume the moment the launcher opens
            // even though the user isn't actually looking at Playnite's main window. Symmetric to the check
            // OnFocusVerifyTick already does on the deactivate side.
            if (_mainWindowHandle != IntPtr.Zero && GetForegroundWindow() != _mainWindowHandle)
            {
                // Not the main window (yet). This can be a genuine sibling activation (launcher — stay paused) OR a
                // foreground-transfer race where Windows still reports the previous app for a few ms. A one-shot bail here
                // would strand FocusLoss (Application.Activated never re-fires while the app stays active), so briefly
                // re-poll before giving up.
                StartActivateVerify();
                return;
            }

            CompleteActivationResume();
        }

        // Clears the focus-loss pause once the main window is confirmed foreground.
        // Idempotent: RemovePauseSource no-ops when absent, ConvertPauseSource checks
        // Contains, and ResumeFromSystem is gated on its own system-pause flag.
        private void CompleteActivationResume()
        {
            if (_settings?.FocusLossStayPaused == true && _settings?.PauseOnFocusLoss == true)
            {
                // Atomic swap: FocusLoss → Manual so play button can clear it naturally.
                // Must be atomic to avoid audible resume blip between remove and add.
                _playbackService?.ConvertPauseSource(Models.PauseSource.FocusLoss, Models.PauseSource.Manual);
            }
            else
            {
                // Default: always remove FocusLoss (no-op if not present)
                _playbackService?.RemovePauseSource(Models.PauseSource.FocusLoss);
            }

            // The caller has confirmed the main window is the foreground window, and a foreground
            // window is neither minimized nor sitting in the tray. Both are normally released by
            // StateChanged/IsVisibleChanged, but a source added from a state WPF never agreed it was
            // in has no such event coming - so releasing them here is what stops a startup reading
            // from stranding the music silent. No-ops when absent.
            _playbackService?.RemovePauseSource(Models.PauseSource.Minimized);
            _playbackService?.RemovePauseSource(Models.PauseSource.SystemTray);

            _dashboardPlaybackService?.ResumeFromSystem();
        }

        // Bounded re-check after an activation that didn't land on the main window: polls every 100ms for up to ~2s.
        // Resolves the foreground-transfer race (clears within a tick or two) while still leaving FocusLoss in place
        // for a genuine sibling overlay (launcher) that keeps focus past the window.
        private void StartActivateVerify()
        {
            if (_activateVerifyTimer == null)
            {
                _activateVerifyTimer = new System.Windows.Threading.DispatcherTimer(
                    System.Windows.Threading.DispatcherPriority.Normal);
                _activateVerifyTimer.Interval = TimeSpan.FromMilliseconds(100);
                _activateVerifyTimer.Tick += OnActivateVerifyTick;
            }
            _activateVerifyTicks = 0;
            _activateVerifyTimer.Stop();
            _activateVerifyTimer.Start();
        }

        private void OnActivateVerifyTick(object sender, EventArgs e)
        {
            if (GetForegroundWindow() == _mainWindowHandle)
            {
                _activateVerifyTimer?.Stop();
                CompleteActivationResume();
                return;
            }
            if (++_activateVerifyTicks >= 20)
                _activateVerifyTimer?.Stop(); // sibling still holds focus — stay paused
        }

        // Handles Windows session lock/unlock (Win+L).
        // SessionSwitch fires on a non-UI thread, so Dispatcher.Invoke is required.
        private void OnSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock)
            {
                Application.Current?.Dispatcher?.Invoke(() =>
                {
                    if (_settings?.PauseOnSystemLock == true)
                    {
                        _playbackService?.AddPauseSource(Models.PauseSource.SystemLock);
                        _dashboardPlaybackService?.PauseForSystem();
                    }
                    _sleepCoordinator?.OnLockOrSuspend("SessionLock"); // release devices regardless of pause pref
                    // Device release tears down the effected-Spotify mixer; shut the host down so
                    // Spotify unmutes (never left ducked + silent) and rebuilds on unlock.
                    _spotifyEffectsHost?.Shutdown();
                });
            }
            else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock)
            {
                Application.Current?.Dispatcher?.Invoke(() =>
                {
                    // Clear idle state — user is back at the PC
                    _idleMonitor?.ClearIdleState();

                    // Always remove — HashSet.Remove is a no-op if not present. Removing SystemLock drives fader.Resume() →
                    // player.Resume(), which rebuilds the device released on lock and seeks back to the saved position (see
                    // NAudioMusicPlayer.Resume). No explicit restore/reload needed — that would restart the track from the start.
                    _playbackService?.RemovePauseSource(Models.PauseSource.SystemLock);
                    _dashboardPlaybackService?.ResumeFromSystem();
                    RewarmJinglePlayerIfEnabled();
                    // Rebuild effected Spotify output on unlock (Shutdown ran on lock).
                    EvaluateSpotifyEffectsAsync();
                });
            }
        }

        // Whether any feature that plays through JingleService is enabled — the gate for warming its
        // audio device.
        //
        // Must list EVERY such feature, not just the celebration jingles: PrewarmJinglePlayer also
        // opens SDL2's shared device for EXTERNAL notification sounds (achievement unlocks, ControlUp
        // controller detection). A missing feature pays the full cold cost on every fire — ~110ms
        // device open + ~30ms first decode on top of the output buffer — again after each idle teardown.
        private bool AnySoundFeatureWantsPrewarm()
        {
            // Deliberately not gated on EnableMusic or on mode: every one of these fires on its own
            // trigger, not on music playback. Marking a game completed plays its fanfare whether or
            // not music is enabled, so a Desktop-mode user with music off still needs a warm device.
            // The idle teardown closes the device again afterwards.
            return _settings?.EnableCompletionCelebration == true
                || _settings?.EnableAbandonedSound == true
                || _settings?.EnableAchievementSound == true
                || _settings?.EnableControlUpDetectSound == true;
        }


        // Re-open the jingle audio device after an idle/lock/suspend release so the first
        // jingle after wake stays instant. Only when a sound feature is on. Deferred slightly so it
        // doesn't contend with the main player's resume work.
        private void RewarmJinglePlayerIfEnabled()
        {
            if (!AnySoundFeatureWantsPrewarm())
                return;
            System.Threading.Tasks.Task.Delay(1500).ContinueWith(_ =>
                Application.Current?.Dispatcher?.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() => _jingleService?.PrewarmJinglePlayer())));
        }

        // Release all audio devices when the OS is about to suspend (manual sleep,
        // lid close, power button) and on resume let them reopen lazily. Fires on a threadpool
        // thread; ReleaseAllDevices is thread-safe and must NOT block on the UI thread.
        private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
            {
                // Release the audio devices FIRST, directly on this threadpool thread, so Windows
                // can sleep within its ~2s budget without waiting on a busy UI thread.
                _sleepCoordinator?.OnLockOrSuspend("Suspend detected");

                // The device release tears down the mixer hosting effected Spotify. Shut the effects
                // host down too (unmutes Spotify — never leave it ducked + silent) and re-evaluate
                // so it rebuilds cleanly on resume when the device comes back.
                _spotifyEffectsHost?.Shutdown();

                // Then mark playback paused with its own Suspended source, so that on wake RemovePauseSource(Suspended)
                // drives the self-healing resume-at-position (the player already saved its position during device release),
                // while a lock taken before the sleep (SystemLock) keeps it paused until unlock. AddPauseSource sets the
                // pause flag synchronously, so it survives even if the UI thread doesn't finish the fade before the freeze.
                Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                {
                    _playbackService?.AddPauseSource(Models.PauseSource.Suspended);
                    _dashboardPlaybackService?.PauseForSystem();
                }));
            }
            else if (e.Mode == Microsoft.Win32.PowerModes.Resume)
            {
                Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                {
                    _fileLogger?.Debug("[Sleep] Resume — reopening device + resuming at saved position");
                    // Removing Suspended drives fader.Resume() → player.Resume(), which rebuilds the released
                    // device and seeks back to where the track was (see NAudioMusicPlayer.Resume) - unless the
                    // session is still locked, in which case SystemLock holds it until unlock. Idle is cleared
                    // through IdleMonitor, which owns it, so it can pause again on the next idle stretch.
                    _idleMonitor?.ClearIdleState();
                    _playbackService?.RemovePauseSource(Models.PauseSource.Suspended);
                    if (_playbackService?.HasPauseSource(Models.PauseSource.SystemLock) != true)
                        _dashboardPlaybackService?.ResumeFromSystem();
                    RewarmJinglePlayerIfEnabled();
                    // Rebuild effected Spotify output if it was active before suspend (Shutdown ran
                    // on suspend); the host re-captures + re-attaches to the fresh device.
                    EvaluateSpotifyEffectsAsync();
                }));
            }
        }

        #region Media Key Handlers

        // Spotify-vs-UPS transport routing for the media keys AND the taskbar thumbnail buttons —
        // they share these handlers. ONLY the Spotify branch is new: when Spotify is not the active
        // source these fall through to the original UPS-player logic unchanged, guard included.
        // (Routing everything through ActiveMediaService.PlayPause() dropped that
        // "IsPlaying || IsLoaded" guard, so a press with nothing loaded pinned a sticky Manual pause
        // source and playback stayed silent — hence the deliberately narrow branch here.)
        // Same signal ActiveMediaService.ResolveSource() uses, and it's a cached, non-blocking read.
        private bool IsSpotifyTheActiveMediaSource() => _spotifyControlService?.IsSpotifyTheSource == true;

        // Spotify is the radio but its app is closed (never opened, or quit mid-session): Play opens it, and the launcher
        // plays it once it's up. Asked for, so it doesn't wait on "Open Spotify automatically". True when handled.
        private bool OpenSpotifyForPlay()
        {
            if (_settings?.SpotifyRadioMode != true || _spotifyControlService?.IsSpotifyActive == true) return false;
            _fileLogger?.Debug("Play: Spotify is the radio source but not open — opening it");
            _spotifyAutoLauncher?.TryAutoLaunchSpotify(userAsked: true);
            return true;
        }

        private void OnMediaKeyPlayPause()
        {
            if (OpenSpotifyForPlay())
            {
                _topPanelMediaControl?.UpdateIcons();
                return;
            }

            if (IsSpotifyTheActiveMediaSource())
            {
                // Spotify owns the audio here; UPS's player is suppressed but still loaded, so driving _playbackService started
                // UPS game music ALONGSIDE Spotify. Route through ActiveMediaService so SpotifyControlService's manual
                // pause/resume bookkeeping stays authoritative and theme transport bindings refresh with it.
                _activeMediaService?.PlayPause();
                _topPanelMediaControl?.UpdateIcons();
                return;
            }

            if (_playbackService == null) return;

            if (_playbackService.IsPaused)
            {
                _playbackService.NotifyManualStart();
                _playbackService.RemovePauseSource(Models.PauseSource.Manual);
            }
            else if (_playbackService.IsPlaying || _playbackService.IsLoaded)
            {
                _playbackService.AddPauseSource(Models.PauseSource.Manual);
            }

            _topPanelMediaControl?.UpdateIcons();
        }

        // Play/Pause and Next share the media-key/taskbar handlers. Calm Down and volume go through the same settings
        // writer as the top panel's moon: it saves, and its diff event applies the change (backend swap, new volume).
        private void OnShortcutPressed(Services.ShortcutAction action)
        {
            switch (action)
            {
                case Services.ShortcutAction.PlayPause: OnMediaKeyPlayPause(); break;
                case Services.ShortcutAction.Next: OnMediaKeyNext(); break;
                case Services.ShortcutAction.CalmDown:
                    UpdateSettingsFromMenu(s => s.CalmDownModeEnabled = !s.CalmDownModeEnabled, "KeyboardShortcut");
                    _topPanelMediaControl?.UpdateIcons();
                    break;
                case Services.ShortcutAction.VolumeUp:
                    UpdateSettingsFromMenu(s => s.MusicVolume += Constants.VolumeShortcutStep, "KeyboardShortcut");
                    break;
                case Services.ShortcutAction.VolumeDown:
                    UpdateSettingsFromMenu(s => s.MusicVolume -= Constants.VolumeShortcutStep, "KeyboardShortcut");
                    break;
            }
        }

        // The Now Playing card's list: what can be played from here right now (rules in NowPlayingCardTracks).
        private (DeskMediaControl.NowPlayingCardContext, IReadOnlyList<DeskMediaControl.NowPlayingCardTrack>) BuildNowPlayingCardTracks()
        {
            bool radio = _playbackService?.IsInRadioMode == true && _playbackService?.IsRadioYieldedToGameMusic != true;
            var game = _playbackService?.CurrentGame;
            var songs = game == null || _fileService == null ? null : _fileService.GetAvailableSongs(game);
            return DeskMediaControl.NowPlayingCardTracks.Build(
                IsSpotifyTheActiveMediaSource(), radio, _playbackService?.IsPlayingDefaultMusic == true,
                _playbackService?.CurrentSongPath, _settings?.NowPlayingTitle, songs,
                Services.RecentTracks.RadioUpNext.Items.ToList(), Services.RecentTracks.Spotify.Items.ToList(),
                game == null ? null : _fileService?.GetPrimarySong(game), NowPlayingCardGameName());
        }

        // The card's "Move to Recycle Bin" for a song of the playing game. The playing song is skipped first (the music
        // stops if it's the game's only song); afterwards the primary song is cleared if it was this one, and the cache
        // (song list, music tags) is refreshed.
        private async System.Threading.Tasks.Task<bool> RecycleNowPlayingCardSong(string path)
        {
            var game = _playbackService?.CurrentGame;
            if (game == null || _fileService == null) return false;
            bool playing = string.Equals(path, _playbackService.CurrentSongPath, StringComparison.OrdinalIgnoreCase);
            bool onlySong = _fileService.GetAvailableSongs(game).Count < 2;
            bool primary = string.Equals(path, _fileService.GetPrimarySong(game), StringComparison.OrdinalIgnoreCase);
            bool moved = await Services.SongRecycler.RecycleAsync(path, playing,
                () => { if (onlySong) _playbackService.Stop(); else _playbackService.SkipToNextSong(); },
                message => _fileLogger?.Warn(message));
            if (moved)
            {
                if (primary) _fileService.ClearPrimarySong(game);
                _fileService.InvalidateCacheForGame(game);
            }
            return moved;
        }

        // The card's banner art: the game's background (or cover) while its music plays, so the banner matches what's
        // on screen and doesn't change from track to track; Spotify and default music keep the track's own art.
        // The game the playing song belongs to, for the card's line under the title: Radio's song names its own game
        private string NowPlayingCardGameName()
        {
            if (_playbackService == null || IsSpotifyTheActiveMediaSource()) return null;
            // Radio plays through the default-music path, so its flag is set too: ask Radio first. A song outside the
            // games folder (real default music) resolves to no game.
            if (_playbackService.IsInRadioMode) return ResolveOwningGameFromPath(_playbackService.CurrentSongPath)?.Name;
            return _playbackService.IsPlayingDefaultMusic ? null : _playbackService.CurrentGame?.Name;
        }

        private string NowPlayingCardArt()
        {
            var game = _playbackService?.CurrentGame;
            if (game != null && !IsSpotifyTheActiveMediaSource() && _playbackService?.IsPlayingDefaultMusic != true)
            {
                foreach (var id in new[] { game.BackgroundImage, game.CoverImage })
                {
                    if (string.IsNullOrEmpty(id)) continue;
                    var path = _api.Database.GetFullFilePath(id);
                    if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;
                }
            }
            return _settings?.NowPlayingAlbumArtPath;
        }

        private void PlayNowPlayingCardTrack(DeskMediaControl.NowPlayingCardTrack track)
        {
            if (track?.Path == null || _playbackService == null) return;
            if (_playbackService.IsInRadioMode && !_playbackService.IsRadioYieldedToGameMusic) _playbackService.PlayRadioQueued(track.Path);
            else if (_playbackService.CurrentGame != null) _playbackService.PlaySong(_playbackService.CurrentGame, track.Path);
        }

        private void OnMediaKeyNext()
        {
            if (IsSpotifyTheActiveMediaSource()) _activeMediaService?.Next();
            else _playbackService?.SkipToNextSong();
            _topPanelMediaControl?.UpdateIcons();
        }

        private void OnMediaKeyPrevious()
        {
            if (IsSpotifyTheActiveMediaSource()) _activeMediaService?.Previous();
            else _playbackService?.RestartCurrentSong();
            _topPanelMediaControl?.UpdateIcons();
        }

        #endregion

        private void OnTaskbarPlaybackStateChanged()
        {
            // Match the transport routing above: with Spotify active UPS's own player is suppressed, so reading it alone
            // left the thumbnail button stuck on "Play" while Spotify was audibly playing. IsSpotifyPlaying is the client's
            // cached volatile state — no SMTC round-trip, safe on this frequently-raised handler.
            bool isPlaying = IsSpotifyTheActiveMediaSource()
                ? _spotifyControlService?.IsSpotifyPlaying == true
                : (_playbackService?.IsPlaying == true && _playbackService?.IsPaused != true);
            _taskbarMediaControls?.UpdatePlaybackState(isPlaying);
        }

        // NowPlayingChanged is raised outside SpotifyControlService's lock and can arrive on the SMTC
        // worker/threadpool. ThumbButtonInfo.ImageSource is a DependencyObject property, so the refresh has to run on
        // the UI thread. BeginInvoke, never a synchronous Invoke: a sync marshal from an SMTC callback thread can
        // deadlock against a UI thread already inside Recompute — the launch-freeze class this codebase has been
        // bitten by before.
        private void OnSpotifyStateChangedForTaskbar()
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess()) { OnTaskbarPlaybackStateChanged(); return; }
            dispatcher.BeginInvoke(new Action(OnTaskbarPlaybackStateChanged));
        }

        private void OnTaskbarMusicStarted(UniPlaySongSettings settings)
        {
            _taskbarMediaControls?.UpdatePlaybackState(true);
        }

        private void OnTaskbarMusicStopped(UniPlaySongSettings settings)
        {
            _taskbarMediaControls?.UpdatePlaybackState(false);
        }

        // Early check of initial window state during service initialization. Called before OnGameSelected can
        // trigger music playback. This is a best-effort check - if MainWindow isn't available yet, we retry
        // in CheckInitialWindowState().
        private void CheckInitialWindowStateEarly()
        {
            try
            {
                var window = Application.Current?.MainWindow;
                if (window == null) return;

                if (_settings?.PauseOnMinimize == true && window.WindowState == WindowState.Minimized)
                    _playbackService?.AddPauseSource(Models.PauseSource.Minimized);

                if (_settings?.PauseWhenInSystemTray == true && !window.IsVisible)
                    _playbackService?.AddPauseSource(Models.PauseSource.SystemTray);

                if (_settings?.PauseOnFocusLoss == true && !window.IsActive)
                    _playbackService?.AddPauseSource(Models.PauseSource.FocusLoss);
            }
            catch
            {
                // Early initialization - window may not be fully available yet
            }
        }

        // Checks the initial window state at startup and adds appropriate pause sources. This ensures music
        // doesn't play if Playnite starts minimized, in system tray, or unfocused. Called once after event
        // handlers are registered in OnApplicationStarted.
        private void CheckInitialWindowState()
        {
            var window = Application.Current?.MainWindow;
            if (window == null)
            {
                _fileLogger?.Debug("CheckInitialWindowState: MainWindow is null — Playnite assigns it after OpenView() returns; the startup verify will retry");
                return;
            }

            // Logs what was read: music starting with no Pause line proves no source was added, but
            // not why. Both readings, because they can disagree - see WindowIsMinimized.
            _fileLogger?.Debug($"CheckInitialWindowState: wpf state={window.WindowState}, visible={window.IsVisible}, active={window.IsActive}; " +
                               $"win32 iconic={(_mainWindowHandle != IntPtr.Zero ? IsIconic(_mainWindowHandle).ToString() : "no handle")}, " +
                               $"shown={(_mainWindowHandle != IntPtr.Zero ? IsWindowVisible(_mainWindowHandle).ToString() : "no handle")} " +
                               $"(PauseOnMinimize={_settings?.PauseOnMinimize}, PauseWhenInSystemTray={_settings?.PauseWhenInSystemTray}, PauseOnFocusLoss={_settings?.PauseOnFocusLoss})");

            if (_settings?.PauseOnMinimize == true && WindowIsMinimized(window))
                _playbackService?.AddPauseSource(Models.PauseSource.Minimized);

            if (_settings?.PauseWhenInSystemTray == true && WindowIsHidden(window))
                _playbackService?.AddPauseSource(Models.PauseSource.SystemTray);

            if (_settings?.PauseOnFocusLoss == true && !window.IsActive)
                _playbackService?.AddPauseSource(Models.PauseSource.FocusLoss);
        }

        private void OnLoginDismissKeyPress(object sender, KeyEventArgs e)
        {
            // Keys that typically dismiss login screens
            if (e.Key == Key.Enter || e.Key == Key.Space || e.Key == Key.Escape || e.Key == Key.Return)
            {
                _coordinator.HandleLoginDismiss();
                // Compatible mode: Native music plays naturally (we don't suppress unless our music plays)
                // No special handling needed - Playnite handles it
            }
        }

        #endregion

        #region Initialization

        private void LoadLocalization()
        {
            try
            {
                var culture = System.Globalization.CultureInfo.CurrentUICulture.Name; // e.g. "fr-FR"
                var normalized = culture.Replace('-', '_');                            // "fr_FR"
                var candidates = new[] { normalized, normalized.Substring(0, 2) };    // ["fr_FR", "fr"]

                string loaded = null;
                foreach (var candidate in candidates)
                {
                    var uri = new System.Uri($"pack://application:,,,/UniPlaySong;component/Localization/{candidate}.xaml", System.UriKind.Absolute);
                    try
                    {
                        var dict = new ResourceDictionary { Source = uri };
                        Application.Current.Resources.MergedDictionaries.Add(dict);
                        loaded = candidate;
                        break;
                    }
                    catch { /* locale file doesn't exist, try next */ }
                }

                if (loaded == null)
                {
                    // Fall back to English
                    var uri = new System.Uri("pack://application:,,,/UniPlaySong;component/Localization/en_US.xaml", System.UriKind.Absolute);
                    var dict = new ResourceDictionary { Source = uri };
                    Application.Current.Resources.MergedDictionaries.Add(dict);
                }
            }
            catch (Exception ex)
            {
                _fileLogger?.Warn($"LoadLocalization failed: {ex.Message}");
            }
        }

        private void InitializeServices()
        {
            _warnings = new OneTimeWarnings(_api, _fileLogger);
            _fullscreenSettings = new Services.PlayniteFullscreenSettings(_api, _fileLogger);
            _fullscreenSettings.BackgroundVolumeChanged += OnPlayniteBackgroundVolumeChanged;

            var basePath = Constants.ExtensionDataPath(_api.Paths.ConfigurationPath);
            var gamesPath = Path.Combine(basePath, Constants.GamesFolderName);
            _gamesPath = gamesPath;
            var tempPath = Path.Combine(basePath, Constants.TempFolderName);

            // ExtraMetadataLoader stores trailers at <Config>\ExtraMetadata\Games\{GameId}
            // (a sibling of our own UniPlaySong\Games path). Derive it from the SDK
            // ConfigurationPath so it resolves on portable installs too — never hand-walk paths.
            var emlGamesPath = Path.Combine(_api.Paths.ConfigurationPath, Constants.ExtraMetadataFolderName, Constants.GamesFolderName);

            // Initialize error handler service (for centralized error handling)
            _errorHandler = new ErrorHandlerService(Logger, _fileLogger, _api);

            _fileService = new GameMusicFileService(gamesPath, _errorHandler, () => _settings, emlGamesPath);
            // Reads _fileService through a lambda, not a captured reference — this field is
            // reassigned when the music path changes.
            _songPoolProvider = new Services.SongPoolProvider(_api, () => _fileService, _fileLogger);
            _maintenance = new Services.LibraryMaintenanceService(
                _api, _fileLogger, _gamesPath,
                () => _fileService, () => _playbackService, () => _trailerAudioService);

            // Trailer-audio extraction service: demuxes EML VideoTrailer.mp4 audio for
            // no-music games when DefaultMusicSource.DeferToTrailerAudio is selected.
            // basePath is <Config>\ExtraMetadata\UniPlaySong — the cache lives under it.
            _trailerAudioService = new Services.TrailerAudioService(_settings, emlGamesPath, basePath, _fileLogger);

            // Listening history, owned here and handed to the playback service. (A backend swap no longer rebuilds
            // that service - ReplacePlayer swaps only its player - but the store still belongs to the plugin.)
            _listeningStore = new Services.ListeningHistoryStore(
                basePath,
                enabled: _settings?.EnableListeningHistory ?? true,
                fileLogger: _fileLogger);
            _listeningTracker = new Services.ListeningTracker(_listeningStore);

            // Create the appropriate music player based on LiveEffectsEnabled setting
            _currentMusicPlayer = CreateMusicPlayer();

            _playbackService = new MusicPlaybackService(_currentMusicPlayer, _fileService, _fileLogger, _errorHandler, _trailerAudioService, _listeningTracker);
            _playbackService.SetDefaultSongPoolProvider(GetDefaultSongPool);
            // Theme music, first match wins: the theme's pick through the thememusic URI, a theme pack's
            // UPS_ThemePackBGAudio*.*, then the theme's own UPS_BackgroundAudio.*. Picks and pack files play from a
            // copy, so a theme or pack can overwrite its file while it plays.
            var themeMusicCopy = new Services.ThemeMusicCopy(Path.Combine(basePath, Constants.ThemeMusicCacheFolderName));
            _playbackService.SetThemeMusicProvider(() =>
            {
                var picked = PlayniteThemeHelper.FindActiveThemePick((_settingsService?.Current ?? _settings)?.ThemeMusicOverrides);
                if (picked != null) return themeMusicCopy.Refresh(picked);
                var packAudio = PlayniteThemeHelper.FindActiveThemePackAudioFile();
                return packAudio != null
                    ? themeMusicCopy.Refresh(packAudio)
                    : PlayniteThemeHelper.FindActiveThemeUpsAudioFile();
            });
            _playbackService.OnRadioUpNextChanged += OnRadioUpNextChanged;
            _playbackService.SetFilterActiveProvider(() => IsAnyFilterActive());
            _playbackService.SetUserWarningHandler(_warnings.Show);
            _playbackService.SetWindowStateVerifier(() => ResyncWindowStatePauseSources(bidirectional: true));
            _playbackService.SetRadioSongPoolProvider(GetRadioSongPool);

            // Background song analysis: the playing song and radio's next, into the visualizer's own files, for the
            // phrase-aligned crossfade, tempo matching and rumble (SongAnalysisQueue)
            Audio.SongAnalysisCache.OtherMusicFolder = VisualAnalysisFolder;
            _songAnalysis = new Audio.SongAnalysisQueue(Controls.MusicVisualControl.RendererPath, VisualAnalysisFolder, _fileLogger);
            _playbackService.OnSongChanged += path => WantSongAnalysis(path);
            _playbackService.OnRadioUpNextChanged += paths => WantSongAnalysis();
            var gamesForIndex = _gamesPath;
            System.Threading.Tasks.Task.Run(() => Audio.SongTempoIndex.Build(gamesForIndex));   // tempo/key of songs already analysed
            _playbackService.OnNeedsPlayerSwitch += HandlePlayerSwitchForFormat;

            // Central audio-device registry + sleep coordinator. Construct early so
            // the jingle factory delegate can register its transient player via the registry.
            // SleepCoordinator.Start() is deferred until after CheckInitialWindowStateEarly.
            _audioDeviceRegistry = new Services.AudioDeviceRegistry(_fileLogger);
            // Route SDL2's device open/close diagnostics into UniPlaySong.log with the rest of the
            // sleep triggers, rather than Playnite's extensions.log.
            Services.SDL2MusicPlayer.SetSleepLogger(_fileLogger);
            _sleepCoordinator = new Services.SleepCoordinator(
                _audioDeviceRegistry,
                // Audible if UPS game music is playing OR effected Spotify output is running — the
                // latter plays through the persistent device while UPS's own player is idle (radio
                // mode), so without this the idle timer would tear the device out from under it.
                isAudible: () => (_playbackService?.IsPlaying == true && _playbackService?.IsPaused != true)
                                 || _spotifyEffectsHost?.IsEffecting == true,
                getIdleMinutes: () => _settings?.IdleAudioDeviceTeardownMinutes ?? 5,
                _fileLogger,
                // Hold the audio device open while any game is running — never tear it down mid-game
                // (a running game keeps Windows awake anyway, and teardown breaks clean resume on exit).
                isGameRunning: () => _api?.Database?.Games?.Any(g => g.IsRunning) ?? false);
            // Register the main player (it's an IAudioDeviceHolder via IMusicPlayer).
            if (_currentMusicPlayer is Services.IAudioDeviceHolder mainHolder)
                _audioDeviceRegistry.Register(mainHolder);

            // JingleService owns the jingle playback pipeline. Factory delegate encapsulates
            // the _isUsingLiveEffectsPlayer save/restore dance so the service stays ignorant
            // of Live Effects state ownership (that flag is about the MAIN player).
            _jingleService = new Services.JingleService(
                _playbackService,
                () =>
                {
                    bool savedFlag = _isUsingLiveEffectsPlayer;
                    bool useLiveEffects = _isUsingLiveEffectsPlayer
                        && (_settings?.ApplyLiveEffectsToJingles ?? true);
                    IMusicPlayer player;
                    if (useLiveEffects)
                        player = CreateMusicPlayer();
                    else
                        player = new Services.SDL2MusicPlayer(_errorHandler);
                    _isUsingLiveEffectsPlayer = savedFlag;
                    if (player is Services.IAudioDeviceHolder jh) _audioDeviceRegistry?.Register(jh);
                    return player;
                },
                _errorHandler,
                _fileLogger,
                _audioDeviceRegistry, // unregister on jingle-player dispose
                // Lightweight factory for EXTERNAL notification sounds (achievement/URI): always a plain SDL2 player, never the
                // NAudio Live-Effects pipeline. SDL2's device is opened once (shared init), so these fire near-instantly
                // instead of paying the ~130ms NAudio persistent-layer setup that Live-Effects jingles incur.
                //
                // Device model: SDL2's audio device is PROCESS-WIDE — one shared device
                // (static Mix_OpenAudio/Mix_CloseAudio), not one per player. This player is its own
                // C# object with its own music handle, but it RIDES that shared device. Disposing it frees its music
                // (Mix_FreeMusic); the shared device closes only when no instance still holds a Mix handle
                // (SDL2MusicPlayer.CloseSharedDeviceIfUnused), so it can't kill the main player's audio.
                // We still Register it so the idle/lock/suspend release SEES its open device via IsAnyDeviceOpen. Net: an
                // achievement sound that opened the device is torn down after IdleAudioDeviceTeardownMinutes (Experimental)
                // just like any other playback, and it never blocks Windows sleep.
                () =>
                {
                    var player = new Services.SDL2MusicPlayer(_errorHandler);
                    if (player is Services.IAudioDeviceHolder xh) _audioDeviceRegistry?.Register(xh);
                    return player;
                },
                // Predicate: do jingles currently want the NAudio (Live-Effects) backend? Must mirror
                // the useLiveEffects computation in the jingle factory above so JingleService reuses
                // the persistent player across fires and only rebuilds when the backend truly changes.
                () => _isUsingLiveEffectsPlayer && (_settings?.ApplyLiveEffectsToJingles ?? true));

            if (_settings != null)
            {
                _playbackService.SetVolume(_settings.MusicVolume / Constants.VolumeDivisor);
            }

            // Check initial window state EARLY - before any music can start playing
            // This ensures pause sources are set before OnGameSelected triggers
            CheckInitialWindowStateEarly();

            _sleepCoordinator.Start(); // start idle timer after initial state is known

            // Initialize coordinator - centralizes all music playback logic and state management
            _coordinator = new MusicPlaybackCoordinator(
                _playbackService,
                _settingsService,
                Logger,
                _fileLogger,
                () => IsFullscreen,
                () => IsDesktop,
                // Selected-game resolver with fallback. SelectedGames is empty when the user is on Aniki's Welcome Hub, on the
                // home view between filter changes, or any other "no game card focused" state. Without the fallback, recovery
                // handlers (HandleThemeOverlayChange, HandleLoginDismiss, HandleViewChange, HandleVideoStateChange) silently
                // bail when the overlay/video clears, leaving the user in silence until they manually focus a game.
                // _playbackService.CurrentGame is the most-recent game music was playing for, so it's a sensible substitute.
                () => SelectedGames?.FirstOrDefault() ?? _playbackService?.CurrentGame
            );
            _fileLogger?.Debug("MusicPlaybackCoordinator initialized");

            // Spotify control (Tier 1, SMTC). Observes the playback service's audible state
            // and conducts the Spotify desktop app. Fail-safe: if SMTC/Spotify is unavailable
            // the client reports not-available and the service stays inert (UPS plays its own music).
            _spotifyClient = new Services.Spotify.SpotifySmtcClient(_fileLogger);
            _spotifyControlService = new Services.Spotify.SpotifyControlService(
                _playbackService,
                _spotifyClient,
                () => _settings,
                _fileLogger,
                () => _appStarted,
                () => IsFullscreen);
            _spotifyControlService.Recompute(); // establish initial SpotifyActive state (non-blocking — all SMTC posts to the worker)

            // Spotify live-effects host: owns THE SAFETY INVARIANT (Spotify muted iff we produce effected output). Feeds
            // the coordinator real collaborators (loopback capture -> SpotifyCaptureSampleProvider -> the NAudio player's
            // external-source chain) plus the viz-only silent pump + capture-death watchdog. Re-evaluated on Spotify state
            // changes (NowPlayingChanged), on the three relevant settings, and once at startup.
            _spotifyEffectsHost = new Services.Spotify.SpotifyLiveEffectsHost(
                () => _settings,
                () => _spotifyControlService?.IsSpotifyActive ?? false,
                () => _currentMusicPlayer,
                _fileLogger,
                () => IsDesktop,
                // Evaluate runs on UI/SMTC-worker/watchdog threads — marshal the notification.
                () => Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                    _api.Notifications.Add(new NotificationMessage(
                        "UniPlaySong_SpotifyFxOsUnsupported",
                        "UniPlaySong: \"Apply Live Effects to Spotify\" (and Calm Down on Spotify) needs per-app audio capture, which requires Windows 10 version 2004 (build 19041) or newer. This PC's Windows version doesn't support it — Spotify will play normally, without effects.",
                        NotificationType.Error)))));
            _spotifyControlService.NowPlayingChanged += OnSpotifyStateChangedForEffects;

            // NowPlayingPublisher: exposes live now-playing data on UniPlaySongSettings for theme
            // binding via {PluginSettings}. Runs in BOTH Desktop and Fullscreen (theme exposure is
            // the point). Uses its own SongMetadataService (the metadata cache is static/shared).
            var nowPlayingArtDir = Constants.ExtensionDataPath(_api.Paths.ConfigurationPath);
            var nowPlayingArtWriter = new Services.NowPlayingArtWriter(nowPlayingArtDir, _fileLogger);
            // Clears the art files earlier versions could not delete (tens of thousands on some machines),
            // then anything stale in the art folder. A low-priority background thread: it must never hold
            // up startup or the first publish.
            new System.Threading.Thread(() =>
            {
                try
                {
                    nowPlayingArtWriter.SweepLegacy();
                    nowPlayingArtWriter.Sweep();
                }
                catch (Exception ex)
                {
                    _fileLogger?.Debug($"[NowPlaying] Startup sweep failed: {ex.Message}");
                }
            })
            { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "UPS art sweep" }.Start();
            Services.RecentTracks.Spotify.Load(basePath, _fileLogger);
            Services.RecentTracks.Games.Load(basePath, _fileLogger);
            var recentArt = new Services.RecentTrackArtCache(basePath, _fileLogger);
            LoadRecentTrackArt(recentArt);
            _publisherMetadata = new Services.SongMetadataService(_playbackService, _fileLogger, () => _settings);
            _nowPlayingPublisher = new Services.NowPlayingPublisher(
                _publisherMetadata,
                _spotifyControlService,
                _spotifyClient,
                nowPlayingArtWriter,
                () => _settings,
                _fileLogger,
                ResolveGameCoverPathForTrack, // cover fallback: track's owning game, else selected game
                getGameName: path => (ResolveOwningGameFromPath(path) ?? _playbackService?.CurrentGame)?.Name,
                recentArt: recentArt);
            _nowPlayingPublisher.Refresh(); // publish initial state

            // ActiveMediaService: resolves the single audible active source (UPS or Spotify)
            // and routes transport commands. Shared ActiveMediaViewModel is handed to every
            // theme media element so they all reflect the same state.
            _activeMediaService = new Services.ActiveMedia.ActiveMediaService(
                _playbackService,
                _spotifyControlService,
                _spotifyClient,
                _fileLogger,
                () => _playbackService);

            _activeMediaViewModel = new Controls.ActiveMediaViewModel(_settingsService, _activeMediaService);
            _activeMediaViewModel.Attach();
            Controls.TimelineSeek.Register(_activeMediaViewModel, _activeMediaService, _api, _fileLogger); // themes' UPS-bound progress bars become seekable
            // UPS_MusicVisualStrip also where Playnite doesn't build the template - another add-on's window, such as
            // AnikiHelper's music player: an empty one is filled at its first layout. Playnite fills its own views first.
            // SizeChanged, not Loaded: WPF only broadcasts Loaded into subtrees where something listens to it, so a class
            // handler on Loaded never saw AnikiHelper's placeholder; every element raises SizeChanged when first laid out.
            if (!_stripHandlerRegistered)
            {
                _stripHandlerRegistered = true;
                EventManager.RegisterClassHandler(typeof(ContentControl), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, e) =>
                {
                    if (!(s is ContentControl cc) || cc.Content != null || cc.Name != "UPS_MusicVisualStrip") return;
                    _fileLogger?.Debug($"[Visualizer] Strip placeholder filled, in a {Window.GetWindow(cc)?.GetType().Name ?? "(no window)"}");
                    cc.Content = CreateMusicVisualStrip();
                }));
            }

            // ExternalControlService: routes playnite://uniplaysong/{command} URIs. Constructed
            // after _activeMediaService so source-aware transport commands (next/previous/
            // playpausetoggle/togglemute) can route through it; UPS-specific commands
            // (play/pause/stop/restart/volume) still go straight to _playbackService.
            _externalControlService = new Services.ExternalControlService(
                _playbackService, _activeMediaService, _api, _jingleService, () => _settings,
                () => _spotifyControlService, SetThemeMusicOverride,
                path => _playbackService?.PlayFile(path, SelectedGames?.FirstOrDefault() ?? _playbackService.CurrentGame) == true);

            // 1s position poll — runs ONLY while there is active media and it is playing.
            _activeMediaPollTimer = new System.Windows.Threading.DispatcherTimer(
                System.Windows.Threading.DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _activeMediaPollTimer.Tick += (s, e) =>
            {
                var snap = _activeMediaService.GetSnapshot();
                if (snap.HasActiveMedia && snap.IsPlaying) _activeMediaService.Poll();
                else _activeMediaPollTimer.Stop();   // idle/paused — stop churning
            };
            _activeMediaService.Changed += () =>
            {
                var snap = _activeMediaService.GetSnapshot();
                if (snap.HasActiveMedia && snap.IsPlaying)
                {
                    if (!_activeMediaPollTimer.IsEnabled) _activeMediaPollTimer.Start();
                }
                else if (_activeMediaPollTimer.IsEnabled)
                {
                    _activeMediaPollTimer.Stop();
                }
            };

            // Mid-init suppression — ~150ms into InitializeServices
            if (IsFullscreen)
            {
                try { SuppressNativeMusic(); } catch { }
            }

            // Initialize search cache service
            var extensionDataPath = Constants.ExtensionDataPath(_api.Paths.ConfigurationPath);
            _cacheService = new SearchCacheService(
                extensionDataPath,
                enabled: _settings?.EnableSearchCache ?? true,
                cacheDurationDays: _settings?.SearchCacheDurationDays ?? 7);
            _fileLogger?.Debug("SearchCacheService initialized");

            // Initialize dynamic color cache for spectrum visualizer
            _dynamicColorCache = new DynamicColorCache(extensionDataPath);

            // Initialize search hints service (allows user overrides for problematic game searches)
            var pluginInstallPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            _hintsService = new SearchHintsService(pluginInstallPath, extensionDataPath);
            if (_settings?.UseCustomHintsDatabase == true && !string.IsNullOrWhiteSpace(_settings?.CustomHintsDatabasePath))
            {
                _hintsService.SetCustomHintsPath(_settings.CustomHintsDatabasePath);
            }
            _fileLogger?.Debug($"SearchHintsService initialized (bundled: {_hintsService.GetBundledHintsFilePath()}, user: {_hintsService.GetUserHintsFilePath()})");

            _downloadManager = new DownloadManager(
                _httpClient, _htmlWeb, tempPath,
                _settings?.YtDlpPath, _settings?.FFmpegPath, _errorHandler, _cacheService, _hintsService, _settings,
                new Downloaders.BrowserPageLoader(_api.WebViews, Downloaders.KHInsiderDownloader.BrowserUserAgent));

            _downloadDialogService = new DownloadDialogService(
                _api, _downloadManager, _playbackService, _fileService, _settingsService, _errorHandler);

            // Initialize normalization service with playback service and base path for backups
            _normalizationService = new Services.AudioNormalizationService(_errorHandler, _playbackService, basePath);
            _fileLogger?.Debug("AudioNormalizationService initialized");

            // Wire up normalization service to download dialog service for auto-normalize feature
            _downloadDialogService.SetNormalizationService(_normalizationService);

            // Initialize trim service with playback service and base path for backups
            _trimService = new Services.AudioTrimService(_errorHandler, _playbackService, basePath);
            _fileLogger?.Debug("AudioTrimService initialized");

            // Initialize waveform trim service for precise trimming
            _waveformTrimService = new Services.WaveformTrimService(_errorHandler, _playbackService, basePath);
            _fileLogger?.Debug("WaveformTrimService initialized");

            // Initialize migration service for PlayniteSound <-> UniPlaySong migration
            _migrationService = new Services.MigrationService(_api, _errorHandler);
            _fileLogger?.Debug("MigrationService initialized");

            // Initialize audio repair service for fixing problematic audio files
            _repairService = new Services.AudioRepairService(_errorHandler, _playbackService, basePath);
            _fileLogger?.Debug("AudioRepairService initialized");

            // Initialize game music tag service for tagging games by music status
            _tagService = new Services.GameMusicTagService(_api, _fileService);
            _fileLogger?.Debug("GameMusicTagService initialized");

            _autoDownload = new Services.AutoDownloadService(
                _api, _fileLogger, _settingsService, _downloadManager, _fileService, _normalizationService, _tagService,
                PlayDownloadCompleteSound, SavePluginSettings);

            // Retag a game whenever its music changes, from any download, add or delete path.
            // Gated like the library-update scan, so "off" stops tagging entirely.
            _fileService.GameMusicChanged += game =>
            {
                if (_settingsService?.Current?.AutoTagOnLibraryUpdate == true)
                    _tagService.UpdateGameMusicTag(game);
            };

            // Wire up search cache service to download dialog service for Auto-Add Songs on skipped games
            _downloadDialogService.SetSearchCacheService(_cacheService);

            // Initialize amplify service for audio volume adjustments
            _amplifyService = new Services.AudioAmplifyService(_errorHandler, _playbackService, basePath);
            _fileLogger?.Debug("AudioAmplifyService initialized");

            // Desktop-only: TopPanel media controls (play/pause, skip, spectrum visualizer, now playing)
            // Skip in fullscreen — no top panel exists, and this creates WPF elements + NAudio subscriptions
            if (IsDesktop)
            {
                _topPanelMediaControl = new TopPanelMediaControlViewModel(
                    () => _playbackService,
                    () => _settings,
                    () => SelectedGames?.FirstOrDefault(),
                    msg => _fileLogger?.Debug(msg),
                    (ex, context) => _errorHandler?.HandleError(ex, context, showUserMessage: false),
                    () => _spotifyControlService,
                    mutate => UpdateSettingsFromMenu(mutate, "DesktopTopPanel")
                );
                _topPanelMediaControl.OpenSpotifyForPlay = OpenSpotifyForPlay;
                _topPanelMediaControl.AttachCard(new DeskMediaControl.NowPlayingCardHost
                {
                    Song = () => (_settings?.NowPlayingTitle, _settings?.NowPlayingArtist, NowPlayingCardArt()),
                    Game = NowPlayingCardGameName,
                    Rediscover = () => RediscoverLine(_playbackService?.IsInRadioMode == true ? ResolveOwningGameFromPath(_playbackService.CurrentSongPath) : null),
                    Snapshot = () => _activeMediaService?.GetSnapshot(),
                    CalmDownOn = () => _settings?.CalmDownModeEnabled == true,
                    Tracks = BuildNowPlayingCardTracks,
                    PlayPause = OnMediaKeyPlayPause,
                    Next = OnMediaKeyNext,
                    Previous = () => _activeMediaService?.Previous(),
                    ToggleCalmDown = () => UpdateSettingsFromMenu(s => s.CalmDownModeEnabled = !s.CalmDownModeEnabled, "NowPlayingCard"),
                    EqualizerOn = () => _settings?.EqualizerEnabled == true,
                    LiveEffectsOn = () => _settings?.LiveEffectsEnabled == true,
                    CardShowsArt = () => _settings?.ShowNowPlayingCardArt == true,
                    ToggleEqualizer = () => UpdateSettingsFromMenu(s => s.EqualizerEnabled = !s.EqualizerEnabled, "NowPlayingCard"),
                    ToggleLiveEffects = () => UpdateSettingsFromMenu(s => s.LiveEffectsEnabled = !s.LiveEffectsEnabled, "NowPlayingCard"),
                    // The same two settings Aniki ReMake's music player binds, so the card and a theme stay in step
                    RadioOn = () => _settings?.RadioModeEnabled == true,
                    SpotifySourceOn = () => _settings?.SpotifyRadioMode == true,   // lit only while Spotify is what Radio plays
                    ToggleRadio = () => UpdateSettingsFromMenu(s => s.RadioModeEnabled = !s.RadioModeEnabled, "NowPlayingCard"),
                    // One click = play Spotify: with Radio off it turns Radio on with Spotify (the source alone would only be
                    // stored for later); while Spotify plays as the radio it switches back to the user's music, Radio kept on
                    ToggleSpotifySource = () => UpdateSettingsFromMenu(s =>
                    {
                        if (s.SpotifyRadioMode) s.SwitchRadioMode = false;
                        else { s.RadioModeEnabled = true; s.SwitchRadioMode = true; }
                    }, "NowPlayingCard"),
                    SpotifyAppRunning = Common.SpotifyLauncher.IsSpotifyRunning,
                    SpotifyAutoOpens = () => _settings?.AutoLaunchSpotifyOnStartup == true,
                    PlayTrack = PlayNowPlayingCardTrack,
                    SetPrimarySong = path => { var g = _playbackService?.CurrentGame; if (g != null) _fileService?.SetPrimarySong(g, path); },
                    ClearPrimarySong = () => { var g = _playbackService?.CurrentGame; if (g != null) _fileService?.ClearPrimarySong(g); },
                    RecycleSong = RecycleNowPlayingCardSong,
                    CanSeek = () => _activeMediaService?.CanSeek == true,
                    MusicVolume = () => _settings?.MusicVolume ?? 0,
                    CanSetVolume = () => !IsSpotifyTheActiveMediaSource(),
                    // Moving the level is asking to hear it: unmutes
                    PreviewVolume = v => { if (_playbackService == null) return; _playbackService.IsMuted = false; _playbackService.SetVolume(v / Constants.VolumeDivisor); },
                    // Spotify's read live, not from its 1 s cache: the card asks right after its own click
                    Muted = () => IsSpotifyTheActiveMediaSource() ? Common.SpotifyAudioSession.IsMuted() : _playbackService?.IsMuted == true,
                    ToggleMute = () => _activeMediaService?.ToggleMute(),
                    SaveVolume = v => UpdateSettingsFromMenu(s => s.MusicVolume = v, "NowPlayingCard"),
                    SeekTo = percent => _activeMediaService?.SeekTo(percent),
                    SongLength = path =>
                    {
                        using (var file = TagLib.File.Create(path)) return file.Properties?.Duration ?? TimeSpan.Zero;
                    },
                });
                _fileLogger?.Debug("TopPanelMediaControlViewModel initialized");

                // Dashboard playback service (independent NAudio player)
                _dashboardPlaybackService = new DashboardPlaybackService(
                    _settingsService,
                    _playbackService,
                    _fileLogger,
                    _audioDeviceRegistry
                );

                // Music Library sidebar panel
                _libraryViewModel = new MusicLibraryViewModel(
                    () => _playbackService,
                    () => _settings,
                    () => SelectedGames?.FirstOrDefault(),
                    _fileService,
                    () => _api,
                    _gamesPath,
                    _dashboardPlaybackService,
                    msg => _fileLogger?.Debug(msg),
                    // Through a lambda, not a captured reference: the dashboard outlives any single
                    // playback service, and reading the field live keeps it right across a rebuild.
                    () => _listeningStore
                );
                _fileLogger?.Debug("MusicLibraryViewModel initialized");
            }
        }

        // Resolves the currently-playing game's cover-art file path for the now-playing fallback (used when a
        // game-music track has no embedded album art). Cover, then background; returns null on any miss. The same
        // image-resolution pattern the dashboard uses. Fail-safe. Resolves the cover for a now-playing track. Prefers
        // the game that OWNS the track (parsed from its ...\Games\{GameId}\ path) so pool/radio songs show THEIR game's
        // cover, not the selected game's; also works when CurrentGame is null (radio never sets it). Falls back to the
        // selected/current game for non-game-owned files (custom folder, bundled presets).
        private string ResolveGameCoverPathForTrack(string songFilePath)
        {
            try
            {
                var game = ResolveOwningGameFromPath(songFilePath) ?? _playbackService?.CurrentGame;
                var imageId = game?.CoverImage ?? game?.BackgroundImage;
                if (string.IsNullOrEmpty(imageId))
                {
                    _fileLogger?.Debug($"[NowPlaying] cover resolver: game='{game?.Name ?? "<null>"}' has no CoverImage/BackgroundImage (track='{songFilePath}')");
                    return null;
                }
                var full = _api?.Database?.GetFullFilePath(imageId);
                if (string.IsNullOrEmpty(full) || !System.IO.File.Exists(full))
                    _fileLogger?.Debug($"[NowPlaying] cover resolver: game='{game?.Name}' imageId='{imageId}' -> path '{full}' missing on disk");
                return full;
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"ResolveGameCoverPathForTrack failed: {ex.Message}");
                return null;
            }
        }

        private static bool _stripHandlerRegistered;   // the class handler lives for the process: register it once

        // Song analyses of music outside the game folders, and the picture-colour store (palettes.json)
        private string VisualAnalysisFolder => Path.Combine(Path.GetDirectoryName(_gamesPath) ?? string.Empty, Constants.VisualAnalysisFolderName);

        private Controls.MusicVisualControl CreateMusicVisualStrip() =>
            new Controls.MusicVisualControl(_settingsService, _fileLogger, VisualAnalysisFolder, strip: true);

        // Extracts the owning game from a UPS music path (...\UniPlaySong\Games\{GameId}\track.mp3).
        // Returns null for non-game-owned paths (custom folder, default music, Spotify/no path).
        // The cards' "From X · not played in 2 years" line: only with "Favour games you haven't played in a while" on, and
        // only for a game that is favoured; null otherwise
        private string RediscoverLine(Game game)
        {
            if (game == null || _settings?.RadioRediscoverGames != true || !Services.RadioRediscover.IsFavoured(game.LastActivity, DateTime.Now))
                return null;
            return Services.RadioRediscover.Line(game.Name, game.LastActivity, DateTime.Now);
        }

        // playing: the song that just started, when the caller knows it; else the current one
        private void WantSongAnalysis(string playing = null)
        {
            var upNext = _playbackService?.RadioUpNext;
            _songAnalysis?.Want(playing ?? _playbackService?.CurrentSongPath, upNext?.ToList());   // a copy: the queue changes under us
        }

        private Game ResolveOwningGameFromPath(string songFilePath)
        {
            if (string.IsNullOrWhiteSpace(songFilePath)) return null;
            try
            {
                var parts = songFilePath.Split(
                    new[] { System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar });
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    if (string.Equals(parts[i], Constants.GamesFolderName, StringComparison.OrdinalIgnoreCase)
                        && Guid.TryParse(parts[i + 1], out var gameId))
                    {
                        return _api?.Database?.Games?.Get(gameId);
                    }
                }
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"[NowPlaying] owning-game parse failed for '{songFilePath}': {ex.Message}");
            }
            return null;
        }

        private void InitializeMenuHandlers()
        {
            _gameMenuHandler = new GameMenuHandler(
                _api, Logger, _downloadManager, _fileService,
                _playbackService, _downloadDialogService, _errorHandler,
                _repairService, () => _settings);
            _mainMenuHandler = new MainMenuHandler(_api, Id);
            _controllerDialogHandler = new Handlers.ControllerDialogHandler(
                _api, _fileService, _playbackService, _downloadDialogService, _downloadManager);
            // Self-contained module under Features/MusicInfoCard/. Only this
            // constructor + the GetGameMenuItems wire-up reference it from
            // the plugin core. See src/Features/MusicInfoCard/ for the rest.
            _musicInfoCardHandler = new Features.MusicInfoCard.MusicInfoCardHandler(
                _api, _fileService, IsFullscreen, _playbackService, BuildMusicInfoCardPlayerHost());
            Features.MusicInfoCard.MusicInfoCardMenuEntries.Attach(
                _api, game => _fileService.HasMusic(game), game => _musicInfoCardHandler.Show(game), IsFullscreen,
                () => _settings, PlayNextInRadioQueue);
            _normalizationDialogHandler = new Handlers.NormalizationDialogHandler(
                _api, _normalizationService, _playbackService, _fileService, () => _settings);
            var conversionService = new Services.AudioConversionService(_fileLogger);
            _conversionDialogHandler = new Handlers.ConversionDialogHandler(
                _api, conversionService, _playbackService, _fileService, () => _settings);
            _trimDialogHandler = new Handlers.TrimDialogHandler(
                _api, _trimService, _playbackService, _fileService, () => _settings);
            _waveformTrimDialogHandler = new Handlers.WaveformTrimDialogHandler(
                _api, () => _settings, _fileService, _playbackService, _waveformTrimService);

            // Initialize amplify dialog handler (service initialized in InitializeServices)
            _amplifyDialogHandler = new Handlers.AmplifyDialogHandler(
                _api, () => _settings, _fileService, _playbackService, _amplifyService);
            _nsfTrackManagerHandler = new Handlers.NsfTrackManagerHandler(
                _api, _fileService, _playbackService);
            _hesSplitHandler = new Handlers.HesSplitHandler(
                _api, _fileService, _playbackService);
            _gameMenuBuilder = new Menus.GameMenuBuilder(
                _fileLogger, _fileService, _gameMenuHandler, _controllerDialogHandler, _musicInfoCardHandler,
                _normalizationDialogHandler, _trimDialogHandler, _waveformTrimDialogHandler, _amplifyDialogHandler,
                _nsfTrackManagerHandler, _hesSplitHandler, () => IsFullscreen, GetSpotifyMenuActions, () => _settings,
                PlayNextInRadioQueue, KeepRadioPlayingInGames);
        }

        // "Play Next in Radio Queue", from the UniPlaySong submenu and from Playnite's own game menu
        private void PlayNextInRadioQueue(Game game)
        {
            if (_playbackService.PlayNextInRadio(game))
                DialogHelper.ShowSuccessToast(_api, $"{game.Name} plays next.", "Radio Mode");
        }

        // "Keep Radio Playing in This Game" / "Pause Radio in This Game" from the game menu
        private void KeepRadioPlayingInGames(List<Game> games, bool keep)
        {
            var ids = games.Select(g => g.Id).ToList();
            UpdateSettingsFromMenu(s => s.RadioPlayThroughGameIds =
                (keep ? s.RadioPlayThroughGameIds.Union(ids) : s.RadioPlayThroughGameIds.Except(ids)).ToList(), "GameMenu");

            var name = games.Count == 1 ? games[0].Name : $"{games.Count} games";
            DialogHelper.ShowSuccessToast(_api, keep ? $"Radio keeps playing in {name}." : $"Radio pauses in {name}.", "Radio Mode");
        }

        // Radio's Up Next for themes (RadioUpNext / UPS_RadioUpNext). Titles, games and covers are read off the UI thread;
        // only the newest change is applied.
        private int _upNextGeneration;

        private void OnRadioUpNextChanged(IReadOnlyList<string> paths)
        {
            var snapshot = paths.ToList();
            int generation = Interlocked.Increment(ref _upNextGeneration);
            Task.Run(() =>
            {
                try
                {
                    var rows = snapshot.Select(DescribeUpNext).ToList();
                    Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                    {
                        if (generation == Volatile.Read(ref _upNextGeneration)) Services.RecentTracks.RadioUpNext.Replace(rows);
                    }));
                }
                catch (Exception ex)
                {
                    _fileLogger?.Debug($"[RadioUpNext] not published: {ex.Message}");
                }
            });
        }

        private Services.RecentTrack DescribeUpNext(string path)
        {
            var info = _publisherMetadata?.ReadMetadata(path);
            var game = ResolveOwningGameFromPath(path);
            var title = string.IsNullOrEmpty(info?.Title) ? Path.GetFileNameWithoutExtension(path) : info.Title;
            var artist = string.IsNullOrEmpty(info?.Artist) ? game?.Name : info.Artist;
            var art = string.IsNullOrEmpty(game?.CoverImage) ? null
                : Services.RecentTracks.Thumb(_api.Database.GetFullFilePath(game.CoverImage));
            return new Services.RecentTrack(title, artist, game?.Name, default(DateTime), path, art);
        }

        // NAudioMusicPlayer when a feature needs it (NeedsNAudio), otherwise SDL2MusicPlayer, falling back to the WPF
        // MediaPlayer.
        private IMusicPlayer CreateMusicPlayer()
        {
            if (NeedsNAudio(_settings))
            {
                try
                {
                    var player = new NAudioMusicPlayer(_settingsService, _fileLogger);
                    // NAudioMusicPlayer initialized (Live Effects enabled)
                    _isUsingLiveEffectsPlayer = true;
                    return player;
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"Failed to initialize NAudioMusicPlayer, falling back to standard player: {ex.Message}");
                    _isUsingLiveEffectsPlayer = false;
                    // Fall through to standard player creation
                }
            }

            // Standard player: SDL2 with WPF fallback
            _isUsingLiveEffectsPlayer = false;
            try
            {
                var player = new SDL2MusicPlayer(_errorHandler, _settingsService, enableIdleTeardown: true);
                // SDL2MusicPlayer initialized
                return player;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"Failed to initialize SDL2MusicPlayer, falling back to WPF MediaPlayer: {ex.Message}");
                return new MusicPlayer(_errorHandler);
            }
        }

        // True when a feature needs the NAudio pipeline: SDL2 has no post-mixer hook for effects, Calm Down, the EQ,
        // the spectrum/peak taps or true crossfade, and can't play the GME retro formats. CalmDownOnIdle counts
        // because the processor has to exist before idle engages - swapping then would restart the song mid-idle.
        // Calm Down latches for the session: a theme's Night Mode toggles it back and forth, and each swap back to SDL2
        // restarted the song while the seek bar kept its place (owner, 2026-12-03; the P11 port is NAudio-only).
        private bool NeedsNAudio(UniPlaySongSettings s)
        {
            if (s != null && (s.CalmDownModeEnabled || s.CalmDownOnIdle)) _calmDownUsedThisSession = true;
            return _needsNAudioForFormat || _calmDownUsedThisSession
                || (s != null && (s.LiveEffectsEnabled || s.ShowSpectrumVisualizer
                                  || s.ShowPeakMeter || s.EnableTrueCrossfade || s.EqualizerEnabled
                                  || (s.VisualizerBeatRumble && IsFullscreen)));   // rumble hears the music through NAudio's output
        }

        // Swaps the audio backend under the playback service, which lives for the whole session: everything that
        // holds it (coordinator, jingles, Spotify, media controls, dashboard, menus) keeps working, and its pause
        // sources, radio state, volume and the loaded song carry over. The old player is disposed only after
        // ReplacePlayer has read the song's position off it.
        private void SwapPlayer(Action afterSwap = null)
        {
            var oldPlayer = _currentMusicPlayer;
            _currentMusicPlayer = CreateMusicPlayer();
            _playbackService.ReplacePlayer(_currentMusicPlayer);

            if (oldPlayer is Services.IAudioDeviceHolder oldHolder)
                _audioDeviceRegistry?.Unregister(oldHolder); // or the registry keeps a dead holder
            if (oldPlayer is IDisposable disposable)
                disposable.Dispose();
            if (_currentMusicPlayer is Services.IAudioDeviceHolder newHolder)
                _audioDeviceRegistry?.Register(newHolder); // the live player must be releasable

            _fileLogger?.Debug($"Music player swapped (using: {(_isUsingLiveEffectsPlayer ? "NAudioMusicPlayer" : "SDL2/WPF")})");
            afterSwap?.Invoke();
        }

        // Rebuilds the player when a setting changes which backend it needs; the playing song carries on.
        private void RecreateMusicPlayerForLiveEffects()
        {
            try
            {
                SwapPlayer();
            }
            catch (Exception ex)
            {
                _errorHandler?.HandleError(ex, "recreating music player for live effects", showUserMessage: false);
            }
        }

        // Rebuilds the player as NAudio when a GME file is encountered on SDL2, then plays that file.
        private void HandlePlayerSwitchForFormat(string filePath)
        {
            try
            {
                _fileLogger?.Debug($"Switching to NAudio for GME file: {Path.GetFileName(filePath)}");
                _needsNAudioForFormat = true;

                // Tear down the effects host first so an external source and the Spotify mute don't outlive the old
                // backend (Shutdown is idempotent and cheap); re-evaluated against the new backend below.
                _spotifyEffectsHost?.Shutdown();
                _playbackService?.Stop(); // the chiptune is loaded fresh below, not carried over

                SwapPlayer(() =>
                {
                    _playbackService.LoadAndPlayFile(filePath);
                    EvaluateSpotifyEffectsAsync();
                });
            }
            catch (Exception ex)
            {
                _errorHandler?.HandleError(ex, "switching player for GME format", showUserMessage: false);
            }
        }

        private void SubscribeToMainModel()
        {
            try
            {
                var mainModel = GetMainModel();
                if (mainModel is INotifyPropertyChanged observable)
                {
                    observable.PropertyChanged += OnMainModelChanged;
                }
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"Could not subscribe to main model: {ex.Message}", ex);
            }
        }

        private void AttachLoginInputHandler()
        {
            try
            {
                if (Application.Current?.MainWindow != null)
                {
                    Application.Current.MainWindow.PreviewKeyDown += OnLoginDismissKeyPress;
                    _fileLogger?.Debug("Login input handler attached");
                    
                    // SDK controller events handle login bypass via OnControllerButtonStateChanged
                    _controllerEventRouter?.ArmLoginBypass();
                    _fileLogger?.Debug("Starting Xbox controller login monitoring");
                }
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"Failed to attach input handler: {ex.Message}", ex);
            }
        }

        // Returns true if any filter criteria is currently active in Playnite's game list.
        // Uses GetCurrentFilterSettings() since GetActiveFilterPreset() only tracks programmatically-applied presets.
        private bool IsAnyFilterActive()
        {
            try
            {
                // Built-in quick-filter presets (Recently Played, Most Played, etc.) are applied
                // programmatically by Playnite, so GetActiveFilterPreset() returns a non-empty GUID
                if (_api.MainView.GetActiveFilterPreset() != System.Guid.Empty)
                {
                    _fileLogger?.Debug("FilterMode: IsAnyFilterActive=True (named preset active)");
                    return true;
                }

                // User-applied custom criteria filters (platform, genre, etc.)
                var f = _api.MainView.GetCurrentFilterSettings();
                if (f == null) return false;

                bool active =
                    f.IsInstalled || f.IsUnInstalled || f.Hidden || f.Favorite ||
                    !string.IsNullOrEmpty(f.Name) || !string.IsNullOrEmpty(f.Version) ||
                    (f.Genre?.Ids?.Count > 0) ||
                    (f.Platform?.Ids?.Count > 0) ||
                    (f.Publisher?.Ids?.Count > 0) ||
                    (f.Developer?.Ids?.Count > 0) ||
                    (f.Category?.Ids?.Count > 0) ||
                    (f.Tag?.Ids?.Count > 0) ||
                    (f.Series?.Ids?.Count > 0) ||
                    (f.Region?.Ids?.Count > 0) ||
                    (f.Source?.Ids?.Count > 0) ||
                    (f.AgeRating?.Ids?.Count > 0) ||
                    (f.Library?.Ids?.Count > 0) ||
                    (f.CompletionStatuses?.Ids?.Count > 0) ||
                    (f.Feature?.Ids?.Count > 0) ||
                    (f.ReleaseYear?.Values?.Count > 0) ||
                    (f.UserScore?.Values?.Count > 0) ||
                    (f.CriticScore?.Values?.Count > 0) ||
                    (f.CommunityScore?.Values?.Count > 0) ||
                    (f.LastActivity?.Values?.Count > 0) ||
                    (f.PlayTime?.Values?.Count > 0);

                _fileLogger?.Debug($"FilterMode: IsAnyFilterActive={active}");
                return active;
            }
            catch (Exception ex)
            {
                _fileLogger?.Warn($"FilterMode: IsAnyFilterActive threw: {ex.Message}");
                return true; // fail open
            }
        }

        private dynamic GetMainModel()
        {
            try
            {
                return _api.MainView
                    .GetType()
                    .GetField("mainModel", BindingFlags.NonPublic | BindingFlags.Instance)
                    ?.GetValue(_api.MainView);
            }
            catch
            {
                return null;
            }
        }

        // Returns the multiplier to pass to SetVolumeMultiplier, combining Playnite's BackgroundVolume slider with the
        // user's optional FullscreenVolumeBoostPercent. Clamped to [0.0, 1.0] so it can never exceed 100%. Boost of 0
        // (default) gives back the raw Playnite value.
        private double GetFullscreenVolumeMultiplier()
        {
            double boost = 1.0 + ((_settings?.FullscreenVolumeBoostPercent ?? 0) / 100.0);
            var multiplier = Math.Max(0.0, Math.Min(1.0, _playniteFullscreenVolume * boost));

            // UniPlaySong is deliberately synced to Playnite's fullscreen BackgroundVolume, and that
            // stays true at zero - the slider is obeyed at every value, including this one.
            //
            // Zero is worth a word to the user all the same. The slider governs PLAYNITE's background
            // music, which UniPlaySong suppresses and replaces by default, so zeroing it is the
            // obvious move for someone who wants UniPlaySong's music instead - and it takes
            // UniPlaySong down with it. Every track plays, at silence, with UniPlaySong's own Music
            // Volume still reading 50% and nothing in the interface connecting the two.
            //
            // So: honour the value, explain the consequence. A log line alone is no use to someone
            // who does not know there is a log.
            // Every scenario, Spotify radio included: a zero here is worth naming wherever it is
            // found. The message says what is silenced - UniPlaySong's own music - rather than
            // claiming the user can hear nothing at all, which is what keeps it true when some other
            // source is playing.
            if (multiplier <= 0.0 && _settings?.SuppressPlayniteBackgroundMusic == true && _settings?.EnableMusic == true)
            {
                WarnAboutZeroedPlayniteVolume();
            }

            return multiplier;
        }

        // Playnite's own Background Volume slider at 0 silences UniPlaySong outright. The value is
        // obeyed; this notice is how the user connects the two, since UniPlaySong's own Music Volume
        // still reads 50% and tracks still load and "play".
        //
        // Worth saying plainly in the message, because the zero is not a mistake - it is what the
        // community has always advised, and it was right before UniPlaySong existed. UniPlaySong
        // suppresses Playnite's built-in music itself, which is what that advice was for, so the
        // slider is free to sit above 0 and needs to.
        private void WarnAboutZeroedPlayniteVolume()
        {
            _warnings.Show("ups-playnite-volume-zero",
                "Playnite's Background Volume is set to 0. Audio may not be heard." + Environment.NewLine + Environment.NewLine +
                "Fix it in Playnite: Menu → Settings → Audio → Background Volume.");
        }

        // UniPlaySong's own Music Volume at 0 is the other half of the same complaint, and the one
        // setting that is genuinely UniPlaySong's to explain. It is a level AND a gate, and only the
        // gate half is invisible: ShouldPlayMusic (MusicPlaybackCoordinator) refuses at <= 0, so
        // nothing NEW starts, while a track already running keeps running - inaudibly. The interface
        // shows a playing track at a volume of zero and says nothing about the half that is blocked.
        private void WarnIfUpsVolumeIsZero()
        {
            if (_settings?.EnableMusic != true) return;

            if ((_settings?.MusicVolume ?? 0) > 0)
            {
                _warnings.Withdraw("ups-music-volume-zero");
                return;
            }

            _warnings.Show("ups-music-volume-zero",
                "UniPlaySong's Music Volume is set to 0. Audio may not be heard." + Environment.NewLine + Environment.NewLine +
                "Fix it in UniPlaySong Settings → Live Effects → Volume → Music Volume.");
        }

        // Takes the handle on Playnite's fullscreen settings and caches Background Volume (1.0 when unavailable).
        private void InitializeFullscreenSettings()
        {
            _fullscreenSettings.Initialize();
            _playniteFullscreenVolume = _fullscreenSettings.BackgroundVolume;
        }

        // Playnite's Background Volume changed: re-cache it and update the volume multiplier on the playback service.
        private void OnPlayniteBackgroundVolumeChanged()
        {
            double previous = _playniteFullscreenVolume;
            _playniteFullscreenVolume = _fullscreenSettings.BackgroundVolume;
            _fileLogger?.Debug($"OnFullscreenSettingsChanged: BackgroundVolume changed to {_playniteFullscreenVolume:F2}");

            if (_playniteFullscreenVolume > 0.0)
            {
                ClearZeroVolumeWarnings();
            }
            else if (previous > 0.0)
            {
                // PropertyChanged is raised from the setter, so the caller is still on the stack.
                // Whether anything sets this to 0 behind the user's back has been argued from the
                // outside and cannot be settled that way; one trace names whoever did it.
                _fileLogger?.Debug("BackgroundVolume was set to 0. Set by:" + Environment.NewLine + Environment.StackTrace);
            }

            _playbackService?.SetVolumeMultiplier(IsFullscreen ? GetFullscreenVolumeMultiplier() : 1.0);
        }

        // Withdraws the "your Background volume is 0" notices once it no longer is.
        //
        // Playnite keeps a notification in the panel until something removes it, so a stale one would
        // keep saying the volume is 0 after the user raised it. Un-latching as well, so a later
        // genuine zero is still announced.
        private void ClearZeroVolumeWarnings()
        {
            _warnings.Withdraw("ups-playnite-volume-zero");
        }

        // Pauses or resumes FFT spectrum processing globally. Audio passthrough is unaffected. Uses GlobalPaused so new
        // providers (created per song) auto-inherit the state. Fullscreen pauses it: the theme visualizer and spectrum
        // player take raw audio through VisualizerAudioFeed, so the FFT would be wasted CPU there.
        private void PauseFftProcessing(bool pause)
        {
            Audio.VisualizationDataProvider.GlobalPaused = pause;
            _fileLogger?.Debug($"FFT processing {(pause ? "paused" : "resumed")}");
        }

        // Necessary to kill Playnite's native fullscreen music. Multiple calls spread across
        // startup (see constructor + InitializeServices + OnApplicationStarted). No better pattern found.

        // Alternate approach (unused): inheritance walk + preemptive zero-set. Kept as fallback.
        // private void SuppressNativeMusic()
        // {
        //     if (!IsFullscreen) return;
        //     if (_settings?.SuppressPlayniteBackgroundMusic != true) return;
        //     try
        //     {
        //         var mainModel = GetMainModel();
        //         if (mainModel?.App == null) return;
        //         var appType = ((object)mainModel.App).GetType();
        //         while (appType != null && appType.Name != "FullscreenApplication")
        //             appType = appType.BaseType;
        //         if (appType == null) return;
        //         var backgroundMusicProperty = appType.GetProperty("BackgroundMusic",
        //             BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        //         if (backgroundMusicProperty == null) return;
        //         IntPtr currentMusic = (IntPtr)(backgroundMusicProperty.GetValue(null) ?? IntPtr.Zero);
        //         if (currentMusic != IntPtr.Zero)
        //         {
        //             SDL2MixerWrapper.Mix_HaltMusic();
        //             SDL2MixerWrapper.Mix_FreeMusic(currentMusic);
        //             backgroundMusicProperty.GetSetMethod(true)?.Invoke(null, new object[] { IntPtr.Zero });
        //         }
        //         else
        //         {
        //             backgroundMusicProperty.GetSetMethod(true)?.Invoke(null, new object[] { IntPtr.Zero });
        //         }
        //     }
        //     catch { try { SDL2MixerWrapper.Mix_HaltMusic(); } catch { } }
        // }

        // Primary suppression via official SDK API — no reflection, no SDL manipulation. IsMusicMuted is [JsonIgnore]
        // so it auto-resets on Playnite restart (no cleanup needed). Falls through to SuppressNativeMusic_PNS() as
        // belt-and-suspenders for race conditions where music loads after IsMusicMuted is set.
        private void SuppressNativeMusic()
        {
            if (_api.ApplicationInfo.Mode != ApplicationMode.Fullscreen
                || _settings?.SuppressPlayniteBackgroundMusic != true)
                return;

            _api.ApplicationSettings.Fullscreen.IsMusicMuted = true;
            SuppressNativeMusic_PNS();
        }

        // PNS-matching suppression — exact PlayniteSounds pattern.
        // Single GetProperty on runtime type (no inheritance walk, no BindingFlags, no preemptive zero-set).
        // Only acts when music is actually loaded (currentMusic != 0).
        private void SuppressNativeMusic_PNS()
        {
            if (_api.ApplicationInfo.Mode != ApplicationMode.Fullscreen
                || _settings?.SuppressPlayniteBackgroundMusic != true)
                return;

            var mainModel = GetMainModel();
            if (mainModel?.App == null)
                return;

            dynamic backgroundMusicProperty = ((object)mainModel.App)
                .GetType()
                .GetProperty("BackgroundMusic");

            if (backgroundMusicProperty == null)
                return;

            IntPtr currentMusic = (IntPtr)backgroundMusicProperty.GetValue(null);
            if (currentMusic != new IntPtr(0))
            {
                SDL2MixerWrapper.Mix_HaltMusic();
                SDL2MixerWrapper.Mix_FreeMusic(currentMusic);
                backgroundMusicProperty.GetSetMethod(true).Invoke(null, new[] { new IntPtr(0) as object });
            }
        }

        #endregion

        #region Audio Normalization

        // Normalize all music files in the library. Delegates to NormalizationDialogHandler.
        public void NormalizeAllMusicFiles()
        {
            _normalizationDialogHandler?.NormalizeAllMusicFiles();
        }

        public void FindSongsNotNormalized()
        {
            _normalizationDialogHandler?.FindSongsNotNormalized();
        }

        public void ConvertAllMusicFiles()
        {
            _conversionDialogHandler?.ConvertAllMusicFiles();
        }

        public string GetGameIndexPath()
        {
            return string.IsNullOrEmpty(_gamesPath) ? null : Path.Combine(_gamesPath, "_game-index.txt");
        }

        public int CreateMissingMusicFolders()
        {
            var games = PlayniteApi.Database.Games;
            int created = 0;
            var indexEntries = new List<(string Name, string Id)>();

            foreach (var game in games)
            {
                var dir = _fileService?.GetGameMusicDirectory(game);
                if (string.IsNullOrEmpty(dir))
                    continue;

                if (!Directory.Exists(dir))
                {
                    _fileService.EnsureGameMusicDirectory(game); // creates folder + breadcrumb
                    created++;
                }
                else
                {
                    _fileService.WriteBreadcrumb(game, dir); // retroactive for existing folders
                }

                indexEntries.Add((game.Name ?? "Unknown", game.Id.ToString()));
            }

            RegenerateGameIndex(indexEntries);
            return created;
        }

        private void RegenerateGameIndex(List<(string Name, string Id)> entries)
        {
            if (_fileService == null || string.IsNullOrEmpty(_gamesPath))
                return;

            var indexPath = Path.Combine(_gamesPath, "_game-index.txt");
            var sorted = entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

            var lines = new System.Text.StringBuilder();
            lines.AppendLine("UniPlaySong Game Index");
            lines.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd}");
            lines.AppendLine($"Games with music folders: {sorted.Count}");
            lines.AppendLine();
            lines.AppendLine("Game Name | Folder ID");
            lines.AppendLine(new string('-', 80));
            foreach (var (name, id) in sorted)
                lines.AppendLine($"{name} | {id}");

            File.WriteAllText(indexPath, lines.ToString());
        }

        // Normalize music files for a single game (for fullscreen menu). Delegates to
        // NormalizationDialogHandler.
        public void NormalizeSelectedGamesFullscreen(Game game)
        {
            _normalizationDialogHandler?.NormalizeSelectedGamesFullscreen(game);
        }

        // Normalize music files for selected games. Delegates to NormalizationDialogHandler.
        public void NormalizeSelectedGames(List<Game> games, bool showSimpleConfirmation = false)
        {
            _normalizationDialogHandler?.NormalizeSelectedGames(games, showSimpleConfirmation);
        }

        // Delete all files in the PreservedOriginals folder. Delegates to NormalizationDialogHandler.
        public void DeletePreservedOriginals()
        {
            _normalizationDialogHandler?.DeletePreservedOriginals();
        }

        // Restore original files from PreservedOriginals folder. Delegates to NormalizationDialogHandler.
        public void RestoreNormalizedFiles()
        {
            _normalizationDialogHandler?.RestoreNormalizedFiles();
        }

        // Normalize a single music file. Delegates to NormalizationDialogHandler.
        public void NormalizeSingleFile(Game game, string filePath)
        {
            _normalizationDialogHandler?.NormalizeSingleFile(game, filePath);
        }

        // Trim a single music file. Delegates to TrimDialogHandler.
        public void TrimSingleFile(Game game, string filePath)
        {
            _trimDialogHandler?.TrimSingleFile(game, filePath);
        }

        // Repair a single audio file. Delegates to GameMenuHandler.
        public void RepairSingleFile(Game game, string filePath)
        {
            // Use the existing repair logic from GameMenuHandler but for a specific file
            if (_gameMenuHandler == null)
            {
                PlayniteApi.Dialogs.ShowErrorMessage("Game menu handler not initialized.", "UniPlaySong");
                return;
            }

            // Validate FFmpeg availability
            if (_settings == null || string.IsNullOrWhiteSpace(_settings.FFmpegPath))
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "FFmpeg is required for audio repair. Please configure FFmpeg path in Settings → Editing tab.",
                    "UniPlaySong");
                return;
            }

            if (_repairService == null || !_repairService.ValidateFFmpegAvailable(_settings.FFmpegPath))
            {
                PlayniteApi.Dialogs.ShowMessage(
                    $"FFmpeg not found or not working at: {_settings.FFmpegPath}\n\nPlease verify the path in Settings → Audio Normalization.",
                    "UniPlaySong");
                return;
            }

            // Run repair with progress
            RepairSingleFileWithProgress(game, filePath, _settings.FFmpegPath);
        }

        // Repair a single audio file with progress dialog.
        private void RepairSingleFileWithProgress(Game game, string filePath, string ffmpegPath)
        {
            var fileName = System.IO.Path.GetFileName(filePath);
            // Starting audio repair

            var progressTitle = "UniPlaySong - Repairing Audio";
            var progressOptions = new GlobalProgressOptions(progressTitle, false)
            {
                IsIndeterminate = true
            };

            Services.AudioProbeResult probeResult = null;
            bool repairSuccess = false;

            PlayniteApi.Dialogs.ActivateGlobalProgress((args) =>
            {
                args.Text = $"Analyzing: {fileName}";

                // Probe the file
                var probeTask = _repairService.ProbeFileAsync(filePath, ffmpegPath);
                probeTask.Wait();
                probeResult = probeTask.Result;

                if (probeResult.Success)
                {
                    args.Text = $"Repairing: {fileName}";

                    // Repair the file
                    var repairTask = _repairService.RepairFileAsync(filePath, ffmpegPath);
                    repairTask.Wait();
                    repairSuccess = repairTask.Result;
                }
            }, progressOptions);

            // Show result
            if (probeResult == null || !probeResult.Success)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    $"Failed to analyze audio file: {fileName}\n\n" +
                    $"Error: {probeResult?.ErrorMessage ?? "Unknown error"}",
                    "UniPlaySong - Repair Failed");
                return;
            }

            if (repairSuccess)
            {
                var issuesSummary = probeResult.HasIssues
                    ? $"Issues detected: {probeResult.Issues}\n\n"
                    : "No obvious issues detected, but file was re-encoded.\n\n";

                PlayniteApi.Dialogs.ShowMessage(
                    $"Successfully repaired: {fileName}\n\n" +
                    issuesSummary +
                    "The original file has been backed up to PreservedOriginals folder.\n" +
                    "The repaired file should now play correctly.",
                    "UniPlaySong - Repair Complete");

                // Audio repair completed successfully
            }
            else
            {
                PlayniteApi.Dialogs.ShowMessage(
                    $"Failed to repair audio file: {fileName}\n\n" +
                    "The file may be too corrupted to repair, or FFmpeg encountered an error.\n" +
                    "Check the logs for more details.",
                    "UniPlaySong - Repair Failed");

                Logger.Error($"Audio repair failed for: {fileName}");
            }
        }

        #endregion

        #region Music Migration

        // Implementation lives in MigrationProgressRunner (Services/MigrationProgressRunner.cs).
        // These stay public because UniPlaySongSettingsViewModel calls them through the plugin.
        public void RunMigrationWithProgress(
            string title,
            Func<IProgress<Services.MigrationProgress>, System.Threading.CancellationToken, System.Threading.Tasks.Task<Services.MigrationBatchResult>> migrationTask)
            => _migrationRunner.RunMigrationWithProgress(title, migrationTask);

        public void RunDeleteWithProgress(
            string title,
            Func<IProgress<Services.MigrationProgress>, System.Threading.CancellationToken, System.Threading.Tasks.Task<Services.PlayniteSoundDeleteResult>> deleteTask)
            => _migrationRunner.RunDeleteWithProgress(title, deleteTask);

        public void RunTagScanWithProgress(Services.GameMusicTagService tagService)
            => _migrationRunner.RunTagScanWithProgress(tagService);

        #endregion

        #region Audio Trimming

        // Trim leading silence from all music files in the library. Delegates to TrimDialogHandler.
        public void TrimAllMusicFiles()
        {
            _trimDialogHandler?.TrimAllMusicFiles();
        }

        // Trim leading silence from music files for a single game (for fullscreen menu). Delegates to
        // TrimDialogHandler.
        public void TrimSelectedGamesFullscreen(Game game)
        {
            _trimDialogHandler?.TrimSelectedGamesFullscreen(game);
        }

        // Trim leading silence from music files for selected games. Delegates to TrimDialogHandler.
        public void TrimSelectedGames(List<Game> games, bool showSimpleConfirmation = false)
        {
            _trimDialogHandler?.TrimSelectedGames(games, showSimpleConfirmation);
        }

        #endregion

        #region Settings & Menus

        public override ISettings GetSettings(bool firstRunSettings)
        {
            // Return cached ViewModel (initialized in constructor)
            // Following PlayniteSound pattern - Playnite will set this as DataContext
            return _settingsViewModel;
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            // Return view WITHOUT setting DataContext manually
            // Playnite sets the ISettings object (from GetSettings) as DataContext automatically.
            // The settings pages reach the plugin through the view model's Plugin property.
            return new UniPlaySongSettingsView();
        }

        // Returns custom controls for theme integration. Called by Playnite when a theme uses
        // UPS_MusicControl or UPS_SpectrumVisualizer elements.
        public override Control GetGameViewControl(GetGameViewControlArgs args)
        {
            if (args.Name == "MusicControl")
            {
                // Creating MusicControl instance for theme
                return new Controls.MusicControl(_settings);
            }
            if (args.Name == "SpectrumVisualizer")
            {
                // Creating SpectrumVisualizer instance for theme
                return new Controls.SpectrumVisualizerPluginControl(() => _settings);
            }
            if (args.Name == "MusicControl_PauseGamePlayDefault")
            {
                // Theme-integration sibling — Tag=True swaps game music for default music
                return new Controls.MusicControlPauseGamePlayDefault(_settings);
            }
            if (args.Name == "NowPlayingMiniPlayer")
                return new Controls.NowPlayingMiniPlayer(_settingsService);
            if (args.Name == "NowPlayingMiniPlayerCompact")
                return new Controls.NowPlayingMiniPlayerCompact(_settingsService);
            if (args.Name == "MediaControllerBar")
                return new Controls.MediaControllerBar(_activeMediaViewModel);
            if (args.Name == "MediaControllerOverlay")
                return new Controls.MediaControllerOverlay(_activeMediaViewModel);
            if (args.Name == "MediaControllerCompact")
                return new Controls.MediaControllerCompact(_activeMediaViewModel);
            if (args.Name == "MediaControllerTransport")
                return new Controls.MediaControllerTransport(_activeMediaViewModel);
            if (args.Name == "SeekDisc")
                return new Controls.SeekDisc(_activeMediaService, _api);
            if (args.Name == "MusicVisualControl")
                return new Controls.MusicVisualControl(_settingsService, _fileLogger, VisualAnalysisFolder);
            // the spectrum strip alone, for a theme's own music player: placed above its seek bar
            if (args.Name == "MusicVisualStrip")
                return CreateMusicVisualStrip();
            // the recent tracks, ready-made; a theme's DataTemplate keyed UPS_<name>Template restyles the rows
            if (args.Name == "SpotifyRecentTracks")
                return new Controls.RecentTracksControl(Services.RecentTracks.Spotify, "UPS_SpotifyRecentTracksTemplate");
            if (args.Name == "GameRecentTracks")
                return new Controls.RecentTracksControl(Services.RecentTracks.Games, "UPS_GameRecentTracksTemplate");
            if (args.Name == "RadioUpNext")
                return new Controls.RecentTracksControl(Services.RecentTracks.RadioUpNext, "UPS_RadioUpNextTemplate");
            // the popup with a spectrum strip on its seek bar, drawn by the visualizer's renderer
            if (args.Name == "MusicPlayerControlVisual")
                return new Controls.MediaControllerOverlay(_activeMediaViewModel, CreateMusicVisualStrip(),
                    Path.Combine(VisualAnalysisFolder, "palettes.json"),
                    () => ResolveOwningGameFromPath(_playbackService?.CurrentSongPath)?.Name);
            return null;
        }

        // Spotify transport actions for the Fullscreen/Desktop menus. Returns an empty list when
        // no controllable Spotify session is present, so menus show nothing rather than dead
        // entries. Commands route through the SAME _spotifyClient the control service uses, so
        // there is one source of truth. Each command is fail-safe (the client never throws).
        // Note: while Spotify is the active game music, a manual Pause here is temporary — UPS's
        // next recompute resumes it (Spotify IS the music). Skip/Previous are the natural actions.
        private List<(string Label, Action Invoke)> GetSpotifyMenuActions()
        {
            var actions = new List<(string, Action)>();
            if (_spotifyClient?.IsAvailable != true || _spotifyControlService == null)
                return actions;

            // Route through the control SERVICE, not the client, so manual Play/Pause manages the hands-off "manual pause
            // hold" — otherwise a manual pause while Spotify is the active music is instantly auto-resumed on the next
            // recompute. Labels are bare (no "Spotify:" prefix) because they live in the dedicated "Spotify" submenu (see
            // GetGameMenuItems); the submenu header already provides the context.
            actions.Add(("Skip to next track", () => _spotifyControlService?.SkipNext()));
            actions.Add(("Previous track", () => _spotifyControlService?.SkipPrevious()));
            actions.Add(("Play/Pause", () => _spotifyControlService?.ToggleManualPlayPause()));
            return actions;
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
            => _gameMenuBuilder.Build(args);

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            var items = new List<MainMenuItem>();
            var ui = _settings ?? new UniPlaySongSettings(); // Settings -> UI; Playnite asks on every menu open

            // "UniPlaySong Settings" opens the WPF settings dialog — that works in Desktop but isn't meaningful in
            // Fullscreen (no keyboard/mouse, no WPF dialog rendering). Hide it in Fullscreen; the quick-settings sub-menu
            // below replaces it for Fullscreen users.
            if (IsDesktop && ui.DesktopMainMenuSettings)
            {
                items.Add(new MainMenuItem
                {
                    Description = "UniPlaySong Settings",
                    Action = _ => _mainMenuHandler.OpenSettings()
                });
            }

            // Export entire music library as M3U playlist
            if (IsDesktop ? ui.DesktopMainMenuExportPlaylist : ui.FullscreenMainMenuExportPlaylist)
            {
                items.Add(new MainMenuItem
                {
                    Description = "Export Music Library Playlist (UPS)",
                    Action = _ => _gameMenuHandler.ExportLibraryPlaylist()
                });
            }

            // Spotify transport commands — only when a controllable Spotify session is present. Same actions as the game
            // menu (one source of truth). MenuSection "@" places them at the TOP of the Fullscreen Extensions menu (not
            // nested under a UniPlaySong submenu), so they carry a "Spotify: " prefix for context (the shared action labels
            // are bare, since the game menu nests them under a "Spotify" submenu that already provides context).
            var spotifyActions = (IsDesktop ? ui.DesktopMainMenuSpotify : ui.FullscreenMainMenuSpotify)
                ? GetSpotifyMenuActions() : new List<(string Label, Action Invoke)>();
            foreach (var (label, action) in spotifyActions)
            {
                items.Add(new MainMenuItem
                {
                    Description = "Spotify: " + label,
                    MenuSection = "@",
                    Action = _ => action()
                });
            }

            // Add retry failed downloads option if there are any failed downloads
            if (_gameMenuHandler.FailedDownloads.Any(fd => !fd.Resolved))
            {
                items.Add(new MainMenuItem
                {
                    Description = $"Retry Failed Downloads ({_gameMenuHandler.FailedDownloads.Count(fd => !fd.Resolved)})",
                    Action = _ => _gameMenuHandler.RetryFailedDownloads()
                });
            }

            // Fullscreen-only quick settings: the full WPF settings dialog isn't
            // controller-navigable, so we surface the most-commonly-changed toggles
            // and picker menus directly under Menu > Extensions > UniPlaySong.
            if (IsFullscreen && ui.FullscreenMainMenuQuickSettings)
            {
                items.AddRange(BuildFullscreenQuickSettings());
            }

            return items;
        }

        // Builds the Fullscreen-only quick-settings menu items. Each boolean setting
        // becomes a toggle item with state embedded in its description ("ON"/"OFF");
        // each enum becomes a parent item with the current value shown, plus a
        // sub-menu of value items tagged with MenuSection.
        private IEnumerable<MainMenuItem> BuildFullscreenQuickSettings()
        {
            var items = new List<MainMenuItem>();
            if (_settings == null) return items;

            // --- Boolean toggles -------------------------------------------------
            // Each setter receives the new value and applies it via UpdateSettingsFromMenu, which clones the current
            // settings, mutates the clone, and pushes it through SettingsService.UpdateSettings — this fires the
            // diff-based SettingsChanged event that downstream handlers (player-backend recreation for Live Effects,
            // coordinator reconciliation for mode changes) depend on. Directly mutating _settings would fire
            // PropertyChanged but NOT the diff event, so side effects like backend switching wouldn't run.

            // Enable Music is the master switch — most useful when a Fullscreen
            // user wants to silence game music without leaving the controller-
            // friendly menu flow. Listed first so it's the most-prominent toggle.
            items.Add(BuildToggle(
                label: "Enable Game Music",
                isOn: _settings.EnableMusic,
                setter: v => UpdateSettingsFromMenu(s => s.EnableMusic = v)));

            // Default Music is the fallback layer — when on (default), UPS plays ambient/preset music for games that have
            // no music folder. Pairing this toggle next to "Enable Game Music" exposes the layer split: both off = full
            // silence, only Game off = ambient continues.
            items.Add(BuildToggle(
                label: "Enable Default Music",
                isOn: _settings.EnableDefaultMusic,
                setter: v => UpdateSettingsFromMenu(s => s.EnableDefaultMusic = v)));

            items.Add(BuildToggle(
                label: "Live Effects",
                isOn: _settings.LiveEffectsEnabled,
                setter: v => UpdateSettingsFromMenu(s => s.LiveEffectsEnabled = v)));

            // Calm Down Mode — a low-pass + volume attenuation applied
            // post-mixer with a gradual S-curve fade on toggle. Useful for late-night
            // browsing when the user wants ambient music dialed back.
            items.Add(BuildToggle(
                label: "Calm Down Mode",
                isOn: _settings.CalmDownModeEnabled,
                setter: v => UpdateSettingsFromMenu(s => s.CalmDownModeEnabled = v)));

            items.Add(BuildToggle(
                label: "Radio Mode",
                isOn: _settings.RadioModeEnabled,
                setter: v => UpdateSettingsFromMenu(s => s.RadioModeEnabled = v)));

            items.Add(BuildToggle(
                label: "Preview Mode",
                isOn: _settings.EnablePreviewMode,
                setter: v => UpdateSettingsFromMenu(s => s.EnablePreviewMode = v)));

            items.Add(BuildToggle(
                label: "Play Only on Game Select",
                isOn: _settings.PlayOnlyOnGameSelect,
                setter: v => UpdateSettingsFromMenu(s => s.PlayOnlyOnGameSelect = v)));

            items.Add(BuildToggle(
                label: "Music Only for Installed Games",
                isOn: _settings.MusicOnlyForInstalledGames,
                setter: v => UpdateSettingsFromMenu(s => s.MusicOnlyForInstalledGames = v)));

            // Parent placeholders for the sub-menus. These live at the same level
            // as the toggles (under Extensions > UniPlaySong via MenuSection = "@").

            // --- Reverb preset sub-menu -----------------------------------------
            // Parent item shows current preset. Sub-menu items live under
            // MenuSection "UniPlaySong|Reverb Preset" so Playnite renders them
            // nested. Selecting a sub-item sets the preset and closes the menu;
            // the parent's label refreshes the next time the menu is opened.

            var currentReverb = _settings.SelectedReverbPreset;
            // The sub-menu's items use MenuSection "@|Reverb Preset", so Playnite
            // auto-creates the "Reverb Preset" parent node. We don't add a parent
            // placeholder ourselves — that would double-render the header.

            foreach (ReverbPreset preset in Enum.GetValues(typeof(ReverbPreset)))
            {
                var capturedPreset = preset;
                string marker = (preset == currentReverb) ? " \u25CF" : string.Empty;
                items.Add(new MainMenuItem
                {
                    Description = $"{capturedPreset}{marker}",
                    // MenuSection suffix AFTER "@|" becomes the sub-menu parent label
                    // rendered by Playnite. "[UPS] Reverb Preset" puts the prefix
                    // on the auto-generated parent row at the UniPlaySong level.
                    MenuSection = "@|[UPS] Reverb Preset",
                    Action = _ => UpdateSettingsFromMenu(s => s.SelectedReverbPreset = capturedPreset)
                });
            }

            // --- Default music source sub-menu ----------------------------------

            var currentSource = _settings.DefaultMusicSourceOption;
            // Sub-menu items use MenuSection "@|Default Music Source" — Playnite
            // auto-creates the parent "Default Music Source" node from the path.

            foreach (DefaultMusicSource source in Enum.GetValues(typeof(DefaultMusicSource)))
            {
                var capturedSource = source;
                string marker = (source == currentSource) ? " \u25CF" : string.Empty;
                items.Add(new MainMenuItem
                {
                    Description = $"{FormatDefaultMusicSource(capturedSource)}{marker}",
                    MenuSection = "@|[UPS] Default Music Source",
                    Action = _ => UpdateSettingsFromMenu(s => s.DefaultMusicSourceOption = capturedSource)
                });
            }

            return items;
        }

        // Toggle menu item builder. State is embedded in the description so the next menu open shows the new value.
        // Action mutates the setting; the settings PropertyChanged handler propagates any side-effects. MenuSection "@"
        // anchors the item inside Extensions > UniPlaySong. [UPS] prefix is user-requested so the items read as
        // UniPlaySong items at-a-glance in Playnite's Fullscreen Extensions list.
        private MainMenuItem BuildToggle(string label, bool isOn, Action<bool> setter)
        {
            return new MainMenuItem
            {
                Description = $"[UPS] {label}: {(isOn ? "ON" : "OFF")}",
                MenuSection = "@",
                Action = _ => setter(!isOn)
            };
        }

        // Applies a settings change from the Fullscreen quick-settings menu via the SettingsService's diff-based
        // UpdateSettings path. Clones the current settings (JSON roundtrip — same pattern as
        // UniPlaySongSettingsViewModel), applies the mutation, pushes through the service. This fires SettingsChanged
        // (the diff event), which is what downstream handlers like RecreateMusicPlayerForLiveEffects listen for. Direct
        // _settings mutation would skip that event and leave the player backend out of sync when Live Effects is
        // toggled from the menu.
        private void UpdateSettingsFromMenu(Action<UniPlaySongSettings> mutate)
        {
            UpdateSettingsFromMenu(mutate, "FullscreenQuickMenu");
        }

        // Shared by the Fullscreen quick menu and the Desktop top panel's Calm Down button. Source is
        // only a log label, but a wrong one sends the next person reading the log to the wrong mode.
        private void UpdateSettingsFromMenu(Action<UniPlaySongSettings> mutate, string source)
        {
            try
            {
                if (_settings == null || _settingsService == null) return;

                var json = Newtonsoft.Json.JsonConvert.SerializeObject(_settings);
                var clone = Newtonsoft.Json.JsonConvert.DeserializeObject<UniPlaySongSettings>(json);
                mutate(clone);

                // Push the clone through SettingsService so the diff-based SettingsChanged
                // event fires (downstream handlers like RecreateMusicPlayerForLiveEffects
                // and the default-music reload logic depend on it).
                _settingsService.UpdateSettings(clone, source: source);

                // Also persist to disk — the settings dialog's EndEdit does this via plugin.SavePluginSettings, but there's
                // no EndEdit gate from the Fullscreen menu. Without this, the change propagates in-memory but is lost on next
                // Playnite restart.
                SavePluginSettings(clone);
                _fileLogger?.Debug("UpdateSettingsFromMenu: settings saved to disk");
            }
            catch (Exception ex)
            {
                _fileLogger?.Warn($"UpdateSettingsFromMenu failed: {ex.Message}");
            }
        }

        // Readable label for the DefaultMusicSource enum — the raw enum values (CustomFile, NativeTheme, etc.) are
        // less friendly than what the Settings dropdown shows. Kept local to this method set; if we ever need these in
        // the settings UI dropdown itself, promote to a shared helper.
        private static string FormatDefaultMusicSource(DefaultMusicSource source)
        {
            switch (source)
            {
                case DefaultMusicSource.CustomFile:           return "Custom File";
#pragma warning disable CS0618
                case DefaultMusicSource.NativeTheme:          return "Playnite Theme Music (deprecated)";
#pragma warning restore CS0618
                case DefaultMusicSource.BundledPreset:        return "Bundled Ambient";
                case DefaultMusicSource.CustomFolder:         return "Custom Folder";
                case DefaultMusicSource.RandomGame:           return "Random Game";
                case DefaultMusicSource.CustomRotation:       return "Custom Rotation";
                case DefaultMusicSource.CompletionStatusPool: return "Completion Status Pool";
                case DefaultMusicSource.ActiveThemeMusic:     return "Active Theme Music";
                case DefaultMusicSource.DeferToTrailerAudio:  return "Defer to Trailer Audio";
                default:                                      return source.ToString();
            }
        }

        // Gets the top panel items for Desktop mode. Provides a play/pause toggle button for music control.
        public override IEnumerable<TopPanelItem> GetTopPanelItems()
        {
            // Only show in Desktop mode
            if (!IsDesktop)
            {
                return Enumerable.Empty<TopPanelItem>();
            }

            // Return all media control items from our ViewModel
            if (_topPanelMediaControl != null)
            {
                return _topPanelMediaControl.GetTopPanelItems();
            }

            return Enumerable.Empty<TopPanelItem>();
        }

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            if (!IsDesktop)
                yield break;

            if (_dashboardSidebarItem == null)
            {
                try
                {
                    _dashboardSidebarItem = new SidebarItem
                    {
                        Type = SiderbarItemType.View,
                        Title = "Music Dashboard",
                        Icon = new System.Windows.Controls.TextBlock
                        {
                            Text = MediaControlIcons.Music,
                            FontFamily = Playnite.SDK.ResourceProvider.GetResource("FontIcoFont") as System.Windows.Media.FontFamily,
                            FontSize = 20
                        },
                        Visible = _settings?.ShowMusicDashboard ?? false,
                        Opened = () =>
                        {
                            try
                            {
                                if (_libraryViewModel == null)
                                    return new System.Windows.Controls.UserControl { Content = new System.Windows.Controls.TextBlock { Text = "Dashboard loading..." } };

                                if (_libraryView == null)
                                {
                                    _libraryView = new MusicLibraryView();
                                    _libraryView.Initialize(_libraryViewModel, () => _settings);
                                }
                                _libraryView.OnOpened();
                                return _libraryView;
                            }
                            catch (Exception ex)
                            {
                                _fileLogger?.Error($"MusicLibrary: Error opening: {ex.Message}");
                                return new System.Windows.Controls.UserControl { Content = new System.Windows.Controls.TextBlock { Text = "Error loading music library." } };
                            }
                        },
                        Closed = () =>
                        {
                            try { _libraryView?.OnClosed(); }
                            catch (Exception ex) { _fileLogger?.Error($"MusicLibrary: Error closing: {ex.Message}"); }
                        }
                    };

                    // No live PropertyChanged handler here, deliberately. Playnite calls
                    // GetSidebarItems once at startup and builds its sidebar from what it returns,
                    // so flipping Visible later cannot produce an item that was never returned -
                    // the settings page raises the restart prompt instead. A handler on
                    // _settingsService.Current would also go stale: a settings save replaces that
                    // object wholesale, so it would stop firing and leak onto the discarded object.
                }
                catch (Exception ex)
                {
                    _fileLogger?.Error($"Dashboard: Error creating sidebar item: {ex.Message}");
                    yield break;
                }
            }

            if (_settingsSidebarItem == null)
            {
                try
                {
                    // Type.Button, not View: this opens Playnite's own settings dialog rather than
                    // hosting a page, so the current view is left alone.
                    //
                    // Icon is a TextBlock carrying an IcoFont glyph rather than an image, which is
                    // what lets a theme restyle it — themes target the sidebar's control template and
                    // a glyph inherits the foreground brush and sizing they set. A bitmap could not.
                    _settingsSidebarItem = new SidebarItem
                    {
                        Type = SiderbarItemType.Button,
                        Title = "UniPlaySong Settings",
                        Icon = new System.Windows.Controls.TextBlock
                        {
                            Text = DeskMediaControl.MediaControlIcons.MusicNote,
                            FontFamily = Playnite.SDK.ResourceProvider.GetResource("FontIcoFont") as System.Windows.Media.FontFamily,
                            FontSize = 20
                        },
                        Visible = _settings?.ShowSettingsSidebarButton ?? false,
                        Activated = () =>
                        {
                            try { _api.MainView.OpenPluginSettings(Id); }
                            catch (Exception ex) { _fileLogger?.Error($"Sidebar: could not open settings: {ex.Message}"); }
                        }
                    };

                    // No live PropertyChanged toggle here, unlike the dashboard item. Playnite builds
                    // the sidebar once from GetSidebarItems at startup, so an item that did not exist
                    // then cannot be made to appear by flipping Visible later - and pretending
                    // otherwise is what made the toggle look broken. The settings page prompts for a
                    // restart instead.
                }
                catch (Exception ex)
                {
                    _fileLogger?.Error($"Sidebar: Error creating the settings button: {ex.Message}");
                }
            }

            if (_settingsSidebarItem != null)
                yield return _settingsSidebarItem;

            yield return _dashboardSidebarItem;
        }

        // Downloads music for all games that don't have music yet. Triggered from settings Downloads tab.
        // Shows a non-blocking progress dialog with cancellation support.
        public void DownloadMusicForAllGamesFromSettings()
        {
            try
            {
                // Get all games without music
                var gamesWithoutMusic = _api.Database.Games
                    .Where(g => !_fileService.HasMusic(g))
                    .ToList();

                if (gamesWithoutMusic.Count == 0)
                {
                    _api.Dialogs.ShowMessage(
                        "All games already have music!",
                        "UniPlaySong");
                    return;
                }

                var result = _api.Dialogs.ShowMessage(
                    $"Found {gamesWithoutMusic.Count} game(s) without music.\n\n" +
                    $"Do you want to automatically download music for all of them?\n\n" +
                    $"A progress dialog will show the current status. You can cancel at any time.",
                    "UniPlaySong - Download Music for All Games",
                    System.Windows.MessageBoxButton.YesNo);

                if (result == System.Windows.MessageBoxResult.Yes)
                {
                    _fileLogger?.Debug($"DownloadMusicForAllGames: Starting download for {gamesWithoutMusic.Count} game(s)");

                    // Get currently selected game for playback resume after batch download
                    var currentGame = SelectedGames?.FirstOrDefault();

                    // Use the new parallel batch download dialog with Material Design UI
                    var maxConcurrent = _settings?.MaxConcurrentDownloads ?? 3;
                    var batchResult = _downloadDialogService?.ShowBatchDownloadDialogWithResults(
                        gamesWithoutMusic,
                        Models.Source.All,
                        overwrite: false,
                        maxConcurrentDownloads: maxConcurrent,
                        currentGame: currentGame);

                    var allDownloadedPaths = new List<string>();

                    _fileLogger?.Debug($"DownloadMusicForAllGames: batchResult={batchResult != null}, SuccessCount={batchResult?.SuccessCount}, FailedCount={batchResult?.FailedCount}, FailedGames.Count={batchResult?.FailedGames?.Count}");

                    if (batchResult != null)
                    {
                        allDownloadedPaths.AddRange(batchResult.DownloadedFiles);

                        // Prompt for retry if there were failures
                        if (batchResult.FailedGames.Count > 0)
                        {
                            _fileLogger?.Debug($"DownloadMusicForAllGames: {batchResult.FailedGames.Count} games failed, prompting for retry");
                            var retryDownloads = _downloadDialogService?.PromptAndRetryFailedDownloads(batchResult.FailedGames);
                            if (retryDownloads != null && retryDownloads.Count > 0)
                            {
                                allDownloadedPaths.AddRange(retryDownloads);
                            }
                        }
                        else
                        {
                            _fileLogger?.Debug("DownloadMusicForAllGames: No failed games to retry");
                        }
                    }
                    else
                    {
                        _fileLogger?.Warn("DownloadMusicForAllGames: batchResult is null");
                    }

                    // Trigger auto-normalize if any files were downloaded
                    if (allDownloadedPaths.Count > 0)
                    {
                        _fileLogger?.Debug($"DownloadMusicForAllGames: {allDownloadedPaths.Count} files downloaded, triggering auto-normalize");
                        _downloadDialogService?.AutoNormalizeDownloadedFiles(allDownloadedPaths);
                    }
                }
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"DownloadMusicForAllGames: Error - {ex.Message}", ex);
                _api.Dialogs.ShowErrorMessage($"Error starting download: {ex.Message}", "UniPlaySong");
            }
        }

        // Performs bulk download with progress reporting. Called from ActivateGlobalProgress for non-blocking
        // UI updates.
        private async Task BulkDownloadMusicWithProgressAsync(List<Game> games, GlobalProgressActionArgs progressArgs)
        {
            var successCount = 0;
            var skipCount = 0;
            var failCount = 0;
            var totalGames = games.Count;

            progressArgs.ProgressMaxValue = totalGames;

            for (int i = 0; i < totalGames; i++)
            {
                // Check for cancellation
                if (progressArgs.CancelToken.IsCancellationRequested)
                {
                    _fileLogger?.Debug($"BulkDownload: Cancelled by user at {i}/{totalGames}");
                    break;
                }

                var game = games[i];

                // Update progress text
                progressArgs.Text = $"Downloading {i + 1}/{totalGames}: {game.Name}";
                progressArgs.CurrentProgressValue = i;

                try
                {
                    // Check if game already has music (double-check)
                    if (_fileService.HasMusic(game))
                    {
                        _fileLogger?.Debug($"BulkDownload: Skipping '{game.Name}' - already has music");
                        skipCount++;
                        continue;
                    }

                    // Synchronously download music for this game
                    var success = AutoDownloadMusicForGameSync(game, progressArgs.CancelToken);
                    if (success)
                    {
                        successCount++;
                    }
                    else
                    {
                        failCount++;
                    }

                    // Rate limiting: wait between downloads to avoid throttling
                    if (i < totalGames - 1 && !progressArgs.CancelToken.IsCancellationRequested)
                    {
                        await Task.Delay(2000, progressArgs.CancelToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    _fileLogger?.Debug($"BulkDownload: Cancelled during '{game.Name}'");
                    break;
                }
                catch (Exception ex)
                {
                    _fileLogger?.Error($"BulkDownload: Error processing '{game.Name}' - {ex.Message}", ex);
                    failCount++;
                }
            }

            // Final progress update
            progressArgs.CurrentProgressValue = totalGames;

            _fileLogger?.Debug($"BulkDownload: Completed - Success: {successCount}, Skipped: {skipCount}, Failed: {failCount}");

            if (successCount > 0)
                PlayDownloadCompleteSound();

            // Show completion notification
            var wasCancelled = progressArgs.CancelToken.IsCancellationRequested;
            Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
            {
                var statusMessage = wasCancelled ? "Download cancelled" : "Download completed";
                var message = $"{statusMessage}:\n" +
                              $"• Downloaded: {successCount}\n" +
                              $"• Skipped (already have music): {skipCount}\n" +
                              $"• Failed: {failCount}";

                _api.Notifications.Add(new NotificationMessage(
                    "UniPlaySong_BulkDownload",
                    message,
                    wasCancelled ? NotificationType.Info : NotificationType.Info));
            }));
        }

        // Synchronously downloads music for a single game with cancellation support. Used by
        // BulkDownloadMusicWithProgress for progress dialog integration. Returns true if music was
        // successfully downloaded.
        private bool AutoDownloadMusicForGameSync(Game game, CancellationToken cancellationToken)
        {
            try
            {
                _fileLogger?.Debug($"AutoDownloadSync: Processing '{game.Name}'");

                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    cts.CancelAfter(TimeSpan.FromMinutes(2));

                    // Get albums for this game (try KHInsider first, fallback to YouTube)
                    // Skip cache for bulk download to ensure fresh results
                    var albums = _downloadManager.GetAlbumsForGame(game.Name, Models.Source.All, cts.Token, auto: true, skipCache: true);
                    if (albums == null || !albums.Any())
                    {
                        _fileLogger?.Debug($"AutoDownloadSync: No albums found for '{game.Name}'");
                        return false;
                    }

                    // Use BestAlbumPick to select the best album
                    var bestAlbum = _downloadManager.BestAlbumPick(albums, game);
                    if (bestAlbum == null)
                    {
                        _fileLogger?.Debug($"AutoDownloadSync: No suitable album found for '{game.Name}'");
                        return false;
                    }

                    _fileLogger?.Debug($"AutoDownloadSync: Selected album '{bestAlbum.Name}' for '{game.Name}'");

                    // Get songs from the album
                    var songs = _downloadManager.GetSongsFromAlbum(bestAlbum, cts.Token);
                    if (songs == null || !songs.Any())
                    {
                        _fileLogger?.Debug($"AutoDownloadSync: No songs found in album '{bestAlbum.Name}'");
                        return false;
                    }

                    // Use BestSongPick to select the best song (only 1 song for auto-download)
                    var bestSongs = _downloadManager.BestSongPick(songs, game.Name, maxSongs: 1);
                    if (bestSongs == null || bestSongs.Count == 0)
                    {
                        _fileLogger?.Debug($"AutoDownloadSync: No suitable song found for '{game.Name}'");
                        return false;
                    }

                    var bestSong = bestSongs.First();
                    _fileLogger?.Debug($"AutoDownloadSync: Selected song '{bestSong.Name}' for '{game.Name}'");

                    // Ensure game music directory exists
                    var gameDir = _fileService.EnsureGameMusicDirectory(game);
                    if (string.IsNullOrWhiteSpace(gameDir))
                    {
                        _fileLogger?.Error($"AutoDownloadSync: Failed to create music directory for '{game.Name}'");
                        return false;
                    }

                    // Generate safe filename
                    var safeFileName = Common.StringHelper.CleanForPath(bestSong.Name);
                    var extension = Path.GetExtension(bestSong.Id);
                    if (string.IsNullOrEmpty(extension))
                        extension = Constants.DefaultAudioExtension;
                    var downloadPath = Path.Combine(gameDir, safeFileName + extension);

                    // Download the song
                    var success = _downloadManager.DownloadSong(bestSong, downloadPath, cts.Token, isPreview: false);
                    if (success)
                    {
                        _fileLogger?.Debug($"AutoDownloadSync: Successfully downloaded '{bestSong.Name}' for '{game.Name}'");

                        // Invalidate song cache since we added a new file
                        _fileService.InvalidateCacheForGame(game);

                        // Auto-normalize if enabled
                        if (_settings?.AutoNormalizeAfterDownload == true && _normalizationService != null)
                        {
                            try
                            {
                                // skipAlreadyNormalized: true is the class default these auto-download paths always used
                                var normSettings = Models.NormalizationSettings.From(_settings, _settings.FFmpegPath, skipAlreadyNormalized: true);
                                _normalizationService.NormalizeFileAsync(
                                    downloadPath,
                                    normSettings,
                                    null,
                                    cts.Token).Wait(cts.Token);
                                _fileLogger?.Debug($"AutoDownloadSync: Normalized '{bestSong.Name}'");
                            }
                            catch (Exception ex)
                            {
                                _fileLogger?.Warn($"AutoDownloadSync: Normalization failed for '{bestSong.Name}' - {ex.Message}");
                            }
                        }

                        return true;
                    }
                    else
                    {
                        _fileLogger?.Warn($"AutoDownloadSync: Download failed for '{bestSong.Name}'");
                        return false;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                _fileLogger?.Warn($"AutoDownloadSync: Cancelled for '{game.Name}'");
                throw; // Re-throw to signal cancellation
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"AutoDownloadSync: Error for '{game.Name}' - {ex.Message}", ex);
                return false;
            }
        }

        #endregion

        #region Default Song Pool

        // Pool building lives in SongPoolProvider (Services/SongPoolProvider.cs). These wrappers
        // exist because they are handed to MusicPlaybackService as delegates at three call sites.
        private List<string> GetDefaultSongPool(DefaultMusicSource source, UniPlaySongSettings settings)
            => _songPoolProvider.GetDefaultSongPool(source, settings);

        private List<string> GetRadioSongPool(RadioMusicSource source, UniPlaySongSettings settings)
            => _songPoolProvider.GetRadioSongPool(source, settings);

        #endregion

        #region Public API

        // Gets the download manager service.
        public IDownloadManager GetDownloadManager() => _downloadManager;

        // Gets the music playback service.
        public IMusicPlaybackService GetPlaybackService() => _playbackService;

        // Gets the music playback coordinator.
        public IMusicPlaybackCoordinator GetCoordinator() => _coordinator;

        // Gets the game music file service.
        public GameMusicFileService GetFileService() => _fileService;

        // Gets the download dialog service.
        public DownloadDialogService GetDownloadDialogService() => _downloadDialogService;

        // Gets the settings service.
        public SettingsService GetSettingsService() => _settingsService;

        public Services.GlobalHotkeyService GetHotkeyService() => _hotkeyService;

        // Gets the search cache service.
        public SearchCacheService GetSearchCacheService() => _cacheService;

        public DynamicColorCache GetDynamicColorCache() => _dynamicColorCache;

        // Gets the search hints service.
        public SearchHintsService GetSearchHintsService() => _hintsService;

        // Gets the error handler service.
        public ErrorHandlerService GetErrorHandlerService() => _errorHandler;

        // Gets the listening history store. Null until services are initialized, and the settings
        // dialog can open before that on a slow start - callers must null-check.
        public Services.ListeningHistoryStore GetListeningHistoryStore() => _listeningStore;

        // Gets the audio normalization service.
        public Services.INormalizationService GetNormalizationService() => _normalizationService;

        // Gets the audio trim service.
        public Services.ITrimService GetTrimService() => _trimService;

        // Gets the migration service.
        public Services.MigrationService GetMigrationService() => _migrationService;

        // Gets the game music tag service.
        public Services.GameMusicTagService GetGameMusicTagService() => _tagService;

        public Services.Controller.ControllerEventRouter GetControllerEventRouter() => _controllerEventRouter;

        // Gets the Playnite API instance.
        #region Public API for other extensions

        // Version of the contract below. Bumped only if an existing field changes meaning or goes
        // away; adding fields does not bump it. A caller should check it and refuse to guess if it
        // sees a number it does not recognise.
        public const int AchievementSoundApiVersion = 1;

        // Which audio file UPS would play for an achievement rarity, WITHOUT playing it.
        //
        // For extensions that want to play the sound themselves - PlayniteAchievements needs it
        // muxed into a composite clip, where routing through UPS and waiting costs more delay than
        // the notification can absorb. UPS picks between a user's custom file, a theme-shipped one
        // and its bundled starter pack, with fallbacks; that rule lives here, and asking is the
        // only way to get the answer without a second copy of it drifting out of step.
        //
        // Returns JSON, not a UPS type, so the caller needs no reference to this assembly:
        //
        //   {
        //     "apiVersion": 1,
        //     "ok": true,
        //     "rarity": "rare",
        //     "path": "C:\Users\...\rare.mp3",
        //     "source": "UserCustom" | "Theme" | "StarterPack",
        //     "fellBack": false,
        //     "enabled": true,
        //     "exists": true
        //   }
        //
        // Call it by reflection - no shared assembly is needed:
        //
        //   var ups = PlayniteApi.Addons.Plugins
        //       .FirstOrDefault(p => p.Id == Guid.Parse("a1b2c3d4-e5f6-7890-abcd-ef1234567890"));
        //   var json = (string)ups?.GetType()
        //       .GetMethod("ResolveAchievementSound", new[] { typeof(string) })
        //       ?.Invoke(ups, new object[] { "rare" });
        //
        // Side-effect free, thread-safe, and cheap enough to call per notification. `enabled: false`
        // means UPS would stay silent, so a caller mirroring UPS should stay silent too.
        //
        // Valid rarities: common, uncommon, rare, ultrarare, hidden, capstone.
        public string ResolveAchievementSound(string rarity)
        {
            try
            {
                var info = _jingleService?.DescribeAchievementSound(rarity, _settings);
                if (info == null)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        apiVersion = AchievementSoundApiVersion,
                        ok = false,
                        error = "UniPlaySong is not fully started yet"
                    });
                }

                return JsonConvert.SerializeObject(new
                {
                    apiVersion = AchievementSoundApiVersion,
                    ok = true,
                    rarity = info.Rarity,
                    path = info.Path,
                    source = info.Source,
                    fellBack = info.FellBack,
                    enabled = info.Enabled,
                    exists = info.Exists
                });
            }
            catch (Exception ex)
            {
                // Never throw across the boundary: an exception from a reflected call surfaces in
                // the CALLER's crash log as their bug, with nothing pointing back here.
                Logger.Error(ex, $"ResolveAchievementSound failed for '{rarity}'");
                return JsonConvert.SerializeObject(new
                {
                    apiVersion = AchievementSoundApiVersion,
                    ok = false,
                    error = ex.Message
                });
            }
        }

        // Every rarity in one call, as a JSON array of the same objects.
        //
        // Worth having because the natural caller resolves all six once at startup and caches them,
        // rather than asking again on each unlock - and one reflected call is meaningfully cheaper
        // than six.
        public string ResolveAchievementSounds()
        {
            try
            {
                var rarities = new[] { "common", "uncommon", "rare", "ultrarare", "hidden", "capstone" };
                var results = rarities
                    .Select(r => _jingleService?.DescribeAchievementSound(r, _settings))
                    .Where(i => i != null)
                    .Select(i => new
                    {
                        rarity = i.Rarity,
                        path = i.Path,
                        source = i.Source,
                        fellBack = i.FellBack,
                        enabled = i.Enabled,
                        exists = i.Exists
                    })
                    .ToList();

                return JsonConvert.SerializeObject(new
                {
                    apiVersion = AchievementSoundApiVersion,
                    ok = true,
                    sounds = results
                });
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "ResolveAchievementSounds failed");
                return JsonConvert.SerializeObject(new
                {
                    apiVersion = AchievementSoundApiVersion,
                    ok = false,
                    error = ex.Message
                });
            }
        }

        #endregion

        public new IPlayniteAPI PlayniteApi => _api;

        #endregion

        #region Cleanup Operations

        #region Cleanup Operations

        // Storage maintenance lives in LibraryMaintenanceService. These wrappers remain because
        // UniPlaySongSettingsViewModel, GameMenuHandler and GameMusicFileService reach them
        // through the plugin.
        public (int gameCount, int fileCount, long totalBytes, int preservedCount, long preservedBytes) GetStorageInfo()
            => _maintenance.GetStorageInfo();

        public (int deletedFiles, int deletedFolders, bool success) DeleteAllMusic()
            => _maintenance.DeleteAllMusic();

        public (int filesDeleted, long bytesFreed) ClearTrailerAudioCache()
            => _maintenance.ClearTrailerAudioCache();

        public (int deletedFolders, int deletedFiles, bool success) CleanupOrphanedMusic()
            => _maintenance.CleanupOrphanedMusic();

        public int CountOrphanedMusicFolders()
            => _maintenance.CountOrphanedMusicFolders();

        public List<(string filePath, TimeSpan duration, long fileSize, string gameFolder)> GetLongSongs(int maxMinutes, GlobalProgressActionArgs progressArgs = null)
            => _maintenance.GetLongSongs(maxMinutes, progressArgs);

        public (int deletedFiles, long freedBytes, bool success) DeleteLongSongs(List<(string filePath, TimeSpan duration, long fileSize, string gameFolder)> longSongs, GlobalProgressActionArgs progressArgs = null)
            => _maintenance.DeleteLongSongs(longSongs, progressArgs);

        // Below stays on the plugin: settings reset/import touches the live settings object and
        // SavePluginSettings, the snapshot export needs IsFullscreen, and FactoryReset spans both.
        public void ApplyImportedSettings(UniPlaySongSettings imported)
        {
            if (imported == null) return;
            _settingsService.UpdateSettings(imported, source: "SettingsImport");
            SavePluginSettings(imported);
            _fileLogger?.Info("ApplyImportedSettings: settings imported and persisted");
        }

        // Gather derived stats for the Markdown snapshot (Backup tab → Export Snapshot).
        // Reads library state, file system, and runtime info. Returned as a tuple to
        // avoid creating a one-off DTO for a single caller.
        public (int totalGamesTracked, int gamesWithMusic, long totalMusicStorageBytes,
                string musicFolderPath, string upsVersion, string osInfo, string modeAtExport)
            GetSnapshotStats()
        {
            int totalGamesTracked = 0;
            int gamesWithMusic = 0;
            long totalMusicStorageBytes = 0;
            string musicFolderPath = null;

            try
            {
                if (_api?.Database?.Games != null)
                {
                    totalGamesTracked = _api.Database.Games.Count;
                }
                if (_fileService != null && !string.IsNullOrWhiteSpace(_gamesPath))
                {
                    musicFolderPath = _gamesPath;
                    if (_api?.Database?.Games != null)
                    {
                        foreach (var game in _api.Database.Games)
                        {
                            var dir = _fileService.GetGameMusicDirectory(game);
                            if (string.IsNullOrWhiteSpace(dir) || !System.IO.Directory.Exists(dir)) continue;
                            var files = System.IO.Directory.GetFiles(dir);
                            if (files.Length == 0) continue;
                            gamesWithMusic++;
                            foreach (var f in files)
                            {
                                try { totalMusicStorageBytes += new System.IO.FileInfo(f).Length; } catch { }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _fileLogger?.Warn($"GetSnapshotStats: partial failure — {ex.Message}");
            }

            var upsVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
            var osInfo = $"{Environment.OSVersion.Platform} {Environment.OSVersion.Version}";
            var modeAtExport = IsFullscreen ? "Fullscreen" : "Desktop";

            return (totalGamesTracked, gamesWithMusic, totalMusicStorageBytes,
                    musicFolderPath, upsVersion, osInfo, modeAtExport);
        }

        // Resets all settings to their default values.
        public bool ResetSettingsToDefaults()
        {
            try
            {
                var currentSettings = _settings;
                if (currentSettings == null)
                {
                    _fileLogger?.Error("ResetSettingsToDefaults: Current settings is null");
                    return false;
                }

                // Preserve system-specific paths before reset
                var savedFfmpegPath = currentSettings.FFmpegPath;
                var savedYtDlpPath = currentSettings.YtDlpPath;

                // JSON deep clone a fresh default instance to get ALL properties at their defaults
                var defaultSettings = new UniPlaySongSettings();
                var json = Newtonsoft.Json.JsonConvert.SerializeObject(defaultSettings);
                var freshSettings = Newtonsoft.Json.JsonConvert.DeserializeObject<UniPlaySongSettings>(json);

                // Restore preserved paths
                freshSettings.FFmpegPath = savedFfmpegPath;
                freshSettings.YtDlpPath = savedYtDlpPath;

                // Copy all values from fresh defaults to current settings via JSON round-trip
                var freshJson = Newtonsoft.Json.JsonConvert.SerializeObject(freshSettings);
                Newtonsoft.Json.JsonConvert.PopulateObject(freshJson, currentSettings);

                // Save the settings
                SavePluginSettings(currentSettings);
                _fileLogger?.Debug("ResetSettingsToDefaults: Settings reset to defaults");

                return true;
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"ResetSettingsToDefaults: Error - {ex.Message}", ex);
                return false;
            }
        }

        // Performs a complete factory reset: deletes all music, clears cache, resets settings.
        public (int deletedFiles, int deletedFolders, bool success) FactoryReset()
        {
            try
            {
                _fileLogger?.Debug("FactoryReset: Starting factory reset...");

                // Stop any playing music first
                _playbackService?.Stop();

                // Delete all music files
                var (deletedFiles, deletedFolders, deleteSuccess) = DeleteAllMusic();

                // Clear the search cache
                try
                {
                    _cacheService?.ClearCache();
                    _fileLogger?.Debug("FactoryReset: Search cache cleared");
                }
                catch (Exception ex)
                {
                    _fileLogger?.Warn($"FactoryReset: Failed to clear cache - {ex.Message}");
                }

                // Delete temp folder
                try
                {
                    var basePath = Constants.ExtensionDataPath(_api.Paths.ConfigurationPath);
                    var tempPath = Path.Combine(basePath, Constants.TempFolderName);
                    if (Directory.Exists(tempPath))
                    {
                        Directory.Delete(tempPath, true);
                        _fileLogger?.Debug("FactoryReset: Temp folder deleted");
                    }
                }
                catch (Exception ex)
                {
                    _fileLogger?.Warn($"FactoryReset: Failed to delete temp folder - {ex.Message}");
                }

                // Reset settings to defaults
                var settingsReset = ResetSettingsToDefaults();

                _fileLogger?.Debug($"FactoryReset: Complete - Deleted {deletedFiles} files in {deletedFolders} folders, settings reset: {settingsReset}");

                return (deletedFiles, deletedFolders, deleteSuccess && settingsReset);
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"FactoryReset: Error - {ex.Message}", ex);
                return (0, 0, false);
            }
        }

        #endregion

        private void PlayDownloadCompleteSound()
        {
            if (_settings?.PlaySoundOnDownloadComplete == true)
                Common.NotificationSoundHelper.PlayDownloadComplete(_playbackService);
        }

        #endregion
    }
}
