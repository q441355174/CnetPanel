using CnetPanel.Platform.Linux;

namespace Tests.Integration.Linux;

public sealed class LinuxCpuUsageCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsZeroForFirstSampleAndCounterRollback()
    {
        var calculator = new LinuxCpuUsageCalculator();
        var first = calculator.Calculate(1_000, DateTimeOffset.UnixEpoch, 2);
        var rollback = calculator.Calculate(999, DateTimeOffset.UnixEpoch.AddSeconds(1), 2);

        Assert.Equal(0, first);
        Assert.Equal(0, rollback);
    }

    [Fact]
    public void Calculate_NormalizesCpuTimeByProcessorCount()
    {
        var calculator = new LinuxCpuUsageCalculator();
        calculator.Calculate(0, DateTimeOffset.UnixEpoch, 2);

        var result = calculator.Calculate(1_000_000_000, DateTimeOffset.UnixEpoch.AddSeconds(1), 2);

        Assert.Equal(50, result);
    }
}
