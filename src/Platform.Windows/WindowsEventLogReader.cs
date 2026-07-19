using System.Diagnostics;
using System.Runtime.Versioning;
using CnetPanel.Shared.Platform;

namespace CnetPanel.Platform.Windows;

public sealed record WindowsEventLogRecord(DateTimeOffset TimestampUtc, string Source, string Message);

public interface IWindowsEventLogReader
{
    IReadOnlyList<WindowsEventLogRecord> ReadRecent(int maximumEntries);
}

public sealed class ApplicationEventLogReader : IWindowsEventLogReader
{
    private const string LogName = "Application";

    public IReadOnlyList<WindowsEventLogRecord> ReadRecent(int maximumEntries)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows Event Log requires Windows.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEntries);
        return ReadRecentWindows(maximumEntries);
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<WindowsEventLogRecord> ReadRecentWindows(int maximumEntries)
    {
        using var log = new EventLog(LogName);
        return log.Entries.Cast<EventLogEntry>()
            .OrderByDescending(entry => entry.TimeGenerated)
            .Take(maximumEntries)
            .Select(entry => new WindowsEventLogRecord(new DateTimeOffset(entry.TimeGenerated), entry.Source, entry.Message))
            .ToArray();
    }
}

public static class WindowsWorkerEventLogParser
{
    public const string Source = "NetPanelWorker";

    public static bool TryParse(WindowsEventLogRecord record, string appId, out PlatformLogEntry entry)
    {
        entry = default!;
        if (!string.Equals(record.Source, Source, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(appId))
        {
            return false;
        }

        var prefix = $"app={appId} stream=";
        if (!record.Message.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var messageStart = record.Message.IndexOf(' ', prefix.Length);
        if (messageStart < prefix.Length)
        {
            return false;
        }

        var stream = record.Message[prefix.Length..messageStart];
        if (stream is not "stdout" and not "stderr")
        {
            return false;
        }

        entry = new PlatformLogEntry(record.TimestampUtc, record.Message[(messageStart + 1)..]);
        return true;
    }
}
