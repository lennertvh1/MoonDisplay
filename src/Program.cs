using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace MoonDisplay;

/// <summary>
/// Eén exe, meerdere rollen:
///   --service            Windows-service (sessie 0), start de agent
///   --agent [--boot]     SYSTEM in de console-sessie: voert alles uit, ook op het aanmeldscherm
///   (geen argument)      tray-app voor de gebruiker, of het installatievenster als MoonDisplay niet geïnstalleerd is
///   --setup / --uninstall
///   --stream-start, --on, … commando's voor Sunshine en scripts
/// </summary>
internal static class Program
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string msg);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilter(uint msg, uint flag);

    public static bool IsElevated =>
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// <summary>True als de tray door de Run-sleutel bij het aanmelden gestart is.</summary>
    public static bool StartedByAutostart { get; private set; }

    public const string TrayShowEvent = @"Local\MoonDisplay.Tray.Show";

    [STAThread]
    static int Main(string[] args)
    {
        var cmd = args.FirstOrDefault()?.ToLowerInvariant() ?? "--tray";
        switch (cmd)
        {
            case "--service": return ServiceHost.Run();
            case "--agent": return RunAgent(args.Contains("--boot"));
            case "--setup": return RunSetup(args);
            case "--uninstall": return RunUninstall();
            case "--tray":
            case Autostart.Arg:
                StartedByAutostart = cmd == Autostart.Arg;
                return RunTray(args);
            default: return RunCli(cmd, args.Skip(1).ToArray());
        }
    }

    // ------------------------------------------------------------------ agent

    static int RunAgent(bool boot)
    {
        Log.Role = "agent";
        using var mutex = new Mutex(true, @"Global\MoonDisplay.Agent", out bool first);
        if (!first) { Log.Warn("Er draait al een agent."); return 0; }
        Log.Info($"Agent gestart (sessie {Process.GetCurrentProcess().SessionId}, {WindowsIdentity.GetCurrent().Name}{(boot ? ", na opstarten pc" : "")}).");

        var ctl = new Controller(remote: false);
        if (boot) ctl.BootAction();

        // Zorgt dat er altijd een scherm is, anders weigert Sunshine verbindingen (ook op het aanmeldscherm).
        new Thread(() =>
        {
            Thread.Sleep(3000);
            while (true)
            {
                ctl.WatchdogTick();
                Thread.Sleep(3000);
            }
        }) { IsBackground = true, Name = "watchdog" }.Start();

        var quit = new ManualResetEventSlim();
        using var cts = new CancellationTokenSource();
        Ipc.StartServer(line =>
        {
            if (line.Trim().Equals("quit", StringComparison.OrdinalIgnoreCase)) { quit.Set(); return "OK"; }
            return ctl.Handle(line);
        }, cts.Token);
        quit.Wait();
        cts.Cancel();
        Log.Info("Agent gestopt.");
        return 0;
    }

    // ------------------------------------------------------------------ setup

    static bool Elevate(string args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Paths.CurrentExe, args) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (Win32Exception) { return false; }
    }

    static int RunSetup(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var form = new SetupForm(autoGo: args.Contains("--go") && IsElevated);
        form.ApplyFlags(args);
        Application.Run(form);
        return 0;
    }

    static int RunUninstall()
    {
        if (!IsElevated) return Elevate("--uninstall") ? 0 : 1;
        ApplicationConfiguration.Initialize();
        return SetupForm.RunUninstall();
    }

    // ------------------------------------------------------------------ tray

    static int RunTray(string[] args)
    {
        // Niet (of een andere kopie) geïnstalleerd → installatievenster.
        if (!Paths.IsInstalled || !Paths.RunningInstalledCopy)
        {
            if (StartedByAutostart && Paths.IsInstalled)
            {
                // Run-sleutel wijst nog naar een oude plek: gewoon de geïnstalleerde starten.
                Process.Start(new ProcessStartInfo(Paths.InstalledExe, "--autostart") { UseShellExecute = true });
                return 0;
            }
            return RunSetup(Array.Empty<string>());
        }

        Log.Role = "tray";
        using var mutex = new Mutex(true, @"Local\MoonDisplay.Tray", out bool first);
        if (!first)
        {
            // Bestaande tray in deze sessie: venster naar voren halen.
            try { using var ev = EventWaitHandle.OpenExisting(TrayShowEvent); ev.Set(); } catch { }
            return 0;
        }

        // Verkenner stuurt "TaskbarCreated" als de taakbalk (opnieuw) start; laat dat bericht altijd toe.
        try { ChangeWindowMessageFilter(RegisterWindowMessage("TaskbarCreated"), 1 /* MSGFLT_ADD */); } catch { }

        Log.Info($"Tray gestart ({Environment.UserName}{(StartedByAutostart ? ", bij aanmelden" : "")}).");
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayContext());
        return 0;
    }

    // ------------------------------------------------------------------ cli

    /// <summary>Commandoregel (o.a. voor Sunshine). Stuurt door naar de agent van de service.</summary>
    static int RunCli(string cmd, string[] rest)
    {
        AttachConsole(-1);
        Log.Role = "cli";
        string? line = cmd switch
        {
            "--on" => "on",
            "--off" => "off",
            "--toggle" => "toggle",
            "--restart" => "restart",
            "--status" => "status",
            "--stream-end" => "end",
            "--stream-start" => StartFromEnv(rest),
            "--res" => ParseRes(rest.FirstOrDefault()),
            _ => null
        };
        if (line == null)
        {
            Console.WriteLine("""
                MoonDisplay – virtueel display voor Sunshine/Moonlight

                  MoonDisplay.exe                 tray-app (of installatie als nog niet geïnstalleerd)
                  --on | --off | --toggle         virtueel display aan/uit
                  --restart                       driver herstarten
                  --res 2560x1440@120             resolutie instellen
                  --stream-start [BxH@FPS] [hdr]  stream gestart (leest SUNSHINE_CLIENT_* variabelen)
                  --stream-end                    stream gestopt
                  --status                        status tonen
                  --setup | --uninstall           installeren / verwijderen
                """);
            return 2;
        }

        // De agent kan even herstarten (bv. bij aanmelden); wacht tot 20 s.
        string? reply = null;
        var sw = Stopwatch.StartNew();
        while (reply == null && sw.ElapsedMilliseconds < 20000)
        {
            reply = Ipc.Send(line, 1000);
            if (reply == null) Thread.Sleep(500);
        }
        reply ??= "ERR De MoonDisplay-service draait niet. Installeer MoonDisplay of start de service.";
        Console.WriteLine(reply);
        if (reply.StartsWith("ERR")) Log.Error($"'{cmd}': {reply}");
        return reply.StartsWith("OK") ? 0 : 1;
    }

    static string StartFromEnv(string[] rest)
    {
        string? w = Environment.GetEnvironmentVariable("SUNSHINE_CLIENT_WIDTH");
        string? h = Environment.GetEnvironmentVariable("SUNSHINE_CLIENT_HEIGHT");
        string? f = Environment.GetEnvironmentVariable("SUNSHINE_CLIENT_FPS");
        string? hdr = Environment.GetEnvironmentVariable("SUNSHINE_CLIENT_HDR");

        // Handmatige override: --stream-start 2560x1440@120 true
        if (rest.Length > 0 && TrySplitRes(rest[0], out var rw, out var rh, out var rf))
        {
            w = rw.ToString(); h = rh.ToString(); f = rf > 0 ? rf.ToString() : f;
            if (rest.Length > 1) hdr = rest[1];
        }

        static string N(string? s) =>
            double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d > 0
                ? ((int)Math.Round(d)).ToString() : "-";
        string H = bool.TryParse(hdr, out var b) ? b.ToString().ToLowerInvariant()
                 : hdr == "1" ? "true" : hdr == "0" ? "false" : "-";
        return $"start {N(w)} {N(h)} {N(f)} {H}";
    }

    static string? ParseRes(string? s) =>
        TrySplitRes(s, out var w, out var h, out var f) ? $"res {w} {h} {(f > 0 ? f : SettingsStore.Current.DefaultRefresh)}" : null;

    static bool TrySplitRes(string? s, out int w, out int h, out int hz)
    {
        w = h = hz = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var at = s.Split('@');
        var wh = at[0].ToLowerInvariant().Split('x', '×');
        if (wh.Length != 2 || !int.TryParse(wh[0], out w) || !int.TryParse(wh[1], out h)) return false;
        if (at.Length > 1) int.TryParse(at[1], out hz);
        return w > 0 && h > 0;
    }
}
