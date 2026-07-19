using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CnetPanel.Supervisor.Daemon.Data;

public sealed class DatabaseInitializer(
    IDbContextFactory<NetPanelDbContext> contextFactory,
    ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        string? backupPath = null;
        string databasePath = ":memory:";

        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            databasePath = GetDatabasePath(context.Database.GetConnectionString());
            var pendingMigrations = await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);

            if (pendingMigrations.Any())
            {
                backupPath = BackupExistingDatabase(databasePath);
                await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }

            await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            logger.LogInformation("SQLite database initialized at {DatabasePath}.", databasePath);
        }
        catch
        {
            RestoreDatabase(databasePath, backupPath);
            throw;
        }
    }

    private static string GetDatabasePath(string? connectionString)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.DataSource) || builder.DataSource == ":memory:")
        {
            return builder.DataSource ?? ":memory:";
        }

        return Path.GetFullPath(builder.DataSource);
    }

    private static string? BackupExistingDatabase(string databasePath)
    {
        if (databasePath == ":memory:" || !File.Exists(databasePath))
        {
            return null;
        }

        var backupPath = $"{databasePath}.{DateTimeOffset.UtcNow:yyyyMMddHHmmssfffffff}.bak";
        File.Copy(databasePath, backupPath, overwrite: false);
        return backupPath;
    }

    private static void RestoreDatabase(string databasePath, string? backupPath)
    {
        if (backupPath is null || databasePath == ":memory:")
        {
            return;
        }

        File.Copy(backupPath, databasePath, overwrite: true);
    }
}
