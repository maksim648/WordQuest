using WordQuest.Application.Abstractions;
using WordQuest.Application.Study;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.Domain.Scheduling;

namespace WordQuest.Application.Services;

public sealed record DashboardStats(
    int TotalCards,
    int NewCount,
    int LearningCount,
    int ReviewCount,
    int MasteredCount,
    long WordsLearned,
    double Accuracy,
    double? AvgResponseMs,
    long TotalReviews,
    long CorrectAnswers,
    long TotalXp,
    int Level,
    string LevelTitle,
    string LevelIcon,
    int Crystals,
    int CurrentStreak,
    int BestStreak,
    int Freezes,
    int UnlockedAchievements,
    int TotalAchievements,
    TodayOverview Today);

public sealed record HeatmapDay(DateOnly Date, int Reviews, int Xp, int Level);

public sealed record ForecastDay(DateOnly Date, int DueCount, bool IsToday);

public enum ActivityPeriod
{
    Week = 0,
    Month = 1,
    Year = 2,
}

public sealed record ActivityPoint(string Label, int Reviews, int Xp, int NewCards, int Correct, DateOnly From, DateOnly To);

/// <summary>Статистика: дашборд, теплова карта активності, прогноз навантаження, графіки (FR-23 – FR-26).</summary>
public sealed class StatisticsService
{
    private readonly ICardRepository _cards;
    private readonly IReviewLogRepository _logs;
    private readonly IDailyStatsRepository _dailyStats;
    private readonly IProfileMetricRepository _metrics;
    private readonly AchievementService _achievements;
    private readonly StudySessionService _study;
    private readonly SettingsService _settings;
    private readonly IClock _clock;

    public StatisticsService(
        ICardRepository cards,
        IReviewLogRepository logs,
        IDailyStatsRepository dailyStats,
        IProfileMetricRepository metrics,
        AchievementService achievements,
        StudySessionService study,
        SettingsService settings,
        IClock clock)
    {
        _cards = cards;
        _logs = logs;
        _dailyStats = dailyStats;
        _metrics = metrics;
        _achievements = achievements;
        _study = study;
        _settings = settings;
        _clock = clock;
    }

    public DateOnly Today(int profileId) => _study.GetTodayOverview(profileId).StudyDay;

    public DashboardStats GetDashboard(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = _clock.Now;
        var counts = _cards.GetCounts(profile.Id, now);
        var metrics = _metrics.GetAll(profile.Id);
        var total = metrics.GetValueOrDefault(AchievementMetrics.TotalAnswers);
        var correct = metrics.GetValueOrDefault(AchievementMetrics.CorrectAnswers);
        var accuracy = total > 0 ? correct / (double)total : 0;
        var learnedMetric = metrics.GetValueOrDefault(AchievementMetrics.WordsLearned);
        var graduated = counts.Review + counts.Mastered;
        var levelInfo = LevelSystem.GetLevelInfo(profile.Xp, _settings.GetLevelOptions(profile.Id));
        var today = _study.GetTodayOverview(profile.Id);

        return new DashboardStats(
            TotalCards: counts.Total,
            NewCount: counts.New,
            LearningCount: counts.Learning,
            ReviewCount: counts.Review,
            MasteredCount: counts.Mastered,
            WordsLearned: Math.Max(learnedMetric, graduated),
            Accuracy: accuracy,
            AvgResponseMs: _logs.GetAverageResponseMs(profile.Id),
            TotalReviews: Math.Max(total, metrics.GetValueOrDefault(AchievementMetrics.ReviewsTotal)),
            CorrectAnswers: correct,
            TotalXp: profile.Xp,
            Level: levelInfo.Level,
            LevelTitle: levelInfo.Title,
            LevelIcon: levelInfo.Icon,
            Crystals: profile.Crystals,
            CurrentStreak: StreakLogic.GetEffectiveStreak(GamificationService.ToStreak(profile), today.StudyDay),
            BestStreak: profile.BestStreak,
            Freezes: profile.Freezes,
            UnlockedAchievements: _achievements.CountUnlocked(profile.Id),
            TotalAchievements: AchievementCatalog.Defaults.Count,
            Today: today);
    }

    /// <summary>Теплова карта активності (календар на кшталт GitHub).</summary>
    public IReadOnlyList<HeatmapDay> GetHeatmap(int profileId, DateOnly endDay, int days = 371)
    {
        days = Math.Clamp(days, 1, 800);
        var start = endDay.AddDays(-(days - 1));
        var stats = _dailyStats.GetRange(profileId, start, endDay).ToDictionary(s => s.Date);
        var list = new List<HeatmapDay>(days);
        for (var d = start; d <= endDay; d = d.AddDays(1))
        {
            var s = stats.GetValueOrDefault(d);
            var reviews = s?.Reviews ?? 0;
            var level = reviews == 0 ? 0 : reviews < 10 ? 1 : reviews < 25 ? 2 : reviews < 50 ? 3 : 4;
            list.Add(new HeatmapDay(d, reviews, s?.XpEarned ?? 0, level));
        }
        return list;
    }

    /// <summary>Прогноз кількості повторень на найближчі <paramref name="days"/> днів (FR-25).</summary>
    public IReadOnlyList<ForecastDay> GetForecast(int profileId, int days = 30)
    {
        days = Math.Clamp(days, 1, 90);
        var settings = _settings.Get(profileId);
        var dayStart = TimeSpan.FromHours(settings.DayStartHour);
        var tz = _clock.TimeZone;
        var today = StudyDayCalculator.GetStudyDay(_clock.Now, dayStart, tz);
        var untilDay = today.AddDays(days);
        var until = StudyDayCalculator.GetStudyDayStart(untilDay.AddDays(1), dayStart, tz);

        var counts = new int[days];
        foreach (var entry in _cards.GetReviewDueEntries(profileId, until))
        {
            var dueDay = StudyDayCalculator.GetStudyDay(entry.DueAt, dayStart, tz);
            var offset = dueDay.DayNumber - today.DayNumber;
            if (offset < 0) offset = 0; // прострочені — на сьогодні
            if (offset >= days) continue;
            counts[offset]++;
        }

        var result = new List<ForecastDay>(days);
        for (var i = 0; i < days; i++) result.Add(new ForecastDay(today.AddDays(i), counts[i], i == 0));
        return result;
    }

    /// <summary>Активність за тиждень / місяць / рік (FR-26).</summary>
    public IReadOnlyList<ActivityPoint> GetActivity(int profileId, ActivityPeriod period, DateOnly endDay)
    {
        if (period == ActivityPeriod.Year)
        {
            var startMonth = new DateOnly(endDay.Year, endDay.Month, 1).AddMonths(-11);
            var start = startMonth;
            var data = _dailyStats.GetRange(profileId, start, endDay);
            var byMonth = data.GroupBy(s => new DateOnly(s.Date.Year, s.Date.Month, 1)).ToDictionary(g => g.Key, g => g.ToList());
            var points = new List<ActivityPoint>(12);
            for (var i = 0; i < 12; i++)
            {
                var month = startMonth.AddMonths(i);
                var list = byMonth.GetValueOrDefault(month) ?? new List<Domain.Entities.DailyStats>();
                var from = month;
                var to = month.AddMonths(1).AddDays(-1);
                if (to > endDay) to = endDay;
                points.Add(new ActivityPoint(
                    MonthShort(month.Month),
                    list.Sum(s => s.Reviews),
                    list.Sum(s => s.XpEarned),
                    list.Sum(s => s.NewCards),
                    list.Sum(s => s.CorrectCount),
                    from, to));
            }
            return points;
        }

        var days = period == ActivityPeriod.Week ? 7 : 30;
        var rangeStart = endDay.AddDays(-(days - 1));
        var stats = _dailyStats.GetRange(profileId, rangeStart, endDay).ToDictionary(s => s.Date);
        var result = new List<ActivityPoint>(days);
        for (var d = rangeStart; d <= endDay; d = d.AddDays(1))
        {
            var s = stats.GetValueOrDefault(d);
            var label = period == ActivityPeriod.Week ? WeekdayShort(d.DayOfWeek) : d.ToString("dd.MM");
            result.Add(new ActivityPoint(
                label,
                s?.Reviews ?? 0,
                s?.XpEarned ?? 0,
                s?.NewCards ?? 0,
                s?.CorrectCount ?? 0,
                d, d));
        }
        return result;
    }

    public static string WeekdayShort(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "пн",
        DayOfWeek.Tuesday => "вт",
        DayOfWeek.Wednesday => "ср",
        DayOfWeek.Thursday => "чт",
        DayOfWeek.Friday => "пт",
        DayOfWeek.Saturday => "сб",
        _ => "нд",
    };

    public static string MonthShort(int month) => month switch
    {
        1 => "січ",
        2 => "лют",
        3 => "бер",
        4 => "кві",
        5 => "тра",
        6 => "чер",
        7 => "лип",
        8 => "сер",
        9 => "вер",
        10 => "жов",
        11 => "лис",
        _ => "гру",
    };
}
