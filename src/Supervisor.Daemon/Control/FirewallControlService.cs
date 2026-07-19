using CnetPanel.Shared.Platform;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed class FirewallControlService(IPlatformAdapter platformAdapter)
{
    public Task OpenAsync(FirewallRule rule, CancellationToken cancellationToken)
    {
        rule.Validate();
        return platformAdapter.OpenFirewallPortAsync(rule, cancellationToken);
    }

    public static string BuildConfirmationTarget(FirewallRule rule)
    {
        rule.Validate();
        return $"tcp:{rule.Port}:ipv4={rule.AllowIpv4}:ipv6={rule.AllowIpv6}";
    }
}
