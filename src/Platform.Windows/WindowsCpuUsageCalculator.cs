namespace CnetPanel.Platform.Windows;

public sealed class WindowsCpuUsageCalculator
{
    private long? previousCpuNanoseconds;
    private DateTimeOffset? previousTimestampUtc;

    public double Calculate(long cpuNanoseconds, DateTimeOffset timestampUtc, int processorCount)
    {
        if (cpuNanoseconds < 0 || processorCount < 1)
        {
            throw new ArgumentOutOfRangeException();
        }

        var cpuPercent = 0d;
        if (previousCpuNanoseconds is { } previousCpu && previousTimestampUtc is { } previousTimestamp)
        {
            var elapsedNanoseconds = (timestampUtc - previousTimestamp).Ticks * 100L;
            var cpuDelta = cpuNanoseconds - previousCpu;
            if (elapsedNanoseconds > 0 && cpuDelta >= 0)
            {
                cpuPercent = Math.Min(100, cpuDelta * 100d / (elapsedNanoseconds * processorCount));
            }
        }

        previousCpuNanoseconds = cpuNanoseconds;
        previousTimestampUtc = timestampUtc;
        return cpuPercent;
    }
}
