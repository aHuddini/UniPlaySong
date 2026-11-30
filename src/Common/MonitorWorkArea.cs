using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace UniPlaySong.Common
{
    // Win32 lookup of a window's monitor; WPF's SystemParameters.WorkArea only knows the primary monitor
    internal static class MonitorWorkArea
    {
        // The monitor's work area (taskbar excluded) in WPF units, or null before the window has a handle
        internal static Rect? Of(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var source = PresentationSource.FromVisual(window);
            if (handle == IntPtr.Zero || source?.CompositionTarget == null) return null;

            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromWindow(handle, MonitorDefaultToNearest), ref info)) return null;

            var toWpf = source.CompositionTarget.TransformFromDevice;
            var topLeft = toWpf.Transform(new Point(info.Work.Left, info.Work.Top));
            var bottomRight = toWpf.Transform(new Point(info.Work.Right, info.Work.Bottom));
            return new Rect(topLeft, bottomRight);
        }

        private const uint MonitorDefaultToNearest = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    }
}
