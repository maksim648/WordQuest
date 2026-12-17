namespace WordQuest.Domain.Gamification;

public sealed class XpOptions
{
    public bool GamificationEnabled { get; set; } = true;
    public int CorrectAnswerXp { get; set; } = 10;
    public int NewWordBonusXp { get; set; } = 20;
    public int DailyGoalBonusXp { get; set; } = 50;
    /// <summary>Множник серії: +5% за кожен день, максимум +50%.</summary>
    public int StreakMultiplierStepPercent { get; set; } = 5;
    public int StreakMultiplierMaxPercent { get; set; } = 50;
    /// <summary>Відповіді, швидші за цей час, не дають XP (захист від «накрутки»).</summary>
    public int MinResponseMsForXp { get; set; } = 300;
    // Нагороди за міні-ігри.
    public int LightningXpPerPoint { get; set; } = 5;
    public int LightningWinScore { get; set; } = 10;
    public int SurvivalXpPerPoint { get; set; } = 6;
    public int SurvivalWinScore { get; set; } = 5;
    public int PairsXpPerPair { get; set; } = 10;
    public int PairsPenaltyPerMiss { get; set; } = 2;
    public int PairsMinXp { get; set; } = 10;
}

public sealed record ReviewXpContext
{
    public Grade Grade { get; init; }
    public ReviewMode Mode { get; init; }
    public int ResponseMs { get; init; }
    public bool IsFirstAttemptForCardInSession { get; init; } = true;
    public bool IsNewlyLearned { get; init; }
    public int StreakDays { get; init; }
}

public sealed record GameXpContext
{
    public GameMode Mode { get; init; }
    public int Score { get; init; }
    public int WrongAttempts { get; init; }
    public bool IsWin { get; init; }
    public int StreakDays { get; init; }
}

/// <summary>Правила нарахування XP (розділ 5.1, 5.5).</summary>
public static class XpRules
{
    public static bool IsCorrect(Grade grade) => grade >= Grade.Hard;

    /// <summary>Множник серії: 1.0 + 5% за день, але не більше 1.5.</summary>
    public static double GetStreakMultiplier(int streakDays, XpOptions? options = null)
    {
        var o = options ?? new XpOptions();
        var days = Math.Max(0, streakDays);
        var bonus = Math.Min(o.StreakMultiplierMaxPercent, days * o.StreakMultiplierStepPercent);
        return 1 + bonus / 100.0;
    }

    public static int ApplyStreakMultiplier(int baseXp, int streakDays, XpOptions? options = null)
    {
        if (baseXp <= 0) return 0;
        return (int)Math.Round(baseXp * GetStreakMultiplier(streakDays, options), MidpointRounding.AwayFromZero);
    }

    /// <summary>XP за одне оцінювання картки в навчальній сесії.</summary>
    public static int CalculateReviewXp(ReviewXpContext ctx, XpOptions? options = null)
    {
        var o = options ?? new XpOptions();
        if (!o.GamificationEnabled) return 0;
        if (ctx.Mode is ReviewMode.Preview or ReviewMode.MiniGame) return 0;
        if (!ctx.IsFirstAttemptForCardInSession) return 0;
        if (!IsCorrect(ctx.Grade)) return 0;
        if (ctx.ResponseMs < o.MinResponseMsForXp) return 0;

        var baseXp = o.CorrectAnswerXp + (ctx.IsNewlyLearned ? o.NewWordBonusXp : 0);
        return ApplyStreakMultiplier(baseXp, ctx.StreakDays, o);
    }

    /// <summary>Бонус за виконання денної цілі (не множиться на серію).</summary>
    public static int DailyGoalBonus(XpOptions? options = null)
    {
        var o = options ?? new XpOptions();
        return o.GamificationEnabled ? o.DailyGoalBonusXp : 0;
    }

    /// <summary>XP за міні-гру: повна нагорода за перемогу, половина — за поразку.</summary>
    public static int CalculateGameXp(GameXpContext ctx, XpOptions? options = null)
    {
        var o = options ?? new XpOptions();
        if (!o.GamificationEnabled) return 0;
        if (ctx.Score <= 0) return 0;

        var baseXp = ctx.Mode switch
        {
            GameMode.Lightning => ctx.Score * o.LightningXpPerPoint,
            GameMode.Survival => ctx.Score * o.SurvivalXpPerPoint,
            GameMode.Pairs => Math.Max(o.PairsMinXp, ctx.Score * o.PairsXpPerPair - ctx.WrongAttempts * o.PairsPenaltyPerMiss),
            _ => ctx.Score,
        };

        var win = ctx.IsWin || IsWinByScore(ctx.Mode, ctx.Score, o);
        var adjusted = win ? baseXp : (int)Math.Round(baseXp * 0.5, MidpointRounding.AwayFromZero);
        return ApplyStreakMultiplier(adjusted, ctx.StreakDays, o);
    }

    public static bool IsWinByScore(GameMode mode, int score, XpOptions? options = null)
    {
        var o = options ?? new XpOptions();
        return mode switch
        {
            GameMode.Lightning => score >= o.LightningWinScore,
            GameMode.Survival => score >= o.SurvivalWinScore,
            GameMode.Pairs => score >= 1,
            _ => score > 0,
        };
    }
}
