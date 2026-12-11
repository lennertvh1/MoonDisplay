using System.Diagnostics;
using Microsoft.Win32;

namespace MoonDisplay;

public sealed record InstallOptions(bool LinkSunshine, bool TrayAutostart);

/// <summary>Installeren, bijwerken en verwijderen. Vereist beheerdersrechten.</summary>
public static class Installer
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MoonDisplay";

    static string StartMenuLink => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "MoonDisplay.lnk");

    static (int code, string output) Run(string file, string args, int timeoutMs = 30000)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return (-1, "time-out"); }
        return (p.ExitCode, (stdout.Result + stderr.Result).Trim());
    }

    static (int code, string output) Sc(string args) => Run("sc.exe", args);

    public static bool ServiceExists => Sc($"query {Paths.ServiceName}").code == 0;

    public static bool AgentReachable(int timeoutMs = 500) => Ipc.Send("ping", timeoutMs)?.StartsWith("OK") == true;

    /// <summary>Stopt de service en alle andere MoonDisplay-processen (oude versies, tray's van alle gebruikers).</summary>
    static void StopEverything(Action<string> progress)
    {
        if (ServiceExists)
        {
            progress("Service stoppen…");
            Sc($"stop {Paths.ServiceName}");
        }
        var me = Environment.ProcessId;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 10000)
        {
            var others = Process.GetProcessesByName("MoonDisplay").Where(p => p.Id != me).ToList();
            if (others.Count == 0) return;
            if (sw.ElapsedMilliseconds > 4000)
                foreach (var p in others) { try { p.Kill(); } catch { } }
            Thread.Sleep(300);
        }
    }

    static void CopyWithRetry(string from, string to)
    {
        for (int i = 0; ; i++)
        {
            try { File.Copy(from, to, true); return; }
            catch (IOException) when (i < 20) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException) when (i < 20) { Thread.Sleep(500); }
        }
    }

    public static void Install(InstallOptions o, Action<string> progress)
    {
        Log.Role = "setup";
        Log.Info($"Installatie van versie {Paths.CurrentVersion} gestart vanaf {Paths.CurrentExe}.");

        StopEverything(progress);

        progress("Bestanden kopiëren…");
        Directory.CreateDirectory(Paths.InstallDir);
        if (!Paths.RunningInstalledCopy) CopyWithRetry(Paths.CurrentExe, Paths.InstalledExe);

        progress("Gegevensmap voorbereiden…");
        Paths.EnsureDataDir(setAcl: true);
        if (!File.Exists(SettingsStore.FilePath) && File.Exists(SettingsStore.LegacyFilePath))
        {
            File.Copy(SettingsStore.LegacyFilePath, SettingsStore.FilePath);
            Log.Info("Instellingen van de vorige versie overgenomen.");
        }
        SettingsStore.Reload();

        progress("Service registreren…");
        string bin = $"binPath= \"\\\"{Paths.InstalledExe}\\\" --service\"";
        var r = ServiceExists
            ? Sc($"config {Paths.ServiceName} {bin} start= auto")
            : Sc($"create {Paths.ServiceName} {bin} start= auto DisplayName= \"MoonDisplay\"");
        if (r.code != 0) throw new InvalidOperationException("Service registreren mislukt: " + r.output);
        Sc($"description {Paths.ServiceName} \"Beheert het virtuele scherm voor Sunshine/Moonlight, ook vóór het aanmelden.\"");
        Sc($"failure {Paths.ServiceName} reset= 86400 actions= restart/5000/restart/5000/restart/30000");

        Autostart.RemoveLegacyTask();

        progress("Service starten…");
        r = Sc($"start {Paths.ServiceName}");
        var sw = Stopwatch.StartNew();
        while (!AgentReachable() && sw.ElapsedMilliseconds < 20000) Thread.Sleep(500);
        if (!AgentReachable()) Log.Warn("Service gestart, maar de agent antwoordt (nog) niet. " + r.output);

        if (o.LinkSunshine)
        {
            var conf = SettingsStore.Current.SunshineConfigPath;
            var link = Sunshine.GetLink(conf);
            if (link is SunshineLink.NotLinked or SunshineLink.Outdated)
            {
                progress("Koppelen met Sunshine…");
                Sunshine.Install(conf);
                try { Sunshine.RestartService(SettingsStore.Current.SunshineServiceName); }
                catch (Exception ex) { Log.Warn(ex.Message); }
            }
        }

        progress("Snelkoppeling en autostart…");
        try { Autostart.Set(o.TrayAutostart); } catch (Exception ex) { Log.Warn("Autostart: " + ex.Message); }
        CreateShortcut();
        RegisterUninstall();

        Log.Info("Installatie voltooid.");
        progress("Klaar");
    }

    static void CreateShortcut()
    {
        try
        {
            string ps = $"$s = (New-Object -ComObject WScript.Shell).CreateShortcut('{StartMenuLink.Replace("'", "''")}'); " +
                        $"$s.TargetPath = '{Paths.InstalledExe.Replace("'", "''")}'; $s.Arguments = '--tray'; " +
                        $"$s.WorkingDirectory = '{Paths.InstallDir.Replace("'", "''")}'; $s.Description = 'MoonDisplay'; $s.Save()";
            var enc = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(ps));
            Run("powershell.exe", $"-NoProfile -NonInteractive -EncodedCommand {enc}");
        }
        catch (Exception ex) { Log.Warn("Snelkoppeling: " + ex.Message); }
    }

    static void RegisterUninstall()
    {
        using var k = Registry.LocalMachine.CreateSubKey(UninstallKey);
        k.SetValue("DisplayName", "MoonDisplay");
        k.SetValue("DisplayVersion", Paths.CurrentVersion.ToString(3));
        k.SetValue("Publisher", "MoonDisplay");
        k.SetValue("DisplayIcon", Paths.InstalledExe);
        k.SetValue("InstallLocation", Paths.InstallDir);
        k.SetValue("UninstallString", $"\"{Paths.InstalledExe}\" --uninstall");
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        k.SetValue("EstimatedSize", (int)(new FileInfo(Paths.InstalledExe).Length / 1024), RegistryValueKind.DWord);
    }

    public static void Uninstall(bool removeData, Action<string> progress)
    {
        Log.Role = "setup";
        Log.Info("Verwijderen gestart.");
        SettingsStore.Reload();
        var s = SettingsStore.Current;

        try
        {
            var info = VddDevice.Query(s.HardwareId);
            if (info.State == VddState.Enabled) { progress("Virtueel scherm uitzetten…"); VddDevice.SetEnabled(s.HardwareId, false); }
        }
        catch (Exception ex) { Log.Warn(ex.Message); }

        StopEverything(progress);
        progress("Service verwijderen…");
        Sc($"delete {Paths.ServiceName}");

        if (Sunshine.IsInstalled(s.SunshineConfigPath))
        {
            progress("Koppeling met Sunshine verwijderen…");
            try { Sunshine.Install(s.SunshineConfigPath, remove: true); Sunshine.RestartService(s.SunshineServiceName); }
            catch (Exception ex) { Log.Warn(ex.Message); }
        }

        progress("Opruimen…");
        try { Autostart.Set(false); } catch { }
        Autostart.RemoveLegacyTask();
        try { File.Delete(StartMenuLink); } catch { }
        try { Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false); } catch { }
        Log.Info("MoonDisplay verwijderd.");

        // De draaiende exe kan zichzelf niet wissen: laat cmd dat even later doen.
        string dirs = $"\"{Paths.InstallDir}\"" + (removeData ? $" \"{Paths.DataDir}\"" : "");
        Process.Start(new ProcessStartInfo("cmd.exe",
            $"/c ping -n 3 127.0.0.1 >nul & for %d in ({dirs}) do rmdir /s /q %d")
        { CreateNoWindow = true, UseShellExecute = false });
        progress("Klaar");
    }

    /// <summary>Start een programma zonder beheerdersrechten vanuit een verhoogd proces (via Verkenner).</summary>
    public static void StartUnelevated(string exe, string args = "")
    {
        if (string.IsNullOrEmpty(args))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = false });
        else
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
    }
}
