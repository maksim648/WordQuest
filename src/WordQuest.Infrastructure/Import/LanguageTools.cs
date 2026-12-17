using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using WordQuest.Application.Text;

namespace WordQuest.Infrastructure.Import;

/// <summary>Базовий клас мовних інструментів: стоп-слова, частотний список, спільна логіка.</summary>
public abstract class LanguageToolsBase : ILanguageTools
{
    private readonly HashSet<string> _stopWords;
    private readonly Dictionary<string, int> _frequencyRanks;
    private readonly Dictionary<string, string> _irregular;

    protected LanguageToolsBase(
        string code, string displayName, HashSet<string> stopWords,
        Dictionary<string, int>? frequencyRanks = null, Dictionary<string, string>? irregular = null)
    {
        LanguageCode = code;
        DisplayName = displayName;
        _stopWords = stopWords;
        _frequencyRanks = frequencyRanks ?? new Dictionary<string, int>(StringComparer.Ordinal);
        _irregular = irregular ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public string LanguageCode { get; }
    public string DisplayName { get; }
    protected HashSet<string> StopWords => _stopWords;
    protected Dictionary<string, int> FrequencyRanks => _frequencyRanks;
    protected Dictionary<string, string> Irregular => _irregular;

    public bool IsStopWord(string word) => _stopWords.Contains(NormalizeWord(word));

    public string Lemmatize(string word)
    {
        var w = NormalizeWord(word);
        if (w.Length == 0) return w;
        if (_irregular.TryGetValue(w, out var irregular)) return irregular;

        var lemma = LemmatizeCore(w);
        if (lemma.Length == 0) return w;

        // Якщо є частотний словник, віддаємо перевагу відомій формі.
        if (_frequencyRanks.Count > 0)
        {
            if (_frequencyRanks.ContainsKey(w) && !_frequencyRanks.ContainsKey(lemma)) return w;
            if (!_frequencyRanks.ContainsKey(lemma) && _irregular.TryGetValue(lemma, out var again)) return again;
        }
        return lemma;
    }

    protected abstract string LemmatizeCore(string word);

    public abstract string? GuessPartOfSpeech(string word);

    public int GetFrequencyRank(string lemma)
    {
        var w = NormalizeWord(lemma);
        return _frequencyRanks.TryGetValue(w, out var rank) ? rank : 0;
    }

    protected static string NormalizeWord(string? word)
        => (word ?? string.Empty).Trim().ToLowerInvariant().Replace('’', '\'');
}

/// <summary>Спрощена евристична лематизація англійської мови (правила + таблиця винятків).</summary>
public sealed class EnglishTools : LanguageToolsBase
{
    public EnglishTools(HashSet<string> stopWords, Dictionary<string, int> frequencyRanks)
        : base("en", "Англійська", stopWords, frequencyRanks, EnglishIrregulars()) { }

    public static HashSet<string> LoadStopWords() => LoadWords("Import/StopWords/en.txt");

    public static Dictionary<string, int> LoadFrequencyRanks()
    {
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        var lines = LoadResourceLines("Import/Frequency/en.txt");
        for (var i = 0; i < lines.Length; i++)
        {
            var w = lines[i].Trim().ToLowerInvariant();
            if (w.Length == 0) continue;
            ranks.TryAdd(w, i + 1);
        }
        return ranks;
    }

    internal static string[] LoadResourceLines(string relative)
    {
        var asm = Assembly.GetExecutingAssembly();
        var expected = "WordQuest.Infrastructure." + relative.Replace('/', '.').Replace('\\', '.');
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => string.Equals(n, expected, StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            var file = Path.GetFileName(relative);
            name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + file, StringComparison.OrdinalIgnoreCase));
        }
        if (name is null) return Array.Empty<string>();
        using var stream = asm.GetManifestResourceStream(name);
        if (stream is null) return Array.Empty<string>();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    internal static HashSet<string> LoadWords(string relative)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in LoadResourceLines(relative))
        {
            var w = line.Trim().ToLowerInvariant();
            if (w.Length > 0) set.Add(w);
        }
        return set;
    }

    protected override string LemmatizeCore(string w)
    {
        // Присвійний відмінок.
        if (w.EndsWith("'s", StringComparison.Ordinal) && w.Length > 3) w = w[..^2];
        if (w.EndsWith("s'", StringComparison.Ordinal) && w.Length > 3) w = w[..^1];
        if (Irregular.TryGetValue(w, out var irr)) return irr;

        if (w.Length <= 3) return w;

        // Множина / третя особа: -ies → -y, -es після шиплячих, -s.
        if (w.EndsWith("ies", StringComparison.Ordinal) && w.Length > 4) return w[..^3] + "y";
        if (w.EndsWith("sses", StringComparison.Ordinal) || w.EndsWith("shes", StringComparison.Ordinal)
            || w.EndsWith("ches", StringComparison.Ordinal) || w.EndsWith("xes", StringComparison.Ordinal)
            || w.EndsWith("zes", StringComparison.Ordinal))
            return w[..^2];
        if (w.EndsWith("s", StringComparison.Ordinal) && !w.EndsWith("ss", StringComparison.Ordinal)
            && !w.EndsWith("us", StringComparison.Ordinal) && !w.EndsWith("is", StringComparison.Ordinal))
        {
            var stem = w[..^1];
            if (stem.Length >= 2) return stem;
        }

        // Дієприкметник / минулий час: -ied → -y, -ed.
        if (w.EndsWith("ied", StringComparison.Ordinal) && w.Length > 4) return w[..^3] + "y";
        if (w.EndsWith("ed", StringComparison.Ordinal) && w.Length > 4)
        {
            var stem = w[..^2];
            if (stem.Length >= 3 && stem[^1] == stem[^2] && !IsVowel(stem[^1]) && !"lsz".Contains(stem[^1])) stem = stem[..^1];
            return stem;
        }

        // -ing.
        if (w.EndsWith("ing", StringComparison.Ordinal) && w.Length > 5)
        {
            var stem = w[..^3];
            if (stem.Length >= 3 && stem[^1] == stem[^2] && !IsVowel(stem[^1]) && !"lsz".Contains(stem[^1])) stem = stem[..^1];
            return stem;
        }

        // Вищий / найвищий ступінь: -ier → -y, -iest → -y, -er, -est (лише якщо основа є у частотному списку).
        if (w.EndsWith("ier", StringComparison.Ordinal) && w.Length > 4) return w[..^3] + "y";
        if (w.EndsWith("iest", StringComparison.Ordinal) && w.Length > 5) return w[..^4] + "y";
        if (FrequencyRanks.Count > 0)
        {
            if (w.EndsWith("er", StringComparison.Ordinal) && w.Length > 4)
            {
                var stem = w[..^2];
                if (stem.Length >= 3 && stem[^1] == stem[^2] && !IsVowel(stem[^1])) stem = stem[..^1];
                if (FrequencyRanks.ContainsKey(stem)) return stem;
            }
            if (w.EndsWith("est", StringComparison.Ordinal) && w.Length > 5)
            {
                var stem = w[..^3];
                if (stem.Length >= 3 && stem[^1] == stem[^2] && !IsVowel(stem[^1])) stem = stem[..^1];
                if (FrequencyRanks.ContainsKey(stem)) return stem;
            }
        }

        return w;
    }

    public override string? GuessPartOfSpeech(string word)
    {
        var w = (word ?? string.Empty).ToLowerInvariant();
        if (w.Length < 3) return string.Empty;
        if (w.EndsWith("tion") || w.EndsWith("sion") || w.EndsWith("ment") || w.EndsWith("ness") || w.EndsWith("ity") || w.EndsWith("ship") || w.EndsWith("hood")) return "іменник";
        if (w.EndsWith("ous") || w.EndsWith("ful") || w.EndsWith("less") || w.EndsWith("able") || w.EndsWith("ible") || w.EndsWith("ive") || w.EndsWith("al") || w.EndsWith("ic")) return "прикметник";
        if (w.EndsWith("ly")) return "прислівник";
        if (w.EndsWith("ize") || w.EndsWith("ise") || w.EndsWith("ify") || w.EndsWith("ate")) return "дієслово";
        if (Irregular.ContainsKey(w)) return "дієслово";
        return string.Empty;
    }

    private static bool IsVowel(char c) => "aeiou".Contains(c);

    private static Dictionary<string, string> EnglishIrregulars()
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string lemma, params string[] forms)
        {
            d[lemma] = lemma;
            foreach (var f in forms) d[f] = lemma;
        }

        Add("be", "am", "is", "are", "was", "were", "been", "being");
        Add("have", "has", "had", "having");
        Add("do", "does", "did", "done", "doing");
        Add("go", "goes", "went", "gone", "going");
        Add("say", "said", "saying");
        Add("get", "got", "gotten", "getting");
        Add("make", "made", "making");
        Add("know", "knew", "known", "knowing");
        Add("think", "thought", "thinking");
        Add("take", "took", "taken", "taking");
        Add("see", "saw", "seen", "seeing");
        Add("come", "came", "coming");
        Add("give", "gave", "given", "giving");
        Add("find", "found", "finding");
        Add("tell", "told", "telling");
        Add("feel", "felt", "feeling");
        Add("leave", "left", "leaving");
        Add("keep", "kept", "keeping");
        Add("begin", "began", "begun", "beginning");
        Add("bring", "brought", "bringing");
        Add("buy", "bought", "buying");
        Add("build", "built", "building");
        Add("catch", "caught", "catching");
        Add("teach", "taught", "teaching");
        Add("fight", "fought", "fighting");
        Add("seek", "sought", "seeking");
        Add("sell", "sold", "selling");
        Add("spend", "spent", "spending");
        Add("send", "sent", "sending");
        Add("lose", "lost", "losing");
        Add("pay", "paid", "paying");
        Add("meet", "met", "meeting");
        Add("sit", "sat", "sitting");
        Add("stand", "stood", "standing");
        Add("understand", "understood", "understanding");
        Add("win", "won", "winning");
        Add("run", "ran", "running");
        Add("write", "wrote", "written", "writing");
        Add("speak", "spoke", "spoken", "speaking");
        Add("read", "reading");
        Add("put", "putting");
        Add("mean", "meant", "meaning");
        Add("hold", "held", "holding");
        Add("hear", "heard", "hearing");
        Add("grow", "grew", "grown", "growing");
        Add("draw", "drew", "drawn", "drawing");
        Add("fall", "fell", "fallen", "falling");
        Add("fly", "flew", "flown", "flying");
        Add("wear", "wore", "worn", "wearing");
        Add("choose", "chose", "chosen", "choosing");
        Add("drive", "drove", "driven", "driving");
        Add("eat", "ate", "eaten", "eating");
        Add("drink", "drank", "drunk", "drinking");
        Add("sleep", "slept", "sleeping");
        Add("swim", "swam", "swum", "swimming");
        Add("sing", "sang", "sung", "singing");
        Add("throw", "threw", "thrown", "throwing");
        Add("break", "broke", "broken", "breaking");
        Add("hide", "hid", "hidden", "hiding");
        Add("ride", "rode", "ridden", "riding");
        Add("rise", "rose", "risen", "rising");
        Add("shake", "shook", "shaken", "shaking");
        Add("steal", "stole", "stolen", "stealing");
        Add("wake", "woke", "woken", "waking");
        Add("freeze", "froze", "frozen", "freezing");
        Add("forget", "forgot", "forgotten", "forgetting");
        Add("become", "became", "becoming");
        Add("show", "showed", "shown", "showing");
        Add("child", "children");
        Add("man", "men");
        Add("woman", "women");
        Add("person", "people");
        Add("mouse", "mice");
        Add("foot", "feet");
        Add("tooth", "teeth");
        Add("goose", "geese");
        Add("life", "lives");
        Add("wife", "wives");
        Add("knife", "knives");
        Add("leaf", "leaves");
        Add("half", "halves");
        Add("self", "selves");
        Add("shelf", "shelves");
        Add("wolf", "wolves");
        Add("tomato", "tomatoes");
        Add("potato", "potatoes");
        Add("hero", "heroes");
        Add("good", "better", "best");
        Add("bad", "worse", "worst");
        Add("make", "making");
        Add("love", "loving", "loved");
        Add("move", "moving", "moved");
        Add("use", "using", "used");
        Add("live", "living", "lived");
        Add("believe", "believing", "believed");
        Add("decide", "deciding", "decided");
        Add("create", "creating", "created");
        Add("include", "including", "included");
        Add("continue", "continuing", "continued");
        Add("provide", "providing", "provided");
        Add("become", "becoming");
        Add("change", "changing", "changed");
        Add("place", "placing", "placed");
        Add("face", "facing", "faced");
        Add("hope", "hoping", "hoped");
        Add("close", "closing", "closed");
        Add("raise", "raising", "raised");
        Add("serve", "serving", "served");
        Add("require", "requiring", "required");
        Add("belong", "belonging", "belonged");
        Add("notice", "noticing", "noticed");
        Add("imagine", "imagining", "imagined");
        Add("arrive", "arriving", "arrived");
        Add("share", "sharing", "shared");
        Add("care", "caring", "cared");
        Add("prepare", "preparing", "prepared");
        Add("compare", "comparing", "compared");
        Add("explore", "exploring", "explored");
        Add("answer", "answering", "answered");
        return d;
    }
}

/// <summary>Німецька: стоп-слова + спрощена евристика відкидання закінчень.</summary>
public sealed class GermanTools : LanguageToolsBase
{
    public GermanTools() : base("de", "Німецька", EnglishTools.LoadWords("Import/StopWords/de.txt")) { }

    protected override string LemmatizeCore(string w)
    {
        if (w.Length <= 4) return w;
        foreach (var suffix in new[] { "ern", "en", "er", "es", "em", "e", "n", "s" })
        {
            if (w.EndsWith(suffix, StringComparison.Ordinal) && w.Length - suffix.Length >= 3)
                return w[..^suffix.Length];
        }
        return w;
    }

    public override string? GuessPartOfSpeech(string word)
    {
        var w = (word ?? string.Empty).ToLowerInvariant();
        if (w.EndsWith("ung") || w.EndsWith("heit") || w.EndsWith("keit") || w.EndsWith("schaft")) return "іменник";
        if (w.EndsWith("lich") || w.EndsWith("isch") || w.EndsWith("bar")) return "прикметник";
        return string.Empty;
    }
}

/// <summary>Польська: стоп-слова + спрощена евристика відкидання закінчень.</summary>
public sealed class PolishTools : LanguageToolsBase
{
    public PolishTools() : base("pl", "Польська", EnglishTools.LoadWords("Import/StopWords/pl.txt")) { }

    protected override string LemmatizeCore(string w)
    {
        if (w.Length <= 4) return w;
        foreach (var suffix in new[] { "ami", "ach", "owi", "ów", "em", "ie", "ą", "ę", "y", "i", "a", "u", "e" })
        {
            if (w.EndsWith(suffix, StringComparison.Ordinal) && w.Length - suffix.Length >= 3)
                return w[..^suffix.Length];
        }
        return w;
    }

    public override string? GuessPartOfSpeech(string word)
    {
        var w = (word ?? string.Empty).ToLowerInvariant();
        if (w.EndsWith("nie") || w.EndsWith("ość") || w.EndsWith("cja")) return "іменник";
        if (w.EndsWith("owy") || w.EndsWith("ny") || w.EndsWith("ski")) return "прикметник";
        return string.Empty;
    }
}

public sealed class LanguageToolsProvider : ILanguageToolsProvider
{
    private readonly Dictionary<string, ILanguageTools> _tools;

    public LanguageToolsProvider(IEnumerable<ILanguageTools> tools)
    {
        _tools = tools.ToDictionary(t => t.LanguageCode, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> SupportedLanguages => _tools.Keys.ToList();
    public ILanguageTools? Get(string languageCode)
        => string.IsNullOrWhiteSpace(languageCode) ? null : _tools.GetValueOrDefault(languageCode.Trim().ToLowerInvariant());
}
