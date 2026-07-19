using System.Diagnostics;
using System.Runtime.Versioning;

namespace CnetPanel.Worker.Windows;

internal interface IWindowsWorkerLogSink
{
    void Write(string appId, WorkerLogStream stream, string message);
}

internal enum WorkerLogStream
{
    Stdout,
    Stderr,
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsEventLogSink : IWindowsWorkerLogSink
{
    private const string Source = "NetPanelWorker";

    public void Write(string appId, WorkerLogStream stream, string message)
    {
        EventLog.WriteEntry(Source, $"app={appId} stream={stream.ToString().ToLowerInvariant()} {message}", stream == WorkerLogStream.Stderr ? EventLogEntryType.Error : EventLogEntryType.Information);
    }
}

internal sealed class BoundedWindowsWorkerLogWriter(IWindowsWorkerLogSink sink, TimeProvider timeProvider)
{
    internal const int MaximumMessageLength = 8 * 1024;
    internal const int MaximumEntriesPerMinute = 120;
    private DateTimeOffset windowStartedAtUtc;
    private int entriesInWindow;
    private int droppedEntries;

    public void Write(string appId, WorkerLogStream stream, string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        if (windowStartedAtUtc == default || now - windowStartedAtUtc >= TimeSpan.FromMinutes(1))
        {
            FlushDroppedEntries(appId, now);
            windowStartedAtUtc = now;
            entriesInWindow = 0;
        }

        if (entriesInWindow >= MaximumEntriesPerMinute)
        {
            droppedEntries++;
            return;
        }

        WriteToSink(appId, stream, Truncate(line));
        entriesInWindow++;
    }

    private void FlushDroppedEntries(string appId, DateTimeOffset now)
    {
        if (droppedEntries > 0)
        {
            WriteToSink(appId, WorkerLogStream.Stderr, $"Dropped {droppedEntries} log entries due to rate limiting.");
            droppedEntries = 0;
        }

        windowStartedAtUtc = now;
    }

    private void WriteToSink(string appId, WorkerLogStream stream, string message)
    {
        try
        {
            sink.Write(appId, stream, message);
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine($"Unable to write worker event log: {exception.Message}");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            Console.Error.WriteLine($"Unable to write worker event log: {exception.Message}");
        }
    }

    private static string Truncate(string line) => line.Length <= MaximumMessageLength
        ? line
        : string.Concat(line.AsSpan(0, MaximumMessageLength - " [truncated]".Length), " [truncated]");
}
