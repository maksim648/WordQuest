using WordQuest.Domain;

namespace WordQuest.Application.Text;

public sealed record ExtractedText(string Title, string Text, SourceType Type, string? Path);

/// <summary>Витягання тексту з файлів (TXT, EPUB, FB2, PDF, DOCX) або з буфера обміну.</summary>
public interface ITextExtractorRegistry
{
    IReadOnlyList<string> SupportedExtensions { get; }
    ExtractedText ExtractFile(string path);
    ExtractedText FromPlainText(string text, string title);
}

public sealed class ImportOptions
{
    public string SourceLang { get; set; } = "en";
    public int MinFrequency { get; set; } = 2;
    public int MinWordLength { get; set; } = 3;
    public int MaxCandidates { get; set; } = 200;
    public bool IgnoreStopWords { get; set; } = true;
    public bool IgnoreProperNouns { get; set; } = true;
    public bool IgnoreNumbers { get; set; } = true;
    public bool IgnoreKnownWords { get; set; } = true;
}

public sealed class ImportCandidate
{
    public string Lemma { get; init; } = string.Empty;
    public string DisplayWord { get; init; } = string.Empty;
    public int Frequency { get; init; }
    /// <summary>Ранг слова у частотному списку мови (менше — частіше в мові; 0 — невідомо).</summary>
    public int LanguageRank { get; init; }
    public string ContextSentence { get; init; } = string.Empty;
    public string Translation { get; init; } = string.Empty;
    public string Transcription { get; init; } = string.Empty;
    public string PartOfSpeech { get; init; } = string.Empty;
}

/// <summary>Токенізація, лематизація, фільтрація та сортування кандидатів (FR-16 – FR-18, FR-20, FR-21).</summary>
public interface ITextAnalyzer
{
    IReadOnlyList<ImportCandidate> Analyze(
        string text,
        ImportOptions options,
        string sourceLang,
        string targetLang,
        IReadOnlySet<string> knownWords,
        IReadOnlySet<string> rejectedWords);
}

public interface ILanguageTools
{
    string LanguageCode { get; }
    string DisplayName { get; }
    bool IsStopWord(string word);
    string Lemmatize(string word);
    string? GuessPartOfSpeech(string word);
    /// <summary>Ранг у частотному списку мови (1 — найчастіше слово), 0 — слово відсутнє у списку.</summary>
    int GetFrequencyRank(string lemma);
}

public interface ILanguageToolsProvider
{
    IReadOnlyList<string> SupportedLanguages { get; }
    ILanguageTools? Get(string languageCode);
}

public interface IDictionaryProvider
{
    IReadOnlyList<string> AvailablePairs { get; }
    string? Lookup(string lemma, string sourceLang, string targetLang);
    string? GetTranscription(string lemma, string sourceLang, string targetLang);
}
