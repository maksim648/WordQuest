using FluentAssertions;
using WordQuest.Application.Events;
using WordQuest.Domain;
using WordQuest.Domain.Gamification;
using WordQuest.Tests.Infrastructure;

namespace WordQuest.Tests.Infrastructure;

public class AchievementServiceTests
{
    [Fact]
    public void Increment_UnlocksFirstCard_AwardsCrystals_PublishesEvent_AndPersists()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var events = new List<AchievementUnlockedEvent>();
        using var sub = host.Bus.Subscribe<AchievementUnlockedEvent>(events.Add);

        var unlocked = host.Achievements.Increment(p, AchievementMetrics.CardsCreated);

        unlocked.Should().ContainSingle(a => a.Code == "first_card");
        p.Crystals.Should().Be(10);
        events.Should().ContainSingle(e => e.ProfileId == p.Id && e.Achievement.Code == "first_card");
        host.ProfileService.Get(p.Id)!.Crystals.Should().Be(10);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CardsCreated).Should().Be(1);
        host.Achievements.CountUnlocked(p.Id).Should().Be(1);
        host.Achievements.GetUnlockedMap(p.Id).Should().ContainKey("first_card");
    }

    [Fact]
    public void Increment_WithNoNewUnlock_ReturnsEmpty_AndSavesProfile()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var unlocked = host.Achievements.Increment(p, AchievementMetrics.CardsCreated);
        unlocked.Should().ContainSingle();

        p.Crystals += 7;
        var again = host.Achievements.Increment(p, AchievementMetrics.CardsCreated);
        again.Should().BeEmpty();
        host.ProfileService.Get(p.Id)!.Crystals.Should().Be(17);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CardsCreated).Should().Be(2);
    }

    [Fact]
    public void Increment_WithZeroDelta_DoesNotChangeMetric()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        host.Achievements.Increment(p, AchievementMetrics.CardsCreated, 0).Should().BeEmpty();
        host.Achievements.GetMetric(p.Id, AchievementMetrics.CardsCreated).Should().Be(0);
        host.Achievements.GetMetric(p.Id, "missing.metric.key").Should().Be(0);
    }

    [Fact]
    public void SetMetric_And_MaxMetric_RespectBounds()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        host.Achievements.SetMetric(p.Id, "custom.key", 42);
        host.Achievements.GetMetric(p.Id, "custom.key").Should().Be(42);

        host.Achievements.MaxMetric(p.Id, "custom.key", 10);
        host.Achievements.GetMetric(p.Id, "custom.key").Should().Be(42);

        host.Achievements.MaxMetric(p.Id, "custom.key", 50);
        host.Achievements.GetMetric(p.Id, "custom.key").Should().Be(50);
    }

    [Fact]
    public void Maximize_AddsValue_UnlocksAllReachedTiers_AndDoesNotLower()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        var unlocked = host.Achievements.Maximize(p, AchievementMetrics.WordsLearned, 50);
        unlocked.Select(a => a.Code).Should().BeEquivalentTo("words_10", "words_50");
        p.Crystals.Should().Be(20 + 30);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.WordsLearned).Should().Be(50);

        var again = host.Achievements.Maximize(p, AchievementMetrics.WordsLearned, 10);
        again.Should().BeEmpty();
        host.Achievements.GetMetric(p.Id, AchievementMetrics.WordsLearned).Should().Be(50);
        host.ProfileService.Get(p.Id)!.Crystals.Should().Be(50);
    }

    [Fact]
    public void Evaluate_EmptyProfile_ReturnsEmpty_AndSyncsLevelMetric()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        host.Achievements.Evaluate(p).Should().BeEmpty();
        host.Achievements.GetMetric(p.Id, AchievementMetrics.Level).Should().Be(1);

        // Повторний виклик не змінює метрику й нічого не відкриває.
        host.Achievements.Evaluate(p).Should().BeEmpty();
        host.Achievements.GetMetric(p.Id, AchievementMetrics.Level).Should().Be(1);
    }

    [Fact]
    public void Evaluate_HighXp_UnlocksLevelAchievements()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        p.Xp = 1_000_000;
        var expectedLevel = LevelSystem.LevelFromXp(p.Xp, host.Settings.GetLevelOptions(p.Id));

        var unlocked = host.Achievements.Evaluate(p);

        unlocked.Select(a => a.Code).Should().Contain(new[] { "level_5", "level_10", "level_25", "level_50" });
        host.Achievements.GetMetric(p.Id, AchievementMetrics.Level).Should().Be(expectedLevel);
        host.ProfileService.Get(p.Id)!.Crystals.Should().Be(unlocked.Sum(a => a.CrystalReward));
    }

    [Fact]
    public void GetAchievementId_ReturnsIdForKnownCode_AndNullForUnknown()
    {
        using var host = new TestHost();

        var cardId = host.Achievements.GetAchievementId("first_card");
        cardId.Should().NotBeNull().And.BeGreaterThan(0);
        host.Achievements.GetAchievementId("first_card").Should().Be(cardId);
        host.Achievements.GetAchievementId("no_such_code").Should().BeNull();
    }

    [Fact]
    public void GetStatuses_ReturnsAllAchievements_WithHiddenMasking()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        var statuses = host.Achievements.GetStatuses(p);

        statuses.Should().HaveCount(45);
        var hiddenLocked = statuses.Where(s => s.Definition.IsHidden).ToList();
        hiddenLocked.Should().HaveCount(6).And.OnlyContain(s => !s.IsUnlocked);
        hiddenLocked.Should().OnlyContain(s => s.DisplayName == "Таємне досягнення");
        hiddenLocked.Should().OnlyContain(s => s.DisplayIcon == "❓");
        hiddenLocked.Should().OnlyContain(s => s.DisplayDescription.Contains("Приховане"));
        hiddenLocked.Should().OnlyContain(s => s.ProgressText != "Отримано");

        var firstCard = statuses.Single(s => s.Definition.Code == "first_card");
        firstCard.IsUnlocked.Should().BeFalse();
        firstCard.DisplayName.Should().Be("Перше слово");
        firstCard.DisplayIcon.Should().Be("🃏");
        firstCard.CategoryName.Should().Be("Прогрес");
        firstCard.CrystalReward.Should().Be(10);
        firstCard.Current.Should().Be(0);
        firstCard.Progress.Should().Be(0);
    }

    [Fact]
    public void GetStatuses_UnlockedHiddenAndVisible_ShowRealIdentity()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        host.Achievements.Increment(p, AchievementMetrics.CardsCreated);
        host.Achievements.Increment(p, AchievementMetrics.NightSessions);

        var statuses = host.Achievements.GetStatuses(p);

        var first = statuses.Single(s => s.Definition.Code == "first_card");
        first.IsUnlocked.Should().BeTrue();
        first.ProgressText.Should().Be("Отримано");
        first.Progress.Should().Be(1);
        first.Current.Should().Be(1);
        first.UnlockedAt.Should().NotBeNull();

        var owl = statuses.Single(s => s.Definition.Code == "night_owl");
        owl.IsUnlocked.Should().BeTrue();
        owl.DisplayName.Should().Be("Нічна сова");
        owl.DisplayIcon.Should().Be("🦉");
        owl.DisplayDescription.Should().Be("Завершіть сесію між 00:00 та 04:00.");
        owl.CategoryName.Should().Be("Приховані");
    }

    [Fact]
    public void ResetProfile_ClearsUnlockedAndMetrics()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.Achievements.Increment(p, AchievementMetrics.CardsCreated);
        host.Achievements.SetMetric(p.Id, "custom.key", 5);

        host.Achievements.ResetProfile(p.Id);

        host.Achievements.CountUnlocked(p.Id).Should().Be(0);
        host.Achievements.GetMetrics(p.Id).Should().BeEmpty();
        host.Achievements.GetStatuses(p).Should().OnlyContain(s => !s.IsUnlocked);
    }
}
