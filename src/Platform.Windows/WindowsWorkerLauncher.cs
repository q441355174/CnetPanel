using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using CnetPanel.Shared.Platform;

namespace CnetPanel.Platform.Windows;

public interface IWindowsWorkerLauncher
{
    Task<WindowsWorkerState> StartAsync(WindowsWorkerLaunchRequest request, CancellationToken cancellationToken);

    Task StopAsync(WindowsWorkerState state, StopMode stopMode, CancellationToken cancellationToken);

    Task ApplyResourceLimitsAsync(WindowsWorkerState state, ResourceLimits limits, CancellationToken cancellationToken);

    Task<WindowsWorkerMetricSample> ReadMetricsAsync(WindowsWorkerState state, CancellationToken cancellationToken);
}

public sealed class ProcessWindowsWorkerLauncher(string workerExecutablePath) : IWindowsWorkerLauncher
{
    public async Task<WindowsWorkerState> StartAsync(WindowsWorkerLaunchRequest request, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(request.StateFilePath))!);
        var requestPath = request.StateFilePath + ".request.json";
        await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request), cancellationToken).ConfigureAwait(false);
        using var worker = Process.Start(new ProcessStartInfo(workerExecutablePath, requestPath) { UseShellExecute = false })
            ?? throw new WindowsPlatformException("Failed to start the Windows worker.");
        return await WaitForReadyStateAsync(request, worker, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<WindowsWorkerState> WaitForReadyStateAsync(WindowsWorkerLaunchRequest request, Process worker, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (worker.HasExited)
                {
                    throw new WindowsPlatformException($"Windows worker exited before becoming ready (exit code {worker.ExitCode}).");
                }

                var state = await WindowsWorkerStateFile.ReadAsync(request.StateFilePath, timeout.Token).ConfigureAwait(false);
                if (state is { State: ManagedProcessState.Running } &&
                    state.WorkerProcessId == worker.Id &&
                    state.ApplicationProcessId > 0 &&
                    string.Equals(state.ControlPipeName, request.ControlPipeName, StringComparison.Ordinal))
                {
                    return state;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new WindowsPlatformException("Windows worker did not become ready within the startup timeout.");
        }
    }

    public async Task StopAsync(WindowsWorkerState state, StopMode stopMode, CancellationToken cancellationToken) =>
        _ = await SendCommandAsync(state, stopMode == StopMode.Force ? "force" : "graceful", cancellationToken).ConfigureAwait(false);

    public Task ApplyResourceLimitsAsync(WindowsWorkerState state, ResourceLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ValidateLimits(limits);
        return AwaitAcceptedAsync(state, $"limits {limits.CpuLimitPercent?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} {limits.MemoryLimitMb?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}", cancellationToken);
    }

    public async Task<WindowsWorkerMetricSample> ReadMetricsAsync(WindowsWorkerState state, CancellationToken cancellationToken)
    {
        var response = await SendCommandAsync(state, "metrics", cancellationToken, expectAccepted: false).ConfigureAwait(false);
        var fields = response.Split(' ', StringSplitOptions.None);
        if (fields is not ["metrics", var cpuNanoseconds, var memoryBytes] ||
            !long.TryParse(cpuNanoseconds, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var cpu) ||
            !long.TryParse(memoryBytes, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var memory) ||
            cpu < 0 || memory < 0)
        {
            throw new WindowsPlatformException("Windows worker returned invalid metrics.");
        }

        return new WindowsWorkerMetricSample(cpu, memory);
    }

    private static async Task AwaitAcceptedAsync(WindowsWorkerState state, string command, CancellationToken cancellationToken) =>
        _ = await SendCommandAsync(state, command, cancellationToken).ConfigureAwait(false);

    private static async Task<string> SendCommandAsync(WindowsWorkerState state, string command, CancellationToken cancellationToken, bool expectAccepted = true)
    {
        if (string.IsNullOrWhiteSpace(state.ControlPipeName))
        {
            throw new WindowsPlatformException("Windows worker control pipe was not found.");
        }

        using var pipe = new NamedPipeClientStream(".", state.ControlPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
        await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
        await writer.WriteLineAsync(command).ConfigureAwait(false);
        var response = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
        if (response is null || expectAccepted && !string.Equals(response, "accepted", StringComparison.Ordinal))
        {
            throw new WindowsPlatformException("Windows worker rejected the control request.");
        }

        return response;
    }

    private static void ValidateLimits(ResourceLimits limits)
    {
        if (limits.CpuLimitPercent is <= 0 or > 100 || limits.MemoryLimitMb is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits));
        }
    }
}

public sealed class WindowsPlatformException(string message) : Exception(message);
