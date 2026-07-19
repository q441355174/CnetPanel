using System.Net;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed class LoginSecurityService(IDbContextFactory<NetPanelDbContext> contextFactory)
{
    private const int MaximumFailures = 5;
    private static readonly TimeSpan LockoutWindow = TimeSpan.FromMinutes(15);

    public async Task<LoginCheck> CheckAsync(string username, string sourceIp, CancellationToken cancellationToken)
    {
        Validate(username, sourceIp);
        sourceIp = NormalizeSourceIp(sourceIp);
        var now = DateTimeOffset.UtcNow;
        var cutoff = now - LockoutWindow;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var failures = (await context.LoginAttempts
            .Where(attempt => attempt.Username == username && attempt.SourceIp == sourceIp && !attempt.Success)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .Where(attempt => attempt.TimestampUtc >= cutoff)
            .OrderBy(attempt => attempt.TimestampUtc)
            .ToList();
        if (failures.Count < MaximumFailures)
        {
            return new LoginCheck(true, TimeSpan.Zero);
        }

        var retryAfter = failures[^1].TimestampUtc + LockoutWindow - now;
        return new LoginCheck(false, retryAfter > TimeSpan.Zero ? retryAfter : TimeSpan.Zero);
    }

    public async Task RecordAsync(string username, string sourceIp, bool success, CancellationToken cancellationToken)
    {
        Validate(username, sourceIp);
        sourceIp = NormalizeSourceIp(sourceIp);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        context.LoginAttempts.Add(new LoginAttempt
        {
            Id = Guid.NewGuid(),
            Username = username,
            SourceIp = sourceIp,
            Success = success,
            TimestampUtc = DateTimeOffset.UtcNow,
        });
        context.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            UserId = username,
            Action = success ? "LoginSucceeded" : "LoginFailed",
            Detail = success ? "Panel login succeeded." : "Panel login failed.",
            SourceIp = sourceIp,
            TimestampUtc = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public static string NormalizeSourceIp(string value)
    {
        if (!IPAddress.TryParse(value, out var address))
        {
            throw new ArgumentException("Source IP address is invalid.", nameof(value));
        }

        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4().ToString() : address.ToString();
    }

    private static void Validate(string username, string sourceIp)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > 256)
        {
            throw new ArgumentException("Username is invalid.", nameof(username));
        }

        _ = NormalizeSourceIp(sourceIp);
    }
}

public sealed record LoginCheck(bool Allowed, TimeSpan RetryAfter);
