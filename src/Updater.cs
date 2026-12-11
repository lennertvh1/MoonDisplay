using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace MoonDisplay;

public sealed record UpdateInfo(Version Version, string Tag, string AssetName, string DownloadUrl, string? Sha256Url, string Notes, string PageUrl);

/// <summary>Updates via GitHub Releases: controleren, downloaden, checksum nakijken en de installer in bijwerk-modus starten.</summary>
public static class Updater
{
    public const string Repo = "lennertvh1/MoonDisplay";
    public static string ReleasesPage => $"https://github.com/{Repo}/releases";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MoonDisplay", Norm(Paths.CurrentVersion).ToString()));
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return c;
    }

    /// <summary>Versies vergelijkbaar maken (2.1.1 en 2.1.1.0 zijn dezelfde).</summary>
    public static Version Norm(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

    /// <summary>Standalone-build (met ingebouwde .NET) herkennen aan de grootte; dan ook de standalone-update nemen.</summary>
    static bool IsStandalone
    {
        get { try { return new FileInfo(Paths.ExeForIntegrations).Length > 30_000_000; } catch { return false; } }
    }

    /// <summary>Laatste release ophalen. Geeft null als er geen nieuwere versie is.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var resp = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // nog geen release
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var r = doc.RootElement;

        string tag = r.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var ver)) return null;
        ver = Norm(ver);
        if (ver <= Norm(Paths.CurrentVersion)) return null;

        string wanted = IsStandalone ? "MoonDisplay-standalone.exe" : "MoonDisplay.exe";
        string? url = null, sha = null;
        foreach (var a in r.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            var dl = a.GetProperty("browser_download_url").GetString();
            if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) url = dl;
            if (name.Equals(wanted + ".sha256", StringComparison.OrdinalIgnoreCase)) sha = dl;
        }
        if (url == null) { Log.Warn($"Release {tag} heeft geen {wanted}."); return null; }

        return new UpdateInfo(ver, tag, wanted, url, sha,
            r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
            r.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage);
    }

    /// <summary>Downloadt de update naar een tijdelijke map en controleert de SHA-256. Geeft het pad terug.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo u, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var dir = Path.Combine(Path.GetTempPath(), "MoonDisplay-update");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"MoonDisplay-{u.Version}.exe");

        using (var resp = await Http.GetAsync(u.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? -1;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(path);
            var buf = new byte[81920];
            long done = 0; int read, last = -1;
            while ((read = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, read), ct);
                done += read;
                if (total > 0)
                {
                    int pct = (int)(done * 100 / total);
                    if (pct != last) { last = pct; progress?.Report(pct); }
                }
            }
        }

        if (u.Sha256Url != null)
        {
            var expected = (await Http.GetStringAsync(u.Sha256Url, ct)).Trim().Split(' ', '\t')[0].ToLowerInvariant();
            string actual;
            await using (var fs = File.OpenRead(path))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
            if (actual != expected)
            {
                File.Delete(path);
                throw new InvalidDataException("De gedownloade update is beschadigd (checksum klopt niet). Probeer later opnieuw.");
            }
        }
        else Log.Warn("Geen checksum bij deze release; download niet gecontroleerd.");

        Log.Info($"Update {u.Version} gedownload ({new FileInfo(path).Length / 1024} KB).");
        return path;
    }

    /// <summary>Start de gedownloade versie als installer (één UAC-vraag). Die stopt deze app, werkt bij en start het icoon opnieuw.</summary>
    public static bool LaunchInstaller(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path, "--setup --go --update") { UseShellExecute = true, Verb = "runas" });
            Log.Info("Installer voor de update gestart.");
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Log.Warn("Update geannuleerd (geen beheerdersrechten gegeven).");
            return false;
        }
    }
}
