using System.Diagnostics;

namespace MoonDisplay;

/// <summary>Installatievenster: installeren, bijwerken of openen.</summary>
public sealed class SetupForm : Form
{
    readonly Theme T = Theme.Current;
    readonly ToggleSwitch _sunshine = new();
    readonly ToggleSwitch _autostart = new();
    readonly PillButton _primary;
    readonly PillButton _secondary = new("Annuleren");
    readonly Label _progress = new() { AutoSize = false, Height = 24 };
    readonly bool _autoGo;
    bool _done, _busy;

    enum Mode { Install, Update, Reinstall }
    readonly Mode _mode;

    public SetupForm(bool autoGo)
    {
        _autoGo = autoGo;
        var installed = Paths.InstalledVersion;
        _mode = installed == null ? Mode.Install : installed < Paths.CurrentVersion ? Mode.Update : Mode.Reinstall;

        Text = "MoonDisplay installeren";
        Icon = IconFactory.Create(IconFactory.On, false);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = T.Body;
        BackColor = T.Window;
        ForeColor = T.Text;
        ClientSize = new Size(660, 680);

        var conf = SettingsStore.Current.SunshineConfigPath;
        var link = Sunshine.GetLink(conf);
        _sunshine.SetSilently(link != SunshineLink.NoConfig);
        _sunshine.Enabled = link != SunshineLink.NoConfig;
        _autostart.SetSilently(_mode == Mode.Install || Autostart.IsEnabled());

        var page = new ScrollPage { Dock = DockStyle.Fill };
        page.Root.Add(new TextBlock(_mode switch
        {
            Mode.Install => "MoonDisplay installeren",
            Mode.Update => "MoonDisplay bijwerken",
            _ => "MoonDisplay is al geïnstalleerd"
        }, T.Title, T.Text));
        page.Root.Add(new TextBlock(_mode switch
        {
            Mode.Install => $"Versie {Paths.CurrentVersion.ToString(3)}",
            Mode.Update => $"Van versie {installed?.ToString(3)} naar {Paths.CurrentVersion.ToString(3)}. Je instellingen blijven bewaard.",
            _ => $"Versie {installed?.ToString(3)} staat al op deze pc. Je kan ze openen of opnieuw installeren."
        }, T.Body, T.SubText, 2));

        page.Root.Add(new TextBlock("Wat er gebeurt", T.BodyStrong, T.Text, 20));
        var what = new Card();
        what.Add(new SettingRow(Glyph.Folder, "Programma", Paths.InstallDir));
        what.Add(new SettingRow(Glyph.Power, "MoonDisplay-service",
            "Start mee met Windows, nog vóór het aanmelden. Zo kan je via Moonlight ook het aanmeldscherm overnemen."));
        what.Add(new SettingRow(Glyph.Monitor, "Icoon in het systeemvak", "Voor de instellingen. Draait zonder beheerdersrechten."));
        page.Root.Add(what);

        page.Root.Add(new TextBlock("Opties", T.BodyStrong, T.Text, 20));
        page.Root.Add(CardOf(
            new SettingRow(Glyph.Sun, "Koppelen met Sunshine",
                link == SunshineLink.NoConfig ? "Sunshine niet gevonden. Je kan later koppelen."
                : link == SunshineLink.Linked ? "Al gekoppeld."
                : "Sunshine roept MoonDisplay aan bij elke stream, ook op het aanmeldscherm. Sunshine herstart even.", _sunshine),
            new SettingRow(Glyph.Play, "Icoon tonen bij aanmelden", "Je kan dit later wijzigen op het Overzicht.", _autostart)));

        var bar = new Panel { Dock = DockStyle.Bottom, Height = 72, BackColor = T.Sidebar };
        _primary = new PillButton(_mode switch { Mode.Install => "Installeren", Mode.Update => "Bijwerken", _ => "Openen" }, true,
            _mode == Mode.Reinstall ? Glyph.Play : Glyph.Download) { BackColor = T.Sidebar };
        _secondary.BackColor = T.Sidebar;
        if (_mode == Mode.Reinstall) _secondary.Text = "Opnieuw installeren";
        _progress.Font = T.Body; _progress.ForeColor = T.SubText; _progress.BackColor = T.Sidebar;
        _progress.TextAlign = ContentAlignment.MiddleLeft;
        bar.Controls.AddRange(new Control[] { _progress, _primary, _secondary });
        void place()
        {
            _primary.Location = new Point(bar.ClientSize.Width - 28 - _primary.Width, 20);
            _secondary.Location = new Point(_primary.Left - 8 - _secondary.Width, 20);
            _progress.SetBounds(28, 24, Math.Max(10, _secondary.Left - 40), 24);
        }
        bar.Resize += (_, _) => place();
        _primary.TextChanged += (_, _) => place();
        _secondary.TextChanged += (_, _) => place();
        bar.Paint += (_, e) => { using var pen = new Pen(T.Border); e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0); };

        _primary.Click += (_, _) => OnPrimary();
        _secondary.Click += (_, _) => OnSecondary();

        Controls.Add(page);
        Controls.Add(bar);
        place();
        FormClosing += (_, e) => { if (_busy) e.Cancel = true; };
    }

    static Card CardOf(params Control[] rows)
    {
        var c = new Card();
        foreach (var r in rows) c.Add(r);
        return c;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); T.StyleTitleBar(this); }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_autoGo) BeginInstall();
    }

    void OnPrimary()
    {
        if (_done) { OpenTray(); Close(); return; }
        if (_mode == Mode.Reinstall) { OpenTray(); Close(); return; }
        BeginInstall();
    }

    void OnSecondary()
    {
        if (_done || (_mode != Mode.Reinstall)) { Close(); return; }
        BeginInstall(); // opnieuw installeren
    }

    void OpenTray()
    {
        try
        {
            if (Program.IsElevated) Installer.StartUnelevated(Paths.InstalledExe);
            else Process.Start(new ProcessStartInfo(Paths.InstalledExe, "--tray") { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "MoonDisplay"); }
    }

    void BeginInstall()
    {
        if (!Program.IsElevated)
        {
            // Opnieuw starten met beheerdersrechten; die kopie begint meteen.
            var args = $"--setup --go{(_sunshine.Checked ? "" : " --no-sunshine")}{(_autostart.Checked ? "" : " --no-autostart")}";
            try
            {
                Process.Start(new ProcessStartInfo(Paths.CurrentExe, args) { UseShellExecute = true, Verb = "runas" });
                Close();
            }
            catch (System.ComponentModel.Win32Exception) { _progress.Text = "Beheerdersrechten zijn nodig om te installeren."; }
            return;
        }

        _busy = true;
        _primary.Enabled = _secondary.Enabled = false;
        _sunshine.Enabled = _autostart.Enabled = false;
        var opts = new InstallOptions(_sunshine.Checked, _autostart.Checked);
        Task.Run(() => Installer.Install(opts, msg => BeginInvoke(new Action(() => _progress.Text = msg))))
            .ContinueWith(t =>
            {
                _busy = false;
                _primary.Enabled = _secondary.Enabled = true;
                if (t.IsFaulted)
                {
                    var msg = t.Exception?.GetBaseException().Message ?? "Onbekende fout";
                    Log.Error("Installatie mislukt: " + msg);
                    _progress.ForeColor = T.Danger;
                    _progress.Text = "Mislukt: " + msg;
                    _primary.Text = "Opnieuw proberen";
                    return;
                }
                _done = true;
                if (_updateMode)
                {
                    // Bijgewerkt vanuit de app zelf: icoon opnieuw starten en dit venster vanzelf sluiten.
                    Log.Info("Bijwerken voltooid.");
                    OpenTray();
                    var close = new System.Windows.Forms.Timer { Interval = 2500 };
                    close.Tick += (_, _) => { close.Stop(); Close(); };
                    close.Start();
                }
                _progress.ForeColor = T.Success;
                _progress.Text = Installer.AgentReachable() ? "Geïnstalleerd. De service draait." : "Geïnstalleerd. De service start zo dadelijk.";
                _primary.Text = "MoonDisplay openen";
                _secondary.Text = "Sluiten";
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // Optievlaggen bij een verhoogde herstart.
    bool _updateMode;

    public void ApplyFlags(string[] args)
    {
        _updateMode = args.Contains("--update");
        if (args.Contains("--no-sunshine")) _sunshine.SetSilently(false);
        if (args.Contains("--no-autostart")) _autostart.SetSilently(false);
    }

    /// <summary>Verwijderen, met bevestiging.</summary>
    public static int RunUninstall()
    {
        var r = MessageBox.Show(
            "MoonDisplay verwijderen?\n\nDe service, het icoon en de koppeling met Sunshine worden verwijderd. " +
            "De Virtual Display Driver zelf blijft staan.\n\nWil je ook je instellingen en het logboek wissen?\n\n" +
            "Ja = alles wissen    Nee = instellingen bewaren    Annuleren = niets doen",
            "MoonDisplay verwijderen", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Cancel) return 1;
        try
        {
            Installer.Uninstall(r == DialogResult.Yes, _ => { });
            MessageBox.Show("MoonDisplay is verwijderd.", "MoonDisplay", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Verwijderen mislukt: " + ex.Message, "MoonDisplay", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
