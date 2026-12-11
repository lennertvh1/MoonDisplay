using System.Text.Json;

namespace MoonDisplay;

/// <summary>
/// Acties op het virtuele scherm.
/// In de agent (SYSTEM, console-sessie) worden ze echt uitgevoerd; in de tray (gewone gebruiker)
/// worden wijzigingen via de named pipe naar de agent gestuurd. Uitlezen gebeurt altijd lokaal.
/// </summary>
public sealed class Controller
{
    readonly object _gate = new();
    public bool Remote { get; }

    public Controller(bool remote) { Remote = remote; }

    public event Action? StateChanged;

    static AppSettings S => SettingsStore.Current;

    public bool Streaming => StateStore.Streaming;

    public VddInfo Info() => VddDevice.Query(S.HardwareId);

    public DisplayTarget? FindVirtual()
    {
        if (!Remote) InputDesktop.Sync();
        return DisplayManager.FindVirtual(Info().InstanceId, S.MonitorMatch);
    }

    void Changed() { try { StateChanged?.Invoke(); } catch { } }

    /// <summary>Stuurt een commando naar de agent (tray-modus).</summary>
    public static string Call(string command, int timeoutMs = 3000)
    {
        string? reply = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (reply == null && sw.ElapsedMilliseconds < timeoutMs)
        {
            reply = Ipc.Send(command, 1000);
            if (reply == null) Thread.Sleep(300);
        }
        if (reply == null)
            throw new InvalidOperationException("De MoonDisplay-service reageert niet. Controleer of ze draait (Overzicht → Klaar voor gebruik).");
        if (reply.StartsWith("ERR")) throw new InvalidOperationException(reply[3..].Trim());
        return reply.Length > 2 ? reply[2..].Trim() : "";
    }

    void Do(string remoteCommand, Action local)
    {
        if (Remote) { Call(remoteCommand, 8000); Changed(); return; }
        lock (_gate)
        {
            InputDesktop.Sync();
            local();
        }
        Changed();
    }

    DisplayTarget WaitForVirtual(int timeoutMs = 15000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            var t = FindVirtual();
            if (t != null && !string.IsNullOrEmpty(t.GdiName)) return t;
            Thread.Sleep(400);
        }
        throw new TimeoutException(
            "Virtueel scherm verscheen niet. Controleer de driver, of vul 'Monitor-herkenning' in bij Geavanceerd.");
    }

    // ---------------- publieke acties ----------------

    public void Enable() => Do("on", () =>
    {
        if (Info().State != VddState.Enabled) VddDevice.SetEnabled(S.HardwareId, true);
        WaitForVirtual();
    });

    public void Disable() => Do("off", () =>
    {
        if (Info().State == VddState.Enabled) VddDevice.SetEnabled(S.HardwareId, false);
    });

    public void Toggle()
    {
        if (Info().State == VddState.Enabled) Disable(); else Enable();
    }

    public void RestartDriver() => Do("restart", RestartCore);

    void RestartCore()
    {
        if (Info().State == VddState.Enabled)
        {
            VddDevice.SetEnabled(S.HardwareId, false);
            Thread.Sleep(1200);
        }
        VddDevice.SetEnabled(S.HardwareId, true);
        WaitForVirtual();
    }

    public void SetResolution(int w, int h, int hz) => Do($"res {w} {h} {hz}", () => ApplyResolution(w, h, hz));

    public void SaveVddConfig(VddConfigData data) =>
        Do("vdd-save " + JsonSerializer.Serialize(data), () => SaveVddCore(data));

    public void SunshineLink(bool remove) => Do(remove ? "sunshine-unlink" : "sunshine-link",
        () => Sunshine.Install(S.SunshineConfigPath, remove));

    public void SunshineRestart() => Do("sunshine-restart", () => Sunshine.RestartService(S.SunshineServiceName));

    // ---------------- uitvoering (agent) ----------------

    void SaveVddCore(VddConfigData d)
    {
        var cfg = VddConfig.Load(S.VddSettingsPath);
        cfg.MonitorCount = d.MonitorCount;
        cfg.Gpu = d.Gpu;
        cfg.Resolutions = d.Resolutions.ToList();
        cfg.RefreshRates = d.RefreshRates.ToList();
        cfg.Sdr10Bit = d.Sdr10Bit;
        cfg.HdrPlus = d.HdrPlus;
        cfg.Save();
        if (Info().State == VddState.Enabled) RestartCore();
    }

    /// <summary>Zet resolutie op het virtuele scherm; voegt ze zo nodig toe aan de driverconfig.</summary>
    DisplayTarget ApplyResolution(int w, int h, int hz)
    {
        var t = WaitForVirtual();
        if (!DisplayManager.HasMode(t.GdiName, w, h, hz))
        {
            if (!S.AutoAddResolutions)
            {
                Log.Warn($"{w}×{h}@{hz} niet beschikbaar en automatisch toevoegen staat uit.");
            }
            else
            {
                var cfg = VddConfig.Load(S.VddSettingsPath);
                if (cfg.Ensure(w, h, hz))
                {
                    cfg.Save();
                    Log.Info($"{w}×{h}@{hz} toegevoegd aan driver, driver herstarten…");
                    VddDevice.SetEnabled(S.HardwareId, false);
                    Thread.Sleep(1200);
                    VddDevice.SetEnabled(S.HardwareId, true);
                    t = WaitForVirtual();
                    Thread.Sleep(800);
                }
            }
        }

        int r = DisplayManager.SetMode(t.GdiName, w, h, hz);
        if (r != 0 && hz > 0)
        {
            Log.Warn($"{w}×{h}@{hz} mislukt (code {r}), opnieuw zonder vaste refreshrate.");
            r = DisplayManager.SetMode(t.GdiName, w, h, 0);
        }
        if (r == 0) Log.Info($"Resolutie virtueel scherm: {w}×{h} @ {hz} Hz.");
        else Log.Error($"Resolutie {w}×{h} instellen mislukt (code {r}).");
        return t;
    }

    /// <summary>Aantal actieve fysieke schermen (monitoren, tv, …), dus niet het virtuele.</summary>
    int CountPhysical(string instanceId) => DisplayManager.CountPhysical(instanceId, S.MonitorMatch).active;

    int _physicalSeen;

    /// <summary>
    /// Bewaking (elke paar seconden in de agent, niet tijdens een stream):
    /// • geen enkel scherm aangesloten → virtueel scherm aan, anders weigert Sunshine elke verbinding;
    /// • monitor aangesloten maar Windows gebruikt hem niet (omdat het virtuele scherm het enige actieve is) → monitoren activeren;
    /// • monitor weer actief en het virtuele scherm was automatisch aangezet → virtueel scherm uit.
    /// </summary>
    public void WatchdogTick()
    {
        SettingsStore.Reload();
        if (!S.KeepDisplayAvailable || Streaming) { _physicalSeen = 0; return; }
        if (!Monitor.TryEnter(_gate)) return; // er loopt al een actie
        try
        {
            InputDesktop.Sync();
            var info = Info();
            if (info.State == VddState.NotFound) return;
            var (active, connected) = DisplayManager.CountPhysical(info.InstanceId, S.MonitorMatch);
            bool vddOn = info.State == VddState.Enabled;

            if (connected == 0)
            {
                _physicalSeen = 0;
                if (!vddOn)
                {
                    VddDevice.SetEnabled(S.HardwareId, true);
                    StateStore.AutoEnabled = true;
                    Log.Info("Geen monitor aangesloten: virtueel scherm aangezet, zodat Moonlight kan verbinden.");
                    try
                    {
                        var t = WaitForVirtual(10000);
                        DisplayManager.SetMode(t.GdiName, S.DefaultWidth, S.DefaultHeight, S.DefaultRefresh);
                    }
                    catch (Exception ex) { Log.Warn("Standaardresolutie zetten: " + ex.Message); }
                }
                return;
            }

            if (active == 0)
            {
                // Monitor(en) aangesloten, maar niet in gebruik. Even wachten: bij het aansluiten duurt het soms een paar seconden.
                if (++_physicalSeen < 2) return;
                Log.Info($"{connected} monitor(en) aangesloten maar niet actief: overschakelen naar de monitoren.");
                if (vddOn && (StateStore.AutoEnabled || S.DisableAfterStream))
                {
                    VddDevice.SetEnabled(S.HardwareId, false);
                    StateStore.AutoEnabled = false;
                    Thread.Sleep(1500);
                }
                if (CountPhysical(info.InstanceId) == 0) DisplayManager.ActivateConnectedDisplays(info.InstanceId, S.MonitorMatch);
                _physicalSeen = 0;
                return;
            }

            // Er is een actieve monitor.
            if (vddOn && StateStore.AutoEnabled)
            {
                if (++_physicalSeen >= 3)
                {
                    VddDevice.SetEnabled(S.HardwareId, false);
                    StateStore.AutoEnabled = false;
                    _physicalSeen = 0;
                    Log.Info("Er is weer een monitor actief: virtueel scherm uitgezet.");
                }
            }
            else _physicalSeen = 0;

            if (!vddOn && StateStore.AutoEnabled) StateStore.AutoEnabled = false;
        }
        catch (Exception ex) { Log.Warn("Bewaking: " + ex.Message); }
        finally { Monitor.Exit(_gate); }
    }

    void StreamStart(int? w, int? h, int? fps, bool? hdr)
    {
        lock (_gate)
        {
            InputDesktop.Sync();
            Log.Info($"Stream gestart (client: {w?.ToString() ?? "?"}×{h?.ToString() ?? "?"} @ {fps?.ToString() ?? "?"} fps, HDR {hdr?.ToString() ?? "?"}).");

            if (!Streaming)
            {
                StateStore.WasOnBeforeStream = Info().State == VddState.Enabled;
                if (S.RestoreLayout)
                {
                    try { DisplayManager.SaveLayout(); }
                    catch (Exception ex) { Log.Warn("Schermindeling bewaren mislukt: " + ex.Message); }
                }
            }
            StateStore.Streaming = true;

            if (Info().State != VddState.Enabled) VddDevice.SetEnabled(S.HardwareId, true);
            var t = WaitForVirtual();

            int rw = S.DefaultWidth, rh = S.DefaultHeight, rhz = S.DefaultRefresh;
            if (S.FollowClientResolution && w > 0 && h > 0)
            {
                rw = w.Value; rh = h.Value;
                if (fps > 0) rhz = fps.Value;
            }
            t = ApplyResolution(rw, rh, rhz);

            if (S.FollowClientHdr && hdr.HasValue)
                DisplayManager.SetHdr(t, hdr.Value);

            if (S.MakePrimary || S.DisableOtherDisplays)
            {
                Thread.Sleep(500);
                DisplayManager.MakePrimary(t.GdiName, S.DisableOtherDisplays);
            }
        }
        Changed();
    }

    void StreamEnd()
    {
        lock (_gate)
        {
            InputDesktop.Sync();
            Log.Info("Stream beëindigd.");
            var info = Info();
            // Aan laten als het al aan stond vóór de stream, of als het het enige scherm zou zijn (anders kan Moonlight niet opnieuw verbinden).
            var phys = DisplayManager.CountPhysical(info.InstanceId, S.MonitorMatch);
            // Aan laten als het al aan stond vóór de stream (en niet automatisch), of als er geen monitor aangesloten is.
            bool keep = (StateStore.WasOnBeforeStream && !StateStore.AutoEnabled) || (S.KeepDisplayAvailable && phys.connected == 0);
            if (S.DisableAfterStream && !keep && info.State == VddState.Enabled)
            {
                VddDevice.SetEnabled(S.HardwareId, false);
                Thread.Sleep(1500);
            }
            else if (keep) Log.Info("Virtueel scherm blijft aan (stond al aan, of er is geen ander scherm).");
            if (S.RestoreLayout) DisplayManager.RestoreLayout();
            StateStore.Streaming = false;
        }
        Changed();
    }

    /// <summary>Bij het opstarten van de pc (eerste agent na de boot): instelling 'Wanneer de pc start' toepassen.</summary>
    public void BootAction()
    {
        if (Streaming) return;
        try
        {
            var info = Info();
            if (info.State == VddState.NotFound) { Log.Warn("Virtual Display Driver niet gevonden."); return; }
            lock (_gate)
            {
                if (S.OnStartup == StartupAction.Disable && info.State == VddState.Enabled)
                    VddDevice.SetEnabled(S.HardwareId, false);
                if (S.OnStartup == StartupAction.Enable && info.State != VddState.Enabled)
                {
                    InputDesktop.Sync();
                    VddDevice.SetEnabled(S.HardwareId, true);
                }
            }
        }
        catch (Exception ex) { Log.Error("Opstartactie: " + ex.Message); }
    }

    /// <summary>Opruimen bij afsluiten van Windows.</summary>
    void ShutdownCore()
    {
        if (!Monitor.TryEnter(_gate, 5000)) Log.Warn("Afsluiten: een andere actie liep nog, toch doorgaan.");
        try
        {
            InputDesktop.Sync();
            if (Info().State == VddState.Enabled)
            {
                VddDevice.SetEnabled(S.HardwareId, false);
                Thread.Sleep(800);
            }
            if (DisplayManager.HasSavedLayout) DisplayManager.RestoreLayout();
            StateStore.Streaming = false;
            Log.Info("Afsluiten: virtueel scherm uitgezet.");
        }
        catch (Exception ex) { Log.Error("Afsluiten: uitzetten mislukt: " + ex.Message); }
        finally { if (Monitor.IsEntered(_gate)) Monitor.Exit(_gate); }
    }

    /// <summary>Verwerkt een tekstcommando (van CLI of tray, via de named pipe). Alleen in de agent.</summary>
    public string Handle(string line)
    {
        SettingsStore.Reload();
        var trimmed = line.Trim();
        int sp = trimmed.IndexOf(' ');
        string cmd = (sp < 0 ? trimmed : trimmed[..sp]).ToLowerInvariant();
        string rest = sp < 0 ? "" : trimmed[(sp + 1)..];
        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        static int? N(string[] p, int i) => p.Length > i && int.TryParse(p[i], out var v) && v > 0 ? v : null;
        try
        {
            switch (cmd)
            {
                case "ping": return "OK " + Paths.CurrentVersion;
                case "on": Enable(); return "OK aan";
                case "off": Disable(); return "OK uit";
                case "toggle": Toggle(); return "OK " + Info().Describe();
                case "restart": RestartDriver(); return "OK herstart";
                case "res":
                    SetResolution(N(parts, 1) ?? S.DefaultWidth, N(parts, 2) ?? S.DefaultHeight, N(parts, 3) ?? S.DefaultRefresh);
                    return "OK";
                case "start":
                    bool? hdr = parts.Length > 4 && bool.TryParse(parts[4], out var b) ? b : null;
                    StreamStart(N(parts, 1), N(parts, 2), N(parts, 3), hdr);
                    return "OK";
                case "end": StreamEnd(); return "OK";
                case "shutdown": ShutdownCore(); return "OK";
                case "vdd-save":
                    var data = JsonSerializer.Deserialize<VddConfigData>(rest) ?? throw new InvalidDataException("Ongeldige configuratie");
                    SaveVddConfig(data);
                    return "OK";
                case "sunshine-link": SunshineLink(false); return "OK";
                case "sunshine-unlink": SunshineLink(true); return "OK";
                case "sunshine-restart": SunshineRestart(); return "OK";
                case "status":
                    var v = FindVirtual();
                    var mode = v != null ? DisplayManager.GetCurrentMode(v.GdiName) : null;
                    return $"OK {Info().Describe()}" + (v != null ? $" | {v.GdiName} {mode}" : "") + (Streaming ? " | streaming" : "");
                default: return "ERR onbekend commando: " + cmd;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"'{(cmd == "vdd-save" ? cmd : trimmed)}' mislukt: {ex.Message}");
            return "ERR " + ex.Message;
        }
    }
}

/// <summary>Driverinstellingen zoals de tray ze naar de agent stuurt.</summary>
public sealed class VddConfigData
{
    public int MonitorCount { get; set; } = 1;
    public string Gpu { get; set; } = "default";
    public List<VddResolution> Resolutions { get; set; } = new();
    public List<int> RefreshRates { get; set; } = new();
    public bool Sdr10Bit { get; set; }
    public bool HdrPlus { get; set; }
}
