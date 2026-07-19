using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using CnetPanel.Shared.Platform;

namespace CnetPanel.Platform.Windows;

public sealed class WindowsPlatformAdapter : IPlatformAdapter
{
    private const int MaximumLogEntries = 500;
    private readonly IWindowsWorkerLauncher workerLauncher;
    private readonly IWindowsProcessInspector processInspector;
    private readonly IWindowsEventLogReader eventLogReader;
    private readonly IWindowsAppIdentityManager identityManager;
    private readonly IWindowsFirewallManager firewallManager;
    private readonly ConcurrentDictionary<string, WindowsCpuUsageCalculator> cpuUsageCalculators = new(StringComparer.Ordinal);
    private readonly string stateDirectory;

    public WindowsPlatformAdapter()
        : this(new ProcessWindowsWorkerLauncher(Path.Combine(AppContext.BaseDirectory, "Worker.Windows.exe")), DefaultStateDirectory(), new ProcessWindowsProcessInspector(), new ApplicationEventLogReader(), new WindowsAppIdentityManager(), new NetshWindowsFirewallManager())
    {
    }

    public WindowsPlatformAdapter(IWindowsWorkerLauncher workerLauncher, string stateDirectory)
        : this(workerLauncher, stateDirectory, new ProcessWindowsProcessInspector(), new ApplicationEventLogReader(), new WindowsAppIdentityManager())
    {
    }

    public WindowsPlatformAdapter(IWindowsWorkerLauncher workerLauncher, string stateDirectory, IWindowsAppIdentityManager identityManager)
        : this(workerLauncher, stateDirectory, new ProcessWindowsProcessInspector(), new ApplicationEventLogReader(), identityManager)
    {
    }

    public WindowsPlatformAdapter(IWindowsWorkerLauncher workerLauncher, string stateDirectory, IWindowsProcessInspector processInspector)
        : this(workerLauncher, stateDirectory, processInspector, new ApplicationEventLogReader(), new WindowsAppIdentityManager())
    {
    }

    public WindowsPlatformAdapter(IWindowsWorkerLauncher workerLauncher, string stateDirectory, IWindowsProcessInspector processInspector, IWindowsAppIdentityManager identityManager)
        : this(workerLauncher, stateDirectory, processInspector, new ApplicationEventLogReader(), identityManager)
    {
    }

    public WindowsPlatformAdapter(IWindowsWorkerLauncher workerLauncher, string stateDirectory, IWindowsProcessInspector processInspector, IWindowsEventLogReader eventLogReader)
        : this(workerLauncher, stateDirectory, processInspector, eventLogReader, new WindowsAppIdentityManager())
    {
    }

    public WindowsPlatformAdapter(IWindowsWorkerLauncher workerLauncher, string stateDirectory, IWindowsProcessInspector processInspector, IWindowsEventLogReader eventLogReader, IWindowsAppIdentityManager identityManager, IWindowsFirewallManager? firewallManager = null)
    {
        this.workerLauncher = workerLauncher;
        this.stateDirectory = stateDirectory;
        this.processInspector = processInspector;
        this.eventLogReader = eventLogReader;
        this.identityManager = identityManager;
        this.firewallManager = firewallManager ?? new NetshWindowsFirewallManager();
    }

    public PlatformKind PlatformKind => PlatformKind.Windows;

    public async Task<ManagedProcess> StartAppAsync(AppLaunchSpec launchSpec, CancellationToken cancellationToken)
    {
        ValidateLaunchSpec(launchSpec);
        await identityManager.EnsureCreatedAsync(launchSpec.RunAsIdentity, cancellationToken).ConfigureAwait(false);
        await identityManager.GrantLaunchAccessAsync(launchSpec.RunAsIdentity, launchSpec.ExecutablePath, launchSpec.WorkingDirectory, cancellationToken).ConfigureAwait(false);
        var state = await workerLauncher.StartAsync(new WindowsWorkerLaunchRequest(
            launchSpec.AppId,
            launchSpec.ExecutablePath,
            launchSpec.Arguments,
            launchSpec.WorkingDirectory,
            launchSpec.RunAsIdentity,
            StateFileFor(launchSpec.AppId),
            ControlPipeNameFor(launchSpec.AppId),
            launchSpec.SecretEnvironmentFile,
            launchSpec.ResourceLimits,
            launchSpec.GracefulStopTimeoutSeconds), cancellationToken).ConfigureAwait(false);
        return ToManagedProcess(state);
    }

    public async Task StopAppAsync(string appId, StopMode stopMode, CancellationToken cancellationToken)
    {
        var state = await ReadRequiredStateAsync(appId, cancellationToken).ConfigureAwait(false);
        await workerLauncher.StopAsync(state, stopMode, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ManagedProcess>> QueryManagedAppsAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(stateDirectory))
        {
            return [];
        }

        var processes = new List<ManagedProcess>();
        foreach (var stateFile in Directory.EnumerateFiles(stateDirectory, "*.json"))
        {
            var state = await ReadVerifiedStateAsync(stateFile, cancellationToken).ConfigureAwait(false);
            if (state is not null)
            {
                processes.Add(ToManagedProcess(state));
            }
        }

        return processes;
    }

    public async IAsyncEnumerable<PlatformLogEntry> StreamLogsAsync(string appId, LogCursor cursor, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        _ = await ReadRequiredStateAsync(appId, cancellationToken).ConfigureAwait(false);
        foreach (var record in eventLogReader.ReadRecent(MaximumLogEntries)
                     .OrderBy(record => record.TimestampUtc)
                     .Where(record => WindowsWorkerEventLogParser.TryParse(record, appId, out _)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            WindowsWorkerEventLogParser.TryParse(record, appId, out var entry);
            yield return entry;
        }
    }

    public async Task<PlatformMetricSample> ReadMetricsAsync(string appId, CancellationToken cancellationToken)
    {
        var state = await ReadRequiredStateAsync(appId, cancellationToken).ConfigureAwait(false);
        if (state.State is not (ManagedProcessState.Starting or ManagedProcessState.Running))
        {
            throw new InvalidOperationException("Metrics can only be read from a running Windows worker.");
        }

        var sample = await workerLauncher.ReadMetricsAsync(state, cancellationToken).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        var calculator = cpuUsageCalculators.GetOrAdd(appId, static _ => new WindowsCpuUsageCalculator());
        return new PlatformMetricSample(now, calculator.Calculate(sample.CpuNanoseconds, now, Environment.ProcessorCount), sample.MemoryBytes);
    }

    public async Task ApplyResourceLimitsAsync(string appId, ResourceLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.CpuLimitPercent is <= 0 or > 100 || limits.MemoryLimitMb is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits));
        }

        var state = await ReadRequiredStateAsync(appId, cancellationToken).ConfigureAwait(false);
        if (state.State is not (ManagedProcessState.Starting or ManagedProcessState.Running))
        {
            throw new InvalidOperationException("Resource limits can only be updated for a running Windows worker.");
        }

        await workerLauncher.ApplyResourceLimitsAsync(state, limits, cancellationToken).ConfigureAwait(false);
    }

    public Task OpenFirewallPortAsync(FirewallRule rule, CancellationToken cancellationToken) =>
        firewallManager.OpenTcpPortAsync(rule, cancellationToken);

    public Task CreateRunAsIdentityAsync(AppIdentitySpec identitySpec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identitySpec);
        return identityManager.EnsureCreatedAsync(identitySpec.Name, cancellationToken);
    }

    private async Task<WindowsWorkerState> ReadRequiredStateAsync(string appId, CancellationToken cancellationToken) =>
        await ReadVerifiedStateAsync(StateFileFor(appId), cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("Windows worker state was not found.");

    private async Task<WindowsWorkerState?> ReadVerifiedStateAsync(string stateFile, CancellationToken cancellationToken)
    {
        WindowsWorkerState? state;
        try
        {
            state = await WindowsWorkerStateFile.ReadAsync(stateFile, cancellationToken).ConfigureAwait(false);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        if (state is null || !IsStateFileValid(stateFile, state))
        {
            return null;
        }

        if ((state.State is ManagedProcessState.Starting or ManagedProcessState.Running or ManagedProcessState.Stopping) &&
            (!processInspector.IsRunning(state.WorkerProcessId) || !processInspector.IsRunning(state.ApplicationProcessId)))
        {
            state = state with { State = ManagedProcessState.Failed, ExitCode = 1 };
            await WindowsWorkerStateFile.WriteAsync(stateFile, state, cancellationToken).ConfigureAwait(false);
        }

        return state;
    }

    private static bool IsStateFileValid(string stateFile, WindowsWorkerState state) =>
        string.Equals(Path.GetFileNameWithoutExtension(stateFile), state.AppId, StringComparison.Ordinal) &&
        IsValidAppId(state.AppId) &&
        state.WorkerProcessId > 0 &&
        state.ApplicationProcessId > 0 &&
        state.StartedAtUtc != default &&
        (state.State is ManagedProcessState.Stopped or ManagedProcessState.Failed || IsValidControlPipeName(state.ControlPipeName));

    private static bool IsValidControlPipeName(string? pipeName) =>
        pipeName is { Length: >= 32 and <= 256 } &&
        pipeName.StartsWith("netpanel-worker-", StringComparison.Ordinal) &&
        pipeName.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

    private static bool IsValidAppId(string appId) =>
        !string.IsNullOrWhiteSpace(appId) && appId.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

    private ManagedProcess ToManagedProcess(WindowsWorkerState state) =>
        new(state.AppId, $"netpanel-worker-{state.AppId}.exe", state.ApplicationProcessId, state.State, state.StartedAtUtc);

    private string StateFileFor(string appId)
    {
        ValidateAppId(appId);
        return Path.Combine(stateDirectory, $"{appId}.json");
    }

    private static string ControlPipeNameFor(string appId)
    {
        ValidateAppId(appId);
        return $"netpanel-worker-{appId}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(16))}";
    }

    private static void ValidateLaunchSpec(AppLaunchSpec launchSpec)
    {
        ArgumentNullException.ThrowIfNull(launchSpec);
        ValidateAppId(launchSpec.AppId);
        if (!Path.IsPathFullyQualified(launchSpec.ExecutablePath) || !Path.IsPathFullyQualified(launchSpec.WorkingDirectory) || !WindowsRunAsIdentity.IsValidAppUser(launchSpec.RunAsIdentity))
        {
            throw new ArgumentException("Windows launch specifications require absolute paths and a pre-created NetPanel app identity.", nameof(launchSpec));
        }
    }

    private static void ValidateAppId(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId) || appId.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
        {
            throw new ArgumentException("App ID must contain only ASCII letters, digits, and hyphens.", nameof(appId));
        }
    }

    private static string DefaultStateDirectory() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetPanel", "run", "workers");
}

public interface IWindowsProcessInspector
{
    bool IsRunning(int processId);
}

public sealed class ProcessWindowsProcessInspector : IWindowsProcessInspector
{
    public bool IsRunning(int processId)
    {
        if (processId < 1)
        {
            return false;
        }

        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
