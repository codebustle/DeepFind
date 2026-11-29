using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DeepFind.App;

/// <summary>Keep the initial native window within its monitor's usable work area.</summary>
internal static class WindowPlacement
{
    public static void Attach(Window window)
    {
        // WPF startup centering can leave a window larger than the work area
        // at high DPI. Fit after initial layout, without constraining later
        // user resizing, snapping or maximizing.
        window.Loaded += OnLoaded;
        window.ContentRendered += OnContentRendered;
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window) return;
        window.Loaded -= OnLoaded;
        Fit(window);
    }

    private static void OnContentRendered(object? sender, EventArgs e)
    {
        if (sender is not Window window) return;
        window.ContentRendered -= OnContentRendered;
        // Some startup layouts finish sizing only after Loaded.
        Fit(window);
    }

    private static void Fit(Window window)
    {
        if (window.WindowState != WindowState.Normal) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || !GetWindowRect(handle, out var bounds)) return;

        const uint nearestMonitor = 2;
        var monitor = MonitorFromWindow(handle, nearestMonitor);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return;

        // Both native rectangles use screen coordinates. Keep the calculation
        // in these units to avoid mixing DPI-scaled WPF DIPs with screen pixels.
        var work = info.WorkArea;
        var width = Math.Min(bounds.Right - bounds.Left, work.Right - work.Left);
        var height = Math.Min(bounds.Bottom - bounds.Top, work.Bottom - work.Top);
        if (width <= 0 || height <= 0) return;
        var left = Math.Clamp(bounds.Left, work.Left, work.Right - width);
        var top = Math.Clamp(bounds.Top, work.Top, work.Bottom - height);
        if (left == bounds.Left && top == bounds.Top && width == bounds.Right - bounds.Left &&
            height == bounds.Bottom - bounds.Top) return;

        const uint noZOrder = 0x0004, noActivate = 0x0010;
        _ = SetWindowPos(handle, IntPtr.Zero, left, top, width, height, noZOrder | noActivate);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public NativeRect MonitorArea, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
