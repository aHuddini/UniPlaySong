using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using UniPlaySong.Common;

namespace UniPlaySong
{
    // Shell only. Every tab's content — and the handlers that go with it — lives in its own
    // UserControl under Controls/Settings/.
    public partial class UniPlaySongSettingsView : UserControl
    {
        public UniPlaySongSettingsView()
        {
            InitializeComponent();
            // DO NOT set DataContext manually - Playnite sets it automatically
            // to the ISettings object returned by GetSettings()
            Loaded += (s, e) => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(KeepWindowOnScreen));
        }

        // Playnite opens plugin settings (the sidebar button's window) at a fixed 700x600, which on a small or
        // high-scaling screen runs off the bottom with Save out of reach. Deferred so the window is placed first.
        private void KeepWindowOnScreen()
        {
            var window = Window.GetWindow(this);
            if (window == null || window.WindowState != WindowState.Normal) return;
            var workArea = MonitorWorkArea.Of(window);
            if (workArea == null) return;

            var current = new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
            var fitted = WindowFit.Fit(current, workArea.Value);
            if (fitted == current) return;

            window.Left = fitted.Left;
            window.Top = fitted.Top;
            window.Width = fitted.Width;
            window.Height = fitted.Height;
        }
    }
}
