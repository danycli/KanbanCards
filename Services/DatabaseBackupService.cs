using Microsoft.Data.Sqlite;
using System;
using System.IO;
using System.Linq;

namespace KanbanCards.Services;

/// <summary>
/// Creates consistent SQLite snapshots: daily, before schema migrations and before a restore.
/// SQLite's backup API includes committed WAL data, unlike copying the .db file.
/// </summary>
public static class DatabaseBackupService
{
    private const int RetainedBackupCount = 5;
    private const int RetainedDailyBackupCount = 7;
    private const string PreMigrationPattern = "kanbancards-pre-migration-*.db";
    private const string DailyPattern = "kanbancards-daily-*.db";

    public static string CreatePreMigrationBackup(string databasePath)
    {
        var backupPath = Path.Combine(BackupDirectoryFor(databasePath), $"kanbancards-pre-migration-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.db");
        Copy(Path.GetFullPath(databasePath), backupPath);
        Prune(databasePath, PreMigrationPattern, RetainedBackupCount);
        return backupPath;
    }

    /// <summary>
    /// Keeps one snapshot per day the board changed. Unchanged days add nothing, so a long pause
    /// does not push older, different versions out. Returns null when no new backup was needed.
    /// </summary>
    public static string? CreateDailyBackup(string databasePath)
    {
        var fullPath = Path.GetFullPath(databasePath);
        var backupPath = Path.Combine(BackupDirectoryFor(databasePath), $"kanbancards-daily-{DateTime.Now:yyyyMMdd}.db");
        if (!File.Exists(fullPath) || File.Exists(backupPath)) return null;

        var lastChange = new[] { fullPath, fullPath + "-wal" }.Where(File.Exists).Max(File.GetLastWriteTimeUtc);
        if (Find(databasePath, DailyPattern).FirstOrDefault() is { } last && last.CreationTimeUtc > lastChange) return null;

        // Written under another name first, so an interrupted copy is never offered as a backup.
        var partial = backupPath + ".tmp";
        File.Delete(partial);
        Copy(fullPath, partial);
        File.Move(partial, backupPath);
        Prune(databasePath, DailyPattern, RetainedDailyBackupCount);
        return backupPath;
    }

    /// <summary>The backup that <see cref="RestoreLatestBackup"/> would use.</summary>
    public static FileInfo? FindLatestBackup(string databasePath) =>
        Find(databasePath, PreMigrationPattern).Concat(Find(databasePath, DailyPattern)).MaxBy(file => file.CreationTimeUtc);

    private static string BackupDirectoryFor(string databasePath)
    {
        var directory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "backups");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static FileInfo[] Find(string databasePath, string pattern) => new DirectoryInfo(BackupDirectoryFor(databasePath))
        .GetFiles(pattern).OrderByDescending(file => file.CreationTimeUtc).ToArray();

    private static void Prune(string databasePath, string pattern, int keep)
    {
        foreach (var old in Find(databasePath, pattern).Skip(keep)) old.Delete();
    }

    public static string RestoreLatestBackup(string databasePath, Action? afterRestore = null)
    {
        var fullDatabasePath = Path.GetFullPath(databasePath);
        var latest = FindLatestBackup(fullDatabasePath)?.FullName;
        if (latest is null) throw new FileNotFoundException("No automatic database backup is available yet.");

        var safetyBackup = File.Exists(fullDatabasePath) ? CreatePreMigrationBackup(fullDatabasePath) : null;
        try
        {
            Copy(latest, fullDatabasePath);
            afterRestore?.Invoke();
        }
        catch
        {
            if (safetyBackup is not null)
                Copy(safetyBackup, fullDatabasePath);
            throw;
        }
        return latest;
    }

    private static void Copy(string sourcePath, string destinationPath)
    {
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinationPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        source.Open();
        destination.Open();
        source.BackupDatabase(destination);
    }
}
