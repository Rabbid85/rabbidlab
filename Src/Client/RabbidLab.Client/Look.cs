using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>colours and parts of the small windows with a title bar, always dark</summary>
internal static class Look
{
    public static readonly Color Night = Color.FromArgb(0x0F, 0x0F, 0x12);
    public static readonly Color Field = Color.FromArgb(0x16, 0x16, 0x19);
    public static readonly Color Line = Color.FromArgb(0x27, 0x27, 0x2A);
    public static readonly Color Ink = Color.FromArgb(0xEC, 0xEC, 0xEF);
    public static readonly Color Muted = Color.FromArgb(0xA1, 0xA1, 0xAA);
    public static readonly Color Amber = Color.FromArgb(0xF2, 0xBE, 0x6B);
    public static readonly Color Red = Color.FromArgb(0xFF, 0x6B, 0x7D);
    public static readonly Color Green = Color.FromArgb(0x5F, 0xD4, 0xA0);

    private const int ShieldIcon = 77;
    private const int SmallIcon = 0x101;
    private const int DarkTitleBar = 20;
    private const int CornerPreference = 33;
    private const int RoundCorners = 2;

    private static readonly Font ButtonFont = new("Segoe UI Semibold", 9.75f);

    /// <summary>the lab's, the tray icon keeps it up to date</summary>
    public static Color Accent { get; set; } = Color.FromArgb(0x59, 0x00, 0xFF);

    public static Button Button(string text, bool primary)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 36),
            Padding = new Padding(10, 0, 10, 0),
            Margin = new Padding(8, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Field,
            ForeColor = primary ? Color.White : Ink,
            Font = ButtonFont,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Line;
        if (primary)
        {
            button.EnabledChanged += (_, _) => button.BackColor = button.Enabled ? Accent : Line;
        }

        return button;
    }

    /// <summary>puts a text box in a thin frame that turns the accent while you type in it</summary>
    public static Panel Box(TextBox box)
    {
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Field;
        box.ForeColor = Ink;
        box.Dock = DockStyle.Fill;

        var inside = new Panel { Dock = DockStyle.Fill, BackColor = Field, Padding = new Padding(9, 7, 9, 0) };
        inside.Controls.Add(box);

        var frame = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Line, Padding = new Padding(1) };
        frame.Controls.Add(inside);
        box.Enter += (_, _) => frame.BackColor = Accent;
        box.Leave += (_, _) => frame.BackColor = Line;
        return frame;
    }

    /// <summary>Windows' shield, for a button that asks for an administrator</summary>
    public static void Shield(Button button)
    {
        var info = new StockIcon { Size = Marshal.SizeOf<StockIcon>() };
        if (SHGetStockIconInfo(ShieldIcon, SmallIcon, ref info) != 0 || info.Icon == IntPtr.Zero)
        {
            return;
        }

        using (var icon = Icon.FromHandle(info.Icon))
        {
            button.Image = icon.ToBitmap();
        }
        DestroyIcon(info.Icon);

        // the space keeps the word off the shield
        button.TextImageRelation = TextImageRelation.ImageBeforeText;
        button.Text = " " + button.Text;
    }

    /// <summary>scales a window made for 96 dpi to the screen it opened on, once</summary>
    public static void Fit(Form window)
    {
        float dpi = ScreenDpi.Of(window.Handle);
        if (dpi == 0)
        {
            using var graphics = window.CreateGraphics();
            dpi = graphics.DpiX;
        }

        var scale = dpi / 96f;
        if (Math.Abs(scale - 1f) <= 0.01f)
        {
            return;
        }

        window.Scale(new SizeF(scale, scale));
        var area = Screen.FromControl(window).WorkingArea;
        window.Location = new Point(area.Left + (area.Width - window.Width) / 2, area.Top + (area.Height - window.Height) / 2);
    }

    /// <summary>does nothing before Windows 10</summary>
    public static void DarkTitle(IntPtr window) => SetFrame(window, DarkTitleBar, 1);

    /// <summary>does nothing before Windows 11</summary>
    public static void Rounded(IntPtr window) => SetFrame(window, CornerPreference, RoundCorners);

    private static void SetFrame(IntPtr window, int attribute, int value)
    {
        try
        {
            DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // Server Core may come without dwmapi.dll
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StockIcon
    {
        public int Size;
        public IntPtr Icon;
        public int SystemIndex;
        public int Index;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("shell32.dll")]
    private static extern int SHGetStockIconInfo(int id, int flags, ref StockIcon info);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
