using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;

namespace WordQuest.Application.Abstractions;

public sealed class CardFilter
{
    public int ProfileId { get; init; }
    public int? DeckId { get; init; }
    public string? Search { get; init; }
    public int? TagId { get; init; }
    public CardFilterStatus Status { get; init; } = CardFilterStatus.All;
    public bool IncludeArchivedDecks { get; init; }
}

public sealed record ScheduleCounts(int New, int Learning, int Review, int Mastered, int DueNow)
{
    public int Total => New + Learning + Review + Mastered;
}

public sealed record DueEntry(int CardId, ScheduleState State, DateTimeOffset DueAt);

public sealed record GameRecord(GameMode Mode, int Difficulty, int BestScore, int BestDurationSec, DateTimeOffset AchievedAt);

public interface IProfileRepository
{
    IReadOnlyList<Profile> GetAll();
    Profile? Get(int id);
    int Create(Profile profile);
    void Update(Profile profile);
    void Delete(int id);
}

public interface IDeckRepository
{
    IReadOnlyList<Deck> GetAllByProfile(int profileId);
    IReadOnlyList<Deck> GetByProfile(int profileId, bool includeArchived = false);
    Deck? Get(int id);
    int Create(Deck deck);
    void Update(Deck deck);
    void Delete(int id);
    int CountByProfile(int profileId);
}

public interface ICardRepository
{
    CardWithSchedule? Get(int cardId);
    IReadOnlyList<CardWithSchedule> GetByDeck(int deckId);
    IReadOnlyList<CardWithSchedule> Search(CardFilter filter, int limit = 500);
    IReadOnlyList<CardWithSchedule> GetDueQueue(int profileId, DateTimeOffset now, int? deckId, int newLimit, int reviewLimit);
    /// <summary>Черга для режиму «навчання наперед» (SRS-5): майбутні повторення + нові картки, без зміни розкладу.</summary>
    IReadOnlyList<CardWithSchedule> GetPreviewQueue(int profileId, DateTimeOffset now, int? deckId, int limit);
    ScheduleCounts GetCounts(int profileId, DateTimeOffset now, int? deckId = null);
    IReadOnlyDictionary<int, ScheduleCounts> GetCountsByDeck(int profileId, DateTimeOffset now);
    IReadOnlyList<DueEntry> GetReviewDueEntries(int profileId, DateTimeOffset until);
    int Create(Card card, CardSchedule schedule);
    void Update(Card card);
    void Delete(IReadOnlyList<int> cardIds);
    void Move(IReadOnlyList<int> cardIds, int targetDeckId);
    void ResetProgress(IReadOnlyList<int> cardIds);
    void ResetProgressByDeck(int deckId);
    void SaveSchedule(CardSchedule schedule);
    bool IsWordInDeck(int deckId, string word, int? excludeCardId = null);
    int CountByDeck(int deckId);
    /// <summary>Усі слова й переклади профілю (нижній регістр) — для фільтрації «вже відомих» під час імпорту.</summary>
    IReadOnlySet<string> GetKnownWords(int profileId);
    /// <summary>Пул карток для міні-ігор: спершу закріплені/у повторенні, далі в навчанні та нові; лише з непорожнім перекладом.</summary>
    IReadOnlyList<CardWithSchedule> GetGamePool(int profileId, int? deckId, int limit = 400);
}

public interface IReviewLogRepository
{
    long Add(ReviewLog log);
    void Delete(long id);
    IReadOnlyList<ReviewLog> GetByProfile(int profileId, int limit = 1000);
    double? GetAverageResponseMs(int profileId);
    void DeleteByProfile(int profileId);
}

public interface IDailyStatsRepository
{
    DailyStats? Get(int profileId, DateOnly date);
    IReadOnlyList<DailyStats> GetRange(int profileId, DateOnly from, DateOnly to);
    void Save(DailyStats stats);
    void Delete(int profileId, DateOnly date);
    void DeleteByProfile(int profileId);
}

public interface IGameResultRepository
{
    long Add(GameResult result);
    IReadOnlyList<GameResult> GetByProfile(int profileId, GameMode? mode = null, int limit = 100);
    GameResult? GetBest(int profileId, GameMode mode, int? difficulty = null);
    IReadOnlyList<GameRecord> GetRecords(int profileId);
    void DeleteByProfile(int profileId);
}

public interface IAchievementRepository
{
    IReadOnlyList<Achievement> GetAll();
    IReadOnlyList<ProfileAchievement> GetUnlocked(int profileId);
    void Unlock(int profileId, int achievementId, DateTimeOffset unlockedAt);
    void Lock(int profileId, int achievementId);
    void DeleteUnlockedByProfile(int profileId);
}

public interface IProfileMetricRepository
{
    Dictionary<string, long> GetAll(int profileId);
    void Set(int profileId, string key, long value);
    void ReplaceAll(int profileId, IReadOnlyDictionary<string, long> values);
    void DeleteByProfile(int profileId);
}

public interface ISettingsRepository
{
    string? Get(int profileId, string key);
    IReadOnlyDictionary<string, string> GetAll(int profileId);
    void Set(int profileId, string key, string value);
    void Delete(int profileId, string key);
    void DeleteByProfile(int profileId);
}

public interface ISourceRepository
{
    Source? Get(int id);
    IReadOnlyList<Source> GetByProfile(int profileId);
    int Create(Source source);
    void DeleteByProfile(int profileId);
}

public interface ITagRepository
{
    IReadOnlyList<Tag> GetByProfile(int profileId);
    int GetOrCreate(int profileId, string name);
    void SetCardTags(int cardId, IReadOnlyList<int> tagIds);
    IReadOnlyList<Tag> GetTagsForCard(int cardId);
    void DeleteByProfile(int profileId);
}
