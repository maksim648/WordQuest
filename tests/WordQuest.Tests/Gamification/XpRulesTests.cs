using FluentAssertions;
using WordQuest.Domain;
using WordQuest.Domain.Gamification;

namespace WordQuest.Tests.Gamification;

public class XpRulesTests
{
    private static ReviewXpContext Review(
        Grade grade = Grade.Good,
        ReviewMode mode = ReviewMode.Cards,
        int responseMs = 3000,
        bool firstAttempt = true,
        bool newlyLearned = false,
        int streakDays = 0) => new()
    {
        Grade = grade,
        Mode = mode,
        ResponseMs = responseMs,
        IsFirstAttemptForCardInSession = firstAttempt,
        IsNewlyLearned = newlyLearned,
        StreakDays = streakDays,
    };

    [Fact]
    public void IsCorrect_TrueForHardGoodEasy()
    {
        XpRules.IsCorrect(Grade.Again).Should().BeFalse();
        XpRules.IsCorrect(Grade.Hard).Should().BeTrue();
        XpRules.IsCorrect(Grade.Good).Should().BeTrue();
        XpRules.IsCorrect(Grade.Easy).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(1, 1.05)]
    [InlineData(5, 1.25)]
    [InlineData(10, 1.5)]
    [InlineData(11, 1.5)]
    [InlineData(100, 1.5)]
    [InlineData(-3, 1.0)]
    public void GetStreakMultiplier_AddsFivePercentPerDayCappedAtFifty(int days, double expected)
    {
        XpRules.GetStreakMultiplier(days).Should().BeApproximately(expected, 1e-9);
    }

    [Fact]
    public void GetStreakMultiplier_UsesCustomOptions()
    {
        var options = new XpOptions { StreakMultiplierStepPercent = 10, StreakMultiplierMaxPercent = 30 };
        XpRules.GetStreakMultiplier(2, options).Should().BeApproximately(1.2, 1e-9);
        XpRules.GetStreakMultiplier(5, options).Should().BeApproximately(1.3, 1e-9);
    }

    [Fact]
    public void ApplyStreakMultiplier_RoundsAndHandlesNonPositive()
    {
        XpRules.ApplyStreakMultiplier(0, 10).Should().Be(0);
        XpRules.ApplyStreakMultiplier(-10, 10).Should().Be(0);
        // 10 * 1.05 = 10.5 → 11 (AwayFromZero)
        XpRules.ApplyStreakMultiplier(10, 1).Should().Be(11);
        // 30 * 1.25 = 37.5 → 38
        XpRules.ApplyStreakMultiplier(30, 5).Should().Be(38);
        // 10 * 1.5 = 15
        XpRules.ApplyStreakMultiplier(10, 10).Should().Be(15);
    }

    [Fact]
    public void CalculateReviewXp_CorrectAnswer_GivesBaseXp()
    {
        XpRules.CalculateReviewXp(Review()).Should().Be(10);
    }

    [Fact]
    public void CalculateReviewXp_NewlyLearned_AddsBonus()
    {
        XpRules.CalculateReviewXp(Review(newlyLearned: true)).Should().Be(30);
    }

    [Fact]
    public void CalculateReviewXp_AppliesStreakMultiplier()
    {
        // (10 + 20) * 1.25 = 37.5 → 38
        XpRules.CalculateReviewXp(Review(newlyLearned: true, streakDays: 5)).Should().Be(38);
    }

    [Fact]
    public void CalculateReviewXp_AllGradeTypesExceptAgainGiveXp()
    {
        XpRules.CalculateReviewXp(Review(Grade.Hard)).Should().Be(10);
        XpRules.CalculateReviewXp(Review(Grade.Good)).Should().Be(10);
        XpRules.CalculateReviewXp(Review(Grade.Easy)).Should().Be(10);
    }

    [Fact]
    public void CalculateReviewXp_WrongAnswer_GivesNothing()
    {
        XpRules.CalculateReviewXp(Review(Grade.Again)).Should().Be(0);
    }

    [Fact]
    public void CalculateReviewXp_RepeatedAnswerOnSameCard_GivesNothing()
    {
        XpRules.CalculateReviewXp(Review(firstAttempt: false)).Should().Be(0);
        XpRules.CalculateReviewXp(Review(firstAttempt: false, newlyLearned: true, streakDays: 10)).Should().Be(0);
    }

    [Fact]
    public void CalculateReviewXp_TooFastAnswer_GivesNothing()
    {
        XpRules.CalculateReviewXp(Review(responseMs: 299)).Should().Be(0);
        XpRules.CalculateReviewXp(Review(responseMs: 300)).Should().Be(10);
        XpRules.CalculateReviewXp(Review(responseMs: 0)).Should().Be(0);
    }

    [Fact]
    public void CalculateReviewXp_PreviewAndMiniGame_GiveNothing()
    {
        XpRules.CalculateReviewXp(Review(mode: ReviewMode.Preview, newlyLearned: true)).Should().Be(0);
        XpRules.CalculateReviewXp(Review(mode: ReviewMode.MiniGame, newlyLearned: true)).Should().Be(0);
    }

    [Theory]
    [InlineData(ReviewMode.Cards)]
    [InlineData(ReviewMode.Typing)]
    [InlineData(ReviewMode.Choice)]
    [InlineData(ReviewMode.Listening)]
    public void CalculateReviewXp_StudyModesGiveXp(ReviewMode mode)
    {
        XpRules.CalculateReviewXp(Review(mode: mode)).Should().Be(10);
    }

    [Fact]
    public void CalculateReviewXp_GamificationDisabled_GivesNothing()
    {
        var options = new XpOptions { GamificationEnabled = false };
        XpRules.CalculateReviewXp(Review(newlyLearned: true, streakDays: 10), options).Should().Be(0);
    }

    [Fact]
    public void CalculateReviewXp_CustomOptions()
    {
        var options = new XpOptions { CorrectAnswerXp = 5, NewWordBonusXp = 15, MinResponseMsForXp = 100 };
        XpRules.CalculateReviewXp(Review(newlyLearned: true, responseMs: 100), options).Should().Be(20);
    }

    [Fact]
    public void DailyGoalBonus_IsFiftyWhenEnabledAndZeroWhenDisabled()
    {
        XpRules.DailyGoalBonus().Should().Be(50);
        XpRules.DailyGoalBonus(new XpOptions { GamificationEnabled = false }).Should().Be(0);
        XpRules.DailyGoalBonus(new XpOptions { DailyGoalBonusXp = 77 }).Should().Be(77);
    }

    private static GameXpContext Game(GameMode mode, int score, int wrong = 0, bool isWin = false, int streak = 0) => new()
    {
        Mode = mode,
        Score = score,
        WrongAttempts = wrong,
        IsWin = isWin,
        StreakDays = streak,
    };

    [Fact]
    public void CalculateGameXp_Lightning_FiveXpPerPoint()
    {
        XpRules.CalculateGameXp(Game(GameMode.Lightning, 12)).Should().Be(60);
    }

    [Fact]
    public void CalculateGameXp_Survival_SixXpPerPoint()
    {
        XpRules.CalculateGameXp(Game(GameMode.Survival, 10)).Should().Be(60);
    }

    [Fact]
    public void CalculateGameXp_Pairs_SubtractsPenaltyForMisses()
    {
        // 5 пар * 10 - 2 * 2 = 46
        XpRules.CalculateGameXp(Game(GameMode.Pairs, 5, wrong: 2)).Should().Be(46);
    }

    [Fact]
    public void CalculateGameXp_Pairs_HasMinimumXp()
    {
        // 1 * 10 - 10 * 2 = -10 → max(10, -10) = 10
        XpRules.CalculateGameXp(Game(GameMode.Pairs, 1, wrong: 10)).Should().Be(10);
    }

    [Fact]
    public void CalculateGameXp_Loss_GivesHalfReward()
    {
        // Lightning: score 5 < win score 10, isWin=false → base 25 → half 12.5 → 13
        XpRules.CalculateGameXp(Game(GameMode.Lightning, 5)).Should().Be(13);
    }

    [Fact]
    public void CalculateGameXp_ExplicitWin_OverridesLossRule()
    {
        XpRules.CalculateGameXp(Game(GameMode.Lightning, 5, isWin: true)).Should().Be(25);
    }

    [Fact]
    public void CalculateGameXp_AppliesStreakMultiplier()
    {
        // Lightning base 10*5=50 (win), streak 5 → 1.25 → 62.5 → 63
        XpRules.CalculateGameXp(Game(GameMode.Lightning, 10, streak: 5)).Should().Be(63);
    }

    [Fact]
    public void CalculateGameXp_ZeroScoreOrDisabled_GivesNothing()
    {
        XpRules.CalculateGameXp(Game(GameMode.Lightning, 0, isWin: true)).Should().Be(0);
        XpRules.CalculateGameXp(Game(GameMode.Lightning, -5, isWin: true)).Should().Be(0);
        XpRules.CalculateGameXp(Game(GameMode.Lightning, 20), new XpOptions { GamificationEnabled = false }).Should().Be(0);
    }

    [Fact]
    public void IsWinByScore_MatchesModeThresholds()
    {
        XpRules.IsWinByScore(GameMode.Lightning, 9).Should().BeFalse();
        XpRules.IsWinByScore(GameMode.Lightning, 10).Should().BeTrue();
        XpRules.IsWinByScore(GameMode.Survival, 4).Should().BeFalse();
        XpRules.IsWinByScore(GameMode.Survival, 5).Should().BeTrue();
        XpRules.IsWinByScore(GameMode.Pairs, 0).Should().BeFalse();
        XpRules.IsWinByScore(GameMode.Pairs, 1).Should().BeTrue();
        XpRules.IsWinByScore(GameMode.Letters, 0).Should().BeFalse();
        XpRules.IsWinByScore(GameMode.Letters, 1).Should().BeTrue();
        XpRules.IsWinByScore(GameMode.Duel, 2).Should().BeTrue();
    }

    [Fact]
    public void DefaultXpOptions_MatchSpecification()
    {
        var o = new XpOptions();
        o.GamificationEnabled.Should().BeTrue();
        o.CorrectAnswerXp.Should().Be(10);
        o.NewWordBonusXp.Should().Be(20);
        o.DailyGoalBonusXp.Should().Be(50);
        o.StreakMultiplierStepPercent.Should().Be(5);
        o.StreakMultiplierMaxPercent.Should().Be(50);
        o.MinResponseMsForXp.Should().Be(300);
    }
}
