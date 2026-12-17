using WordQuest.Application.Abstractions;
using WordQuest.Application.Text;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;

namespace WordQuest.Application.Services;

public sealed record ImportAnalysis(ExtractedText Source, IReadOnlyList<ImportCandidate> Candidates);

public sealed record ImportCommitResult(
    int DeckId, int Added, int DuplicatesSkipped, IReadOnlyList<AchievementDefinition> NewlyUnlocked);

/// <summary>Імпорт слів із текстів і книг (FR-15 – FR-21).</summary>
public sealed class ImportService
{
    public const string KnownKeyPrefix = "import.known.";
    public const string RejectedKeyPrefix = "import.rejected.";

    private readonly ITextExtractorRegistry _extractors;
    private readonly ITextAnalyzer _analyzer;
    private readonly ICardRepository _cards;
    private readonly ISourceRepository _sources;
    private readonly SettingsService _settings;
    private readonly DeckService _decks;
    private readonly CardService _cardService;
    private readonly AchievementService _achievements;
    private readonly IProfileRepository _profiles;
    private readonly IClock _clock;

    public ImportService(
        ITextExtractorRegistry extractors,
        ITextAnalyzer analyzer,
        ICardRepository cards,
        ISourceRepository sources,
        SettingsService settings,
        DeckService decks,
        CardService cardService,
        AchievementService achievements,
        IProfileRepository profiles,
        IClock clock)
    {
        _extractors = extractors;
        _analyzer = analyzer;
        _cards = cards;
        _sources = sources;
        _settings = settings;
        _decks = decks;
        _cardService = cardService;
        _achievements = achievements;
        _profiles = profiles;
        _clock = clock;
    }

    public IReadOnlyList<string> SupportedExtensions => _extractors.SupportedExtensions;

    public ImportOptions CreateOptions(int profileId, string sourceLang)
    {
        var s = _settings.Get(profileId);
        return new ImportOptions
        {
            SourceLang = sourceLang,
            MinFrequency = s.ImportMinFrequency,
            MinWordLength = s.ImportMinWordLength,
            IgnoreStopWords = s.ImportIgnoreStopWords,
            IgnoreProperNouns = s.ImportIgnoreProperNouns,
            IgnoreNumbers = s.ImportIgnoreNumbers,
            IgnoreKnownWords = s.ImportIgnoreKnown,
        };
    }

    public ImportAnalysis AnalyzeFile(Profile profile, string path, string sourceLang, string targetLang, ImportOptions options)
        => Analyze(profile, _extractors.ExtractFile(path), sourceLang, targetLang, options);

    public ImportAnalysis AnalyzeText(Profile profile, string text, string title, string sourceLang, string targetLang, ImportOptions options)
        => Analyze(profile, _extractors.FromPlainText(text, title), sourceLang, targetLang, options);

    public ImportAnalysis Analyze(Profile profile, ExtractedText source, string sourceLang, string targetLang, ImportOptions options)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(source);
        var known = new HashSet<string>(_cards.GetKnownWords(profile.Id), StringComparer.OrdinalIgnoreCase);
        known.UnionWith(GetWordList(profile.Id, KnownKeyPrefix + sourceLang));
        var rejected = GetWordSet(profile.Id, RejectedKeyPrefix + sourceLang);

        var candidates = _analyzer.Analyze(source.Text, options, sourceLang, targetLang, known, rejected);
        return new ImportAnalysis(source, candidates);
    }

    public IReadOnlyList<string> GetWordList(int profileId, string key)
    {
        var raw = _settings.GetRaw(profileId, key);
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
        return raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public IReadOnlySet<string> GetWordSet(int profileId, string key)
        => new HashSet<string>(GetWordList(profileId, key), StringComparer.OrdinalIgnoreCase);

    public ImportCommitResult Commit(
        Profile profile,
        int? deckId,
        string? newDeckName,
        string sourceLang,
        string targetLang,
        ExtractedText source,
        IReadOnlyList<ImportCandidate> selected,
        IReadOnlyList<string>? knownMarked = null,
        IReadOnlyList<string>? rejectedMarked = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(selected);

        var deck = deckId is int id && id > 0 ? _decks.GetDeck(id) : null;
        if (deck is null)
        {
            var title = string.IsNullOrWhiteSpace(newDeckName) ? DefaultDeckName(source) : newDeckName!.Trim();
            deck = _decks.Create(profile, title, $"Імпорт: {source.Title}", sourceLang, targetLang);
        }

        var sourceRow = new Source
        {
            ProfileId = profile.Id,
            Title = string.IsNullOrWhiteSpace(source.Title) ? "Без назви" : source.Title.Trim(),
            Type = source.Type,
            Path = source.Path ?? string.Empty,
            ImportedAt = _clock.Now,
        };
        sourceRow.Id = _sources.Create(sourceRow);

        var inputs = new List<CardInput>(selected.Count);
        foreach (var c in selected)
        {
            if (string.IsNullOrWhiteSpace(c.DisplayWord)) continue;
            inputs.Add(new CardInput
            {
                Word = c.DisplayWord,
                Translation = c.Translation ?? string.Empty,
                Transcription = c.Transcription ?? string.Empty,
                PartOfSpeech = c.PartOfSpeech ?? string.Empty,
                Example = c.ContextSentence ?? string.Empty,
                Note = $"Частота в тексті: {c.Frequency}" + (c.LanguageRank > 0 ? $"; ранг у мові: {c.LanguageRank}" : string.Empty),
                SourceId = sourceRow.Id,
            });
        }

        var res = _cardService.AddCards(profile, deck.Id, inputs, createAchievementMetrics: false);

        _achievements.AddMetric(profile.Id, AchievementMetrics.CardsCreated, res.Added);
        if (source.Type == SourceType.Book)
            _achievements.AddMetric(profile.Id, AchievementMetrics.BooksImported, 1);
        var unlocked = _achievements.Evaluate(profile);
        _profiles.Update(profile);

        AppendWords(profile.Id, KnownKeyPrefix + sourceLang, knownMarked);
        AppendWords(profile.Id, RejectedKeyPrefix + sourceLang, rejectedMarked);

        return new ImportCommitResult(deck.Id, res.Added, res.SkippedDuplicates, unlocked);
    }

    private static string DefaultDeckName(ExtractedText source)
    {
        var title = (source.Title ?? string.Empty).Trim();
        if (title.Length == 0) title = "Імпорт";
        if (title.Length > 60) title = title[..60];
        return title;
    }

    private void AppendWords(int profileId, string key, IReadOnlyList<string>? words)
    {
        if (words is null || words.Count == 0) return;
        var existing = new HashSet<string>(GetWordList(profileId, key), StringComparer.OrdinalIgnoreCase);
        var merged = existing.ToList();
        foreach (var w in words)
        {
            var t = (w ?? string.Empty).Trim();
            if (t.Length == 0) continue;
            if (existing.Add(t)) merged.Add(t);
        }
        _settings.SetRaw(profileId, key, string.Join("\n", merged));
    }
}
