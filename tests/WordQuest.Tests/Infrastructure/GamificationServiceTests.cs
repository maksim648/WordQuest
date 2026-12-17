using FluentAssertions;
using WordQuest.Application.Events;
using WordQuest.Application.Services;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.Tests.Infrastructure;

namespace WordQuest.Tests.Infrastructure;

public class GamificationServiceTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static ReviewCompletion Completion(
        Grade grade = Grade.Good, ReviewMode mode = ReviewMode.Cards, int responseMs = 1000, int cardId = 1,
        bool newlyLearned = false, bool bookSourced = false, bool firstAttempt = true)
        => new()
        {
            CardId = cardId,
            Grade = grade,
            Mode = mode,
            ResponseMs = responseMs,
            IsNewlyLearned = newlyLearned,
            IsBookSourced = bookSourced,
            FirstAttemptForCardInSession = firstAttempt,
        };

    // ── RegisterReview ──────────────────────────────────────────────────────

    [Fact]
    public void RegisterReview_Preview_DoesNotAffectStatsMetricsXpOrSchedule()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var events = new List<CardReviewedEvent>();
        using var sub = host.Bus.Subscribe<CardReviewedEvent>(events.Add);

        var reward = host.Gamification.RegisterReview(p, Completion(mode: ReviewMode.Preview, responseMs: 2000, cardId: 42, newlyLearned: true));

        reward.XpAwarded.Should().Be(0);
        reward.DailyGoalBonus.Should().Be(0);
        reward.DailyGoalCompleted.Should().BeFalse();
        reward.NewlyUnlocked.Should().BeEmpty();
        reward.TotalXp.Should().Be(0);
        reward.Level.Should().Be(1);
        reward.Crystals.Should().Be(0);

        host.DailyStats.Get(p.Id, Today).Should().BeNull();
        host.Achievements.GetMetrics(p.Id).Should().BeEmpty();
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(0);

        events.Should().BeEmpty();
    }

    [Fact]
    public void RegisterReview_WithGamificationDisabled_CountsStatsButGivesNoXpOrMetrics()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.GamificationEnabled = false);
        var events = new List<CardReviewedEvent>();
        using var sub = host.Bus.Subscribe<CardReviewedEvent>(events.Add);

        var reward = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1500, newlyLearned: true));

        reward.XpAwarded.Should().Be(0);
        reward.DailyGoalBonus.Should().Be(0);
        reward.DailyGoalCompleted.Should().BeFalse();
        reward.NewlyUnlocked.Should().BeEmpty();
        reward.TotalXp.Should().Be(0);
        p.Xp.Should().Be(0);
        p.LastGoalBonusDay.Should().BeNull();

        var stats = host.DailyStats.Get(p.Id, Today)!;
        stats.Reviews.Should().Be(1);
        stats.CorrectCount.Should().Be(1);
        stats.NewCards.Should().Be(1);
        stats.XpEarned.Should().Be(0);

        host.Achievements.GetMetrics(p.Id).Should().BeEmpty();
        host.Achievements.CountUnlocked(p.Id).Should().Be(0);
        host.ProfileService.Get(p.Id)!.Crystals.Should().Be(0);
        events.Should().ContainSingle().Which.XpAwarded.Should().Be(0);
    }

    [Fact]
    public void RegisterReview_CorrectAndWrongAnswers_UpdateMetricsAndDailyStats()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var events = new List<CardReviewedEvent>();
        using var sub = host.Bus.Subscribe<CardReviewedEvent>(events.Add);

        // 1) Добре, рівно на межі мінімального часу → XP і «швидка» відповідь.
        var r1 = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 300, cardId: 10));
        r1.XpAwarded.Should().Be(10);
        // 2) Добре, рівно на верхній межі «швидкої» відповіді (4000 мс).
        host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 4000, cardId: 11)).XpAwarded.Should().Be(10);
        // 3) Добре, але повільно (4001 мс) → XP є, «швидкість» не зараховується.
        host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 4001, cardId: 12)).XpAwarded.Should().Be(10);
        // 4) Добре, але занадто швидко (299 мс) → XP немає, але відповідь правильна.
        host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 299, cardId: 13)).XpAwarded.Should().Be(0);
        // 5) «Не знаю» → XP немає, серія правильних відповідей скидається.
        host.Gamification.RegisterReview(p, Completion(Grade.Again, responseMs: 1000, cardId: 14)).XpAwarded.Should().Be(0);
        // 6) Нове слово з книги → XP 10 + 20 бонусу.
        var r6 = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000, cardId: 15, newlyLearned: true, bookSourced: true));

        r6.XpAwarded.Should().Be(30);
        r6.DailyGoalBonus.Should().Be(0);
        r6.DailyGoalCompleted.Should().BeFalse();
        r6.TotalXp.Should().Be(60);
        r6.Level.Should().Be(1);
        p.Xp.Should().Be(60);
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(60);

        var stats = host.DailyStats.Get(p.Id, Today)!;
        stats.Reviews.Should().Be(6);
        stats.CorrectCount.Should().Be(5);
        stats.NewCards.Should().Be(1);
        stats.XpEarned.Should().Be(60);

        host.Achievements.GetMetric(p.Id, AchievementMetrics.TotalAnswers).Should().Be(6);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.ReviewsTotal).Should().Be(6);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CorrectAnswers).Should().Be(5);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.FastCorrectAnswers).Should().Be(3);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CorrectStreakCurrent).Should().Be(1);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.BestCorrectStreak).Should().Be(4);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.WordsLearned).Should().Be(1);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.BookWordsLearned).Should().Be(1);

        events.Should().HaveCount(6);
        events[0].Should().Be(new CardReviewedEvent(p.Id, 10, Grade.Good, ReviewMode.Cards, 300, 10, false));
        events[3].Should().Be(new CardReviewedEvent(p.Id, 13, Grade.Good, ReviewMode.Cards, 299, 0, false));
        events[5].Should().Be(new CardReviewedEvent(p.Id, 15, Grade.Good, ReviewMode.Cards, 1000, 30, true));
    }

    [Fact]
    public void RegisterReview_WrongAnswer_KeepsBestCorrectStreak()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.Gamification.RegisterReview(p, Completion(Grade.Hard, responseMs: 1000));
        host.Gamification.RegisterReview(p, Completion(Grade.Easy, responseMs: 1000));
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CorrectStreakCurrent).Should().Be(2);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.BestCorrectStreak).Should().Be(2);

        host.Gamification.RegisterReview(p, Completion(Grade.Again, responseMs: 1000));
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CorrectStreakCurrent).Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.BestCorrectStreak).Should().Be(2);

        host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000));
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CorrectStreakCurrent).Should().Be(1);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.BestCorrectStreak).Should().Be(2);
    }

    [Fact]
    public void RegisterReview_HardGrade_IsCorrect_ButNoXpForRepeatInSession()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        host.Gamification.RegisterReview(p, Completion(Grade.Hard, responseMs: 1000)).XpAwarded.Should().Be(10);
        // Повторна відповідь на ту саму картку в сесії не дає XP.
        host.Gamification.RegisterReview(p, Completion(Grade.Easy, responseMs: 1000, firstAttempt: false)).XpAwarded.Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CorrectAnswers).Should().Be(2);
        p.Xp.Should().Be(10);
    }

    [Fact]
    public void RegisterReview_Accuracy90_UnlocksAt500AnswersWith90Percent()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.Achievements.SetMetric(p.Id, AchievementMetrics.TotalAnswers, 499);
        host.Achievements.SetMetric(p.Id, AchievementMetrics.CorrectAnswers, 449);

        var reward = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000));

        host.Achievements.GetMetric(p.Id, AchievementMetrics.TotalAnswers).Should().Be(500);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CorrectAnswers).Should().Be(450);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.Accuracy90Qualified).Should().Be(1);
        reward.NewlyUnlocked.Select(a => a.Code).Should().Contain("accuracy_90");
        host.Achievements.GetUnlockedMap(p.Id).Should().ContainKey("accuracy_90");
    }

    [Fact]
    public void RegisterReview_Below90Percent_DoesNotQualifyForAccuracy90()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.Achievements.SetMetric(p.Id, AchievementMetrics.TotalAnswers, 500);
        host.Achievements.SetMetric(p.Id, AchievementMetrics.CorrectAnswers, 449);

        var reward = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000));

        host.Achievements.GetMetric(p.Id, AchievementMetrics.TotalAnswers).Should().Be(501);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CorrectAnswers).Should().Be(450);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.Accuracy90Qualified).Should().Be(0);
        reward.NewlyUnlocked.Select(a => a.Code).Should().NotContain("accuracy_90");
    }

    [Fact]
    public void RegisterReview_DailyGoal_CompletesOncePerStudyDay_WithBonusAndStreak()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s =>
        {
            s.DailyGoalCards = 2;
            s.DailyGoalBonusXp = 50;
        });
        var goalEvents = new List<DailyGoalCompletedEvent>();
        var freezeEvents = new List<FreezeEarnedEvent>();
        using var s1 = host.Bus.Subscribe<DailyGoalCompletedEvent>(goalEvents.Add);
        using var s2 = host.Bus.Subscribe<FreezeEarnedEvent>(freezeEvents.Add);

        var r1 = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000));
        r1.XpAwarded.Should().Be(10);
        r1.DailyGoalBonus.Should().Be(0);
        r1.DailyGoalCompleted.Should().BeFalse();
        goalEvents.Should().BeEmpty();
        p.LastGoalBonusDay.Should().BeNull();
        p.CurrentStreak.Should().Be(0);

        var r2 = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000));
        r2.XpAwarded.Should().Be(10);
        r2.DailyGoalBonus.Should().Be(50);
        r2.DailyGoalCompleted.Should().BeTrue();
        r2.TotalXp.Should().Be(70);
        p.LastGoalBonusDay.Should().Be(Today);
        p.LastGoalDay.Should().Be(Today);
        p.CurrentStreak.Should().Be(1);
        p.BestStreak.Should().Be(1);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.DailyGoalsCompleted).Should().Be(1);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.BestStreak).Should().Be(1);
        host.ProfileService.Get(p.Id)!.CurrentStreak.Should().Be(1);
        host.ProfileService.Get(p.Id)!.LastGoalBonusDay.Should().Be(Today);
        goalEvents.Should().ContainSingle().Which.Should().Be(new DailyGoalCompletedEvent(p.Id, Today, 1, 50));
        freezeEvents.Should().BeEmpty();

        var r3 = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000));
        // Після виконання цілі серія = 1 → множник 1.05 → 10 × 1.05 = 10.5 → 11.
        r3.XpAwarded.Should().Be(11);
        r3.DailyGoalBonus.Should().Be(0);
        r3.DailyGoalCompleted.Should().BeFalse();
        r3.TotalXp.Should().Be(81);
        p.CurrentStreak.Should().Be(1);
        goalEvents.Should().ContainSingle();
        host.Achievements.GetMetric(p.Id, AchievementMetrics.DailyGoalsCompleted).Should().Be(1);

        var stats = host.DailyStats.Get(p.Id, Today)!;
        stats.Reviews.Should().Be(3);
        stats.XpEarned.Should().Be(81);
    }

    [Fact]
    public void RegisterReview_DailyGoal_CountsNewCardsLearned()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.DailyGoalCards = 2);

        var reward = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000, newlyLearned: true));

        reward.DailyGoalCompleted.Should().BeTrue();
        reward.DailyGoalBonus.Should().Be(50);
        reward.XpAwarded.Should().Be(30); // 10 + 20 за нове слово
        reward.TotalXp.Should().Be(80);
        host.DailyStats.Get(p.Id, Today)!.NewCards.Should().Be(1);
    }

    [Fact]
    public void RegisterReview_WithGamificationDisabled_DailyGoalIsNotAwarded()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s =>
        {
            s.GamificationEnabled = false;
            s.DailyGoalCards = 1;
        });
        var goalEvents = new List<DailyGoalCompletedEvent>();
        using var sub = host.Bus.Subscribe<DailyGoalCompletedEvent>(goalEvents.Add);

        var reward = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000));

        reward.DailyGoalCompleted.Should().BeFalse();
        reward.DailyGoalBonus.Should().Be(0);
        p.LastGoalBonusDay.Should().BeNull();
        p.CurrentStreak.Should().Be(0);
        goalEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(4, 12)]
    [InlineData(7, 14)]
    [InlineData(10, 15)]
    [InlineData(50, 15)]
    public void RegisterReview_AppliesStreakMultiplier(int streak, int expectedXp)
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        p.CurrentStreak = streak;
        p.LastGoalDay = Today;
        host.Profiles.Update(p);

        var reward = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000));

        reward.XpAwarded.Should().Be(expectedXp);
        host.DailyStats.Get(p.Id, Today)!.XpEarned.Should().Be(expectedXp);
    }

    [Fact]
    public void RegisterReview_StreakBrokenByGapWithoutFreezes_UsesNoMultiplier()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        p.CurrentStreak = 20;
        p.LastGoalDay = Today.AddDays(-3);
        p.Freezes = 0;
        host.Profiles.Update(p);

        var reward = host.Gamification.RegisterReview(p, Completion(Grade.Good, responseMs: 1000));

        reward.XpAwarded.Should().Be(10);
    }

    // ── TryUseFreezeForMissedDay ────────────────────────────────────────────

    [Fact]
    public void TryUseFreezeForMissedDay_SpendsFreeze_UnlocksAchievement_AndPersists()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        p.CurrentStreak = 3;
        p.BestStreak = 3;
        p.LastGoalDay = Today.AddDays(-2);
        p.Freezes = 1;
        host.Profiles.Update(p);

        host.Gamification.TryUseFreezeForMissedDay(p).Should().BeTrue();

        p.Freezes.Should().Be(0);
        p.CurrentStreak.Should().Be(3);
        host.ProfileService.Get(p.Id)!.Freezes.Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.FreezesUsed).Should().Be(1);
        host.Achievements.GetUnlockedMap(p.Id).Should().ContainKey("freeze_used");
        p.Crystals.Should().Be(20);
        host.ProfileService.Get(p.Id)!.Crystals.Should().Be(20);

        // Повторний виклик без заморозок — false.
        host.Gamification.TryUseFreezeForMissedDay(p).Should().BeFalse();
    }

    [Fact]
    public void TryUseFreezeForMissedDay_ReturnsFalse_WhenNotApplicable()
    {
        using var host = new TestHost();

        // Немає пропущених днів (ціль виконана сьогодні).
        var p1 = host.NewProfile();
        p1.CurrentStreak = 3;
        p1.LastGoalDay = Today;
        p1.Freezes = 2;
        host.Profiles.Update(p1);
        host.Gamification.TryUseFreezeForMissedDay(p1).Should().BeFalse();
        p1.Freezes.Should().Be(2);

        // Пропущено більше днів, ніж є заморозок.
        var p2 = host.NewProfile();
        p2.CurrentStreak = 3;
        p2.LastGoalDay = Today.AddDays(-5);
        p2.Freezes = 2;
        host.Profiles.Update(p2);
        host.Gamification.TryUseFreezeForMissedDay(p2).Should().BeFalse();
        p2.Freezes.Should().Be(2);

        // Немає заморозок.
        var p3 = host.NewProfile();
        p3.CurrentStreak = 3;
        p3.LastGoalDay = Today.AddDays(-3);
        p3.Freezes = 0;
        host.Profiles.Update(p3);
        host.Gamification.TryUseFreezeForMissedDay(p3).Should().BeFalse();

        // Ціль ще жодного разу не виконувалась.
        var p4 = host.NewProfile();
        p4.Freezes = 2;
        p4.LastGoalDay = null;
        host.Profiles.Update(p4);
        host.Gamification.TryUseFreezeForMissedDay(p4).Should().BeFalse();
        p4.Freezes.Should().Be(2);
    }

    [Fact]
    public void TryUseFreezeForMissedDay_SpendsMultipleFreezes_WhenSeveralDaysMissed()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        p.CurrentStreak = 5;
        p.LastGoalDay = Today.AddDays(-5);
        p.Freezes = 4;
        host.Profiles.Update(p);

        host.Gamification.TryUseFreezeForMissedDay(p).Should().BeTrue();

        p.Freezes.Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.FreezesUsed).Should().Be(1);
    }

    // ── RegisterSessionCompleted ────────────────────────────────────────────

    [Fact]
    public void RegisterSessionCompleted_Preview_PublishesEventOnly_NoStatsOrMetrics()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.Clock.Now = new DateTimeOffset(2026, 3, 10, 2, 30, 0, TimeSpan.Zero);
        var events = new List<SessionCompletedEvent>();
        using var sub = host.Bus.Subscribe<SessionCompletedEvent>(events.Add);

        var reward = host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Preview, 5, 5, 60, 5, 50));

        reward.NewlyUnlocked.Should().BeEmpty();
        reward.TotalXp.Should().Be(0);
        host.DailyStats.GetRange(p.Id, Today.AddDays(-5), Today.AddDays(5)).Should().BeEmpty();
        host.Achievements.GetMetrics(p.Id).Should().BeEmpty();
        events.Should().ContainSingle().Which.Should().Be(new SessionCompletedEvent(p.Id, ReviewMode.Preview, 5, 5, 60, 0));
    }

    [Fact]
    public void RegisterSessionCompleted_WithGamificationDisabled_OnlyAccumulatesTimeAndPublishesEvent()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.GamificationEnabled = false);
        var events = new List<SessionCompletedEvent>();
        using var sub = host.Bus.Subscribe<SessionCompletedEvent>(events.Add);

        var r1 = host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Cards, 12, 12, 120, 15, 30));
        var r2 = host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Typing, 10, 8, 60, 10, 10));

        r1.NewlyUnlocked.Should().BeEmpty();
        r1.TotalXp.Should().Be(0);
        r2.NewlyUnlocked.Should().BeEmpty();
        var stats = host.DailyStats.Get(p.Id, Today)!;
        stats.TimeSpentSec.Should().Be(180);
        stats.Reviews.Should().Be(0);
        stats.XpEarned.Should().Be(0);
        host.Achievements.GetMetrics(p.Id).Should().BeEmpty();
        host.Achievements.CountUnlocked(p.Id).Should().Be(0);
        events.Should().HaveCount(2);
        events[0].Should().Be(new SessionCompletedEvent(p.Id, ReviewMode.Cards, 12, 12, 120, 30));
        events[1].Should().Be(new SessionCompletedEvent(p.Id, ReviewMode.Typing, 10, 8, 60, 10));
    }

    [Fact]
    public void RegisterSessionCompleted_NightSession_MarksNightPerfectAndLongest_AndUnlocksHidden()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.Clock.Now = new DateTimeOffset(2026, 3, 10, 2, 30, 0, TimeSpan.Zero); // навчальний день 9 березня
        var events = new List<SessionCompletedEvent>();
        using var sub = host.Bus.Subscribe<SessionCompletedEvent>(events.Add);

        var reward = host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Cards, 12, 12, 95, 15, 40));
        var studyDay = host.Statistics.Today(p.Id);

        studyDay.Should().Be(new DateOnly(2026, 3, 9));
        reward.NewlyUnlocked.Select(a => a.Code).Should().Contain(new[] { "night_owl", "perfect_session" });
        reward.NewlyUnlocked.Select(a => a.Code).Should().NotContain("early_bird");
        reward.NewlyUnlocked.Select(a => a.Code).Should().NotContain("marathon");
        reward.TotalXp.Should().Be(0);

        host.Achievements.GetMetric(p.Id, AchievementMetrics.NightSessions).Should().Be(1);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.EarlySessions).Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.LongestSessionCards).Should().Be(15);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PerfectSessions).Should().Be(1);

        var stats = host.DailyStats.Get(p.Id, studyDay)!;
        stats.TimeSpentSec.Should().Be(95);
        stats.Reviews.Should().Be(0);
        host.DailyStats.Get(p.Id, Today).Should().BeNull();

        p.Crystals.Should().Be(30 + 30);
        host.ProfileService.Get(p.Id)!.Crystals.Should().Be(60);
        events.Should().ContainSingle().Which.Should().Be(new SessionCompletedEvent(p.Id, ReviewMode.Cards, 12, 12, 95, 40));

        // Повторна сесія: негативна тривалість ігнорується, коротша сесія не зменшує рекорд,
        // 9 відповідей не дають «бездоганної сесії».
        host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Cards, 9, 9, -30, 5, 0));

        host.DailyStats.Get(p.Id, studyDay)!.TimeSpentSec.Should().Be(95);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.LongestSessionCards).Should().Be(15);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PerfectSessions).Should().Be(1);
    }

    [Fact]
    public void RegisterSessionCompleted_EarlyMorning_CountsEarlySessions_AndLongestKeepsMaximum()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.Clock.Now = new DateTimeOffset(2026, 3, 10, 5, 30, 0, TimeSpan.Zero);

        var reward = host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Typing, 10, 9, 80, 10, 20));

        reward.NewlyUnlocked.Select(a => a.Code).Should().Contain("early_bird");
        reward.NewlyUnlocked.Select(a => a.Code).Should().NotContain(new[] { "night_owl", "perfect_session" });
        host.Achievements.GetMetric(p.Id, AchievementMetrics.EarlySessions).Should().Be(1);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.NightSessions).Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.LongestSessionCards).Should().Be(10);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PerfectSessions).Should().Be(0);

        host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Cards, 10, 10, 30, 25, 15));
        host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Cards, 10, 10, 30, 15, 15));

        host.Achievements.GetMetric(p.Id, AchievementMetrics.LongestSessionCards).Should().Be(25);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PerfectSessions).Should().Be(2);

        // Рівно 04:00 — ще не «нічна» сесія, але вже «ранкова».
        host.Achievements.SetMetric(p.Id, AchievementMetrics.NightSessions, 0);
        host.Achievements.SetMetric(p.Id, AchievementMetrics.EarlySessions, 0);
        host.Clock.Now = new DateTimeOffset(2026, 3, 10, 4, 0, 0, TimeSpan.Zero);
        host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Cards, 1, 1, 10, 1, 0));
        host.Achievements.GetMetric(p.Id, AchievementMetrics.NightSessions).Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.EarlySessions).Should().Be(1);
    }

    [Fact]
    public void RegisterSessionCompleted_Daytime_CountsNeitherNightNorEarly()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.Clock.Now = new DateTimeOffset(2026, 3, 10, 7, 0, 0, TimeSpan.Zero);

        var reward = host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Cards, 3, 3, 20, 3, 5));

        reward.NewlyUnlocked.Should().BeEmpty();
        host.Achievements.GetMetric(p.Id, AchievementMetrics.NightSessions).Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.EarlySessions).Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.LongestSessionCards).Should().Be(3);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PerfectSessions).Should().Be(0);
    }

    [Fact]
    public void RegisterSessionCompleted_MarathonSession_UnlocksMarathon()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        var reward = host.Gamification.RegisterSessionCompleted(p, new SessionSummaryInput(ReviewMode.Cards, 100, 80, 900, 100, 200));

        reward.NewlyUnlocked.Select(a => a.Code).Should().Contain("marathon");
        host.Achievements.GetMetric(p.Id, AchievementMetrics.LongestSessionCards).Should().Be(100);
        host.DailyStats.Get(p.Id, Today)!.TimeSpentSec.Should().Be(900);
    }

    // ── RegisterGame ────────────────────────────────────────────────────────

    [Fact]
    public void RegisterGame_Lightning_TracksRecordsXpAndMetricsPerDifficulty()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var events = new List<GameFinishedEvent>();
        using var sub = host.Bus.Subscribe<GameFinishedEvent>(events.Add);

        var g1 = host.Gamification.RegisterGame(p, GameMode.Lightning, 2, 20, 2, 60, false);
        g1.XpAwarded.Should().Be(100);
        g1.IsWin.Should().BeTrue();
        g1.IsNewRecord.Should().BeTrue();
        g1.GamificationEnabled.Should().BeTrue();
        g1.NewlyUnlocked.Select(a => a.Code).Should().Contain(new[] { "game_first", "lightning_20" });
        g1.TotalXp.Should().Be(100);

        var g2 = host.Gamification.RegisterGame(p, GameMode.Lightning, 2, 15, 0, 60, false);
        g2.XpAwarded.Should().Be(75);
        g2.IsWin.Should().BeTrue();
        g2.IsNewRecord.Should().BeFalse();

        var g3 = host.Gamification.RegisterGame(p, GameMode.Lightning, 2, 20, 0, 60, false);
        g3.XpAwarded.Should().Be(100);
        g3.IsNewRecord.Should().BeFalse(); // рівний рекорд — не новий

        var g4 = host.Gamification.RegisterGame(p, GameMode.Lightning, 2, 30, 0, 60, false);
        g4.XpAwarded.Should().Be(150);
        g4.IsNewRecord.Should().BeTrue();
        g4.TotalXp.Should().Be(425);

        // Інша складність — окремий рекорд; score 5 < 10 → поразка, XP вдвічі менше.
        var g5 = host.Gamification.RegisterGame(p, GameMode.Lightning, 1, 5, 0, 30, false);
        g5.IsNewRecord.Should().BeTrue();
        g5.IsWin.Should().BeFalse();
        g5.XpAwarded.Should().Be(13); // round(5 * 5 * 0.5) = 12.5 → 13
        g5.TotalXp.Should().Be(438);

        host.Achievements.GetMetric(p.Id, AchievementMetrics.GamesTotalPlayed).Should().Be(5);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.LightningBest).Should().Be(30);
        var stats = host.DailyStats.Get(p.Id, Today)!;
        stats.XpEarned.Should().Be(438);
        stats.TimeSpentSec.Should().Be(270); // 4×60 + 30
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(438);

        var results = host.Games.GetByProfile(p.Id, GameMode.Lightning, 100);
        results.Should().HaveCount(5);
        results.Should().Contain(r => r.Difficulty == 1 && r.Score == 5 && r.DurationSec == 30);

        events.Should().HaveCount(5);
        events[0].Should().Be(new GameFinishedEvent(p.Id, GameMode.Lightning, 2, 20, 60, 100, true, true));
        events[4].Should().Be(new GameFinishedEvent(p.Id, GameMode.Lightning, 1, 5, 30, 13, false, true));
    }

    [Fact]
    public void RegisterGame_Survival_ComputesXpAndBestScore()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var events = new List<GameFinishedEvent>();
        using var sub = host.Bus.Subscribe<GameFinishedEvent>(events.Add);

        var win = host.Gamification.RegisterGame(p, GameMode.Survival, 3, 9, 0, 20, false);
        win.IsWin.Should().BeTrue(); // score >= 5
        win.IsNewRecord.Should().BeTrue();
        win.XpAwarded.Should().Be(54); // 9 * 6
        host.Achievements.GetMetric(p.Id, AchievementMetrics.SurvivalBest).Should().Be(9);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.GamesTotalPlayed).Should().Be(1);

        var lose = host.Gamification.RegisterGame(p, GameMode.Survival, 3, 3, 1, 20, false);
        lose.IsWin.Should().BeFalse();
        lose.IsNewRecord.Should().BeFalse();
        lose.XpAwarded.Should().Be(9); // round(3 * 6 * 0.5)
        host.Achievements.GetMetric(p.Id, AchievementMetrics.SurvivalBest).Should().Be(9);
        p.Xp.Should().Be(63);

        host.DailyStats.Get(p.Id, Today)!.TimeSpentSec.Should().Be(40);
        events.Should().HaveCount(2);
        events[0].XpAwarded.Should().Be(54);
        events[1].Should().Be(new GameFinishedEvent(p.Id, GameMode.Survival, 3, 3, 20, 9, false, false));
    }

    [Fact]
    public void RegisterGame_Pairs_CountsClearedAndFastCleared_AndPenalisesMisses()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.PairsFastSeconds = 30);

        var fast = host.Gamification.RegisterGame(p, GameMode.Pairs, 5, 12, 1, 30, false);
        fast.IsWin.Should().BeTrue();
        fast.IsNewRecord.Should().BeTrue();
        fast.XpAwarded.Should().Be(118); // 12*10 - 1*2
        fast.NewlyUnlocked.Select(a => a.Code).Should().Contain(new[] { "pairs_clear", "pairs_fast" });
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PairsCleared).Should().Be(1);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PairsFastCleared).Should().Be(1);

        var slow = host.Gamification.RegisterGame(p, GameMode.Pairs, 5, 8, 0, 31, false);
        slow.IsWin.Should().BeTrue();
        slow.IsNewRecord.Should().BeFalse();
        slow.XpAwarded.Should().Be(80);
        slow.NewlyUnlocked.Select(a => a.Code).Should().NotContain("pairs_fast");
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PairsCleared).Should().Be(2);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PairsFastCleared).Should().Be(1);

        var zero = host.Gamification.RegisterGame(p, GameMode.Pairs, 5, 0, 3, 10, false);
        zero.IsWin.Should().BeFalse();
        zero.IsNewRecord.Should().BeFalse();
        zero.XpAwarded.Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.PairsCleared).Should().Be(2);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.GamesTotalPlayed).Should().Be(3);
        p.Xp.Should().Be(198);
    }

    [Fact]
    public void RegisterGame_ZeroOrNegativeScore_IsClamped_NoXpAndNoRecord()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var events = new List<GameFinishedEvent>();
        using var sub = host.Bus.Subscribe<GameFinishedEvent>(events.Add);

        var zero = host.Gamification.RegisterGame(p, GameMode.Survival, 2, 0, 0, 15, false);
        zero.XpAwarded.Should().Be(0);
        zero.IsWin.Should().BeFalse();
        zero.IsNewRecord.Should().BeFalse();
        zero.NewlyUnlocked.Select(a => a.Code).Should().Equal("game_first"); // лише за першу зіграну гру

        var negative = host.Gamification.RegisterGame(p, GameMode.Survival, 2, -5, 0, -10, false);
        negative.XpAwarded.Should().Be(0);
        negative.IsWin.Should().BeFalse();
        negative.IsNewRecord.Should().BeFalse();
        events[1].Should().Be(new GameFinishedEvent(p.Id, GameMode.Survival, 2, 0, 0, 0, false, false));

        var results = host.Games.GetByProfile(p.Id, GameMode.Survival, 10);
        results.Should().HaveCount(2).And.OnlyContain(r => r.Score == 0);
        results.Should().Contain(r => r.DurationSec == 15).And.Contain(r => r.DurationSec == 0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.GamesTotalPlayed).Should().Be(2);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.SurvivalBest).Should().Be(0);
        host.DailyStats.Get(p.Id, Today)!.Reviews.Should().Be(0);
        p.Xp.Should().Be(0);
    }

    [Fact]
    public void RegisterGame_WithGamificationDisabled_StoresResultAndRecordButNoXpOrMetrics()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.GamificationEnabled = false);
        var events = new List<GameFinishedEvent>();
        using var sub = host.Bus.Subscribe<GameFinishedEvent>(events.Add);

        var g1 = host.Gamification.RegisterGame(p, GameMode.Lightning, 2, 25, 0, 60, false);

        g1.XpAwarded.Should().Be(0);
        g1.IsWin.Should().BeTrue();
        g1.IsNewRecord.Should().BeTrue();
        g1.GamificationEnabled.Should().BeFalse();
        g1.NewlyUnlocked.Should().BeEmpty();
        g1.TotalXp.Should().Be(0);
        p.Xp.Should().Be(0);

        host.Games.GetByProfile(p.Id, GameMode.Lightning, 10).Should().ContainSingle()
            .Which.Should().Match<GameResult>(g => g.Score == 25 && g.Difficulty == 2 && g.DurationSec == 60 && g.ProfileId == p.Id);
        host.DailyStats.Get(p.Id, Today).Should().BeNull();
        host.Achievements.GetMetrics(p.Id).Should().BeEmpty();
        host.Achievements.CountUnlocked(p.Id).Should().Be(0);
        events.Should().ContainSingle().Which.Should().Be(new GameFinishedEvent(p.Id, GameMode.Lightning, 2, 25, 60, 0, true, true));

        var g2 = host.Gamification.RegisterGame(p, GameMode.Lightning, 2, 25, 0, 60, false);
        g2.IsNewRecord.Should().BeFalse();
        g2.IsWin.Should().BeTrue();

        // Перемога без очок (явний isWin) не стає рекордом.
        var g3 = host.Gamification.RegisterGame(p, GameMode.Pairs, 5, 0, 0, 0, true);
        g3.IsWin.Should().BeTrue();
        g3.IsNewRecord.Should().BeFalse();
        g3.XpAwarded.Should().Be(0);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(10, 150)]
    [InlineData(30, 150)]
    public void RegisterGame_AppliesStreakMultiplier(int streak, int expectedXp)
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        p.CurrentStreak = streak;
        p.LastGoalDay = Today;
        host.Profiles.Update(p);

        var reward = host.Gamification.RegisterGame(p, GameMode.Lightning, 4, 20, 0, 60, false);

        reward.XpAwarded.Should().Be(expectedXp);
        p.Xp.Should().Be(expectedXp);
    }

    // ── AddXp ───────────────────────────────────────────────────────────────

    [Fact]
    public void AddXp_NonPositiveAmount_DoesNothing()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var options = host.Settings.GetLevelOptions(p.Id);
        var events = new List<LevelUpEvent>();
        using var sub = host.Bus.Subscribe<LevelUpEvent>(events.Add);

        host.Gamification.AddXp(p, 0, options).Should().Be(0);
        host.Gamification.AddXp(p, -500, options).Should().Be(0);

        p.Xp.Should().Be(0);
        p.Level.Should().Be(1);
        p.Crystals.Should().Be(0);
        events.Should().BeEmpty();
    }

    [Fact]
    public void AddXp_CrossingLevelThreshold_AwardsCrystalsAndPublishesLevelUp()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var options = host.Settings.GetLevelOptions(p.Id);
        var threshold = LevelSystem.XpThreshold(2, options);
        var events = new List<LevelUpEvent>();
        using var sub = host.Bus.Subscribe<LevelUpEvent>(events.Add);

        host.Gamification.AddXp(p, (int)threshold - 1, options).Should().Be((int)threshold - 1);
        p.Level.Should().Be(1);
        p.Crystals.Should().Be(0);
        events.Should().BeEmpty();

        host.Gamification.AddXp(p, 1, options).Should().Be(1);

        p.Xp.Should().Be(threshold);
        p.Level.Should().Be(2);
        p.Crystals.Should().Be(options.CrystalsPerLevel);
        var (title, icon) = LevelSystem.GetTitle(2);
        events.Should().ContainSingle().Which.Should().Be(new LevelUpEvent(p.Id, 1, 2, 25, title, icon));
    }

    [Fact]
    public void AddXp_JumpingSeveralLevels_AwardsCrystalsForEachLevel()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var options = host.Settings.GetLevelOptions(p.Id);
        var target = LevelSystem.XpThreshold(5, options);
        var events = new List<LevelUpEvent>();
        using var sub = host.Bus.Subscribe<LevelUpEvent>(events.Add);

        host.Gamification.AddXp(p, (int)target, options);

        p.Level.Should().Be(5);
        p.Crystals.Should().Be(4 * options.CrystalsPerLevel);
        var (title, icon) = LevelSystem.GetTitle(5);
        events.Should().ContainSingle().Which.Should().Be(new LevelUpEvent(p.Id, 1, 5, 100, title, icon));
    }

    [Fact]
    public void ToStreak_AndCopyStreak_RoundTripProfileFields()
    {
        var profile = new Profile
        {
            Id = 7, CurrentStreak = 4, BestStreak = 9, Freezes = 2, LastGoalDay = Today,
        };

        var state = GamificationService.ToStreak(profile);

        state.Current.Should().Be(4);
        state.Best.Should().Be(9);
        state.Freezes.Should().Be(2);
        state.LastGoalDay.Should().Be(Today);
        state.GoalsCompleted.Should().Be(0);

        state.Current = 5;
        state.Freezes = 1;
        state.LastGoalDay = Today.AddDays(1);
        var target = new Profile();
        GamificationService.CopyStreak(state, target);

        target.CurrentStreak.Should().Be(5);
        target.BestStreak.Should().Be(9);
        target.Freezes.Should().Be(1);
        target.LastGoalDay.Should().Be(Today.AddDays(1));
    }

    [Fact]
    public void GetStudyDay_UsesDayStartHour()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        host.Clock.Now = new DateTimeOffset(2026, 3, 11, 3, 59, 0, TimeSpan.Zero);
        host.Gamification.GetStudyDay(p.Id).Should().Be(Today);

        host.Clock.Now = new DateTimeOffset(2026, 3, 11, 4, 0, 0, TimeSpan.Zero);
        host.Gamification.GetStudyDay(p.Id).Should().Be(new DateOnly(2026, 3, 11));
    }
}
