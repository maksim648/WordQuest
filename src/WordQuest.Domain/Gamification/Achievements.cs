namespace WordQuest.Domain.Gamification;

/// <summary>Ключі метрик профілю, за якими перевіряються досягнення.</summary>
public static class AchievementMetrics
{
    public const string CardsCreated = "cards_created";
    public const string WordsLearned = "words_learned";
    public const string Level = "level";
    public const string DecksCreated = "decks_created";
    public const string BestStreak = "best_streak";
    public const string ReviewsTotal = "reviews_total";
    public const string DailyGoalsCompleted = "daily_goals_completed";
    public const string BestCorrectStreak = "best_correct_streak";
    public const string CorrectStreakCurrent = "correct_streak_current";
    public const string PerfectSessions = "perfect_sessions";
    public const string TotalAnswers = "total_answers";
    public const string CorrectAnswers = "correct_answers";
    public const string FastCorrectAnswers = "fast_correct_answers";
    public const string Accuracy90Qualified = "accuracy_90_qualified";
    public const string GamesTotalPlayed = "games_total_played";
    public const string LightningBest = "games_lightning_best";
    public const string PairsCleared = "games_pairs_cleared";
    public const string PairsFastCleared = "games_pairs_fast_cleared";
    public const string SurvivalBest = "games_survival_best";
    public const string BooksImported = "books_imported";
    public const string BookWordsLearned = "book_words_learned";
    public const string NightSessions = "night_sessions";
    public const string EarlySessions = "early_sessions";
    public const string Comebacks = "comebacks";
    public const string FreezesUsed = "freezes_used";
    public const string LongestSessionCards = "longest_session_cards";
    public const string ShopPurchases = "shop_purchases";
}

public sealed class AchievementDefinition
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public AchievementCategory Category { get; init; }
    public bool IsHidden { get; init; }
    public string Icon { get; init; } = "🏅";
    public string MetricKey { get; init; } = string.Empty;
    public long Target { get; init; } = 1;
    public int CrystalReward { get; init; } = 10;
}

public static class AchievementCategoryNames
{
    public static string Get(AchievementCategory category, bool plural = false) => category switch
    {
        AchievementCategory.Progress => plural ? "Прогрес" : "Прогрес",
        AchievementCategory.Regularity => "Регулярність",
        AchievementCategory.Accuracy => "Точність",
        AchievementCategory.Games => plural ? "Ігри" : "Ігри",
        AchievementCategory.Reading => "Читання",
        AchievementCategory.Hidden => "Приховані",
        _ => "Інше",
    };
}

/// <summary>Каталог досягнень версії 1.0 (45 досягнень, з них 6 прихованих).</summary>
public static class AchievementCatalog
{
    public static IReadOnlyList<AchievementDefinition> Defaults { get; } = Build();

    private static List<AchievementDefinition> Build() => new()
    {
        // ── Прогрес ──────────────────────────────────────────────────────────
        P("first_card", "Перше слово", "Додайте першу картку до колоди.", AchievementCategory.Progress, "🃏", AchievementMetrics.CardsCreated, 1, 10),
        P("words_10", "Перші 10 слів", "Вивчіть 10 слів.", AchievementCategory.Progress, "🔟", AchievementMetrics.WordsLearned, 10, 20),
        P("words_50", "Півсотні", "Вивчіть 50 слів.", AchievementCategory.Progress, "5️⃣", AchievementMetrics.WordsLearned, 50, 30),
        P("words_100", "100 слів", "Вивчіть 100 слів.", AchievementCategory.Progress, "💯", AchievementMetrics.WordsLearned, 100, 50),
        P("words_500", "500 слів", "Вивчіть 500 слів.", AchievementCategory.Progress, "🏆", AchievementMetrics.WordsLearned, 500, 100),
        P("words_1000", "1000 слів", "Вивчіть 1000 слів.", AchievementCategory.Progress, "👑", AchievementMetrics.WordsLearned, 1000, 200),
        P("level_5", "Досвідчений початківець", "Досягніть 5 рівня.", AchievementCategory.Progress, "⭐", AchievementMetrics.Level, 5, 30),
        P("level_10", "Майстер десятки", "Досягніть 10 рівня.", AchievementCategory.Progress, "🌟", AchievementMetrics.Level, 10, 50),
        P("level_25", "Пів шляху до легенди", "Досягніть 25 рівня.", AchievementCategory.Progress, "✨", AchievementMetrics.Level, 25, 100),
        P("level_50", "Легенда мови", "Досягніть 50 рівня.", AchievementCategory.Progress, "🏰", AchievementMetrics.Level, 50, 300),
        P("decks_3", "Три колоди", "Створіть 3 колоди.", AchievementCategory.Progress, "🗂️", AchievementMetrics.DecksCreated, 3, 20),
        P("decks_10", "Колекціонер колод", "Створіть 10 колод.", AchievementCategory.Progress, "📦", AchievementMetrics.DecksCreated, 10, 60),

        // ── Регулярність ─────────────────────────────────────────────────────
        P("streak_3", "Три дні поспіль", "Виконуйте денну ціль 3 дні підряд.", AchievementCategory.Regularity, "🔥", AchievementMetrics.BestStreak, 3, 20),
        P("streak_7", "Тиждень сили", "Виконуйте денну ціль 7 днів підряд.", AchievementCategory.Regularity, "🔥", AchievementMetrics.BestStreak, 7, 40),
        P("streak_30", "Місяць наполегливості", "Виконуйте денну ціль 30 днів підряд.", AchievementCategory.Regularity, "🌙", AchievementMetrics.BestStreak, 30, 100),
        P("streak_100", "Сотня днів", "Виконуйте денну ціль 100 днів підряд.", AchievementCategory.Regularity, "💎", AchievementMetrics.BestStreak, 100, 250),
        P("streak_365", "Рік без пропусків", "Виконуйте денну ціль 365 днів підряд.", AchievementCategory.Regularity, "🎆", AchievementMetrics.BestStreak, 365, 500),
        P("reviews_100", "Сотня повторень", "Зробіть 100 повторень.", AchievementCategory.Regularity, "🔁", AchievementMetrics.ReviewsTotal, 100, 20),
        P("reviews_1000", "Тисяча повторень", "Зробіть 1000 повторень.", AchievementCategory.Regularity, "♾️", AchievementMetrics.ReviewsTotal, 1000, 80),
        P("goals_10", "Десять цілей", "Виконайте денну ціль 10 разів.", AchievementCategory.Regularity, "🎯", AchievementMetrics.DailyGoalsCompleted, 10, 40),
        P("goals_50", "П'ятдесят цілей", "Виконайте денну ціль 50 разів.", AchievementCategory.Regularity, "🏹", AchievementMetrics.DailyGoalsCompleted, 50, 120),

        // ── Точність ─────────────────────────────────────────────────────────
        P("accurate_20", "Точний стрілець", "Дайте 20 правильних відповідей підряд.", AchievementCategory.Accuracy, "🎯", AchievementMetrics.BestCorrectStreak, 20, 40),
        P("accurate_50", "Бездоганна серія", "Дайте 50 правильних відповідей підряд.", AchievementCategory.Accuracy, "🎖️", AchievementMetrics.BestCorrectStreak, 50, 80),
        P("perfect_session", "Без жодної помилки", "Завершіть сесію без помилок.", AchievementCategory.Accuracy, "✅", AchievementMetrics.PerfectSessions, 1, 30),
        P("perfect_10", "Перфекціоніст", "Завершіть 10 сесій без помилок.", AchievementCategory.Accuracy, "💠", AchievementMetrics.PerfectSessions, 10, 100),
        P("fast_100", "Блискавична думка", "Дайте 100 правильних відповідей швидше ніж за 4 секунди.", AchievementCategory.Accuracy, "⚡", AchievementMetrics.FastCorrectAnswers, 100, 60),
        P("accuracy_90", "Влучність 90%", "Майте точність щонайменше 90% після 500 відповідей.", AchievementCategory.Accuracy, "📈", AchievementMetrics.Accuracy90Qualified, 1, 80),

        // ── Ігри ─────────────────────────────────────────────────────────────
        P("game_first", "Перша гра", "Зіграйте в будь-яку міні-гру.", AchievementCategory.Games, "🎮", AchievementMetrics.GamesTotalPlayed, 1, 10),
        P("lightning_20", "Іскра", "Наберіть 20 очок у «Блискавці».", AchievementCategory.Games, "🌩️", AchievementMetrics.LightningBest, 20, 40),
        P("lightning_40", "Гроза", "Наберіть 40 очок у «Блискавці».", AchievementCategory.Games, "⚡", AchievementMetrics.LightningBest, 40, 80),
        P("pairs_clear", "Майстер пар", "Пройдіть гру «Пари».", AchievementCategory.Games, "🧩", AchievementMetrics.PairsCleared, 1, 30),
        P("pairs_fast", "Швидкі пари", "Пройдіть «Пари» швидше ніж за 60 секунд.", AchievementCategory.Games, "⏱️", AchievementMetrics.PairsFastCleared, 1, 60),
        P("survival_10", "Живчик", "Дайте 10 правильних відповідей у «Виживанні».", AchievementCategory.Games, "🛡️", AchievementMetrics.SurvivalBest, 10, 30),
        P("survival_25", "Незламний", "Дайте 25 правильних відповідей у «Виживанні».", AchievementCategory.Games, "🏆", AchievementMetrics.SurvivalBest, 25, 80),
        P("games_25", "Завзятий гравець", "Зіграйте 25 міні-ігор.", AchievementCategory.Games, "🕹️", AchievementMetrics.GamesTotalPlayed, 25, 60),

        // ── Читання ──────────────────────────────────────────────────────────
        P("first_book", "Перша книга", "Імпортуйте книгу й вивчіть слово з неї.", AchievementCategory.Reading, "📖", AchievementMetrics.BookWordsLearned, 1, 50),
        P("bookworm", "Книголюб", "Імпортуйте 5 книг.", AchievementCategory.Reading, "🐛", AchievementMetrics.BooksImported, 5, 80),
        P("shelf_10", "Власна бібліотека", "Імпортуйте 10 книг.", AchievementCategory.Reading, "📚", AchievementMetrics.BooksImported, 10, 120),
        P("book_words_50", "Слово за словом", "Вивчіть 50 слів із книг.", AchievementCategory.Reading, "✍️", AchievementMetrics.BookWordsLearned, 50, 100),

        // ── Приховані ────────────────────────────────────────────────────────
        H("night_owl", "Нічна сова", "Завершіть сесію між 00:00 та 04:00.", "🦉", AchievementMetrics.NightSessions, 1, 30),
        H("early_bird", "Рання пташка", "Завершіть сесію до 07:00.", "🐦", AchievementMetrics.EarlySessions, 1, 30),
        H("comeback", "Повернення в гру", "Відновіть навчання після 7 днів перерви.", "🔄", AchievementMetrics.Comebacks, 1, 40),
        H("freeze_used", "Крижаний порятунок", "Використайте заморозку серії.", "🧊", AchievementMetrics.FreezesUsed, 1, 20),
        H("marathon", "Марафонець", "Опрацюйте 100 карток за одну сесію.", "🏃", AchievementMetrics.LongestSessionCards, 100, 80),
        H("shop_first", "Перша покупка", "Придбайте товар у магазині за кристали.", "💎", AchievementMetrics.ShopPurchases, 1, 20),
    };

    private static AchievementDefinition P(string code, string name, string desc, AchievementCategory cat, string icon, string metric, long target, int crystals)
        => new() { Code = code, Name = name, Description = desc, Category = cat, Icon = icon, MetricKey = metric, Target = target, CrystalReward = crystals };

    private static AchievementDefinition H(string code, string name, string desc, string icon, string metric, long target, int crystals)
        => new() { Code = code, Name = name, Description = desc, Category = AchievementCategory.Hidden, IsHidden = true, Icon = icon, MetricKey = metric, Target = target, CrystalReward = crystals };
}

/// <summary>Перевірка умов досягнень за метриками профілю.</summary>
public static class AchievementEvaluator
{
    public static IReadOnlyList<AchievementDefinition> FindNewlyUnlocked(
        IEnumerable<AchievementDefinition> catalog,
        IReadOnlyDictionary<string, long> metrics,
        IReadOnlySet<string> unlockedCodes)
    {
        var result = new List<AchievementDefinition>();
        foreach (var def in catalog)
        {
            if (unlockedCodes.Contains(def.Code)) continue;
            var value = metrics.TryGetValue(def.MetricKey, out var v) ? v : 0;
            if (value >= def.Target) result.Add(def);
        }
        return result;
    }

    public static long GetMetric(IReadOnlyDictionary<string, long> metrics, string key)
        => metrics.TryGetValue(key, out var v) ? v : 0;

    public static double GetProgress(AchievementDefinition def, IReadOnlyDictionary<string, long> metrics)
    {
        if (def.Target <= 0) return 1;
        return Math.Clamp(GetMetric(metrics, def.MetricKey) / (double)def.Target, 0, 1);
    }

    public static string FormatProgress(AchievementDefinition def, IReadOnlyDictionary<string, long> metrics)
    {
        var current = Math.Min(GetMetric(metrics, def.MetricKey), def.Target);
        return $"{current} / {def.Target}";
    }
}
