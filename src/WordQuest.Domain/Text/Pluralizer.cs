namespace WordQuest.Domain.Text;

/// <summary>Українські форми множини: «1 слово, 2 слова, 5 слів».</summary>
public static class Pluralizer
{
    public static int GetFormIndex(long n)
    {
        var abs = Math.Abs(n);
        var mod100 = abs % 100;
        var mod10 = abs % 10;
        if (mod10 == 1 && mod100 != 11) return 0;
        if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return 1;
        return 2;
    }

    public static string Plural(long n, string one, string few, string many) => GetFormIndex(n) switch
    {
        0 => one,
        1 => few,
        _ => many,
    };

    /// <summary>Формат «N слово/слова/слів».</summary>
    public static string Format(long n, string one, string few, string many) => $"{n} {Plural(n, one, few, many)}";

    // Часті словники для інтерфейсу.
    public static string Words(long n) => Format(n, "слово", "слова", "слів");
    public static string Cards(long n) => Format(n, "картка", "картки", "карток");
    public static string Reviews(long n) => Format(n, "повторення", "повторення", "повторень");
    public static string Days(long n) => Format(n, "день", "дні", "днів");
    public static string Points(long n) => Format(n, "очко", "очки", "очок");
    public static string Crystals(long n) => Format(n, "кристал", "кристали", "кристалів");
    public static string Decks(long n) => Format(n, "колода", "колоди", "колод");
    public static string Minutes(long n) => Format(n, "хвилина", "хвилини", "хвилин");
    public static string Seconds(long n) => Format(n, "секунда", "секунди", "секунд");
    public static string Sessions(long n) => Format(n, "сесія", "сесії", "сесій");
    public static string Books(long n) => Format(n, "книга", "книги", "книг");
    public static string Achievements(long n) => Format(n, "досягнення", "досягнення", "досягнень");
    public static string Freezes(long n) => Format(n, "заморозка", "заморозки", "заморозок");
}
