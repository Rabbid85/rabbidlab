using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>how big Windows wants things on a screen, 96 is 100 percent. Control.DeviceDpi needs .NET Framework 4.7</summary>
internal static class ScreenDpi
{
    /// <summary>WM_DPICHANGED, a window moved to a screen with another scale. .NET Framework doesn't pass it on by itself</summary>
    public const int ChangedMessage = 0x02E0;

    /// <summary>the main screen when we started, that's what new windows are made for</summary>
    public static int AtStart { get; } = ReadMainScreen();

    /// <summary>0 when Windows is too old to say</summary>
    public static int Of(IntPtr window)
    {
        try
        {
            return (int) GetDpiForWindow(window);
        }
        catch (EntryPointNotFoundException)
        {
            return 0;
        }
    }

    /// <summary>the new dpi in ChangedMessage, and where Windows wants the window's corner</summary>
    public static (int Dpi, Point Corner) Read(Message message)
    {
        var place = Marshal.PtrToStructure<Place>(message.LParam);
        var dpi = (int) ((long) message.WParam & 0xFFFF);
        return (dpi, new Point(place.Left, place.Top));
    }

    private static int ReadMainScreen()
    {
        using var screen = Graphics.FromHwnd(IntPtr.Zero);
        return (int) Math.Round(screen.DpiX);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
}
