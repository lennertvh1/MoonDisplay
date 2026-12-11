namespace MoonDisplay;

public sealed class TrayContext : ApplicationContext
{
    readonly Controller _ctl = new(remote: true);
    readonly NotifyIcon _tray;
    readonly ContextMenuStrip _menu = new();
    readonly ToolStripMenuItem _status = new() { Enabled = false };
    readonly ToolStripMenuItem _toggle = new("Virtueel display aan");
    readonly ToolStripMenuItem _resMenu = new("Resolutie");
    readonly ToolStripMenuItem _updateItem = new("Bijwerken") { Visible = false };
    readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 12 * 60 * 60 * 1000 };
    readonly Control _ui = new();
    readonly System.Windows.Forms.Timer _poll = new() { Interval = 4000 };
    readonly CancellationTokenSource _cts = new();
    readonly Icon _iconOff = IconFactory.Create(IconFactory.Off, false);
    readonly Icon _iconOn = IconFactory.Create(IconFactory.On, false);
    readonly Icon _iconStream = IconFactory.Create(IconFactory.Streaming, true);
    readonly Icon _iconMissing = IconFactory.Create(IconFactory.Missing, false);
    SettingsForm? _form;
    bool _busy;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string? title);

    static bool TaskbarReady() { try { return FindWindow("Shell_TrayWnd", null) != IntPtr.Zero; } catch { return true; } }

    public TrayContext()
    {
        _ui.CreateControl();

        _menu.Items.Add(new ToolStripMenuItem("MoonDisplay") { Enabled = false, Font = Theme.Current.BodyStrong });
        _menu.Items.Add(_status);
        _updateItem.Click += (_, _) => StartUpdate();
        _menu.Items.Add(_updateItem);
        _menu.Items.Add(new ToolStripSeparator());
        _toggle.Click += (_, _) => RunAction(_ctl.Toggle);
        _menu.Items.Add(_toggle);
        _menu.Items.Add(_resMenu);
        _menu.Items.Add("Driver herstarten", null, (_, _) => RunAction(_ctl.RestartDriver));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Instellingen…", null, (_, _) => ShowSettings("overview"));
        _menu.Items.Add("Sunshine…", null, (_, _) => ShowSettings("sunshine"));
        _menu.Items.Add("Logboek openen", null, (_, _) => OpenLog());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Afsluiten", null, (_, _) => ExitThread());
        _menu.Opening += (_, _) =>
        {
            Theme.Reload();
            _menu.Renderer = new MenuRenderer(Theme.Current);
            _menu.Font = Theme.Current.Body;
            RefreshState();
            BuildResolutionMenu();
        };
        _menu.Padding = new Padding(0, 4, 0, 4);

        _tray = new NotifyIcon
        {
            Icon = _iconOff,
            Text = "MoonDisplay",
            ContextMenuStrip = _menu,
            Visible = false
        };
        ShowIconWhenTaskbarReady();
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowSettings("overview"); };

        _ctl.StateChanged += () => Ui(RefreshState);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Onverwachte fout: " + e.ExceptionObject);

        // Tweede start van de tray (bv. via het startmenu) → dit venster naar voren.
        try
        {
            var ev = new EventWaitHandle(false, EventResetMode.AutoReset, Program.TrayShowEvent);
            _showEvent = ev;
            new Thread(() =>
            {
                while (!_cts.IsCancellationRequested)
                    if (ev.WaitOne(1000)) Ui(() => ShowSettings("overview"));
            }) { IsBackground = true, Name = "tray-show" }.Start();
        }
        catch (Exception ex) { Log.Warn("Signaal voor tweede start niet beschikbaar: " + ex.Message); }

        _poll.Tick += (_, _) => { PingService(); RefreshState(); };

        // Updates: kort na het opstarten en daarna elke 12 uur.
        _tray.BalloonTipClicked += (_, _) => { if (_balloonIsUpdate) StartUpdate(); };
        _updateTimer.Tick += (_, _) => _ = CheckUpdatesAsync(manual: false);
        _updateTimer.Start();
        var first = new System.Windows.Forms.Timer { Interval = 45000 };
        first.Tick += (_, _) => { first.Stop(); first.Dispose(); _ = CheckUpdatesAsync(manual: false); };
        first.Start();
        _poll.Start();

        _lastStreaming = _ctl.Streaming;
        PingService();
        RefreshState();
    }

    readonly EventWaitHandle? _showEvent;
    bool _lastStreaming;
    volatile bool _serviceOk = true;
    volatile bool _pinging;

    /// <summary>Controleert op de achtergrond of de service (agent) bereikbaar is.</summary>
    void PingService()
    {
        if (_pinging) return;
        _pinging = true;
        Task.Run(() =>
        {
            bool ok = Ipc.Send("ping", 800)?.StartsWith("OK") == true;
            _pinging = false;
            if (ok != _serviceOk) { _serviceOk = ok; Ui(RefreshState); }
        });
    }

    public bool ServiceOk => _serviceOk;

    // ------------------------------------------------------------------ updates

    bool _balloonIsUpdate, _updating;
    public UpdateInfo? AvailableUpdate { get; private set; }
    public string UpdateStatus { get; private set; } = "Nog niet gecontroleerd.";
    public bool Updating => _updating;
    public event Action? UpdateStateChanged;

    void UpdateChanged()
    {
        _updateItem.Visible = AvailableUpdate != null;
        _updateItem.Text = AvailableUpdate != null ? $"Bijwerken naar {AvailableUpdate.Version}…" : "Bijwerken";
        _updateItem.Enabled = !_updating;
        try { UpdateStateChanged?.Invoke(); } catch { }
    }

    /// <summary>Controleert GitHub op een nieuwere versie. Bij 'manual' ook melden als er geen is of als het mislukt.</summary>
    public async Task CheckUpdatesAsync(bool manual)
    {
        if (!manual && !SettingsStore.Current.AutoCheckUpdates) return;
        UpdateStatus = "Controleren…";
        Ui(UpdateChanged);
        try
        {
            var u = await Updater.CheckAsync();
            AvailableUpdate = u;
            UpdateStatus = u != null
                ? $"Versie {u.Version} is beschikbaar (je hebt {Updater.Norm(Paths.CurrentVersion)})."
                : $"Je hebt de nieuwste versie ({Updater.Norm(Paths.CurrentVersion)}). Gecontroleerd om {DateTime.Now:HH:mm}.";
            if (u != null)
            {
                Log.Info($"Update beschikbaar: {u.Version}.");
                Ui(() =>
                {
                    _balloonIsUpdate = true;
                    if (_tray.Visible)
                        _tray.ShowBalloonTip(6000, "Update voor MoonDisplay", $"Versie {u.Version} is beschikbaar. Klik hier om bij te werken.", ToolTipIcon.Info);
                });
            }
        }
        catch (Exception ex)
        {
            UpdateStatus = "Controleren mislukt: " + ex.Message;
            if (manual) Log.Warn("Updates controleren: " + ex.Message);
        }
        Ui(UpdateChanged);
    }

    /// <summary>Downloadt de update en start de installer (één UAC-vraag). De installer sluit deze app en start ze opnieuw.</summary>
    public void StartUpdate()
    {
        var u = AvailableUpdate;
        if (u == null || _updating) return;
        if (_ctl.Streaming &&
            MessageBox.Show("Er loopt een stream. Bijwerken herstart de service, waardoor de stream kan stoppen. Toch bijwerken?",
                "MoonDisplay", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

        _updating = true;
        _balloonIsUpdate = false;
        UpdateStatus = $"Versie {u.Version} downloaden…";
        UpdateChanged();
        var progress = new Progress<int>(p => { UpdateStatus = $"Versie {u.Version} downloaden… {p}%"; UpdateChanged(); });
        Task.Run(() => Updater.DownloadAsync(u, progress)).ContinueWith(t =>
        {
            _updating = false;
            if (t.IsFaulted)
            {
                var msg = t.Exception?.GetBaseException().Message ?? "onbekende fout";
                UpdateStatus = "Bijwerken mislukt: " + msg;
                Log.Error("Update downloaden: " + msg);
                _tray.ShowBalloonTip(5000, "MoonDisplay", "Bijwerken mislukt: " + msg, ToolTipIcon.Error);
            }
            else if (Updater.LaunchInstaller(t.Result))
                UpdateStatus = "Installer gestart…";
            else
                UpdateStatus = $"Versie {u.Version} staat klaar. Bijwerken werd geannuleerd.";
            UpdateChanged();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Bij aanmelden kan de taakbalk nog niet bestaan; wacht er maximaal 2 minuten op.</summary>
    void ShowIconWhenTaskbarReady()
    {
        void show()
        {
            _tray.Visible = true;
            Log.Info("Tray-icoon zichtbaar.");
            if (Program.StartedByAutostart && SettingsStore.Current.Notifications)
                _tray.ShowBalloonTip(3000, "MoonDisplay", "MoonDisplay draait in het systeemvak.", ToolTipIcon.Info);
        }
        if (TaskbarReady()) { show(); return; }

        Log.Info("Taakbalk nog niet klaar, wachten…");
        int waited = 0;
        var t = new System.Windows.Forms.Timer { Interval = 1000 };
        t.Tick += (_, _) =>
        {
            waited++;
            if (!TaskbarReady() && waited < 120) return;
            t.Stop(); t.Dispose();
            // Even extra wachten: Verkenner meldt de taakbalk soms iets te vroeg.
            var d = new System.Windows.Forms.Timer { Interval = 3000 };
            d.Tick += (_, _) => { d.Stop(); d.Dispose(); show(); };
            d.Start();
        };
        t.Start();
    }

    void Ui(Action a)
    {
        if (_ui.IsDisposed) return;
        if (_ui.InvokeRequired) _ui.BeginInvoke(a); else a();
    }



    public void RunAction(Action a, string? doneMessage = null)
    {
        if (_busy) return;
        _busy = true;
        _toggle.Enabled = false;
        Task.Run(() =>
        {
            try
            {
                a();
                if (doneMessage != null) Ui(() => _tray.ShowBalloonTip(2000, "MoonDisplay", doneMessage, ToolTipIcon.Info));
            }
            catch (Exception ex)
            {
                Log.Error(ex.Message);
                Ui(() => _tray.ShowBalloonTip(4000, "MoonDisplay", ex.Message, ToolTipIcon.Error));
            }
            finally
            {
                Ui(() => { _busy = false; _toggle.Enabled = true; RefreshState(); });
            }
        });
    }

    void RefreshState()
    {
        var info = _ctl.Info();
        bool on = info.State == VddState.Enabled;
        bool streaming = _ctl.Streaming;
        _toggle.Checked = on;
        _toggle.Text = on ? "Virtueel display uitzetten" : "Virtueel display aanzetten";
        _toggle.Enabled = !_busy && _serviceOk && info.State != VddState.NotFound;
        _resMenu.Enabled = on && !_busy && _serviceOk;

        string text = !_serviceOk ? "service niet bereikbaar" : streaming ? "Streaming" : info.Describe();
        _status.Text = "Status: " + text;
        _tray.Icon = info.State == VddState.NotFound || !_serviceOk ? _iconMissing
                   : streaming ? _iconStream
                   : on ? _iconOn : _iconOff;

        // Streams worden door de service afgehandeld; de tray meldt enkel de wijziging.
        if (streaming != _lastStreaming)
        {
            _lastStreaming = streaming;
            if (SettingsStore.Current.Notifications && _tray.Visible)
                _tray.ShowBalloonTip(2500, "MoonDisplay", streaming ? "Stream gestart: virtueel scherm actief" : "Stream beëindigd", ToolTipIcon.Info);
        }
        _tray.Text = ("MoonDisplay – " + text).Length > 63 ? "MoonDisplay" : "MoonDisplay – " + text;
        _form?.RefreshStatus();
    }

    void BuildResolutionMenu()
    {
        _resMenu.DropDownItems.Clear();
        var v = _ctl.Info().State == VddState.Enabled ? _ctl.FindVirtual() : null;
        var cur = v != null ? DisplayManager.GetCurrentMode(v.GdiName) : null;

        IEnumerable<VddResolution> list;
        try { list = VddConfig.Load(SettingsStore.Current.VddSettingsPath).Resolutions; }
        catch
        {
            list = new[] { new VddResolution(1280, 720, 60), new VddResolution(1920, 1080, 60),
                           new VddResolution(2560, 1440, 60), new VddResolution(3840, 2160, 60) };
        }
        foreach (var r in list.Distinct().OrderBy(r => r.Width * r.Height).ThenBy(r => r.Refresh))
        {
            var item = new ToolStripMenuItem($"{r.Width} × {r.Height} @ {r.Refresh} Hz")
            {
                Checked = cur != null && cur.Width == r.Width && cur.Height == r.Height && Math.Abs(cur.Refresh - r.Refresh) <= 1
            };
            var rr = r;
            item.Click += (_, _) => RunAction(() => _ctl.SetResolution(rr.Width, rr.Height, rr.Refresh));
            _resMenu.DropDownItems.Add(item);
        }
        if (_resMenu.DropDownItems.Count == 0)
            _resMenu.DropDownItems.Add(new ToolStripMenuItem("(geen resoluties)") { Enabled = false });
    }

    public void ShowSettings(string page)
    {
        if (_form == null || _form.IsDisposed)
        {
            Theme.Reload(); // volgt licht/donker als dat intussen gewijzigd is
            _form = new SettingsForm(_ctl, this);
            _form.FormClosed += (_, _) => _form = null;
        }
        _form.ShowPage(page);
        _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
    }

    static void OpenLog()
    {
        try
        {
            if (!File.Exists(Log.FilePath)) Log.Info("Logboek aangemaakt.");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "MoonDisplay"); }
    }


    protected override void ExitThreadCore()
    {
        _updateTimer.Stop();
        _poll.Stop();
        _form?.Close();
        // Alleen het icoon sluit; de service blijft draaien. Staat het scherm aan zonder stream, dan gaat het uit.
        try
        {
            if (SettingsStore.Current.DisableOnExit && !_ctl.Streaming && _ctl.Info().State == VddState.Enabled)
            {
                _tray.Text = "MoonDisplay – virtueel scherm uitzetten…";
                _tray.Icon = _iconOff;
                Task.Run(() => Controller.Call("off", 3000)).Wait(15000);
            }
        }
        catch (Exception ex) { Log.Warn("Uitzetten bij afsluiten: " + ex.Message); }
        Log.Info("Tray afgesloten.");
        _cts.Cancel();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}
