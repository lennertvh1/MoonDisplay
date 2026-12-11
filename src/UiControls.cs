using System.Drawing.Drawing2D;

namespace MoonDisplay;

/// <summary>Controls die hun hoogte kunnen berekenen voor een gegeven breedte.</summary>
public interface IMeasurable { int MeasureHeight(int width); }

public static class Ui
{
    public static int Measure(Control c, int width) => c is IMeasurable m ? m.MeasureHeight(width) : c.Height;

    public static GraphicsPath RoundPath(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, Rectangle r, float rad, Color fill, Color? border = null)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
        using var path = RoundPath(rf, rad);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (border is { } bc)
            using (var pen = new Pen(bc)) g.DrawPath(pen, path);
    }

    public static void DrawText(Graphics g, string text, Font f, Rectangle r, Color c,
        TextFormatFlags extra = TextFormatFlags.Left | TextFormatFlags.Top)
        => TextRenderer.DrawText(g, text, f, r, c, extra | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);

    public static Size MeasureText(string text, Font f, int width) =>
        string.IsNullOrEmpty(text) ? Size.Empty :
        TextRenderer.MeasureText(text, f, new Size(Math.Max(1, width), 0),
            TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);

    /// <summary>Vraagt de pagina waarin deze control staat om opnieuw te schikken.</summary>
    public static void Relayout(Control c)
    {
        for (Control? p = c; p != null; p = p.Parent)
            if (p is ScrollPage sp) { sp.PerformLayout(); sp.Invalidate(true); return; }
    }

    public static void StyleInput(Control c)
    {
        var t = Theme.Current;
        c.BackColor = t.Input;
        c.ForeColor = t.Text;
        c.Font = t.Body;
        switch (c)
        {
            case TextBox tb: tb.BorderStyle = BorderStyle.FixedSingle; break;
            case NumericUpDown n: n.BorderStyle = BorderStyle.FixedSingle; n.TextAlign = HorizontalAlignment.Center; break;
            case ComboBox cb: cb.FlatStyle = FlatStyle.Flat; break;
        }
        t.StyleNative(c);
    }

    public static void Smooth(Control c)
    {
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(c, true);
    }
}

/// <summary>Verticale stapel: kinderen onder elkaar, volle breedte, in volgorde van toevoegen.</summary>
public class Stack : Panel, IMeasurable
{
    public int Spacing { get; set; } = 8;

    public Stack()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    // Controls.Add voegt achteraan de collectie toe, dus de collectievolgorde = toevoegvolgorde.
    // (Control.Visible is onbruikbaar zolang de pagina zelf verborgen is, dus we houden zelf bij wat ingeklapt is.)
    readonly HashSet<Control> _collapsed = new();
    protected IEnumerable<Control> InOrder => Controls.Cast<Control>().Where(c => !_collapsed.Contains(c));

    public void SetShown(Control c, bool shown)
    {
        if (shown ? !_collapsed.Remove(c) : !_collapsed.Add(c)) return;
        c.Visible = shown;
        Ui.Relayout(this);
        Invalidate();
    }

    public virtual int MeasureHeight(int width)
    {
        int inner = width - Padding.Horizontal;
        int h = Padding.Vertical, n = 0;
        foreach (var c in InOrder)
        {
            if (n++ > 0) h += Spacing;
            h += Ui.Measure(c, inner) + c.Margin.Top;
        }
        return h;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        if (Width <= 0) return;
        int inner = Width - Padding.Horizontal;
        int y = Padding.Top, n = 0;
        foreach (var c in InOrder)
        {
            if (n++ > 0) y += Spacing;
            y += c.Margin.Top;
            int h = Ui.Measure(c, inner);
            c.SetBounds(Padding.Left, y, inner, h);
            y += h;
        }
    }

    public T Add<T>(T c) where T : Control
    {
        Controls.Add(c);
        return c;
    }
}

/// <summary>Afgeronde kaart met scheidingslijnen tussen de rijen.</summary>
public sealed class Card : Stack
{
    public Card()
    {
        Spacing = 1;
        Padding = new Padding(1, 4, 1, 4);
    }

    protected override void OnParentBackColorChanged(EventArgs e) { base.OnParentBackColorChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        e.Graphics.Clear(Parent?.BackColor ?? t.Window);
        Ui.FillRound(e.Graphics, ClientRectangle, 7, t.Card, t.Border);
        using var pen = new Pen(t.Divider);
        var kids = InOrder.ToList();
        for (int i = 1; i < kids.Count; i++)
        {
            int y = kids[i].Top - 1;
            e.Graphics.DrawLine(pen, 1, y, Width - 2, y);
        }
    }
}

/// <summary>Tekstblok dat netjes afbreekt (titels, uitleg, sectiekoppen).</summary>
public sealed class TextBlock : Control, IMeasurable
{
    public Color? Color2 { get; set; }

    public TextBlock(string text, Font font, Color color, int topMargin = 0)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Text = text; Font = font; ForeColor = color;
        Margin = new Padding(0, topMargin, 0, 0);
        BackColor = Theme.Current.Window;
    }

    public int MeasureHeight(int width) => Ui.MeasureText(Text, Font, width).Height + 2;

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Ui.Relayout(this); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        Ui.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor);
    }
}

/// <summary>Rij in een kaart: icoon, titel + uitleg links, bedieningselementen rechts.</summary>
public sealed class SettingRow : Control, IMeasurable
{
    string _title, _desc;
    string? _glyph;
    Color? _glyphColor;
    readonly FlowLayoutPanel _actions;
    public Font? DescFont { get; set; }
    const int PadX = 16, PadY = 12, GlyphW = 36, Gap = 16;

    public SettingRow(string? glyph, string title, string desc, params Control[] actions)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _glyph = glyph; _title = title; _desc = desc;
        BackColor = Theme.Current.Card;
        _actions = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight, BackColor = Theme.Current.Card, Margin = Padding.Empty, Padding = Padding.Empty
        };
        foreach (var a in actions)
        {
            // verticaal centreren t.o.v. knoppen (32 px hoog)
            a.Margin = new Padding(8, a.Height < 32 ? (32 - a.Height) / 2 : 0, 0, 0);
            _actions.Controls.Add(a);
        }
        Controls.Add(_actions);
        _actions.SizeChanged += (_, _) => { PerformLayout(); Ui.Relayout(this); };
    }

    public string Title { get => _title; set { _title = value; Invalidate(); Ui.Relayout(this); } }
    public string Description { get => _desc; set { if (_desc == value) return; _desc = value; Invalidate(); Ui.Relayout(this); } }
    public void SetGlyph(string? glyph, Color? color) { _glyph = glyph; _glyphColor = color; Invalidate(); }

    int TextLeft => PadX + (_glyph != null ? GlyphW : 0);
    int TextWidth(int width) => Math.Max(80, width - TextLeft - PadX - (_actions.Controls.Count > 0 ? _actions.PreferredSize.Width + Gap : 0));
    Font Desc => DescFont ?? Theme.Current.Caption;

    public int MeasureHeight(int width)
    {
        var t = Theme.Current;
        int tw = TextWidth(width);
        int th = Ui.MeasureText(_title, t.Body, tw).Height + (string.IsNullOrEmpty(_desc) ? 0 : Ui.MeasureText(_desc, Desc, tw).Height + 1);
        int ah = _actions.Controls.Count > 0 ? _actions.PreferredSize.Height : 0;
        return Math.Max(string.IsNullOrEmpty(_desc) ? 48 : 64, Math.Max(th, ah) + PadY * 2);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        var ps = _actions.PreferredSize;
        _actions.SetBounds(Width - PadX - ps.Width, (Height - ps.Height) / 2, ps.Width, ps.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(BackColor);
        int tw = TextWidth(Width);
        var titleSize = Ui.MeasureText(_title, t.Body, tw);
        var descSize = string.IsNullOrEmpty(_desc) ? Size.Empty : Ui.MeasureText(_desc, Desc, tw);
        int total = titleSize.Height + (descSize.Height > 0 ? descSize.Height + 1 : 0);
        int y = (Height - total) / 2;

        if (_glyph != null)
        {
            using var f = t.Icon(14f);
            TextRenderer.DrawText(g, _glyph, f, new Rectangle(PadX, 0, 22, Height), _glyphColor ?? t.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        Ui.DrawText(g, _title, t.Body, new Rectangle(TextLeft, y, tw, titleSize.Height), Enabled ? t.Text : t.SubText);
        if (descSize.Height > 0)
            Ui.DrawText(g, _desc, Desc, new Rectangle(TextLeft, y + titleSize.Height + 1, tw, descSize.Height), t.SubText);
    }
}

/// <summary>Windows 11-achtige aan/uit-schakelaar met "Aan"/"Uit"-tekst.</summary>
public sealed class ToggleSwitch : Control
{
    bool _checked, _hover;
    public event EventHandler? CheckedChanged;
    public bool ShowLabel { get; set; } = true;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardClick, true);
        Size = new Size(84, 24);
        Cursor = Cursors.Hand;
        TabStop = true;
        BackColor = Theme.Current.Card;
    }

    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); }
    }

    /// <summary>Zet de waarde zonder CheckedChanged te laten afgaan.</summary>
    public void SetSilently(bool v) { _checked = v; Invalidate(); }

    protected override void OnClick(EventArgs e) { base.OnClick(e); if (Enabled) Checked = !Checked; Focus(); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) Checked = !Checked; }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var track = new Rectangle(Width - 42, (Height - 20) / 2, 40, 20);

        if (ShowLabel)
            TextRenderer.DrawText(g, _checked ? "Aan" : "Uit", t.Body, new Rectangle(0, 0, track.Left - 8, Height),
                Enabled ? t.Text : t.SubText, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

        Color off = Enabled ? t.SubText : Theme.Blend(t.SubText, BackColor, 0.5);
        if (_checked)
            Ui.FillRound(g, track, 10, Enabled ? t.Accent : off);
        else
            Ui.FillRound(g, track, 10, _hover ? t.CardHover : BackColor, off);

        int knob = _hover && Enabled ? 14 : 12;
        int kx = _checked ? track.Right - 5 - knob : track.Left + 5;
        if (_hover && Enabled) kx += _checked ? 1 : -1;
        using (var b = new SolidBrush(_checked ? t.AccentText : off))
            g.FillEllipse(b, kx, track.Top + (track.Height - knob) / 2f, knob, knob);

        if (Focused && ShowFocusCues)
        {
            var fr = Rectangle.Inflate(track, 3, 3);
            using var pen = new Pen(t.Text, 1.5f);
            using var path = Ui.RoundPath(fr, 13);
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>Afgeronde knop (standaard of accent), optioneel met icoon.</summary>
public sealed class PillButton : Control
{
    bool _hover, _down;
    public bool Accent { get; }
    public string? GlyphText { get; set; }

    public PillButton(string text, bool accent = false, string? glyph = null)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardClick, true);
        Accent = accent; GlyphText = glyph;
        Font = Theme.Current.Body;
        Text = text;
        TabStop = true;
        Cursor = Cursors.Hand;
        BackColor = Theme.Current.Card;
        AutoWidth();
    }

    void AutoWidth()
    {
        int w = TextRenderer.MeasureText(Text, Font).Width + 28 + (GlyphText != null ? 22 : 0);
        if (string.IsNullOrEmpty(Text) && GlyphText != null) w = 34;
        Size = new Size(Math.Max(w, 34), 32);
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AutoWidth(); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(BackColor);
        Color fill, fore, border;
        if (Accent)
        {
            fill = !Enabled ? Theme.Blend(t.Accent, BackColor, 0.6) : _down ? Theme.Blend(t.Accent, BackColor, 0.25)
                 : _hover ? Theme.Blend(t.Accent, t.Dark ? Color.Black : Color.White, 0.1) : t.Accent;
            fore = t.AccentText;
            border = fill;
        }
        else
        {
            Color baseFill = t.Dark ? Color.FromArgb(55, 55, 55) : Color.White;
            fill = _down ? Theme.Blend(baseFill, BackColor, 0.5) : _hover ? Theme.Blend(baseFill, t.Text, 0.05) : baseFill;
            fore = Enabled ? t.Text : t.SubText;
            border = t.Dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(214, 214, 214);
        }
        Ui.FillRound(g, ClientRectangle, 5, fill, border);

        var content = ClientRectangle;
        if (GlyphText != null)
        {
            using var f = t.Icon(10.5f);
            if (string.IsNullOrEmpty(Text))
            {
                TextRenderer.DrawText(g, GlyphText, f, content, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                goto focus;
            }
            TextRenderer.DrawText(g, GlyphText, f, new Rectangle(12, 0, 18, Height), fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            content = new Rectangle(30, 0, Width - 30 - 12, Height);
            TextRenderer.DrawText(g, Text, Font, content, fore, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        else
            TextRenderer.DrawText(g, Text, Font, content, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        focus:
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(t.Text, 1.5f);
            using var path = Ui.RoundPath(new RectangleF(1.5f, 1.5f, Width - 3, Height - 3), 4);
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>Knop in de navigatiezijbalk.</summary>
public sealed class NavButton : Control
{
    bool _hover;
    bool _selected;
    public string Key { get; }
    readonly string _glyph;

    public NavButton(string key, string glyph, string text)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardClick, true);
        Key = key; _glyph = glyph; Text = text;
        Height = 40;
        Cursor = Cursors.Hand;
        TabStop = true;
        BackColor = Theme.Current.Sidebar;
    }

    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(BackColor);
        var r = new Rectangle(4, 2, Width - 8, Height - 4);
        if (_selected || _hover)
            Ui.FillRound(g, r, 5, _selected ? t.NavSelected : t.NavHover);
        if (_selected)
            Ui.FillRound(g, new Rectangle(r.Left, r.Top + (r.Height - 16) / 2, 3, 16), 1.5f, t.Accent);
        using (var f = t.Icon(12f))
            TextRenderer.DrawText(g, _glyph, f, new Rectangle(r.Left + 12, r.Top, 22, r.Height), t.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, Text, _selected ? t.BodyStrong : t.Body, new Rectangle(r.Left + 46, r.Top, r.Width - 50, r.Height), t.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(t.Text, 1.5f);
            using var path = Ui.RoundPath(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 5);
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>Grote statuskaart bovenaan een pagina: icoon in een cirkel, titel, uitleg en één bedieningselement.</summary>
public sealed class HeroCard : Control, IMeasurable
{
    string _title = "", _sub = "", _glyph = Glyph.Monitor;
    string? _badge;
    Color _state = Color.Gray;
    readonly Control? _action;

    public HeroCard(Control? action)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Current.Window;
        _action = action;
        if (action != null)
        {
            action.BackColor = Theme.Current.Card;
            Controls.Add(action);
        }
    }

    public void Set(string glyph, Color state, string title, string sub, string? badge = null)
    {
        if (_glyph == glyph && _state == state && _title == title && _sub == sub && _badge == badge) return;
        _glyph = glyph; _state = state; _title = title; _sub = sub; _badge = badge;
        Invalidate();
    }

    public int MeasureHeight(int width) => 116;

    protected override void OnLayout(LayoutEventArgs levent)
    {
        if (_action != null)
            _action.Location = new Point(Width - 24 - _action.Width, (Height - _action.Height) / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(BackColor);
        Ui.FillRound(g, ClientRectangle, 8, t.Card, t.Border);

        var circle = new Rectangle(24, (Height - 64) / 2, 64, 64);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(Color.FromArgb(t.Dark ? 60 : 36, _state))) g.FillEllipse(b, circle);
        using (var f = t.Icon(22f))
            TextRenderer.DrawText(g, _glyph, f, circle, _state, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        int x = circle.Right + 20;
        int right = (_action?.Left ?? Width - 24) - 16;
        int w = Math.Max(60, right - x);
        var ts = Ui.MeasureText(_title, t.Subtitle, w);
        var ss = Ui.MeasureText(_sub, t.Body, w);
        int y = (Height - ts.Height - ss.Height - 4) / 2;
        Ui.DrawText(g, _title, t.Subtitle, new Rectangle(x, y, w, ts.Height), t.Text);

        if (_badge != null)
        {
            var bs = TextRenderer.MeasureText(_badge, t.Caption);
            var br = new Rectangle(x + Math.Min(w - bs.Width - 16, TextRenderer.MeasureText(_title, t.Subtitle).Width + 10), y + (ts.Height - 22) / 2, bs.Width + 16, 22);
            Ui.FillRound(g, br, 11, _state);
            TextRenderer.DrawText(g, _badge, t.Caption, br, t.Dark ? Color.Black : Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        Ui.DrawText(g, _sub, t.Body, new Rectangle(x, y + ts.Height + 4, w, ss.Height), t.SubText);
    }
}

/// <summary>Kleine afgeronde label, bv. "Virtueel".</summary>
public sealed class Badge : Control
{
    readonly Color _color;
    public Badge(string text, Color color)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        _color = color; Text = text; Font = Theme.Current.Caption;
        BackColor = Theme.Current.Card;
        Size = new Size(TextRenderer.MeasureText(text, Font).Width + 18, 22);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        Ui.FillRound(e.Graphics, ClientRectangle, 11, Color.FromArgb(Theme.Current.Dark ? 70 : 40, _color));
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, _color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Resolutie-chip met verwijderknop.</summary>
public sealed class Chip : Control
{
    bool _hoverX;
    public event EventHandler? RemoveClicked;
    public object? Value { get; set; }

    public Chip(string text)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Text = text; Font = Theme.Current.Body;
        BackColor = Theme.Current.Card;
        Size = new Size(TextRenderer.MeasureText(text, Font).Width + 46, 32);
    }

    Rectangle XRect => new(Width - 30, 4, 24, Height - 8);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool h = XRect.Contains(e.Location);
        if (h != _hoverX) { _hoverX = h; Cursor = h ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { _hoverX = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (XRect.Contains(e.Location)) RemoveClicked?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(BackColor);
        Ui.FillRound(g, ClientRectangle, 16, t.Dark ? Color.FromArgb(55, 55, 55) : Color.FromArgb(240, 240, 240),
            t.Dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(220, 220, 220));
        TextRenderer.DrawText(g, Text, Font, new Rectangle(14, 0, Width - 44, Height), t.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        if (_hoverX) Ui.FillRound(g, XRect, 10, t.Dark ? Color.FromArgb(80, 80, 80) : Color.FromArgb(220, 220, 220));
        using var f = t.Icon(8f);
        TextRenderer.DrawText(g, Glyph.Close, f, XRect, _hoverX ? t.Danger : t.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Kinderen naast elkaar die naar een volgende regel gaan als er geen plaats meer is.</summary>
public sealed class WrapPanel : Panel, IMeasurable
{
    public int Gap { get; set; } = 8;

    public WrapPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        Padding = new Padding(16, 14, 16, 14);
        BackColor = Theme.Current.Card;
    }

    IEnumerable<Control> InOrder => Controls.Cast<Control>();

    int Arrange(int width, bool apply)
    {
        int x = Padding.Left, y = Padding.Top, rowH = 0, max = width - Padding.Right;
        foreach (var c in InOrder)
        {
            if (x > Padding.Left && x + c.Width > max) { x = Padding.Left; y += rowH + Gap; rowH = 0; }
            if (apply) c.Location = new Point(x, y);
            x += c.Width + Gap;
            rowH = Math.Max(rowH, c.Height);
        }
        return y + rowH + Padding.Bottom;
    }

    public int MeasureHeight(int width) => Math.Max(Padding.Vertical + 32, Arrange(width, false));
    protected override void OnLayout(LayoutEventArgs levent) => Arrange(Width, true);
}

/// <summary>Scrollbare pagina; de inhoud krijgt een maximale leesbreedte.</summary>
public sealed class ScrollPage : Panel
{
    public Stack Root { get; } = new() { Spacing = 4 };
    const int Pad = 28, MaxWidth = 860;

    public ScrollPage()
    {
        AutoScroll = true;
        BackColor = Theme.Current.Window;
        Root.BackColor = BackColor;
        Controls.Add(Root);
        Ui.Smooth(this);
        Theme.Current.StyleNative(this);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        int w = Math.Max(300, Math.Min(ClientSize.Width - Pad * 2, MaxWidth));
        int h = Root.MeasureHeight(w);
        AutoScrollMinSize = new Size(0, h + Pad * 2);
        Root.SetBounds(Pad, Pad + AutoScrollPosition.Y, w, h);
        Root.PerformLayout();
        base.OnLayout(levent);
    }

    protected override void OnResize(EventArgs eventargs) { base.OnResize(eventargs); PerformLayout(); }
}

/// <summary>Contextmenu in dezelfde stijl als de rest.</summary>
public sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    sealed class Colors : ProfessionalColorTable
    {
        readonly Theme t;
        public Colors(Theme theme) { t = theme; UseSystemColors = false; }
        Color Bg => t.Dark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color MenuBorder => t.Dark ? Color.FromArgb(60, 60, 60) : Color.FromArgb(220, 220, 220);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => t.NavHover;
        public override Color SeparatorDark => t.Divider;
        public override Color SeparatorLight => t.Divider;
    }

    readonly Theme _t;
    public MenuRenderer(Theme t) : base(new Colors(t)) { _t = t; RoundedEdges = true; }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var r = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
        Ui.FillRound(e.Graphics, r, 4, _t.NavHover);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? _t.Text : _t.SubText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        using var f = _t.Icon(10f);
        TextRenderer.DrawText(e.Graphics, Glyph.Check, f, e.ImageRectangle, _t.Accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = _t.SubText;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(_t.Divider);
        int y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
    }
}
