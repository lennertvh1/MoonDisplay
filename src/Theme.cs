using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MoonDisplay;

/// <summary>Kleuren en lettertypes in Windows 11-stijl; volgt licht/donker en de accentkleur van Windows.</summary>
public sealed class Theme
{
    public bool Dark { get; }
    public Color Window { get; }        // achtergrond inhoud
    public Color Sidebar { get; }       // achtergrond navigatie
    public Color Card { get; }
    public Color CardHover { get; }
    public Color Border { get; }
    public Color Divider { get; }
    public Color Text { get; }
    public Color SubText { get; }
    public Color Accent { get; }
    public Color AccentText { get; }    // tekst op accentknop
    public Color Input { get; }
    public Color NavHover { get; }
    public Color NavSelected { get; }
    public Color Success => Dark ? Color.FromArgb(108, 203, 95) : Color.FromArgb(15, 123, 15);
    public Color Warning => Dark ? Color.FromArgb(252, 225, 0) : Color.FromArgb(157, 93, 0);
    public Color Danger => Dark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28);
    public Color Streaming => Dark ? Color.FromArgb(96, 205, 255) : Color.FromArgb(0, 95, 184);

    public Font Body { get; }
    public Font BodyStrong { get; }
    public Font Caption { get; }
    public Font Subtitle { get; }
    public Font Title { get; }
    public Font Mono { get; }
    public string IconFamily { get; }

    public static Theme Current { get; private set; } = new();
    public static void Reload() => Current = new Theme();

    Theme()
    {
        Dark = ReadDark();
        if (Dark)
        {
            Window = Color.FromArgb(32, 32, 32);
            Sidebar = Color.FromArgb(28, 28, 28);
            Card = Color.FromArgb(43, 43, 43);
            CardHover = Color.FromArgb(50, 50, 50);
            Border = Color.FromArgb(29, 29, 29);
            Divider = Color.FromArgb(29, 29, 29);
            Text = Color.FromArgb(255, 255, 255);
            SubText = Color.FromArgb(200, 200, 200);
            Input = Color.FromArgb(45, 45, 45);
            NavHover = Color.FromArgb(45, 45, 45);
            NavSelected = Color.FromArgb(50, 50, 50);
        }
        else
        {
            Window = Color.FromArgb(243, 243, 243);
            Sidebar = Color.FromArgb(238, 238, 238);
            Card = Color.FromArgb(251, 251, 251);
            CardHover = Color.FromArgb(246, 246, 246);
            Border = Color.FromArgb(229, 229, 229);
            Divider = Color.FromArgb(234, 234, 234);
            Text = Color.FromArgb(27, 27, 27);
            SubText = Color.FromArgb(96, 96, 96);
            Input = Color.FromArgb(255, 255, 255);
            NavHover = Color.FromArgb(230, 230, 230);
            NavSelected = Color.FromArgb(225, 225, 225);
        }
        var acc = ReadAccent() ?? Color.FromArgb(0, 103, 192);
        Accent = Dark ? Blend(acc, Color.White, 0.45) : acc;
        AccentText = Dark ? Color.Black : Color.White;

        string ui = HasFont("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
        string display = HasFont("Segoe UI Variable Display") ? "Segoe UI Variable Display" : "Segoe UI";
        Body = new Font(ui, 9.75f);
        BodyStrong = new Font(ui, 9.75f, FontStyle.Bold);
        Caption = new Font(ui, 8.75f);
        Subtitle = new Font(display, 12.5f, FontStyle.Bold);
        Title = new Font(display, 20f, FontStyle.Bold);
        Mono = new Font(HasFont("Cascadia Mono") ? "Cascadia Mono" : "Consolas", 9f);
        IconFamily = HasFont("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    }

    public Font Icon(float size) => new(IconFamily, size);

    public static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    static HashSet<string>? _fonts;
    static bool HasFont(string name)
    {
        if (_fonts == null)
        {
            using var col = new InstalledFontCollection();
            _fonts = new HashSet<string>(col.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        }
        return _fonts.Contains(name);
    }

    static bool ReadDark()
    {
        var force = Environment.GetEnvironmentVariable("MOONDISPLAY_THEME");
        if (force != null) return force.Equals("dark", StringComparison.OrdinalIgnoreCase);
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    static Color? ReadAccent()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int abgr)
            {
                uint v = unchecked((uint)abgr);
                return Color.FromArgb((int)(v & 0xFF), (int)((v >> 8) & 0xFF), (int)((v >> 16) & 0xFF));
            }
        }
        catch { }
        return null;
    }

    // ---- Win32-afwerking ----
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wp, string lp);

    /// <summary>Donkere titelbalk en titelbalkkleur (Windows 11).</summary>
    public void StyleTitleBar(Form f)
    {
        try { StyleTitleBarCore(f); } catch { /* oudere Windows-versie */ }
    }

    void StyleTitleBarCore(Form f)
    {
        int dark = Dark ? 1 : 0;
        DwmSetWindowAttribute(f.Handle, 20, ref dark, 4);              // DWMWA_USE_IMMERSIVE_DARK_MODE
        int caption = Sidebar.R | (Sidebar.G << 8) | (Sidebar.B << 16);
        DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);           // DWMWA_CAPTION_COLOR
        int corner = 2;
        DwmSetWindowAttribute(f.Handle, 33, ref corner, 4);            // afgeronde hoeken
    }

    /// <summary>Donkere scrollbalken e.d. voor standaard-controls.</summary>
    public void StyleNative(Control c)
    {
        if (!Dark) return;
        void apply(object? s, EventArgs e) { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } }
        if (c.IsHandleCreated) apply(null, EventArgs.Empty); else c.HandleCreated += apply;
    }

    /// <summary>Grijze voorbeeldtekst in een leeg tekstvak.</summary>
    public static void Cue(TextBox tb, string text)
    {
        void apply(object? s, EventArgs e) { try { SendMessage(tb.Handle, 0x1501, (IntPtr)1, text); } catch { } }
        if (tb.IsHandleCreated) apply(null, EventArgs.Empty); else tb.HandleCreated += apply;
    }
}

/// <summary>Glyphs uit Segoe Fluent Icons / MDL2 Assets.</summary>
public static class Glyph
{
    public const string Home = "";
    public const string Monitor = "";
    public const string Play = "";
    public const string Sun = "";
    public const string Settings = "";
    public const string Check = "";
    public const string CheckCircle = "";
    public const string Warning = "";
    public const string Error = "";
    public const string Info = "";
    public const string Copy = "";
    public const string Refresh = "";
    public const string Folder = "";
    public const string Close = "";
    public const string Add = "";
    public const string Power = "";
    public const string Display = "";
    public const string Link = "";
    public const string Document = "";
    public const string Download = "";
    public const string Hdr = "";
    public const string Clock = "";
}
