using System.Text;

namespace Rf1Launcher.Core.Companion;

/// <summary>
/// Thread-safe daily file logger for concise, human-readable Companion API and anti-cheat events.
/// </summary>
public sealed class CompanionEventLogger
{
    private readonly object _sync = new();
    private readonly TimeProvider _timeProvider;

    public CompanionEventLogger(string logDirectory, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);
        LogDirectory = Path.GetFullPath(logDirectory);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string LogDirectory { get; }

    public string GetLogFilePath(DateTimeOffset? timestamp = null)
    {
        var effectiveTime = timestamp ?? _timeProvider.GetLocalNow();
        return Path.Combine(LogDirectory, $"companion_{effectiveTime:yyyy-MM-dd}.log");
    }

    public void Log(string eventType, string? message = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);

        var now = _timeProvider.GetLocalNow();
        var line = string.IsNullOrWhiteSpace(message)
            ? $"[{now:yyyy-MM-dd HH:mm:ss}] {eventType.Trim()}"
            : $"[{now:yyyy-MM-dd HH:mm:ss}] {eventType.Trim()} | {message.Trim()}";

        WriteLine(now, line);
    }

    public void Log(string eventType, params (string Key, object? Value)[] fields)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);

        var now = _timeProvider.GetLocalNow();
        var sb = new StringBuilder();
        sb.Append('[').Append(now.ToString("yyyy-MM-dd HH:mm:ss")).Append("] ").Append(eventType.Trim());

        foreach (var (key, value) in fields)
        {
            if (string.IsNullOrWhiteSpace(key) || value is null)
            {
                continue;
            }

            sb.Append(" | ").Append(key.Trim()).Append(": ").Append(value);
        }

        WriteLine(now, sb.ToString());
    }

    private void WriteLine(DateTimeOffset timestamp, string line)
    {
        var path = GetLogFilePath(timestamp);
        lock (_sync)
        {
            Directory.CreateDirectory(LogDirectory);
            File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
        }
    }
}
