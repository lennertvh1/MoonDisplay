using System.Text;

namespace MoonDisplay;

public static class Log
{
    static readonly object Gate = new();
    static readonly LinkedList<string> Recent = new();

    /// <summary>Welk onderdeel schrijft: service, agent, tray, cli, setup.</summary>
    public static string Role { get; set; } = "app";

    public static string Dir => Paths.DataDir;
    public static string FilePath => Path.Combine(Dir, "moondisplay.log");

    public static event Action<string>? LineWritten;

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("FOUT", msg);

    public static string[] GetRecent()
    {
        lock (Gate) return Recent.ToArray();
    }

    /// <summary>Laatste regels uit het bestand (ook van andere onderdelen).</summary>
    public static string[] ReadTail(int lines = 300)
    {
        try
        {
            using var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var all = sr.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'));
            return all.TakeLast(lines).ToArray();
        }
        catch { return GetRecent(); }
    }

    static void Write(string level, string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] [{Role}] {msg}";
        lock (Gate)
        {
            Recent.AddLast(line);
            while (Recent.Count > 500) Recent.RemoveFirst();
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        File.Copy(FilePath, FilePath + ".old", true);
                        File.Delete(FilePath);
                    }
                    // Meerdere processen (service, agent, tray) schrijven naar hetzelfde bestand.
                    using var fs = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    var bytes = Encoding.UTF8.GetBytes(line + Environment.NewLine);
                    fs.Write(bytes, 0, bytes.Length);
                    break;
                }
                catch (IOException) { Thread.Sleep(20); }
                catch { break; /* loggen mag nooit de app breken */ }
            }
        }
        try { LineWritten?.Invoke(line); } catch { }
    }
}
