using System.Text.RegularExpressions;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record DotnetInstallation(string Name, string Version, string InstallRoot, Netpanel.DotnetSource Source);

public sealed class DotnetInventoryService
{
    private static readonly Regex RuntimeLine = new(@"^(?<name>[^\[]+)\s+(?<version>[^\s]+)\s+\[(?<path>.+)\]$", RegexOptions.Compiled);

    public async Task<(IReadOnlyList<DotnetInstallation> Runtimes, IReadOnlyList<DotnetInstallation> Sdks)> ListAsync(CancellationToken cancellationToken)
    {
        var runtimes = await RunAndParseAsync("--list-runtimes", cancellationToken).ConfigureAwait(false);
        var sdks = await RunAndParseAsync("--list-sdks", cancellationToken).ConfigureAwait(false);
        return (runtimes, sdks);
    }

    private static async Task<IReadOnlyList<DotnetInstallation>> RunAndParseAsync(string argument, CancellationToken cancellationToken)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo("dotnet", argument)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = System.Diagnostics.Process.Start(startInfo);
        if (process is null)
        {
            return [];
        }

        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            return [];
        }

        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ParseLine)
            .Where(item => item is not null)
            .Cast<DotnetInstallation>()
            .ToArray();
    }

    private static DotnetInstallation? ParseLine(string line)
    {
        var match = RuntimeLine.Match(line);
        if (!match.Success)
        {
            return null;
        }

        var path = match.Groups["path"].Value;
        return new DotnetInstallation(
            match.Groups["name"].Value.Trim(),
            match.Groups["version"].Value.Trim(),
            path,
            path.Contains(".dotnet", StringComparison.OrdinalIgnoreCase) ? Netpanel.DotnetSource.Script : Netpanel.DotnetSource.PackageManager);
    }
}
