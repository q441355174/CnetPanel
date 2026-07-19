using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed class HighRiskOperationConfirmationService(TimeProvider timeProvider)
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(2);
    private readonly ConcurrentDictionary<string, Confirmation> confirmations = new(StringComparer.Ordinal);

    public HighRiskConfirmationIssue Issue(Netpanel.HighRiskOperation operation, string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        PruneExpired();

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var expiresAt = timeProvider.GetUtcNow().Add(TokenLifetime);
        confirmations[token] = new Confirmation(operation, HashTarget(target), expiresAt);
        return new HighRiskConfirmationIssue(token, expiresAt);
    }

    public void Consume(Netpanel.HighRiskOperation operation, string target, string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (!confirmations.TryRemove(token, out var confirmation) ||
            confirmation.ExpiresAtUtc <= timeProvider.GetUtcNow() ||
            confirmation.Operation != operation ||
            !CryptographicOperations.FixedTimeEquals(confirmation.TargetHash, HashTarget(target)))
        {
            throw new HighRiskConfirmationRequiredException();
        }
    }

    private void PruneExpired()
    {
        var now = timeProvider.GetUtcNow();
        foreach (var pair in confirmations.Where(pair => pair.Value.ExpiresAtUtc <= now))
        {
            confirmations.TryRemove(pair.Key, out _);
        }
    }

    private static byte[] HashTarget(string target) => SHA256.HashData(Encoding.UTF8.GetBytes(target));

    private sealed record Confirmation(Netpanel.HighRiskOperation Operation, byte[] TargetHash, DateTimeOffset ExpiresAtUtc);
}

public sealed record HighRiskConfirmationIssue(string Token, DateTimeOffset ExpiresAtUtc);

public sealed class HighRiskConfirmationRequiredException : InvalidOperationException
{
    public HighRiskConfirmationRequiredException()
        : base("A valid confirmation token is required for this operation.")
    {
    }
}
