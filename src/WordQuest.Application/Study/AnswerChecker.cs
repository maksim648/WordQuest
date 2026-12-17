namespace WordQuest.Application.Study;

/// <summary>Перевірка введеної відповіді з допуском дрібних помилок (FR-10) і генерація варіантів (FR-11).</summary>
public static class AnswerChecker
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var s = text.Trim().ToLowerInvariant()
            .Replace('’', '\'').Replace('`', '\'').Replace('´', '\'')
            .Replace('\u00A0', ' ');
        // Прибираємо розділові знаки в кінці (але не апостроф чи дефіс усередині).
        s = s.TrimEnd('.', '!', '?', ';', ':', ',');
        // Стискаємо пробіли.
        var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }

    public static IEnumerable<string> SplitVariants(string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected)) yield break;
        foreach (var raw in expected.Split(new[] { ',', ';', '/', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            yield return raw;
            if (raw.StartsWith("to ", StringComparison.OrdinalIgnoreCase) && raw.Length > 3)
                yield return raw[3..];
        }
    }

    public static int Levenshtein(string a, string b)
    {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>Скільки помилок дозволено для слова такої довжини.</summary>
    public static int AllowedTypos(int length) => length >= 9 ? 2 : length >= 4 ? 1 : 0;

    public static bool IsTypingCorrect(string? expected, string? actual)
    {
        var actualNorm = Normalize(actual);
        if (actualNorm.Length == 0) return false;

        foreach (var variant in SplitVariants(expected))
        {
            var e = Normalize(variant);
            if (e.Length == 0) continue;
            if (e == actualNorm) return true;
            if (Levenshtein(e, actualNorm) <= AllowedTypos(e.Length)) return true;
        }
        return false;
    }

    /// <summary>Чи збігається обраний варіант із правильним перекладом.</summary>
    public static bool IsChoiceCorrect(string? expectedTranslation, string? picked)
    {
        var pickedNorm = Normalize(picked);
        if (pickedNorm.Length == 0) return false;
        foreach (var variant in SplitVariants(expectedTranslation))
        {
            if (Normalize(variant) == pickedNorm) return true;
        }
        return false;
    }
}

public static class ChoiceOptions
{
    /// <summary>
    /// Формує варіанти відповіді: правильний переклад + відволікачі з тієї ж колоди.
    /// Якщо відволікачів бракує, повертає стільки, скільки є.
    /// </summary>
    public static IReadOnlyList<string> Build(string correct, IEnumerable<string> pool, int count = 4, Func<double>? random = null)
    {
        var rng = random ?? (() => Random.Shared.NextDouble());
        var correctTrimmed = (correct ?? string.Empty).Trim();
        if (correctTrimmed.Length == 0) return Array.Empty<string>();

        var correctNorm = AnswerChecker.Normalize(correctTrimmed);
        var seen = new HashSet<string>(StringComparer.Ordinal) { correctNorm };
        var distractors = new List<string>();

        foreach (var item in pool)
        {
            var t = (item ?? string.Empty).Trim();
            if (t.Length == 0) continue;
            if (seen.Add(AnswerChecker.Normalize(t))) distractors.Add(t);
        }

        Shuffle(distractors, rng);
        var take = Math.Max(0, Math.Min(count - 1, distractors.Count));
        var options = new List<string>(take + 1) { correctTrimmed };
        options.AddRange(distractors.Take(take));
        Shuffle(options, rng);
        return options;
    }

    public static void Shuffle<T>(IList<T> list, Func<double>? random = null)
    {
        var rng = random ?? (() => Random.Shared.NextDouble());
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = (int)(rng() * (i + 1));
            if (j < 0) j = 0;
            if (j > i) j = i;
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
