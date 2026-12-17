using System.Data;
using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;

namespace WordQuest.Infrastructure.Data;

/// <summary>Шляхи до локальних даних застосунку. Портативний режим вмикається файлом portable.flag поруч із exe.</summary>
public static class AppPaths
{
    private static string? _dataDirectory;

    public static string DataDirectory => _dataDirectory ??= ResolveDataDirectory();
    public static string DatabasePath => Path.Combine(DataDirectory, "wordquest.db");
    public static string LogDirectory => Path.Combine(DataDirectory, "logs");
    public static string BackupDirectory => Path.Combine(DataDirectory, "backups");
    public static string ExportDirectory => Path.Combine(DataDirectory, "exports");
    public static string DictionariesDirectory => Path.Combine(DataDirectory, "dictionaries");

    public static void OverrideDataDirectory(string directory)
    {
        _dataDirectory = directory;
        Directory.CreateDirectory(directory);
    }

    public static string ResolveDataDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(baseDir, "portable.flag")))
            return Path.Combine(baseDir, "data");

        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(root)) root = baseDir;
        return Path.Combine(root, "WordQuest");
    }

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(BackupDirectory);
        Directory.CreateDirectory(DictionariesDirectory);
    }
}

public interface IDbConnectionFactory
{
    SqliteConnection Open();
    string DatabasePath { get; }
}

/// <summary>Фабрика з'єднань SQLite (WAL, зовнішні ключі, очікування блокувань).</summary>
public sealed class SqliteConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;

    static SqliteConnectionFactory()
    {
        SqlMapper.AddTypeHandler(new DateTimeOffsetHandler());
        SqlMapper.AddTypeHandler(new DateOnlyHandler());
    }

    public SqliteConnectionFactory(string databasePath)
    {
        DatabasePath = databasePath;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            DefaultTimeout = 10,
        }.ToString();
    }

    public string DatabasePath { get; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        // Функція для регістронезалежного пошуку українською/польською (вбудований lower() працює лише з ASCII).
        connection.CreateFunction("wq_lower", (string? value) => value?.ToLowerInvariant() ?? string.Empty, isDeterministic: true);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout=8000;";
        cmd.ExecuteNonQuery();
        return connection;
    }
}

/// <summary>Дата й час зберігаються як ISO-8601 UTC (TEXT) — лексикографічний порядок збігається з часовим.</summary>
public sealed class DateTimeOffsetHandler : SqlMapper.TypeHandler<DateTimeOffset>
{
    public const string Format = "yyyy-MM-ddTHH:mm:ss.fffffffZ";

    public override void SetValue(IDbDataParameter parameter, DateTimeOffset value)
    {
        parameter.DbType = DbType.String;
        parameter.Value = ToText(value);
    }

    public override DateTimeOffset Parse(object value) => FromText(value);

    public static string ToText(DateTimeOffset value)
        => value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture);

    public static DateTimeOffset FromText(object? value)
    {
        if (value is DateTimeOffset dto) return dto;
        var text = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(text)) return default;
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            return parsed;
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
            return new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc));
        return default;
    }
}

public sealed class DateOnlyHandler : SqlMapper.TypeHandler<DateOnly>
{
    public const string Format = "yyyy-MM-dd";

    public override void SetValue(IDbDataParameter parameter, DateOnly value)
    {
        parameter.DbType = DbType.String;
        parameter.Value = ToText(value);
    }

    public override DateOnly Parse(object value) => FromValue(value);

    public static string ToText(DateOnly value) => value.ToString(Format, CultureInfo.InvariantCulture);

    public static DateOnly FromValue(object? value)
    {
        if (value is DateOnly d) return d;
        if (value is DateTime dt) return DateOnly.FromDateTime(dt);
        var text = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
        if (DateOnly.TryParseExact(text, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return parsed;
        if (DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return parsed;
        return default;
    }
}
