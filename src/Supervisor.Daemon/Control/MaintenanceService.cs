using Microsoft.Data.Sqlite;

namespace CnetPanel.Supervisor.Daemon.Control;

public sealed record MaintenanceOptions(string DatabasePath, string DeploymentRoot, string BackupRoot)
{
    public static MaintenanceOptions FromConfiguration(IConfiguration configuration, string databasePath, string? applicationRoot = null) => new(
        databasePath,
        Path.GetFullPath(applicationRoot ?? configuration["Deployment:ApplicationRoot"] ?? Path.Combine(AppContext.BaseDirectory, "apps")),
        configuration["Maintenance:BackupRoot"] ?? Path.Combine(AppContext.BaseDirectory, "backups"));
}

public sealed record DatabaseBackup(string Path, DateTimeOffset CreatedAtUtc, long SizeBytes);
public sealed record DiskWatermark(string RootPath, long TotalBytes, long FreeBytes, double UsedPercent);

public sealed class MaintenanceService(MaintenanceOptions options)
{
    public async Task<DatabaseBackup> BackupDatabaseAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(options.BackupRoot);
        var sourcePath = Path.GetFullPath(options.DatabasePath);
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("The database file was not found.", sourcePath);
        }

        var backupPath = Path.Combine(options.BackupRoot, $"netpanel-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.db");
        await using (var source = File.Open(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        await using (var target = File.Create(backupPath))
        {
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }

        var info = new FileInfo(backupPath);
        return new DatabaseBackup(backupPath, info.CreationTimeUtc == DateTime.MinValue ? DateTimeOffset.UtcNow : info.CreationTimeUtc, info.Length);
    }

    public async Task RestoreDatabaseAsync(string backupPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        var fullBackupPath = Path.GetFullPath(backupPath);
        if (!File.Exists(fullBackupPath))
        {
            throw new FileNotFoundException("The database backup file was not found.", fullBackupPath);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.DatabasePath))!);
        await using (var source = File.Open(fullBackupPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        await using (var target = File.Create(options.DatabasePath))
        {
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<string> RollbackDeploymentAsync(string applicationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var appRoot = Path.Combine(Path.GetFullPath(options.DeploymentRoot), applicationId);
        var versionsRoot = Path.Combine(appRoot, "versions");
        if (!Directory.Exists(versionsRoot))
        {
            throw new DirectoryNotFoundException("No deployment versions were found for the application.");
        }

        var versions = Directory.GetDirectories(versionsRoot).OrderByDescending(path => path, StringComparer.Ordinal).ToArray();
        if (versions.Length < 2)
        {
            throw new InvalidOperationException("A rollback requires at least two deployment versions.");
        }

        var rollbackTarget = versions[1];
        File.WriteAllText(Path.Combine(appRoot, "current"), rollbackTarget);
        return Task.FromResult(rollbackTarget);
    }

    public DiskWatermark GetDiskWatermark()
    {
        var root = Path.GetPathRoot(Path.GetFullPath(options.DeploymentRoot)) ?? Path.GetFullPath(options.DeploymentRoot);
        var drive = new DriveInfo(root);
        var usedBytes = drive.TotalSize - drive.AvailableFreeSpace;
        var usedPercent = drive.TotalSize == 0 ? 0 : (double)usedBytes / drive.TotalSize * 100;
        return new DiskWatermark(root, drive.TotalSize, drive.AvailableFreeSpace, usedPercent);
    }
}
