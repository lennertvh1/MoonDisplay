using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MoonDisplay;

public enum VddState { NotFound, Enabled, Disabled, Problem }

public sealed record VddInfo(VddState State, string InstanceId, uint ProblemCode)
{
    public string Describe() => State switch
    {
        VddState.NotFound => "Driver niet gevonden",
        VddState.Enabled => "Ingeschakeld",
        VddState.Disabled => "Uitgeschakeld",
        _ => $"Probleem (code {ProblemCode})"
    };
}

/// <summary>Zoekt en schakelt het Virtual Display Driver-apparaat via SetupAPI (geen pnputil/devcon nodig).</summary>
public static class VddDevice
{
    const uint DIGCF_PRESENT = 0x2, DIGCF_ALLCLASSES = 0x4;
    const uint SPDRP_HARDWAREID = 0x1;
    const uint DIF_PROPERTYCHANGE = 0x12;
    const uint DICS_ENABLE = 1, DICS_DISABLE = 2;
    const uint DICS_FLAG_GLOBAL = 1;
    const uint DN_STARTED = 0x8, DN_HAS_PROBLEM = 0x400;
    const uint CM_PROB_DISABLED = 22;
    static readonly IntPtr INVALID_HANDLE = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    struct SP_CLASSINSTALL_HEADER { public uint cbSize; public uint InstallFunction; }

    [StructLayout(LayoutKind.Sequential)]
    struct SP_PROPCHANGE_PARAMS { public SP_CLASSINSTALL_HEADER Header; public uint StateChange; public uint Scope; public uint HwProfile; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr hwnd, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, uint prop,
        out uint regType, byte[]? buffer, uint size, out uint required);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, char[] buf, uint size, out uint required);

    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiSetClassInstallParamsW(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_PROPCHANGE_PARAMS p, uint size);

    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiCallClassInstaller(uint func, IntPtr set, ref SP_DEVINFO_DATA data);

    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("cfgmgr32.dll")]
    static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);

    static T WithDevice<T>(string hardwareId, Func<IntPtr, SP_DEVINFO_DATA, string, T> found, Func<T> notFound)
    {
        var ids = hardwareId.Split(';', ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
        if (set == INVALID_HANDLE) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            for (uint i = 0; ; i++)
            {
                var data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                if (!SetupDiEnumDeviceInfo(set, i, ref data)) break;

                SetupDiGetDeviceRegistryPropertyW(set, ref data, SPDRP_HARDWAREID, out _, null, 0, out uint req);
                if (req == 0) continue;
                var buf = new byte[req];
                if (!SetupDiGetDeviceRegistryPropertyW(set, ref data, SPDRP_HARDWAREID, out _, buf, req, out _)) continue;

                var hwIds = System.Text.Encoding.Unicode.GetString(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries);
                if (!hwIds.Any(h => ids.Any(id => string.Equals(h, id, StringComparison.OrdinalIgnoreCase)))) continue;

                var idBuf = new char[512];
                string instanceId = SetupDiGetDeviceInstanceIdW(set, ref data, idBuf, (uint)idBuf.Length, out uint len)
                    ? new string(idBuf, 0, (int)Math.Max(0, len - 1)) : "";
                return found(set, data, instanceId);
            }
            return notFound();
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    public static VddInfo Query(string hardwareId)
    {
        try
        {
            return WithDevice(hardwareId, (_, data, instanceId) =>
            {
                if (CM_Get_DevNode_Status(out uint status, out uint problem, data.DevInst, 0) != 0)
                    return new VddInfo(VddState.Problem, instanceId, 0);
                if ((status & DN_HAS_PROBLEM) != 0)
                    return problem == CM_PROB_DISABLED
                        ? new VddInfo(VddState.Disabled, instanceId, problem)
                        : new VddInfo(VddState.Problem, instanceId, problem);
                return (status & DN_STARTED) != 0
                    ? new VddInfo(VddState.Enabled, instanceId, 0)
                    : new VddInfo(VddState.Problem, instanceId, problem);
            }, () => new VddInfo(VddState.NotFound, "", 0));
        }
        catch (Exception ex)
        {
            Log.Error("Apparaat opvragen mislukt: " + ex.Message);
            return new VddInfo(VddState.NotFound, "", 0);
        }
    }

    public static void SetEnabled(string hardwareId, bool enable)
    {
        WithDevice<bool>(hardwareId, (set, data, instanceId) =>
        {
            var p = new SP_PROPCHANGE_PARAMS
            {
                Header = new SP_CLASSINSTALL_HEADER
                {
                    cbSize = (uint)Marshal.SizeOf<SP_CLASSINSTALL_HEADER>(),
                    InstallFunction = DIF_PROPERTYCHANGE
                },
                StateChange = enable ? DICS_ENABLE : DICS_DISABLE,
                Scope = DICS_FLAG_GLOBAL,
                HwProfile = 0
            };
            if (!SetupDiSetClassInstallParamsW(set, ref data, ref p, (uint)Marshal.SizeOf<SP_PROPCHANGE_PARAMS>()))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SetupDiSetClassInstallParams mislukt");
            if (!SetupDiCallClassInstaller(DIF_PROPERTYCHANGE, set, ref data))
            {
                int err = Marshal.GetLastWin32Error();
                throw new Win32Exception(err, err == 5
                    ? "Toegang geweigerd: MoonDisplay moet met beheerdersrechten draaien."
                    : $"Apparaat {(enable ? "inschakelen" : "uitschakelen")} mislukt (fout {err}).");
            }
            Log.Info($"Virtueel display-apparaat {(enable ? "ingeschakeld" : "uitgeschakeld")} ({instanceId}).");
            return true;
        }, () => throw new InvalidOperationException(
            $"Virtual Display Driver niet gevonden (hardware-ID '{hardwareId}'). Installeer de driver eerst."));
    }
}
