using System;
using System.Collections;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace UniPlaySong.Features.MusicInfoCard
{
    // A second Music Info Card entry where Playnite keeps its own game actions: right below "Create Desktop
    // Shortcut" in Desktop's right-click menu, and right below Play/Install in Fullscreen's game menu. The plugin
    // API only reaches the Extensions block in both, so the entry is inserted into Playnite's menu as it opens.
    // Any failure leaves Playnite's menu untouched; the entry in the UniPlaySong submenu stays the dependable path.
    // "Play Next in Radio Queue" follows it, while Radio Mode plays game music.
    internal static class MusicInfoCardMenuEntries
    {
        private static readonly ILogger Logger = global::UniPlaySong.Common.GatedLogger.Get();

        private const string EntryTitle = "Music Info Card";
        private const string RadioEntryTitle = "Play Next in Radio Queue";
        private const string EntryTag = "UPS_MusicInfoCard";

        private static bool _registered;
        private static IPlayniteAPI _api;
        private static Func<Game, bool> _hasMusic;
        private static Action<Game> _show;
        private static Action<Game> _playNextInRadio;
        private static Func<UniPlaySongSettings> _getSettings; // read live: Settings -> UI can hide either entry

        public static void Attach(IPlayniteAPI api, Func<Game, bool> hasMusic, Action<Game> show, bool isFullscreen,
            Func<UniPlaySongSettings> getSettings, Action<Game> playNextInRadio)
        {
            _api = api;
            _hasMusic = hasMusic;
            _show = show;
            _getSettings = getSettings;
            _playNextInRadio = playNextInRadio;

            // Class handlers can't be removed, so register once per process.
            if (_registered) return;
            _registered = true;

            if (isFullscreen)
                EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnWindowLoaded));
            else
                EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(OnContextMenuOpened));
        }

        private static void OnContextMenuOpened(object sender, RoutedEventArgs e)
        {
            if (!(sender is ContextMenu menu) || menu.GetType().Name != "GameMenu") return;

            // Playnite fills this menu in its own Opened handler, which runs after class handlers. Normal priority
            // runs once it has, and before the menu's first render, so the entry never pops in.
            menu.Dispatcher.BeginInvoke(new Action(() => InsertDesktopEntry(menu)), DispatcherPriority.Normal);
        }

        private static void InsertDesktopEntry(ContextMenu menu)
        {
            try
            {
                var settings = _getSettings?.Invoke();
                bool card = settings?.DesktopMenuMusicInfoCardShortcut != false;
                bool radio = RadioQueueOn(settings);
                if (!card && !radio) return;
                var selected = _api?.MainView?.SelectedGames?.Take(2).ToList();
                if (selected == null || selected.Count != 1) return;
                var game = selected[0];
                if (!_hasMusic(game)) return;
                if (menu.Items.OfType<MenuItem>().Any(i => Equals(i.Tag, EntryTag))) return;

                // Matched by its translated label, so every Playnite language works.
                var shortcutLabel = ResourceProvider.GetString("LOCCreateDesktopShortcut");
                var shortcut = menu.Items.OfType<MenuItem>().FirstOrDefault(i => (i.Header as string) == shortcutLabel);
                if (shortcut == null) return;

                int at = menu.Items.IndexOf(shortcut) + 1;
                if (card)
                    menu.Items.Insert(at++, new MenuItem
                    {
                        Header = EntryTitle,
                        Tag = EntryTag,
                        Icon = DesktopIcon(shortcut.Icon as TextBlock, MusicGlyph),
                        Command = new RelayCommand(() => _show(game))
                    });
                if (radio)
                    menu.Items.Insert(at, new MenuItem
                    {
                        Header = RadioEntryTitle,
                        Tag = EntryTag,
                        Icon = DesktopIcon(shortcut.Icon as TextBlock, NextGlyph),
                        Command = new RelayCommand(() => _playNextInRadio?.Invoke(game))
                    });
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Could not add the Music Info Card entry to the game menu");
            }
        }

        private static void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (!(sender is Window window) || window.GetType().Name != "GameMenuWindow") return;
            var settings = _getSettings?.Invoke();
            bool card = settings?.FullscreenMenuMusicInfoCardGameMenu != false;
            bool radio = RadioQueueOn(settings);
            if (!card && !radio) return;

            try
            {
                var vm = window.DataContext;
                var vmType = vm?.GetType();
                if (!(vmType?.GetProperty("Game")?.GetValue(vm) is Game game) || !_hasMusic(game)) return;
                if (!(vmType.GetProperty("GameItems")?.GetValue(vm) is IList items)) return;

                // GameActionItem(RelayCommandBase command, string title): its Template is then set to a copy of
                // the theme's own button layout carrying a music icon.
                var itemType = items.GetType().GetGenericArguments().FirstOrDefault();
                var ctor = itemType?.GetConstructor(new[] { typeof(RelayCommandBase), typeof(string) });
                var templateProperty = itemType?.GetProperty("Template");
                if (ctor == null || templateProperty == null) return;
                var titleProperty = itemType.GetProperty("Title");
                if (items.Cast<object>().Any(i => titleProperty?.GetValue(i) is string t && (t == EntryTitle || t == RadioEntryTitle))) return;

                var close = vmType.GetMethod("Close", Type.EmptyTypes);
                object Entry(string title, string glyph, Action<Game> run)
                {
                    var command = new RelayCommand(() =>
                    {
                        close?.Invoke(vm, null);
                        // Run once the game menu has gone, so a card takes focus rather than the closing menu.
                        window.Dispatcher.BeginInvoke(new Action(() => run?.Invoke(game)));
                    });
                    var entry = ctor.Invoke(new object[] { command, title });
                    templateProperty.SetValue(entry, FullscreenTemplate(glyph));
                    return entry;
                }

                // Index 0 is always Play or Install.
                int at = Math.Min(1, items.Count);
                if (card) items.Insert(at++, Entry(EntryTitle, MusicGlyph, _show));
                if (radio) items.Insert(at, Entry(RadioEntryTitle, NextGlyph, _playNextInRadio));
                CollectionViewSource.GetDefaultView(items).Refresh();

                // Refresh rebuilds the buttons, and the list's own Loaded (where Playnite focuses its first button)
                // runs after this window-level handler, while there are none: the menu opened with nothing focused
                // and dead to the D-pad (#103). Once layout has rebuilt them, focus the first, as Playnite would.
                window.Dispatcher.BeginInvoke(new Action(() => FocusFirstItem(window)), DispatcherPriority.Loaded);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Could not add the Music Info Card entry to the Fullscreen game menu");
            }
        }

        // Playnite's FocusBinding rule: the first focusable, visible element in the item list. Skipped when focus is
        // already in the list, so a theme or Playnite that got there first is left alone.
        private static void FocusFirstItem(Window window)
        {
            var host = window.FindName("PART_ItemsHost") as DependencyObject ?? window;
            for (var el = Keyboard.FocusedElement as DependencyObject; el != null; el = VisualTreeHelper.GetParent(el))
                if (el == host && el != window) return;

            var first = Descendants(host).OfType<FrameworkElement>().FirstOrDefault(el => el.Focusable && el.IsVisible);
            first?.Focus();
        }

        private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var d in Descendants(child)) yield return d;
            }
        }

        // Radio Mode playing game music: Spotify radio has no UPS queue to jump.
        private static bool RadioQueueOn(UniPlaySongSettings s)
            => s?.RadioModeEnabled == true && s.RadioMusicSource != RadioMusicSource.Spotify;

        // IcoFont "ui-next" and (below) "music", verified against Playnite's bundled icofont.ttf.
        private const string NextGlyph = "";
        private const string MusicGlyph = "";

        // Sized and coloured like the theme's own shortcut icon. Bound, not copied: on the first open of a session
        // that icon hasn't resolved its theme brush yet, and a copy came out black on a dark menu. Always IcoFont:
        // the glyph is an IcoFont code, so a theme drawing that icon in another font must not lend its font here.
        private static TextBlock DesktopIcon(TextBlock reference, string glyph)
        {
            var icon = new TextBlock { Text = glyph, FontWeight = FontWeights.Light };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "FontIcoFont");
            if (reference != null)
            {
                icon.SetBinding(TextBlock.FontSizeProperty, new Binding(nameof(TextBlock.FontSize)) { Source = reference });
                icon.SetBinding(TextBlock.FontWeightProperty, new Binding(nameof(TextBlock.FontWeight)) { Source = reference });
                icon.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(TextBlock.Foreground)) { Source = reference });
            }
            else
            {
                icon.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            }
            return icon;
        }

        // The theme's own Extensions row with our icon, so the entry matches the rest of the menu in any theme.
        // A theme without that template gets a plain icon-and-title row.
        private static DataTemplate FullscreenTemplate(string glyph)
            => ResourceProvider.GetResource("GameMenuExtensionsTemplate") is DataTemplate theme
                ? ThemedTemplate(theme, glyph)
                : PlainTemplate(glyph);

        // Renders the theme's template unchanged, then swaps its icon's glyph once loaded. Rebuilding the row
        // instead (1.9.6) lost everything a theme sets through styles and wrappers: Solaris's icon badge (#103).
        internal static DataTemplate ThemedTemplate(DataTemplate theme, string glyph)
        {
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetBinding(ContentPresenter.ContentProperty, new Binding());
            presenter.SetValue(ContentPresenter.ContentTemplateProperty, theme);
            presenter.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
            {
                var icon = FindIcon((DependencyObject)s);
                if (icon == null) return;
                icon.Text = glyph;
                // The glyph is an IcoFont code, so a theme drawing its icon in another font must not lend it here
                icon.SetResourceReference(TextBlock.FontFamilyProperty, "FontIcoFont");
            }));
            return new DataTemplate { VisualTree = presenter };
        }

        private static DataTemplate PlainTemplate(string glyph)
        {
            var icon = new FrameworkElementFactory(typeof(TextBlock));
            icon.SetValue(TextBlock.TextProperty, glyph);
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "FontIcoFont");
            icon.SetValue(TextBlock.FontSizeProperty, 24.0);
            icon.SetValue(FrameworkElement.WidthProperty, 25.0);
            icon.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            var title = new FrameworkElementFactory(typeof(TextBlock));
            title.SetBinding(TextBlock.TextProperty, new Binding());
            title.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            panel.AppendChild(icon);
            panel.AppendChild(title);
            return new DataTemplate { VisualTree = panel };
        }

        // The icon is the first TextBlock with text that isn't bound (the title is {Binding}).
        private static TextBlock FindIcon(DependencyObject node)
        {
            if (node is TextBlock tb && BindingOperations.GetBinding(tb, TextBlock.TextProperty) == null
                && !string.IsNullOrEmpty(tb.Text)) return tb;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var found = FindIcon(VisualTreeHelper.GetChild(node, i));
                if (found != null) return found;
            }
            return null;
        }
    }
}
