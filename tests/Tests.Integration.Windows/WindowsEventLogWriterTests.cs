using CnetPanel.Worker.Windows;

namespace Tests.Integration.Windows;

public sealed class WindowsEventLogWriterTests
{
    [Fact]
    public void Write_RecordsAppAndStreamContext()
    {
        var sink = new RecordingSink();
        var writer = new BoundedWindowsWorkerLogWriter(sink, new FakeTimeProvider(DateTimeOffset.UtcNow));

        writer.Write("sample-app", WorkerLogStream.Stdout, "hello");

        var entry = Assert.Single(sink.Entries);
        Assert.Equal("sample-app", entry.AppId);
        Assert.Equal(WorkerLogStream.Stdout, entry.Stream);
        Assert.Equal("hello", entry.Message);
    }

    [Fact]
    public void Write_TruncatesLongLines()
    {
        var sink = new RecordingSink();
        var writer = new BoundedWindowsWorkerLogWriter(sink, new FakeTimeProvider(DateTimeOffset.UtcNow));

        writer.Write("sample-app", WorkerLogStream.Stderr, new string('x', BoundedWindowsWorkerLogWriter.MaximumMessageLength + 1));

        var entry = Assert.Single(sink.Entries);
        Assert.Equal(BoundedWindowsWorkerLogWriter.MaximumMessageLength, entry.Message.Length);
        Assert.EndsWith(" [truncated]", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_RateLimitsAndEmitsDropSummaryInNextWindow()
    {
        var sink = new RecordingSink();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var writer = new BoundedWindowsWorkerLogWriter(sink, clock);
        for (var index = 0; index < BoundedWindowsWorkerLogWriter.MaximumEntriesPerMinute + 2; index++)
        {
            writer.Write("sample-app", WorkerLogStream.Stdout, $"line-{index}");
        }

        clock.Advance(TimeSpan.FromMinutes(1));
        writer.Write("sample-app", WorkerLogStream.Stdout, "next-window");

        Assert.Equal(BoundedWindowsWorkerLogWriter.MaximumEntriesPerMinute + 2, sink.Entries.Count);
        Assert.Contains(sink.Entries, entry => entry.Message == "Dropped 2 log entries due to rate limiting.");
        Assert.Equal("next-window", sink.Entries[^1].Message);
    }

    private sealed class RecordingSink : IWindowsWorkerLogSink
    {
        public List<(string AppId, WorkerLogStream Stream, string Message)> Entries { get; } = [];

        public void Write(string appId, WorkerLogStream stream, string message) => Entries.Add((appId, stream, message));
    }

    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;

        public override DateTimeOffset GetUtcNow() => current;

        public void Advance(TimeSpan duration) => current = current.Add(duration);
    }
}
