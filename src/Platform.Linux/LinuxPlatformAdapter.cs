using System.Globalization;
using System.Runtime.CompilerServices;
using CnetPanel.Shared.Platform;

namespace CnetPanel.Platform.Linux;

public sealed class LinuxPlatformAdapter : IPlatformAdapter
{
    private const string UnitPrefix = "netpanel-app-";
    private readonly ISystemCommandRunner commandRunner;
    private readonly Dictionary<string, ResourceLimits> resourceLimits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinuxCpuUsageCalculator> cpuUsageCalculators = new(StringComparer.Ordinal);

    public LinuxPlatformAdapter()
        : this(new ProcessSystemCommandRunner())
    {
    }

    public LinuxPlatformAdapter(ISystemCommandRunner commandRunner)
    {
        this.commandRunner = commandRunner;
    }

    public PlatformKind PlatformKind => PlatformKind.Linux;

    public async Task<ManagedProcess> StartAppAsync(AppLaunchSpec launchSpec, CancellationToken cancellationToken)
    {
        EnsureLinux();
        ValidateLaunchSpec(launchSpec);
        var unitName = UnitNameFor(launchSpec.AppId);
        var arguments = new List<string>
        {
            $"--unit={unitName}",
            "--collect",
            "--service-type=exec",
            $"--property=User={launchSpec.RunAsIdentity}",
            $"--property=WorkingDirectory={launchSpec.WorkingDirectory}",
            $"--property=TimeoutStopSec={launchSpec.GracefulStopTimeoutSeconds}s",
        };
        if (launchSpec.ResourceLimits?.CpuLimitPercent is int cpuLimitPercent)
        {
            arguments.Add($"--property=CPUQuota={cpuLimitPercent}%");
        }

        if (launchSpec.ResourceLimits?.MemoryLimitMb is int memoryLimitMb)
        {
            arguments.Add($"--property=MemoryMax={memoryLimitMb}M");
        }

        if (launchSpec.SecretEnvironmentFile is not null)
        {
            arguments.Add($"--property=EnvironmentFile={launchSpec.SecretEnvironmentFile}");
        }

        arguments.Add("--");
        arguments.Add(launchSpec.ExecutablePath);
        arguments.AddRange(launchSpec.Arguments);

        var result = await commandRunner.RunAsync("systemd-run", arguments, cancellationToken).ConfigureAwait(false);
        result.EnsureSuccess("Starting transient service");
        return await GetManagedProcessAsync(launchSpec.AppId, cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAppAsync(string appId, StopMode stopMode, CancellationToken cancellationToken)
    {
        EnsureLinux();
        ValidateAppId(appId);
        var arguments = stopMode == StopMode.Force
            ? new[] { "kill", "--kill-who=all", "--signal=SIGKILL", UnitNameFor(appId) }
            : new[] { "stop", UnitNameFor(appId) };
        var result = await commandRunner.RunAsync("systemctl", arguments, cancellationToken).ConfigureAwait(false);
        result.EnsureSuccess("Stopping transient service");
    }

    public async Task<IReadOnlyList<ManagedProcess>> QueryManagedAppsAsync(CancellationToken cancellationToken)
    {
        EnsureLinux();
        var result = await commandRunner.RunAsync(
            "systemctl",
            ["list-units", $"{UnitPrefix}*.service", "--all", "--no-legend", "--plain"],
            cancellationToken).ConfigureAwait(false);
        result.EnsureSuccess("Listing transient services");

        var appIds = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0])
            .Where(unit => unit.StartsWith(UnitPrefix, StringComparison.Ordinal) && unit.EndsWith(".service", StringComparison.Ordinal))
            .Select(unit => unit[UnitPrefix.Length..^".service".Length]);
        var processes = new List<ManagedProcess>();
        foreach (var appId in appIds)
        {
            processes.Add(await GetManagedProcessAsync(appId, cancellationToken).ConfigureAwait(false));
        }

        return processes;
    }

    public async IAsyncEnumerable<PlatformLogEntry> StreamLogsAsync(
        string appId,
        LogCursor cursor,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        EnsureLinux();
        ValidateAppId(appId);
        var arguments = new List<string> { "--no-pager", "--output=short-iso", $"--unit={UnitNameFor(appId)}" };
        if (!string.IsNullOrWhiteSpace(cursor.Value))
        {
            arguments.Add($"--cursor={cursor.Value}");
        }

        var result = await commandRunner.RunAsync("journalctl", arguments, cancellationToken).ConfigureAwait(false);
        result.EnsureSuccess("Reading service logs");
        foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = line.IndexOf(' ');
            var timestamp = separator > 0 && DateTimeOffset.TryParse(line[..separator], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedTimestamp)
                ? parsedTimestamp.ToUniversalTime()
                : DateTimeOffset.UtcNow;
            yield return new PlatformLogEntry(timestamp, line);
        }
    }

    public async Task<PlatformMetricSample> ReadMetricsAsync(string appId, CancellationToken cancellationToken)
    {
        EnsureLinux();
        ValidateAppId(appId);
        var result = await commandRunner.RunAsync(
            "systemctl",
            ["show", UnitNameFor(appId), "--property=MemoryCurrent", "--property=CPUUsageNSec", "--value"],
            cancellationToken).ConfigureAwait(false);
        result.EnsureSuccess("Reading service metrics");
        var values = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var memoryBytes = values.Length > 0 && long.TryParse(values[0], CultureInfo.InvariantCulture, out var parsedMemory) ? parsedMemory : 0;
        var now = DateTimeOffset.UtcNow;
        var cpuNanoseconds = values.Length > 1 && long.TryParse(values[1], CultureInfo.InvariantCulture, out var parsedCpu) ? parsedCpu : 0;
        var calculator = cpuUsageCalculators.TryGetValue(appId, out var existingCalculator)
            ? existingCalculator
            : cpuUsageCalculators[appId] = new LinuxCpuUsageCalculator();
        return new PlatformMetricSample(now, calculator.Calculate(cpuNanoseconds, now, Environment.ProcessorCount), memoryBytes);
    }

    public async Task ApplyResourceLimitsAsync(string appId, ResourceLimits limits, CancellationToken cancellationToken)
    {
        EnsureLinux();
        ValidateAppId(appId);
        ArgumentNullException.ThrowIfNull(limits);
        var arguments = new List<string> { "set-property", UnitNameFor(appId) };
        if (limits.CpuLimitPercent is int cpuLimitPercent)
        {
            if (cpuLimitPercent is < 1 or > 100)
            {
                throw new ArgumentOutOfRangeException(nameof(limits));
            }

            arguments.Add($"CPUQuota={cpuLimitPercent}%");
        }

        if (limits.MemoryLimitMb is int memoryLimitMb)
        {
            if (memoryLimitMb < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(limits));
            }

            arguments.Add($"MemoryMax={memoryLimitMb}M");
        }

        if (arguments.Count == 2)
        {
            return;
        }

        var result = await commandRunner.RunAsync("systemctl", arguments, cancellationToken).ConfigureAwait(false);
        result.EnsureSuccess("Applying service resource limits");
        resourceLimits[appId] = limits;
    }

    public async Task OpenFirewallPortAsync(FirewallRule rule, CancellationToken cancellationToken)
    {
        EnsureLinux();
        rule.Validate();
        var firewalldProbe = await commandRunner.RunAsync("firewall-cmd", ["--state"], cancellationToken).ConfigureAwait(false);
        if (firewalldProbe.ExitCode == 0)
        {
            if (rule.AllowIpv4)
            {
                (await commandRunner.RunAsync("firewall-cmd", [$"--add-port={rule.Port}/tcp", "--permanent"], cancellationToken).ConfigureAwait(false)).EnsureSuccess("Adding IPv4 firewall rule");
            }

            if (rule.AllowIpv6)
            {
                (await commandRunner.RunAsync("firewall-cmd", [$"--add-rich-rule=rule family=ipv6 port port={rule.Port} protocol=tcp accept", "--permanent"], cancellationToken).ConfigureAwait(false)).EnsureSuccess("Adding IPv6 firewall rule");
            }

            (await commandRunner.RunAsync("firewall-cmd", ["--reload"], cancellationToken).ConfigureAwait(false)).EnsureSuccess("Reloading firewall");
            return;
        }

        await OpenWithUfwAsync(rule, cancellationToken).ConfigureAwait(false);
    }

    public Task CreateRunAsIdentityAsync(AppIdentitySpec identitySpec, CancellationToken cancellationToken) =>
        Task.FromException(new NotSupportedException("Identity provisioning is installation-managed."));

    private async Task OpenWithUfwAsync(FirewallRule rule, CancellationToken cancellationToken)
    {
        var status = await commandRunner.RunAsync("ufw", ["status"], cancellationToken).ConfigureAwait(false);
        if (status.ExitCode != 0)
        {
            throw new PlatformNotSupportedException("No supported Linux firewall backend is active; configure firewalld or ufw first.");
        }

        if (rule.AllowIpv4)
        {
            (await commandRunner.RunAsync("ufw", ["allow", "in", "proto", "tcp", "to", "0.0.0.0/0", "port", rule.Port.ToString(CultureInfo.InvariantCulture)], cancellationToken).ConfigureAwait(false)).EnsureSuccess("Adding IPv4 firewall rule");
        }

        if (rule.AllowIpv6)
        {
            (await commandRunner.RunAsync("ufw", ["allow", "in", "proto", "tcp", "to", "::/0", "port", rule.Port.ToString(CultureInfo.InvariantCulture)], cancellationToken).ConfigureAwait(false)).EnsureSuccess("Adding IPv6 firewall rule");
        }
    }

    private async Task<ManagedProcess> GetManagedProcessAsync(string appId, CancellationToken cancellationToken)
    {
        var unitName = UnitNameFor(appId);
        var result = await commandRunner.RunAsync(
            "systemctl",
            ["show", unitName, "--property=ActiveState", "--property=MainPID", "--property=ActiveEnterTimestamp", "--value"],
            cancellationToken).ConfigureAwait(false);
        result.EnsureSuccess("Querying transient service");
        var values = result.StandardOutput.Split('\n', StringSplitOptions.TrimEntries);
        var activeState = values.ElementAtOrDefault(0) ?? "failed";
        var pid = int.TryParse(values.ElementAtOrDefault(1), CultureInfo.InvariantCulture, out var parsedPid) ? parsedPid : 0;
        var startedAt = DateTimeOffset.TryParse(values.ElementAtOrDefault(2), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedStartedAt) ? parsedStartedAt.ToUniversalTime() : DateTimeOffset.UtcNow;
        return new ManagedProcess(appId, unitName, pid, ToManagedState(activeState), startedAt);
    }

    private static ManagedProcessState ToManagedState(string activeState) => activeState switch
    {
        "active" => ManagedProcessState.Running,
        "activating" => ManagedProcessState.Starting,
        "deactivating" => ManagedProcessState.Stopping,
        "inactive" => ManagedProcessState.Stopped,
        _ => ManagedProcessState.Failed,
    };

    private static string UnitNameFor(string appId)
    {
        ValidateAppId(appId);
        return $"{UnitPrefix}{appId}.service";
    }

    private static void ValidateLaunchSpec(AppLaunchSpec launchSpec)
    {
        ArgumentNullException.ThrowIfNull(launchSpec);
        ValidateAppId(launchSpec.AppId);
        if (!IsAbsoluteUnixPath(launchSpec.ExecutablePath) || !IsAbsoluteUnixPath(launchSpec.WorkingDirectory) || launchSpec.SecretEnvironmentFile is not null && !IsAbsoluteUnixPath(launchSpec.SecretEnvironmentFile) || string.IsNullOrWhiteSpace(launchSpec.RunAsIdentity) || string.Equals(launchSpec.RunAsIdentity, "root", StringComparison.OrdinalIgnoreCase) || launchSpec.GracefulStopTimeoutSeconds is < 1 or > 3600 || launchSpec.ResourceLimits?.CpuLimitPercent is <= 0 or > 100 || launchSpec.ResourceLimits?.MemoryLimitMb <= 0)
        {
            throw new ArgumentException("Linux launch specifications require valid paths, limits, timeout, and a non-root identity.", nameof(launchSpec));
        }
    }

    private static bool IsAbsoluteUnixPath(string path) => path.StartsWith("/", StringComparison.Ordinal);

    private static void ValidateAppId(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId) || appId.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
        {
            throw new ArgumentException("App ID must contain only ASCII letters, digits, and hyphens.", nameof(appId));
        }
    }

    private static void EnsureLinux()
    {
    }
}
