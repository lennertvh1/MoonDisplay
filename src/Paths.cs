using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace MoonDisplay;

/// <summary>Vaste locaties. Gegevens staan in ProgramData zodat service, agent en tray dezelfde bestanden delen.</summary>
public static class Paths
{
    public const string ServiceName = "MoonDisplay";

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MoonDisplay");

    public static string InstallDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MoonDisplay");

    public static string InstalledExe => Path.Combine(InstallDir, "MoonDisplay.exe");

    public static string CurrentExe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MoonDisplay.exe");

    public static bool IsInstalled => File.Exists(InstalledExe);

    public static bool RunningInstalledCopy =>
        string.Equals(Path.GetFullPath(CurrentExe), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>Het pad dat Sunshine e.d. moeten gebruiken: de geïnstalleerde exe als die bestaat.</summary>
    public static string ExeForIntegrations => IsInstalled ? InstalledExe : CurrentExe;

    public static Version CurrentVersion => typeof(Paths).Assembly.GetName().Version ?? new Version(0, 0);

    public static Version? InstalledVersion
    {
        get
        {
            try
            {
                if (!IsInstalled) return null;
                var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(InstalledExe);
                return Version.TryParse(v.FileVersion, out var ver) ? ver : null;
            }
            catch { return null; }
        }
    }

    /// <summary>Maakt de gegevensmap aan, schrijfbaar voor alle gebruikers (de tray draait zonder beheerdersrechten).</summary>
    public static void EnsureDataDir(bool setAcl = false)
    {
        if (!Directory.Exists(DataDir)) Directory.CreateDirectory(DataDir);
        if (!setAcl) return;
        try
        {
            var di = new DirectoryInfo(DataDir);
            var sec = di.GetAccessControl();
            sec.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            di.SetAccessControl(sec);
        }
        catch (Exception ex) { Log.Warn("Rechten op gegevensmap zetten mislukt: " + ex.Message); }
    }
}

/// <summary>Gedeelde toestand (stream bezig, …), zodat tray en agent hetzelfde zien, ook na een herstart van de agent.</summary>
public static class StateStore
{
    sealed class State
    {
        public bool Streaming { get; set; }
        public bool WasOnBeforeStream { get; set; }
        public bool AutoEnabled { get; set; }
        public DateTime BootUtc { get; set; }
        public DateTime ChangedUtc { get; set; }
    }

    static readonly object Gate = new();
    static string FilePath => Path.Combine(Paths.DataDir, "state.json");
    static DateTime BootUtc => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

    static State Read()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath));
                // Na een herstart van de pc is de oude toestand ongeldig.
                if (s != null && Math.Abs((s.BootUtc - BootUtc).TotalMinutes) < 2) return s;
            }
        }
        catch { }
        return new State();
    }

    static void Update(Action<State> change)
    {
        lock (Gate)
        {
            try
            {
                var s = Read();
                change(s);
                s.BootUtc = BootUtc;
                s.ChangedUtc = DateTime.UtcNow;
                Paths.EnsureDataDir();
                File.WriteAllText(FilePath, JsonSerializer.Serialize(s));
            }
            catch (Exception ex) { Log.Warn("Toestand bewaren mislukt: " + ex.Message); }
        }
    }

    public static bool Streaming { get => Read().Streaming; set => Update(s => s.Streaming = value); }

    /// <summary>Stond het virtuele scherm al aan vóór de stream? Dan blijft het na de stream aan.</summary>
    public static bool WasOnBeforeStream { get => Read().WasOnBeforeStream; set => Update(s => s.WasOnBeforeStream = value); }

    /// <summary>Door de bewaking aangezet (geen ander scherm actief); mag weer uit als er een scherm terugkomt.</summary>
    public static bool AutoEnabled { get => Read().AutoEnabled; set => Update(s => s.AutoEnabled = value); }
}
