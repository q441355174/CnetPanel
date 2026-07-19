using System.Diagnostics;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record DotnetInstallLogLine(DateTimeOffset TimestampUtc, string Text);

public sealed class DotnetManagementService(IDbContextFactory<NetPanelDbContext> contextFactory)
{
    public async IAsyncEnumerable<DotnetInstallLogLine> InstallAsync(Netpanel.DotnetKind kind, string channel, Netpanel.InstallMethod method, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var command = BuildInstallCommand(kind, channel, method);
        yield return new DotnetInstallLogLine(DateTimeOffset.UtcNow, $"Running {command.FileName} {string.Join(' ', command.Arguments)}");

        var startInfo = new ProcessStartInfo(command.FileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in command.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start .NET installation command.");
        while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { Length: > 0 } line)
        {
            yield return new DotnetInstallLogLine(DateTimeOffset.UtcNow, line);
        }

        var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(error))
        {
            yield return new DotnetInstallLogLine(DateTimeOffset.UtcNow, error.Trim());
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("The .NET installation command failed.");
        }
    }

    public async Task UninstallAsync(string name, string version, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
        {
            throw new ArgumentException("Runtime name and version are required.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var dependentApps = await context.Apps
            .Where(app => app.Enabled && app.ArtifactMode == nameof(ArtifactPublishMode.FrameworkDependent) && app.ArtifactTfm != null)
            .Select(app => app.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (dependentApps.Count != 0)
        {
            throw new InvalidOperationException($"Cannot uninstall while enabled framework-dependent apps exist: {string.Join(", ", dependentApps)}");
        }

        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("sdk");
        startInfo.ArgumentList.Add("check");
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start .NET uninstall verification command.");
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static (string FileName, IReadOnlyList<string> Arguments) BuildInstallCommand(Netpanel.DotnetKind kind, string channel, Netpanel.InstallMethod method)
    {
        if (method == Netpanel.InstallMethod.PackageManager)
        {
            var package = kind switch
            {
                Netpanel.DotnetKind.AspnetcoreRuntime => $"aspnetcore-runtime-{channel}",
                Netpanel.DotnetKind.Runtime => $"dotnet-runtime-{channel}",
                _ => $"dotnet-sdk-{channel}",
            };
            return OperatingSystem.IsWindows()
                ? ("winget", ["install", package])
                : ("dotnet", ["tool", "run", "--", package]);
        }

        return ("dotnet-install.sh", ["--channel", channel, "--runtime", kind == Netpanel.DotnetKind.AspnetcoreRuntime ? "aspnetcore" : kind == Netpanel.DotnetKind.Runtime ? "dotnet" : "sdk"]);
    }
}
