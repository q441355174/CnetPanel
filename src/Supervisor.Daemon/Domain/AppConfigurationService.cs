using System.Collections.Concurrent;
using CnetPanel.Supervisor.Daemon.Data;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Domain;

public sealed class AppConfigurationService(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    AppConfigurationValidator validator,
    ISecretProtector secretProtector,
    IPortAvailabilityChecker portAvailabilityChecker)
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> appLocks = new();

    public async Task<ManagedApp> CreateAsync(AppConfiguration configuration, string actorId, string? sourceIp, CancellationToken cancellationToken)
    {
        validator.Validate(configuration);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await EnsurePortAvailableAsync(context, configuration.ListenPort, configuration.Id, cancellationToken).ConfigureAwait(false);
        var app = ToEntity(configuration, version: 1);
        context.Apps.Add(app);
        AddAudit(context, actorId, "AppCreated", app.Id, "Application configuration created.", sourceIp);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return app;
    }

    public async Task<ManagedApp?> GetAsync(Guid appId, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Apps.AsNoTracking()
            .Include(app => app.EnvironmentVariables)
            .Include(app => app.Domains)
            .Include(app => app.Secrets)
            .SingleOrDefaultAsync(app => app.Id == appId, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ManagedApp>> ListAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Apps.AsNoTracking()
            .Include(app => app.EnvironmentVariables)
            .Include(app => app.Domains)
            .OrderBy(app => app.Name)
            .ThenBy(app => app.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ManagedApp> UpdateAsync(AppConfiguration configuration, long expectedVersion, string actorId, string? sourceIp, CancellationToken cancellationToken)
    {
        validator.Validate(configuration);
        await using var heldLock = await AcquireLockAsync(configuration.Id, cancellationToken).ConfigureAwait(false);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var app = await context.Apps.Include(candidate => candidate.EnvironmentVariables).Include(candidate => candidate.Domains)
            .SingleOrDefaultAsync(candidate => candidate.Id == configuration.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("Application was not found.");

        EnsureVersion(app.Version, expectedVersion);
        if (app.ListenPort != configuration.ListenPort)
        {
            await EnsurePortAvailableAsync(context, configuration.ListenPort, app.Id, cancellationToken).ConfigureAwait(false);
        }

        ApplyConfiguration(app, configuration);
        app.Version++;
        AddAudit(context, actorId, "AppUpdated", app.Id, "Application configuration updated.", sourceIp);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return app;
    }

    public async Task DeleteAsync(Guid appId, long expectedVersion, string actorId, string? sourceIp, CancellationToken cancellationToken)
    {
        await using var heldLock = await AcquireLockAsync(appId, cancellationToken).ConfigureAwait(false);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var app = await context.Apps.SingleOrDefaultAsync(candidate => candidate.Id == appId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("Application was not found.");
        EnsureVersion(app.Version, expectedVersion);
        context.Apps.Remove(app);
        AddAudit(context, actorId, "AppDeleted", appId, "Application configuration deleted.", sourceIp);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReplaceSecretsAsync(Guid appId, long expectedVersion, IReadOnlyList<SecretValue> values, string actorId, string? sourceIp, CancellationToken cancellationToken)
    {
        if (values.Any(value => string.IsNullOrWhiteSpace(value.Name) || string.IsNullOrWhiteSpace(value.FileName) || value.Name.Length > 256 || value.FileName.Length > 256))
        {
            throw new DomainValidationException("Secret metadata is invalid.");
        }

        if (values.Select(value => value.Name).Distinct(StringComparer.Ordinal).Count() != values.Count)
        {
            throw new DomainValidationException("Secret names must be unique per application.");
        }

        await using var heldLock = await AcquireLockAsync(appId, cancellationToken).ConfigureAwait(false);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var app = await context.Apps.Include(candidate => candidate.Secrets).SingleOrDefaultAsync(candidate => candidate.Id == appId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("Application was not found.");
        EnsureVersion(app.Version, expectedVersion);

        context.AppSecrets.RemoveRange(app.Secrets);
        foreach (var value in values)
        {
            context.AppSecrets.Add(new AppSecret
            {
                Id = Guid.NewGuid(),
                AppId = appId,
                Name = value.Name,
                FileName = value.FileName,
                EncryptedValue = secretProtector.Protect(value.Value),
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var affected = await context.Apps.Where(candidate => candidate.Id == appId && candidate.Version == expectedVersion)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.Version, expectedVersion + 1), cancellationToken)
            .ConfigureAwait(false);
        if (affected != 1)
        {
            throw new VersionConflictException("Application configuration was changed by another request.");
        }

        AddAudit(context, actorId, "AppSecretsReplaced", appId, "Application secrets replaced.", sourceIp);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static ManagedApp ToEntity(AppConfiguration configuration, long version)
    {
        var app = new ManagedApp { Id = configuration.Id == Guid.Empty ? Guid.NewGuid() : configuration.Id, Version = version };
        ApplyConfiguration(app, configuration);
        return app;
    }

    private static void ApplyConfiguration(ManagedApp target, AppConfiguration source)
    {
        target.Name = source.Name;
        target.Type = source.Type;
        target.Enabled = source.Enabled;
        target.ExecPath = Path.GetFullPath(source.ExecPath);
        target.ArgumentsJson = System.Text.Json.JsonSerializer.Serialize(source.Arguments);
        target.WorkingDirectory = Path.GetFullPath(source.WorkingDirectory);
        target.RunAsUser = source.RunAsUser;
        target.ListenPort = source.ListenPort;
        target.UpstreamTarget = source.UpstreamTarget;
        target.RestartPolicy = source.RestartPolicy;
        target.MaxRestarts = source.MaxRestarts;
        target.RestartBackoffBaseMs = source.RestartBackoffBaseMs;
        target.RestartBackoffMaxMs = source.RestartBackoffMaxMs;
        target.GracefulStopTimeoutSec = source.GracefulStopTimeoutSec;
        target.AspNetCoreEnvironment = source.AspNetCoreEnvironment;
        target.HealthCheckUrl = source.HealthCheckUrl;
        target.HealthCheckIntervalSec = source.HealthCheckIntervalSec;
        target.ReadinessFailureThreshold = source.ReadinessFailureThreshold;
        target.CpuLimitPercent = source.CpuLimitPercent;
        target.MemoryLimitMb = source.MemoryLimitMb;
        target.EnableHttps = source.EnableHttps;
        target.UnavailableRouteMode = source.UnavailableRouteMode;

        target.EnvironmentVariables.Clear();
        foreach (var pair in source.EnvironmentVariables.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            target.EnvironmentVariables.Add(new AppEnvironmentVariable { Key = pair.Key, Value = pair.Value });
        }

        target.Domains.Clear();
        foreach (var domain in source.Domains.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            target.Domains.Add(new Data.AppDomain { Domain = domain.ToLowerInvariant() });
        }
    }

    private static void EnsureVersion(long actualVersion, long expectedVersion)
    {
        if (actualVersion != expectedVersion)
        {
            throw new VersionConflictException("Application configuration was changed by another request.");
        }
    }

    private async Task EnsurePortAvailableAsync(NetPanelDbContext context, int port, Guid appId, CancellationToken cancellationToken)
    {
        if (!portAvailabilityChecker.IsAvailable(port) ||
            await context.Apps.AnyAsync(app => app.Id != appId && app.ListenPort == port, cancellationToken).ConfigureAwait(false))
        {
            throw new DomainValidationException("Application port is already in use.");
        }
    }

    private static void AddAudit(NetPanelDbContext context, string actorId, string action, Guid appId, string detail, string? sourceIp) =>
        context.AuditLogs.Add(new AuditLog { Id = Guid.NewGuid(), UserId = actorId, Action = action, TargetAppId = appId.ToString("D"), Detail = detail, SourceIp = sourceIp, TimestampUtc = DateTimeOffset.UtcNow });

    private async Task<IAsyncDisposable> AcquireLockAsync(Guid appId, CancellationToken cancellationToken)
    {
        var semaphore = appLocks.GetOrAdd(appId, static _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new SemaphoreReleaser(semaphore);
    }

    private sealed class SemaphoreReleaser(SemaphoreSlim semaphore) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            semaphore.Release();
            return ValueTask.CompletedTask;
        }
    }
}

public sealed record SecretValue(string Name, string FileName, string Value);
