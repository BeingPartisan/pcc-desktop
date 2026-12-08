// PCC's log: what happened, for the Console page in Settings (getLogHistory / onLogEntry)
// and for bug reports. Kept in memory (the last 500 lines) and in logs\pcc.log, which starts
// over when it passes 1 MB (the previous one is kept as pcc.old.log).
// Never log secrets: passwords, sync codes, tokens, keys.
namespace Pcc.Core;

public sealed record LogEntry(long Time, string Level, string Source, string Message);

public sealed class Log
{
    const int Keep = 500;
    const long MaxFile = 1024 * 1024;
    readonly LinkedList<LogEntry> _recent = new();
    readonly object _lock = new();
    readonly string _file;

    public event Action<LogEntry>? Added;

    public Log(AppPaths paths) { _file = Path.Combine(paths.Logs, "pcc.log"); }

    public void Info(string source, string message) => Write("info", source, message);
    public void Warn(string source, string message) => Write("warn", source, message);
    public void Error(string source, string message) => Write("error", source, message);

    public void Write(string level, string source, string message)
    {
        var e = new LogEntry(DateTimeOffset.Now.ToUnixTimeMilliseconds(), level, source, message);
        lock (_lock)
        {
            _recent.AddLast(e);
            while (_recent.Count > Keep) _recent.RemoveFirst();
            try
            {
                var fi = new FileInfo(_file);
                if (fi.Exists && fi.Length > MaxFile)
                {
                    var old = Path.Combine(fi.DirectoryName!, "pcc.old.log");
                    System.IO.File.Copy(_file, old, true);
                    System.IO.File.Delete(_file);
                }
                System.IO.File.AppendAllText(_file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {source}: {message}{Environment.NewLine}");
            }
            catch { /* a log that can't be written must never break the app */ }
        }
        try { Added?.Invoke(e); } catch { }
    }

    public IReadOnlyList<LogEntry> History() { lock (_lock) return _recent.ToList(); }
}
