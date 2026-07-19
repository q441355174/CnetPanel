using System.Globalization;

namespace CnetPanel.Supervisor.Daemon.Control;

public enum InotifyHealth
{
    Unsupported,
    Ready,
    Warning,
    Critical,
}

public sealed record InotifyCapacitySnapshot(InotifyHealth Health, int CurrentInstances, int MaximumInstances)
{
    public static InotifyCapacitySnapshot Unsupported { get; } = new(InotifyHealth.Unsupported, 0, 0);
}

public interface IInotifyCapacityProbe
{
    Task<InotifyCapacitySnapshot> GetAsync(CancellationToken cancellationToken);
}

public sealed class UnsupportedInotifyCapacityProbe : IInotifyCapacityProbe
{
    public Task<InotifyCapacitySnapshot> GetAsync(CancellationToken cancellationToken) => Task.FromResult(InotifyCapacitySnapshot.Unsupported);
}

public sealed class LinuxInotifyCapacityProbe : IInotifyCapacityProbe
{
    private const string MaximumInstancesPath = "/proc/sys/fs/inotify/max_user_instances";

    public async Task<InotifyCapacitySnapshot> GetAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(MaximumInstancesPath))
        {
            return InotifyCapacitySnapshot.Unsupported;
        }

        try
        {
            var value = await File.ReadAllTextAsync(MaximumInstancesPath, cancellationToken).ConfigureAwait(false);
            if (!int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var maximum) || maximum < 1)
            {
                return InotifyCapacitySnapshot.Unsupported;
            }

            var current = Directory.Exists("/proc/self/fdinfo")
                ? Directory.EnumerateFiles("/proc/self/fdinfo").Count(IsInotifyDescriptor)
                : 0;
            return new InotifyCapacitySnapshot(GetHealth(current, maximum), current, maximum);
        }
        catch (IOException)
        {
            return InotifyCapacitySnapshot.Unsupported;
        }
        catch (UnauthorizedAccessException)
        {
            return InotifyCapacitySnapshot.Unsupported;
        }
    }

    public static InotifyHealth GetHealth(int currentInstances, int maximumInstances)
    {
        if (currentInstances < 0 || maximumInstances < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumInstances));
        }

        var ratio = (double)currentInstances / maximumInstances;
        return ratio >= .95 ? InotifyHealth.Critical : ratio >= .80 ? InotifyHealth.Warning : InotifyHealth.Ready;
    }

    private static bool IsInotifyDescriptor(string fdInfoPath)
    {
        try
        {
            return File.ReadLines(fdInfoPath).Any(line => line.StartsWith("inotify", StringComparison.Ordinal));
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
