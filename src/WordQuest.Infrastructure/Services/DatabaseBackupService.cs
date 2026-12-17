using Microsoft.Data.Sqlite;

namespace WordQuest.Infrastructure.Services;

/// <summary>Резервне копіювання бази даних SQLite (повний знімок через Online Backup API).</summary>
public sealed class DatabaseBackupService
{
    private readonly Data.IDbConnectionFactory _db;

    public DatabaseBackupService(Data.IDbConnectionFactory db) => _db = db;

    public string CreateSnapshot(string? targetPath = null)
    {
        var path = string.IsNullOrWhiteSpace(targetPath)
            ? Path.Combine(Data.AppPaths.BackupDirectory, $"wordquest-{DateTime.Now:yyyyMMdd-HHmmss}.db")
            : targetPath!;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(path)) File.Delete(path);

        using var source = _db.Open();
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
        destination.Open();
        source.BackupDatabase(destination);
        return path;
    }

    public int PruneSnapshots(int keep = 10)
    {
        try
        {
            var dir = Data.AppPaths.BackupDirectory;
            if (!Directory.Exists(dir)) return 0;
            var files = new DirectoryInfo(dir).GetFiles("wordquest-*.db").OrderByDescending(f => f.CreationTimeUtc).ToList();
            var removed = 0;
            foreach (var f in files.Skip(Math.Max(1, keep)))
            {
                try { f.Delete(); removed++; } catch { }
            }
            return removed;
        }
        catch { return 0; }
    }
}
