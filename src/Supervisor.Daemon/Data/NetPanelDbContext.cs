using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CnetPanel.Supervisor.Daemon.Data;

public sealed class NetPanelDbContext(DbContextOptions<NetPanelDbContext> options) : DbContext(options)
{
    public DbSet<SchemaMetadata> SchemaMetadata => Set<SchemaMetadata>();

    public DbSet<ManagedApp> Apps => Set<ManagedApp>();

    public DbSet<AppEnvironmentVariable> AppEnvironmentVariables => Set<AppEnvironmentVariable>();

    public DbSet<AppSecret> AppSecrets => Set<AppSecret>();

    public DbSet<AppDomain> AppDomains => Set<AppDomain>();

    public DbSet<AppRuntimeState> AppRuntimeStates => Set<AppRuntimeState>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<PanelUser> Users => Set<PanelUser>();

    public DbSet<LoginAttempt> LoginAttempts => Set<LoginAttempt>();

    public DbSet<DnsProvider> DnsProviders => Set<DnsProvider>();

    public DbSet<DdnsRecord> DdnsRecords => Set<DdnsRecord>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SchemaMetadata>(entity =>
        {
            entity.ToTable("SchemaMetadata");
            entity.HasKey(metadata => metadata.Id);
            entity.Property(metadata => metadata.CreatedAtUtc).IsRequired();
        });

        modelBuilder.Entity<ManagedApp>(entity =>
        {
            entity.ToTable("Apps");
            entity.HasKey(app => app.Id);
            entity.HasIndex(app => app.Name).IsUnique();
            entity.HasIndex(app => app.ListenPort).IsUnique();
            entity.Property(app => app.Name).HasMaxLength(128).IsRequired();
            entity.Property(app => app.ExecPath).HasMaxLength(4096).IsRequired();
            entity.Property(app => app.ArgumentsJson).HasMaxLength(16384).IsRequired();
            entity.Property(app => app.WorkingDirectory).HasMaxLength(4096).IsRequired();
            entity.Property(app => app.RunAsUser).HasMaxLength(256).IsRequired();
            entity.Property(app => app.UpstreamTarget).HasMaxLength(512).IsRequired();
            entity.HasMany(app => app.EnvironmentVariables).WithOne(variable => variable.App).HasForeignKey(variable => variable.AppId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(app => app.Secrets).WithOne(secret => secret.App).HasForeignKey(secret => secret.AppId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(app => app.Domains).WithOne(domain => domain.App).HasForeignKey(domain => domain.AppId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(app => app.RuntimeState).WithOne(state => state.App).HasForeignKey<AppRuntimeState>(state => state.AppId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AppEnvironmentVariable>(entity =>
        {
            entity.ToTable("AppEnvVars");
            entity.HasKey(variable => new { variable.AppId, variable.Key });
            entity.Property(variable => variable.Key).HasMaxLength(256);
            entity.Property(variable => variable.Value).HasMaxLength(8192).IsRequired();
        });

        modelBuilder.Entity<AppSecret>(entity =>
        {
            entity.ToTable("AppSecrets");
            entity.HasKey(secret => secret.Id);
            entity.HasIndex(secret => new { secret.AppId, secret.Name }).IsUnique();
            entity.Property(secret => secret.Name).HasMaxLength(256).IsRequired();
            entity.Property(secret => secret.EncryptedValue).IsRequired();
            entity.Property(secret => secret.FileName).HasMaxLength(256).IsRequired();
        });

        modelBuilder.Entity<AppDomain>(entity =>
        {
            entity.ToTable("AppDomains");
            entity.HasKey(domain => new { domain.AppId, domain.Domain });
            entity.Property(domain => domain.Domain).HasMaxLength(253);
        });

        modelBuilder.Entity<AppRuntimeState>(entity =>
        {
            entity.ToTable("AppRuntimeState");
            entity.HasKey(state => state.AppId);
            entity.Property(state => state.UnitName).HasMaxLength(256).IsRequired();
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLogs");
            entity.HasKey(log => log.Id);
            entity.HasIndex(log => log.TimestampUtc);
            entity.Property(log => log.Action).HasMaxLength(128).IsRequired();
            entity.Property(log => log.UserId).HasMaxLength(256).IsRequired();
            entity.Property(log => log.TargetAppId).HasMaxLength(64);
            entity.Property(log => log.Detail).HasMaxLength(1024).IsRequired();
            entity.Property(log => log.SourceIp).HasMaxLength(45);
        });

        modelBuilder.Entity<PanelUser>(entity =>
        {
            entity.ToTable("Users");
            entity.HasKey(user => user.Id);
            entity.HasIndex(user => user.Username).IsUnique();
            entity.Property(user => user.Username).HasMaxLength(256).IsRequired();
            entity.Property(user => user.PasswordHash).HasMaxLength(1024).IsRequired();
        });

        modelBuilder.Entity<LoginAttempt>(entity =>
        {
            entity.ToTable("LoginAttempts");
            entity.HasKey(attempt => attempt.Id);
            entity.HasIndex(attempt => new { attempt.Username, attempt.TimestampUtc });
            entity.Property(attempt => attempt.Username).HasMaxLength(256).IsRequired();
            entity.Property(attempt => attempt.SourceIp).HasMaxLength(45).IsRequired();
        });

        modelBuilder.Entity<DnsProvider>(entity =>
        {
            entity.ToTable("DnsProviders");
            entity.HasKey(provider => provider.Id);
            entity.HasIndex(provider => provider.Name).IsUnique();
            entity.Property(provider => provider.Name).HasMaxLength(128).IsRequired();
            entity.Property(provider => provider.EncryptedCredentials).IsRequired();
            entity.HasMany(provider => provider.Records).WithOne(record => record.Provider).HasForeignKey(record => record.ProviderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DdnsRecord>(entity =>
        {
            entity.ToTable("DdnsRecords");
            entity.HasKey(record => record.Id);
            entity.HasIndex(record => new { record.ProviderId, record.Domain, record.ResourceRecord }).IsUnique();
            entity.Property(record => record.Domain).HasMaxLength(253).IsRequired();
            entity.Property(record => record.ResourceRecord).HasMaxLength(253).IsRequired();
            entity.Property(record => record.TypesJson).HasMaxLength(64).IsRequired();
            entity.Property(record => record.LastIpv4).HasMaxLength(45);
            entity.Property(record => record.LastIpv6).HasMaxLength(45);
            entity.Property(record => record.LastStatus).HasMaxLength(1024).IsRequired();
        });
    }
}

public sealed class SchemaMetadata
{
    public int Id { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}

public enum ManagedAppType { Service, Website }
public enum ManagedAppRestartPolicy { Always, OnFailure, Never }
public enum UnavailableRouteMode { Maintenance, Disabled }
public enum RuntimeState { Stopped, Starting, Running, Crashed, Backoff, Stopping, Failed }
public enum UserRole { Administrator, Operator, Viewer }
public enum DnsProviderType { Aliyun, DnsPod, Cloudflare }

public sealed class ManagedApp
{
    public Guid Id { get; set; }
    public long Version { get; set; }
    public string Name { get; set; } = string.Empty;
    public ManagedAppType Type { get; set; }
    public bool Enabled { get; set; }
    public string ExecPath { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "[]";
    public string WorkingDirectory { get; set; } = string.Empty;
    public string AspNetCoreEnvironment { get; set; } = "Production";
    public int ListenPort { get; set; }
    public string RunAsUser { get; set; } = string.Empty;
    public string? DotnetRoot { get; set; }
    public ManagedAppRestartPolicy RestartPolicy { get; set; }
    public int MaxRestarts { get; set; }
    public int RestartBackoffBaseMs { get; set; }
    public int RestartBackoffMaxMs { get; set; }
    public int GracefulStopTimeoutSec { get; set; }
    public string? HealthCheckUrl { get; set; }
    public int HealthCheckIntervalSec { get; set; }
    public int ReadinessFailureThreshold { get; set; }
    public int? CpuLimitPercent { get; set; }
    public int? MemoryLimitMb { get; set; }
    public bool EnableHttps { get; set; }
    public string UpstreamTarget { get; set; } = string.Empty;
    public UnavailableRouteMode UnavailableRouteMode { get; set; }
    public string? ArtifactMode { get; set; }
    public string? ArtifactRid { get; set; }
    public string? ArtifactTfm { get; set; }
    public string? ArtifactArch { get; set; }
    public DateTimeOffset? ArtifactInspectedAtUtc { get; set; }
    public List<AppEnvironmentVariable> EnvironmentVariables { get; } = [];
    public List<AppSecret> Secrets { get; } = [];
    public List<AppDomain> Domains { get; } = [];
    public AppRuntimeState? RuntimeState { get; set; }
}

public sealed class AppEnvironmentVariable { public Guid AppId { get; set; } public string Key { get; set; } = string.Empty; public string Value { get; set; } = string.Empty; public ManagedApp App { get; set; } = null!; }
public sealed class AppSecret { public Guid Id { get; set; } public Guid AppId { get; set; } public string Name { get; set; } = string.Empty; public byte[] EncryptedValue { get; set; } = []; public string FileName { get; set; } = string.Empty; public DateTimeOffset UpdatedAtUtc { get; set; } public ManagedApp App { get; set; } = null!; }
public sealed class AppDomain { public Guid AppId { get; set; } public string Domain { get; set; } = string.Empty; public ManagedApp App { get; set; } = null!; }
public sealed class AppRuntimeState { public Guid AppId { get; set; } public string UnitName { get; set; } = string.Empty; public int MainPid { get; set; } public RuntimeState LastState { get; set; } public int RestartCount { get; set; } public int? LastExitCode { get; set; } public DateTimeOffset? LastStartedAtUtc { get; set; } public DateTimeOffset? LastReadyAtUtc { get; set; } public ManagedApp App { get; set; } = null!; }
public sealed class AuditLog { public Guid Id { get; set; } public string UserId { get; set; } = string.Empty; public string Action { get; set; } = string.Empty; public string? TargetAppId { get; set; } public string Detail { get; set; } = string.Empty; public DateTimeOffset TimestampUtc { get; set; } public string? SourceIp { get; set; } }
public sealed class PanelUser { public Guid Id { get; set; } public string Username { get; set; } = string.Empty; public string PasswordHash { get; set; } = string.Empty; public byte[]? EncryptedTotpSecret { get; set; } public UserRole Role { get; set; } public bool IsLocked { get; set; } }
public sealed class LoginAttempt { public Guid Id { get; set; } public string Username { get; set; } = string.Empty; public string SourceIp { get; set; } = string.Empty; public bool Success { get; set; } public DateTimeOffset TimestampUtc { get; set; } }
public sealed class DnsProvider { public Guid Id { get; set; } public DnsProviderType Type { get; set; } public string Name { get; set; } = string.Empty; public byte[] EncryptedCredentials { get; set; } = []; public long Version { get; set; } public List<DdnsRecord> Records { get; } = []; }
public sealed class DdnsRecord { public Guid Id { get; set; } public long Version { get; set; } public Guid ProviderId { get; set; } public string Domain { get; set; } = string.Empty; public string ResourceRecord { get; set; } = string.Empty; public string TypesJson { get; set; } = "[]"; public int Ttl { get; set; } public bool Enabled { get; set; } public string? LastIpv4 { get; set; } public string? LastIpv6 { get; set; } public DateTimeOffset? LastUpdatedAtUtc { get; set; } public string LastStatus { get; set; } = string.Empty; public DnsProvider Provider { get; set; } = null!; }
