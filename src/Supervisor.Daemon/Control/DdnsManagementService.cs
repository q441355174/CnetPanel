using System.Text.Json;
using CnetPanel.Supervisor.Daemon.Data;
using CnetPanel.Supervisor.Daemon.Domain;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed class DdnsManagementService(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    ISecretProtector secretProtector,
    DdnsSyncService? ddnsSyncService = null)
{
    public async Task<(IReadOnlyList<DnsProvider> Providers, IReadOnlyList<DdnsRecord> Records)> ListAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var providers = await context.DnsProviders.AsNoTracking().OrderBy(provider => provider.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
        var records = await context.DdnsRecords.AsNoTracking().OrderBy(record => record.Domain).ThenBy(record => record.ResourceRecord).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (providers, records);
    }

    public async Task<PublicIpDetection> DetectAsync(CancellationToken cancellationToken) =>
        ddnsSyncService is null
            ? new PublicIpDetection(null, null)
            : await ddnsSyncService.DetectAsync(cancellationToken).ConfigureAwait(false);

    public async Task<DnsProvider> UpsertProviderAsync(DnsProviderType type, string name, string credentials, long expectedVersion, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || string.IsNullOrWhiteSpace(credentials) || credentials.Length > 8192)
        {
            throw new DomainValidationException("DNS provider configuration is invalid.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var provider = await context.DnsProviders.SingleOrDefaultAsync(candidate => candidate.Name == name, cancellationToken).ConfigureAwait(false);
        if (provider is null)
        {
            provider = new DnsProvider { Id = Guid.NewGuid(), Name = name, Type = type, Version = 1 };
            context.DnsProviders.Add(provider);
        }
        else if (provider.Version != expectedVersion)
        {
            throw new VersionConflictException("DNS provider was changed by another request.");
        }
        else
        {
            provider.Version++;
            provider.Type = type;
        }

        provider.EncryptedCredentials = secretProtector.Protect(credentials);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return provider;
    }

    public async Task DeleteProviderAsync(Guid providerId, long expectedVersion, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var provider = await context.DnsProviders.SingleOrDefaultAsync(candidate => candidate.Id == providerId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("DNS provider was not found.");
        if (provider.Version != expectedVersion)
        {
            throw new VersionConflictException("DNS provider was changed by another request.");
        }

        context.DnsProviders.Remove(provider);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<DdnsRecord> UpsertRecordAsync(DdnsRecordModel model, long expectedVersion, CancellationToken cancellationToken)
    {
        ValidateRecord(model);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        if (!await context.DnsProviders.AnyAsync(provider => provider.Id == model.ProviderId, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainValidationException("DNS provider was not found.");
        }

        var record = await context.DdnsRecords.SingleOrDefaultAsync(candidate => candidate.Id == model.Id, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            record = new DdnsRecord { Id = model.Id == Guid.Empty ? Guid.NewGuid() : model.Id, Version = 1 };
            context.DdnsRecords.Add(record);
        }
        else if (record.Version != expectedVersion)
        {
            throw new VersionConflictException("DDNS record was changed by another request.");
        }
        else
        {
            record.Version++;
        }

        record.ProviderId = model.ProviderId;
        record.Domain = model.Domain;
        record.ResourceRecord = model.ResourceRecord;
        record.TypesJson = JsonSerializer.Serialize(model.Types);
        record.Ttl = model.Ttl;
        record.Enabled = model.Enabled;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return record;
    }

    public async Task DeleteRecordAsync(Guid recordId, long expectedVersion, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var record = await context.DdnsRecords.SingleOrDefaultAsync(candidate => candidate.Id == recordId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("DDNS record was not found.");
        if (record.Version != expectedVersion)
        {
            throw new VersionConflictException("DDNS record was changed by another request.");
        }

        context.DdnsRecords.Remove(record);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateRecord(DdnsRecordModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.ProviderId == Guid.Empty || string.IsNullOrWhiteSpace(model.Domain) || model.Domain.Length > 253 ||
            string.IsNullOrWhiteSpace(model.ResourceRecord) || model.ResourceRecord.Length > 253 || model.Ttl is < 60 or > 86400 ||
            model.Types.Count == 0 || model.Types.Distinct().Count() != model.Types.Count)
        {
            throw new DomainValidationException("DDNS record configuration is invalid.");
        }
    }

    public async Task<bool> TriggerSyncAsync(Guid recordId, CancellationToken cancellationToken)
    {
        var syncService = ddnsSyncService ?? throw new InvalidOperationException("DDNS synchronization is not configured.");
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var record = await context.DdnsRecords.Include(candidate => candidate.Provider).SingleOrDefaultAsync(candidate => candidate.Id == recordId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("DDNS record was not found.");
        if (!record.Enabled)
        {
            record.LastUpdatedAtUtc = DateTimeOffset.UtcNow;
            record.LastStatus = "Disabled";
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        var types = JsonSerializer.Deserialize<Netpanel.DnsRecordType[]>(record.TypesJson) ?? [];
        var updated = false;
        foreach (var type in types)
        {
            var request = new DdnsSyncRequest(record.Domain, record.ResourceRecord, type == Netpanel.DnsRecordType.Aaaa ? Control.DnsRecordType.Aaaa : Control.DnsRecordType.A, record.Ttl);
            var previousAddress = type == Netpanel.DnsRecordType.Aaaa ? record.LastIpv6 : record.LastIpv4;
            var changed = await syncService.SynchronizeAsync(request, previousAddress, cancellationToken).ConfigureAwait(false);
            updated |= changed;
            if (changed)
            {
                var detected = await syncService.DetectAsync(cancellationToken).ConfigureAwait(false);
                if (type == Netpanel.DnsRecordType.Aaaa)
                {
                    record.LastIpv6 = detected.IPv6?.ToString();
                }
                else
                {
                    record.LastIpv4 = detected.IPv4?.ToString();
                }
            }
        }

        record.LastUpdatedAtUtc = DateTimeOffset.UtcNow;
        record.LastStatus = updated ? "Updated" : "No change";
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return updated;
    }
}

public sealed record DdnsRecordModel(Guid Id, Guid ProviderId, string Domain, string ResourceRecord, IReadOnlyList<Netpanel.DnsRecordType> Types, int Ttl, bool Enabled);
