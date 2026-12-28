using RailReader.Core;

namespace RailReader2.UiTests;

/// <summary>Keeps the app's latest log lines and what the test did, to print when a test fails: a failure on
/// a CI machine, or one that happens once in many runs, has to explain itself.</summary>
internal sealed class RecentLog : ILogger
{
    private const int Limit = 80;
    private readonly Queue<string> _lines = new();

    public void Debug(string message) => Add("debug", message);
    public void Info(string message) => Add("info", message);
    public void Warn(string message) => Add("warn", message);
    public void Error(string message, Exception? ex = null) => Add("ERROR", ex is null ? message : $"{message}: {ex}");
    public void Test(string message) => Add("test", message);

    // The app logs from worker threads too.
    private void Add(string level, string message)
    {
        lock (_lines)
        {
            _lines.Enqueue($"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}");
            if (_lines.Count > Limit) _lines.Dequeue();
        }
    }

    public void Clear() { lock (_lines) _lines.Clear(); }

    public override string ToString() { lock (_lines) return string.Join(Environment.NewLine, _lines); }
}
