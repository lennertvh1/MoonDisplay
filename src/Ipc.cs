using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace MoonDisplay;

/// <summary>Named pipe tussen de (verhoogde) tray-app en de CLI die Sunshine aanroept.</summary>
public static class Ipc
{
    public const string PipeName = "MoonDisplay.Control";
    static readonly UTF8Encoding Utf8 = new(false);

    public static void StartServer(Func<string, string> handler, CancellationToken ct)
    {
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                NamedPipeServerStream? server = null;
                try
                {
                    var sec = new PipeSecurity();
                    // Sunshine start de CLI als gewone gebruiker (niet verhoogd) – die moet kunnen verbinden.
                    sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                        PipeAccessRights.ReadWrite, AccessControlType.Allow));
                    sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                        PipeAccessRights.FullControl, AccessControlType.Allow));
                    if (WindowsIdentity.GetCurrent().User is { } me)
                        sec.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.FullControl, AccessControlType.Allow));

                    server = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut,
                        NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous, 0, 0, sec);
                    await server.WaitForConnectionAsync(ct);
                    var conn = server;
                    server = null;
                    _ = Task.Run(() => Serve(conn, handler));
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Log.Error("Pipe-server: " + ex.Message);
                    await Task.Delay(1000);
                }
                finally { server?.Dispose(); }
            }
        }, ct);
    }

    static void Serve(NamedPipeServerStream s, Func<string, string> handler)
    {
        using (s)
        {
            try
            {
                using var reader = new StreamReader(s, Utf8, false, 1024, leaveOpen: true);
                using var writer = new StreamWriter(s, Utf8, 1024, leaveOpen: true) { AutoFlush = true };
                var line = reader.ReadLine();
                if (line == null) return;
                writer.WriteLine(handler(line));
            }
            catch (IOException) { /* client verdwenen */ }
        }
    }

    /// <summary>Stuurt een commando; geeft null terug als de tray-app niet bereikbaar is.</summary>
    public static string? Send(string command, int connectTimeoutMs = 1500)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
            c.Connect(connectTimeoutMs);
            using var writer = new StreamWriter(c, Utf8, 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(c, Utf8, false, 1024, leaveOpen: true);
            writer.WriteLine(command);
            return reader.ReadLine() ?? "ERR geen antwoord";
        }
        catch (TimeoutException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return "ERR geen toegang tot MoonDisplay-pipe"; }
    }
}
