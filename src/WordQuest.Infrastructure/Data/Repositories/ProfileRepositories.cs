using Dapper;
using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Entities;

namespace WordQuest.Infrastructure.Data.Repositories;

public sealed class ProfileRepository : IProfileRepository
{
    private readonly IDbConnectionFactory _db;
    public ProfileRepository(IDbConnectionFactory db) => _db = db;

    public IReadOnlyList<Profile> GetAll()
    {
        using var c = _db.Open();
        return c.Query<Profile>("SELECT * FROM Profile ORDER BY Id").ToList();
    }

    public Profile? Get(int id)
    {
        using var c = _db.Open();
        return c.QuerySingleOrDefault<Profile>("SELECT * FROM Profile WHERE Id = @id", new { id });
    }

    public int Create(Profile profile)
    {
        using var c = _db.Open();
        const string sql = """
            INSERT INTO Profile (Name, Avatar, Xp, Level, Crystals, CreatedAt, CurrentStreak, BestStreak, Freezes, LastGoalDay, LastGoalBonusDay)
            VALUES (@Name, @Avatar, @Xp, @Level, @Crystals, @CreatedAt, @CurrentStreak, @BestStreak, @Freezes, @LastGoalDay, @LastGoalBonusDay);
            SELECT last_insert_rowid();
            """;
        var id = c.ExecuteScalar<int>(sql, profile);
        profile.Id = id;
        return id;
    }

    public void Update(Profile profile)
    {
        using var c = _db.Open();
        const string sql = """
            UPDATE Profile SET Name=@Name, Avatar=@Avatar, Xp=@Xp, Level=@Level, Crystals=@Crystals,
                CurrentStreak=@CurrentStreak, BestStreak=@BestStreak, Freezes=@Freezes,
                LastGoalDay=@LastGoalDay, LastGoalBonusDay=@LastGoalBonusDay
            WHERE Id=@Id
            """;
        c.Execute(sql, profile);
    }

    public void Delete(int id)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM Profile WHERE Id=@id", new { id });
    }
}

public sealed class SettingsRepository : ISettingsRepository
{
    private readonly IDbConnectionFactory _db;
    public SettingsRepository(IDbConnectionFactory db) => _db = db;

    public string? Get(int profileId, string key)
    {
        using var c = _db.Open();
        return c.QuerySingleOrDefault<string?>("SELECT Value FROM Setting WHERE ProfileId=@profileId AND Key=@key", new { profileId, key });
    }

    public IReadOnlyDictionary<string, string> GetAll(int profileId)
    {
        using var c = _db.Open();
        return c.Query<(string Key, string Value)>("SELECT Key, Value FROM Setting WHERE ProfileId=@profileId", new { profileId })
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
    }

    public void Set(int profileId, string key, string value)
    {
        using var c = _db.Open();
        const string sql = """
            INSERT INTO Setting (ProfileId, Key, Value) VALUES (@profileId, @key, @value)
            ON CONFLICT(ProfileId, Key) DO UPDATE SET Value = excluded.Value;
            """;
        c.Execute(sql, new { profileId, key, value });
    }

    public void Delete(int profileId, string key)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM Setting WHERE ProfileId=@profileId AND Key=@key", new { profileId, key });
    }

    public void DeleteByProfile(int profileId)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM Setting WHERE ProfileId=@profileId", new { profileId });
    }
}

public sealed class ProfileMetricRepository : IProfileMetricRepository
{
    private readonly IDbConnectionFactory _db;
    public ProfileMetricRepository(IDbConnectionFactory db) => _db = db;

    public Dictionary<string, long> GetAll(int profileId)
    {
        using var c = _db.Open();
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var row in c.Query<(string Key, long Value)>("SELECT Key, Value FROM ProfileMetric WHERE ProfileId=@profileId", new { profileId }))
            result[row.Key] = row.Value;
        return result;
    }

    public void Set(int profileId, string key, long value)
    {
        using var c = _db.Open();
        const string sql = """
            INSERT INTO ProfileMetric (ProfileId, Key, Value) VALUES (@profileId, @key, @value)
            ON CONFLICT(ProfileId, Key) DO UPDATE SET Value = excluded.Value;
            """;
        c.Execute(sql, new { profileId, key, value });
    }

    public void ReplaceAll(int profileId, IReadOnlyDictionary<string, long> values)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        c.Execute("DELETE FROM ProfileMetric WHERE ProfileId=@profileId", new { profileId }, tx);
        foreach (var kv in values)
        {
            c.Execute("INSERT INTO ProfileMetric (ProfileId, Key, Value) VALUES (@profileId, @key, @value)",
                new { profileId, key = kv.Key, value = kv.Value }, tx);
        }
        tx.Commit();
    }

    public void DeleteByProfile(int profileId)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM ProfileMetric WHERE ProfileId=@profileId", new { profileId });
    }
}

public sealed class AchievementRepository : IAchievementRepository
{
    private readonly IDbConnectionFactory _db;
    public AchievementRepository(IDbConnectionFactory db) => _db = db;

    public IReadOnlyList<Achievement> GetAll()
    {
        using var c = _db.Open();
        return c.Query<Achievement>("SELECT * FROM Achievement ORDER BY Id").ToList();
    }

    public IReadOnlyList<ProfileAchievement> GetUnlocked(int profileId)
    {
        using var c = _db.Open();
        return c.Query<ProfileAchievement>(
            "SELECT ProfileId, AchievementId, UnlockedAt FROM ProfileAchievement WHERE ProfileId=@profileId ORDER BY UnlockedAt",
            new { profileId }).ToList();
    }

    public void Unlock(int profileId, int achievementId, DateTimeOffset unlockedAt)
    {
        using var c = _db.Open();
        c.Execute("INSERT OR IGNORE INTO ProfileAchievement (ProfileId, AchievementId, UnlockedAt) VALUES (@profileId, @achievementId, @unlockedAt)",
            new { profileId, achievementId, unlockedAt });
    }

    public void Lock(int profileId, int achievementId)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM ProfileAchievement WHERE ProfileId=@profileId AND AchievementId=@achievementId",
            new { profileId, achievementId });
    }

    public void DeleteUnlockedByProfile(int profileId)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM ProfileAchievement WHERE ProfileId=@profileId", new { profileId });
    }
}

public sealed class TagRepository : ITagRepository
{
    private readonly IDbConnectionFactory _db;
    public TagRepository(IDbConnectionFactory db) => _db = db;

    public IReadOnlyList<Tag> GetByProfile(int profileId)
    {
        using var c = _db.Open();
        return c.Query<Tag>("SELECT * FROM Tag WHERE ProfileId=@profileId ORDER BY Name COLLATE NOCASE", new { profileId }).ToList();
    }

    public int GetOrCreate(int profileId, string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0) throw new ArgumentException("Порожня назва тега.", nameof(name));
        using var c = _db.Open();
        // SQLite NOCASE не працює з кирилицею, тому порівнюємо без урахування регістру в пам'яті.
        var existing = c.Query<Tag>("SELECT * FROM Tag WHERE ProfileId=@profileId", new { profileId })
            .FirstOrDefault(t => string.Equals(t.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing.Id;
        c.Execute("INSERT INTO Tag (ProfileId, Name) VALUES (@profileId, @name)", new { profileId, name = trimmed });
        return c.ExecuteScalar<int>("SELECT last_insert_rowid()");
    }

    public void SetCardTags(int cardId, IReadOnlyList<int> tagIds)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        c.Execute("DELETE FROM CardTag WHERE CardId=@cardId", new { cardId }, tx);
        foreach (var tagId in tagIds.Distinct())
            c.Execute("INSERT OR IGNORE INTO CardTag (CardId, TagId) VALUES (@cardId, @tagId)", new { cardId, tagId }, tx);
        tx.Commit();
    }

    public IReadOnlyList<Tag> GetTagsForCard(int cardId)
    {
        using var c = _db.Open();
        return c.Query<Tag>(
            "SELECT t.* FROM Tag t JOIN CardTag ct ON ct.TagId = t.Id WHERE ct.CardId=@cardId ORDER BY t.Name COLLATE NOCASE",
            new { cardId }).ToList();
    }

    public void DeleteByProfile(int profileId)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM Tag WHERE ProfileId=@profileId", new { profileId });
    }
}

public sealed class SourceRepository : ISourceRepository
{
    private readonly IDbConnectionFactory _db;
    public SourceRepository(IDbConnectionFactory db) => _db = db;

    public Source? Get(int id)
    {
        using var c = _db.Open();
        return c.QuerySingleOrDefault<Source>("SELECT * FROM Source WHERE Id=@id", new { id });
    }

    public IReadOnlyList<Source> GetByProfile(int profileId)
    {
        using var c = _db.Open();
        return c.Query<Source>("SELECT * FROM Source WHERE ProfileId=@profileId ORDER BY ImportedAt DESC", new { profileId }).ToList();
    }

    public int Create(Source source)
    {
        using var c = _db.Open();
        const string sql = """
            INSERT INTO Source (ProfileId, Title, Type, Path, ImportedAt) VALUES (@ProfileId, @Title, @Type, @Path, @ImportedAt);
            SELECT last_insert_rowid();
            """;
        var id = c.ExecuteScalar<int>(sql, source);
        source.Id = id;
        return id;
    }

    public void DeleteByProfile(int profileId)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM Source WHERE ProfileId=@profileId", new { profileId });
    }
}
