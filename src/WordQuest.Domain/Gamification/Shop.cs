namespace WordQuest.Domain.Gamification;

/// <summary>Віртуальний магазин: теми, аватари, заморозки серії.</summary>
public sealed record ShopItem(string Id, string Name, string Icon, int Price, string Kind, string Description = "");

public static class ShopCatalog
{
    public const string KindTheme = "theme";
    public const string KindAvatar = "avatar";
    public const string KindFreeze = "freeze";

    public const string FreezeItemId = "freeze";
    public const int FreezePrice = 40;

    public static IReadOnlyList<ShopItem> Items { get; } = new List<ShopItem>
    {
        // Теми. Світла й темна — безкоштовні (Id збігається з назвою теми в ThemeManager).
        new("light", "Світла", "☀️", 0, KindTheme, "Класична світла тема"),
        new("dark", "Темна", "🌙", 0, KindTheme, "Класична темна тема"),
        new("forest", "Ліс", "🌲", 80, KindTheme, "Зелена тема з теплими відтінками"),
        new("ocean", "Океан", "🌊", 80, KindTheme, "Спокійна синя тема"),
        new("sunset", "Захід сонця", "🌅", 100, KindTheme, "Тепла тема в помаранчевих тонах"),
        new("midnight", "Північ", "🌌", 120, KindTheme, "Глибока темна тема з фіолетовим акцентом"),

        // Аватари.
        new("avatar:owl", "Сова", "🦉", 0, KindAvatar),
        new("avatar:cat", "Кіт", "🐱", 30, KindAvatar),
        new("avatar:fox", "Лис", "🦊", 40, KindAvatar),
        new("avatar:panda", "Панда", "🐼", 30, KindAvatar),
        new("avatar:lion", "Лев", "🦁", 50, KindAvatar),
        new("avatar:rocket", "Ракета", "🚀", 50, KindAvatar),
        new("avatar:robot", "Робот", "🤖", 60, KindAvatar),
        new("avatar:dragon", "Дракон", "🐉", 60, KindAvatar),
        new("avatar:wizard", "Чарівник", "🧙", 60, KindAvatar),
        new("avatar:unicorn", "Єдиноріг", "🦄", 80, KindAvatar),

        // Заморозка серії.
        new(FreezeItemId, "Заморозка серії", "🧊", FreezePrice, KindFreeze, "Дозволяє пропустити один день без втрати серії"),
    };

    public static ShopItem? Find(string id) => Items.FirstOrDefault(i => i.Id == id);

    public static bool IsFreeTheme(string themeName) => themeName is "light" or "dark";
}
