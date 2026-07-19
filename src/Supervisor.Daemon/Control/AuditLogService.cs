using System.Net;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed class AuditLogService(IDbContextFactory<NetPanelDbContext> contextFactory)
{
    public async Task RecordAsync(string actor, string action, Guid? appId, string detail, string? sourceIp, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);
        if (detail.Contains("secret", StringComparison.OrdinalIgnoreCase) || detail.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Audit details must not contain secret-related content.", nameof(detail));
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        context.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            UserId = actor,
            Action = action,
            TargetAppId = appId?.ToString("D"),
            Detail = detail,
            SourceIp = NormalizeSourceIp(sourceIp),
            TimestampUtc = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AuditLogPage> ListAsync(int pageSize, DateTimeOffset? before, Guid? beforeId, string? action, CancellationToken cancellationToken)
    {
        if (pageSize is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        }

        if (beforeId is not null && before is null)
        {
            throw new ArgumentException("An audit cursor ID requires a cursor timestamp.", nameof(beforeId));
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var query = context.AuditLogs.AsQueryable();
        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(entry => entry.Action == action);
        }

        var entries = (await query.ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(entry => before is null || (beforeId is null
                ? entry.TimestampUtc < before
                : entry.TimestampUtc < before || entry.TimestampUtc == before && entry.Id.CompareTo(beforeId.Value) < 0))
            .OrderByDescending(entry => entry.TimestampUtc)
            .ThenByDescending(entry => entry.Id)
            .Take(pageSize + 1)
            .ToList();
        var hasMore = entries.Count > pageSize;
        return new AuditLogPage(entries.Take(pageSize).Select(entry => new AuditLogView(
            entry.Id,
            entry.UserId,
            entry.Action,
            entry.TargetAppId,
            entry.Detail,
            entry.TimestampUtc,
            entry.SourceIp)).ToArray(), hasMore);
    }

    public static string GetActor(Grpc.Core.ServerCallContext context) =>
        context.RequestHeaders.GetValue("x-netpanel-actor") is { Length: > 0 } actor ? actor : "web-panel";

    public static string? GetSourceIp(Grpc.Core.ServerCallContext context) =>
        context.RequestHeaders.GetValue("x-netpanel-source-ip") is { Length: > 0 } sourceIp ? NormalizeSourceIp(sourceIp) : null;

    private static string? NormalizeSourceIp(string? sourceIp)
    {
        if (string.IsNullOrWhiteSpace(sourceIp))
        {
            return null;
        }

        if (!IPAddress.TryParse(sourceIp, out var address))
        {
            return null;
        }

        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4().ToString() : address.ToString();
    }
}

public sealed record AuditLogView(Guid Id, string UserId, string Action, string? TargetAppId, string Detail, DateTimeOffset TimestampUtc, string? SourceIp);
public sealed record AuditLogPage(IReadOnlyList<AuditLogView> Entries, bool HasMore);
