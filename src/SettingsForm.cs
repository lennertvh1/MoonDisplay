namespace MoonDisplay;

public sealed class SettingsForm : Form
{
    readonly Controller _ctl;
    readonly TrayContext _tray;
    readonly Theme T = Theme.Current;
    readonly Panel _content = new() { Dock = DockStyle.Fill };
    readonly Dictionary<string, ScrollPage> _pages = new();
    readonly List<NavButton> _nav = new();
    bool _loading;

    // ---- Overzicht ----
    readonly ToggleSwitch _heroToggle = new() { ShowLabel = false, Size = new Size(48, 28) };
    HeroCard _hero = null!;
    readonly ComboBox _quickRes = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    SettingRow _rowDriver = null!, _rowAutostart = null!, _rowSunshine = null!, _rowService = null!;
    SettingRow _rowUpdate = null!, _rowUpdateAdv = null!;
    Card _readyCard = null!;
    readonly PillButton _btnUpdate = new("Bijwerken", true, Glyph.Download);
    readonly PillButton _btnUpdateAdv = new("Bijwerken", true, Glyph.Download);
    readonly PillButton _btnCheck = new("Nu controleren", false, Glyph.Refresh);
    readonly ToggleSwitch _autoUpdate = new();
    readonly PillButton _btnInstallDriver = new("Installeren", true, Glyph.Download);
    readonly PillButton _btnLink = new("Koppelen", true, Glyph.Link);
    readonly PillButton _btnSunPage = new("Instellen", false, Glyph.Settings);
    readonly ToggleSwitch _autostart = new();
    readonly PillButton _btnRepair = new("Herstellen", true, Glyph.Refresh);
    readonly ComboBox _startup = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    readonly ToggleSwitch _notify = new();
    readonly ToggleSwitch _disableOnExit = new();

    // ---- Virtueel scherm (vdd_settings.xml) ----
    readonly NumericUpDown _monCount = new() { Minimum = 1, Maximum = 8, Width = 64 };
    readonly ComboBox _gpu = new() { Width = 260 };
    readonly TextBox _rates = new() { Width = 200 };
    readonly ToggleSwitch _sdr10 = new();
    readonly ToggleSwitch _hdrPlus = new();
    readonly WrapPanel _chips = new();
    readonly NumericUpDown _addW = new() { Minimum = 640, Maximum = 7680, Value = 2560, Width = 70 };
    readonly NumericUpDown _addH = new() { Minimum = 480, Maximum = 4320, Value = 1440, Width = 70 };
    readonly NumericUpDown _addHz = new() { Minimum = 24, Maximum = 360, Value = 120, Width = 58 };
    TextBlock _vddInfo = null!;
    Panel _applyBar = null!;
    VddConfig? _vdd;
    List<VddResolution> _resList = new();
    bool _vddDirty;

    // ---- Streaming ----
    readonly ToggleSwitch _keepAvailable = new();
    readonly ToggleSwitch _followRes = new(), _autoAdd = new(), _followHdr = new(), _primary = new(),
        _detach = new(), _disableAfter = new(), _restore = new();
    readonly NumericUpDown _defW = new() { Minimum = 640, Maximum = 7680, Width = 70 };
    readonly NumericUpDown _defH = new() { Minimum = 480, Maximum = 4320, Width = 70 };
    readonly NumericUpDown _defHz = new() { Minimum = 24, Maximum = 360, Width = 58 };

    // ---- Sunshine ----
    readonly PillButton _sunAction = new("Koppelen", true, Glyph.Link);
    HeroCard _sunHero = null!;
    readonly TextBox _confPath = new() { Width = 300 };
    readonly TextBox _service = new() { Width = 180 };
    SettingRow _rowDo = null!, _rowUndo = null!;

    // ---- Geavanceerd ----
    readonly TextBox _hwId = new() { Width = 240 };
    readonly TextBox _vddXml = new() { Width = 300 };
    readonly TextBox _match = new() { Width = 240 };
    readonly Card _displayCard = new();
    SettingRow? _displayRefreshRow;
    readonly TextBox _log = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = false,
        BorderStyle = BorderStyle.None, Height = 220
    };

    public SettingsForm(Controller ctl, TrayContext tray)
    {
        _ctl = ctl;
        _tray = tray;
        _loading = true;

        Text = "MoonDisplay";
        Icon = IconFactory.Create(IconFactory.On, false);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = T.Body;
        BackColor = T.Window;
        ForeColor = T.Text;
        ClientSize = new Size(1000, 700);
        MinimumSize = new Size(820, 560);
        DoubleBuffered = true;

        foreach (var c in new Control[] { _quickRes, _startup, _monCount, _gpu, _rates, _addW, _addH, _addHz,
                     _defW, _defH, _defHz, _confPath, _service, _hwId, _vddXml, _match })
            Ui.StyleInput(c);
        Theme.Cue(_rates, "bv. 60, 120, 144");
        Theme.Cue(_match, "leeg = automatisch");

        _content.BackColor = T.Window;
        Controls.Add(_content);
        Controls.Add(BuildSidebar());

        AddPage("overview", BuildOverview());
        AddPage("display", BuildDisplay());
        AddPage("streaming", BuildStreaming());
        AddPage("sunshine", BuildSunshine());
        AddPage("advanced", BuildAdvanced());
        _content.Controls.Add(_applyBar = BuildApplyBar());

        LoadApp();
        LoadVdd();
        _tray.UpdateStateChanged += RefreshUpdate;
        FormClosed += (_, _) => _tray.UpdateStateChanged -= RefreshUpdate;
        RefreshUpdate();
        RefreshStatus();
        RefreshDisplays();
        ShowPage("overview");

        _log.Lines = Log.ReadTail();
        Log.LineWritten += OnLogLine;
        FormClosing += (_, _) => SaveApp();
        FormClosed += (_, _) => Log.LineWritten -= OnLogLine;
        _loading = false;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        T.StyleTitleBar(this);
    }

    void OnLogLine(string line)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(() => _log.AppendText(line + Environment.NewLine))); }
        catch (InvalidOperationException) { }
    }

    // ======================================================================
    // Navigatie
    // ======================================================================

    Control BuildSidebar()
    {
        var side = new Panel { Dock = DockStyle.Left, Width = 250, BackColor = T.Sidebar, Padding = new Padding(8, 16, 8, 12) };
        var appIcon = new PictureBox
        {
            Image = IconFactory.Create(IconFactory.On, false).ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(32, 32), Location = new Point(20, 18), BackColor = T.Sidebar
        };
        var name = new Label { Text = "MoonDisplay", Font = T.BodyStrong, ForeColor = T.Text, AutoSize = true, Location = new Point(62, 18), BackColor = T.Sidebar };
        var tag = new Label { Text = "Virtueel scherm voor Sunshine", Font = T.Caption, ForeColor = T.SubText, AutoSize = true, Location = new Point(62, 38), BackColor = T.Sidebar };
        side.Controls.AddRange(new Control[] { appIcon, name, tag });

        int y = 80;
        foreach (var (key, glyph, text) in new[]
                 {
                     ("overview", Glyph.Home, "Overzicht"),
                     ("display", Glyph.Monitor, "Virtueel scherm"),
                     ("streaming", Glyph.Play, "Streaming"),
                     ("sunshine", Glyph.Sun, "Sunshine"),
                     ("advanced", Glyph.Settings, "Geavanceerd"),
                 })
        {
            var b = new NavButton(key, glyph, text) { Location = new Point(8, y), Width = 234, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            b.Click += (_, _) => ShowPage(b.Key);
            side.Controls.Add(b);
            _nav.Add(b);
            y += 42;
        }

        var ver = new Label
        {
            Text = $"Versie {typeof(SettingsForm).Assembly.GetName().Version?.ToString(3)}",
            Font = T.Caption, ForeColor = T.SubText, AutoSize = true, BackColor = T.Sidebar,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left
        };
        side.Controls.Add(ver);
        side.Resize += (_, _) => ver.Location = new Point(20, side.ClientSize.Height - 30);
        return side;
    }

    void AddPage(string key, ScrollPage page)
    {
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _pages[key] = page;
        _content.Controls.Add(page);
    }

    public void ShowPage(string key)
    {
        if (!_pages.ContainsKey(key)) key = "overview";
        foreach (var (k, p) in _pages) p.Visible = k == key;
        foreach (var n in _nav) n.Selected = n.Key == key;
        _applyBar.Visible = _vddDirty && key == "display";
        if (key == "advanced")
        {
            RefreshDisplays();
            _log.Lines = Log.ReadTail(); // ook regels van service en agent
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }
        _pages[key].PerformLayout();
    }

    // ======================================================================
    // Bouwstenen
    // ======================================================================

    ScrollPage Page(string title, string? intro = null)
    {
        var p = new ScrollPage();
        p.Root.Add(new TextBlock(title, T.Title, T.Text));
        if (intro != null) p.Root.Add(new TextBlock(intro, T.Body, T.SubText, 2));
        return p;
    }

    TextBlock Section(string title) => new(title, T.BodyStrong, T.Text, 22);

    static Card CardOf(params Control[] rows)
    {
        var c = new Card();
        foreach (var r in rows) c.Add(r);
        return c;
    }

    FlowLayoutPanel Inline(params Control[] cs)
    {
        var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = T.Card, Margin = Padding.Empty };
        foreach (var c in cs)
        {
            c.Margin = c is Label ? new Padding(4, 6, 4, 0) : new Padding(0, 0, 0, 0);
            f.Controls.Add(c);
        }
        return f;
    }

    Label Sym(string s) => new() { Text = s, AutoSize = true, ForeColor = T.SubText, BackColor = T.Card, Font = T.Body };

    // ======================================================================
    // Pagina: Overzicht
    // ======================================================================

    ScrollPage BuildOverview()
    {
        var p = Page("Overzicht");
        _hero = new HeroCard(_heroToggle) { Margin = new Padding(0, 12, 0, 0) };
        _heroToggle.CheckedChanged += (_, _) =>
        {
            if (_loading) return;
            _tray.RunAction(_heroToggle.Checked ? _ctl.Enable : _ctl.Disable);
        };
        p.Root.Add(_hero);

        p.Root.Add(Section("Snel aanpassen"));
        var apply = new PillButton("Toepassen", true);
        apply.Click += (_, _) =>
        {
            if (_quickRes.SelectedItem is VddResolution r)
                _tray.RunAction(() => _ctl.SetResolution(r.Width, r.Height, r.Refresh));
        };
        var restart = new PillButton("Herstarten", false, Glyph.Refresh);
        restart.Click += (_, _) => _tray.RunAction(_ctl.RestartDriver, "Driver herstart.");
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Display, "Resolutie", "Kies een resolutie voor het virtuele scherm. Tijdens een stream volgt het scherm automatisch je Moonlight-client.", _quickRes, apply),
            new SettingRow(Glyph.Refresh, "Driver herstarten", "Handig als het virtuele scherm niet reageert.", restart)));

        p.Root.Add(Section("Klaar voor gebruik"));
        _btnInstallDriver.Click += (_, _) => InstallDriver();
        _btnLink.Click += (_, _) => SunshineLink(false);
        _btnSunPage.Click += (_, _) => ShowPage("sunshine");
        _autostart.CheckedChanged += (_, _) => SetAutostart();
        _btnRepair.Click += (_, _) => Repair();
        _rowService = new SettingRow(Glyph.CheckCircle, "MoonDisplay-service", "", _btnRepair);
        _rowDriver = new SettingRow(Glyph.CheckCircle, "Virtual Display Driver", "", _btnInstallDriver);
        _rowAutostart = new SettingRow(Glyph.CheckCircle, "Icoon tonen bij aanmelden",
            "Alleen het icoon. De service zelf draait altijd, ook vóór het aanmelden.", _autostart);
        _rowSunshine = new SettingRow(Glyph.CheckCircle, "Koppeling met Sunshine", "", _btnLink, _btnSunPage);
        _btnUpdate.Click += (_, _) => _tray.StartUpdate();
        _rowUpdate = new SettingRow(Glyph.Download, "Update beschikbaar", "", _btnUpdate);
        _rowUpdate.SetGlyph(Glyph.Download, T.Accent);
        _readyCard = CardOf(_rowUpdate, _rowService, _rowDriver, _rowSunshine, _rowAutostart);
        _readyCard.SetShown(_rowUpdate, false);
        p.Root.Add(_readyCard);
        p.Root.Add(new TextBlock("Zie je het icoon niet in de taakbalk? Windows 11 verbergt nieuwe icoontjes achter het pijltje ^. " +
            "Sleep het naar de taakbalk, of zet het aan via Instellingen → Persoonlijke instellingen → Taakbalk → Andere systeemvakpictogrammen.",
            T.Caption, T.SubText, 8));

        p.Root.Add(Section("Starten en afsluiten"));
        _startup.Items.AddRange(new object[] { "Virtueel scherm uitzetten", "Virtueel scherm aanzetten", "Niets veranderen" });
        _startup.SelectedIndexChanged += (_, _) => SaveApp();
        _notify.CheckedChanged += (_, _) => SaveApp();
        _disableOnExit.CheckedChanged += (_, _) => SaveApp();
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Power, "Wanneer de pc opstart", "Zo staat het virtuele scherm niet onnodig aan na het opstarten van je pc.", _startup),
            new SettingRow(Glyph.Close, "Virtueel scherm uitzetten bij afsluiten",
                "Als Windows afsluit, of als je het icoon afsluit terwijl er geen stream loopt.", _disableOnExit),
            new SettingRow(Glyph.Info, "Meldingen", "Toon een melding als een stream start of stopt.", _notify)));
        return p;
    }

    // ======================================================================
    // Pagina: Virtueel scherm
    // ======================================================================

    ScrollPage BuildDisplay()
    {
        var p = Page("Virtueel scherm", "Deze instellingen komen in de driverconfiguratie. Na het toepassen herstart de driver kort.");
        _vddInfo = new TextBlock("", T.Caption, T.SubText, 4);
        p.Root.Add(_vddInfo);

        p.Root.Add(Section("Driver"));
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Monitor, "Aantal virtuele monitoren", "Meestal is één genoeg.", _monCount),
            new SettingRow(Glyph.Display, "Grafische kaart", "Welke GPU het virtuele scherm rendert. 'default' laat Windows kiezen.", _gpu),
            new SettingRow(Glyph.Clock, "Refreshrates", "Beschikbaar voor alle resoluties, gescheiden door komma's.", _rates),
            new SettingRow(Glyph.Hdr, "SDR 10-bit", "Meer kleurdiepte buiten HDR.", _sdr10),
            new SettingRow(Glyph.Hdr, "HDR+", "Vereist HDR10 in de driverconfiguratie en Windows 11 23H2 of nieuwer.", _hdrPlus)));

        p.Root.Add(Section("Resoluties"));
        var add = new PillButton("Toevoegen", true, Glyph.Add);
        add.Click += (_, _) => AddResolution(new VddResolution((int)_addW.Value, (int)_addH.Value, (int)_addHz.Value));
        var presets = new PillButton("Gangbare resoluties", false, Glyph.Add);
        presets.Click += (_, _) =>
        {
            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (2560, 1440), (3840, 2160) })
                foreach (var hz in new[] { 60, 120 })
                    AddResolution(new VddResolution(w, h, hz), relayout: false);
            RebuildChips();
        };
        var resCard = new Card();
        resCard.Add(_chips);
        resCard.Add(new SettingRow(Glyph.Add, "Resolutie toevoegen", "",
            Inline(_addW, Sym("×"), _addH, Sym("@"), _addHz, Sym("Hz")), add));
        resCard.Add(new SettingRow(null, "Snel vullen", "Voegt 720p, 1080p, 1440p en 4K toe, elk op 60 en 120 Hz.", presets));
        p.Root.Add(resCard);
        p.Root.Add(new TextBlock("Tip: resoluties die je Moonlight-client vraagt maar hier ontbreken, worden tijdens een stream automatisch toegevoegd (zie Streaming).",
            T.Caption, T.SubText, 8));

        _monCount.ValueChanged += (_, _) => MarkDirty();
        _gpu.TextChanged += (_, _) => MarkDirty();
        _rates.TextChanged += (_, _) => MarkDirty();
        _sdr10.CheckedChanged += (_, _) => MarkDirty();
        _hdrPlus.CheckedChanged += (_, _) => MarkDirty();
        return p;
    }

    Panel BuildApplyBar()
    {
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = T.Sidebar, Visible = false };
        var text = new Label
        {
            Text = "Je hebt wijzigingen die nog niet zijn toegepast.", AutoSize = true, Font = T.Body,
            ForeColor = T.Text, BackColor = T.Sidebar, Location = new Point(28, 22)
        };
        var applyBtn = new PillButton("Toepassen en driver herstarten", true, Glyph.Check) { BackColor = T.Sidebar, Anchor = AnchorStyles.Right | AnchorStyles.Top };
        var undo = new PillButton("Annuleren", false) { BackColor = T.Sidebar, Anchor = AnchorStyles.Right | AnchorStyles.Top };
        applyBtn.Click += (_, _) => SaveVdd();
        undo.Click += (_, _) => LoadVdd();
        bar.Controls.AddRange(new Control[] { text, applyBtn, undo });
        void place()
        {
            applyBtn.Location = new Point(bar.ClientSize.Width - 28 - applyBtn.Width, 16);
            undo.Location = new Point(applyBtn.Left - 8 - undo.Width, 16);
        }
        bar.Resize += (_, _) => place();
        bar.Paint += (_, e) => { using var pen = new Pen(T.Border); e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0); };
        place();
        return bar;
    }

    void MarkDirty()
    {
        if (_loading) return;
        _vddDirty = true;
        _applyBar.Visible = _pages["display"].Visible;
    }

    void AddResolution(VddResolution r, bool relayout = true)
    {
        if (_resList.Contains(r)) return;
        _resList.Add(r);
        MarkDirty();
        if (relayout) RebuildChips();
    }

    void RebuildChips()
    {
        _chips.SuspendLayout();
        foreach (Control c in _chips.Controls.Cast<Control>().ToList()) { _chips.Controls.Remove(c); c.Dispose(); }
        foreach (var r in _resList.OrderBy(r => r.Width * r.Height).ThenBy(r => r.Refresh))
        {
            var chip = new Chip($"{r.Width} × {r.Height}  ·  {r.Refresh} Hz") { Value = r };
            chip.RemoveClicked += (s, _) =>
            {
                _resList.Remove((VddResolution)((Chip)s!).Value!);
                MarkDirty();
                RebuildChips();
            };
            _chips.Controls.Add(chip);
        }
        if (_resList.Count == 0)
            _chips.Controls.Add(new Label { Text = "Nog geen resoluties. Voeg er hieronder een toe.", AutoSize = true, ForeColor = T.SubText, BackColor = T.Card, Margin = new Padding(0, 7, 0, 0) });
        _chips.ResumeLayout();
        Ui.Relayout(_chips);
    }

    // ======================================================================
    // Pagina: Streaming
    // ======================================================================

    ScrollPage BuildStreaming()
    {
        var p = Page("Streaming", "Wat MoonDisplay doet als Sunshine een stream start en stopt.");

        p.Root.Add(Section("Verbinden"));
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Display, "Altijd een scherm beschikbaar houden",
                "Staat er geen ander scherm aan (monitor uit of niet aangesloten), dan zet MoonDisplay het virtuele scherm aan. " +
                "Zonder actief scherm weigert Sunshine elke verbinding, nog vóór MoonDisplay iets kan doen.", _keepAvailable)));

        p.Root.Add(Section("Resolutie"));
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Display, "Resolutie van de client volgen",
                "Het virtuele scherm krijgt dezelfde resolutie en framerate als je Moonlight-apparaat.", _followRes),
            new SettingRow(Glyph.Add, "Ontbrekende resoluties toevoegen",
                "Voeg een resolutie automatisch aan de driver toe als ze nog niet bestaat.", _autoAdd),
            new SettingRow(Glyph.Monitor, "Standaardresolutie",
                "Wordt gebruikt als 'volgen' uit staat of de client niets doorgeeft.",
                Inline(_defW, Sym("×"), _defH, Sym("@"), _defHz, Sym("Hz")))));

        p.Root.Add(Section("Beeld"));
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Hdr, "HDR van de client volgen", "Zet HDR aan op het virtuele scherm als de client HDR vraagt.", _followHdr)));

        p.Root.Add(Section("Tijdens de stream"));
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Monitor, "Virtueel scherm als hoofdscherm",
                "Taakbalk, vensters en games openen op het virtuele scherm. Sunshine streamt het hoofdscherm.", _primary),
            new SettingRow(Glyph.Power, "Andere schermen uitzetten",
                "Alleen het virtuele scherm blijft actief, zodat niets op je fysieke monitor terechtkomt.", _detach)));

        p.Root.Add(Section("Na de stream"));
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Power, "Virtueel scherm uitzetten", "Het scherm verdwijnt weer uit Windows.", _disableAfter),
            new SettingRow(Glyph.Refresh, "Schermindeling herstellen", "Zet je monitoren terug zoals ze vóór de stream stonden.", _restore)));

        foreach (var t in new[] { _keepAvailable, _followRes, _autoAdd, _followHdr, _primary, _detach, _disableAfter, _restore })
            t.CheckedChanged += (_, _) => SaveApp();
        foreach (var n in new[] { _defW, _defH, _defHz })
            n.ValueChanged += (_, _) => SaveApp();
        return p;
    }

    // ======================================================================
    // Pagina: Sunshine
    // ======================================================================

    ScrollPage BuildSunshine()
    {
        var p = Page("Sunshine");
        _sunHero = new HeroCard(_sunAction) { Margin = new Padding(0, 12, 0, 0) };
        _sunAction.Click += (_, _) => SunshineLink(Sunshine.GetLink(_confPath.Text.Trim()) == MoonDisplay.SunshineLink.Linked);
        p.Root.Add(_sunHero);

        p.Root.Add(Section("Instellingen"));
        var browse = new PillButton("", false, Glyph.Folder);
        browse.Click += (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = "sunshine.conf|sunshine.conf|Alle bestanden|*.*", FileName = _confPath.Text };
            if (d.ShowDialog(this) == DialogResult.OK) { _confPath.Text = d.FileName; SaveApp(); }
        };
        var restart = new PillButton("Herstarten", false, Glyph.Refresh);
        restart.Click += (_, _) => { SaveApp(); _tray.RunAction(_ctl.SunshineRestart, "Sunshine is herstart."); };
        _confPath.Leave += (_, _) => SaveApp();
        _service.Leave += (_, _) => SaveApp();
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Document, "Configuratiebestand", "Het bestand sunshine.conf in de config-map van Sunshine.", _confPath, browse),
            new SettingRow(Glyph.Settings, "Naam van de service", "Standaard 'SunshineService'.", _service),
            new SettingRow(Glyph.Refresh, "Sunshine herstarten", "Nodig nadat je de koppeling wijzigt.", restart)));

        p.Root.Add(Section("Handmatig instellen"));
        p.Root.Add(new TextBlock("Liever zelf? Ga in de webinterface van Sunshine naar Configuration → General → Command Preparations, " +
                                 "voeg een regel toe met deze twee commando's en zet 'Run as administrator' aan (zo werkt het ook op het aanmeldscherm).", T.Body, T.SubText, 2));
        var copyDo = new PillButton("Kopiëren", false, Glyph.Copy);
        var copyUndo = new PillButton("Kopiëren", false, Glyph.Copy);
        copyDo.Click += (_, _) => Copy(Sunshine.DoCmd, copyDo);
        copyUndo.Click += (_, _) => Copy(Sunshine.UndoCmd, copyUndo);
        _rowDo = new SettingRow(Glyph.Play, "Do-commando", Sunshine.DoCmd, copyDo) { DescFont = T.Mono };
        _rowUndo = new SettingRow(Glyph.Close, "Undo-commando", Sunshine.UndoCmd, copyUndo) { DescFont = T.Mono };
        var cmdCard = CardOf(_rowDo, _rowUndo);
        cmdCard.Margin = new Padding(0, 8, 0, 0);
        p.Root.Add(cmdCard);

        p.Root.Add(Section("Goed om te weten"));
        p.Root.Add(CardOf(new SettingRow(Glyph.Info, "Laat de schermbeheer-opties van Sunshine uit",
            "Zet in Sunshine onder Audio/Video de opties om de resolutie te wijzigen of een scherm primair te maken uit, en laat 'Output name' leeg. " +
            "MoonDisplay regelt dat al. Anders zitten de twee elkaar in de weg.")));
        return p;
    }

    void Copy(string text, PillButton b)
    {
        try { Clipboard.SetText(text); } catch { return; }
        var old = b.Text;
        b.Text = "Gekopieerd";
        var timer = new System.Windows.Forms.Timer { Interval = 1500 };
        timer.Tick += (_, _) => { timer.Dispose(); if (!b.IsDisposed) b.Text = old; };
        timer.Start();
    }

    // ======================================================================
    // Pagina: Geavanceerd
    // ======================================================================

    ScrollPage BuildAdvanced()
    {
        var p = Page("Geavanceerd", "Alleen nodig als iets niet automatisch werkt.");

        p.Root.Add(Section("Herkenning"));
        var browseXml = new PillButton("", false, Glyph.Folder);
        browseXml.Click += (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = "vdd_settings.xml|vdd_settings.xml|XML|*.xml", FileName = _vddXml.Text };
            if (d.ShowDialog(this) == DialogResult.OK) { _vddXml.Text = d.FileName; SaveApp(); LoadVdd(); }
        };
        foreach (var tb in new[] { _hwId, _vddXml, _match }) tb.Leave += (_, _) => { SaveApp(); RefreshStatus(); };
        p.Root.Add(CardOf(
            new SettingRow(Glyph.Settings, "Hardware-ID van de driver", "Standaard Root\\MttVDD. Meerdere ID's scheid je met ;", _hwId),
            new SettingRow(Glyph.Document, "Driverconfiguratie", "Pad naar vdd_settings.xml.", _vddXml, browseXml),
            new SettingRow(Glyph.Display, "Monitor-herkenning",
                "Wordt het virtuele scherm niet gevonden? Vul een stukje van de naam in uit de lijst hieronder.", _match)));

        var refresh = new PillButton("Vernieuwen", false, Glyph.Refresh);
        refresh.Click += (_, _) => RefreshDisplays();
        _displayRefreshRow = new SettingRow(Glyph.Refresh, "Lijst vernieuwen", "Het virtuele scherm is gemarkeerd met 'Virtueel'.", refresh);
        p.Root.Add(Section("Actieve schermen"));
        p.Root.Add(_displayCard);

        p.Root.Add(Section("Logboek"));
        _log.BackColor = T.Card;
        _log.ForeColor = T.Text;
        _log.Font = T.Mono;
        T.StyleNative(_log);
        var logHost = new Panel { Height = 240, BackColor = T.Card, Padding = new Padding(16, 10, 8, 10) };
        _log.Dock = DockStyle.Fill;
        logHost.Controls.Add(_log);
        var openLog = new PillButton("Logbestand openen", false, Glyph.Document);
        openLog.Click += (_, _) => Open(Log.FilePath);
        var openDir = new PillButton("Map openen", false, Glyph.Folder);
        openDir.Click += (_, _) => Open(Paths.DataDir);
        p.Root.Add(CardOf(logHost, new SettingRow(null, "Instellingen en logboek", Paths.DataDir, openLog, openDir)));

        p.Root.Add(Section("Installatie"));
        var reinstall = new PillButton("Herstellen", false, Glyph.Refresh);
        reinstall.Click += (_, _) => Repair();
        var uninstall = new PillButton("Verwijderen", false, Glyph.Close);
        uninstall.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Paths.InstalledExe, "--uninstall") { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "MoonDisplay"); }
        };
        _btnUpdateAdv.Click += (_, _) => _tray.StartUpdate();
        _btnCheck.Click += (_, _) => _ = _tray.CheckUpdatesAsync(manual: true);
        _autoUpdate.CheckedChanged += (_, _) => SaveApp();
        var releases = new PillButton("Releases", false, Glyph.Link);
        releases.Click += (_, _) => Open(Updater.ReleasesPage);
        _rowUpdateAdv = new SettingRow(Glyph.Download, "Updates", "", _btnUpdateAdv, _btnCheck, releases);
        p.Root.Add(CardOf(
            _rowUpdateAdv,
            new SettingRow(Glyph.Clock, "Automatisch controleren op updates", "Bij het opstarten en elke 12 uur, via GitHub. Er wordt niets geïnstalleerd zonder je toestemming.", _autoUpdate),
            new SettingRow(Glyph.Folder, $"MoonDisplay {Updater.Norm(Paths.CurrentVersion)}", Paths.InstallDir, reinstall),
            new SettingRow(Glyph.Close, "MoonDisplay verwijderen", "Verwijdert de service, het icoon en de koppeling met Sunshine. De driver blijft staan.", uninstall)));
        return p;
    }

    static void Open(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "MoonDisplay"); }
    }

    void RefreshDisplays()
    {
        _displayCard.SuspendLayout();
        foreach (Control c in _displayCard.Controls.Cast<Control>().ToList())
        {
            _displayCard.Controls.Remove(c);
            if (c != _displayRefreshRow) c.Dispose();
        }
        try
        {
            var info = _ctl.Info();
            var list = DisplayManager.GetActiveTargets();
            foreach (var d in list)
            {
                var mode = DisplayManager.GetCurrentMode(d.GdiName);
                bool virt = DisplayManager.IsVirtual(d, info.InstanceId, SettingsStore.Current.MonitorMatch);
                var name = string.IsNullOrWhiteSpace(d.FriendlyName) ? "Scherm zonder naam" : d.FriendlyName;
                var row = virt
                    ? new SettingRow(Glyph.Display, name, $"{d.GdiName}  ·  {mode}\n{d.MonitorPath}", new Badge("Virtueel", T.Accent))
                    : new SettingRow(Glyph.Display, name, $"{d.GdiName}  ·  {mode}\n{d.MonitorPath}");
                row.SetGlyph(Glyph.Display, virt ? T.Accent : null);
                _displayCard.Add(row);
            }
            if (list.Count == 0) _displayCard.Add(new SettingRow(Glyph.Info, "Geen actieve schermen gevonden", ""));
        }
        catch (Exception ex) { _displayCard.Add(new SettingRow(Glyph.Error, "Schermen opvragen mislukt", ex.Message)); }
        if (_displayRefreshRow != null) _displayCard.Add(_displayRefreshRow);
        _displayCard.ResumeLayout();
        Ui.Relayout(_displayCard);
    }

    // ======================================================================
    // Gegevens laden / opslaan
    // ======================================================================

    void LoadApp()
    {
        var s = SettingsStore.Current;
        RefreshAutostart();
        _startup.SelectedIndex = (int)s.OnStartup;
        _notify.SetSilently(s.Notifications);
        _disableOnExit.SetSilently(s.DisableOnExit);
        _keepAvailable.SetSilently(s.KeepDisplayAvailable);
        _autoUpdate.SetSilently(s.AutoCheckUpdates);
        _followRes.SetSilently(s.FollowClientResolution);
        _autoAdd.SetSilently(s.AutoAddResolutions);
        _followHdr.SetSilently(s.FollowClientHdr);
        _primary.SetSilently(s.MakePrimary);
        _detach.SetSilently(s.DisableOtherDisplays);
        _disableAfter.SetSilently(s.DisableAfterStream);
        _restore.SetSilently(s.RestoreLayout);
        _defW.Value = Math.Clamp(s.DefaultWidth, (int)_defW.Minimum, (int)_defW.Maximum);
        _defH.Value = Math.Clamp(s.DefaultHeight, (int)_defH.Minimum, (int)_defH.Maximum);
        _defHz.Value = Math.Clamp(s.DefaultRefresh, (int)_defHz.Minimum, (int)_defHz.Maximum);
        _confPath.Text = s.SunshineConfigPath;
        _service.Text = s.SunshineServiceName;
        _hwId.Text = s.HardwareId;
        _vddXml.Text = s.VddSettingsPath;
        _match.Text = s.MonitorMatch;
    }

    void SaveApp()
    {
        if (_loading) return;
        var s = SettingsStore.Current.Clone();
        s.OnStartup = (StartupAction)Math.Max(0, _startup.SelectedIndex);
        s.Notifications = _notify.Checked;
        s.DisableOnExit = _disableOnExit.Checked;
        s.KeepDisplayAvailable = _keepAvailable.Checked;
        s.AutoCheckUpdates = _autoUpdate.Checked;
        s.FollowClientResolution = _followRes.Checked;
        s.AutoAddResolutions = _autoAdd.Checked;
        s.FollowClientHdr = _followHdr.Checked;
        s.MakePrimary = _primary.Checked;
        s.DisableOtherDisplays = _detach.Checked;
        s.DisableAfterStream = _disableAfter.Checked;
        s.RestoreLayout = _restore.Checked;
        s.DefaultWidth = (int)_defW.Value;
        s.DefaultHeight = (int)_defH.Value;
        s.DefaultRefresh = (int)_defHz.Value;
        s.SunshineConfigPath = _confPath.Text.Trim();
        s.SunshineServiceName = string.IsNullOrWhiteSpace(_service.Text) ? "SunshineService" : _service.Text.Trim();
        s.HardwareId = string.IsNullOrWhiteSpace(_hwId.Text) ? @"Root\MttVDD" : _hwId.Text.Trim();
        s.VddSettingsPath = _vddXml.Text.Trim();
        s.MonitorMatch = _match.Text.Trim();
        try { SettingsStore.Save(s); }
        catch (Exception ex) { Log.Error("Instellingen opslaan mislukt: " + ex.Message); }
        UpdateSunshine();
    }

    void SetAutostart()
    {
        if (_loading) return;
        try { Autostart.Set(_autostart.Checked); }
        catch (Exception ex)
        {
            _autostart.SetSilently(Autostart.IsEnabled());
            MessageBox.Show(this, ex.Message, "Autostart", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        RefreshAutostart();
    }

    void RefreshAutostart()
    {
        bool on = Autostart.IsEnabled();
        _autostart.SetSilently(on);
        _rowAutostart.SetGlyph(on ? Glyph.CheckCircle : Glyph.Info, on ? T.Success : T.SubText);
    }

    /// <summary>Opnieuw installeren (met beheerdersrechten): zet service, koppeling en snelkoppeling recht.</summary>
    void Repair()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Paths.CurrentExe, "--setup --go")
            { UseShellExecute = true, Verb = "runas" });
        }
        catch (System.ComponentModel.Win32Exception) { }
    }

    void LoadVdd()
    {
        bool was = _loading;
        _loading = true;
        _gpu.Items.Clear();
        _gpu.Items.Add("default");
        try { foreach (var a in DisplayManager.ListAdapters()) _gpu.Items.Add(a); } catch { }
        try
        {
            _vdd = VddConfig.Load(SettingsStore.Current.VddSettingsPath);
            _vddInfo.Text = "Bestand: " + _vdd.FilePath;
            _monCount.Value = Math.Clamp(_vdd.MonitorCount, 1, 8);
            _gpu.Text = _vdd.Gpu;
            _rates.Text = string.Join(", ", _vdd.RefreshRates);
            _sdr10.SetSilently(_vdd.Sdr10Bit);
            _hdrPlus.SetSilently(_vdd.HdrPlus);
            _resList = _vdd.Resolutions.Distinct().ToList();
        }
        catch (Exception ex)
        {
            _vdd = null;
            _resList = new();
            _vddInfo.Text = "Kan de driverconfiguratie niet laden: " + ex.Message;
        }
        RebuildChips();
        RebuildQuickRes();
        _vddDirty = false;
        if (_applyBar != null) _applyBar.Visible = false;
        _loading = was;
    }

    void SaveVdd()
    {
        if (_vdd == null) { MessageBox.Show(this, "De driverconfiguratie is niet geladen.", "MoonDisplay"); return; }
        var data = new VddConfigData
        {
            MonitorCount = (int)_monCount.Value,
            Gpu = _gpu.Text.Trim(),
            Resolutions = _resList.ToList(),
            RefreshRates = _rates.Text.Split(',', ';', ' ')
                .Select(x => int.TryParse(x.Trim(), out var v) ? v : 0).Where(v => v > 0).Distinct().ToList(),
            Sdr10Bit = _sdr10.Checked,
            HdrPlus = _hdrPlus.Checked
        };
        SaveApp(); // zodat de service het juiste pad naar vdd_settings.xml gebruikt
        _vddDirty = false;
        _applyBar.Visible = false;
        RebuildQuickRes();
        // De service schrijft het bestand (beheerdersrechten nodig) en herstart de driver als die aan staat.
        _tray.RunAction(() => _ctl.SaveVddConfig(data), "Driverinstellingen toegepast.");
    }

    void RebuildQuickRes()
    {
        var sel = _quickRes.SelectedItem as VddResolution;
        _quickRes.Items.Clear();
        foreach (var r in _resList.OrderByDescending(r => r.Width * r.Height).ThenByDescending(r => r.Refresh))
            _quickRes.Items.Add(r);
        if (sel != null && _quickRes.Items.Contains(sel)) _quickRes.SelectedItem = sel;
        else if (_quickRes.Items.Count > 0) _quickRes.SelectedIndex = 0;
    }

    // ======================================================================
    // Status
    // ======================================================================

    public void RefreshStatus()
    {
        if (IsDisposed) return;
        var info = _ctl.Info();
        bool on = info.State == VddState.Enabled;
        var v = on ? _ctl.FindVirtual() : null;
        var mode = v != null ? DisplayManager.GetCurrentMode(v.GdiName) : null;

        // Hero
        if (_ctl.Streaming)
            _hero.Set(Glyph.Play, T.Streaming, "Er loopt een stream", mode != null ? $"{mode}  ·  {v!.GdiName}" : "Virtueel scherm actief", "Live");
        else if (info.State == VddState.NotFound)
            _hero.Set(Glyph.Warning, T.Danger, "Driver niet gevonden", "Installeer de Virtual Display Driver om te beginnen.");
        else if (on)
            _hero.Set(Glyph.Monitor, T.Success, "Virtueel scherm staat aan", mode != null ? $"{mode}  ·  {v!.GdiName}" : "Scherm wordt gestart…");
        else if (info.State == VddState.Problem)
            _hero.Set(Glyph.Warning, T.Warning, "De driver meldt een probleem", $"Foutcode {info.ProblemCode}. Probeer de driver te herstarten.");
        else
            _hero.Set(Glyph.Monitor, T.SubText, "Virtueel scherm staat uit", "Het gaat vanzelf aan zodra Sunshine een stream start.");

        _heroToggle.SetSilently(on);
        _heroToggle.Enabled = info.State != VddState.NotFound;

        // Snelle resolutie: selecteer de huidige als die in de lijst staat (niet tijdens bewerken)
        if (mode != null && !_quickRes.DroppedDown && !_quickRes.Focused)
            foreach (VddResolution r in _quickRes.Items)
                if (r.Width == mode.Width && r.Height == mode.Height && Math.Abs(r.Refresh - mode.Refresh) <= 1) { _quickRes.SelectedItem = r; break; }

        // Checklist
        bool found = info.State != VddState.NotFound;
        _rowDriver.SetGlyph(found ? Glyph.CheckCircle : Glyph.Warning, found ? T.Success : T.Warning);
        _rowDriver.Title = found ? "Virtual Display Driver is geïnstalleerd" : "Virtual Display Driver ontbreekt";
        _rowDriver.Description = found ? info.InstanceId : "Nodig om een virtueel scherm te maken. Installeren gaat via winget.";
        _btnInstallDriver.Visible = !found;

        bool svc = _tray.ServiceOk;
        _rowService.SetGlyph(svc ? Glyph.CheckCircle : Glyph.Warning, svc ? T.Success : T.Danger);
        _rowService.Title = svc ? "MoonDisplay-service draait" : "MoonDisplay-service reageert niet";
        _rowService.Description = svc
            ? "Start mee met Windows, ook vóór het aanmelden. Je kan het aanmeldscherm dus via Moonlight overnemen."
            : "Zonder service kan het virtuele scherm niet aan of uit. Klik op Herstellen om ze opnieuw te installeren en te starten.";
        _btnRepair.Visible = !svc;


        UpdateSunshine();
    }

    void RefreshUpdate()
    {
        if (IsDisposed) return;
        var u = _tray.AvailableUpdate;
        _readyCard.SetShown(_rowUpdate, u != null);
        if (u != null)
        {
            _rowUpdate.Title = $"MoonDisplay {u.Version} is beschikbaar";
            _rowUpdate.Description = _tray.Updating ? _tray.UpdateStatus : "Bijwerken duurt een halve minuut. Windows vraagt één keer om toestemming.";
        }
        _btnUpdate.Enabled = _btnUpdateAdv.Enabled = !_tray.Updating;
        _btnUpdateAdv.Visible = u != null;
        _rowUpdateAdv.Description = _tray.UpdateStatus;
        _rowUpdateAdv.SetGlyph(Glyph.Download, u != null ? T.Accent : null);
    }

    void UpdateSunshine()
    {
        var path = SettingsStore.Current.SunshineConfigPath;
        var link = Sunshine.GetLink(path);
        bool exists = link != MoonDisplay.SunshineLink.NoConfig;
        bool linked = link == MoonDisplay.SunshineLink.Linked;
        bool outdated = link == MoonDisplay.SunshineLink.Outdated;

        _rowSunshine.SetGlyph(linked ? Glyph.CheckCircle : Glyph.Warning, linked ? T.Success : T.Warning);
        _rowSunshine.Title = linked ? "Gekoppeld aan Sunshine" : outdated ? "Koppeling met Sunshine bijwerken" : "Nog niet gekoppeld aan Sunshine";
        _rowSunshine.Description = linked ? "Sunshine roept MoonDisplay aan bij elke stream, ook op het aanmeldscherm."
            : outdated ? "De koppeling is van een oudere versie en werkt niet op het aanmeldscherm."
            : exists ? "Koppel om het virtuele scherm automatisch te laten aan- en uitgaan."
            : "sunshine.conf niet gevonden. Stel het pad in op de pagina Sunshine.";
        _btnLink.Text = outdated ? "Bijwerken" : "Koppelen";
        _btnLink.Visible = !linked && exists;
        _btnSunPage.Visible = !exists;

        if (linked)
            _sunHero.Set(Glyph.Sun, T.Success, "Gekoppeld aan Sunshine", "Bij elke stream zet MoonDisplay het virtuele scherm klaar, ook als nog niemand aangemeld is.");
        else if (outdated)
            _sunHero.Set(Glyph.Sun, T.Warning, "Koppeling bijwerken", "De koppeling is van een oudere versie. Klik op Bijwerken; Sunshine herstart even.");
        else if (exists)
            _sunHero.Set(Glyph.Sun, T.Warning, "Nog niet gekoppeld", "Klik op Koppelen. MoonDisplay voegt zichzelf toe aan sunshine.conf (er wordt eerst een backup gemaakt).");
        else
            _sunHero.Set(Glyph.Sun, T.Danger, "Sunshine niet gevonden", "Controleer het pad naar sunshine.conf hieronder.");
        _sunAction.Text = linked ? "Ontkoppelen" : outdated ? "Bijwerken" : "Koppelen";
        _sunAction.Enabled = exists;
        _rowDo.Description = Sunshine.DoCmd;
        _rowUndo.Description = Sunshine.UndoCmd;
    }

    // ======================================================================
    // Acties
    // ======================================================================

    void SunshineLink(bool remove)
    {
        SaveApp();
        // sunshine.conf staat in Program Files: de service past het aan.
        if (!RunUi(() => _ctl.SunshineLink(remove), null)) return;
        UpdateSunshine();
        if (MessageBox.Show(this, (remove ? "Ontkoppeld." : "Gekoppeld!") + "\n\nSunshine moet herstarten om dit toe te passen. Nu herstarten?",
                "MoonDisplay", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            RunUi(_ctl.SunshineRestart, "Sunshine is herstart.");
    }

    void InstallDriver()
    {
        if (MessageBox.Show(this,
                "De Virtual Display Driver wordt geïnstalleerd met:\n\nwinget install --id=VirtualDrivers.Virtual-Display-Driver -e\n\nDoorgaan?",
                "Driver installeren", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
                "/k winget install --id=VirtualDrivers.Virtual-Display-Driver -e") { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "MoonDisplay"); }
    }

    bool RunUi(Action a, string? ok)
    {
        UseWaitCursor = true;
        try
        {
            a();
            if (ok != null) MessageBox.Show(this, ok, "MoonDisplay", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex.Message);
            MessageBox.Show(this, ex.Message, "MoonDisplay", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally { UseWaitCursor = false; }
    }
}
