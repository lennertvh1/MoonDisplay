using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MoonDisplay;

/// <summary>
/// Windows-service (sessie 0). Start bij het opstarten van de pc, vóór iemand zich aanmeldt.
/// Hij start en bewaakt de agent: een kopie van MoonDisplay die als SYSTEM in de console-sessie draait,
/// waar het beeldscherm (ook het aanmeldscherm) bestaat. Bij afsluiten van Windows ruimt hij op.
/// </summary>
public static class ServiceHost
{
    // ---------- Win32 ----------
    const int SERVICE_WIN32_OWN_PROCESS = 0x10;
    const int SERVICE_STOPPED = 1, SERVICE_START_PENDING = 2, SERVICE_STOP_PENDING = 3, SERVICE_RUNNING = 4;
    const int SERVICE_ACCEPT_STOP = 0x1, SERVICE_ACCEPT_SESSIONCHANGE = 0x80, SERVICE_ACCEPT_PRESHUTDOWN = 0x100;
    const int SERVICE_CONTROL_STOP = 1, SERVICE_CONTROL_INTERROGATE = 4, SERVICE_CONTROL_SESSIONCHANGE = 0xE, SERVICE_CONTROL_PRESHUTDOWN = 0xF;

    [StructLayout(LayoutKind.Sequential)]
    struct SERVICE_STATUS
    {
        public int dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode,
                   dwServiceSpecificExitCode, dwCheckPoint, dwWaitHint;
    }

    delegate void ServiceMainProc(int argc, IntPtr argv);
    delegate int HandlerExProc(int control, int eventType, IntPtr eventData, IntPtr context);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SERVICE_TABLE_ENTRY
    {
        public string? lpServiceName;
        public ServiceMainProc? lpServiceProc;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool StartServiceCtrlDispatcher(SERVICE_TABLE_ENTRY[] table);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr RegisterServiceCtrlHandlerEx(string name, HandlerExProc handler, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool SetServiceStatus(IntPtr handle, ref SERVICE_STATUS status);

    [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attrs, int impersonation, int tokenType, out IntPtr newToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool SetTokenInformation(IntPtr token, int infoClass, ref uint info, int length);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string? lpReserved; public string? lpDesktop; public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessAsUser(IntPtr token, string? app, string cmdLine, IntPtr pa, IntPtr ta, bool inherit,
        uint flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

    // ---------- toestand ----------
    static IntPtr _statusHandle;
    static SERVICE_STATUS _status;
    static readonly ManualResetEventSlim Stop = new(false);
    static readonly AutoResetEvent Wake = new(false);
    static ServiceMainProc? _main;      // referenties vasthouden tegen de garbage collector
    static HandlerExProc? _handler;
    static Process? _agent;
    static uint _agentSession = uint.MaxValue;
    static bool _firstAgent = true;

    public static int Run()
    {
        Log.Role = "service";
        _main = ServiceMain;
        var table = new[]
        {
            new SERVICE_TABLE_ENTRY { lpServiceName = Paths.ServiceName, lpServiceProc = _main },
            new SERVICE_TABLE_ENTRY { lpServiceName = null, lpServiceProc = null }
        };
        if (!StartServiceCtrlDispatcher(table))
        {
            int err = Marshal.GetLastWin32Error();
            Console.Error.WriteLine($"Dit is de MoonDisplay-service; ze kan alleen door Windows gestart worden (fout {err}).");
            return 1;
        }
        return 0;
    }

    static void Report(int state, int waitHint = 0)
    {
        _status.dwServiceType = SERVICE_WIN32_OWN_PROCESS;
        _status.dwCurrentState = state;
        _status.dwControlsAccepted = state == SERVICE_RUNNING
            ? SERVICE_ACCEPT_STOP | SERVICE_ACCEPT_SESSIONCHANGE | SERVICE_ACCEPT_PRESHUTDOWN : 0;
        _status.dwWaitHint = waitHint;
        _status.dwCheckPoint = state is SERVICE_RUNNING or SERVICE_STOPPED ? 0 : _status.dwCheckPoint + 1;
        SetServiceStatus(_statusHandle, ref _status);
    }

    static void ServiceMain(int argc, IntPtr argv)
    {
        _handler = Handler;
        _statusHandle = RegisterServiceCtrlHandlerEx(Paths.ServiceName, _handler, IntPtr.Zero);
        Report(SERVICE_START_PENDING, 5000);
        Paths.EnsureDataDir(setAcl: true);
        Log.Info($"Service gestart (versie {Paths.CurrentVersion}).");
        var supervisor = new Thread(Supervise) { IsBackground = true, Name = "agent-supervisor" };
        supervisor.Start();
        Report(SERVICE_RUNNING);
        Stop.Wait();
        Report(SERVICE_STOPPED);
    }

    static int Handler(int control, int eventType, IntPtr data, IntPtr ctx)
    {
        switch (control)
        {
            case SERVICE_CONTROL_STOP:
                Report(SERVICE_STOP_PENDING, 10000);
                Log.Info("Service wordt gestopt.");
                ThreadPool.QueueUserWorkItem(_ => { KillAgent(); Stop.Set(); });
                return 0;
            case SERVICE_CONTROL_PRESHUTDOWN:
                Report(SERVICE_STOP_PENDING, 30000);
                Log.Info("Windows wordt afgesloten.");
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    ShutdownCleanup();
                    KillAgent();
                    Stop.Set();
                });
                return 0;
            case SERVICE_CONTROL_SESSIONCHANGE:
                Wake.Set(); // console-sessie kan veranderd zijn (aanmelden, afmelden, gebruiker wisselen)
                return 0;
            case SERVICE_CONTROL_INTERROGATE:
                return 0;
            default:
                return 120; // ERROR_CALL_NOT_IMPLEMENTED
        }
    }

    /// <summary>Houdt precies één agent draaiend in de actieve console-sessie.</summary>
    static void Supervise()
    {
        while (!Stop.IsSet)
        {
            try
            {
                uint session = WTSGetActiveConsoleSessionId();
                bool alive = _agent is { HasExited: false };
                if (session != 0xFFFFFFFF && (!alive || session != _agentSession))
                {
                    if (alive) { Log.Info($"Console-sessie gewijzigd ({_agentSession} → {session}), agent herstarten."); KillAgent(); }
                    else if (_agent != null) Log.Warn($"Agent gestopt (code {SafeExit(_agent)}), opnieuw starten.");
                    StartAgent(session);
                }
            }
            catch (Exception ex) { Log.Error("Bewaking agent: " + ex.Message); }
            Wake.WaitOne(2000);
        }
    }

    static string SafeExit(Process p) { try { return p.ExitCode.ToString(); } catch { return "?"; } }

    static void StartAgent(uint session)
    {
        const uint TOKEN_ALL_ACCESS = 0xF01FF, MAXIMUM_ALLOWED = 0x02000000;
        const uint CREATE_NO_WINDOW = 0x08000000, CREATE_UNICODE_ENVIRONMENT = 0x400;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ALL_ACCESS, out var own)) throw new Win32Exception();
        IntPtr dup = IntPtr.Zero;
        try
        {
            if (!DuplicateTokenEx(own, MAXIMUM_ALLOWED, IntPtr.Zero, 2 /* Impersonation */, 1 /* Primary */, out dup))
                throw new Win32Exception();
            if (!SetTokenInformation(dup, 12 /* TokenSessionId */, ref session, 4))
                throw new Win32Exception();

            var exe = Paths.CurrentExe;
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"winsta0\default" };
            string args = _firstAgent ? "--agent --boot" : "--agent";
            if (!CreateProcessAsUser(dup, exe, $"\"{exe}\" {args}", IntPtr.Zero, IntPtr.Zero, false,
                    CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT, IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out var pi))
                throw new Win32Exception();
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            _agent = Process.GetProcessById(pi.dwProcessId);
            _agentSession = session;
            _firstAgent = false;
            Log.Info($"Agent gestart in sessie {session} (pid {pi.dwProcessId}).");
        }
        finally
        {
            if (dup != IntPtr.Zero) CloseHandle(dup);
            CloseHandle(own);
        }
    }

    static void KillAgent()
    {
        try
        {
            if (_agent is { HasExited: false })
            {
                Ipc.Send("quit", 1000);
                if (!_agent.WaitForExit(3000)) _agent.Kill();
            }
        }
        catch { }
        _agent = null;
        _agentSession = uint.MaxValue;
    }

    /// <summary>Bij afsluiten van Windows: virtueel scherm uitzetten (via de agent, anders rechtstreeks).</summary>
    static void ShutdownCleanup()
    {
        try
        {
            SettingsStore.Reload();
            if (!SettingsStore.Current.DisableOnExit) return;
            var r = Ipc.Send("shutdown", 1500);
            if (r == null)
            {
                var info = VddDevice.Query(SettingsStore.Current.HardwareId);
                if (info.State == VddState.Enabled) VddDevice.SetEnabled(SettingsStore.Current.HardwareId, false);
            }
            StateStore.Streaming = false;
            Log.Info("Afsluiten: opgeruimd.");
        }
        catch (Exception ex) { Log.Error("Opruimen bij afsluiten: " + ex.Message); }
    }
}

/// <summary>Zet de huidige thread op het actieve bureaublad (ook het aanmeld-/vergrendelscherm). Alleen SYSTEM kan dat.</summary>
public static class InputDesktop
{
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);

    [ThreadStatic] static IntPtr _current;

    public static void Sync()
    {
        try
        {
            IntPtr d = OpenInputDesktop(0, false, 0x10000000 /* GENERIC_ALL */);
            if (d == IntPtr.Zero) return;
            if (SetThreadDesktop(d))
            {
                if (_current != IntPtr.Zero && _current != d) CloseDesktop(_current);
                _current = d;
            }
            else CloseDesktop(d);
        }
        catch { }
    }
}
