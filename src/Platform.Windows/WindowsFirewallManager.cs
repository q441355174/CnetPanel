using System.Diagnostics;
using CnetPanel.Shared.Platform;

namespace CnetPanel.Platform.Windows;

public interface IWindowsFirewallManager
{
    Task OpenTcpPortAsync(FirewallRule rule, CancellationToken cancellationToken);
}

public sealed class NetshWindowsFirewallManager : IWindowsFirewallManager
{
    public async Task OpenTcpPortAsync(FirewallRule rule, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows Firewall requires Windows.");
        }

        rule.Validate();
        var addresses = rule.AllowIpv4 && rule.AllowIpv6 ? "any" : rule.AllowIpv4 ? "0.0.0.0/0" : "::/0";
        var startInfo = new ProcessStartInfo
        {
            FileName = "netsh",
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        startInfo.ArgumentList.Add("advfirewall");
        startInfo.ArgumentList.Add("firewall");
        startInfo.ArgumentList.Add("add");
        startInfo.ArgumentList.Add("rule");
        startInfo.ArgumentList.Add($"name=NetPanel TCP {rule.Port}");
        startInfo.ArgumentList.Add("dir=in");
        startInfo.ArgumentList.Add("action=allow");
        startInfo.ArgumentList.Add("protocol=TCP");
        startInfo.ArgumentList.Add($"localport={rule.Port}");
        startInfo.ArgumentList.Add($"remoteip={addresses}");
        startInfo.ArgumentList.Add("profile=any");

        using var process = Process.Start(startInfo) ?? throw new WindowsPlatformException("Failed to start Windows Firewall management.");
        var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new WindowsPlatformException($"Opening TCP firewall port failed: {error.Trim()}");
        }
    }
}
