using System;
using System.Windows;

namespace UniPlaySong.Common
{
    // Keeps a window inside the work area of the monitor it opened on
    internal static class WindowFit
    {
        // Shrinks what does not fit, then slides the window back inside; a window that fits is returned unchanged
        internal static Rect Fit(Rect window, Rect workArea)
        {
            double width = Math.Min(window.Width, workArea.Width);
            double height = Math.Min(window.Height, workArea.Height);
            double left = Math.Max(workArea.Left, Math.Min(window.Left, workArea.Right - width));
            double top = Math.Max(workArea.Top, Math.Min(window.Top, workArea.Bottom - height));
            return new Rect(left, top, width, height);
        }
    }
}
