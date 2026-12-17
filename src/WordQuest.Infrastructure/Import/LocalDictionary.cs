using System.Text;
using WordQuest.Application.Text;
using WordQuest.Infrastructure.Data;

namespace WordQuest.Infrastructure.Import;

/// <summary>Локальний словник: вбудований глосарій en→uk + TSV-файли з каталогу dictionaries (без мережі).</summary>
public sealed class LocalDictionaryProvider : IDictionaryProvider
{
    private sealed record Entry(string Translation, string Transcription);
    private readonly Dictionary<string, Dictionary<string, Entry>> _pairs = new(StringComparer.OrdinalIgnoreCase);

    public LocalDictionaryProvider(string? dictionariesDirectory = null)
    {
        LoadBuiltIn();
        var dir = dictionariesDirectory ?? AppPaths.DictionariesDirectory;
        LoadDirectory(dir);
    }

    public IReadOnlyList<string> AvailablePairs => _pairs.Keys.OrderBy(k => k).ToList();

    public string? Lookup(string lemma, string sourceLang, string targetLang)
    {
        var entry = Find(lemma, sourceLang, targetLang);
        return entry is null || string.IsNullOrWhiteSpace(entry.Translation) ? null : entry.Translation;
    }

    public string? GetTranscription(string lemma, string sourceLang, string targetLang)
    {
        var entry = Find(lemma, sourceLang, targetLang);
        return entry is null || string.IsNullOrWhiteSpace(entry.Transcription) ? null : entry.Transcription;
    }

    private Entry? Find(string lemma, string sourceLang, string targetLang)
    {
        if (string.IsNullOrWhiteSpace(lemma)) return null;
        var key = $"{NormalizeCode(sourceLang)}-{NormalizeCode(targetLang)}";
        if (!_pairs.TryGetValue(key, out var dict)) return null;
        var w = lemma.Trim().ToLowerInvariant();
        if (dict.TryGetValue(w, out var e)) return e;
        // Спроба відкинути типові закінчення, якщо лема не знайдена.
        foreach (var suffix in new[] { "'s", "s", "es", "ed", "ing" })
        {
            if (w.Length > suffix.Length + 2 && w.EndsWith(suffix, StringComparison.Ordinal) && dict.TryGetValue(w[..^suffix.Length], out e))
                return e;
        }
        return null;
    }

    private static string NormalizeCode(string? code) => (code ?? string.Empty).Trim().ToLowerInvariant();

    private void LoadBuiltIn()
    {
        var lines = EnglishTools.LoadResourceLines("Import/Glossary/en-uk.tsv");
        LoadLines("en-uk", lines);
    }

    private void LoadDirectory(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.EnumerateFiles(dir, "*.tsv"))
            {
                var pair = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                if (!pair.Contains('-')) continue;
                LoadLines(pair, File.ReadAllLines(file, Encoding.UTF8));
            }
        }
        catch (IOException) { /* словники необов'язкові */ }
        catch (UnauthorizedAccessException) { }
    }

    private void LoadLines(string pair, IEnumerable<string> lines)
    {
        if (!_pairs.TryGetValue(pair, out var dict))
        {
            dict = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            _pairs[pair] = dict;
        }
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split('\t');
            var word = parts[0].Trim().ToLowerInvariant();
            if (word.Length == 0) continue;
            var translation = parts.Length > 1 ? parts[1].Trim() : string.Empty;
            var transcription = parts.Length > 2 ? parts[2].Trim() : string.Empty;
            dict[word] = new Entry(translation, transcription);
        }
    }
}
