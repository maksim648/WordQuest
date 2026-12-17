using FluentAssertions;
using WordQuest.Application.Services;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.Domain.Scheduling;

namespace WordQuest.Tests.Infrastructure;

public class StatisticsServiceTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static void SaveDaily(TestHost host, int profileId, DateOnly date, int reviews = 0, int xp = 0, int newCards = 0, int correct = 0, int time = 0)
        => host.DailyStats.Save(new DailyStats
        {
            ProfileId = profileId,
            Date = date,
            Reviews = reviews,
            XpEarned = xp,
            NewCards = newCards,
            CorrectCount = correct,
            TimeSpentSec = time,
        });

    private static ReviewLog Log(int profileId, int cardId, int responseMs, ReviewMode mode = ReviewMode.Cards)
        => new()
        {
            CardId = cardId,
            ProfileId = profileId,
            ReviewedAt = new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.Zero),
            Grade = Grade.Good,
            ResponseMs = responseMs,
            Mode = mode,
            IntervalBefore = 1,
            IntervalAfter = 3,
            XpAwarded = 10,
        };

    [Fact]
    public void Today_UsesStudyDayStartHour()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.Statistics.Today(p.Id).Should().Be(Today);

        host.Clock.Now = new DateTimeOffset(2026, 3, 11, 2, 30, 0, TimeSpan.Zero);
        host.Statistics.Today(p.Id).Should().Be(Today);

        host.Clock.Now = new DateTimeOffset(2026, 3, 11, 5, 0, 0, TimeSpan.Zero);
        host.Statistics.Today(p.Id).Should().Be(new DateOnly(2026, 3, 11));
    }

    [Fact]
    public void GetDashboard_EmptyProfile_ReturnsZeroedStats()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        var d = host.Statistics.GetDashboard(p);

        d.TotalCards.Should().Be(0);
        d.NewCount.Should().Be(0);
        d.LearningCount.Should().Be(0);
        d.ReviewCount.Should().Be(0);
        d.MasteredCount.Should().Be(0);
        d.WordsLearned.Should().Be(0);
        d.Accuracy.Should().Be(0);
        d.AvgResponseMs.Should().BeNull();
        d.TotalReviews.Should().Be(0);
        d.CorrectAnswers.Should().Be(0);
        d.TotalXp.Should().Be(0);
        d.Level.Should().Be(1);
        d.LevelTitle.Should().NotBeNullOrWhiteSpace();
        d.LevelIcon.Should().NotBeNullOrWhiteSpace();
        d.Crystals.Should().Be(0);
        d.CurrentStreak.Should().Be(0);
        d.BestStreak.Should().Be(0);
        d.Freezes.Should().Be(0);
        d.UnlockedAchievements.Should().Be(0);
        d.TotalAchievements.Should().Be(45);
        d.Today.StudyDay.Should().Be(Today);
    }

    [Fact]
    public void GetDashboard_AggregatesCardsLogsMetricsStreaksAndLevel()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p, "Основна");
        var review = host.AddCard(p, deck.Id, "review-word", "1");
        var mastered = host.AddCard(p, deck.Id, "mastered-word", "2");
        host.AddCard(p, deck.Id, "new-word", "3");

        var archived = host.NewDeck(p, "Архівна");
        host.AddCard(p, archived.Id, "archived-word", "4");
        host.DeckService.SetArchived(archived, true);

        var rows = host.Cards.GetByDeck(deck.Id);
        var r1 = rows.Single(r => r.Card.Id == review.Id).Schedule;
        r1.State = ScheduleState.Review;
        r1.DueAt = host.Clock.Now.AddDays(3);
        host.Cards.SaveSchedule(r1);

        var r2 = rows.Single(r => r.Card.Id == mastered.Id).Schedule;
        r2.State = ScheduleState.Mastered;
        r2.DueAt = host.Clock.Now.AddDays(10);
        host.Cards.SaveSchedule(r2);

        host.Logs.Add(Log(p.Id, review.Id, 1200));
        host.Logs.Add(Log(p.Id, review.Id, 1800));
        host.Logs.Add(Log(p.Id, review.Id, 9000, ReviewMode.Preview));
        host.Logs.Add(Log(p.Id, review.Id, 20000, ReviewMode.MiniGame));
        host.Logs.Add(Log(p.Id, review.Id, 3000, ReviewMode.Cards));

        host.Achievements.SetMetric(p.Id, AchievementMetrics.TotalAnswers, 20);
        host.Achievements.SetMetric(p.Id, AchievementMetrics.CorrectAnswers, 15);
        host.Achievements.SetMetric(p.Id, AchievementMetrics.ReviewsTotal, 10);
        host.Achievements.SetMetric(p.Id, AchievementMetrics.WordsLearned, 1);

        p.Xp = 1_500_000;
        p.Crystals = 42;
        p.CurrentStreak = 4;
        p.BestStreak = 7;
        p.Freezes = 2;
        p.LastGoalDay = Today;
        host.Profiles.Update(p);
        host.Achievements.Increment(p, AchievementMetrics.CardsCreated, 4);

        var d = host.Statistics.GetDashboard(p);
        var options = host.Settings.GetLevelOptions(p.Id);
        var expectedLevel = LevelSystem.LevelFromXp(p.Xp, options);
        var (expectedTitle, expectedIcon) = LevelSystem.GetTitle(expectedLevel);

        d.TotalCards.Should().Be(3);
        d.NewCount.Should().Be(1);
        d.LearningCount.Should().Be(0);
        d.ReviewCount.Should().Be(1);
        d.MasteredCount.Should().Be(1);
        d.WordsLearned.Should().Be(2); // max(метрика 1, graduated 2)
        d.Accuracy.Should().BeApproximately(0.75, 1e-9);
        d.AvgResponseMs.Should().BeApproximately((1200 + 1800 + 3000) / 3.0, 1e-9);
        d.TotalReviews.Should().Be(20);
        d.CorrectAnswers.Should().Be(15);
        d.TotalXp.Should().Be(p.Xp);
        d.Level.Should().Be(expectedLevel).And.BeGreaterThan(1);
        d.LevelTitle.Should().Be(expectedTitle);
        d.LevelIcon.Should().Be(expectedIcon);
        d.Crystals.Should().Be(p.Crystals).And.BeGreaterThan(42);
        d.CurrentStreak.Should().Be(4);
        d.BestStreak.Should().Be(7);
        d.Freezes.Should().Be(2);
        d.UnlockedAchievements.Should().Be(host.Achievements.CountUnlocked(p.Id)).And.BeGreaterThan(0);
        d.TotalAchievements.Should().Be(45);
        d.Today.StudyDay.Should().Be(Today);

        // Метрика слів вища за кількість graduated — беремо метрику.
        host.Achievements.SetMetric(p.Id, AchievementMetrics.WordsLearned, 9);
        host.Statistics.GetDashboard(p).WordsLearned.Should().Be(9);
    }

    [Fact]
    public void GetDashboard_ExpiredStreakWithNoFreezes_ShowsZeroEffectiveStreak()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        p.CurrentStreak = 5;
        p.LastGoalDay = Today.AddDays(-1); // ціль була вчора — серія ще жива
        host.Profiles.Update(p);
        host.Statistics.GetDashboard(p).CurrentStreak.Should().Be(5);

        p.LastGoalDay = Today.AddDays(-3); // 2 пропущені дні, заморозок немає
        p.Freezes = 0;
        host.Profiles.Update(p);
        host.Statistics.GetDashboard(p).CurrentStreak.Should().Be(0);

        p.Freezes = 2; // заморозок вистачає
        host.Profiles.Update(p);
        host.Statistics.GetDashboard(p).CurrentStreak.Should().Be(5);
    }

    [Fact]
    public void GetHeatmap_MapsReviewCountsToFiveLevels_AndFillsGaps()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var other = host.NewProfile("Інший");
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 1), reviews: 0, xp: 5);
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 2), reviews: 4, xp: 40);
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 3), reviews: 10, xp: 100);
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 5), reviews: 50, xp: 500);
        SaveDaily(host, other.Id, new DateOnly(2026, 3, 4), reviews: 99, xp: 990);
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 6), reviews: 33, xp: 300); // поза діапазоном

        var map = host.Statistics.GetHeatmap(p.Id, new DateOnly(2026, 3, 5), 5);

        map.Should().HaveCount(5);
        map.Select(d => d.Date).Should().Equal(
            new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 3), new DateOnly(2026, 3, 4), new DateOnly(2026, 3, 5));
        map[0].Should().Be(new HeatmapDay(new DateOnly(2026, 3, 1), 0, 5, 0));
        map[1].Should().Be(new HeatmapDay(new DateOnly(2026, 3, 2), 4, 40, 1));
        map[2].Should().Be(new HeatmapDay(new DateOnly(2026, 3, 3), 10, 100, 2));
        map[3].Should().Be(new HeatmapDay(new DateOnly(2026, 3, 4), 0, 0, 0));
        map[4].Should().Be(new HeatmapDay(new DateOnly(2026, 3, 5), 50, 500, 4));

        // 25 повторень — рівень 3.
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 7), reviews: 25, xp: 250);
        host.Statistics.GetHeatmap(p.Id, new DateOnly(2026, 3, 7), 1).Single().Level.Should().Be(3);
    }

    [Fact]
    public void GetHeatmap_ClampsDaysBetweenOneAndEightHundred()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var end = new DateOnly(2026, 3, 5);
        SaveDaily(host, p.Id, end, reviews: 3, xp: 30);

        host.Statistics.GetHeatmap(p.Id, end, 0).Should().ContainSingle().Which.Date.Should().Be(end);
        host.Statistics.GetHeatmap(p.Id, end, -10).Should().ContainSingle().Which.Reviews.Should().Be(3);

        var big = host.Statistics.GetHeatmap(p.Id, end, 10_000);
        big.Should().HaveCount(800);
        big[0].Date.Should().Be(end.AddDays(-799));
        big[^1].Date.Should().Be(end);
    }

    [Fact]
    public void GetForecast_GroupsDueCardsByStudyDay_OverdueCountsAsToday()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p, "Колода");
        var archived = host.NewDeck(p, "Архів");
        var ids = new Dictionary<string, int>();
        foreach (var w in new[] { "today", "overdue", "beforeStart", "inTwo", "newCard", "far", "beyond", "archivedCard" })
            ids[w] = host.AddCard(p, w == "archivedCard" ? archived.Id : deck.Id, w, "x").Id;
        host.DeckService.SetArchived(archived, true);

        void Due(string word, ScheduleState state, DateTimeOffset dueAt)
        {
            var row = host.Cards.GetByDeck(host.Cards.Get(ids[word])!.Card.DeckId).Single(r => r.Card.Id == ids[word]);
            row.Schedule.State = state;
            row.Schedule.DueAt = dueAt;
            host.Cards.SaveSchedule(row.Schedule);
        }

        DateTimeOffset At(int day, int hour, int minute = 0) => new(2026, 3, day, hour, minute, 0, TimeSpan.Zero);
        Due("today", ScheduleState.Review, At(10, 5));
        Due("overdue", ScheduleState.Review, At(5, 10));
        Due("beforeStart", ScheduleState.Learning, At(12, 3)); // 03:00 → ще навчальний день 11-го
        Due("inTwo", ScheduleState.Review, At(12, 10));
        Due("newCard", ScheduleState.New, At(11, 10));
        Due("far", ScheduleState.Review, At(25, 10));
        Due("beyond", ScheduleState.Review, new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero));
        Due("archivedCard", ScheduleState.Review, At(11, 10));

        var forecast = host.Statistics.GetForecast(p.Id, 5);

        forecast.Should().HaveCount(5);
        forecast.Select(f => f.Date).Should().Equal(
            new DateOnly(2026, 3, 10), new DateOnly(2026, 3, 11), new DateOnly(2026, 3, 12), new DateOnly(2026, 3, 13), new DateOnly(2026, 3, 14));
        forecast.Select(f => f.DueCount).Should().Equal(2, 1, 1, 0, 0);
        forecast.Select(f => f.IsToday).Should().Equal(true, false, false, false, false);

        var longForecast = host.Statistics.GetForecast(p.Id, 16);
        longForecast.Should().HaveCount(16);
        longForecast[15].Date.Should().Be(new DateOnly(2026, 3, 25));
        longForecast[15].DueCount.Should().Be(1);
    }

    [Fact]
    public void GetForecast_RespectsCustomDayStartHour_AndClampsDays()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p, "Колода");
        var card = host.AddCard(p, deck.Id, "early", "x");
        var row = host.Cards.GetByDeck(deck.Id).Single();
        row.Schedule.State = ScheduleState.Review;
        row.Schedule.DueAt = new DateTimeOffset(2026, 3, 12, 4, 30, 0, TimeSpan.Zero);
        host.Cards.SaveSchedule(row.Schedule);
        _ = card;

        host.Statistics.GetForecast(p.Id, 5).Select(f => f.DueCount).Should().Equal(0, 0, 1, 0, 0);

        host.SaveSettings(p.Id, s => s.DayStartHour = 6);
        host.Statistics.GetForecast(p.Id, 5).Select(f => f.DueCount).Should().Equal(0, 1, 0, 0, 0);

        host.Statistics.GetForecast(p.Id, 0).Should().HaveCount(1);
        host.Statistics.GetForecast(p.Id, 500).Should().HaveCount(90);
    }

    [Fact]
    public void GetActivity_Week_ReturnsSevenDailyPointsWithWeekdayLabels()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var other = host.NewProfile("Інший");
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 9), reviews: 2, xp: 20, newCards: 1, correct: 2);
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 10), reviews: 5, xp: 50, newCards: 1, correct: 4);
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 3), reviews: 9, xp: 90, newCards: 9, correct: 9); // поза тижнем
        SaveDaily(host, other.Id, new DateOnly(2026, 3, 10), reviews: 99, xp: 990);

        var points = host.Statistics.GetActivity(p.Id, ActivityPeriod.Week, Today);

        points.Should().HaveCount(7);
        points.Select(p => p.Label).Should().Equal("ср", "чт", "пт", "сб", "нд", "пн", "вт");
        points.Select(p => p.From).Should().Equal(
            new DateOnly(2026, 3, 4), new DateOnly(2026, 3, 5), new DateOnly(2026, 3, 6), new DateOnly(2026, 3, 7),
            new DateOnly(2026, 3, 8), new DateOnly(2026, 3, 9), new DateOnly(2026, 3, 10));
        points.Should().OnlyContain(p => p.From == p.To);

        points[5].Should().Be(new ActivityPoint("пн", 2, 20, 1, 2, new DateOnly(2026, 3, 9), new DateOnly(2026, 3, 9)));
        points[6].Should().Be(new ActivityPoint("вт", 5, 50, 1, 4, new DateOnly(2026, 3, 10), new DateOnly(2026, 3, 10)));
        points[0].Reviews.Should().Be(0);
        points[0].Xp.Should().Be(0);
    }

    [Fact]
    public void GetActivity_Month_ReturnsThirtyDailyPointsWithDateLabels()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        SaveDaily(host, p.Id, new DateOnly(2026, 2, 28), reviews: 7, xp: 70, newCards: 3, correct: 6);
        SaveDaily(host, p.Id, Today, reviews: 1, xp: 10, newCards: 0, correct: 1);
        SaveDaily(host, p.Id, new DateOnly(2026, 2, 8), reviews: 100, xp: 1000); // поза 30-денним вікном

        var points = host.Statistics.GetActivity(p.Id, ActivityPeriod.Month, Today);

        points.Should().HaveCount(30);
        points[0].From.Should().Be(new DateOnly(2026, 2, 9));
        points[0].Label.Should().Be("09.02");
        points[^1].From.Should().Be(Today);
        points[^1].Label.Should().Be("10.03");
        points[^1].Reviews.Should().Be(1);

        var feb28 = points.Single(p => p.From == new DateOnly(2026, 2, 28));
        feb28.Reviews.Should().Be(7);
        feb28.Xp.Should().Be(70);
        feb28.NewCards.Should().Be(3);
        feb28.Correct.Should().Be(6);
        feb28.From.Should().Be(feb28.To);
    }

    [Fact]
    public void GetActivity_Year_ReturnsTwelveMonthlyPoints_AggregatedAndClampedToEndDay()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        SaveDaily(host, p.Id, new DateOnly(2025, 4, 15), reviews: 1, xp: 10, newCards: 1, correct: 1);
        SaveDaily(host, p.Id, new DateOnly(2025, 3, 31), reviews: 50, xp: 500, newCards: 5, correct: 5); // до старту вікна
        SaveDaily(host, p.Id, new DateOnly(2025, 12, 31), reviews: 3, xp: 30, newCards: 2, correct: 2);
        SaveDaily(host, p.Id, new DateOnly(2026, 2, 10), reviews: 4, xp: 40, newCards: 1, correct: 4);
        SaveDaily(host, p.Id, new DateOnly(2026, 2, 28), reviews: 7, xp: 70, newCards: 3, correct: 6);
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 5), reviews: 2, xp: 20, newCards: 0, correct: 2);
        SaveDaily(host, p.Id, new DateOnly(2026, 3, 10), reviews: 5, xp: 50, newCards: 1, correct: 4);

        var points = host.Statistics.GetActivity(p.Id, ActivityPeriod.Year, Today);

        points.Should().HaveCount(12);
        points.Select(p => p.Label).Should().Equal("кві", "тра", "чер", "лип", "сер", "вер", "жов", "лис", "гру", "січ", "лют", "бер");

        points[0].Should().Be(new ActivityPoint("кві", 1, 10, 1, 1, new DateOnly(2025, 4, 1), new DateOnly(2025, 4, 30)));
        points[8].Should().Be(new ActivityPoint("гру", 3, 30, 2, 2, new DateOnly(2025, 12, 1), new DateOnly(2025, 12, 31)));
        points[10].Should().Be(new ActivityPoint("лют", 11, 110, 4, 10, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)));
        points[11].Should().Be(new ActivityPoint("бер", 7, 70, 1, 6, new DateOnly(2026, 3, 1), Today));
        points[1].Reviews.Should().Be(0);
    }

    [Fact]
    public void GetActivity_Year_CrossesYearBoundaryCorrectly()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var end = new DateOnly(2026, 1, 15);
        SaveDaily(host, p.Id, new DateOnly(2025, 2, 1), reviews: 2, xp: 20);
        SaveDaily(host, p.Id, new DateOnly(2025, 1, 31), reviews: 9, xp: 90); // до старту

        var points = host.Statistics.GetActivity(p.Id, ActivityPeriod.Year, end);

        points.Should().HaveCount(12);
        points[0].Label.Should().Be("лют");
        points[0].From.Should().Be(new DateOnly(2025, 2, 1));
        points[0].To.Should().Be(new DateOnly(2025, 2, 28));
        points[0].Reviews.Should().Be(2);
        points[11].Label.Should().Be("січ");
        points[11].From.Should().Be(new DateOnly(2026, 1, 1));
        points[11].To.Should().Be(end);
        points[11].Reviews.Should().Be(0);
    }

    [Theory]
    [InlineData(DayOfWeek.Monday, "пн")]
    [InlineData(DayOfWeek.Tuesday, "вт")]
    [InlineData(DayOfWeek.Wednesday, "ср")]
    [InlineData(DayOfWeek.Thursday, "чт")]
    [InlineData(DayOfWeek.Friday, "пт")]
    [InlineData(DayOfWeek.Saturday, "сб")]
    [InlineData(DayOfWeek.Sunday, "нд")]
    public void WeekdayShort_MapsAllDays(DayOfWeek day, string expected)
        => StatisticsService.WeekdayShort(day).Should().Be(expected);

    [Theory]
    [InlineData(1, "січ")]
    [InlineData(2, "лют")]
    [InlineData(3, "бер")]
    [InlineData(4, "кві")]
    [InlineData(5, "тра")]
    [InlineData(6, "чер")]
    [InlineData(7, "лип")]
    [InlineData(8, "сер")]
    [InlineData(9, "вер")]
    [InlineData(10, "жов")]
    [InlineData(11, "лис")]
    [InlineData(12, "гру")]
    public void MonthShort_MapsAllMonths(int month, string expected)
        => StatisticsService.MonthShort(month).Should().Be(expected);

    [Fact]
    public void GetDashboard_NullProfile_Throws()
    {
        using var host = new TestHost();
        var act = () => host.Statistics.GetDashboard(null!);
        act.Should().Throw<ArgumentNullException>();
    }
}
