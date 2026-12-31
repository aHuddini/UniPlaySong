using Playnite.SDK;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using UniPlaySong.Common;
using UniPlaySong.Services;

namespace UniPlaySong
{
    public class UniPlaySongSettingsViewModel : ObservableObject, ISettings
    {
        private readonly UniPlaySong plugin;
        private UniPlaySongSettings settings;
        private MediaPlayer _jinglePreviewPlayer;
        private int _previewGen;      // bumped per preview click
        private int _previewOpenGen;  // gen of the most recent Open(); MediaOpened plays only if it still matches _previewGen
        private double _previewVolume;
        private CancellationTokenSource _audioScanCts;

        // Crash tripwire — same depth guard as UniPlaySongSettings. A runaway notification loop in the
        // WPF binding layer can route through the VM's own notifications; break + log it here too.
        [System.ThreadStatic] private static int _pcDepth;
        public new void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string name = null)
        {
            if (_pcDepth > 25) { Common.CrashProbe.PropertyLoop("VM:" + name, _pcDepth); return; }
            _pcDepth++;
            try { base.OnPropertyChanged(name); }
            finally { _pcDepth--; }
        }

        // The live shortcuts, so the Keyboard Shortcuts page can pause them while recording and check for conflicts.
        public Services.GlobalHotkeyService Hotkeys => plugin.GetHotkeyService();

        public UniPlaySongSettingsViewModel(UniPlaySong plugin)
        {
            this.plugin = plugin;
            
            var savedSettings = plugin.LoadPluginSettings<UniPlaySongSettings>();
            if (savedSettings != null)
            {
                settings = savedSettings;
                // Validate native music file if UseNativeMusicAsDefault is enabled
                // DefaultMusicPath is NOT modified - it remains separate and untouched
                if (settings.UseNativeMusicAsDefault == true)
                {
                    var settingsService = plugin.GetSettingsService();
                    settingsService?.ValidateNativeMusicFile(settings, showErrors: false);
                }
            }
            else
            {
                settings = new UniPlaySongSettings();
            }
            
            // Subscribe to property changes to handle UseNativeMusicAsDefault changes
            if (settings != null)
            {
                settings.PropertyChanged += OnSettingsPropertyChanged;
            }
        }
        
        private void OnSettingsPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(UniPlaySongSettings.UseNativeMusicAsDefault))
            {
                // When UseNativeMusicAsDefault changes, validate native music file exists
                // DefaultMusicPath is NOT modified - it remains separate
                if (settings?.UseNativeMusicAsDefault == true)
                {
                    var settingsService = plugin.GetSettingsService();
                    settingsService?.ValidateNativeMusicFile(settings, showErrors: true);
                }
            }
            else if (e.PropertyName == nameof(UniPlaySongSettings.UseCustomHintsDatabase))
            {
                var hintsService = plugin.GetSearchHintsService();
                if (hintsService != null)
                {
                    var customPath = (settings?.UseCustomHintsDatabase == true) ? settings?.CustomHintsDatabasePath : null;
                    hintsService.SetCustomHintsPath(customPath);
                }
                UpdateHintsDatabaseStatus();
            }
            else if (e.PropertyName == nameof(UniPlaySongSettings.ExternalAudioExcludedApps))
            {
                OnPropertyChanged(nameof(ExcludedApps));
            }
            else if (e.PropertyName == nameof(UniPlaySongSettings.RadioPlayThroughGameIds))
            {
                RefreshRadioPlayThroughGames(); // Reset Pauses empties the list
            }
            else if (e.PropertyName == nameof(UniPlaySongSettings.AchievementSoundPack)
                     || e.PropertyName == nameof(UniPlaySongSettings.CommonAchievementSoundPath)
                     || e.PropertyName == nameof(UniPlaySongSettings.UncommonAchievementSoundPath)
                     || e.PropertyName == nameof(UniPlaySongSettings.RareAchievementSoundPath)
                     || e.PropertyName == nameof(UniPlaySongSettings.UltraRareAchievementSoundPath)
                     || e.PropertyName == nameof(UniPlaySongSettings.HiddenAchievementSoundPath)
                     || e.PropertyName == nameof(UniPlaySongSettings.CapstoneAchievementSoundPath))
            {
                RefreshRarityRows();
            }
            // The top-panel toggles apply live (TopPanelMediaControlViewModel.ApplyVisibility); only the taskbar
            // controls still use SetRestartRequired.
        }

        // Command that sets IsRestartRequired on the Playnite settings window. This triggers Playnite's
        // built-in restart prompt when settings are saved. Bound to checkboxes that require restart (like top
        // panel settings).
        public static ICommand SetRestartRequired => new Common.RelayCommand<object>((sender) =>
        {
            try
            {
                if (sender is FrameworkElement element)
                {
                    // Walk up the visual tree to find the settings window
                    var window = FindParentWindow(element);
                    if (window?.DataContext != null)
                    {
                        // Use reflection to set IsRestartRequired property on the window's DataContext
                        // This is a Playnite SDK property not exposed publicly but accessible via reflection
                        var property = window.DataContext.GetType().GetProperty("IsRestartRequired");
                        if (property != null && property.CanWrite)
                        {
                            property.SetValue(window.DataContext, true);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                global::UniPlaySong.Common.GatedLogger.Get().Error(ex, "Error setting IsRestartRequired");
            }
        });

        // Finds the parent Window of a given element by walking up the visual tree.
        private static Window FindParentWindow(DependencyObject element)
        {
            while (element != null)
            {
                if (element is Window window)
                    return window;
                element = VisualTreeHelper.GetParent(element);
            }
            return null;
        }


        public IPlayniteAPI PlayniteApi => plugin.PlayniteApi;

        #region Quick Start

        private readonly Services.QuickStartService _quickStart = new Services.QuickStartService();

        public System.Collections.Generic.IEnumerable<Services.QuickStartProfile> FullscreenProfiles =>
            WithActiveFlag(Services.QuickStartProfiles.For(Services.QuickStartMode.Fullscreen));

        public System.Collections.Generic.IEnumerable<Services.QuickStartProfile> DesktopProfiles =>
            WithActiveFlag(Services.QuickStartProfiles.For(Services.QuickStartMode.Desktop));

        // Stamps IsActive before the list is bound, so the tile template can paint its accent rail.
        // Done here rather than in the catalogue because only the view model can see the live
        // settings; the catalogue is deliberately free of any settings dependency.
        private System.Collections.Generic.IEnumerable<Services.QuickStartProfile> WithActiveFlag(
            System.Collections.Generic.IEnumerable<Services.QuickStartProfile> profiles)
        {
            var activeId = Settings?.ActiveQuickStartProfile;
            var list = profiles.ToList();
            foreach (var p in list)
                p.IsActive = p.Id == activeId;
            return list;
        }

        // The two page-level checkboxes. Not persisted settings of their own — they are read from
        // the live settings so the page reflects reality when reopened, and written through on apply.
        public bool QuickStartInstalledOnly
        {
            get => Settings?.MusicOnlyForInstalledGames ?? false;
            set { if (Settings != null) Settings.MusicOnlyForInstalledGames = value; OnPropertyChanged(); }
        }

        public bool QuickStartPlayThroughGames
        {
            get => Settings?.RadioPlaysThroughGames ?? false;
            set { if (Settings != null) Settings.RadioPlaysThroughGames = value; OnPropertyChanged(); }
        }

        // Composes with every profile in both modes, so a checkbox rather than more tiles. Turns on
        // live effects with the HuddiniRehearsal preset — note this forces the NAudio backend.
        // Reads from the live settings rather than a plain field, like the other page checkboxes, so
        // it shows ticked when Live Effects are already on (e.g. after applying Huddini Showcase).
        public bool QuickStartAddReverb
        {
            get => Settings?.LiveEffectsEnabled ?? false;
            set { if (Settings != null) Settings.LiveEffectsEnabled = value; OnPropertyChanged(); }
        }

        // Derived from the real radio source, so reopening the page shows what is actually
        // configured. Writing it only swaps the source — it never turns radio on, because ticking a
        // source checkbox should not silently change what is playing; that is the Jukebox tile's job.
        public bool QuickStartUseSpotify
        {
            get => Settings?.RadioMusicSource == RadioMusicSource.Spotify;
            set
            {
                if (Settings != null)
                    Settings.RadioMusicSource = value ? RadioMusicSource.Spotify : RadioMusicSource.FullLibrary;
                OnPropertyChanged();
            }
        }

        private Services.JukeboxSource JukeboxSource =>
            QuickStartUseSpotify ? Services.JukeboxSource.Spotify : Services.JukeboxSource.Library;

        // "Hover Preview" / "Hover Preview (modified)" / "None yet" — tells the user what they are
        // actually running, which is the point of persisting the active profile at all.
        public string ActiveProfileLabel
        {
            get
            {
                var p = Services.QuickStartProfiles.ById(Settings?.ActiveQuickStartProfile);
                if (p == null) return "None applied yet";
                // The "— modified" suffix moved to ActiveProfileState, which is shown as a coloured
                // badge beside this; repeating it here would say the same thing twice.
                return $"{p.Name} ({p.Mode})";
            }
        }

        // Colour for the active-profile line, so the three states are distinguishable at a glance
        // rather than by reading to the end of the sentence. Exposed as a brush from the view model
        // instead of a XAML trigger on the label text, because the label is a composed string —
        // matching on it would break the moment a profile is renamed.
        //   grey  = no profile applied
        //   green = a profile is applied and its settings are intact
        //   amber = applied but something it owns has since been changed
        public System.Windows.Media.Brush ActiveProfileBrush
        {
            get
            {
                var p = Services.QuickStartProfiles.ById(Settings?.ActiveQuickStartProfile);
                if (p == null)
                    return new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromRgb(0x9A, 0xA0, 0xA6));

                var modified = _quickStart.IsModified(Settings, JukeboxSource, QuickStartInstalledOnly, QuickStartPlayThroughGames, QuickStartAddReverb);
                // Amber rather than red: a modified profile is a normal state — the user tuned
                // something afterwards — not an error to be alarmed by.
                return modified
                    ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE0, 0xA8, 0x30))
                    : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x5C, 0xB8, 0x5C));
            }
        }

        // Short status word shown beside the label, so the colour is not the only signal — colour
        // alone would be invisible to anyone who cannot distinguish the two.
        public string ActiveProfileState
        {
            get
            {
                var p = Services.QuickStartProfiles.ById(Settings?.ActiveQuickStartProfile);
                if (p == null) return string.Empty;
                return _quickStart.IsModified(Settings, JukeboxSource, QuickStartInstalledOnly, QuickStartPlayThroughGames, QuickStartAddReverb)
                    ? "MODIFIED"
                    : "ACTIVE";
            }
        }

        public bool CanUndoQuickStart => _quickStart.CanUndo;

        public ICommand ApplyQuickStartProfile => new Common.RelayCommand<object>((param) =>
        {
            var profile = param as Services.QuickStartProfile;
            if (profile == null) return;

            // Applying rewrites settings the user may have tuned by hand, so it asks first and
            // names what it will change.
            var confirm = PlayniteApi.Dialogs.ShowMessage(
                $"Apply the \"{profile.Name}\" profile?\n\n{profile.Summary}\n\n" +
                "This changes only the playback settings this profile covers — your volume, tool paths, " +
                "pause rules and effects are left as they are. You can undo it right after.",
                "Apply Quick Start profile",
                System.Windows.MessageBoxButton.YesNo);
            if (confirm != System.Windows.MessageBoxResult.Yes) return;

            if (_quickStart.Apply(Settings, profile, JukeboxSource, QuickStartInstalledOnly, QuickStartPlayThroughGames, QuickStartAddReverb))
                RefreshQuickStart();
        });

        public ICommand UndoQuickStart => new Common.RelayCommand<object>((a) =>
        {
            if (_quickStart.Undo(Settings)) RefreshQuickStart();
        });

        public bool CanRestoreQuickStartOriginal => _quickStart.HasBaseline(Settings);

        public ICommand RestoreQuickStartOriginal => new Common.RelayCommand<object>((a) =>
        {
            var confirm = PlayniteApi.Dialogs.ShowMessage(
                "Put the playback settings back to how they were before you applied a Quick Start profile?\n\n" +
                "No profile will be marked as active. This only affects the settings Quick Start can change — " +
                "your volume, tool paths, pause rules and effects are untouched either way.",
                "Reset to your settings",
                System.Windows.MessageBoxButton.YesNo);
            if (confirm != System.Windows.MessageBoxResult.Yes) return;

            if (_quickStart.RestoreOriginal(Settings)) RefreshQuickStart();
        });

        private void RefreshQuickStart()
        {
            OnPropertyChanged(nameof(ActiveProfileLabel));
            OnPropertyChanged(nameof(ActiveProfileBrush));
            OnPropertyChanged(nameof(ActiveProfileState));
            // Re-emit the lists so each tile's IsActive is recomputed and the accent rail moves.
            OnPropertyChanged(nameof(FullscreenProfiles));
            OnPropertyChanged(nameof(DesktopProfiles));
            OnPropertyChanged(nameof(CanUndoQuickStart));
            OnPropertyChanged(nameof(CanRestoreQuickStartOriginal));
            // All four checkboxes read from the live settings, so every one has to be re-read after
            // an apply, an undo or a reset — a profile may have changed any of them.
            OnPropertyChanged(nameof(QuickStartInstalledOnly));
            OnPropertyChanged(nameof(QuickStartPlayThroughGames));
            OnPropertyChanged(nameof(QuickStartUseSpotify));
            OnPropertyChanged(nameof(QuickStartAddReverb));
        }

        #endregion

        // Runtime plugin version, displayed on the About tab. Reads AssemblyInformationalVersion
        // (set by package_extension.ps1 from version.txt). Falls back to AssemblyVersion if
        // informational attribute is missing.
        public string PluginVersion
        {
            get
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                var infoAttr = (System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                    asm, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
                return infoAttr?.InformationalVersion ?? asm.GetName().Version?.ToString() ?? "unknown";
            }
        }

        // Bundled presets list for the ComboBox in settings UI
        public List<Services.BundledPresetInfo> BundledPresets => Services.BundledPresetService.GetPresets();

        // Bundled jingles list for the celebration sound ComboBox
        public List<Services.BundledJingleInfo> CelebrationJingles => Services.BundledJingleService.GetJingles();

        // Parallel list filtered to the "abandoned" category for the Abandoned-status sound picker
        public List<Services.BundledJingleInfo> AbandonedJingles => Services.BundledJingleService.GetAbandonedJingles();

        // Bundled "Default" achievement pack (Trophy Notif + Platinum) for the achievement sound pickers
        public List<Services.BundledJingleInfo> AchievementJingles => Services.BundledJingleService.GetAchievementJingles();

        public List<Services.BundledJingleInfo> ControlUpJingles => Services.BundledJingleService.GetControlUpJingles();

        // === External-audio exclusions ===
        // The setting stays a comma-joined string - UniPlaySong.cs splits it on ',' and
        // SettingsService's migration appends to it in the same form - so this is a view over it,
        // not a change of storage.

        public string NewExcludedApp
        {
            get => newExcludedApp;
            set { newExcludedApp = value; OnPropertyChanged(); }
        }
        private string newExcludedApp = string.Empty;

        public List<string> ExcludedApps => SplitExcluded(Settings?.ExternalAudioExcludedApps);

        private static List<string> SplitExcluded(string raw) =>
            (raw ?? string.Empty)
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .ToList();

        // Written back the way the migration writes it, so both agree on the format.
        private void WriteExcluded(IEnumerable<string> apps)
        {
            Settings.ExternalAudioExcludedApps = string.Join(", ", apps);
            OnPropertyChanged(nameof(ExcludedApps));
        }

        public ICommand AddExcludedAppCommand => new Common.RelayCommand(() =>
        {
            // Accept a pasted "obs64, obs32" as readily as a single name, drop any .exe the user
            // copied from Task Manager, and ignore duplicates rather than silently listing one twice.
            var candidates = SplitExcluded(NewExcludedApp)
                .Select(x => x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? x.Substring(0, x.Length - 4) : x)
                .Where(x => x.Length > 0);

            var apps = ExcludedApps;
            var seen = new HashSet<string>(apps, StringComparer.OrdinalIgnoreCase);
            bool added = false;
            foreach (var c in candidates)
            {
                if (seen.Add(c)) { apps.Add(c); added = true; }
            }
            if (added) WriteExcluded(apps);
            NewExcludedApp = string.Empty;
        });

        public ICommand RemoveExcludedAppCommand => new Common.RelayCommand<object>(app =>
        {
            var name = app?.ToString();
            if (string.IsNullOrEmpty(name)) return;
            WriteExcluded(ExcludedApps.Where(x => !string.Equals(x, name, StringComparison.OrdinalIgnoreCase)));
        });

        // SDL2 output buffer choices for the Experimental tab.
        public List<AudioBufferOption> AudioBufferOptions => AudioBufferOption.All;

        // Plays a sound preview on one reused MediaPlayer, which keeps the Media Foundation session warm so only the
        // first preview pays the ~1-2s cold start. Play() is gated on MediaOpened — Open is async, so playing
        // immediately can replay the previously loaded file.
        private void PlayPreview(string filePath)
        {
            // Same level the sound will actually play at, from the one rule both playback paths use.
            _previewVolume = Services.JingleService.JingleLevel(Settings);
            ++_previewGen;

            // Handler registered once and reused; it reads the fields (_previewGen/_previewVolume),
            // NOT closure-captured locals — so every click's Open is honored, not just the first.
            if (_jinglePreviewPlayer == null)
            {
                _jinglePreviewPlayer = new MediaPlayer();
                _jinglePreviewPlayer.MediaOpened += (s, e) =>
                {
                    // Play only if no newer preview click has happened since this Open was issued.
                    if (_previewOpenGen == _previewGen)
                    {
                        _jinglePreviewPlayer.Volume = _previewVolume;
                        _jinglePreviewPlayer.Position = TimeSpan.Zero;
                        _jinglePreviewPlayer.Play();
                    }
                };
            }

            _previewOpenGen = _previewGen;
            try { _jinglePreviewPlayer.Stop(); } catch { }

            // Close() before Open() — without it, previewing the SAME file twice is silent.
            // MediaPlayer.Open only raises MediaOpened when the source actually changes, so
            // re-opening an identical URI is a no-op: the handler above never runs, and nothing
            // plays. Close() drops the current source so the next Open is always a real change.
            try { _jinglePreviewPlayer.Close(); } catch { }
            _jinglePreviewPlayer.Open(new Uri(filePath));
        }

        // One row of the per-rarity table. The rows stay live under every pack, so each has to say
        // where its sound is actually coming from - which is the pack chain's answer, not just the
        // custom path the user may or may not have set.
        public class RarityRow
        {
            public string Rarity { get; set; }        // "common" ... "capstone", the command parameter
            public string Display { get; set; }       // "Common", "Ultra-Rare"
            public string BadgePath { get; set; }
            public string SourceText { get; set; }    // "PA Starter Pack - chime_01.wav"
            public bool IsOverridden { get; set; }    // true when this row resolves to the user's own file
        }

        private static readonly (string Key, string Display, string Badge)[] RarityOrder =
        {
            ("common",    "Common",     "bronze"),
            ("uncommon",  "Uncommon",   "silver"),
            ("rare",      "Rare",       "gold"),
            ("ultrarare", "Ultra-Rare", "platinum"),
            ("hidden",    "Hidden",     "hidden"),
            ("capstone",  "Capstone",   "perfect"),
        };

        public List<RarityRow> RarityRows => RarityOrder.Select(r => new RarityRow
        {
            Rarity = r.Key,
            Display = r.Display,
            BadgePath = Services.BundledImageService.GetAchievementBadgePath(r.Badge),
            SourceText = DescribeRaritySource(r.Key),
            IsOverridden = IsRarityOverridden(r.Key),
        }).ToList();

        // True only when this rarity resolves to a file the user picked. A custom path that is blank
        // or missing on disk falls through to the PA Starter Pack, so it is not an override.
        private bool IsRarityOverridden(string rarity)
        {
            if (Settings?.AchievementSoundPack != AchievementSoundPack.Custom) return false;
            var custom = GetRarityAchievementSoundPath(rarity);
            return !string.IsNullOrWhiteSpace(custom) && File.Exists(custom);
        }

        // What this rarity will actually play, named the way the user would name it. Mirrors the
        // resolution order in JingleService.ResolveAchievementRarityPath, including its silent
        // fallbacks - a theme missing a rarity, or a custom path pointing at a deleted file, both
        // land on the PA Starter Pack, and the row has to admit that rather than claim otherwise.
        private string DescribeRaritySource(string rarity)
        {
            // GetPAStarterPackPath comes back empty until BundledJingleService has been initialised,
            // so name the pack without a dangling filename rather than printing "PA Starter Pack - ".
            var starterFile = System.IO.Path.GetFileName(
                Services.BundledJingleService.GetPAStarterPackPath(rarity) ?? string.Empty);
            var starter = string.IsNullOrEmpty(starterFile)
                ? "PA Starter Pack"
                : "PA Starter Pack - " + starterFile;

            switch (Settings?.AchievementSoundPack)
            {
                case AchievementSoundPack.Theme:
                    var themePath = Common.PlayniteThemeHelper.FindThemeAchievementSound(rarity);
                    return !string.IsNullOrEmpty(themePath)
                        ? "Active theme - " + System.IO.Path.GetFileName(themePath)
                        : starter + " (theme has no sound for this rarity)";

                case AchievementSoundPack.Custom:
                    var custom = GetRarityAchievementSoundPath(rarity);
                    if (string.IsNullOrWhiteSpace(custom))
                        return starter + " (no file picked yet)";
                    if (!File.Exists(custom))
                        return starter + " (your file is missing)";
                    return "Your file - " + System.IO.Path.GetFileName(custom);

                default:
                    return starter;
            }
        }

        // Every row's text depends on the pack and on all six custom paths, so any of them changing
        // reprints the table.
        private void RefreshRarityRows() => OnPropertyChanged(nameof(RarityRows));

        // Status line for the Theme pack: how many of the six rarities the active theme provides.
        public string ThemeAchievementStatus =>
            $"Active theme provides {Common.PlayniteThemeHelper.CountThemeAchievementSounds()}/6 rarity sounds (audio/Achievements/{{rarity}}.wav). Missing rarities use the PA Starter Pack.";

        // === Active Theme UPS Audio status surface ===
        // Bound by the Active Theme Music section in the Playback tab. Recomputed on demand
        // when the user opens the settings page or clicks the radio button.

        private Common.ActiveThemeStatusInfo _activeThemeStatus;
        public Common.ActiveThemeStatusInfo ActiveThemeStatus
        {
            get
            {
                if (_activeThemeStatus == null)
                    _activeThemeStatus = Common.PlayniteThemeHelper.GetActiveThemeStatus();
                return _activeThemeStatus;
            }
        }

        // Per-state visibility flags so XAML DataTriggers can show the right panel. A theme pick or pack music plays
        // instead of UPS_BackgroundAudio, so its card replaces the first three.
        public bool IsActiveThemeReady => ActiveThemeStatus.Status == Common.ActiveThemeUpsStatus.Ready && !HasThemeMusicOverride;
        public bool IsActiveThemeCanBeCreated => ActiveThemeStatus.Status == Common.ActiveThemeUpsStatus.CanBeCreated && !HasThemeMusicOverride;
        public bool IsActiveThemeUnsupported => ActiveThemeStatus.Status == Common.ActiveThemeUpsStatus.Unsupported && !HasThemeMusicOverride;

        // What plays instead of UPS_BackgroundAudio.*, first match wins as in playback: the theme's pick through the
        // thememusic URI, then a theme pack's UPS_ThemePackBGAudio*.*. Either can be left behind by an uninstalled theme
        // plugin, so the card's button hands the theme its own music back: a pick is dropped from settings (applies on
        // Save); pack files go to the Recycle Bin at once (restorable, and re-applying the pack copies them back).
        private string _themeMusicPick;
        private string _themeMusicPack;
        public bool HasThemeMusicOverride => _themeMusicPick != null || _themeMusicPack != null;
        public string ThemeMusicOverrideLabel => _themeMusicPick != null ? "Chosen in your theme: " : "From a theme pack: ";
        public string ThemeMusicOverrideFileName => System.IO.Path.GetFileName(_themeMusicPick ?? _themeMusicPack ?? string.Empty);
        public bool IsThemeMusicFromPack => _themeMusicPick == null && _themeMusicPack != null;

        public ICommand ThemeMusicOverrideCommand => new Common.RelayCommand<object>(async (a) =>
        {
            if (_themeMusicPick != null)
            {
                // Into the dialog's settings: applies on Save and is undone by Cancel, like any other setting
                var themeId = Common.PlayniteThemeHelper.GetActiveFullscreenThemeId();
                var remaining = new Dictionary<string, string>(Settings.ThemeMusicOverrides);
                if (themeId != null) remaining.Remove(themeId);
                Settings.ThemeMusicOverrides = remaining;
                RefreshActiveThemeStatus();
            }
            else if (_themeMusicPack != null)
            {
                // Every pack file, not just the playing one: removing only the newest would surface an older one
                foreach (var file in Common.PlayniteThemeHelper.PackAudioFiles(System.IO.Path.GetDirectoryName(_themeMusicPack)))
                    await Services.SongRecycler.RecycleAsync(file, false, null, m => Common.GatedLogger.Get()?.Warn(m));
                RefreshActiveThemeStatus();
            }
        });

        public ICommand OpenThemePackFileCommand => new Common.RelayCommand<object>((a) =>
        {
            if (_themeMusicPack != null)
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{_themeMusicPack}\"");
        });
        public bool IsActiveThemeNotApplicable => ActiveThemeStatus.Status == Common.ActiveThemeUpsStatus.NotApplicable;

        // Result of the most recent copy attempt, surfaced inline below the button
        private string _activeThemeCopyResultMessage;
        public string ActiveThemeCopyResultMessage
        {
            get => _activeThemeCopyResultMessage;
            set { _activeThemeCopyResultMessage = value; OnPropertyChanged(); }
        }

        private bool _activeThemeCopyResultIsError;
        public bool ActiveThemeCopyResultIsError
        {
            get => _activeThemeCopyResultIsError;
            set { _activeThemeCopyResultIsError = value; OnPropertyChanged(); }
        }

        // Re-runs the active-theme scan. Call after the user changes their fullscreen theme
        // or after a successful copy.
        public void RefreshActiveThemeStatus()
        {
            Common.PlayniteThemeHelper.InvalidateCache();
            _activeThemeStatus = null;
            _themeMusicPick = Common.PlayniteThemeHelper.FindActiveThemePick(Settings?.ThemeMusicOverrides);
            _themeMusicPack = Common.PlayniteThemeHelper.FindActiveThemePackAudioFile();
            OnPropertyChanged(nameof(HasThemeMusicOverride));
            OnPropertyChanged(nameof(ThemeMusicOverrideLabel));
            OnPropertyChanged(nameof(ThemeMusicOverrideFileName));
            OnPropertyChanged(nameof(IsThemeMusicFromPack));
            OnPropertyChanged(nameof(ActiveThemeStatus));
            OnPropertyChanged(nameof(IsActiveThemeReady));
            OnPropertyChanged(nameof(IsActiveThemeCanBeCreated));
            OnPropertyChanged(nameof(IsActiveThemeUnsupported));
            OnPropertyChanged(nameof(IsActiveThemeNotApplicable));
        }

        // One-click helper that copies the active theme's background.* to UPS_BackgroundAudio.*
        // in the same folder. Surfaced as a button in the "CanBeCreated" state.
        public ICommand CreateUpsAudioFromBackgroundCommand => new Common.RelayCommand<object>((a) =>
        {
            var result = Common.PlayniteThemeHelper.CreateUpsAudioFromBackground();
            if (result.Success)
            {
                ActiveThemeCopyResultIsError = false;
                ActiveThemeCopyResultMessage = $"Created: {System.IO.Path.GetFileName(result.TargetPath)}";
            }
            else
            {
                ActiveThemeCopyResultIsError = true;
                ActiveThemeCopyResultMessage = $"Copy failed: {result.ErrorMessage}";
            }
            RefreshActiveThemeStatus();
        });

        // Deep-clones current settings via JSON roundtrip, then applies the update.
        // The roundtrip preserves every property, including ones added later.
        private UniPlaySongSettings CreateSettingsWithUpdate(Action<UniPlaySongSettings> updateAction)
        {
            if (settings == null)
            {
                return new UniPlaySongSettings();
            }

            var json = Newtonsoft.Json.JsonConvert.SerializeObject(settings);
            var newSettings = Newtonsoft.Json.JsonConvert.DeserializeObject<UniPlaySongSettings>(json);

            updateAction(newSettings);
            return newSettings;
        }

        // Reset for a whole left-rail group. The strip template supplies the group name from the
        // inner TabControl's Tag, so there is one button per group rather than one per page — and
        // the values come from SettingsResetService, which reads them off a pristine settings
        // object instead of restating them.
        public ICommand ResetGroupCommand => new Common.RelayCommand<object>((param) =>
        {
            var group = param as string;
            if (string.IsNullOrEmpty(group)) return;

            var confirm = PlayniteApi.Dialogs.ShowMessage(
                $"Reset all {group} settings to their defaults?",
                $"Reset {group}",
                MessageBoxButton.YesNo);
            if (confirm != MessageBoxResult.Yes) return;

            SettingsResetService.ResetGroup(Settings, group);
        });

        public ICommand BrowseForYtDlpFile => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var filePath = PlayniteApi.Dialogs.SelectFile("yt-dlp|yt-dlp.exe");
                    if (!string.IsNullOrWhiteSpace(filePath))
                    {
                        Settings = CreateSettingsWithUpdate(s => s.YtDlpPath = filePath);
                        // Re-run validation so the new path gets the version-probe + status update.
                        UpdateToolValidation();
                    }
                },
                context: "selecting yt-dlp file",
                showUserMessage: true
            );
        });

        public ICommand UpdateYtDlp => new Common.RelayCommand<object>(async (a) =>
        {
            var path = Settings?.YtDlpPath;
            CanUpdateYtDlp = false;
            YtDlpStatus = "Updating…";
            YtDlpStatusBrush = Brushes.Gray;

            var failure = await System.Threading.Tasks.Task.Run(() => Downloaders.YtDlpTool.Update(path));

            UpdateToolValidation(); // shows the version now installed, and allows another try
            if (failure != null)
                PlayniteApi.Dialogs.ShowErrorMessage($"yt-dlp couldn't be updated.\n\n{failure}", "UniPlaySong");
        });

        public ICommand BrowseForFFmpegFile => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var filePath = PlayniteApi.Dialogs.SelectFile("ffmpeg|ffmpeg.exe");
                    if (!string.IsNullOrWhiteSpace(filePath))
                    {
                        Settings = CreateSettingsWithUpdate(s => s.FFmpegPath = filePath);
                        UpdateToolValidation();
                    }
                },
                context: "selecting FFmpeg file",
                showUserMessage: true
            );
        });


        public ICommand BrowseForCookiesFile => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var filePath = PlayniteApi.Dialogs.SelectFile("Cookies file|cookies.txt|All files|*.*");
                    if (!string.IsNullOrWhiteSpace(filePath))
                    {
                        Settings = CreateSettingsWithUpdate(s => s.CustomCookiesFilePath = filePath);
                    }
                },
                context: "selecting cookies file",
                showUserMessage: true
            );
        });

        public ICommand BrowseForDefaultMusicFile => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog
                    {
                        Filter = "Audio Files|*.mp3;*.wav;*.flac;*.wma;*.aif;*.m4a;*.aac;*.mid"
                    };

                    // Open to the default music folder if it exists
                    var defaultMusicDir = Path.Combine(
                        PlayniteApi.Paths.ExtensionsDataPath,
                        Constants.ExtensionFolderName,
                        Constants.DefaultMusicFolderName);
                    if (Directory.Exists(defaultMusicDir))
                    {
                        dialog.InitialDirectory = defaultMusicDir;
                    }

                    if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
                    {
                        Settings = CreateSettingsWithUpdate(s => s.DefaultMusicPath = dialog.FileName);
                    }
                },
                context: "selecting default music file",
                showUserMessage: true
            );
        });

        public ICommand DownloadDefaultMusic => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var downloadService = plugin.GetDownloadDialogService();
                    if (downloadService == null)
                    {
                        throw new InvalidOperationException("Download service not available. Please check extension settings.");
                    }

                    // Determine download path - use current DefaultMusicPath if set, otherwise use default directory
                    string downloadPath = Settings.DefaultMusicPath;
                    
                    if (string.IsNullOrWhiteSpace(downloadPath))
                    {
                    // Use a default location in extension data path
                    var extensionDataPath = PlayniteApi.Paths.ExtensionsDataPath;
                    var defaultMusicDir = Path.Combine(extensionDataPath, Constants.ExtensionFolderName, Constants.DefaultMusicFolderName);
                    Directory.CreateDirectory(defaultMusicDir);
                    downloadPath = defaultMusicDir; // Will be set to full file path after download
                    }
                    else if (File.Exists(downloadPath))
                    {
                        // If it's a file path, use the directory instead (will create new filename)
                        downloadPath = Path.GetDirectoryName(downloadPath);
                    }
                    // If it's a directory, keep it as is

                    // Show download dialog
                    var success = downloadService.ShowDefaultMusicDownloadDialog(downloadPath);
                    
                    if (success)
                    {
                        // Update DefaultMusicPath if download was successful
                        // Find the most recently downloaded file in the directory
                        if (Directory.Exists(downloadPath))
                        {
                            var files = Directory.GetFiles(downloadPath, "*.mp3")
                                .OrderByDescending(f => new FileInfo(f).LastWriteTime)
                                .ToList();
                            
                            if (files.Count > 0)
                            {
                                Settings = CreateSettingsWithUpdate(s => s.DefaultMusicPath = files[0]); // Use most recent download
                            }
                        }
                    }
                },
                context: "downloading default music",
                showUserMessage: true
            );
        });

        // Custom Folder lists: Add picks a folder and appends it (the setting drops a repeat); Remove takes the row's
        // folder. Always a new list, so the saved settings compare as changed and the music reloads.
        public ICommand AddDefaultMusicFolder => new Common.RelayCommand<object>((a) =>
            AddFolder(s => s.DefaultMusicFolderPaths, (s, v) => s.DefaultMusicFolderPaths = v, "adding a default music folder"));

        public ICommand RemoveDefaultMusicFolder => new Common.RelayCommand<object>((a) =>
            RemoveFolder(a as string, s => s.DefaultMusicFolderPaths, (s, v) => s.DefaultMusicFolderPaths = v), a => a is string);

        public ICommand AddRadioCustomFolder => new Common.RelayCommand<object>((a) =>
            AddFolder(s => s.RadioCustomFolderPaths, (s, v) => s.RadioCustomFolderPaths = v, "adding a radio custom folder"));

        public ICommand RemoveRadioCustomFolder => new Common.RelayCommand<object>((a) =>
            RemoveFolder(a as string, s => s.RadioCustomFolderPaths, (s, v) => s.RadioCustomFolderPaths = v), a => a is string);

        private void AddFolder(Func<UniPlaySongSettings, List<string>> get, Action<UniPlaySongSettings, List<string>> set, string context)
        {
            plugin.GetErrorHandlerService()?.Try(
                () =>
                {
                    var selectedFolder = PlayniteApi.Dialogs.SelectFolder();
                    if (!string.IsNullOrWhiteSpace(selectedFolder))
                        Settings = CreateSettingsWithUpdate(s => set(s, new List<string>(get(s)) { selectedFolder }));
                },
                context: context,
                showUserMessage: true
            );
        }

        private void RemoveFolder(string folder, Func<UniPlaySongSettings, List<string>> get, Action<UniPlaySongSettings, List<string>> set)
        {
            if (string.IsNullOrEmpty(folder)) return;
            Settings = CreateSettingsWithUpdate(s => set(s, get(s).Where(f => !string.Equals(f, folder, StringComparison.OrdinalIgnoreCase)).ToList()));
        }

        public ICommand SelectRotationGames => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var fileService = plugin.GetFileService();
                    var gamesWithMusic = PlayniteApi.Database.Games
                        .Where(g => fileService?.HasMusic(g) == true)
                        .OrderBy(g => g.Name)
                        .ToList();

                    var dialog = new Views.GameSelectionDialog(gamesWithMusic, Settings.CustomRotationGameIds);
                    if (dialog.ShowDialog() == true)
                    {
                        Settings = CreateSettingsWithUpdate(s => s.CustomRotationGameIds = dialog.SelectedGameIds);
                        OnPropertyChanged(nameof(RotationGameNames));
                        OnPropertyChanged(nameof(RotationGameCountText));
                    }
                },
                context: "selecting rotation games",
                showUserMessage: true
            );
        });

        public string RotationGameCountText =>
            $"{Settings?.CustomRotationGameIds?.Count ?? 0} game(s) selected";

        public List<string> RotationGameNames => GameNames(Settings?.CustomRotationGameIds);

        private List<string> GameNames(List<Guid> ids) =>
            ids?
                .Select(id => PlayniteApi.Database.Games[id]?.Name)
                .Where(n => n != null)
                .OrderBy(n => n)
                .ToList() ?? new List<string>();

        public ICommand SelectRadioPlayThroughGames => new Common.RelayCommand<object>((a) =>
        {
            plugin.GetErrorHandlerService()?.Try(
                () =>
                {
                    // Every game, not only those with music: the radio is what plays
                    var games = PlayniteApi.Database.Games.OrderBy(g => g.Name).ToList();
                    var dialog = new Views.GameSelectionDialog(games, Settings.RadioPlayThroughGameIds,
                        "Select Games for Radio Mode", "Select the games Radio Mode keeps playing in");
                    if (dialog.ShowDialog() == true)
                    {
                        Settings = CreateSettingsWithUpdate(s => s.RadioPlayThroughGameIds = dialog.SelectedGameIds);
                        RefreshRadioPlayThroughGames();
                    }
                },
                context: "selecting radio play-through games",
                showUserMessage: true
            );
        });

        public List<string> RadioPlayThroughGameNames => GameNames(Settings?.RadioPlayThroughGameIds);

        // Counts the names shown, so a game since removed from the library isn't counted
        public string RadioPlayThroughGameCountText => $"{RadioPlayThroughGameNames.Count} game(s) selected";

        private void RefreshRadioPlayThroughGames()
        {
            OnPropertyChanged(nameof(RadioPlayThroughGameNames));
            OnPropertyChanged(nameof(RadioPlayThroughGameCountText));
        }

        // Builds a map of CompletionStatus.Id → total song count across all games with that status.
        private Dictionary<Guid, int> BuildStatusSongCounts()
        {
            var fileService = plugin.GetFileService();
            var counts = new Dictionary<Guid, int>();
            if (fileService == null) return counts;
            foreach (var game in PlayniteApi.Database.Games)
            {
                var statusId = game.CompletionStatusId;
                var songCount = fileService.GetAvailableSongs(game).Count;
                if (songCount > 0)
                {
                    if (counts.ContainsKey(statusId))
                        counts[statusId] += songCount;
                    else
                        counts[statusId] = songCount;
                }
            }
            return counts;
        }

        public ICommand SelectNostalgiaStatusesCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var allStatuses = PlayniteApi.Database.CompletionStatuses
                        .OrderBy(s => s.Name)
                        .ToList();
                    var currentIds = Settings?.NostalgiaStatusIds ?? new List<Guid>();
                    var songCounts = BuildStatusSongCounts();

                    var dialog = new Views.CompletionStatusSelectionDialog(allStatuses, currentIds, songCounts);
                    if (dialog.ShowDialog() == true)
                    {
                        Settings = CreateSettingsWithUpdate(s => s.NostalgiaStatusIds = dialog.SelectedStatusIds);
                        OnPropertyChanged(nameof(NostalgiaStatusSummary));
                    }
                },
                context: "selecting Nostalgia Mode statuses",
                showUserMessage: true
            );
        });

        // Builds "StatusName (N songs)" labels for selected status IDs.
        private string BuildStatusSummary(List<Guid> ids)
        {
            if (ids == null || ids.Count == 0)
                return "No statuses selected";
            var counts = BuildStatusSongCounts();
            var parts = ids
                .Select(id =>
                {
                    var name = PlayniteApi.Database.CompletionStatuses.FirstOrDefault(s => s.Id == id)?.Name;
                    if (name == null) return null;
                    return counts.TryGetValue(id, out var n) ? $"{name} ({n} song{(n == 1 ? "" : "s")})" : name;
                })
                .Where(p => p != null)
                .OrderBy(p => p)
                .ToList();
            return parts.Count > 0 ? string.Join(", ", parts) : "No statuses selected";
        }

        public string NostalgiaStatusSummary
        {
            get => BuildStatusSummary(Settings?.NostalgiaStatusIds);
        }

        public ICommand SelectDefaultMusicStatusPoolCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var allStatuses = PlayniteApi.Database.CompletionStatuses
                        .OrderBy(s => s.Name)
                        .ToList();
                    var currentIds = Settings?.DefaultMusicStatusPoolIds ?? new List<Guid>();
                    var songCounts = BuildStatusSongCounts();

                    var dialog = new Views.CompletionStatusSelectionDialog(allStatuses, currentIds, songCounts);
                    if (dialog.ShowDialog() == true)
                    {
                        Settings = CreateSettingsWithUpdate(s => s.DefaultMusicStatusPoolIds = dialog.SelectedStatusIds);
                        OnPropertyChanged(nameof(DefaultMusicStatusPoolSummary));
                    }
                },
                context: "selecting Nostalgia Playlist Mode statuses",
                showUserMessage: true
            );
        });

        public string DefaultMusicStatusPoolSummary
        {
            get => BuildStatusSummary(Settings?.DefaultMusicStatusPoolIds);
        }

        // --- Game Property Filter commands and summaries ---

        public ICommand SelectGamePropFilterPlatformsCommand => new Common.RelayCommand<object>((a) =>
        {
            plugin.GetErrorHandlerService()?.Try(() =>
            {
                var items = PlayniteApi.Database.Platforms
                    .Select(p => (p.Id, p.Name ?? "(Unknown)"))
                    .Where(p => !string.IsNullOrWhiteSpace(p.Item2));
                var dialog = new Views.GenericItemSelectionDialog(
                    "Select Platforms",
                    "Only play game-specific music for games on these platforms:",
                    items,
                    Settings?.GamePropFilterPlatformIds ?? new List<Guid>());
                if (dialog.ShowDialog() == true)
                {
                    Settings = CreateSettingsWithUpdate(s => s.GamePropFilterPlatformIds = dialog.SelectedIds);
                    OnPropertyChanged(nameof(GamePropFilterPlatformSummary));
                }
            }, context: "selecting Game Property Filter platforms", showUserMessage: true);
        });

        public ICommand SelectGamePropFilterGenresCommand => new Common.RelayCommand<object>((a) =>
        {
            plugin.GetErrorHandlerService()?.Try(() =>
            {
                var items = PlayniteApi.Database.Genres
                    .Select(g => (g.Id, g.Name ?? "(Unknown)"))
                    .Where(g => !string.IsNullOrWhiteSpace(g.Item2));
                var dialog = new Views.GenericItemSelectionDialog(
                    "Select Genres",
                    "Only play game-specific music for games in these genres:",
                    items,
                    Settings?.GamePropFilterGenreIds ?? new List<Guid>());
                if (dialog.ShowDialog() == true)
                {
                    Settings = CreateSettingsWithUpdate(s => s.GamePropFilterGenreIds = dialog.SelectedIds);
                    OnPropertyChanged(nameof(GamePropFilterGenreSummary));
                }
            }, context: "selecting Game Property Filter genres", showUserMessage: true);
        });

        public ICommand SelectGamePropFilterSourcesCommand => new Common.RelayCommand<object>((a) =>
        {
            plugin.GetErrorHandlerService()?.Try(() =>
            {
                var items = PlayniteApi.Database.Sources
                    .Select(s => (s.Id, s.Name ?? "(Unknown)"))
                    .Where(s => !string.IsNullOrWhiteSpace(s.Item2));
                var dialog = new Views.GenericItemSelectionDialog(
                    "Select Sources",
                    "Only play game-specific music for games from these sources:",
                    items,
                    Settings?.GamePropFilterSourceIds ?? new List<Guid>());
                if (dialog.ShowDialog() == true)
                {
                    Settings = CreateSettingsWithUpdate(s => s.GamePropFilterSourceIds = dialog.SelectedIds);
                    OnPropertyChanged(nameof(GamePropFilterSourceSummary));
                }
            }, context: "selecting Game Property Filter sources", showUserMessage: true);
        });

        private string BuildNameSummary(List<Guid> ids, Func<Guid, string> resolveName, string noneText)
        {
            if (ids == null || ids.Count == 0) return noneText;
            var names = ids
                .Select(id => resolveName(id))
                .Where(n => n != null)
                .OrderBy(n => n)
                .ToList();
            return names.Count > 0 ? string.Join(", ", names) : noneText;
        }

        public string GamePropFilterPlatformSummary =>
            BuildNameSummary(
                Settings?.GamePropFilterPlatformIds,
                id => PlayniteApi.Database.Platforms.FirstOrDefault(p => p.Id == id)?.Name,
                "No platforms selected");

        public string GamePropFilterGenreSummary =>
            BuildNameSummary(
                Settings?.GamePropFilterGenreIds,
                id => PlayniteApi.Database.Genres.FirstOrDefault(g => g.Id == id)?.Name,
                "No genres selected");

        public string GamePropFilterSourceSummary =>
            BuildNameSummary(
                Settings?.GamePropFilterSourceIds,
                id => PlayniteApi.Database.Sources.FirstOrDefault(s => s.Id == id)?.Name,
                "No sources selected");

        public ICommand NormalizeAllMusicCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    plugin.NormalizeAllMusicFiles();
                },
                context: "normalizing all music files",
                showUserMessage: true
            );
        });

        public ICommand FindSongsNotNormalizedCommand => new Common.RelayCommand<object>((a) =>
        {
            plugin.GetErrorHandlerService()?.Try(
                () => plugin.FindSongsNotNormalized(),
                context: "checking for songs that aren't normalized",
                showUserMessage: true
            );
        });

        public ICommand TrimAllMusicCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    plugin.TrimAllMusicFiles();
                },
                context: "trimming all music files",
                showUserMessage: true
            );
        });

        public ICommand ConvertAllMusicCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    plugin.ConvertAllMusicFiles();
                },
                context: "converting all music files",
                showUserMessage: true
            );
        });

        public ICommand CreateMissingMusicFoldersCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    int created = plugin.CreateMissingMusicFolders();
                    plugin.PlayniteApi.Dialogs.ShowMessage(
                        created == 0
                            ? "All games already have a music folder."
                            : $"Created {created} music folder{(created == 1 ? "" : "s")}.",
                        "UniPlaySong");
                },
                context: "creating missing music folders",
                showUserMessage: true
            );
        });

        public ICommand OpenGameIndexCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var indexPath = plugin.GetGameIndexPath();
                    if (System.IO.File.Exists(indexPath))
                    {
                        System.Diagnostics.Process.Start(indexPath);
                    }
                    else
                    {
                        plugin.PlayniteApi.Dialogs.ShowMessage(
                            "No game index found. Run 'Create Folders for All Games' first to generate it.",
                            "UniPlaySong");
                    }
                },
                context: "opening game index",
                showUserMessage: true
            );
        });

        public ICommand RestoreNormalizedFilesCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var result = plugin.PlayniteApi.Dialogs.ShowMessage(
                        "This will restore original files from the PreservedOriginals folder.\n\n" +
                        "Normalized files (files with normalization suffix) will be deleted and original files will be moved back to your game music folders.\n\n" +
                        "Note: This only works if files were preserved (space saver mode was disabled). Files normalized with space saver mode cannot be restored.\n\n" +
                        "Do you want to restore all original files?",
                        "Restore Original Files",
                        System.Windows.MessageBoxButton.YesNo);
                    
                    if (result == System.Windows.MessageBoxResult.Yes)
                    {
                        plugin.RestoreNormalizedFiles();
                    }
                },
                context: "deleting normalized files",
                showUserMessage: true
            );
        });

        public ICommand DeletePreservedOriginalsCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var result = plugin.PlayniteApi.Dialogs.ShowMessage(
                        "⚠️ WARNING: This will permanently delete ALL files in the PreservedOriginals folder!\n\n" +
                        "This action cannot be undone. All preserved original files will be lost.\n\n" +
                        "This is useful for freeing up disk space after you've confirmed your normalized files work correctly.\n\n" +
                        "Are you absolutely sure you want to delete all preserved originals?",
                        "Delete Preserved Originals",
                        System.Windows.MessageBoxButton.YesNo);

                    if (result == System.Windows.MessageBoxResult.Yes)
                    {
                        plugin.DeletePreservedOriginals();
                    }
                },
                context: "deleting preserved originals",
                showUserMessage: true
            );
        });

        public ICommand OpenPreservedOriginalsFolderCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    // Use the same path as normalization/trim services: ConfigurationPath + ExtraMetadata + UniPlaySong + PreservedOriginals
                    var preservedOriginalsPath = Path.Combine(Constants.ExtensionDataPath(PlayniteApi.Paths.ConfigurationPath), Constants.PreservedOriginalsFolderName);

                    if (!Directory.Exists(preservedOriginalsPath))
                    {
                        Directory.CreateDirectory(preservedOriginalsPath);
                    }

                    Common.ShellHelper.OpenFolderInExplorer(preservedOriginalsPath);
                },
                context: "opening preserved originals folder",
                showUserMessage: true
            );
        });

        public ICommand OpenLogFolderCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var extensionFolder = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                    if (!string.IsNullOrEmpty(extensionFolder) && Directory.Exists(extensionFolder))
                    {
                        Common.ShellHelper.OpenFolderInExplorer(extensionFolder);
                    }
                    else
                    {
                        PlayniteApi.Dialogs.ShowMessage("Could not find the UniPlaySong extension folder.", "UniPlaySong");
                    }
                },
                context: "opening log folder",
                showUserMessage: true
            );
        });

        public ICommand ResetDynamicColorCacheCommand => new Common.RelayCommand<object>((a) =>
        {
            var cache = plugin.GetDynamicColorCache();
            if (cache != null)
            {
                cache.Clear();
                PlayniteApi.Dialogs.ShowMessage("Dynamic color cache cleared. Colors will re-sample from game artwork on next selection.", "UniPlaySong");
            }
        });

        public ICommand ResetDynamicTuningCommand => new Common.RelayCommand<object>((a) =>
        {
            Settings.DynMinBrightnessBottom = 200;
            Settings.DynMinBrightnessTop = 150;
            Settings.DynMinSatBottom = 30;
            Settings.DynMinSatTop = 35;
        });

        public ICommand BrowseCelebrationSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Audio Files|*.wav;*.mp3;*.ogg;*.flac|WAV Files (recommended)|*.wav|All Files|*.*"
            };

            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
            {
                Settings.CelebrationSoundPath = dialog.FileName;
                Settings.CelebrationSoundType = CelebrationSoundType.CustomFile;
            }
        });

        public ICommand BrowseAbandonedSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Audio Files|*.wav;*.mp3;*.ogg;*.flac|WAV Files (recommended)|*.wav|All Files|*.*"
            };

            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
            {
                Settings.AbandonedSoundPath = dialog.FileName;
                Settings.AbandonedSoundType = CelebrationSoundType.CustomFile;
            }
        });

        public ICommand BrowseAchievementSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Audio Files|*.wav;*.mp3;*.ogg;*.flac|WAV Files (recommended)|*.wav|All Files|*.*"
            };

            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
            {
                Settings.AchievementSoundPath = dialog.FileName;
                Settings.AchievementSoundType = CelebrationSoundType.CustomFile;
            }
        });

        // Picker for the optional Spotify.exe / shortcut path (Experimental → Auto-launch Spotify).
        public ICommand BrowseSpotifyExeCommand => new Common.RelayCommand<object>((a) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Spotify (Spotify.exe or shortcut)|Spotify.exe;*.lnk|Executables|*.exe|Shortcuts|*.lnk|All Files|*.*"
            };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
            {
                Settings.SpotifyExePath = dialog.FileName;
            }
        });

        // Previews the master BUNDLED JINGLE (the picker's selection) — independent of which sound-type
        // radio is active, so the jingle row's Preview always previews the jingle.
        public ICommand PreviewAchievementSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            try
            {
                var fileToPlay = Services.BundledJingleService.ResolveJinglePath(Settings.SelectedAchievementJingle);
                if (!string.IsNullOrEmpty(fileToPlay))
                {
                    PlayPreview(fileToPlay);
                }
                else
                {
                    PlayniteApi.Dialogs.ShowMessage("No sound file selected or file not found.", "UniPlaySong");
                }
            }
            catch (Exception ex)
            {
                PlayniteApi.Dialogs.ShowMessage($"Error playing sound: {ex.Message}", "UniPlaySong");
            }
        });

        // Previews the master CUSTOM sound file directly — independent of which sound-type radio is
        // active, so the custom row's Preview always previews the custom file (not the jingle).
        public ICommand PreviewAchievementCustomSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(Settings.AchievementSoundPath)
                    && File.Exists(Settings.AchievementSoundPath))
                {
                    PlayPreview(Settings.AchievementSoundPath);
                }
                else
                {
                    PlayniteApi.Dialogs.ShowMessage("No custom sound file selected or file not found.", "UniPlaySong");
                }
            }
            catch (Exception ex)
            {
                PlayniteApi.Dialogs.ShowMessage($"Error playing sound: {ex.Message}", "UniPlaySong");
            }
        });

        // ── ControlUp event sound commands ──

        public ICommand BrowseControlUpDetectSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Audio Files|*.wav;*.mp3;*.ogg;*.flac|WAV Files (recommended)|*.wav|All Files|*.*"
            };

            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
            {
                Settings.ControlUpDetectSoundPath = dialog.FileName;
                Settings.ControlUpDetectSoundType = CelebrationSoundType.CustomFile;
            }
        });

        // Previews the BUNDLED preset (the picker's selection) — independent of which sound-type radio
        // is active, so the preset row's Preview always previews the preset. An unset selection previews
        // the first bundled ControlUp sound, matching what the event would actually play.
        public ICommand PreviewControlUpDetectSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            try
            {
                var selected = string.IsNullOrWhiteSpace(Settings.SelectedControlUpDetectJingle)
                    ? Services.BundledJingleService.GetDefaultControlUpJingleFilename()
                    : Settings.SelectedControlUpDetectJingle;

                var fileToPlay = Services.BundledJingleService.ResolveJinglePath(selected);
                if (!string.IsNullOrEmpty(fileToPlay))
                {
                    PlayPreview(fileToPlay);
                }
                else
                {
                    PlayniteApi.Dialogs.ShowMessage("No sound file selected or file not found.", "UniPlaySong");
                }
            }
            catch (Exception ex)
            {
                PlayniteApi.Dialogs.ShowMessage($"Error playing sound: {ex.Message}", "UniPlaySong");
            }
        });

        // Previews the CUSTOM file directly — independent of which sound-type radio is active, so the
        // custom row's Preview always previews the custom file (not the preset).
        public ICommand PreviewControlUpDetectCustomSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(Settings.ControlUpDetectSoundPath)
                    && File.Exists(Settings.ControlUpDetectSoundPath))
                {
                    PlayPreview(Settings.ControlUpDetectSoundPath);
                }
                else
                {
                    PlayniteApi.Dialogs.ShowMessage("No custom sound file selected or file not found.", "UniPlaySong");
                }
            }
            catch (Exception ex)
            {
                PlayniteApi.Dialogs.ShowMessage($"Error playing sound: {ex.Message}", "UniPlaySong");
            }
        });

        // ── Per-rarity achievement sound commands (parameterized by rarity to avoid 10 near-identical
        // blocks). CommandParameter is "common"|"uncommon"|"rare"|"ultrarare"|"hidden"|"capstone". ──

        // Browse for a rarity's custom file. Setting one auto-switches the pack to Custom, per the
        // design: "if a user picks a rarity to customize, the main option switches to Custom."
        public ICommand BrowseRarityAchievementSoundCommand => new Common.RelayCommand<object>((rarity) =>
        {
            var r = rarity?.ToString();
            if (string.IsNullOrEmpty(r)) return;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Audio Files|*.wav;*.mp3;*.ogg;*.flac|WAV Files (recommended)|*.wav|All Files|*.*"
            };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FileName))
            {
                SetRarityAchievementSoundPath(r, dialog.FileName);
                Settings.AchievementSoundPack = AchievementSoundPack.Custom;
            }
        });

        // Previews the RESOLVED sound for a rarity under the current pack (custom file if set, else
        // the pack default — same resolution the runtime uses).
        public ICommand PreviewRarityAchievementSoundCommand => new Common.RelayCommand<object>((rarity) =>
        {
            var r = rarity?.ToString();
            if (string.IsNullOrEmpty(r)) return;
            try
            {
                var fileToPlay = ResolveRarityPreviewPath(r);
                if (!string.IsNullOrEmpty(fileToPlay))
                {
                    PlayPreview(fileToPlay);
                }
                else
                {
                    PlayniteApi.Dialogs.ShowMessage("No sound resolved for this rarity under the current pack.", "UniPlaySong");
                }
            }
            catch (Exception ex)
            {
                PlayniteApi.Dialogs.ShowMessage($"Error playing sound: {ex.Message}", "UniPlaySong");
            }
        });

        // Resolves the file a rarity would play under the current pack — mirrors JingleService's
        // ResolveAchievementRarityPath, then falls back to the master default sound for preview.
        private string ResolveRarityPreviewPath(string rarity)
        {
            string packPath = null;
            switch (Settings.AchievementSoundPack)
            {
                case AchievementSoundPack.Theme:
                    packPath = Common.PlayniteThemeHelper.FindThemeAchievementSound(rarity)
                               ?? Services.BundledJingleService.GetPAStarterPackPath(rarity);
                    break;
                case AchievementSoundPack.Custom:
                    var custom = GetRarityAchievementSoundPath(rarity);
                    packPath = (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
                        ? custom
                        : Services.BundledJingleService.GetPAStarterPackPath(rarity);
                    break;
                default:
                    packPath = Services.BundledJingleService.GetPAStarterPackPath(rarity);
                    break;
            }
            if (!string.IsNullOrEmpty(packPath)) return packPath;

            // Master fallback (skip beep — nothing to preview as a file).
            if (Settings.AchievementSoundType == CelebrationSoundType.BundledJingle)
                return Services.BundledJingleService.ResolveJinglePath(Settings.SelectedAchievementJingle);
            if (Settings.AchievementSoundType == CelebrationSoundType.CustomFile
                && !string.IsNullOrWhiteSpace(Settings.AchievementSoundPath)
                && File.Exists(Settings.AchievementSoundPath))
                return Settings.AchievementSoundPath;
            return null;
        }

        // Reads a rarity's custom sound path from Settings.
        private string GetRarityAchievementSoundPath(string rarity)
        {
            switch (rarity)
            {
                case "common":    return Settings.CommonAchievementSoundPath;
                case "uncommon":  return Settings.UncommonAchievementSoundPath;
                case "rare":      return Settings.RareAchievementSoundPath;
                case "ultrarare": return Settings.UltraRareAchievementSoundPath;
                case "hidden":    return Settings.HiddenAchievementSoundPath;
                case "capstone":  return Settings.CapstoneAchievementSoundPath;
                default:          return null;
            }
        }

        // Sets a rarity's custom sound path after a Browse.
        private void SetRarityAchievementSoundPath(string rarity, string path)
        {
            switch (rarity)
            {
                case "common":    Settings.CommonAchievementSoundPath = path; break;
                case "uncommon":  Settings.UncommonAchievementSoundPath = path; break;
                case "rare":      Settings.RareAchievementSoundPath = path; break;
                case "ultrarare": Settings.UltraRareAchievementSoundPath = path; break;
                case "hidden":    Settings.HiddenAchievementSoundPath = path; break;
                case "capstone":  Settings.CapstoneAchievementSoundPath = path; break;
            }
        }

        public ICommand PreviewAbandonedSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            try
            {
                string fileToPlay = null;

                if (Settings.AbandonedSoundType == CelebrationSoundType.BundledJingle)
                {
                    fileToPlay = Services.BundledJingleService.ResolveJinglePath(Settings.SelectedAbandonedJingle);
                }
                else if (Settings.AbandonedSoundType == CelebrationSoundType.CustomFile)
                {
                    if (!string.IsNullOrWhiteSpace(Settings.AbandonedSoundPath)
                        && File.Exists(Settings.AbandonedSoundPath))
                        fileToPlay = Settings.AbandonedSoundPath;
                }

                if (!string.IsNullOrEmpty(fileToPlay))
                {
                    PlayPreview(fileToPlay);
                }
                else
                {
                    PlayniteApi.Dialogs.ShowMessage("No sound file selected or file not found.", "UniPlaySong");
                }
            }
            catch (Exception ex)
            {
                PlayniteApi.Dialogs.ShowMessage($"Error playing sound: {ex.Message}", "UniPlaySong");
            }
        });

        public ICommand PreviewCelebrationSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            try
            {
                string fileToPlay = null;

                if (Settings.CelebrationSoundType == CelebrationSoundType.BundledJingle)
                {
                    fileToPlay = Services.BundledJingleService.ResolveJinglePath(Settings.SelectedCelebrationJingle);
                }
                else if (Settings.CelebrationSoundType == CelebrationSoundType.CustomFile)
                {
                    if (!string.IsNullOrWhiteSpace(Settings.CelebrationSoundPath)
                        && File.Exists(Settings.CelebrationSoundPath))
                        fileToPlay = Settings.CelebrationSoundPath;
                }

                if (!string.IsNullOrEmpty(fileToPlay))
                {
                    PlayPreview(fileToPlay);
                }
                else
                {
                    PlayniteApi.Dialogs.ShowMessage("No sound file selected or file not found.", "UniPlaySong");
                }
            }
            catch (Exception ex)
            {
                PlayniteApi.Dialogs.ShowMessage($"Error playing sound: {ex.Message}", "UniPlaySong");
            }
        });

        public ICommand ClearSearchCache => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var cacheService = plugin.GetSearchCacheService();
                    if (cacheService == null)
                    {
                        PlayniteApi.Dialogs.ShowMessage("Cache service not available.", "UniPlaySong");
                        return;
                    }

                    var result = PlayniteApi.Dialogs.ShowMessage(
                        "Are you sure you want to clear all cached search results?\n\n" +
                        "This will remove all cached album searches from KHInsider and YouTube. " +
                        "Future searches will be slower until the cache is rebuilt.",
                        "Clear Search Cache",
                        System.Windows.MessageBoxButton.YesNo);

                    if (result == System.Windows.MessageBoxResult.Yes)
                    {
                        cacheService.ClearCache();
                        UpdateCacheStats();
                        PlayniteApi.Dialogs.ShowMessage(
                            "Search cache cleared successfully.",
                            "UniPlaySong");
                    }
                },
                context: "clearing search cache",
                showUserMessage: true
            );
        });

        public ICommand DownloadMusicForAllGamesCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    plugin.DownloadMusicForAllGamesFromSettings();
                },
                context: "downloading music for all games",
                showUserMessage: true
            );
        });

        private string _cacheStatsText = "Cache: Loading...";
        public string CacheStatsText
        {
            get => _cacheStatsText;
            set
            {
                _cacheStatsText = value;
                OnPropertyChanged();
            }
        }

        // Display-only property showing current song title | duration. Not serialized to settings file. Uses
        // same metadata reading as the top panel.
        public string CurrentSongDisplay
        {
            get
            {
                try
                {
                    var playbackService = plugin.GetPlaybackService();

                    // When UPS isn't playing a file of its own (e.g. Spotify is the active music — UPS stays silent during the
                    // gap), fall back to the unified now-playing title the NowPlayingPublisher resolved. That's the same data the
                    // album art below reflects, so the ticker shows the Spotify track. UPS's OWN playback keeps the richer
                    // display below (duration, default).
                    if (playbackService == null || !playbackService.IsPlaying
                        || string.IsNullOrEmpty(playbackService.CurrentSongPath))
                    {
                        var npTitle = plugin?.Settings?.NowPlayingTitle;
                        if (!string.IsNullOrWhiteSpace(npTitle))
                        {
                            var npArtist = plugin.Settings.NowPlayingArtist;
                            return string.IsNullOrWhiteSpace(npArtist) ? npTitle : $"{npTitle} — {npArtist}";
                        }
                        return "(No song playing)";
                    }

                    var currentPath = playbackService.CurrentSongPath;

                    // If playing default music (not a bundled preset), don't show song info
                    if (playbackService.IsPlayingDefaultMusic && !playbackService.IsPlayingBundledPreset && !playbackService.IsPlayingPoolBasedDefault)
                        return "(Default music)";

                    if (!System.IO.File.Exists(currentPath))
                        return "(File not found)";

                    // Read embedded metadata from file (same as SongMetadataService)
                    string title = null;
                    string artist = null;
                    var duration = System.TimeSpan.Zero;

                    try
                    {
                        using (var file = TagLib.File.Create(currentPath))
                        {
                            // Get title from embedded metadata
                            title = file.Tag?.Title;

                            // Get artist from embedded metadata (first performer)
                            if (file.Tag?.Performers != null && file.Tag.Performers.Length > 0)
                            {
                                artist = file.Tag.Performers[0];
                            }

                            // Get duration
                            duration = file.Properties?.Duration ?? System.TimeSpan.Zero;
                        }
                    }
                    catch { }

                    // If no embedded title, fall back to parsing filename
                    if (string.IsNullOrWhiteSpace(title))
                    {
                        DeskMediaControl.SongTitleCleaner.ParseFilename(currentPath, out title, out string filenameArtist);

                        // Use filename-extracted artist if no embedded artist
                        if (string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(filenameArtist))
                        {
                            artist = filenameArtist;
                        }
                    }

                    // Format display text (same as SongInfo.DisplayText)
                    return DeskMediaControl.SongTitleCleaner.FormatDisplayText(title, artist, duration);
                }
                catch
                {
                    return "(Unable to read song info)";
                }
            }
        }

        // Live now-playing mirror for the settings preview card. Reads the same UniPlaySongSettings
        // properties theme devs bind via {PluginSettings}. Updated while the settings dialog is open
        // (the view subscribes on Loaded, unsubscribes on Unloaded).
        public string PreviewNowPlayingTitle =>
            string.IsNullOrEmpty(plugin?.Settings?.NowPlayingTitle) ? "(nothing playing)" : plugin.Settings.NowPlayingTitle;
        public string PreviewNowPlayingArtist => plugin?.Settings?.NowPlayingArtist ?? string.Empty;
        public string PreviewNowPlayingArtPath => plugin?.Settings?.NowPlayingAlbumArtPath ?? string.Empty;
        public bool PreviewHasArt => !string.IsNullOrEmpty(plugin?.Settings?.NowPlayingAlbumArtPath);
        public bool PreviewHasNoArt => !PreviewHasArt;

        // Spotify-only enrichment (album/genre/duration). Empty for game music — each card row hides.
        public string PreviewNowPlayingAlbum => plugin?.Settings?.NowPlayingAlbum ?? string.Empty;
        public string PreviewNowPlayingGenre => plugin?.Settings?.NowPlayingGenre ?? string.Empty;
        public string PreviewNowPlayingDuration => plugin?.Settings?.NowPlayingDuration ?? string.Empty;
        public bool PreviewHasAlbum => !string.IsNullOrEmpty(plugin?.Settings?.NowPlayingAlbum);
        public bool PreviewHasGenre => !string.IsNullOrEmpty(plugin?.Settings?.NowPlayingGenre);
        public bool PreviewHasDuration => !string.IsNullOrEmpty(plugin?.Settings?.NowPlayingDuration);
        // How the settings pages reach the plugin. They are constructed by XAML, so they cannot
        // take it as a constructor argument the way the old single settings view did.
        public UniPlaySong Plugin => plugin;

        // Called by the view on the settings object's PropertyChanged to refresh the ticker + card live.
        public void RefreshNowPlayingPreview()
        {
            OnPropertyChanged(nameof(CurrentSongDisplay));
            OnPropertyChanged(nameof(PreviewNowPlayingTitle));
            OnPropertyChanged(nameof(PreviewNowPlayingArtist));
            OnPropertyChanged(nameof(PreviewNowPlayingArtPath));
            OnPropertyChanged(nameof(PreviewHasArt));
            OnPropertyChanged(nameof(PreviewHasNoArt));
            OnPropertyChanged(nameof(PreviewNowPlayingAlbum));
            OnPropertyChanged(nameof(PreviewNowPlayingGenre));
            OnPropertyChanged(nameof(PreviewNowPlayingDuration));
            OnPropertyChanged(nameof(PreviewHasAlbum));
            OnPropertyChanged(nameof(PreviewHasGenre));
            OnPropertyChanged(nameof(PreviewHasDuration));
        }

        #region Search Hints Database Properties and Commands

        private string _hintsDatabaseStatus = "Loading...";
        public string HintsDatabaseStatus
        {
            get => _hintsDatabaseStatus;
            set
            {
                _hintsDatabaseStatus = value;
                OnPropertyChanged();
            }
        }

        private bool _hasDownloadedHints = false;
        public bool HasDownloadedHints
        {
            get => _hasDownloadedHints;
            set
            {
                _hasDownloadedHints = value;
                OnPropertyChanged();
            }
        }

        public ICommand DownloadHintsFromGitHub => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var hintsService = plugin.GetSearchHintsService();
                    if (hintsService == null)
                    {
                        PlayniteApi.Dialogs.ShowMessage("Search hints service not available.", "UniPlaySong");
                        return;
                    }

                    HintsDatabaseStatus = "Downloading...";

                    var success = hintsService.DownloadHintsFromGitHub();

                    if (success)
                    {
                        UpdateHintsDatabaseStatus();
                        PlayniteApi.Dialogs.ShowMessage(
                            "Search hints database downloaded successfully from GitHub.\n\n" +
                            "The new hints will be used for future auto-download operations.",
                            "Download Complete");
                    }
                    else
                    {
                        UpdateHintsDatabaseStatus();
                        PlayniteApi.Dialogs.ShowErrorMessage(
                            "Failed to download search hints from GitHub.\n\n" +
                            "Please check your internet connection and try again.",
                            "Download Failed");
                    }
                },
                context: "downloading hints from GitHub",
                showUserMessage: true
            );
        });

        public ICommand OpenHintsDatabaseFolder => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var hintsService = plugin.GetSearchHintsService();
                    if (hintsService == null)
                    {
                        PlayniteApi.Dialogs.ShowMessage("Search hints service not available.", "UniPlaySong");
                        return;
                    }

                    var folderPath = hintsService.GetAutoSearchDatabasePath();

                    // Create folder if it doesn't exist
                    if (!System.IO.Directory.Exists(folderPath))
                    {
                        System.IO.Directory.CreateDirectory(folderPath);
                    }

                    Common.ShellHelper.OpenFolderInExplorer(folderPath);
                },
                context: "opening hints database folder",
                showUserMessage: true
            );
        });

        public ICommand RevertToBundledHints => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var hintsService = plugin.GetSearchHintsService();
                    if (hintsService == null)
                    {
                        PlayniteApi.Dialogs.ShowMessage("Search hints service not available.", "UniPlaySong");
                        return;
                    }

                    var result = PlayniteApi.Dialogs.ShowMessage(
                        "Are you sure you want to delete the downloaded hints database?\n\n" +
                        "The extension will revert to using the bundled hints that shipped with the extension.",
                        "Revert to Bundled Hints",
                        System.Windows.MessageBoxButton.YesNo);

                    if (result == System.Windows.MessageBoxResult.Yes)
                    {
                        hintsService.DeleteDownloadedHints();
                        UpdateHintsDatabaseStatus();
                        PlayniteApi.Dialogs.ShowMessage(
                            "Downloaded hints deleted. Now using bundled hints.",
                            "UniPlaySong");
                    }
                },
                context: "reverting to bundled hints",
                showUserMessage: true
            );
        });

        public ICommand BrowseForCustomHintsDatabase => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    var filePath = PlayniteApi.Dialogs.SelectFile("JSON files|*.json|All files|*.*");
                    if (!string.IsNullOrWhiteSpace(filePath))
                    {
                        Settings.CustomHintsDatabasePath = filePath;
                        var hintsService = plugin.GetSearchHintsService();
                        if (hintsService != null && Settings.UseCustomHintsDatabase)
                        {
                            hintsService.SetCustomHintsPath(filePath);
                        }
                        UpdateHintsDatabaseStatus();
                    }
                },
                context: "browsing for custom hints database",
                showUserMessage: true
            );
        });

        public void UpdateHintsDatabaseStatus()
        {
            if (Settings.UseCustomHintsDatabase && !string.IsNullOrWhiteSpace(Settings.CustomHintsDatabasePath))
            {
                if (System.IO.File.Exists(Settings.CustomHintsDatabasePath))
                {
                    var fileName = System.IO.Path.GetFileName(Settings.CustomHintsDatabasePath);
                    HintsDatabaseStatus = $"Using custom database: {fileName}";
                }
                else
                {
                    HintsDatabaseStatus = "Custom database file not found";
                }
            }
            else
            {
                HintsDatabaseStatus = "Using bundled database";
            }
            HasDownloadedHints = false;
        }

        #endregion

        #region Migration Properties and Commands

        private string _migrationPlayniteSoundStatus = "Not scanned";
        public string MigrationPlayniteSoundStatus
        {
            get => _migrationPlayniteSoundStatus;
            set
            {
                _migrationPlayniteSoundStatus = value;
                OnPropertyChanged();
            }
        }

        private string _migrationUniPlaySongStatus = "Not scanned";
        public string MigrationUniPlaySongStatus
        {
            get => _migrationUniPlaySongStatus;
            set
            {
                _migrationUniPlaySongStatus = value;
                OnPropertyChanged();
            }
        }

        public ICommand RefreshMigrationStatusCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => RefreshMigrationStatus(),
                context: "refreshing migration status",
                showUserMessage: true
            );
        });

        private void RefreshMigrationStatus()
        {
            var migrationService = plugin.GetMigrationService();
            if (migrationService == null)
            {
                MigrationPlayniteSoundStatus = "Service not available";
                MigrationUniPlaySongStatus = "Service not available";
                return;
            }

            // Off the UI thread: the summary walks both music libraries, and this runs on every settings open.
            // (Its game-name lookups are Playnite's ConcurrentDictionary-backed Games.Get, safe from a worker.)
            Task.Run(() =>
            {
                try
                {
                    var summary = migrationService.GetMigrationSummary();
                    string playniteSound = summary.PlayniteSoundGameCount > 0
                        ? $"{summary.PlayniteSoundGameCount} games, {summary.PlayniteSoundFileCount} files"
                        : "No music found";
                    string uniPlaySong = summary.UniPlaySongGameCount > 0
                        ? $"{summary.UniPlaySongGameCount} games, {summary.UniPlaySongFileCount} files"
                        : "No music found";
                    OnUiThread(() =>
                    {
                        MigrationPlayniteSoundStatus = playniteSound;
                        MigrationUniPlaySongStatus = uniPlaySong;
                    });
                }
                catch (Exception ex)
                {
                    global::UniPlaySong.Common.GatedLogger.Get().Error(ex, "Error reading migration status");
                }
            });
        }

        public ICommand MigrateFromPlayniteSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteMigrateFromPlayniteSound(),
                context: "migrating from PlayniteSound",
                showUserMessage: true
            );
        });

        private void ExecuteMigrateFromPlayniteSound()
        {
            var migrationService = plugin.GetMigrationService();
            if (migrationService == null)
            {
                PlayniteApi.Dialogs.ShowMessage("Migration service not available.", "UniPlaySong");
                return;
            }

            var games = migrationService.ScanPlayniteSoundGames();

            if (games.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "No music files found in PlayniteSound directories.\n\n" +
                    "PlayniteSound stores music in:\n" +
                    "%APPDATA%\\Playnite\\ExtraMetadata\\Games\\{GameId}\\Music Files\\",
                    "No Music Found");
                return;
            }

            var totalFiles = games.Sum(g => g.FileCount);
            var result = PlayniteApi.Dialogs.ShowMessage(
                $"Found {games.Count} games with {totalFiles} music files in PlayniteSound.\n\n" +
                "This will copy all music files to UniPlaySong format.\n" +
                "Existing files in UniPlaySong will be skipped (not overwritten).\n\n" +
                "Do you want to proceed?",
                "Import from PlayniteSound",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            // Show progress dialog and run migration
            plugin.RunMigrationWithProgress(
                "Importing from PlayniteSound",
                async (progress, token) => await migrationService.MigrateAllFromPlayniteSoundAsync(progress, token));

            // Refresh status after migration
            RefreshMigrationStatus();
        }

        public ICommand MigrateFromPlayniteSoundAndDeleteCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteMigrateFromPlayniteSoundAndDelete(),
                context: "migrating from PlayniteSound and deleting originals",
                showUserMessage: true
            );
        });

        private void ExecuteMigrateFromPlayniteSoundAndDelete()
        {
            var migrationService = plugin.GetMigrationService();
            if (migrationService == null)
            {
                PlayniteApi.Dialogs.ShowMessage("Migration service not available.", "UniPlaySong");
                return;
            }

            var games = migrationService.ScanPlayniteSoundGames();

            if (games.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "No music files found in PlayniteSound directories.\n\n" +
                    "PlayniteSound stores music in:\n" +
                    "%APPDATA%\\Playnite\\ExtraMetadata\\Games\\{GameId}\\Music Files\\",
                    "No Music Found");
                return;
            }

            var totalFiles = games.Sum(g => g.FileCount);

            // Warning dialog with clear message about deletion
            var result = PlayniteApi.Dialogs.ShowMessage(
                $"Found {games.Count} games with {totalFiles} music files in PlayniteSound.\n\n" +
                "This will:\n" +
                "1. Copy all music files to UniPlaySong format\n" +
                "2. DELETE the original PlayniteSound music files\n\n" +
                "WARNING: Original PlayniteSound music files will be permanently deleted!\n" +
                "This cannot be undone.\n\n" +
                "Do you want to proceed?",
                "Import from PlayniteSound & Delete",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            // Second confirmation
            var confirm = PlayniteApi.Dialogs.ShowMessage(
                "FINAL CONFIRMATION\n\n" +
                $"After import, {totalFiles} music files in PlayniteSound will be DELETED.\n\n" +
                "Are you sure you want to continue?",
                "Confirm Delete",
                System.Windows.MessageBoxButton.YesNo);

            if (confirm != System.Windows.MessageBoxResult.Yes)
                return;

            // Step 1: Import
            plugin.RunMigrationWithProgress(
                "Importing from PlayniteSound",
                async (progress, token) => await migrationService.MigrateAllFromPlayniteSoundAsync(progress, token));

            // Step 2: Delete PlayniteSound files
            plugin.RunDeleteWithProgress(
                "Deleting PlayniteSound Music",
                async (progress, token) => await migrationService.DeletePlayniteSoundMusicAsync(progress, token));

            // Show completion message
            var summary = migrationService.GetMigrationSummary();
            PlayniteApi.Dialogs.ShowMessage(
                $"Migration complete!\n\n" +
                $"UniPlaySong now has: {summary.UniPlaySongGameCount} games, {summary.UniPlaySongFileCount} files\n" +
                $"PlayniteSound remaining: {summary.PlayniteSoundGameCount} games, {summary.PlayniteSoundFileCount} files",
                "Import & Delete Complete");

            // Refresh status after migration
            RefreshMigrationStatus();
        }

        public ICommand MigrateToPlayniteSoundCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteMigrateToPlayniteSound(),
                context: "migrating to PlayniteSound",
                showUserMessage: true
            );
        });

        private void ExecuteMigrateToPlayniteSound()
        {
            var migrationService = plugin.GetMigrationService();
            if (migrationService == null)
            {
                PlayniteApi.Dialogs.ShowMessage("Migration service not available.", "UniPlaySong");
                return;
            }

            var games = migrationService.ScanUniPlaySongGames();

            if (games.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "No music files found in UniPlaySong directories.\n\n" +
                    "UniPlaySong stores music in:\n" +
                    "%APPDATA%\\Playnite\\ExtraMetadata\\UniPlaySong\\Games\\{GameId}\\",
                    "No Music Found");
                return;
            }

            var totalFiles = games.Sum(g => g.FileCount);
            var result = PlayniteApi.Dialogs.ShowMessage(
                $"Found {games.Count} games with {totalFiles} music files in UniPlaySong.\n\n" +
                "This will copy all music files to PlayniteSound format.\n" +
                "Existing files in PlayniteSound will be skipped (not overwritten).\n\n" +
                "Do you want to proceed?",
                "Export to PlayniteSound",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            // Show progress dialog and run migration
            plugin.RunMigrationWithProgress(
                "Exporting to PlayniteSound",
                async (progress, token) => await migrationService.MigrateAllToPlayniteSoundAsync(progress, token));

            // Refresh status after migration
            RefreshMigrationStatus();
        }

        #endregion

        #region Cleanup Properties and Commands

        private string _cleanupStorageInfo = "Loading...";
        public string CleanupStorageInfo
        {
            get => _cleanupStorageInfo;
            set
            {
                _cleanupStorageInfo = value;
                OnPropertyChanged();
            }
        }

        public ICommand RefreshCleanupStorageInfoCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => RefreshCleanupStorageInfo(),
                context: "refreshing storage info",
                showUserMessage: true
            );
        });

        private void RefreshCleanupStorageInfo()
        {
            var (gameCount, fileCount, totalBytes, preservedCount, preservedBytes) = plugin.GetStorageInfo();

            var totalMB = totalBytes / 1024.0 / 1024.0;
            var preservedMB = preservedBytes / 1024.0 / 1024.0;
            var combinedMB = (totalBytes + preservedBytes) / 1024.0 / 1024.0;

            CleanupStorageInfo = $"Games: {gameCount}\n" +
                                 $"Music Files: {fileCount} ({totalMB:F2} MB)\n" +
                                 $"Preserved Originals: {preservedCount} ({preservedMB:F2} MB)\n" +
                                 $"Total Storage: {combinedMB:F2} MB";
        }

        public ICommand DeleteAllMusicCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteDeleteAllMusic(),
                context: "deleting all music",
                showUserMessage: true
            );
        });

        private void ExecuteDeleteAllMusic()
        {
            var (gameCount, fileCount, totalBytes, preservedCount, preservedBytes) = plugin.GetStorageInfo();
            var totalFiles = fileCount + preservedCount;

            if (totalFiles == 0)
            {
                PlayniteApi.Dialogs.ShowMessage("No music files to delete.", "UniPlaySong");
                return;
            }

            var result = PlayniteApi.Dialogs.ShowMessage(
                $"This will permanently delete:\n\n" +
                $"- {fileCount} music files across {gameCount} games\n" +
                $"- {preservedCount} preserved original files\n\n" +
                $"This action cannot be undone. Are you sure?",
                "Delete All Music",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            // Second confirmation for safety
            var confirm = PlayniteApi.Dialogs.ShowMessage(
                "FINAL WARNING: All music files will be permanently deleted.\n\n" +
                "Type 'DELETE' in your mind and click Yes to confirm.",
                "Confirm Delete",
                System.Windows.MessageBoxButton.YesNo);

            if (confirm != System.Windows.MessageBoxResult.Yes)
                return;

            var (deletedFiles, deletedFolders, success) = plugin.DeleteAllMusic();

            if (success)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    $"Deleted {deletedFiles} files in {deletedFolders} game folders.",
                    "Delete Complete");
            }
            else
            {
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Some files could not be deleted. Check the log for details.",
                    "Delete Failed");
            }

            RefreshCleanupStorageInfo();
        }

        public ICommand ClearTrailerAudioCacheCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteClearTrailerAudioCache(),
                context: "clearing trailer-audio cache",
                showUserMessage: true
            );
        });

        private void ExecuteClearTrailerAudioCache()
        {
            var (filesDeleted, bytesFreed) = plugin.ClearTrailerAudioCache();

            if (filesDeleted == 0)
            {
                PlayniteApi.Dialogs.ShowMessage("No cached trailer audio to clear.", "UniPlaySong");
                return;
            }

            var mb = bytesFreed / 1024.0 / 1024.0;
            PlayniteApi.Dialogs.ShowMessage(
                $"Cleared {filesDeleted} cached trailer-audio file(s), freed {mb:F2} MB.",
                "Clear Trailer-Audio Cache");
        }

        public ICommand CleanupOrphanedMusicCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteCleanupOrphanedMusic(),
                context: "cleaning up orphaned music",
                showUserMessage: true
            );
        });

        private void ExecuteCleanupOrphanedMusic()
        {
            var orphanCount = plugin.CountOrphanedMusicFolders();

            if (orphanCount == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "No orphaned music folders found. All music folders belong to games in your library.",
                    "UniPlaySong");
                return;
            }

            var result = PlayniteApi.Dialogs.ShowMessage(
                $"Found {orphanCount} orphaned music folder(s) belonging to games no longer in your library.\n\n" +
                $"Do you want to delete them?",
                "Clean Up Orphaned Music",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            var (deletedFolders, deletedFiles, success) = plugin.CleanupOrphanedMusic();

            if (success)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    $"Cleaned up {deletedFolders} orphaned folder(s) ({deletedFiles} files).",
                    "Cleanup Complete");
            }
            else
            {
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Some folders could not be deleted. Check the log for details.",
                    "Cleanup Failed");
            }

            RefreshCleanupStorageInfo();
        }

        public ICommand ResetSettingsCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteResetSettings(),
                context: "resetting settings",
                showUserMessage: true
            );
        });

        private void ExecuteResetSettings()
        {
            var result = PlayniteApi.Dialogs.ShowMessage(
                "This will reset all UniPlaySong settings to their default values.\n\n" +
                "Your music files will NOT be deleted.\n" +
                "Tool paths (FFmpeg, yt-dlp) will be preserved.\n\n" +
                "Do you want to proceed?",
                "Reset Settings",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            var success = plugin.ResetSettingsToDefaults();

            if (success)
            {
                // Reload settings to update UI
                var settingsService = plugin.GetSettingsService();
                settingsService?.LoadSettings();
                Settings = settingsService?.Current;

                PlayniteApi.Dialogs.ShowMessage(
                    "Settings have been reset to defaults.\n\n" +
                    "Please close and reopen the settings dialog to see the changes.",
                    "Reset Complete");
            }
            else
            {
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Failed to reset settings. Check the log for details.",
                    "Reset Failed");
            }
        }

        public ICommand FactoryResetCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteFactoryReset(),
                context: "factory reset",
                showUserMessage: true
            );
        });

        private void ExecuteFactoryReset()
        {
            var (gameCount, fileCount, totalBytes, preservedCount, preservedBytes) = plugin.GetStorageInfo();
            var totalFiles = fileCount + preservedCount;

            var result = PlayniteApi.Dialogs.ShowMessage(
                "FACTORY RESET will permanently:\n\n" +
                $"- Delete {fileCount} music files\n" +
                $"- Delete {preservedCount} preserved originals\n" +
                $"- Remove {gameCount} game folders\n" +
                "- Clear the search cache\n" +
                "- Reset all settings to defaults\n\n" +
                "This action CANNOT be undone!\n\n" +
                "Are you absolutely sure?",
                "Factory Reset - WARNING",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            // Second confirmation
            var confirm = PlayniteApi.Dialogs.ShowMessage(
                "FINAL CONFIRMATION\n\n" +
                "You are about to completely reset UniPlaySong.\n" +
                "ALL downloaded music will be PERMANENTLY DELETED.\n\n" +
                "Click Yes to proceed with factory reset.",
                "Factory Reset - Final Confirmation",
                System.Windows.MessageBoxButton.YesNo);

            if (confirm != System.Windows.MessageBoxResult.Yes)
                return;

            var (deletedFiles, deletedFolders, success) = plugin.FactoryReset();

            if (success)
            {
                // Reload settings to update UI
                var settingsService = plugin.GetSettingsService();
                settingsService?.LoadSettings();
                Settings = settingsService?.Current;

                PlayniteApi.Dialogs.ShowMessage(
                    $"Factory reset complete!\n\n" +
                    $"- Deleted {deletedFiles} files\n" +
                    $"- Removed {deletedFolders} game folders\n" +
                    $"- Settings reset to defaults\n\n" +
                    "Please close and reopen the settings dialog.",
                    "Factory Reset Complete");
            }
            else
            {
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Factory reset encountered errors. Check the log for details.",
                    "Factory Reset Failed");
            }

            RefreshCleanupStorageInfo();
        }

        public ICommand DeleteLongSongsCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteDeleteLongSongs(),
                context: "deleting long songs",
                showUserMessage: true
            );
        });

        private void ExecuteDeleteLongSongs()
        {
            const int maxMinutes = 10;

            // Scan with progress dialog
            List<(string filePath, TimeSpan duration, long fileSize, string gameFolder)> longSongs = null;
            bool scanCancelled = false;

            var scanOptions = new GlobalProgressOptions("Scanning for long songs...", true)
            {
                IsIndeterminate = false
            };

            PlayniteApi.Dialogs.ActivateGlobalProgress((args) =>
            {
                longSongs = plugin.GetLongSongs(maxMinutes, args);
                scanCancelled = args.CancelToken.IsCancellationRequested;
            }, scanOptions);

            if (scanCancelled || longSongs == null)
            {
                return;
            }

            if (longSongs.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    $"No songs longer than {maxMinutes} minutes found.",
                    "UniPlaySong");
                return;
            }

            // Calculate total size (already captured during scan)
            long totalBytes = longSongs.Sum(s => s.fileSize);
            var totalMB = totalBytes / 1024.0 / 1024.0;

            // Build preview list (show up to 10 files)
            var previewList = string.Join("\n", longSongs
                .Take(10)
                .Select(s => $"  - {System.IO.Path.GetFileName(s.filePath)} ({s.duration:hh\\:mm\\:ss})"));
            if (longSongs.Count > 10)
            {
                previewList += $"\n  ... and {longSongs.Count - 10} more files";
            }

            var result = PlayniteApi.Dialogs.ShowMessage(
                $"Found {longSongs.Count} songs longer than {maxMinutes} minutes ({totalMB:F1} MB total):\n\n" +
                $"{previewList}\n\n" +
                "Delete these files?",
                "Delete Long Songs",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            // Delete with progress dialog
            int deletedFiles = 0;
            long freedBytes = 0;
            bool deleteSuccess = false;

            var deleteOptions = new GlobalProgressOptions("Deleting long songs...", true)
            {
                IsIndeterminate = false
            };

            PlayniteApi.Dialogs.ActivateGlobalProgress((args) =>
            {
                var deleteResult = plugin.DeleteLongSongs(longSongs, args);
                deletedFiles = deleteResult.deletedFiles;
                freedBytes = deleteResult.freedBytes;
                deleteSuccess = deleteResult.success;
            }, deleteOptions);

            var freedMB = freedBytes / 1024.0 / 1024.0;

            if (deleteSuccess && deletedFiles > 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    $"Deleted {deletedFiles} songs, freed {freedMB:F1} MB.",
                    "Delete Complete");
            }
            else if (deletedFiles == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "No files were deleted (operation may have been cancelled).",
                    "Delete Cancelled");
            }
            else
            {
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Some files could not be deleted. Check the log for details.",
                    "Delete Failed");
            }

            RefreshCleanupStorageInfo();
        }

        #endregion

        #region Music Status Tag Commands

        public ICommand ScanAndTagAllGamesCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteScanAndTagAllGames(),
                context: "scanning and tagging games",
                showUserMessage: true
            );
        });

        private void ExecuteScanAndTagAllGames()
        {
            var tagService = plugin.GetGameMusicTagService();
            if (tagService == null)
            {
                PlayniteApi.Dialogs.ShowMessage("Tag service not available.", "UniPlaySong");
                return;
            }

            var games = PlayniteApi.Database.Games.ToList();
            if (games.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage("No games found in library.", "UniPlaySong");
                return;
            }

            var result = PlayniteApi.Dialogs.ShowMessage(
                $"This will scan {games.Count} games and update their music status tags.\n\n" +
                "Games will be tagged with:\n" +
                "- '[UPS] Has Music' - if they have downloaded music\n" +
                "- '[UPS] No Music' - if they don't have music\n\n" +
                "You can then use Playnite's filter to find games by these tags.\n\n" +
                "Do you want to proceed?",
                "Scan & Tag Games",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            // Run with progress dialog
            plugin.RunTagScanWithProgress(tagService);
        }

        public ICommand RemoveAllMusicTagsCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () => ExecuteRemoveAllMusicTags(),
                context: "removing music tags",
                showUserMessage: true
            );
        });

        private void ExecuteRemoveAllMusicTags()
        {
            var tagService = plugin.GetGameMusicTagService();
            if (tagService == null)
            {
                PlayniteApi.Dialogs.ShowMessage("Tag service not available.", "UniPlaySong");
                return;
            }

            // If auto-tagging is still ON, a plain removal is undone on the next library update —
            // making "Remove All Tags" look broken. So when it's on, this also turns it off (with
            // explicit notice) so the removal actually sticks.
            bool autoTagOn = settings?.AutoTagOnLibraryUpdate == true;

            var message = "This will remove all UniPlaySong music status tags from your games.\n\n" +
                "The tags '[UPS] Has Music' and '[UPS] No Music' will be removed from all games,\n" +
                "and deleted from the tag database.\n\n";
            if (autoTagOn)
            {
                message += "Note: \"Auto-tag games on library update\" is currently ON, which would re-add " +
                    "these tags on the next library update. Proceeding will also turn that option OFF " +
                    "so the tags stay removed.\n\n";
            }
            message += "Do you want to proceed?";

            var result = PlayniteApi.Dialogs.ShowMessage(
                message,
                "Remove All Music Tags",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes)
                return;

            // Turn auto-tag off first (and persist) so the removal below isn't immediately undone.
            if (autoTagOn && settings != null)
            {
                settings.AutoTagOnLibraryUpdate = false; // updates the bound checkbox too
                plugin.SavePluginSettings(settings);
            }

            tagService.RemoveAllMusicTags();

            PlayniteApi.Dialogs.ShowMessage(
                autoTagOn
                    ? "All music status tags have been removed, and auto-tagging on library update has been turned off."
                    : "All music status tags have been removed.",
                "Tags Removed");
        }

        #endregion

        #region Toast Notification Test Commands

        public ICommand ShowTestToastCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    // Sync current settings to DialogHelper before showing test
                    DialogHelper.SyncToastSettings(settings);

                    // Show a test success toast
                    DialogHelper.ShowSuccessToast(
                        PlayniteApi,
                        "This is a test toast notification.\nLine 2 shows spacing.",
                        "Test Toast");
                },
                context: "showing test toast",
                showUserMessage: false
            );
        });

        public ICommand ShowTestErrorToastCommand => new Common.RelayCommand<object>((a) =>
        {
            var errorHandler = plugin.GetErrorHandlerService();
            errorHandler?.Try(
                () =>
                {
                    // Sync current settings to DialogHelper before showing test
                    DialogHelper.SyncToastSettings(settings);

                    // Show a test error toast
                    DialogHelper.ShowErrorToast(
                        PlayniteApi,
                        "This is a test error toast.\nError details would appear here.",
                        "Test Error");
                },
                context: "showing test error toast",
                showUserMessage: false
            );
        });

        // Command to set the toast tint color from a preset hex value
        public ICommand SetToastColorCommand => new Common.RelayCommand<string>((hexColor) =>
        {
            if (!string.IsNullOrEmpty(hexColor) && settings != null)
            {
                settings.ToastBlurTintColor = hexColor;
                // Trigger property changed for RGB values
                OnPropertyChanged(nameof(ToastColorRed));
                OnPropertyChanged(nameof(ToastColorGreen));
                OnPropertyChanged(nameof(ToastColorBlue));
            }
        });

        // Red component (0-255) of the toast tint color
        public int ToastColorRed
        {
            get
            {
                if (settings == null || string.IsNullOrEmpty(settings.ToastBlurTintColor))
                    return 30; // 0x1E
                try
                {
                    var hex = settings.ToastBlurTintColor.TrimStart('#');
                    if (hex.Length >= 2)
                        return Convert.ToInt32(hex.Substring(0, 2), 16);
                }
                catch { }
                return 30;
            }
            set
            {
                var r = Math.Max(0, Math.Min(255, value));
                var g = ToastColorGreen;
                var b = ToastColorBlue;
                if (settings != null)
                {
                    settings.ToastBlurTintColor = $"{r:X2}{g:X2}{b:X2}";
                    OnPropertyChanged();
                }
            }
        }

        // Green component (0-255) of the toast tint color
        public int ToastColorGreen
        {
            get
            {
                if (settings == null || string.IsNullOrEmpty(settings.ToastBlurTintColor))
                    return 30; // 0x1E
                try
                {
                    var hex = settings.ToastBlurTintColor.TrimStart('#');
                    if (hex.Length >= 4)
                        return Convert.ToInt32(hex.Substring(2, 2), 16);
                }
                catch { }
                return 30;
            }
            set
            {
                var r = ToastColorRed;
                var g = Math.Max(0, Math.Min(255, value));
                var b = ToastColorBlue;
                if (settings != null)
                {
                    settings.ToastBlurTintColor = $"{r:X2}{g:X2}{b:X2}";
                    OnPropertyChanged();
                }
            }
        }

        // Blue component (0-255) of the toast tint color
        public int ToastColorBlue
        {
            get
            {
                if (settings == null || string.IsNullOrEmpty(settings.ToastBlurTintColor))
                    return 30; // 0x1E
                try
                {
                    var hex = settings.ToastBlurTintColor.TrimStart('#');
                    if (hex.Length >= 6)
                        return Convert.ToInt32(hex.Substring(4, 2), 16);
                }
                catch { }
                return 30;
            }
            set
            {
                var r = ToastColorRed;
                var g = ToastColorGreen;
                var b = Math.Max(0, Math.Min(255, value));
                if (settings != null)
                {
                    settings.ToastBlurTintColor = $"{r:X2}{g:X2}{b:X2}";
                    OnPropertyChanged();
                }
            }
        }

        // Command to adjust the brightness of the current tint color. Positive values lighten, negative
        // values darken.
        public ICommand AdjustBrightnessCommand => new Common.RelayCommand<string>((deltaStr) =>
        {
            if (settings == null || string.IsNullOrEmpty(deltaStr)) return;

            if (int.TryParse(deltaStr, out int delta))
            {
                // Get current RGB values
                int r = ToastColorRed;
                int g = ToastColorGreen;
                int b = ToastColorBlue;

                // Adjust each channel by delta, clamping to 0-255
                r = Math.Max(0, Math.Min(255, r + delta));
                g = Math.Max(0, Math.Min(255, g + delta));
                b = Math.Max(0, Math.Min(255, b + delta));

                // Update the color
                settings.ToastBlurTintColor = $"{r:X2}{g:X2}{b:X2}";

                // Notify all RGB properties changed
                OnPropertyChanged(nameof(ToastColorRed));
                OnPropertyChanged(nameof(ToastColorGreen));
                OnPropertyChanged(nameof(ToastColorBlue));
            }
        });

        // ===== Toast Border Color Settings =====

        // Command to set the toast border color from a preset hex value
        public ICommand SetToastBorderColorCommand => new Common.RelayCommand<string>((hexColor) =>
        {
            if (!string.IsNullOrEmpty(hexColor) && settings != null)
            {
                settings.ToastBorderColor = hexColor;
                // Trigger property changed for RGB values
                OnPropertyChanged(nameof(ToastBorderRed));
                OnPropertyChanged(nameof(ToastBorderGreen));
                OnPropertyChanged(nameof(ToastBorderBlue));
            }
        });

        // Red component (0-255) of the toast border color
        public int ToastBorderRed
        {
            get
            {
                if (settings == null || string.IsNullOrEmpty(settings.ToastBorderColor))
                    return 42; // 0x2A
                try
                {
                    var hex = settings.ToastBorderColor.TrimStart('#');
                    if (hex.Length >= 2)
                        return Convert.ToInt32(hex.Substring(0, 2), 16);
                }
                catch { }
                return 42;
            }
            set
            {
                var r = Math.Max(0, Math.Min(255, value));
                var g = ToastBorderGreen;
                var b = ToastBorderBlue;
                if (settings != null)
                {
                    settings.ToastBorderColor = $"{r:X2}{g:X2}{b:X2}";
                    OnPropertyChanged();
                }
            }
        }

        // Green component (0-255) of the toast border color
        public int ToastBorderGreen
        {
            get
            {
                if (settings == null || string.IsNullOrEmpty(settings.ToastBorderColor))
                    return 42; // 0x2A
                try
                {
                    var hex = settings.ToastBorderColor.TrimStart('#');
                    if (hex.Length >= 4)
                        return Convert.ToInt32(hex.Substring(2, 2), 16);
                }
                catch { }
                return 42;
            }
            set
            {
                var r = ToastBorderRed;
                var g = Math.Max(0, Math.Min(255, value));
                var b = ToastBorderBlue;
                if (settings != null)
                {
                    settings.ToastBorderColor = $"{r:X2}{g:X2}{b:X2}";
                    OnPropertyChanged();
                }
            }
        }

        // Blue component (0-255) of the toast border color
        public int ToastBorderBlue
        {
            get
            {
                if (settings == null || string.IsNullOrEmpty(settings.ToastBorderColor))
                    return 42; // 0x2A
                try
                {
                    var hex = settings.ToastBorderColor.TrimStart('#');
                    if (hex.Length >= 6)
                        return Convert.ToInt32(hex.Substring(4, 2), 16);
                }
                catch { }
                return 42;
            }
            set
            {
                var r = ToastBorderRed;
                var g = ToastBorderGreen;
                var b = Math.Max(0, Math.Min(255, value));
                if (settings != null)
                {
                    settings.ToastBorderColor = $"{r:X2}{g:X2}{b:X2}";
                    OnPropertyChanged();
                }
            }
        }

        // Command to adjust the brightness of the border color. Positive values lighten, negative values
        // darken.
        public ICommand AdjustBorderBrightnessCommand => new Common.RelayCommand<string>((deltaStr) =>
        {
            if (settings == null || string.IsNullOrEmpty(deltaStr)) return;

            if (int.TryParse(deltaStr, out int delta))
            {
                // Get current RGB values
                int r = ToastBorderRed;
                int g = ToastBorderGreen;
                int b = ToastBorderBlue;

                // Adjust each channel by delta, clamping to 0-255
                r = Math.Max(0, Math.Min(255, r + delta));
                g = Math.Max(0, Math.Min(255, g + delta));
                b = Math.Max(0, Math.Min(255, b + delta));

                // Update the color
                settings.ToastBorderColor = $"{r:X2}{g:X2}{b:X2}";

                // Notify all RGB properties changed
                OnPropertyChanged(nameof(ToastBorderRed));
                OnPropertyChanged(nameof(ToastBorderGreen));
                OnPropertyChanged(nameof(ToastBorderBlue));
            }
        });

        #endregion

        // Library stats — structured properties for card grid layout
        private string _statsGamesWithMusic = "...";
        public string StatsGamesWithMusic { get => _statsGamesWithMusic; set { _statsGamesWithMusic = value; OnPropertyChanged(); } }

        private string _statsTotalSongs = "...";
        public string StatsTotalSongs { get => _statsTotalSongs; set { _statsTotalSongs = value; OnPropertyChanged(); } }

        private string _statsTotalSize = "...";
        public string StatsTotalSize { get => _statsTotalSize; set { _statsTotalSize = value; OnPropertyChanged(); } }

        private string _statsAvgSongsPerGame = "...";
        public string StatsAvgSongsPerGame { get => _statsAvgSongsPerGame; set { _statsAvgSongsPerGame = value; OnPropertyChanged(); } }

        private string _statsFormatBreakdown = "";
        public string StatsFormatBreakdown { get => _statsFormatBreakdown; set { _statsFormatBreakdown = value; OnPropertyChanged(); } }

        private string _statsTopGames = "";
        public string StatsTopGames { get => _statsTopGames; set { _statsTopGames = value; OnPropertyChanged(); } }

        // Audio-level stats — populated by background TagLib# scan
        private const string AudioScanPlaceholder = "Scanning...[Please Wait]";

        private string _statsTotalPlaytime = AudioScanPlaceholder;
        public string StatsTotalPlaytime { get => _statsTotalPlaytime; set { _statsTotalPlaytime = value; OnPropertyChanged(); } }

        private string _statsAvgSongLength = AudioScanPlaceholder;
        public string StatsAvgSongLength { get => _statsAvgSongLength; set { _statsAvgSongLength = value; OnPropertyChanged(); } }

        private string _statsId3Coverage = AudioScanPlaceholder;
        public string StatsId3Coverage { get => _statsId3Coverage; set { _statsId3Coverage = value; OnPropertyChanged(); } }

        private string _statsReducibleSpace = AudioScanPlaceholder;
        public string StatsReducibleSpace { get => _statsReducibleSpace; set { _statsReducibleSpace = value; OnPropertyChanged(); } }

        private string _statsBitrateDistribution = AudioScanPlaceholder;
        public string StatsBitrateDistribution { get => _statsBitrateDistribution; set { _statsBitrateDistribution = value; OnPropertyChanged(); } }

        // Listening stats — read straight from the store, which is already aggregated. No scan, no
        // placeholder: unlike everything above these cost nothing to produce.
        private string _statsListeningTime = "—";
        public string StatsListeningTime { get => _statsListeningTime; set { _statsListeningTime = value; OnPropertyChanged(); } }

        private string _statsListeningPlays = "—";
        public string StatsListeningPlays { get => _statsListeningPlays; set { _statsListeningPlays = value; OnPropertyChanged(); } }

        private string _statsListeningDistinct = "—";
        public string StatsListeningDistinct { get => _statsListeningDistinct; set { _statsListeningDistinct = value; OnPropertyChanged(); } }

        private string _statsListeningTopTrack = "Nothing played yet.";
        public string StatsListeningTopTrack { get => _statsListeningTopTrack; set { _statsListeningTopTrack = value; OnPropertyChanged(); } }

        private string _statsListeningTopGames = "Nothing played yet.";
        public string StatsListeningTopGames { get => _statsListeningTopGames; set { _statsListeningTopGames = value; OnPropertyChanged(); } }

        private void LoadListeningStats()
        {
            try
            {
                var store = plugin?.GetListeningHistoryStore();
                if (store == null)
                {
                    return;
                }

                var summary = Services.ListeningInsights.Summarize(
                    store.Snapshot(), topGameCount: 5);

                StatsListeningTime = Common.DurationFormatter.Humanize(summary.TotalTime);
                StatsListeningPlays = summary.TotalPlays.ToString("N0");
                StatsListeningDistinct = summary.DistinctTracks.ToString("N0");

                StatsListeningTopTrack = summary.TopTrack == null
                    ? "Nothing played yet."
                    : $"{summary.TopTrack.Title} — {Common.DurationFormatter.Humanize(TimeSpan.FromSeconds(summary.TopTrack.TotalSeconds))}"
                      + $" over {summary.TopTrack.PlayCount} {(summary.TopTrack.PlayCount == 1 ? "play" : "plays")}";

                // Default and radio music carries no game, so a library that has only ever played
                // those has listening time but no games to rank - say so rather than showing blank.
                var games = summary.TopGames;
                StatsListeningTopGames = (games == null || games.Count == 0)
                    ? "No game music played yet."
                    : string.Join("   ", games.Select(g =>
                        $"{g.GameName ?? "Unknown"} ({Common.DurationFormatter.Humanize(TimeSpan.FromSeconds(g.TotalSeconds))})"));
            }
            catch (Exception ex)
            {
                // A statistics readout is never worth taking the settings dialog down for.
                plugin?.GetErrorHandlerService()?.HandleError(
                    ex, context: "reading listening history for the statistics page", showUserMessage: false);
            }
        }

        // Deliberately two-step, matching DeleteAllMusicCommand: the figures are small but they are
        // the only record of months of listening, and there is no undo.
        public ICommand ClearListeningHistoryCommand => new Common.RelayCommand<object>((a) =>
        {
            var store = plugin?.GetListeningHistoryStore();
            if (store == null)
            {
                return;
            }

            var summary = Services.ListeningInsights.Summarize(store.Snapshot());
            if (summary.TotalPlays == 0 && summary.DistinctTracks == 0)
            {
                PlayniteApi.Dialogs.ShowMessage("There is no listening history to clear.", "UniPlaySong");
                return;
            }

            var answer = PlayniteApi.Dialogs.ShowMessage(
                $"Clear listening history?\n\n"
                + $"{Common.DurationFormatter.Humanize(summary.TotalTime)} across {summary.DistinctTracks} tracks will be forgotten.\n\n"
                + "This action cannot be undone.",
                "UniPlaySong",
                System.Windows.MessageBoxButton.YesNo);

            if (answer != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            store.Clear();
            LoadListeningStats();
            PlayniteApi.Dialogs.ShowMessage("Listening history cleared.", "UniPlaySong");
        });

        // Runs on settings open. Both phases run off the UI thread: the folder walk lists every game folder and
        // sizes every song, which held the settings window for seconds on a large library or a cold disk.
        // Results land through the dispatcher; the Playnite database is only read on the UI thread.
        private void ScanLibraryStats()
        {
            _audioScanCts?.Cancel();
            _audioScanCts = new CancellationTokenSource();
            var ct = _audioScanCts.Token;

            string gamesPath;
            int totalGames;
            try
            {
                gamesPath = Path.Combine(Constants.ExtensionDataPath(PlayniteApi.Paths.ConfigurationPath), Constants.GamesFolderName);
                totalGames = PlayniteApi.Database.Games?.Count ?? 0;
            }
            catch (Exception ex)
            {
                SetLibraryStatsError(ex);
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    ScanLibraryFolders(gamesPath, totalGames, ct);
                }
                catch (Exception ex)
                {
                    OnUiThread(() => SetLibraryStatsError(ex));
                }
            });
        }

        private static void OnUiThread(Action action) => Application.Current?.Dispatcher?.BeginInvoke(action);

        private void SetLibraryStatsError(Exception ex)
        {
            StatsGamesWithMusic = "Error";
            StatsTotalSongs = "Error";
            StatsTotalSize = "Error";
            StatsAvgSongsPerGame = "Error";
            StatsFormatBreakdown = "Error scanning library";
            StatsTopGames = "";
            StatsTotalPlaytime = "Error";
            StatsAvgSongLength = "Error";
            StatsId3Coverage = "Error";
            StatsReducibleSpace = "Error";
            StatsBitrateDistribution = "Error scanning library";
            global::UniPlaySong.Common.GatedLogger.Get().Error(ex, "Error scanning library stats");
        }

        // Phase 1 (worker thread): counts, sizes and formats from the file system alone.
        private void ScanLibraryFolders(string gamesPath, int totalGames, CancellationToken ct)
        {
            if (!Directory.Exists(gamesPath))
            {
                OnUiThread(() =>
                {
                    StatsGamesWithMusic = "0";
                    StatsTotalSongs = "0";
                    StatsTotalSize = "0 MB";
                    StatsAvgSongsPerGame = "0";
                    StatsFormatBreakdown = "No music library found";
                    StatsTopGames = "";
                    StatsTotalPlaytime = "0";
                    StatsAvgSongLength = "0";
                    StatsId3Coverage = "N/A";
                    StatsReducibleSpace = "N/A";
                    StatsBitrateDistribution = "No music library found";
                });
                return;
            }

            int gamesWithMusic = 0;
            int totalSongs = 0;
            long totalBytes = 0;
            var formatCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var gameSongCounts = new Dictionary<string, int>(); // dirName (GUID) → song count
            var allFilePaths = new List<string>();

            foreach (var gameDir in Directory.GetDirectories(gamesPath))
            {
                if (ct.IsCancellationRequested) return;
                var files = Directory.GetFiles(gameDir)
                    .Where(f => Constants.SupportedAudioExtensionsLowercase.Contains(Path.GetExtension(f)))
                    .ToList();

                if (files.Count == 0) continue;

                gamesWithMusic++;
                totalSongs += files.Count;
                gameSongCounts[Path.GetFileName(gameDir)] = files.Count;

                foreach (var file in files)
                {
                    try
                    {
                        allFilePaths.Add(file);
                        totalBytes += new FileInfo(file).Length;
                        var ext = Path.GetExtension(file).ToUpperInvariant().TrimStart('.');
                        if (formatCounts.ContainsKey(ext))
                            formatCounts[ext]++;
                        else
                            formatCounts[ext] = 1;
                    }
                    catch { }
                }
            }

            if (ct.IsCancellationRequested) return;

            double pct = totalGames > 0 ? 100.0 * gamesWithMusic / totalGames : 0;
            string gamesWithMusicText = $"{gamesWithMusic} / {totalGames} ({pct:F0}%)";
            string totalSize = totalBytes >= 1073741824
                ? $"{totalBytes / 1073741824.0:F1} GB"
                : $"{totalBytes / 1048576.0:F1} MB";
            double avgSongs = gamesWithMusic > 0 ? (double)totalSongs / gamesWithMusic : 0;

            // Format distribution (all formats)
            string formatBreakdown = string.Join("   |   ", formatCounts
                .OrderByDescending(kv => kv.Value)
                .Select(kv => $"{kv.Key}: {kv.Value}"));

            var topGames = gameSongCounts.OrderByDescending(kv => kv.Value).Take(5).ToList();

            OnUiThread(() =>
            {
                StatsGamesWithMusic = gamesWithMusicText;
                StatsTotalSongs = totalSongs.ToString("N0");
                StatsTotalSize = totalSize;
                StatsAvgSongsPerGame = $"~{avgSongs:F1}";
                StatsFormatBreakdown = formatBreakdown;
                StatsTopGames = FormatTopGames(topGames);
            });

            // Phase 2: TagLib# scan for audio-level metrics, on this same worker thread
            ScanAudioMetrics(allFilePaths, ct);
        }

        // Top games by song count, folder GUID resolved to the game's name. UI thread: reads the Playnite database.
        private string FormatTopGames(List<KeyValuePair<string, int>> topGames)
        {
            return string.Join("   |   ", topGames.Select(kv =>
            {
                string name = kv.Key;
                if (Guid.TryParse(kv.Key, out Guid gameId))
                {
                    var game = PlayniteApi.Database.Games?.FirstOrDefault(g => g.Id == gameId);
                    if (game != null) name = game.Name;
                }
                // Truncate long names
                if (name.Length > 30) name = name.Substring(0, 27) + "...";
                return $"{name} ({kv.Value})";
            }));
        }

        // Phase 2 (worker thread): TagLib# scan for audio-level metrics (bitrate, duration, ID3 tags)
        private void ScanAudioMetrics(List<string> filePaths, CancellationToken ct)
        {
            try
            {
                var totalDuration = TimeSpan.Zero;
                int filesWithId3 = 0;
                int totalFiles = filePaths.Count;
                long reducibleBytes = 0;
                int reducibleCount = 0;

                var bitrateCounts = new Dictionary<int, int>(); // exact kbps → count

                foreach (var path in filePaths)
                {
                    if (ct.IsCancellationRequested) return;

                    try
                    {
                        using (var file = TagLib.File.Create(path))
                        {
                            var duration = file.Properties?.Duration ?? TimeSpan.Zero;
                            totalDuration += duration;

                            int bitrate = file.Properties?.AudioBitrate ?? 0;

                            if (bitrate > 0)
                            {
                                if (bitrateCounts.ContainsKey(bitrate))
                                    bitrateCounts[bitrate]++;
                                else
                                    bitrateCounts[bitrate] = 1;
                            }

                            // ID3 tag presence — has at least title or artist
                            bool hasTitle = !string.IsNullOrWhiteSpace(file.Tag?.Title);
                            bool hasArtist = file.Tag?.Performers != null
                                             && file.Tag.Performers.Length > 0
                                             && !string.IsNullOrWhiteSpace(file.Tag.Performers[0]);
                            if (hasTitle || hasArtist)
                                filesWithId3++;

                            // Reducible space: files above 128kbps
                            if (bitrate > 128 && duration.TotalSeconds > 0)
                            {
                                long actualSize = new FileInfo(path).Length;
                                long estimatedAt128 = (long)(128000.0 * duration.TotalSeconds / 8.0);
                                long savings = actualSize - estimatedAt128;
                                if (savings > 0)
                                {
                                    reducibleBytes += savings;
                                    reducibleCount++;
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Corrupt or unreadable file — skip
                    }
                }

                if (ct.IsCancellationRequested) return;

                // Format results
                string playtime = FormatLargePlaytime(totalDuration);
                string avgLength = totalFiles > 0
                    ? DeskMediaControl.SongTitleCleaner.FormatDuration(
                          TimeSpan.FromSeconds(totalDuration.TotalSeconds / totalFiles))
                    : "0:00";
                string id3Coverage = totalFiles > 0
                    ? $"{filesWithId3} / {totalFiles} ({100.0 * filesWithId3 / totalFiles:F0}%)"
                    : "N/A";
                string reducible = reducibleCount > 0
                    ? $"{reducibleCount} songs above 128 kbps  |  ~{FormatBytes(reducibleBytes)} recoverable if downsampled to 128 kbps"
                    : "All songs are 128 kbps or below";
                string bitrateDist = FormatBitrateBuckets(bitrateCounts);

                // Marshal to UI thread
                Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                {
                    StatsTotalPlaytime = playtime;
                    StatsAvgSongLength = avgLength;
                    StatsId3Coverage = id3Coverage;
                    StatsReducibleSpace = reducible;
                    StatsBitrateDistribution = bitrateDist;
                }));
            }
            catch
            {
                Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                {
                    StatsTotalPlaytime = "Scan failed";
                    StatsAvgSongLength = "Scan failed";
                    StatsId3Coverage = "Scan failed";
                    StatsReducibleSpace = "Scan failed";
                    StatsBitrateDistribution = "Scan failed";
                }));
            }
        }

        // Moved to Common.DurationFormatter once the dashboard needed the same figure. Kept as a
        // forwarder rather than updating every call site, which would have been a bigger diff than
        // the change it serves.
        private static string FormatLargePlaytime(TimeSpan duration)
        {
            return Common.DurationFormatter.Humanize(duration);
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1073741824)
                return $"{bytes / 1073741824.0:F1} GB";
            return $"{bytes / 1048576.0:F0} MB";
        }

        private static readonly HashSet<int> StandardBitrates = new HashSet<int> { 320, 256, 192, 160, 128, 96, 64, 32 };

        private static string FormatBitrateBuckets(Dictionary<int, int> bitrateCounts)
        {
            if (bitrateCounts.Count == 0)
                return "No bitrate data available";

            // Standard bitrates shown individually, non-standard rolled into two groups
            var parts = new List<string>();
            int otherAbove128 = 0;
            int otherBelow128 = 0;

            foreach (var kv in bitrateCounts)
            {
                if (StandardBitrates.Contains(kv.Key))
                    continue; // handled below in sorted order
                if (kv.Key > 128)
                    otherAbove128 += kv.Value;
                else
                    otherBelow128 += kv.Value;
            }

            // Standard bitrates descending, then "Other" groups last separated by |
            foreach (int br in new[] { 320, 256, 192, 160, 128, 96, 64, 32 })
            {
                int count;
                if (bitrateCounts.TryGetValue(br, out count) && count > 0)
                    parts.Add($"{br} kbps: {count}");
            }

            var otherParts = new List<string>();
            if (otherAbove128 > 0)
                otherParts.Add($"Other (>128 kbps): {otherAbove128}");
            if (otherBelow128 > 0)
                otherParts.Add($"Other (<128 kbps): {otherBelow128}");

            if (otherParts.Count > 0)
                return string.Join("   |   ", parts) + "   |   " + string.Join("   |   ", otherParts);

            return string.Join("   |   ", parts);
        }

        private void UpdateCacheStats()
        {
            try
            {
                var cacheService = plugin.GetSearchCacheService();
                if (cacheService == null)
                {
                    CacheStatsText = "Cache: Not available";
                    return;
                }

                var stats = cacheService.GetCacheStats();
                var sizeMB = stats.SizeBytes / 1024.0 / 1024.0;
                CacheStatsText = $"Cache: {stats.GameCount} games, {stats.EntryCount} entries, {sizeMB:F2} MB";
            }
            catch (Exception ex)
            {
                CacheStatsText = $"Cache: Error loading stats";
                global::UniPlaySong.Common.GatedLogger.Get().Error(ex, "Error updating cache stats");
            }
        }

        public UniPlaySongSettings Settings
        {
            get => settings;
            set
            {
                // Unsubscribe from old settings
                if (settings != null)
                {
                    settings.PropertyChanged -= OnSettingsPropertyChanged;
                }
                
                // Subscribe to new settings
                if (value != null)
                {
                    value.PropertyChanged += OnSettingsPropertyChanged;
                }
                
                settings = value;
                OnPropertyChanged();
            }
        }

        public void BeginEdit()
        {
            // Shortcuts stay off while the window is open (see GlobalHotkeyService.Suspend); EndEdit/CancelEdit resume.
            Hotkeys?.Suspend();

            // Adopt whatever settings are actually in effect before showing them.
            //
            // Playnite calls GetSettings once and this view model is cached for the life of the
            // plugin, so its settings object is the one loaded at startup. Anything that changes
            // settings from OUTSIDE the dialog replaces that object rather than mutating it - the
            // Fullscreen quick menu, a theme's {PluginSettings} binding, the Desktop Calm Down
            // button - and the view model went on holding the startup copy. EndEdit then saved that
            // copy over the newer one, reverting every such change.
            //
            // Reported as "saving any setting turns Calm Down off": the moon lit, the audio dimmed,
            // and the next unrelated save in the dialog quietly put it back. Not specific to Calm
            // Down - that is just the change you can hear.
            //
            // Assigned through the Settings PROPERTY so the setter moves the PropertyChanged
            // subscription off the stale object, as CancelEdit already does.

            var live = plugin.GetSettingsService()?.Current;
            if (live != null && !ReferenceEquals(settings, live))
            {
                Settings = live;
            }

            // Called when settings view is opened
            ScanLibraryStats();
            // Cheap and synchronous - the store is already aggregated, so unlike the library scan
            // above there is nothing to defer.
            LoadListeningStats();
            UpdateCacheStats();
            UpdateHintsDatabaseStatus();
            RefreshMigrationStatus();
            UpdateToolValidation();
            RefreshActiveThemeStatus();
            RefreshRadioPlayThroughGames(); // the game menu changes this list too
            // Reset any stale "Created: …" or "Copy failed: …" message from the prior open
            ActiveThemeCopyResultMessage = null;
            ActiveThemeCopyResultIsError = false;
        }

        // Tool path validation — checks if yt-dlp.exe and ffmpeg.exe exist at configured paths, and that yt-dlp can find deno.exe
        private string _ytDlpStatus = "";
        public string YtDlpStatus { get => _ytDlpStatus; set { _ytDlpStatus = value; OnPropertyChanged(); } }

        private Brush _ytDlpStatusBrush = Brushes.Gray;
        public Brush YtDlpStatusBrush { get => _ytDlpStatusBrush; set { _ytDlpStatusBrush = value; OnPropertyChanged(); } }

        private bool _canUpdateYtDlp;
        public bool CanUpdateYtDlp { get => _canUpdateYtDlp; set { _canUpdateYtDlp = value; OnPropertyChanged(); } }

        private string _denoStatus = "";
        public string DenoStatus { get => _denoStatus; set { _denoStatus = value; OnPropertyChanged(); } }

        private Brush _denoStatusBrush = Brushes.Gray;
        public Brush DenoStatusBrush { get => _denoStatusBrush; set { _denoStatusBrush = value; OnPropertyChanged(); } }

        private string _ffmpegStatus = "";
        public string FfmpegStatus { get => _ffmpegStatus; set { _ffmpegStatus = value; OnPropertyChanged(); } }

        private Brush _ffmpegStatusBrush = Brushes.Gray;
        public Brush FfmpegStatusBrush { get => _ffmpegStatusBrush; set { _ffmpegStatusBrush = value; OnPropertyChanged(); } }

        // Trailer-audio (Experimental) availability — gates the DeferToTrailerAudio setting. Evaluated on settings
        // open in UpdateToolValidation(). The feature needs FFmpeg to extract trailer audio, so the option is disabled
        // (and a note shown) when FFmpeg is not configured. Mirror is exposed so the "Requires FFmpeg" note can bind to
        // it.
        private bool _isTrailerAudioAvailable;
        public bool IsTrailerAudioAvailable
        {
            get => _isTrailerAudioAvailable;
            set { _isTrailerAudioAvailable = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsTrailerAudioEnabled)); }
        }

        private bool _trailerAudioFFmpegMissing;
        public bool TrailerAudioFFmpegMissing
        {
            get => _trailerAudioFFmpegMissing;
            set { _trailerAudioFFmpegMissing = value; OnPropertyChanged(); }
        }

        // The DeferToTrailerAudio radio is enabled only when default music is on AND FFmpeg is
        // configured — keeps it consistent with the sibling DefaultMusicSource radios (which all
        // gate on EnableDefaultMusic) while also requiring FFmpeg for this source specifically.
        public bool IsTrailerAudioEnabled =>
            IsTrailerAudioAvailable && (Settings?.EnableDefaultMusic == true);

        // Cached version probe — avoids re-running yt-dlp.exe --version on every settings open. Keyed by (path,
        // last-write-time). Path-only caching missed in-place updates: when a user replaces yt-dlp.exe with a newer
        // binary at the same path, the cache returned the stale version. Adding mtime to the key catches both
        // Browse-to-same-path and "user updated yt-dlp without re-Browsing" cases. File.GetLastWriteTimeUtc is a cheap
        // syscall — doesn't trigger AV scans the way reading the file would.
        private string _cachedYtDlpVersionPath = null;
        private long _cachedYtDlpVersionMtimeTicks = 0;
        private string _cachedYtDlpVersion = null;

        public void UpdateToolValidation()
        {
            var ytdlp = Settings?.YtDlpPath;
            var ytdlpExists = !string.IsNullOrWhiteSpace(ytdlp) && File.Exists(ytdlp);
            CanUpdateYtDlp = ytdlpExists;

            if (!ytdlpExists)
            {
                YtDlpStatus = "✗ Not found";
                YtDlpStatusBrush = Brushes.IndianRed;
            }
            else
            {
                // Probe version. Async-fire-and-update so the settings dialog opens instantly
                // even if yt-dlp.exe is slow to respond. Synchronous would block the UI thread
                // for ~50-200ms per open which is noticeable.
                YtDlpStatus = "✓ Found · checking version…";
                YtDlpStatusBrush = Brushes.Gray;

                System.Threading.Tasks.Task.Run(() =>
                {
                    var (status, brush) = ResolveYtDlpVersionStatus(ytdlp);
                    System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                    {
                        YtDlpStatus = status;
                        YtDlpStatusBrush = brush;
                    });
                });
            }

            var deno = Downloaders.DenoLocator.Find(ytdlp, Environment.GetEnvironmentVariable("PATH"));
            var denoFound = deno != null;
            DenoStatus = denoFound ? $"✓ Found · {deno}" : "✗ Not found. Put deno.exe in the same folder as yt-dlp.exe.";
            DenoStatusBrush = denoFound ? Brushes.MediumSeaGreen : Brushes.IndianRed;

            var ffmpeg = Settings?.FFmpegPath;
            var ffmpegConfigured = !string.IsNullOrWhiteSpace(ffmpeg) && File.Exists(ffmpeg);
            FfmpegStatus = ffmpegConfigured ? "✓ Found" : "✗ Not found";
            FfmpegStatusBrush = ffmpegConfigured ? Brushes.MediumSeaGreen : Brushes.IndianRed;

            // Trailer-audio extraction needs FFmpeg configured. Use the same cheap path check as the status label above (no
            // process spawn) so the gate and the label agree and opening Settings never stalls. A present-but-broken FFmpeg
            // is handled at runtime: extraction fails and the game falls back to silence.
            IsTrailerAudioAvailable = ffmpegConfigured;
            TrailerAudioFFmpegMissing = !ffmpegConfigured;
        }

        // Runs `yt-dlp.exe --version` and returns "✓ Found · v<version>", or "⚠ Outdated · …". Caches the version
        // per-path so repeated settings opens don't re-shell. Failure modes (process won't
        // start, output unparseable) fall back to "✓ Found" without a version label.
        private (string status, Brush brush) ResolveYtDlpVersionStatus(string ytDlpPath)
        {
            try
            {
                string version;
                long mtimeTicks = 0;
                try { mtimeTicks = File.GetLastWriteTimeUtc(ytDlpPath).Ticks; } catch { }

                if (string.Equals(_cachedYtDlpVersionPath, ytDlpPath, System.StringComparison.OrdinalIgnoreCase)
                    && _cachedYtDlpVersionMtimeTicks == mtimeTicks
                    && mtimeTicks != 0
                    && !string.IsNullOrEmpty(_cachedYtDlpVersion))
                {
                    version = _cachedYtDlpVersion;
                }
                else
                {
                    version = Downloaders.YtDlpTool.QueryVersion(ytDlpPath);
                    if (!string.IsNullOrEmpty(version))
                    {
                        _cachedYtDlpVersionPath = ytDlpPath;
                        _cachedYtDlpVersionMtimeTicks = mtimeTicks;
                        _cachedYtDlpVersion = version;
                    }
                }

                if (string.IsNullOrEmpty(version))
                {
                    return ("✓ Found", Brushes.MediumSeaGreen);
                }

                return Downloaders.YtDlpTool.IsOutdated(version, DateTime.Today)
                    ? ($"⚠ Outdated · v{version}", Brushes.Orange)
                    : ($"✓ Found · v{version}", Brushes.MediumSeaGreen);
            }
            catch
            {
                return ("✓ Found", Brushes.MediumSeaGreen);
            }
        }

        public void CancelEdit()
        {
            _audioScanCts?.Cancel();
            _jinglePreviewPlayer?.Stop();
            _jinglePreviewPlayer?.Close();
            _jinglePreviewPlayer = null;

            var savedSettings = plugin.LoadPluginSettings<UniPlaySongSettings>();
            if (savedSettings != null)
            {
                // Go through the Settings PROPERTY (not the field): the setter unsubscribes
                // OnSettingsPropertyChanged from the discarded object and re-subscribes to this one.
                // Direct-assigning the field left the old settings object subscribed forever (leak).
                Settings = savedSettings;
                // DefaultMusicPath is NOT modified - it remains separate and untouched
            }
            Hotkeys?.Resume();
        }

        public void EndEdit()
        {
            _audioScanCts?.Cancel();
            _jinglePreviewPlayer?.Stop();
            _jinglePreviewPlayer?.Close();
            _jinglePreviewPlayer = null;

            var errorHandler = plugin.GetErrorHandlerService();
            
            errorHandler?.Try(
                () =>
                {
                    // Validate settings before saving
                    if (!VerifySettings(out var errors))
                    {
                        var errorMessage = "Settings validation failed:\n\n" + string.Join("\n", errors);
                        throw new InvalidOperationException(errorMessage);
                    }

                    // Validate native music file if UseNativeMusicAsDefault is enabled before saving
                    // DefaultMusicPath is NOT modified - it remains separate
                    if (settings?.UseNativeMusicAsDefault == true && settings?.EnableDefaultMusic == true)
                    {
                        var settingsService = plugin.GetSettingsService();
                        settingsService?.ValidateNativeMusicFile(settings, showErrors: true);
                    }
                    
                    plugin.SavePluginSettings(settings);

                    // Sync toast settings to DialogHelper
                    DialogHelper.SyncToastSettings(settings);

                    // Notify plugin that settings were saved so it can reload them
                    plugin.OnSettingsSaved();
                },
                context: "saving settings",
                showUserMessage: true
            );
            Hotkeys?.Resume();
        }

        public bool VerifySettings(out List<string> errors)
        {
            var settingsService = plugin.GetSettingsService();
            if (settingsService != null)
            {
                errors = settingsService.ValidateSettings(settings);
                return errors.Count == 0;
            }
            
            // Fallback validation if SettingsService is not available
            errors = new List<string>();
            if (settings == null)
            {
                errors.Add("Settings cannot be null");
                return false;
            }
            return true;
        }
    }

    // One entry in the Experimental tab's audio-buffer dropdown.
    public class AudioBufferOption
    {
        public int Samples { get; set; }
        public string Label { get; set; }

        // Latencies are measured on this codebase at 44100Hz, not computed, so the labels say what
        // a user will actually hear. Powers of two only — Mix_OpenAudio expects one, and anything
        // else fails the device open and takes all audio down for the session.
        public static List<AudioBufferOption> All { get; } = new List<AudioBufferOption>
        {
            new AudioBufferOption { Samples = 512,  Label = "512 — lowest latency (~9ms), most likely to crackle" },
            new AudioBufferOption { Samples = 1024, Label = "1024 — low latency (~19ms)" },
            new AudioBufferOption { Samples = 2048, Label = "2048 — default (~45ms)" },
            new AudioBufferOption { Samples = 4096, Label = "4096 — safest against dropouts (~90ms)" },
            new AudioBufferOption { Samples = 8192, Label = "8192 — last resort for stubborn crackling (~180ms)" },
        };
    }
}

