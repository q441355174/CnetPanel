using CnetPanel.Platform.Windows;

namespace Tests.Integration.Windows;

public sealed class WindowsCpuUsageCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsZeroForFirstSample()
    {
        var calculator = new WindowsCpuUsageCalculator();

        var result = calculator.Calculate(1_000, DateTimeOffset.UnixEpoch, 4);

        Assert.Equal(0, result);
    }

    [Fact]
    public void Calculate_NormalizesCpuTimeByProcessorCount()
    {
        var calculator = new WindowsCpuUsageCalculator();
        calculator.Calculate(0, DateTimeOffset.UnixEpoch, 2);

        var result = calculator.Calculate(1_000_000_000, DateTimeOffset.UnixEpoch.AddSeconds(1), 2);

        Assert.Equal(50, result);
    }

    [Fact]
    public void Calculate_ReturnsZeroForDecreasingCpuTime()
    {
        var calculator = new WindowsCpuUsageCalculator();
        calculator.Calculate(1_000, DateTimeOffset.UnixEpoch, 1);

        var result = calculator.Calculate(999, DateTimeOffset.UnixEpoch.AddSeconds(1), 1);

        Assert.Equal(0, result);
    }
}
