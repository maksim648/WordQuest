using WordQuest.Application.Abstractions;
using WordQuest.Application.Events;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.Domain.Scheduling;

namespace WordQuest.Application.Services;

public sealed class ReviewCompletion
{
    public int CardId { get; init; }
    public bool IsBookSourced { get; init; }
    public bool IsNewlyLearned { get; init; }
    public bool FirstAttemptForCardInSession { get; init; } = true;
    public Grade Grade { get; init; }
    public ReviewMode Mode { get; init; }
    public int ResponseMs { get; init; }
}

public sealed record ReviewReward(
    int XpAwarded,
    int DailyGoalBonus,
    bool DailyGoalCompleted,
    IReadOnlyList<AchievementDefinition> NewlyUnlocked,
    long TotalXp,
    int Level,
    int Crystals);

public sealed record SessionSummaryInput(
    ReviewMode Mode, int TotalAnswers, int CorrectAnswers, int DurationSec, int CardsInSession, int XpEarned);

public sealed record SessionReward(IReadOnlyList<AchievementDefinition> NewlyUnlocked, long TotalXp);

public sealed record GameReward(
    int XpAwarded,
    bool IsWin,
    bool IsNewRecord,
    bool GamificationEnabled,
    IReadOnlyList<AchievementDefinition> NewlyUnlocked,
    long TotalXp);

/// <summary>
/// Гейміфікація: XP, рівні, кристали, серії, денна ціль, метрики досягнень (розділ 5).
/// </summary>
public sealed class GamificationService
{
    private readonly IProfileRepository _profiles;
    private readonly IDailyStatsRepository _dailyStats;
    private readonly IGameResultRepository _gameResults;
    private readonly AchievementService _achievements;
    private readonly SettingsService _settings;
    private readonly IEventBus _bus;
    private readonly IClock _clock;

    public GamificationService(
        IProfileRepository profiles,
        IDailyStatsRepository dailyStats,
        IGameResultRepository gameResults,
        AchievementService achievements,
        SettingsService settings,
        IEventBus bus,
        IClock clock)
    {
        _profiles = profiles;
        _dailyStats = dailyStats;
        _gameResults = gameResults;
        _achievements = achievements;
        _settings = settings;
        _bus = bus;
        _clock = clock;
    }

    public DateOnly GetStudyDay(int profileId) => StudyDayCalculator.GetStudyDay(_clock.Now, _settings.DayStart(profileId), _clock.TimeZone);

    /// <summary>Обробка однієї відповіді в навчальній сесії. Повертає нагороди для відображення.</summary>
    public ReviewReward RegisterReview(Profile profile, ReviewCompletion c)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(c);

        var settings = _settings.Get(profile.Id);
        var xpOptions = _settings.GetXpOptions(profile.Id);
        var levelOptions = _settings.GetLevelOptions(profile.Id);
        var studyDay = GetStudyDay(profile.Id);

        // SRS-5: «навчання наперед» не впливає ні на статистику, ні на винагороди.
        if (c.Mode == ReviewMode.Preview)
            return new ReviewReward(0, 0, false, Array.Empty<AchievementDefinition>(), profile.Xp, profile.Level, profile.Crystals);

        var enabled = xpOptions.GamificationEnabled;
        var correct = XpRules.IsCorrect(c.Grade);

        var stats = _dailyStats.Get(profile.Id, studyDay) ?? new DailyStats { ProfileId = profile.Id, Date = studyDay };
        stats.Reviews += 1;
        if (correct) stats.CorrectCount += 1;
        if (c.IsNewlyLearned) stats.NewCards += 1;

        var xp = 0;
        if (enabled)
        {
            var effectiveStreak = StreakLogic.GetEffectiveStreak(ToStreak(profile), studyDay);
            xp = XpRules.CalculateReviewXp(new ReviewXpContext
            {
                Grade = c.Grade,
                Mode = c.Mode,
                ResponseMs = c.ResponseMs,
                IsFirstAttemptForCardInSession = c.FirstAttemptForCardInSession,
                IsNewlyLearned = c.IsNewlyLearned,
                StreakDays = effectiveStreak,
            }, xpOptions);

            if (xp > 0) AddXp(profile, xp, levelOptions);
            stats.XpEarned += xp;

            UpdateReviewMetrics(profile.Id, c, correct, xpOptions);
        }

        var goalCompleted = false;
        var goalBonus = 0;
        if (enabled)
            (goalCompleted, goalBonus) = CheckDailyGoal(profile, stats, studyDay, settings, xpOptions, levelOptions);

        _dailyStats.Save(stats);

        var unlocked = enabled ? _achievements.Evaluate(profile) : Array.Empty<AchievementDefinition>();
        _profiles.Update(profile);
        _bus.Publish(new CardReviewedEvent(profile.Id, c.CardId, c.Grade, c.Mode, c.ResponseMs, xp + goalBonus, c.IsNewlyLearned));

        return new ReviewReward(xp, goalBonus, goalCompleted, unlocked, profile.Xp, profile.Level, profile.Crystals);
    }

    private void UpdateReviewMetrics(int profileId, ReviewCompletion c, bool correct, XpOptions xpOptions)
    {
        _achievements.AddMetric(profileId, AchievementMetrics.TotalAnswers, 1);
        _achievements.AddMetric(profileId, AchievementMetrics.ReviewsTotal, 1);

        if (correct)
        {
            _achievements.AddMetric(profileId, AchievementMetrics.CorrectAnswers, 1);
            var current = _achievements.GetMetric(profileId, AchievementMetrics.CorrectStreakCurrent) + 1;
            _achievements.SetMetric(profileId, AchievementMetrics.CorrectStreakCurrent, current);
            _achievements.MaxMetric(profileId, AchievementMetrics.BestCorrectStreak, current);
            if (c.ResponseMs >= xpOptions.MinResponseMsForXp && c.ResponseMs <= 4000)
                _achievements.AddMetric(profileId, AchievementMetrics.FastCorrectAnswers, 1);
        }
        else
        {
            _achievements.SetMetric(profileId, AchievementMetrics.CorrectStreakCurrent, 0);
        }

        var total = _achievements.GetMetric(profileId, AchievementMetrics.TotalAnswers);
        var correctTotal = _achievements.GetMetric(profileId, AchievementMetrics.CorrectAnswers);
        if (total >= 500 && correctTotal * 100 >= total * 90)
            _achievements.SetMetric(profileId, AchievementMetrics.Accuracy90Qualified, 1);

        if (c.IsNewlyLearned)
        {
            _achievements.AddMetric(profileId, AchievementMetrics.WordsLearned, 1);
            if (c.IsBookSourced) _achievements.AddMetric(profileId, AchievementMetrics.BookWordsLearned, 1);
        }
    }

    private (bool Completed, int Bonus) CheckDailyGoal(
        Profile profile, DailyStats stats, DateOnly studyDay, AppSettings settings, XpOptions xpOptions, LevelSystemOptions levelOptions)
    {
        if (stats.NewCards + stats.Reviews < settings.DailyGoalCards) return (false, 0);
        if (profile.LastGoalBonusDay == studyDay) return (false, 0);

        profile.LastGoalBonusDay = studyDay;
        var bonus = XpRules.DailyGoalBonus(xpOptions);
        if (bonus > 0)
        {
            AddXp(profile, bonus, levelOptions);
            stats.XpEarned += bonus;
        }
        if (!xpOptions.GamificationEnabled) return (true, bonus);

        var state = ToStreak(profile);
        var gap = StreakLogic.DaysSinceLastGoal(state, studyDay);
        var update = StreakLogic.ApplyGoalCompleted(state, studyDay);
        CopyStreak(state, profile);

        // Повернення після 7+ днів перерви (приховане досягнення).
        if (update.StreakBroken && gap >= 8)
            _achievements.AddMetric(profile.Id, AchievementMetrics.Comebacks, 1);
        if (update.FreezesUsed > 0)
            _achievements.AddMetric(profile.Id, AchievementMetrics.FreezesUsed, update.FreezesUsed);
        _achievements.MaxMetric(profile.Id, AchievementMetrics.BestStreak, profile.BestStreak);
        _achievements.AddMetric(profile.Id, AchievementMetrics.DailyGoalsCompleted, 1);

        _bus.Publish(new DailyGoalCompletedEvent(profile.Id, studyDay, profile.CurrentStreak, bonus));
        if (update.FreezeEarned) _bus.Publish(new FreezeEarnedEvent(profile.Id, profile.Freezes));
        return (true, bonus);
    }

    /// <summary>Завершення сесії: облік часу, «нічних»/«ранкових» сесій, бездоганних сесій, марафонів.</summary>
    public SessionReward RegisterSessionCompleted(Profile profile, SessionSummaryInput s)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(s);

        var xpOptions = _settings.GetXpOptions(profile.Id);
        var studyDay = GetStudyDay(profile.Id);

        if (s.Mode == ReviewMode.Preview)
        {
            _bus.Publish(new SessionCompletedEvent(profile.Id, s.Mode, s.TotalAnswers, s.CorrectAnswers, s.DurationSec, 0));
            return new SessionReward(Array.Empty<AchievementDefinition>(), profile.Xp);
        }

        var stats = _dailyStats.Get(profile.Id, studyDay) ?? new DailyStats { ProfileId = profile.Id, Date = studyDay };
        stats.TimeSpentSec += Math.Max(0, s.DurationSec);
        _dailyStats.Save(stats);

        if (!xpOptions.GamificationEnabled)
        {
            _bus.Publish(new SessionCompletedEvent(profile.Id, s.Mode, s.TotalAnswers, s.CorrectAnswers, s.DurationSec, s.XpEarned));
            return new SessionReward(Array.Empty<AchievementDefinition>(), profile.Xp);
        }

        _achievements.MaxMetric(profile.Id, AchievementMetrics.LongestSessionCards, s.CardsInSession);
        var hour = TimeZoneInfo.ConvertTime(_clock.Now, _clock.TimeZone).Hour;
        if (hour < 4) _achievements.AddMetric(profile.Id, AchievementMetrics.NightSessions, 1);
        else if (hour < 7) _achievements.AddMetric(profile.Id, AchievementMetrics.EarlySessions, 1);

        if (s.TotalAnswers >= 10 && s.CorrectAnswers == s.TotalAnswers)
            _achievements.AddMetric(profile.Id, AchievementMetrics.PerfectSessions, 1);

        var unlocked = _achievements.Evaluate(profile);
        _profiles.Update(profile);
        _bus.Publish(new SessionCompletedEvent(profile.Id, s.Mode, s.TotalAnswers, s.CorrectAnswers, s.DurationSec, s.XpEarned));
        return new SessionReward(unlocked, profile.Xp);
    }

    /// <summary>Завершення міні-гри: рекорд, XP, метрики досягнень.</summary>
    public GameReward RegisterGame(
        Profile profile, GameMode mode, int difficulty, int score, int wrongAttempts, int durationSec, bool isWin)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var settings = _settings.Get(profile.Id);
        var xpOptions = _settings.GetXpOptions(profile.Id);
        var levelOptions = _settings.GetLevelOptions(profile.Id);
        var studyDay = GetStudyDay(profile.Id);
        var now = _clock.Now;

        score = Math.Max(0, score);
        var previousBest = _gameResults.GetBest(profile.Id, mode, difficulty)?.Score ?? int.MinValue;
        var isRecord = score > previousBest && score > 0;

        _gameResults.Add(new GameResult
        {
            ProfileId = profile.Id,
            Mode = mode,
            Difficulty = difficulty,
            Score = score,
            DurationSec = Math.Max(0, durationSec),
            PlayedAt = now,
        });

        var enabled = xpOptions.GamificationEnabled;
        var win = isWin || XpRules.IsWinByScore(mode, score, xpOptions);
        var xp = 0;
        IReadOnlyList<AchievementDefinition> unlocked = Array.Empty<AchievementDefinition>();

        if (enabled)
        {
            var effectiveStreak = StreakLogic.GetEffectiveStreak(ToStreak(profile), studyDay);
            xp = XpRules.CalculateGameXp(new GameXpContext
            {
                Mode = mode,
                Score = score,
                WrongAttempts = wrongAttempts,
                IsWin = win,
                StreakDays = effectiveStreak,
            }, xpOptions);
            if (xp > 0) AddXp(profile, xp, levelOptions);

            _achievements.AddMetric(profile.Id, AchievementMetrics.GamesTotalPlayed, 1);
            if (score > 0)
            {
                switch (mode)
                {
                    case GameMode.Lightning:
                        _achievements.MaxMetric(profile.Id, AchievementMetrics.LightningBest, score);
                        break;
                    case GameMode.Survival:
                        _achievements.MaxMetric(profile.Id, AchievementMetrics.SurvivalBest, score);
                        break;
                    case GameMode.Pairs:
                        if (win)
                        {
                            _achievements.AddMetric(profile.Id, AchievementMetrics.PairsCleared, 1);
                            if (durationSec <= settings.PairsFastSeconds)
                                _achievements.AddMetric(profile.Id, AchievementMetrics.PairsFastCleared, 1);
                        }
                        break;
                }
            }

            var stats = _dailyStats.Get(profile.Id, studyDay) ?? new DailyStats { ProfileId = profile.Id, Date = studyDay };
            stats.XpEarned += xp;
            stats.TimeSpentSec += Math.Max(0, durationSec);
            _dailyStats.Save(stats);

            unlocked = _achievements.Evaluate(profile);
        }

        _profiles.Update(profile);
        _bus.Publish(new GameFinishedEvent(profile.Id, mode, difficulty, score, Math.Max(0, durationSec), xp, win, isRecord));
        return new GameReward(xp, win, isRecord, enabled, unlocked, profile.Xp);
    }

    /// <summary>Нарахування XP із підвищенням рівня та кристалами за нові рівні.</summary>
    public int AddXp(Profile profile, int amount, LevelSystemOptions levelOptions)
    {
        if (amount <= 0) return 0;
        var oldXp = profile.Xp;
        var oldLevel = LevelSystem.LevelFromXp(oldXp, levelOptions);
        var newXp = oldXp + amount;
        var newLevel = LevelSystem.LevelFromXp(newXp, levelOptions);
        var gained = LevelSystem.LevelsGained(oldXp, newXp, levelOptions);
        var crystals = gained.Count * levelOptions.CrystalsPerLevel;

        profile.Xp = newXp;
        profile.Level = newLevel;
        profile.Crystals += crystals;

        if (newLevel > oldLevel)
        {
            var (title, icon) = LevelSystem.GetTitle(newLevel);
            _bus.Publish(new LevelUpEvent(profile.Id, oldLevel, newLevel, crystals, title, icon));
        }
        return amount;
    }

    /// <summary>Ручне використання заморозки для пропущеного дня (якщо користувач ще не виконав ціль сьогодні).</summary>
    public bool TryUseFreezeForMissedDay(Profile profile)
    {
        var studyDay = GetStudyDay(profile.Id);
        var state = ToStreak(profile);
        if (!StreakLogic.TryUseFreezeForMissedDay(state, studyDay)) return false;
        CopyStreak(state, profile);
        _achievements.AddMetric(profile.Id, AchievementMetrics.FreezesUsed, 1);
        _achievements.Evaluate(profile);
        _profiles.Update(profile);
        return true;
    }

    public static StreakState ToStreak(Profile p) => new()
    {
        Current = p.CurrentStreak,
        Best = p.BestStreak,
        Freezes = p.Freezes,
        LastGoalDay = p.LastGoalDay,
        GoalsCompleted = 0,
    };

    public static void CopyStreak(StreakState s, Profile p)
    {
        p.CurrentStreak = s.Current;
        p.BestStreak = s.Best;
        p.Freezes = s.Freezes;
        p.LastGoalDay = s.LastGoalDay;
    }
}
