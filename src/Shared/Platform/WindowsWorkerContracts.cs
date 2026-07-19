using System.Text.Json;

namespace CnetPanel.Shared.Platform;

public sealed record WindowsWorkerLaunchRequest(
    string AppId,
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    string RunAsIdentity,
    string StateFilePath,
    string ControlPipeName,
    string? SecretEnvironmentFile = null,
    ResourceLimits? ResourceLimits = null,
    int GracefulStopTimeoutSeconds = 30);

public sealed record WindowsWorkerMetricSample(long CpuNanoseconds, long MemoryBytes);

public sealed record WindowsWorkerState(
    string AppId,
    int WorkerProcessId,
    int ApplicationProcessId,
    ManagedProcessState State,
    DateTimeOffset StartedAtUtc,
    int? ExitCode = null,
    int GracefulStopTimeoutSeconds = 30,
    string? ControlPipeName = null);

public static class WindowsWorkerStateFile
{
    public static async Task WriteAsync(string path, WindowsWorkerState state, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporaryPath = path + ".tmp";
        await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(state), cancellationToken).ConfigureAwait(false);
        File.Move(temporaryPath, path, overwrite: true);
    }

    public static async Task<WindowsWorkerState?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        return JsonSerializer.Deserialize<WindowsWorkerState>(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false));
    }
}
