using System.Text;
using Dapper;
using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Entities;

namespace WordQuest.Infrastructure.Data.Repositories;

public sealed class CardRepository : ICardRepository
{
    private const string CardColumns = """
        c.Id, c.DeckId, c.Word, c.Translation, c.Transcription, c.PartOfSpeech, c.Example, c.Note, c.ImagePath, c.AudioPath, c.SourceId, c.CreatedAt,
        s.CardId AS S_CardId, s.Ease, s.IntervalDays, s.Repetitions, s.Lapses, s.DueAt, s.State, s.LearningStep, s.LastReviewedAt, s.FirstLearnedAt
        """;

    private const string CardFrom = "FROM Card c JOIN CardSchedule s ON s.CardId = c.Id JOIN Deck d ON d.Id = c.DeckId";
    private const string SelectCards = "SELECT " + CardColumns + " " + CardFrom;

    private readonly IDbConnectionFactory _db;
    public CardRepository(IDbConnectionFactory db) => _db = db;

    public CardWithSchedule? Get(int cardId)
    {
        using var c = _db.Open();
        return c.Query<Card, CardSchedule, CardWithSchedule>(
            SelectCards + " WHERE c.Id = @cardId",
            Map,
            new { cardId }, splitOn: "S_CardId").FirstOrDefault();
    }

    public IReadOnlyList<CardWithSchedule> GetByDeck(int deckId)
    {
        using var c = _db.Open();
        return c.Query<Card, CardSchedule, CardWithSchedule>(
            SelectCards + " WHERE c.DeckId = @deckId ORDER BY c.Id",
            Map,
            new { deckId }, splitOn: "S_CardId").ToList();
    }

    public IReadOnlyList<CardWithSchedule> Search(CardFilter filter, int limit = 500)
    {
        using var c = _db.Open();
        var sql = new StringBuilder(SelectCards).Append(" WHERE d.ProfileId = @ProfileId");
        var p = new DynamicParameters();
        p.Add("ProfileId", filter.ProfileId);
        if (!filter.IncludeArchivedDecks) sql.Append(" AND d.IsArchived = 0");
        if (filter.DeckId is int deckId)
        {
            sql.Append(" AND c.DeckId = @DeckId");
            p.Add("DeckId", deckId);
        }
        if (filter.TagId is int tagId)
        {
            sql.Append(" AND EXISTS (SELECT 1 FROM CardTag ct WHERE ct.CardId = c.Id AND ct.TagId = @TagId)");
            p.Add("TagId", tagId);
        }
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            sql.Append(@" AND (wq_lower(c.Word) LIKE @Search ESCAPE '\' OR wq_lower(c.Translation) LIKE @Search ESCAPE '\')");
            p.Add("Search", "%" + EscapeLike(filter.Search.Trim().ToLowerInvariant()) + "%");
        }
        switch (filter.Status)
        {
            case CardFilterStatus.New: sql.Append(" AND s.State = 0"); break;
            case CardFilterStatus.Learning: sql.Append(" AND s.State = 1"); break;
            case CardFilterStatus.Review: sql.Append(" AND s.State = 2"); break;
            case CardFilterStatus.Mastered: sql.Append(" AND s.State = 3"); break;
            case CardFilterStatus.Due:
                sql.Append(" AND s.State <> 0 AND s.DueAt <= @Now");
                p.Add("Now", DateTimeOffset.UtcNow);
                break;
        }
        sql.Append(" ORDER BY c.Word COLLATE NOCASE, c.Id LIMIT @Limit");
        p.Add("Limit", Math.Clamp(limit, 1, 10000));
        return c.Query<Card, CardSchedule, CardWithSchedule>(
            sql.ToString(),
            Map,
            p, splitOn: "S_CardId").ToList();
    }

    public IReadOnlyList<CardWithSchedule> GetDueQueue(int profileId, DateTimeOffset now, int? deckId, int newLimit, int reviewLimit)
    {
        using var c = _db.Open();
        var result = new List<CardWithSchedule>();
        var p = new { profileId, now, deckId };

        if (reviewLimit > 0)
        {
            result.AddRange(c.Query<Card, CardSchedule, CardWithSchedule>(
                SelectCards + """
                 WHERE d.ProfileId = @profileId AND d.IsArchived = 0 AND s.State IN (2, 3) AND s.DueAt <= @now
                   AND (@deckId IS NULL OR c.DeckId = @deckId)
                 ORDER BY s.DueAt ASC, c.Id ASC LIMIT @reviewLimit
                """,
                Map, new { profileId, now, deckId, reviewLimit }, splitOn: "S_CardId"));
        }

        result.AddRange(c.Query<Card, CardSchedule, CardWithSchedule>(
            SelectCards + """
             WHERE d.ProfileId = @profileId AND d.IsArchived = 0 AND s.State = 1 AND s.DueAt <= @now
               AND (@deckId IS NULL OR c.DeckId = @deckId)
             ORDER BY s.DueAt ASC, c.Id ASC LIMIT 300
            """,
            Map, p, splitOn: "S_CardId"));

        if (newLimit > 0)
        {
            result.AddRange(c.Query<Card, CardSchedule, CardWithSchedule>(
                SelectCards + """
                 WHERE d.ProfileId = @profileId AND d.IsArchived = 0 AND s.State = 0
                   AND (@deckId IS NULL OR c.DeckId = @deckId)
                 ORDER BY c.Id ASC LIMIT @newLimit
                """,
                Map, new { profileId, deckId, newLimit }, splitOn: "S_CardId"));
        }

        return result;
    }

    public IReadOnlyList<CardWithSchedule> GetPreviewQueue(int profileId, DateTimeOffset now, int? deckId, int limit)
    {
        using var c = _db.Open();
        return c.Query<Card, CardSchedule, CardWithSchedule>(
            SelectCards + """
             WHERE d.ProfileId = @profileId AND d.IsArchived = 0
               AND (@deckId IS NULL OR c.DeckId = @deckId)
             ORDER BY CASE WHEN s.State = 0 THEN 1 ELSE 0 END, s.DueAt ASC, c.Id ASC LIMIT @limit
            """,
            Map, new { profileId, deckId, limit = Math.Clamp(limit, 1, 500) }, splitOn: "S_CardId").ToList();
    }

    public ScheduleCounts GetCounts(int profileId, DateTimeOffset now, int? deckId = null)
    {
        using var c = _db.Open();
        var row = c.QuerySingle<CountsRow>(
            """
            SELECT
              COALESCE(SUM(CASE WHEN s.State = 0 THEN 1 ELSE 0 END), 0) AS New,
              COALESCE(SUM(CASE WHEN s.State = 1 THEN 1 ELSE 0 END), 0) AS Learning,
              COALESCE(SUM(CASE WHEN s.State = 2 THEN 1 ELSE 0 END), 0) AS Review,
              COALESCE(SUM(CASE WHEN s.State = 3 THEN 1 ELSE 0 END), 0) AS Mastered,
              COALESCE(SUM(CASE WHEN s.State <> 0 AND s.DueAt <= @now THEN 1 ELSE 0 END), 0) AS DueNow
            FROM Card c JOIN CardSchedule s ON s.CardId = c.Id JOIN Deck d ON d.Id = c.DeckId
            WHERE (@deckId IS NOT NULL AND c.DeckId = @deckId)
               OR (@deckId IS NULL AND d.ProfileId = @profileId AND d.IsArchived = 0)
            """,
            new { profileId, now, deckId });
        return new ScheduleCounts(row.New, row.Learning, row.Review, row.Mastered, row.DueNow);
    }

    public IReadOnlyDictionary<int, ScheduleCounts> GetCountsByDeck(int profileId, DateTimeOffset now)
    {
        using var c = _db.Open();
        var rows = c.Query<CountsRow>(
            """
            SELECT c.DeckId AS DeckId,
              COALESCE(SUM(CASE WHEN s.State = 0 THEN 1 ELSE 0 END), 0) AS New,
              COALESCE(SUM(CASE WHEN s.State = 1 THEN 1 ELSE 0 END), 0) AS Learning,
              COALESCE(SUM(CASE WHEN s.State = 2 THEN 1 ELSE 0 END), 0) AS Review,
              COALESCE(SUM(CASE WHEN s.State = 3 THEN 1 ELSE 0 END), 0) AS Mastered,
              COALESCE(SUM(CASE WHEN s.State <> 0 AND s.DueAt <= @now THEN 1 ELSE 0 END), 0) AS DueNow
            FROM Card c JOIN CardSchedule s ON s.CardId = c.Id JOIN Deck d ON d.Id = c.DeckId
            WHERE d.ProfileId = @profileId
            GROUP BY c.DeckId
            """,
            new { profileId, now });
        return rows.ToDictionary(r => r.DeckId, r => new ScheduleCounts(r.New, r.Learning, r.Review, r.Mastered, r.DueNow));
    }

    private sealed class DueRow
    {
        public int CardId { get; set; }
        public int State { get; set; }
        public string DueAt { get; set; } = string.Empty;
    }

    public IReadOnlyList<DueEntry> GetReviewDueEntries(int profileId, DateTimeOffset until)
    {
        using var c = _db.Open();
        // Позиційний запис DueEntry не матеріалізується Dapper напряму (кастомні type handlers
        // не застосовуються до параметрів конструктора), тому читаємо проміжний рядок і мапимо вручну.
        var rows = c.Query<DueRow>(
            """
            SELECT s.CardId, s.State, s.DueAt
            FROM CardSchedule s JOIN Card c ON c.Id = s.CardId JOIN Deck d ON d.Id = c.DeckId
            WHERE d.ProfileId = @profileId AND d.IsArchived = 0 AND s.State <> 0 AND s.DueAt < @until
            """,
            new { profileId, until });
        return rows.Select(r => new DueEntry(r.CardId, (ScheduleState)r.State, DateTimeOffsetHandler.FromText(r.DueAt))).ToList();
    }

    public int Create(Card card, CardSchedule schedule)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        const string insertCard = """
            INSERT INTO Card (DeckId, Word, Translation, Transcription, PartOfSpeech, Example, Note, ImagePath, AudioPath, SourceId, CreatedAt)
            VALUES (@DeckId, @Word, @Translation, @Transcription, @PartOfSpeech, @Example, @Note, @ImagePath, @AudioPath, @SourceId, @CreatedAt);
            SELECT last_insert_rowid();
            """;
        var id = c.ExecuteScalar<int>(insertCard, card, tx);
        card.Id = id;
        schedule.CardId = id;
        c.Execute(
            """
            INSERT INTO CardSchedule (CardId, Ease, IntervalDays, Repetitions, Lapses, DueAt, State, LearningStep, LastReviewedAt, FirstLearnedAt)
            VALUES (@CardId, @Ease, @IntervalDays, @Repetitions, @Lapses, @DueAt, @State, @LearningStep, @LastReviewedAt, @FirstLearnedAt)
            """, schedule, tx);
        tx.Commit();
        return id;
    }

    public void Update(Card card)
    {
        using var c = _db.Open();
        const string sql = """
            UPDATE Card SET DeckId=@DeckId, Word=@Word, Translation=@Translation, Transcription=@Transcription,
                PartOfSpeech=@PartOfSpeech, Example=@Example, Note=@Note, ImagePath=@ImagePath, AudioPath=@AudioPath, SourceId=@SourceId
            WHERE Id=@Id
            """;
        c.Execute(sql, card);
    }

    public void Delete(IReadOnlyList<int> cardIds)
    {
        if (cardIds.Count == 0) return;
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        c.Execute("DELETE FROM Card WHERE Id IN @cardIds", new { cardIds }, tx);
        tx.Commit();
    }

    public void Move(IReadOnlyList<int> cardIds, int targetDeckId)
    {
        if (cardIds.Count == 0) return;
        using var c = _db.Open();
        c.Execute("UPDATE Card SET DeckId=@targetDeckId WHERE Id IN @cardIds", new { cardIds, targetDeckId });
    }

    public void ResetProgress(IReadOnlyList<int> cardIds)
    {
        if (cardIds.Count == 0) return;
        using var c = _db.Open();
        const string sql = """
            UPDATE CardSchedule SET Ease=2.5, IntervalDays=0, Repetitions=0, Lapses=0, DueAt=@due,
                State=0, LearningStep=0, LastReviewedAt=NULL, FirstLearnedAt=NULL
            WHERE CardId IN @cardIds
            """;
        c.Execute(sql, new { cardIds, due = DateTimeOffset.UnixEpoch });
    }

    public void ResetProgressByDeck(int deckId)
    {
        using var c = _db.Open();
        const string sql = """
            UPDATE CardSchedule SET Ease=2.5, IntervalDays=0, Repetitions=0, Lapses=0, DueAt=@due,
                State=0, LearningStep=0, LastReviewedAt=NULL, FirstLearnedAt=NULL
            WHERE CardId IN (SELECT Id FROM Card WHERE DeckId=@deckId)
            """;
        c.Execute(sql, new { deckId, due = DateTimeOffset.UnixEpoch });
    }

    public void SaveSchedule(CardSchedule schedule)
    {
        using var c = _db.Open();
        const string sql = """
            UPDATE CardSchedule SET Ease=@Ease, IntervalDays=@IntervalDays, Repetitions=@Repetitions, Lapses=@Lapses,
                DueAt=@DueAt, State=@State, LearningStep=@LearningStep, LastReviewedAt=@LastReviewedAt, FirstLearnedAt=@FirstLearnedAt
            WHERE CardId=@CardId
            """;
        var affected = c.Execute(sql, schedule);
        if (affected == 0)
        {
            c.Execute(
                """
                INSERT INTO CardSchedule (CardId, Ease, IntervalDays, Repetitions, Lapses, DueAt, State, LearningStep, LastReviewedAt, FirstLearnedAt)
                VALUES (@CardId, @Ease, @IntervalDays, @Repetitions, @Lapses, @DueAt, @State, @LearningStep, @LastReviewedAt, @FirstLearnedAt)
                """, schedule);
        }
    }

    public bool IsWordInDeck(int deckId, string word, int? excludeCardId = null)
    {
        var target = (word ?? string.Empty).Trim();
        if (target.Length == 0) return false;
        using var c = _db.Open();
        var rows = c.Query<(int Id, string Word)>("SELECT Id, Word FROM Card WHERE DeckId=@deckId", new { deckId });
        foreach (var row in rows)
        {
            if (excludeCardId is int ex && row.Id == ex) continue;
            if (string.Equals(row.Word.Trim(), target, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public int CountByDeck(int deckId)
    {
        using var c = _db.Open();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM Card WHERE DeckId=@deckId", new { deckId });
    }

    public IReadOnlySet<string> GetKnownWords(int profileId)
    {
        using var c = _db.Open();
        var words = c.Query<string>(
            "SELECT c.Word FROM Card c JOIN Deck d ON d.Id = c.DeckId WHERE d.ProfileId=@profileId", new { profileId });
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in words)
        {
            var t = (w ?? string.Empty).Trim();
            if (t.Length > 0) set.Add(t.ToLowerInvariant());
        }
        return set;
    }

    public IReadOnlyList<CardWithSchedule> GetGamePool(int profileId, int? deckId, int limit = 400)
    {
        using var c = _db.Open();
        return c.Query<Card, CardSchedule, CardWithSchedule>(
            SelectCards + """
             WHERE d.ProfileId = @profileId AND d.IsArchived = 0
               AND (@deckId IS NULL OR c.DeckId = @deckId)
               AND trim(c.Translation) <> ''
             ORDER BY CASE s.State WHEN 3 THEN 0 WHEN 2 THEN 1 WHEN 1 THEN 2 ELSE 3 END, s.DueAt ASC, c.Id ASC
             LIMIT @limit
            """,
            Map, new { profileId, deckId, limit = Math.Clamp(limit, 1, 2000) }, splitOn: "S_CardId").ToList();
    }

    private static CardWithSchedule Map(Card card, CardSchedule schedule)
    {
        // Стовпець s.CardId у вибірці має аліас S_CardId (для splitOn), тож відновлюємо зв'язок вручну.
        schedule.CardId = card.Id;
        return new CardWithSchedule { Card = card, Schedule = schedule };
    }

    private static string EscapeLike(string text)
        => text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private sealed class CountsRow
    {
        public int DeckId { get; set; }
        public int New { get; set; }
        public int Learning { get; set; }
        public int Review { get; set; }
        public int Mastered { get; set; }
        public int DueNow { get; set; }
    }
}

public sealed class ReviewLogRepository : IReviewLogRepository
{
    private readonly IDbConnectionFactory _db;
    public ReviewLogRepository(IDbConnectionFactory db) => _db = db;

    public long Add(ReviewLog log)
    {
        using var c = _db.Open();
        const string sql = """
            INSERT INTO ReviewLog (CardId, ProfileId, ReviewedAt, Grade, ResponseMs, Mode, IntervalBefore, IntervalAfter, XpAwarded)
            VALUES (@CardId, @ProfileId, @ReviewedAt, @Grade, @ResponseMs, @Mode, @IntervalBefore, @IntervalAfter, @XpAwarded);
            SELECT last_insert_rowid();
            """;
        var id = c.ExecuteScalar<long>(sql, log);
        log.Id = id;
        return id;
    }

    public void Delete(long id)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM ReviewLog WHERE Id=@id", new { id });
    }

    public IReadOnlyList<ReviewLog> GetByProfile(int profileId, int limit = 1000)
    {
        using var c = _db.Open();
        return c.Query<ReviewLog>(
            "SELECT * FROM ReviewLog WHERE ProfileId=@profileId ORDER BY ReviewedAt DESC, Id DESC LIMIT @limit",
            new { profileId, limit = Math.Clamp(limit, 1, 2000000) }).ToList();
    }

    public double? GetAverageResponseMs(int profileId)
    {
        using var c = _db.Open();
        // Виключаємо режим «навчання наперед» (4) і міні-ігри (5), де час відповіді не вимірюється.
        return c.ExecuteScalar<double?>(
            "SELECT AVG(ResponseMs) FROM ReviewLog WHERE ProfileId=@profileId AND Mode NOT IN (4, 5) AND ResponseMs > 0",
            new { profileId });
    }

    public void DeleteByProfile(int profileId)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM ReviewLog WHERE ProfileId=@profileId", new { profileId });
    }
}

public sealed class DailyStatsRepository : IDailyStatsRepository
{
    private readonly IDbConnectionFactory _db;
    public DailyStatsRepository(IDbConnectionFactory db) => _db = db;

    public DailyStats? Get(int profileId, DateOnly date)
    {
        using var c = _db.Open();
        return c.QuerySingleOrDefault<DailyStats>(
            "SELECT * FROM DailyStats WHERE ProfileId=@profileId AND Date=@date", new { profileId, date });
    }

    public IReadOnlyList<DailyStats> GetRange(int profileId, DateOnly from, DateOnly to)
    {
        using var c = _db.Open();
        return c.Query<DailyStats>(
            "SELECT * FROM DailyStats WHERE ProfileId=@profileId AND Date >= @from AND Date <= @to ORDER BY Date",
            new { profileId, from, to }).ToList();
    }

    public void Save(DailyStats stats)
    {
        using var c = _db.Open();
        const string sql = """
            INSERT INTO DailyStats (ProfileId, Date, NewCards, Reviews, CorrectCount, TimeSpentSec, XpEarned)
            VALUES (@ProfileId, @Date, @NewCards, @Reviews, @CorrectCount, @TimeSpentSec, @XpEarned)
            ON CONFLICT(ProfileId, Date) DO UPDATE SET
                NewCards = excluded.NewCards, Reviews = excluded.Reviews, CorrectCount = excluded.CorrectCount,
                TimeSpentSec = excluded.TimeSpentSec, XpEarned = excluded.XpEarned;
            """;
        c.Execute(sql, stats);
    }

    public void Delete(int profileId, DateOnly date)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM DailyStats WHERE ProfileId=@profileId AND Date=@date", new { profileId, date });
    }

    public void DeleteByProfile(int profileId)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM DailyStats WHERE ProfileId=@profileId", new { profileId });
    }
}

public sealed class GameResultRepository : IGameResultRepository
{
    private readonly IDbConnectionFactory _db;
    public GameResultRepository(IDbConnectionFactory db) => _db = db;

    public long Add(GameResult result)
    {
        using var c = _db.Open();
        const string sql = """
            INSERT INTO GameResult (ProfileId, Mode, Difficulty, Score, DurationSec, PlayedAt)
            VALUES (@ProfileId, @Mode, @Difficulty, @Score, @DurationSec, @PlayedAt);
            SELECT last_insert_rowid();
            """;
        var id = c.ExecuteScalar<long>(sql, result);
        result.Id = id;
        return id;
    }

    public IReadOnlyList<GameResult> GetByProfile(int profileId, GameMode? mode = null, int limit = 100)
    {
        using var c = _db.Open();
        var sql = mode is null
            ? "SELECT * FROM GameResult WHERE ProfileId=@profileId ORDER BY PlayedAt DESC, Id DESC LIMIT @limit"
            : "SELECT * FROM GameResult WHERE ProfileId=@profileId AND Mode=@mode ORDER BY PlayedAt DESC, Id DESC LIMIT @limit";
        return c.Query<GameResult>(sql, new { profileId, mode, limit = Math.Clamp(limit, 1, 200000) }).ToList();
    }

    public GameResult? GetBest(int profileId, GameMode mode, int? difficulty = null)
    {
        using var c = _db.Open();
        const string sql = """
            SELECT * FROM GameResult
            WHERE ProfileId=@profileId AND Mode=@mode AND (@difficulty IS NULL OR Difficulty=@difficulty) AND Score > 0
            ORDER BY Score DESC, DurationSec ASC, PlayedAt ASC, Id ASC LIMIT 1
            """;
        return c.QueryFirstOrDefault<GameResult>(sql, new { profileId, mode, difficulty });
    }

    public IReadOnlyList<GameRecord> GetRecords(int profileId)
    {
        using var c = _db.Open();
        var all = c.Query<GameResult>(
            "SELECT * FROM GameResult WHERE ProfileId=@profileId AND Score > 0 ORDER BY Score DESC, DurationSec ASC, PlayedAt ASC, Id ASC",
            new { profileId });
        var list = new List<GameRecord>();
        var seen = new HashSet<(GameMode, int)>();
        foreach (var g in all)
        {
            if (!seen.Add((g.Mode, g.Difficulty))) continue;
            list.Add(new GameRecord(g.Mode, g.Difficulty, g.Score, g.DurationSec, g.PlayedAt));
        }
        return list;
    }

    public void DeleteByProfile(int profileId)
    {
        using var c = _db.Open();
        c.Execute("DELETE FROM GameResult WHERE ProfileId=@profileId", new { profileId });
    }
}
