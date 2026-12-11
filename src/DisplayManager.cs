using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MoonDisplay;

public sealed record DisplayTarget(
    string GdiName, Native.LUID AdapterId, uint TargetId,
    string FriendlyName, string MonitorPath, string AdapterPath);

public sealed record DisplayMode(int Width, int Height, int Refresh)
{
    public override string ToString() => $"{Width}×{Height} @ {Refresh} Hz";
}

public static class Native
{
    public const uint QDC_ALL_PATHS = 0x1;
    public const uint QDC_ONLY_ACTIVE_PATHS = 0x2;
    public const uint SDC_TOPOLOGY_EXTEND = 0x4;
    public const uint SDC_USE_DATABASE_CURRENT = 0xF;
    public const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20;
    public const uint SDC_APPLY = 0x80;
    public const uint SDC_SAVE_TO_DATABASE = 0x200;
    public const uint SDC_ALLOW_CHANGES = 0x400;

    [StructLayout(LayoutKind.Sequential)]
    public struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId; public uint id; public uint modeInfoIdx; public uint outputTechnology;
        public uint rotation; public uint scaling; public DISPLAYCONFIG_RATIONAL refreshRate;
        public uint scanLineOrdering; public int targetAvailable; public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_PATH_INFO
    {
        public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
        public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
        public uint flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    public struct DISPLAYCONFIG_MODE_INFO
    {
        [FieldOffset(0)] public uint infoType;
        [FieldOffset(4)] public uint id;
        [FieldOffset(8)] public LUID adapterId;
        [FieldOffset(56)] public ulong _tail;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_DEVICE_INFO_HEADER { public uint type; public uint size; public LUID adapterId; public uint id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAYCONFIG_TARGET_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint flags; public uint outputTechnology;
        public ushort edidManufactureId; public ushort edidProductCodeId; public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAYCONFIG_ADAPTER_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string adapterDevicePath;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint value; }

    [DllImport("user32.dll")]
    public static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);

    [DllImport("user32.dll")]
    public static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] DISPLAYCONFIG_PATH_INFO[] paths,
        ref uint numModes, [Out] DISPLAYCONFIG_MODE_INFO[] modes, IntPtr topologyId);

    [DllImport("user32.dll")]
    public static extern int SetDisplayConfig(uint numPaths, DISPLAYCONFIG_PATH_INFO[]? paths,
        uint numModes, DISPLAYCONFIG_MODE_INFO[]? modes, uint flags);

    [DllImport("user32.dll")] public static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME r);
    [DllImport("user32.dll")] public static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME r);
    [DllImport("user32.dll")] public static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_ADAPTER_NAME r);
    [DllImport("user32.dll")] public static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE r);

    // ---- GDI ----
    public const int ENUM_CURRENT_SETTINGS = -1;
    public const uint DM_POSITION = 0x20, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;
    public const uint CDS_UPDATEREGISTRY = 0x1, CDS_SET_PRIMARY = 0x10, CDS_NORESET = 0x10000000;
    public const uint DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1, DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE
    {
        public uint cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool EnumDisplaySettingsW(string deviceName, int modeNum, ref DEVMODE devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int ChangeDisplaySettingsExW(string? deviceName, ref DEVMODE devMode, IntPtr hwnd, uint flags, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int ChangeDisplaySettingsExW(string? deviceName, IntPtr devMode, IntPtr hwnd, uint flags, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool EnumDisplayDevicesW(string? device, uint devNum, ref DISPLAY_DEVICE dd, uint flags);

    public static DEVMODE NewDevMode() => new() { dmSize = (ushort)Marshal.SizeOf<DEVMODE>(), dmDeviceName = "", dmFormName = "" };
}

/// <summary>Schermindeling uitlezen, aanpassen en herstellen.</summary>
public static class DisplayManager
{
    public sealed class SavedLayout
    {
        public Native.DISPLAYCONFIG_PATH_INFO[] Paths { get; init; } = Array.Empty<Native.DISPLAYCONFIG_PATH_INFO>();
        public Native.DISPLAYCONFIG_MODE_INFO[] Modes { get; init; } = Array.Empty<Native.DISPLAYCONFIG_MODE_INFO>();
    }

    static string LayoutFile => Path.Combine(Paths.DataDir, "saved-layout.json");

    public static (Native.DISPLAYCONFIG_PATH_INFO[] paths, Native.DISPLAYCONFIG_MODE_INFO[] modes) Query(uint flags = Native.QDC_ONLY_ACTIVE_PATHS)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            int err = Native.GetDisplayConfigBufferSizes(flags, out uint np, out uint nm);
            if (err != 0) throw new Win32Exception(err);
            var paths = new Native.DISPLAYCONFIG_PATH_INFO[np];
            var modes = new Native.DISPLAYCONFIG_MODE_INFO[nm];
            err = Native.QueryDisplayConfig(flags, ref np, paths, ref nm, modes, IntPtr.Zero);
            if (err == 122) continue; // ERROR_INSUFFICIENT_BUFFER: configuratie wijzigde tussendoor
            if (err != 0) throw new Win32Exception(err);
            Array.Resize(ref paths, (int)np);
            Array.Resize(ref modes, (int)nm);
            return (paths, modes);
        }
        throw new InvalidOperationException("QueryDisplayConfig bleef mislukken.");
    }

    public static List<DisplayTarget> GetActiveTargets()
    {
        var list = new List<DisplayTarget>();
        var (paths, _) = Query();
        foreach (var p in paths)
        {
            var src = new Native.DISPLAYCONFIG_SOURCE_DEVICE_NAME
            {
                header = new() { type = 1, size = (uint)Marshal.SizeOf<Native.DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                                 adapterId = p.sourceInfo.adapterId, id = p.sourceInfo.id },
                viewGdiDeviceName = ""
            };
            var tgt = new Native.DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                header = new() { type = 2, size = (uint)Marshal.SizeOf<Native.DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                                 adapterId = p.targetInfo.adapterId, id = p.targetInfo.id },
                monitorFriendlyDeviceName = "", monitorDevicePath = ""
            };
            var ad = new Native.DISPLAYCONFIG_ADAPTER_NAME
            {
                header = new() { type = 4, size = (uint)Marshal.SizeOf<Native.DISPLAYCONFIG_ADAPTER_NAME>(),
                                 adapterId = p.targetInfo.adapterId },
                adapterDevicePath = ""
            };
            Native.DisplayConfigGetDeviceInfo(ref src);
            Native.DisplayConfigGetDeviceInfo(ref tgt);
            Native.DisplayConfigGetDeviceInfo(ref ad);
            list.Add(new DisplayTarget(src.viewGdiDeviceName ?? "", p.targetInfo.adapterId, p.targetInfo.id,
                tgt.monitorFriendlyDeviceName ?? "", tgt.monitorDevicePath ?? "", ad.adapterDevicePath ?? ""));
        }
        return list;
    }

    public static bool IsVirtual(DisplayTarget t, string instanceId, string match)
    {
        if (!string.IsNullOrWhiteSpace(instanceId))
        {
            var needle = instanceId.Replace('\\', '#');
            if (t.AdapterPath.Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;
        }
        if (!string.IsNullOrWhiteSpace(match))
        {
            if (t.FriendlyName.Contains(match, StringComparison.OrdinalIgnoreCase) ||
                t.MonitorPath.Contains(match, StringComparison.OrdinalIgnoreCase) ||
                t.AdapterPath.Contains(match, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static DisplayTarget? FindVirtual(string instanceId, string match)
    {
        try { return GetActiveTargets().FirstOrDefault(t => IsVirtual(t, instanceId, match)); }
        catch (Exception ex) { Log.Warn("Schermen opvragen mislukt: " + ex.Message); return null; }
    }

    static string AdapterPath(Native.LUID adapter)
    {
        var ad = new Native.DISPLAYCONFIG_ADAPTER_NAME
        {
            header = new() { type = 4, size = (uint)Marshal.SizeOf<Native.DISPLAYCONFIG_ADAPTER_NAME>(), adapterId = adapter },
            adapterDevicePath = ""
        };
        Native.DisplayConfigGetDeviceInfo(ref ad);
        return ad.adapterDevicePath ?? "";
    }

    static bool IsVirtualAdapter(string adapterPath, string instanceId) =>
        !string.IsNullOrWhiteSpace(instanceId) && adapterPath.Contains(instanceId.Replace('\\', '#'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Fysieke schermen (alles behalve het virtuele): hoeveel er actief zijn, en hoeveel er aangesloten zijn
    /// (ook als Windows ze niet gebruikt). Faalt de query, dan is er niets actief.
    /// </summary>
    public static (int active, int connected) CountPhysical(string instanceId, string match)
    {
        int active = 0, connected = 0;
        try { active = GetActiveTargets().Count(t => !IsVirtual(t, instanceId, match)); } catch { }
        try
        {
            var (paths, _) = Query(Native.QDC_ALL_PATHS);
            var seen = new HashSet<(uint, int, uint)>();
            var adapterCache = new Dictionary<(uint, int), string>();
            foreach (var p in paths)
            {
                if (p.targetInfo.targetAvailable == 0) continue;
                var key = (p.targetInfo.adapterId.LowPart, p.targetInfo.adapterId.HighPart, p.targetInfo.id);
                if (!seen.Add(key)) continue;
                var ak = (p.targetInfo.adapterId.LowPart, p.targetInfo.adapterId.HighPart);
                if (!adapterCache.TryGetValue(ak, out var apath)) adapterCache[ak] = apath = AdapterPath(p.targetInfo.adapterId);
                if (IsVirtualAdapter(apath, instanceId)) continue;
                connected++;
            }
        }
        catch { }
        return (active, Math.Max(active, connected));
    }

    /// <summary>Laat Windows de aangesloten monitoren weer gebruiken (laatst gekende indeling, anders uitbreiden).</summary>
    public static bool ActivateConnectedDisplays(string instanceId, string match)
    {
        int r = Native.SetDisplayConfig(0, null, 0, null, Native.SDC_APPLY | Native.SDC_USE_DATABASE_CURRENT);
        Thread.Sleep(1500);
        if (CountPhysical(instanceId, match).active > 0) { Log.Info("Monitoren weer actief (laatst gekende indeling)."); return true; }
        r = Native.SetDisplayConfig(0, null, 0, null, Native.SDC_APPLY | Native.SDC_TOPOLOGY_EXTEND);
        Thread.Sleep(1500);
        bool ok = CountPhysical(instanceId, match).active > 0;
        if (ok) Log.Info("Monitoren weer actief (uitgebreid bureaublad).");
        else Log.Warn($"Monitoren activeren lukte niet (code {r}).");
        return ok;
    }

    public static DisplayMode? GetCurrentMode(string gdi)
    {
        var dm = Native.NewDevMode();
        return Native.EnumDisplaySettingsW(gdi, Native.ENUM_CURRENT_SETTINGS, ref dm)
            ? new DisplayMode((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency) : null;
    }

    public static List<DisplayMode> ListModes(string gdi)
    {
        var set = new HashSet<DisplayMode>();
        var dm = Native.NewDevMode();
        for (int i = 0; Native.EnumDisplaySettingsW(gdi, i, ref dm); i++)
            set.Add(new DisplayMode((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency));
        return set.OrderByDescending(m => m.Width * m.Height).ThenByDescending(m => m.Refresh).ToList();
    }

    public static bool HasMode(string gdi, int w, int h, int hz) =>
        ListModes(gdi).Any(m => m.Width == w && m.Height == h && (hz <= 0 || Math.Abs(m.Refresh - hz) <= 1));

    public static int SetMode(string gdi, int w, int h, int hz)
    {
        var dm = Native.NewDevMode();
        Native.EnumDisplaySettingsW(gdi, Native.ENUM_CURRENT_SETTINGS, ref dm);
        dm.dmPelsWidth = (uint)w;
        dm.dmPelsHeight = (uint)h;
        dm.dmFields = Native.DM_PELSWIDTH | Native.DM_PELSHEIGHT;
        if (hz > 0) { dm.dmDisplayFrequency = (uint)hz; dm.dmFields |= Native.DM_DISPLAYFREQUENCY; }
        return Native.ChangeDisplaySettingsExW(gdi, ref dm, IntPtr.Zero, Native.CDS_UPDATEREGISTRY, IntPtr.Zero);
    }

    record Attached(string Name, string Adapter, bool Primary);

    static List<Attached> EnumAttached()
    {
        var res = new List<Attached>();
        for (uint i = 0; ; i++)
        {
            var dd = new Native.DISPLAY_DEVICE { cb = (uint)Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            if (!Native.EnumDisplayDevicesW(null, i, ref dd, 0)) break;
            if ((dd.StateFlags & Native.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0)
                res.Add(new Attached(dd.DeviceName, dd.DeviceString,
                    (dd.StateFlags & Native.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0));
        }
        return res;
    }

    /// <summary>Lijst van grafische kaarten (voor de GPU-keuze van de driver).</summary>
    public static List<string> ListAdapters()
    {
        var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (uint i = 0; ; i++)
        {
            var dd = new Native.DISPLAY_DEVICE { cb = (uint)Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            if (!Native.EnumDisplayDevicesW(null, i, ref dd, 0)) break;
            if (!string.IsNullOrWhiteSpace(dd.DeviceString) &&
                !dd.DeviceString.Contains("Virtual", StringComparison.OrdinalIgnoreCase) &&
                !dd.DeviceString.Contains("IddCx", StringComparison.OrdinalIgnoreCase))
                res.Add(dd.DeviceString);
        }
        return res.ToList();
    }

    /// <summary>Maakt het virtuele scherm primair (positie 0,0) en koppelt optioneel alle andere schermen los.</summary>
    public static void MakePrimary(string virtualGdi, bool detachOthers)
    {
        var cur = Native.NewDevMode();
        if (!Native.EnumDisplaySettingsW(virtualGdi, Native.ENUM_CURRENT_SETTINGS, ref cur))
            throw new InvalidOperationException("Huidige modus van het virtuele scherm onbekend.");
        int vx = cur.dmPositionX, vy = cur.dmPositionY;

        foreach (var d in EnumAttached())
        {
            int r;
            if (string.Equals(d.Name, virtualGdi, StringComparison.OrdinalIgnoreCase))
            {
                var dm = Native.NewDevMode();
                Native.EnumDisplaySettingsW(d.Name, Native.ENUM_CURRENT_SETTINGS, ref dm);
                dm.dmFields = Native.DM_POSITION;
                dm.dmPositionX = 0; dm.dmPositionY = 0;
                r = Native.ChangeDisplaySettingsExW(d.Name, ref dm, IntPtr.Zero,
                    Native.CDS_SET_PRIMARY | Native.CDS_UPDATEREGISTRY | Native.CDS_NORESET, IntPtr.Zero);
            }
            else if (detachOthers)
            {
                var dm = Native.NewDevMode();
                dm.dmFields = Native.DM_POSITION | Native.DM_PELSWIDTH | Native.DM_PELSHEIGHT;
                r = Native.ChangeDisplaySettingsExW(d.Name, ref dm, IntPtr.Zero,
                    Native.CDS_UPDATEREGISTRY | Native.CDS_NORESET, IntPtr.Zero);
            }
            else
            {
                var dm = Native.NewDevMode();
                Native.EnumDisplaySettingsW(d.Name, Native.ENUM_CURRENT_SETTINGS, ref dm);
                dm.dmFields = Native.DM_POSITION;
                dm.dmPositionX -= vx; dm.dmPositionY -= vy;
                r = Native.ChangeDisplaySettingsExW(d.Name, ref dm, IntPtr.Zero,
                    Native.CDS_UPDATEREGISTRY | Native.CDS_NORESET, IntPtr.Zero);
            }
            if (r != 0) Log.Warn($"ChangeDisplaySettingsEx({d.Name}) gaf code {r}.");
        }
        int apply = Native.ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        if (apply != 0) Log.Warn($"Toepassen schermindeling gaf code {apply}.");
        else Log.Info(detachOthers ? "Virtueel scherm is nu het enige actieve scherm." : "Virtueel scherm is nu primair.");
    }

    public static void SetHdr(DisplayTarget t, bool enable)
    {
        var s = new Native.DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE
        {
            header = new() { type = 10, size = (uint)Marshal.SizeOf<Native.DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>(),
                             adapterId = t.AdapterId, id = t.TargetId },
            value = enable ? 1u : 0u
        };
        int r = Native.DisplayConfigSetDeviceInfo(ref s);
        if (r == 0) Log.Info($"HDR {(enable ? "aan" : "uit")} op virtueel scherm.");
        else Log.Warn($"HDR {(enable ? "aanzetten" : "uitzetten")} mislukt (code {r}). Staat HDR aan in vdd_settings.xml?");
    }

    // ---- Indeling bewaren / herstellen ----

    public static void SaveLayout()
    {
        var (paths, modes) = Query();
        var json = JsonSerializer.Serialize(new
        {
            paths = Convert.ToBase64String(MemoryMarshal.AsBytes(paths.AsSpan()).ToArray()),
            modes = Convert.ToBase64String(MemoryMarshal.AsBytes(modes.AsSpan()).ToArray()),
            saved = DateTime.Now
        });
        Paths.EnsureDataDir();
        File.WriteAllText(LayoutFile, json);
        Log.Info($"Schermindeling bewaard ({paths.Length} actieve paden).");
    }

    public static bool HasSavedLayout => File.Exists(LayoutFile);

    public static void RestoreLayout()
    {
        if (!File.Exists(LayoutFile)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(LayoutFile));
            var pBytes = Convert.FromBase64String(doc.RootElement.GetProperty("paths").GetString()!);
            var mBytes = Convert.FromBase64String(doc.RootElement.GetProperty("modes").GetString()!);
            var paths = MemoryMarshal.Cast<byte, Native.DISPLAYCONFIG_PATH_INFO>(pBytes).ToArray();
            var modes = MemoryMarshal.Cast<byte, Native.DISPLAYCONFIG_MODE_INFO>(mBytes).ToArray();

            int r = Native.SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes,
                Native.SDC_APPLY | Native.SDC_USE_SUPPLIED_DISPLAY_CONFIG | Native.SDC_SAVE_TO_DATABASE | Native.SDC_ALLOW_CHANGES);
            if (r == 0) Log.Info("Oorspronkelijke schermindeling hersteld.");
            else
            {
                Log.Warn($"Exact herstel mislukt (code {r}), terugvallen op laatst gekende Windows-indeling.");
                r = Native.SetDisplayConfig(0, null, 0, null, Native.SDC_APPLY | Native.SDC_USE_DATABASE_CURRENT);
                if (r != 0) Log.Error($"Ook terugval mislukt (code {r}).");
            }
        }
        catch (Exception ex) { Log.Error("Herstellen schermindeling mislukt: " + ex.Message); }
        finally { try { File.Delete(LayoutFile); } catch { } }
    }
}
