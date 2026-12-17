using FluentAssertions;
using WordQuest.Domain;
using WordQuest.Domain.Gamification;

namespace WordQuest.Tests.Gamification;

public class AchievementTests
{
    [Fact]
    public void Catalog_Has45Achievements()
    {
        AchievementCatalog.Defaults.Should().HaveCount(45);
    }

    [Fact]
    public void Catalog_HasSixHiddenAchievements()
    {
        AchievementCatalog.Defaults.Count(a => a.IsHidden).Should().Be(6);
        AchievementCatalog.Defaults.Count(a => a.Category == AchievementCategory.Hidden).Should().Be(6);
    }

    [Fact]
    public void Catalog_CodesAreUnique()
    {
        AchievementCatalog.Defaults.Select(a => a.Code).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Catalog_AllEntriesAreWellFormed()
    {
        foreach (var a in AchievementCatalog.Defaults)
        {
            a.Code.Should().NotBeNullOrWhiteSpace();
            a.Name.Should().NotBeNullOrWhiteSpace();
            a.Description.Should().NotBeNullOrWhiteSpace();
            a.Icon.Should().NotBeNullOrWhiteSpace();
            a.MetricKey.Should().NotBeNullOrWhiteSpace();
            a.Target.Should().BeGreaterThan(0);
            a.CrystalReward.Should().BeGreaterThanOrEqualTo(0);
        }
    }

    [Fact]
    public void Catalog_CoversEveryCategory()
    {
        var categories = AchievementCatalog.Defaults.Select(a => a.Category).Distinct().ToList();
        categories.Should().Contain(new[]
        {
            AchievementCategory.Progress,
            AchievementCategory.Regularity,
            AchievementCategory.Accuracy,
            AchievementCategory.Games,
            AchievementCategory.Reading,
            AchievementCategory.Hidden,
        });
    }

    [Fact]
    public void Catalog_HiddenEntriesAllHaveHiddenCategory()
    {
        AchievementCatalog.Defaults.Where(a => a.IsHidden)
            .Should().OnlyContain(a => a.Category == AchievementCategory.Hidden);
        AchievementCatalog.Defaults.Where(a => a.Category == AchievementCategory.Hidden)
            .Should().OnlyContain(a => a.IsHidden);
    }

    [Fact]
    public void Catalog_EveryMetricKey_IsDeclaredInMetricsClass()
    {
        var declared = typeof(AchievementMetrics)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet();

        foreach (var a in AchievementCatalog.Defaults)
            declared.Should().Contain(a.MetricKey, $"метрика {a.MetricKey} має бути оголошена");
    }

    [Fact]
    public void Catalog_ContainsReferenceAchievementsFromSpecification()
    {
        var codes = AchievementCatalog.Defaults.Select(a => a.Code).ToList();
        codes.Should().Contain(new[]
        {
            "first_card", "words_10", "words_50", "words_100", "words_500", "words_1000",
            "streak_3", "streak_7", "streak_30", "streak_100", "streak_365",
            "accurate_20", "accurate_50", "perfect_session", "level_5", "level_10", "level_25", "level_50",
            "lightning_20", "lightning_40", "pairs_clear", "survival_10", "survival_25",
            "first_book", "bookworm", "night_owl", "early_bird", "comeback",
        });
    }

    [Fact]
    public void FindNewlyUnlocked_ReturnsOnlySatisfiedAndNotYetUnlocked()
    {
        var catalog = AchievementCatalog.Defaults;
        var metrics = new Dictionary<string, long>
        {
            [AchievementMetrics.CardsCreated] = 1,       // first_card (target 1) ✓
            [AchievementMetrics.WordsLearned] = 49,      // words_10 ✓, words_50 ✗
            [AchievementMetrics.BestStreak] = 3,         // streak_3 ✓
        };
        var unlocked = new HashSet<string> { "first_card" };

        var newly = AchievementEvaluator.FindNewlyUnlocked(catalog, metrics, unlocked);

        newly.Select(a => a.Code).Should().BeEquivalentTo("words_10", "streak_3");
    }

    [Fact]
    public void FindNewlyUnlocked_EmptyMetrics_ReturnsNothing()
    {
        var newly = AchievementEvaluator.FindNewlyUnlocked(
            AchievementCatalog.Defaults, new Dictionary<string, long>(), new HashSet<string>());

        newly.Should().BeEmpty();
    }

    [Fact]
    public void FindNewlyUnlocked_AllUnlocked_ReturnsNothing()
    {
        var metrics = AchievementCatalog.Defaults
            .GroupBy(a => a.MetricKey)
            .ToDictionary(g => g.Key, g => g.Max(a => a.Target));
        var unlocked = AchievementCatalog.Defaults.Select(a => a.Code).ToHashSet();

        var newly = AchievementEvaluator.FindNewlyUnlocked(AchievementCatalog.Defaults, metrics, unlocked);

        newly.Should().BeEmpty();
    }

    [Fact]
    public void FindNewlyUnlocked_AtExactTarget_Unlocks()
    {
        var def = new AchievementDefinition { Code = "t", Name = "T", MetricKey = "m", Target = 10 };
        var metrics = new Dictionary<string, long> { ["m"] = 10 };

        AchievementEvaluator.FindNewlyUnlocked(new[] { def }, metrics, new HashSet<string>())
            .Should().ContainSingle().Which.Code.Should().Be("t");
        AchievementEvaluator.FindNewlyUnlocked(new[] { def }, new Dictionary<string, long> { ["m"] = 9 }, new HashSet<string>())
            .Should().BeEmpty();
    }

    [Fact]
    public void GetProgress_ClampsBetweenZeroAndOne()
    {
        var def = new AchievementDefinition { MetricKey = "m", Target = 100 };

        AchievementEvaluator.GetProgress(def, new Dictionary<string, long>()).Should().Be(0);
        AchievementEvaluator.GetProgress(def, new Dictionary<string, long> { ["m"] = 50 }).Should().Be(0.5);
        AchievementEvaluator.GetProgress(def, new Dictionary<string, long> { ["m"] = 250 }).Should().Be(1);
    }

    [Fact]
    public void GetProgress_NonPositiveTarget_ReturnsOne()
    {
        var def = new AchievementDefinition { MetricKey = "m", Target = 0 };
        AchievementEvaluator.GetProgress(def, new Dictionary<string, long>()).Should().Be(1);
    }

    [Fact]
    public void FormatProgress_ShowsCappedCurrentAndTarget()
    {
        var def = new AchievementDefinition { MetricKey = "m", Target = 20 };
        AchievementEvaluator.FormatProgress(def, new Dictionary<string, long> { ["m"] = 7 }).Should().Be("7 / 20");
        AchievementEvaluator.FormatProgress(def, new Dictionary<string, long> { ["m"] = 99 }).Should().Be("20 / 20");
        AchievementEvaluator.FormatProgress(def, new Dictionary<string, long>()).Should().Be("0 / 20");
    }

    [Fact]
    public void GetMetric_MissingKey_ReturnsZero()
    {
        AchievementEvaluator.GetMetric(new Dictionary<string, long>(), "missing").Should().Be(0);
        AchievementEvaluator.GetMetric(new Dictionary<string, long> { ["x"] = 5 }, "x").Should().Be(5);
    }

    [Theory]
    [InlineData(AchievementCategory.Progress)]
    [InlineData(AchievementCategory.Regularity)]
    [InlineData(AchievementCategory.Accuracy)]
    [InlineData(AchievementCategory.Games)]
    [InlineData(AchievementCategory.Reading)]
    [InlineData(AchievementCategory.Hidden)]
    public void CategoryNames_ReturnUkrainianName(AchievementCategory category)
    {
        AchievementCategoryNames.Get(category).Should().NotBeNullOrWhiteSpace().And.NotBe("Інше");
        AchievementCategoryNames.Get(category, plural: true).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void CategoryNames_UnknownValue_ReturnsFallback()
    {
        AchievementCategoryNames.Get((AchievementCategory)999).Should().Be("Інше");
    }
}
