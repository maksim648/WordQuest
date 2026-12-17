using FluentAssertions;
using WordQuest.Domain.Gamification;

namespace WordQuest.Tests.Gamification;

public class LevelSystemTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(2, 283)]   // 100 * 2^1.5 = 282.84 → 283
    [InlineData(3, 520)]   // 100 * 3^1.5 = 519.62 → 520
    [InlineData(4, 800)]
    [InlineData(10, 3162)] // 3162.28 → 3162
    [InlineData(25, 12500)]
    [InlineData(50, 35355)] // 35355.34 → 35355
    public void XpThreshold_MatchesFormula(int level, long expected)
    {
        LevelSystem.XpThreshold(level).Should().Be(expected);
    }

    [Fact]
    public void XpThreshold_AboveMaxLevel_IsClampedToMaxLevelThreshold()
    {
        LevelSystem.XpThreshold(51).Should().Be(LevelSystem.XpThreshold(50));
        LevelSystem.XpThreshold(999).Should().Be(LevelSystem.XpThreshold(50));
    }

    [Fact]
    public void XpThreshold_UsesCustomOptions()
    {
        var options = new LevelSystemOptions { BaseXp = 200, Exponent = 2, MaxLevel = 10 };
        LevelSystem.XpThreshold(3, options).Should().Be(1800);
        LevelSystem.XpThreshold(12, options).Should().Be(200 * 10 * 10);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-100, 1)]
    [InlineData(282, 1)]
    [InlineData(283, 2)]
    [InlineData(519, 2)]
    [InlineData(520, 3)]
    [InlineData(3161, 9)]
    [InlineData(3162, 10)]
    public void LevelFromXp_RespectsThresholdBoundaries(long xp, int expectedLevel)
    {
        LevelSystem.LevelFromXp(xp).Should().Be(expectedLevel);
    }

    [Fact]
    public void LevelFromXp_AtInt64Max_IsCappedAtMaxLevel()
    {
        LevelSystem.LevelFromXp(long.MaxValue).Should().Be(50);
    }

    [Fact]
    public void LevelFromXp_CustomMaxLevel_CapsAtIt()
    {
        var options = new LevelSystemOptions { MaxLevel = 5 };
        LevelSystem.LevelFromXp(1_000_000, options).Should().Be(5);
    }

    [Theory]
    [InlineData(1, "Новачок", "🌱")]
    [InlineData(2, "Новачок", "🌱")]
    [InlineData(3, "Учень", "✏️")]
    [InlineData(5, "Учень", "✏️")]
    [InlineData(6, "Читач", "📖")]
    [InlineData(10, "Мандрівник", "🧭")]
    [InlineData(14, "Словознавець", "🔤")]
    [InlineData(22, "Оратор", "🎤")]
    [InlineData(30, "Ерудит", "🎓")]
    [InlineData(45, "Магістр слова", "🏛️")]
    [InlineData(50, "Легенда мови", "👑")]
    [InlineData(99, "Легенда мови", "👑")]
    public void GetTitle_ReturnsExpectedTitleAndIcon(int level, string title, string icon)
    {
        LevelSystem.GetTitle(level).Should().Be((title, icon));
    }

    [Fact]
    public void GetLevelInfo_ComputesProgressAndNextThreshold()
    {
        // Рівень 2: від 283 до 520 XP (діапазон 237)
        var info = LevelSystem.GetLevelInfo(283 + 100);

        info.Level.Should().Be(2);
        info.LevelStartXp.Should().Be(283);
        info.NextLevelXp.Should().Be(520);
        info.XpInLevel.Should().Be(100);
        info.LevelSpanXp.Should().Be(237);
        info.XpToNextLevel.Should().Be(137);
        info.Progress.Should().BeApproximately(100.0 / 237.0, 1e-9);
        info.IsMaxLevel.Should().BeFalse();
        info.Title.Should().Be("Новачок");
        info.Icon.Should().Be("🌱");
        info.TotalXp.Should().Be(383);
    }

    [Fact]
    public void GetLevelInfo_AtExactThreshold_StartsNewLevelWithZeroProgress()
    {
        var info = LevelSystem.GetLevelInfo(283);

        info.Level.Should().Be(2);
        info.Progress.Should().Be(0);
        info.XpToNextLevel.Should().Be(237);
    }

    [Fact]
    public void GetLevelInfo_AtStart_IsLevelOne()
    {
        var info = LevelSystem.GetLevelInfo(0);

        info.Level.Should().Be(1);
        info.LevelStartXp.Should().Be(0);
        info.NextLevelXp.Should().Be(283);
        info.Progress.Should().Be(0);
        info.XpToNextLevel.Should().Be(283);
    }

    [Fact]
    public void GetLevelInfo_AtMaxLevel_IsMaxLevelWithFullProgress()
    {
        var info = LevelSystem.GetLevelInfo(100_000);

        info.Level.Should().Be(50);
        info.IsMaxLevel.Should().BeTrue();
        info.NextLevelXp.Should().BeNull();
        info.XpToNextLevel.Should().Be(0);
        info.LevelSpanXp.Should().Be(0);
        info.Progress.Should().Be(1);
        info.Title.Should().Be("Легенда мови");
    }

    [Fact]
    public void GetLevelInfo_NegativeXp_TreatedAsZero()
    {
        var info = LevelSystem.GetLevelInfo(-500);

        info.Level.Should().Be(1);
        info.TotalXp.Should().Be(0);
        info.Progress.Should().Be(0);
    }

    [Fact]
    public void LevelsGained_ReturnsAllCrossedLevels()
    {
        var levels = LevelSystem.LevelsGained(0, 600);

        levels.Should().Equal(2, 3);
    }

    [Fact]
    public void LevelsGained_NoCrossing_ReturnsEmpty()
    {
        LevelSystem.LevelsGained(300, 400).Should().BeEmpty();
        LevelSystem.LevelsGained(500, 100).Should().BeEmpty();
    }

    [Fact]
    public void LevelsGained_FromMaxLevel_ReturnsEmpty()
    {
        LevelSystem.LevelsGained(40_000, 50_000).Should().BeEmpty();
    }
}
