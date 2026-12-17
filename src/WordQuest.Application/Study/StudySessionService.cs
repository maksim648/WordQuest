using WordQuest.Application.Abstractions;
using WordQuest.Application.Services;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Scheduling;

namespace WordQuest.Application.Study;

public sealed record TodayOverview(
    DateOnly StudyDay,
    int ReviewsDone,
    int NewCardsDone,
    int TotalDone,
    int DailyGoal,
    bool GoalCompleted,
    int NewRemaining,
    int ReviewRemaining,
    int DueReviews,
    int DueLearning,
    int NewAvailable,
    bool HasCardsToStudy)
{
    public double GoalProgress => DailyGoal <= 0 ? 1 : Math.Clamp(TotalDone / (double)DailyGoal, 0, 1);
}

/// <summary>Створення навчальних сесій і зведення «на сьогодні» (FR-13, SRS-4, SRS-5).</summary>
public sealed class StudySessionService
{
    private readonly ICardRepository _cards;
    private readonly IReviewLogRepository _logs;
    private readonly IDailyStatsRepository _dailyStats;
    private readonly IProfileMetricRepository _metrics;
    private readonly IAchievementRepository _achievements;
    private readonly IProfileRepository _profiles;
    private readonly ISourceRepository _sources;
    private readonly SettingsService _settings;
    private readonly GamificationService _gamification;
    private readonly ISchedulingAlgorithm _algorithm;
    private readonly IClock _clock;

    public StudySessionService(
        ICardRepository cards,
        IReviewLogRepository logs,
        IDailyStatsRepository dailyStats,
        IProfileMetricRepository metrics,
        IAchievementRepository achievements,
        IProfileRepository profiles,
        ISourceRepository sources,
        SettingsService settings,
        GamificationService gamification,
        ISchedulingAlgorithm algorithm,
        IClock clock)
    {
        _cards = cards;
        _logs = logs;
        _dailyStats = dailyStats;
        _metrics = metrics;
        _achievements = achievements;
        _profiles = profiles;
        _sources = sources;
        _settings = settings;
        _gamification = gamification;
        _algorithm = algorithm;
        _clock = clock;
    }

    public StudySession CreateSession(Profile profile, int? deckId, ReviewMode mode, int? maxCards = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (mode == ReviewMode.MiniGame)
            throw new ArgumentException("Для міні-ігор використовуйте окремий сервіс.", nameof(mode));

        var now = _clock.Now;
        var settings = _settings.Get(profile.Id);
        IReadOnlyList<CardWithSchedule> raw;

        if (mode == ReviewMode.Preview)
        {
            raw = _cards.GetPreviewQueue(profile.Id, now, deckId, maxCards is > 0 ? maxCards.Value : 50);
        }
        else
        {
            var studyDay = StudyDayCalculator.GetStudyDay(now, TimeSpan.FromHours(settings.DayStartHour), _clock.TimeZone);
            var stats = _dailyStats.Get(profile.Id, studyDay);
            var newLimit = Math.Max(0, settings.NewCardsPerDay - (stats?.NewCards ?? 0));
            var reviewLimit = Math.Max(0, settings.ReviewsPerDay - (stats?.Reviews ?? 0));
            raw = _cards.GetDueQueue(profile.Id, now, deckId, newLimit, reviewLimit);
            if (maxCards is > 0 && raw.Count > maxCards.Value) raw = raw.Take(maxCards.Value).ToList();
        }

        var items = raw.Select(r => new CardWithSchedule { Card = r.Card, Schedule = r.Schedule }).ToList();

        var pool = new List<string>();
        if (mode is ReviewMode.Choice or ReviewMode.Listening)
        {
            pool.AddRange(items.Where(i => i.Card.Translation.Length > 0).Select(i => i.Card.Translation));
            if (pool.Distinct().Count() < 8)
            {
                var extra = deckId is int d
                    ? _cards.GetByDeck(d)
                    : _cards.Search(new CardFilter { ProfileId = profile.Id }, 300);
                pool.AddRange(extra.Where(i => i.Card.Translation.Length > 0).Select(i => i.Card.Translation));
            }
            pool = pool.Distinct().ToList();
        }

        return new StudySession(
            profile, deckId, mode, items, pool,
            _cards, _logs, _dailyStats, _metrics, _achievements, _profiles, _sources,
            _settings, _gamification, _algorithm, _clock);
    }

    public TodayOverview GetTodayOverview(int profileId, int? deckId = null)
    {
        var settings = _settings.Get(profileId);
        var now = _clock.Now;
        var studyDay = StudyDayCalculator.GetStudyDay(now, TimeSpan.FromHours(settings.DayStartHour), _clock.TimeZone);
        var stats = _dailyStats.Get(profileId, studyDay);
        var counts = _cards.GetCounts(profileId, now, deckId);

        var reviewsDone = stats?.Reviews ?? 0;
        var newDone = stats?.NewCards ?? 0;
        var totalDone = reviewsDone + newDone;
        var goal = Math.Max(1, settings.DailyGoalCards);

        var newRemaining = Math.Max(0, settings.NewCardsPerDay - newDone);
        var reviewRemaining = Math.Max(0, settings.ReviewsPerDay - reviewsDone);
        var dueReviews = counts.Review + counts.Mastered + counts.Learning;
        var newAvailable = Math.Min(counts.New, newRemaining);

        var hasCards = dueReviews > 0 || newAvailable > 0;
        return new TodayOverview(
            studyDay, reviewsDone, newDone, totalDone, goal, totalDone >= goal,
            newRemaining, reviewRemaining, counts.Learning + counts.Review + counts.Mastered, counts.Learning, counts.New, hasCards);
    }
}
