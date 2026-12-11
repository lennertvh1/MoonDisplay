using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MoonDisplay;

public enum SunshineLink { NoConfig, NotLinked, Linked, Outdated }

public static class Sunshine
{
    public static string Exe => Paths.ExeForIntegrations;
    public static string DoCmd => $"\"{Exe}\" --stream-start";
    public static string UndoCmd => $"\"{Exe}\" --stream-end";

    static int FindLine(List<string> lines) =>
        lines.FindIndex(l => l.TrimStart().StartsWith("global_prep_cmd", StringComparison.OrdinalIgnoreCase) && l.Contains('='));

    static JsonArray ReadArray(List<string> lines, int idx)
    {
        if (idx < 0) return new JsonArray();
        var val = lines[idx][(lines[idx].IndexOf('=') + 1)..].Trim();
        try { return JsonNode.Parse(val) as JsonArray ?? new JsonArray(); }
        catch { throw new InvalidDataException("Bestaande global_prep_cmd in sunshine.conf kon niet gelezen worden."); }
    }

    static string Str(JsonNode? n, string key) { try { return n?[key]?.GetValue<string>() ?? ""; } catch { return ""; } }

    static bool IsOurs(JsonNode? n) => Str(n, "do").Contains("MoonDisplay", StringComparison.OrdinalIgnoreCase);

    static bool Elevated(JsonNode? n)
    {
        try
        {
            var e = n?["elevated"];
            if (e == null) return false;
            return e.GetValueKind() == JsonValueKind.True ||
                   (e.GetValueKind() == JsonValueKind.String && e.GetValue<string>().Equals("true", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    public static SunshineLink GetLink(string confPath)
    {
        try
        {
            if (!File.Exists(confPath)) return SunshineLink.NoConfig;
            var lines = File.ReadAllLines(confPath).ToList();
            var ours = ReadArray(lines, FindLine(lines)).FirstOrDefault(IsOurs);
            if (ours == null) return SunshineLink.NotLinked;
            // Moet als SYSTEM draaien (werkt dan ook op het aanmeldscherm) en naar de geïnstalleerde exe wijzen.
            bool current = Elevated(ours) && Str(ours, "do") == DoCmd && Str(ours, "undo") == UndoCmd;
            return current ? SunshineLink.Linked : SunshineLink.Outdated;
        }
        catch { return SunshineLink.NotLinked; }
    }

    public static bool IsInstalled(string confPath) => GetLink(confPath) is SunshineLink.Linked or SunshineLink.Outdated;

    public static void Install(string confPath, bool remove = false)
    {
        if (!File.Exists(confPath)) throw new FileNotFoundException("sunshine.conf niet gevonden: " + confPath);
        var lines = File.ReadAllLines(confPath).ToList();
        int idx = FindLine(lines);
        var arr = ReadArray(lines, idx);

        foreach (var n in arr.Where(IsOurs).ToList()) arr.Remove(n);
        if (!remove)
            arr.Add(new JsonObject { ["do"] = DoCmd, ["undo"] = UndoCmd, ["elevated"] = true });

        var json = arr.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var line = "global_prep_cmd = " + json;

        File.Copy(confPath, confPath + ".moondisplay.bak", true);
        if (idx >= 0)
        {
            if (arr.Count == 0) lines.RemoveAt(idx); else lines[idx] = line;
        }
        else if (arr.Count > 0) lines.Add(line);
        File.WriteAllLines(confPath, lines, new UTF8Encoding(false));
        Log.Info(remove ? "MoonDisplay verwijderd uit Sunshine global_prep_cmd." : $"MoonDisplay gekoppeld aan Sunshine ({Exe}).");
    }

    public static void RestartService(string serviceName)
    {
        var psi = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -Command \"Restart-Service -Name '{serviceName}' -Force\"")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true
        };
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit(30000);
        if (p.ExitCode != 0) throw new InvalidOperationException("Sunshine herstarten mislukt: " + err.Trim());
        Log.Info("Sunshine-service herstart.");
    }
}

/// <summary>Tray-icoon tonen bij aanmelden (per gebruiker, via de Run-sleutel; de tray heeft geen beheerdersrechten nodig).</summary>
public static class Autostart
{
    const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "MoonDisplay";
    public const string Arg = "--autostart";

    public static bool IsEnabled()
    {
        try { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath); return k?.GetValue(Name) != null; }
        catch { return false; }
    }

    public static void Set(bool enable)
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (enable) k.SetValue(Name, $"\"{Paths.ExeForIntegrations}\" {Arg}");
        else k.DeleteValue(Name, false);
        Log.Info(enable ? "Tray-icoon start bij aanmelden." : "Tray-icoon start niet meer bij aanmelden.");
    }

    /// <summary>Taakplanner-taak van oudere versies opruimen.</summary>
    public static void RemoveLegacyTask()
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", "/Delete /TN \"MoonDisplay\" /F")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi)!;
            p.WaitForExit(10000);
            if (p.ExitCode == 0) Log.Info("Oude Taakplanner-taak verwijderd.");
        }
        catch { }
    }
}
