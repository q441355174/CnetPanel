using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using CnetPanel.Shared.Platform;
using CnetPanel.Worker.Windows;

if (args.Length != 1 || !File.Exists(args[0]))
{
    Console.Error.WriteLine("Expected one launch-request JSON path.");
    return 2;
}

var requestPath = args[0];
var request = JsonSerializer.Deserialize<WindowsWorkerLaunchRequest>(await File.ReadAllTextAsync(requestPath).ConfigureAwait(false));
TryDeleteLaunchRequest(requestPath);
if (request is null || !OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(request.ExecutablePath) || !Path.IsPathFullyQualified(request.WorkingDirectory) || !WindowsRunAsIdentity.IsValidAppUser(request.RunAsIdentity) || !IsValidConstraints(request) || !IsValidControlPipeName(request.ControlPipeName))
{
    Console.Error.WriteLine("Invalid Windows worker launch request.");
    return 3;
}

using var job = new WindowsJobObject();
job.ApplyResourceLimits(request.ResourceLimits);
var secretEnvironment = request.SecretEnvironmentFile is null
    ? new Dictionary<string, string>(StringComparer.Ordinal)
    : SecretEnvironmentFile.Read(request.SecretEnvironmentFile);
using var application = WindowsS4UProcess.Start(request, job, secretEnvironment);
var process = application.Process;
await WriteStateAsync(ManagedProcessState.Running).ConfigureAwait(false);

var logWriter = new BoundedWindowsWorkerLogWriter(new WindowsEventLogSink(), TimeProvider.System);
var standardOutput = DrainAsync(application.StandardOutput, logWriter, request.AppId, WorkerLogStream.Stdout, CancellationToken.None);
var standardError = DrainAsync(application.StandardError, logWriter, request.AppId, WorkerLogStream.Stderr, CancellationToken.None);
var applicationExit = process.WaitForExitAsync();
var controlCommand = ReceiveControlCommandAsync(request.ControlPipeName);
while (await Task.WhenAny(applicationExit, controlCommand).ConfigureAwait(false) == controlCommand)
{
    var command = await controlCommand.ConfigureAwait(false);
    if (command.Limits is not null)
    {
        job.ApplyResourceLimits(command.Limits);
        controlCommand = ReceiveControlCommandAsync(request.ControlPipeName);
        continue;
    }

    await WriteStateAsync(ManagedProcessState.Stopping).ConfigureAwait(false);
    if (command.Kind == WorkerControlCommand.Graceful)
    {
        process.CloseMainWindow();
        if (await Task.WhenAny(applicationExit, Task.Delay(TimeSpan.FromSeconds(request.GracefulStopTimeoutSeconds))).ConfigureAwait(false) != applicationExit)
        {
            job.Terminate(1);
        }
    }
    else
    {
        job.Terminate(1);
    }

    break;
}

await applicationExit.ConfigureAwait(false);
await Task.WhenAll(standardOutput, standardError).ConfigureAwait(false);
await WriteStateAsync(ManagedProcessState.Stopped, process.ExitCode).ConfigureAwait(false);
return process.ExitCode;

Task WriteStateAsync(ManagedProcessState state, int? exitCode = null) =>
    WindowsWorkerStateFile.WriteAsync(
        request.StateFilePath,
        new WindowsWorkerState(request.AppId, Environment.ProcessId, process.Id, state, DateTimeOffset.UtcNow, exitCode, request.GracefulStopTimeoutSeconds, request.ControlPipeName),
        CancellationToken.None);

async Task<WorkerControlRequest> ReceiveControlCommandAsync(string pipeName)
{
    while (true)
    {
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.WaitForConnectionAsync().ConfigureAwait(false);
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        var command = ParseControlRequest(await reader.ReadLineAsync().ConfigureAwait(false));
        if (command?.Kind == WorkerControlCommand.Metrics)
        {
            await writer.WriteLineAsync($"metrics {ToNanoseconds(process.TotalProcessorTime)} {process.WorkingSet64}").ConfigureAwait(false);
            continue;
        }

        await writer.WriteLineAsync(command is null ? "rejected" : "accepted").ConfigureAwait(false);
        if (command is not null)
        {
            return command;
        }
    }
}

static long ToNanoseconds(TimeSpan duration) => checked(duration.Ticks * 100L);

static WorkerControlRequest? ParseControlRequest(string? value)
{
    if (value == "graceful")
    {
        return new WorkerControlRequest(WorkerControlCommand.Graceful);
    }

    if (value == "force")
    {
        return new WorkerControlRequest(WorkerControlCommand.Force);
    }

    if (value == "metrics")
    {
        return new WorkerControlRequest(WorkerControlCommand.Metrics);
    }

    var fields = value?.Split(' ', StringSplitOptions.None);
    if (fields is not ["limits", var cpu, var memory] || !TryParseLimit(cpu, 100, out var cpuLimit) || !TryParseLimit(memory, int.MaxValue, out var memoryLimit))
    {
        return null;
    }

    return new WorkerControlRequest(WorkerControlCommand.Limits, new ResourceLimits(cpuLimit, memoryLimit));
}

static bool TryParseLimit(string value, int maximum, out int? limit)
{
    limit = null;
    if (value == "-")
    {
        return true;
    }

    if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed is < 1 || parsed > maximum)
    {
        return false;
    }

    limit = parsed;
    return true;
}

static void TryDeleteLaunchRequest(string requestPath)
{
    try
    {
        File.Delete(requestPath);
    }
    catch (IOException exception)
    {
        Console.Error.WriteLine($"Unable to delete worker launch request: {exception.Message}");
    }
    catch (UnauthorizedAccessException exception)
    {
        Console.Error.WriteLine($"Unable to delete worker launch request: {exception.Message}");
    }
}

static bool IsValidConstraints(WindowsWorkerLaunchRequest request)
{
    var limits = request.ResourceLimits;
    return request.GracefulStopTimeoutSeconds is >= 1 and <= 3600 &&
        (limits?.CpuLimitPercent is not int cpuLimitPercent || cpuLimitPercent is >= 1 and <= 100) &&
        (limits?.MemoryLimitMb is not int memoryLimitMb || memoryLimitMb >= 1);
}

static bool IsValidControlPipeName(string pipeName) =>
    pipeName.Length is >= 32 and <= 256 &&
    pipeName.StartsWith("netpanel-worker-", StringComparison.Ordinal) &&
    pipeName.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

static async Task DrainAsync(StreamReader reader, BoundedWindowsWorkerLogWriter logWriter, string appId, WorkerLogStream stream, CancellationToken cancellationToken)
{
    while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
    {
        logWriter.Write(appId, stream, line);
    }
}

enum WorkerControlCommand
{
    Graceful,
    Force,
    Limits,
    Metrics,
}

sealed record WorkerControlRequest(WorkerControlCommand Kind, ResourceLimits? Limits = null);
