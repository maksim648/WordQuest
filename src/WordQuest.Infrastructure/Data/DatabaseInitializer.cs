using Dapper;
using Microsoft.Data.Sqlite;
using WordQuest.Domain.Gamification;

namespace WordQuest.Infrastructure.Data;

/// <summary>Схема БД, автоматичні міграції (PRAGMA user_version) і синхронізація каталогу досягнень.</summary>
public static class DatabaseInitializer
{
    public const int CurrentSchemaVersion = 1;

    private static readonly (int Version, string Sql)[] Migrations =
    {
        (1, SchemaV1),
    };

    public static void Initialize(IDbConnectionFactory factory)
    {
        using var connection = factory.Open();
        Initialize(connection);
    }

    public static void Initialize(SqliteConnection connection)
    {
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; PRAGMA temp_store=MEMORY;";
            pragma.ExecuteNonQuery();
        }

        Migrate(connection);
        SyncAchievements(connection);
    }

    /// <summary>Застосовує міграції з версії, записаної в PRAGMA user_version, до актуальної.</summary>
    public static void Migrate(SqliteConnection connection)
    {
        var version = connection.ExecuteScalar<int>("PRAGMA user_version;");
        foreach (var (target, sql) in Migrations)
        {
            if (target <= version) continue;
            using var tx = connection.BeginTransaction();
            connection.Execute(sql, transaction: tx);
            connection.Execute($"PRAGMA user_version = {target};", transaction: tx);
            tx.Commit();
            version = target;
        }
    }

    public static int GetSchemaVersion(SqliteConnection connection)
        => connection.ExecuteScalar<int>("PRAGMA user_version;");

    private static void SyncAchievements(SqliteConnection connection)
    {
        const string sql = """
            INSERT INTO Achievement (Code, Name, Description, Category, IsHidden, Icon, MetricKey, Target, CrystalReward)
            VALUES (@Code, @Name, @Description, @Category, @IsHidden, @Icon, @MetricKey, @Target, @CrystalReward)
            ON CONFLICT(Code) DO UPDATE SET
                Name = excluded.Name,
                Description = excluded.Description,
                Category = excluded.Category,
                IsHidden = excluded.IsHidden,
                Icon = excluded.Icon,
                MetricKey = excluded.MetricKey,
                Target = excluded.Target,
                CrystalReward = excluded.CrystalReward;
            """;
        var rows = AchievementCatalog.Defaults.Select(d => new
        {
            d.Code,
            d.Name,
            d.Description,
            Category = (int)d.Category,
            IsHidden = d.IsHidden ? 1 : 0,
            d.Icon,
            d.MetricKey,
            d.Target,
            d.CrystalReward,
        });
        connection.Execute(sql, rows);
    }

    private const string SchemaV1 = """
        CREATE TABLE Profile (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL,
            Avatar TEXT NOT NULL DEFAULT '🦉',
            Xp INTEGER NOT NULL DEFAULT 0,
            Level INTEGER NOT NULL DEFAULT 1,
            Crystals INTEGER NOT NULL DEFAULT 0,
            CreatedAt TEXT NOT NULL,
            CurrentStreak INTEGER NOT NULL DEFAULT 0,
            BestStreak INTEGER NOT NULL DEFAULT 0,
            Freezes INTEGER NOT NULL DEFAULT 0,
            LastGoalDay TEXT NULL,
            LastGoalBonusDay TEXT NULL
        );

        CREATE TABLE Deck (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            ProfileId INTEGER NOT NULL REFERENCES Profile(Id) ON DELETE CASCADE,
            Name TEXT NOT NULL,
            Description TEXT NOT NULL DEFAULT '',
            SourceLang TEXT NOT NULL DEFAULT 'en',
            TargetLang TEXT NOT NULL DEFAULT 'uk',
            IsArchived INTEGER NOT NULL DEFAULT 0,
            ParentId INTEGER NULL REFERENCES Deck(Id) ON DELETE SET NULL,
            CreatedAt TEXT NOT NULL
        );
        CREATE INDEX IX_Deck_Profile ON Deck(ProfileId);

        CREATE TABLE Source (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            ProfileId INTEGER NOT NULL REFERENCES Profile(Id) ON DELETE CASCADE,
            Title TEXT NOT NULL,
            Type INTEGER NOT NULL,
            Path TEXT NOT NULL DEFAULT '',
            ImportedAt TEXT NOT NULL
        );
        CREATE INDEX IX_Source_Profile ON Source(ProfileId);

        CREATE TABLE Card (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            DeckId INTEGER NOT NULL REFERENCES Deck(Id) ON DELETE CASCADE,
            Word TEXT NOT NULL,
            Translation TEXT NOT NULL DEFAULT '',
            Transcription TEXT NOT NULL DEFAULT '',
            PartOfSpeech TEXT NOT NULL DEFAULT '',
            Example TEXT NOT NULL DEFAULT '',
            Note TEXT NOT NULL DEFAULT '',
            ImagePath TEXT NOT NULL DEFAULT '',
            AudioPath TEXT NOT NULL DEFAULT '',
            SourceId INTEGER NULL REFERENCES Source(Id) ON DELETE SET NULL,
            CreatedAt TEXT NOT NULL
        );
        CREATE INDEX IX_Card_Deck ON Card(DeckId);

        CREATE TABLE CardSchedule (
            CardId INTEGER PRIMARY KEY REFERENCES Card(Id) ON DELETE CASCADE,
            Ease REAL NOT NULL DEFAULT 2.5,
            IntervalDays INTEGER NOT NULL DEFAULT 0,
            Repetitions INTEGER NOT NULL DEFAULT 0,
            Lapses INTEGER NOT NULL DEFAULT 0,
            DueAt TEXT NOT NULL,
            State INTEGER NOT NULL DEFAULT 0,
            LearningStep INTEGER NOT NULL DEFAULT 0,
            LastReviewedAt TEXT NULL,
            FirstLearnedAt TEXT NULL
        );
        CREATE INDEX IX_CardSchedule_Due ON CardSchedule(DueAt, State);

        CREATE TABLE ReviewLog (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            CardId INTEGER NOT NULL REFERENCES Card(Id) ON DELETE CASCADE,
            ProfileId INTEGER NOT NULL REFERENCES Profile(Id) ON DELETE CASCADE,
            ReviewedAt TEXT NOT NULL,
            Grade INTEGER NOT NULL,
            ResponseMs INTEGER NOT NULL DEFAULT 0,
            Mode INTEGER NOT NULL DEFAULT 0,
            IntervalBefore INTEGER NOT NULL DEFAULT 0,
            IntervalAfter INTEGER NOT NULL DEFAULT 0,
            XpAwarded INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX IX_ReviewLog_Card_ReviewedAt ON ReviewLog(CardId, ReviewedAt);
        CREATE INDEX IX_ReviewLog_Profile_ReviewedAt ON ReviewLog(ProfileId, ReviewedAt);

        CREATE TABLE Tag (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            ProfileId INTEGER NOT NULL REFERENCES Profile(Id) ON DELETE CASCADE,
            Name TEXT NOT NULL,
            UNIQUE(ProfileId, Name)
        );

        CREATE TABLE CardTag (
            CardId INTEGER NOT NULL REFERENCES Card(Id) ON DELETE CASCADE,
            TagId INTEGER NOT NULL REFERENCES Tag(Id) ON DELETE CASCADE,
            PRIMARY KEY (CardId, TagId)
        );
        CREATE INDEX IX_CardTag_Tag ON CardTag(TagId);

        CREATE TABLE Achievement (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Code TEXT NOT NULL UNIQUE,
            Name TEXT NOT NULL,
            Description TEXT NOT NULL,
            Category INTEGER NOT NULL,
            IsHidden INTEGER NOT NULL DEFAULT 0,
            Icon TEXT NOT NULL,
            MetricKey TEXT NOT NULL,
            Target INTEGER NOT NULL,
            CrystalReward INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE ProfileAchievement (
            ProfileId INTEGER NOT NULL REFERENCES Profile(Id) ON DELETE CASCADE,
            AchievementId INTEGER NOT NULL REFERENCES Achievement(Id) ON DELETE CASCADE,
            UnlockedAt TEXT NOT NULL,
            PRIMARY KEY (ProfileId, AchievementId)
        );

        CREATE TABLE DailyStats (
            ProfileId INTEGER NOT NULL REFERENCES Profile(Id) ON DELETE CASCADE,
            Date TEXT NOT NULL,
            NewCards INTEGER NOT NULL DEFAULT 0,
            Reviews INTEGER NOT NULL DEFAULT 0,
            CorrectCount INTEGER NOT NULL DEFAULT 0,
            TimeSpentSec INTEGER NOT NULL DEFAULT 0,
            XpEarned INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (ProfileId, Date)
        );

        CREATE TABLE GameResult (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            ProfileId INTEGER NOT NULL REFERENCES Profile(Id) ON DELETE CASCADE,
            Mode INTEGER NOT NULL,
            Difficulty INTEGER NOT NULL DEFAULT 0,
            Score INTEGER NOT NULL DEFAULT 0,
            DurationSec INTEGER NOT NULL DEFAULT 0,
            PlayedAt TEXT NOT NULL
        );
        CREATE INDEX IX_GameResult_Profile_Mode ON GameResult(ProfileId, Mode);

        CREATE TABLE Setting (
            ProfileId INTEGER NOT NULL REFERENCES Profile(Id) ON DELETE CASCADE,
            Key TEXT NOT NULL,
            Value TEXT NOT NULL,
            PRIMARY KEY (ProfileId, Key)
        );

        CREATE TABLE ProfileMetric (
            ProfileId INTEGER NOT NULL REFERENCES Profile(Id) ON DELETE CASCADE,
            Key TEXT NOT NULL,
            Value INTEGER NOT NULL,
            PRIMARY KEY (ProfileId, Key)
        );

        CREATE VIRTUAL TABLE CardFts USING fts5(
            Word,
            Translation,
            content='Card',
            content_rowid='Id',
            tokenize='unicode61 remove_diacritics 2'
        );

        CREATE TRIGGER Card_ai AFTER INSERT ON Card BEGIN
            INSERT INTO CardFts(rowid, Word, Translation) VALUES (new.Id, new.Word, new.Translation);
        END;

        CREATE TRIGGER Card_ad AFTER DELETE ON Card BEGIN
            INSERT INTO CardFts(CardFts, rowid, Word, Translation) VALUES ('delete', old.Id, old.Word, old.Translation);
        END;

        CREATE TRIGGER Card_au AFTER UPDATE ON Card BEGIN
            INSERT INTO CardFts(CardFts, rowid, Word, Translation) VALUES ('delete', old.Id, old.Word, old.Translation);
            INSERT INTO CardFts(rowid, Word, Translation) VALUES (new.Id, new.Word, new.Translation);
        END;
        """;
}
