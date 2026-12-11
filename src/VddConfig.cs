using System.Globalization;
using System.Xml.Linq;

namespace MoonDisplay;

public sealed record VddResolution(int Width, int Height, int Refresh)
{
    public override string ToString() => $"{Width} × {Height}  ·  {Refresh} Hz";
}

/// <summary>Leest/schrijft de relevante delen van vdd_settings.xml en laat de rest ongemoeid.</summary>
public sealed class VddConfig
{
    public string FilePath { get; }
    readonly XDocument _doc;

    public int MonitorCount { get; set; } = 1;
    public string Gpu { get; set; } = "default";
    public List<VddResolution> Resolutions { get; set; } = new();
    public List<int> RefreshRates { get; set; } = new();
    public bool Sdr10Bit { get; set; }
    public bool HdrPlus { get; set; }

    VddConfig(string path, XDocument doc) { FilePath = path; _doc = doc; }

    static int I(string? s, int def) => int.TryParse(s?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : def;
    static int Hz(string? s, int def) =>
        double.TryParse(s?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (int)Math.Round(v) : def;
    static bool B(string? s) => string.Equals(s?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    public static VddConfig Load(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"vdd_settings.xml niet gevonden: {path}");
        var doc = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        var root = doc.Root ?? throw new InvalidDataException("Lege vdd_settings.xml");
        var c = new VddConfig(path, doc)
        {
            MonitorCount = I(root.Element("monitors")?.Element("count")?.Value, 1),
            Gpu = root.Element("gpu")?.Element("friendlyname")?.Value?.Trim() ?? "default",
            RefreshRates = root.Element("global")?.Elements("g_refresh_rate").Select(e => Hz(e.Value, 0))
                .Where(v => v > 0).Distinct().ToList() ?? new(),
            Resolutions = root.Element("resolutions")?.Elements("resolution").Select(r => new VddResolution(
                I(r.Element("width")?.Value, 0), I(r.Element("height")?.Value, 0), Hz(r.Element("refresh_rate")?.Value, 60)))
                .Where(r => r.Width > 0 && r.Height > 0).ToList() ?? new(),
            Sdr10Bit = B(root.Element("colour")?.Element("SDR10bit")?.Value),
            HdrPlus = B(root.Element("colour")?.Element("HDRPlus")?.Value),
        };
        return c;
    }

    static XElement GetOrAdd(XElement parent, string name)
    {
        var e = parent.Element(name);
        if (e == null) { e = new XElement(name); parent.Add(e); }
        return e;
    }

    public void Save()
    {
        var bak = FilePath + ".moondisplay.bak";
        if (!File.Exists(bak)) File.Copy(FilePath, bak);

        var root = _doc.Root!;
        GetOrAdd(GetOrAdd(root, "monitors"), "count").Value = Math.Clamp(MonitorCount, 1, 16).ToString(CultureInfo.InvariantCulture);
        GetOrAdd(GetOrAdd(root, "gpu"), "friendlyname").Value = string.IsNullOrWhiteSpace(Gpu) ? "default" : Gpu.Trim();

        var global = GetOrAdd(root, "global");
        global.Elements("g_refresh_rate").Remove();
        foreach (var hz in RefreshRates.Distinct().OrderByDescending(x => x))
            global.AddFirst(new XElement("g_refresh_rate", hz));

        var res = GetOrAdd(root, "resolutions");
        res.Elements("resolution").Remove();
        foreach (var r in Resolutions.Distinct())
            res.Add(new XElement("resolution",
                new XElement("width", r.Width),
                new XElement("height", r.Height),
                new XElement("refresh_rate", r.Refresh)));

        var colour = root.Element("colour");
        if (colour != null || Sdr10Bit || HdrPlus)
        {
            colour ??= GetOrAdd(root, "colour");
            GetOrAdd(colour, "SDR10bit").Value = Sdr10Bit ? "true" : "false";
            GetOrAdd(colour, "HDRPlus").Value = HdrPlus ? "true" : "false";
        }

        _doc.Save(FilePath);
        Log.Info($"vdd_settings.xml opgeslagen ({Resolutions.Count} resoluties, {MonitorCount} monitor(en)).");
    }

    /// <summary>Voegt resolutie + refreshrate toe indien nog niet aanwezig. Geeft true terug als er iets wijzigde.</summary>
    public bool Ensure(int w, int h, int hz)
    {
        bool changed = false;
        if (!Resolutions.Any(r => r.Width == w && r.Height == h && r.Refresh == hz))
        {
            Resolutions.Add(new VddResolution(w, h, hz));
            changed = true;
        }
        if (RefreshRates.Count > 0 && !RefreshRates.Contains(hz))
        {
            RefreshRates.Add(hz);
            changed = true;
        }
        return changed;
    }
}
