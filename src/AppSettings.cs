using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoonDisplay;

public enum StartupAction { Disable, Enable, Keep }

public sealed class AppSettings
{
    // Algemeen
    public StartupAction OnStartup { get; set; } = StartupAction.Disable;
    public bool Notifications { get; set; } = true;
    public bool DisableOnExit { get; set; } = true;
    /// <summary>Virtueel scherm aanzetten als er geen ander scherm actief is (anders weigert Sunshine elke verbinding).</summary>
    public bool KeepDisplayAvailable { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;

    // Sunshine-gedrag
    public bool FollowClientResolution { get; set; } = true;
    public bool FollowClientHdr { get; set; } = true;
    public bool MakePrimary { get; set; } = true;
    public bool DisableOtherDisplays { get; set; } = false;
    public bool DisableAfterStream { get; set; } = true;
    public bool RestoreLayout { get; set; } = true;
    public bool AutoAddResolutions { get; set; } = true;

    public int DefaultWidth { get; set; } = 1920;
    public int DefaultHeight { get; set; } = 1080;
    public int DefaultRefresh { get; set; } = 60;

    // Paden / herkenning
    public string HardwareId { get; set; } = @"Root\MttVDD";
    public string VddSettingsPath { get; set; } = @"C:\VirtualDisplayDriver\vdd_settings.xml";
    public string SunshineConfigPath { get; set; } = @"C:\Program Files\Sunshine\config\sunshine.conf";
    public string SunshineServiceName { get; set; } = "SunshineService";
    /// <summary>Optioneel: tekst die in de monitornaam/-pad van het virtuele scherm voorkomt.</summary>
    public string MonitorMatch { get; set; } = "";

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}

public static class SettingsStore
{
    static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string FilePath => Path.Combine(Paths.DataDir, "settings.json");

    /// <summary>Oude locatie (versies vóór de service): per gebruiker in AppData.</summary>
    public static string LegacyFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonDisplay", "settings.json");

    public static AppSettings Current { get; private set; } = Load();

    /// <summary>Opnieuw inlezen (de agent doet dit voor elk commando; de tray kan intussen iets gewijzigd hebben).</summary>
    public static void Reload() => Current = Load();

    static AppSettings Load()
    {
        try
        {
            var path = File.Exists(FilePath) ? FilePath : File.Exists(LegacyFilePath) ? LegacyFilePath : null;
            if (path != null)
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Opts) ?? new();
        }
        catch (Exception ex) { Log.Warn("Instellingen konden niet geladen worden: " + ex.Message); }
        return new AppSettings();
    }

    public static void Save(AppSettings s)
    {
        Paths.EnsureDataDir();
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Opts));
        File.Move(tmp, FilePath, true);
        Current = s;
    }
}
