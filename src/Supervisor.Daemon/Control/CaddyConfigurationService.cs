using System.Diagnostics;
using System.Text;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public interface ICaddyCommandRunner
{
    Task<CaddyCommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

public sealed record CaddyCommandResult(int ExitCode, string StandardError)
{
    public void EnsureSuccess(string operation)
    {
        if (ExitCode != 0)
        {
            throw new CaddyConfigurationException($"Caddy {operation} failed: {StandardError.Trim()}");
        }
    }
}

public sealed class ProcessCaddyCommandRunner(string caddyExecutablePath) : ICaddyCommandRunner
{
    public async Task<CaddyCommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(caddyExecutablePath)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new CaddyConfigurationException("Failed to start Caddy.");
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return new CaddyCommandResult(process.ExitCode, await standardError.ConfigureAwait(false));
    }
}

public sealed class CaddyConfigurationService(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    ICaddyCommandRunner commandRunner,
    CaddyConfigurationOptions options)
{
    private readonly SemaphoreSlim publishLock = new(1, 1);

    public async Task PublishAsync(CancellationToken cancellationToken)
    {
        await publishLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var configuration = await GenerateConfigurationAsync(cancellationToken).ConfigureAwait(false);
            await PublishAtomicallyAsync(configuration, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            publishLock.Release();
        }
    }

    public async Task<string> GenerateConfigurationAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var websites = await context.Apps.AsNoTracking()
            .Include(app => app.Domains)
            .Include(app => app.RuntimeState)
            .Where(app => app.Type == ManagedAppType.Website && app.Enabled)
            .OrderBy(app => app.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var configuration = new StringBuilder();
        foreach (var app in websites)
        {
            var isReady = app.RuntimeState?.LastState == RuntimeState.Running;
            foreach (var domain in app.Domains.OrderBy(domain => domain.Domain, StringComparer.Ordinal))
            {
                AppendSite(configuration, domain.Domain, app.UpstreamTarget, isReady, app.UnavailableRouteMode, app.EnableHttps);
            }
        }

        return configuration.ToString();
    }

    private async Task PublishAtomicallyAsync(string configuration, CancellationToken cancellationToken)
    {
        var configurationPath = Path.GetFullPath(options.ConfigurationPath);
        var directory = Path.GetDirectoryName(configurationPath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = configurationPath + ".tmp";
        var backupPath = configurationPath + ".last-known-good";
        await File.WriteAllTextAsync(temporaryPath, configuration, Encoding.UTF8, cancellationToken).ConfigureAwait(false);

        try
        {
            (await commandRunner.RunAsync(["validate", "--config", temporaryPath], cancellationToken).ConfigureAwait(false)).EnsureSuccess("validation");
            if (File.Exists(configurationPath))
            {
                File.Copy(configurationPath, backupPath, overwrite: true);
            }

            File.Move(temporaryPath, configurationPath, overwrite: true);
            (await commandRunner.RunAsync(["reload", "--config", configurationPath], cancellationToken).ConfigureAwait(false)).EnsureSuccess("reload");
        }
        catch
        {
            if (File.Exists(backupPath))
            {
                File.Copy(backupPath, configurationPath, overwrite: true);
                await commandRunner.RunAsync(["reload", "--config", configurationPath], CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static void AppendSite(StringBuilder configuration, string domain, string upstream, bool isReady, UnavailableRouteMode unavailableRouteMode, bool enableHttps)
    {
        if (!IsValidFqdn(domain) || !IsExplicitLoopbackUpstream(upstream))
        {
            throw new CaddyConfigurationException("Website route contains invalid domain or upstream data.");
        }

        if (!isReady && unavailableRouteMode == UnavailableRouteMode.Disabled)
        {
            return;
        }

        // Local acceptance and non-public hosts can disable automatic HTTPS.
        if (!enableHttps)
        {
            configuration.Append("http://");
        }

        configuration.Append(domain).AppendLine(" {");
        if (isReady)
        {
            configuration.Append("    reverse_proxy ").Append(upstream).AppendLine();
        }
        else
        {
            configuration.AppendLine("    respond \"Service unavailable\" 503");
        }

        configuration.AppendLine("}");
    }

    private static bool IsValidFqdn(string domain) =>
        domain.Length is > 0 and <= 253 && !domain.EndsWith(".", StringComparison.Ordinal) &&
        domain.Split('.').All(label => label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-' && label.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'));

    private static bool IsExplicitLoopbackUpstream(string upstream) =>
        upstream.StartsWith("127.0.0.1:", StringComparison.Ordinal) || upstream.StartsWith("[::1]:", StringComparison.Ordinal);
}

public sealed record CaddyConfigurationOptions(string ConfigurationPath);
public sealed class CaddyConfigurationException(string message) : Exception(message);
