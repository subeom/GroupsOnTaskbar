using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Graphics;

namespace GroupsOnTaskbar.App.Interop;

public static class NativeMethods
{
    private const int MonitorDefaultToNearest = 2;
    private const int MonitorDpiTypeEffectiveDpi = 0;
    private const int ShowWindowCommandShow = 5;
    private const int StandardDpi = 96;

    public static PointInt32 GetCursorPosition()
    {
        if (!GetCursorPos(out var point))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        return new PointInt32(point.X, point.Y);
    }

    public static int GetEffectiveDpi(PointInt32 point)
    {
        var nativePoint = new POINT { X = point.X, Y = point.Y };
        var monitor = MonitorFromPoint(nativePoint, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero
            || GetDpiForMonitor(
                monitor,
                MonitorDpiTypeEffectiveDpi,
                out var dpiX,
                out _) != 0)
        {
            return StandardDpi;
        }

        return (int)dpiX;
    }

    public static bool IsWindowVisible(IntPtr windowHandle)
        => windowHandle != IntPtr.Zero && IsWindowVisibleCore(windowHandle);

    public static void ShowWindow(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException("The launcher window handle is not initialized.");
        }

        ShowWindowCore(windowHandle, ShowWindowCommandShow);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT point, int flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(
        IntPtr monitor,
        int dpiType,
        out uint dpiX,
        out uint dpiY);

    [DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisibleCore(IntPtr windowHandle);

    [DllImport("user32.dll", EntryPoint = "ShowWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowCore(IntPtr windowHandle, int command);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;

        public int Y;
    }
}
