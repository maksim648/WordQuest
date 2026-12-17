using System.Text.RegularExpressions;
using WordQuest.Application.Text;

namespace WordQuest.Infrastructure.Import;

/// <summary>Аналізатор тексту: токенізація, фільтрація, лематизація, переклад, частота й сортування.</summary>
public sealed class TextAnalyzer : ITextAnalyzer
{
    private static readonly Regex WordRegex = new(@"[\p{L}][\p{L}'’\-]*", RegexOptions.Compiled);
    private static readonly Regex SentenceSplit = new(@"(?<=[.!?…])\s+|\n+", RegexOptions.Compiled);

    private readonly ILanguageToolsProvider _languages;
    private readonly IDictionaryProvider _dictionary;

    public TextAnalyzer(ILanguageToolsProvider languages, IDictionaryProvider dictionary)
    {
        _languages = languages;
        _dictionary = dictionary;
    }

    public IReadOnlyList<ImportCandidate> Analyze(
        string text,
        ImportOptions options,
        string sourceLang,
        string targetLang,
        IReadOnlySet<string> knownWords,
        IReadOnlySet<string> rejectedWords)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<ImportCandidate>();
        var tools = _languages.Get(sourceLang);
        var lang = string.IsNullOrWhiteSpace(sourceLang) ? "en" : sourceLang.Trim().ToLowerInvariant();
        var minLen = Math.Max(1, options.MinWordLength);
        var minFreq = Math.Max(1, options.MinFrequency);

        var sentences = SentenceSplit.Split(text);
        var stats = new Dictionary<string, CandidateStat>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawSentence in sentences)
        {
            var sentence = rawSentence.Trim();
            if (sentence.Length == 0) continue;
            var matches = WordRegex.Matches(sentence);
            for (var i = 0; i < matches.Count; i++)
            {
                var token = matches[i].Value.Trim('\'', '-', '’');
                var lower = token.ToLowerInvariant().Replace('’', '\'');
                if (lower.Length < minLen) continue;
                if (options.IgnoreNumbers && lower.Any(char.IsDigit)) continue;

                var isSentenceStart = i == 0;
                var startsUpper = char.IsUpper(token[0]);
                var lemma = tools?.Lemmatize(lower) ?? lower;
                if (lemma.Length < Math.Min(minLen, lower.Length)) lemma = lower;
                lemma = lemma.Trim();
                if (lemma.Length == 0) continue;

                if (rejectedWords.Contains(lemma) || rejectedWords.Contains(lower)) continue;
                if (options.IgnoreKnownWords && (knownWords.Contains(lemma) || knownWords.Contains(lower))) continue;
                if (tools is not null && options.IgnoreStopWords && (tools.IsStopWord(lower) || tools.IsStopWord(lemma))) continue;

                // Власні назви: слово з великої літери не на початку речення (і не «I»).
                var properNoun = startsUpper && !isSentenceStart && lower != "i";
                if (options.IgnoreProperNouns && properNoun) continue;

                // Числівники та слова з цифрами відсікаються ще на етапі токена.
                if (!stats.TryGetValue(lemma, out var stat))
                {
                    stat = new CandidateStat(lemma, sentence);
                    stats[lemma] = stat;
                }
                stat.Count++;
            }
        }

        var candidates = new List<ImportCandidate>(stats.Count);
        foreach (var stat in stats.Values)
        {
            if (stat.Count < minFreq) continue;
            var rank = tools?.GetFrequencyRank(stat.Lemma) ?? 0;
            var translation = _dictionary.Lookup(stat.Lemma, lang, targetLang) ?? string.Empty;
            var transcription = _dictionary.GetTranscription(stat.Lemma, lang, targetLang) ?? string.Empty;
            var pos = tools?.GuessPartOfSpeech(stat.Lemma) ?? string.Empty;
            candidates.Add(new ImportCandidate
            {
                Lemma = stat.Lemma,
                DisplayWord = stat.Lemma,
                Frequency = stat.Count,
                LanguageRank = rank,
                ContextSentence = Truncate(stat.Context, 240),
                Translation = translation,
                Transcription = transcription,
                PartOfSpeech = pos,
            });
        }

        return candidates
            .OrderByDescending(c => c.Frequency)
            .ThenBy(c => c.LanguageRank <= 0 ? int.MaxValue : c.LanguageRank)
            .ThenBy(c => c.Lemma, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, options.MaxCandidates))
            .ToList();
    }

    private static string Truncate(string s, int max)
        => s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";

    private sealed class CandidateStat
    {
        public CandidateStat(string lemma, string context)
        {
            Lemma = lemma;
            Context = context;
        }
        public string Lemma { get; }
        public string Context { get; }
        public int Count { get; set; }
    }
}
