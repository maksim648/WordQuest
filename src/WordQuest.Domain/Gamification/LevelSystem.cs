namespace WordQuest.Domain.Gamification;

/// <summary>Параметри формули рівнів (виносяться в конфігурацію для балансування).</summary>
public sealed class LevelSystemOptions
{
    /// <summary>Базовий XP формули 100 × N^1.5.</summary>
    public double BaseXp { get; set; } = 100;
    public double Exponent { get; set; } = 1.5;
    public int MaxLevel { get; set; } = 50;
    /// <summary>Кристали за кожен новий рівень.</summary>
    public int CrystalsPerLevel { get; set; } = 25;
}

public sealed record LevelInfo(
    int Level,
    string Title,
    string Icon,
    long TotalXp,
    long LevelStartXp,
    long? NextLevelXp)
{
    public bool IsMaxLevel => NextLevelXp is null;

    /// <summary>Прогрес до наступного рівня від 0 до 1.</summary>
    public double Progress => NextLevelXp is null
        ? 1
        : Math.Clamp((TotalXp - LevelStartXp) / (double)(NextLevelXp.Value - LevelStartXp), 0, 1);

    public long XpToNextLevel => NextLevelXp is null ? 0 : Math.Max(0, NextLevelXp.Value - TotalXp);

    public long LevelSpanXp => NextLevelXp is null ? 0 : NextLevelXp.Value - LevelStartXp;

    public long XpInLevel => TotalXp - LevelStartXp;
}

/// <summary>
/// Рівні 1–50. Кумулятивний XP, необхідний для рівня N: 100 × N^1.5 (рівень 1 — стартовий, 0 XP).
/// </summary>
public static class LevelSystem
{
    private static readonly (int FromLevel, string Title, string Icon)[] Titles =
    {
        (1, "Новачок", "🌱"),
        (3, "Учень", "✏️"),
        (6, "Читач", "📖"),
        (10, "Мандрівник", "🧭"),
        (14, "Словознавець", "🔤"),
        (18, "Мовний слідопит", "🔍"),
        (22, "Оратор", "🎤"),
        (26, "Перекладач", "🌍"),
        (30, "Ерудит", "🎓"),
        (35, "Книголюб", "📚"),
        (40, "Поліглот", "🗣️"),
        (45, "Магістр слова", "🏛️"),
        (50, "Легенда мови", "👑"),
    };

    /// <summary>Кумулятивний XP, потрібний для досягнення рівня N.</summary>
    public static long XpThreshold(int level, LevelSystemOptions? options = null)
    {
        var o = options ?? new LevelSystemOptions();
        if (level <= 1) return 0;
        var effective = Math.Min(level, o.MaxLevel);
        return (long)Math.Round(o.BaseXp * Math.Pow(effective, o.Exponent), MidpointRounding.AwayFromZero);
    }

    public static int LevelFromXp(long totalXp, LevelSystemOptions? options = null)
    {
        var o = options ?? new LevelSystemOptions();
        var xp = Math.Max(0, totalXp);
        for (var level = o.MaxLevel; level >= 1; level--)
        {
            if (xp >= XpThreshold(level, o)) return level;
        }
        return 1;
    }

    public static (string Title, string Icon) GetTitle(int level)
    {
        var result = Titles[0];
        foreach (var t in Titles)
        {
            if (level >= t.FromLevel) result = t;
            else break;
        }
        return (result.Title, result.Icon);
    }

    public static LevelInfo GetLevelInfo(long totalXp, LevelSystemOptions? options = null)
    {
        var o = options ?? new LevelSystemOptions();
        var xp = Math.Max(0, totalXp);
        var level = LevelFromXp(xp, o);
        var (title, icon) = GetTitle(level);
        var start = XpThreshold(level, o);
        long? next = level >= o.MaxLevel ? null : XpThreshold(level + 1, o);
        return new LevelInfo(level, title, icon, xp, start, next);
    }

    /// <summary>Рівні, які були досягнуті під час переходу від oldXp до newXp (для нарахування кристалів).</summary>
    public static IReadOnlyList<int> LevelsGained(long oldXp, long newXp, LevelSystemOptions? options = null)
    {
        var from = LevelFromXp(oldXp, options);
        var to = LevelFromXp(Math.Max(oldXp, newXp), options);
        if (to <= from) return Array.Empty<int>();
        var list = new List<int>(to - from);
        for (var l = from + 1; l <= to; l++) list.Add(l);
        return list;
    }
}
