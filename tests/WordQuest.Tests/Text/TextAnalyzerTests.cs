using FluentAssertions;
using WordQuest.Application.Text;
using WordQuest.Infrastructure.Import;

namespace WordQuest.Tests.Text;

public class TextAnalyzerTests
{
    private static readonly EnglishTools English = new(EnglishTools.LoadStopWords(), EnglishTools.LoadFrequencyRanks());
    private static readonly HashSet<string> Empty = new(StringComparer.OrdinalIgnoreCase);

    private readonly LanguageToolsProvider _languages = new(new ILanguageTools[] { English, new GermanTools(), new PolishTools() });
    private readonly LocalDictionaryProvider _dictionary = new(Path.Combine(Path.GetTempPath(), "wq-no-dict-" + Guid.NewGuid().ToString("N")));

    private TextAnalyzer CreateAnalyzer() => new(_languages, _dictionary);

    private static ImportOptions Options(Action<ImportOptions>? mutate = null)
    {
        var o = new ImportOptions { SourceLang = "en", MinFrequency = 1, MinWordLength = 3, MaxCandidates = 200 };
        mutate?.Invoke(o);
        return o;
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t  ")]
    public void Analyze_EmptyOrWhitespace_ReturnsEmpty(string text)
    {
        CreateAnalyzer().Analyze(text, Options(), "en", "uk", Empty, Empty).Should().BeEmpty();
    }

    [Fact]
    public void Analyze_LemmatizesCountsAndSortsByFrequencyDescending()
    {
        var text = "Cats sleep. A cat sleeps. The cat runs. Dogs bark. Dogs bark again.";

        var result = CreateAnalyzer().Analyze(text, Options(), "en", "uk", Empty, Empty);

        result.Select(c => c.Lemma).Should().Contain(new[] { "cat", "sleep", "run", "dog", "bark" });
        result.Single(c => c.Lemma == "cat").Frequency.Should().Be(3);
        result.Single(c => c.Lemma == "sleep").Frequency.Should().Be(2);
        result.Single(c => c.Lemma == "run").Frequency.Should().Be(1);
        result.Single(c => c.Lemma == "dog").Frequency.Should().Be(2);
        result.Single(c => c.Lemma == "bark").Frequency.Should().Be(2);
        result.Select(c => c.Frequency).Should().BeInDescendingOrder();
        result.Select(c => c.Lemma).Should().OnlyHaveUniqueItems();
        result.Should().NotContain(c => c.Lemma == "a" || c.Lemma == "the");
    }

    [Fact]
    public void Analyze_FillsTranslationTranscriptionRankPosAndSentenceContext()
    {
        var result = CreateAnalyzer().Analyze("The information is very useful and quickly organizes. Cats sleep.", Options(), "en", "uk", Empty, Empty);

        var info = result.Single(c => c.Lemma == "information");
        info.Frequency.Should().Be(1);
        info.DisplayWord.Should().Be("information");
        info.PartOfSpeech.Should().Be("іменник");
        info.LanguageRank.Should().BeGreaterThan(0);
        info.ContextSentence.Should().Contain("useful");

        result.Single(c => c.Lemma == "useful").PartOfSpeech.Should().Be("прикметник");
        result.Single(c => c.Lemma == "quickly").PartOfSpeech.Should().Be("прислівник");

        var cat = result.Single(c => c.Lemma == "cat");
        cat.Translation.Should().NotBeNullOrWhiteSpace();
        cat.Transcription.Should().NotBeNullOrWhiteSpace();
        cat.ContextSentence.Should().Contain("Cats sleep");
    }

    [Fact]
    public void Analyze_WithUnknownTargetLanguage_LeavesTranslationEmpty()
    {
        var cat = CreateAnalyzer().Analyze("cat", Options(), "en", "xx", Empty, Empty).Single();

        cat.Translation.Should().BeEmpty();
        cat.Transcription.Should().BeEmpty();
    }

    [Fact]
    public void Analyze_MinFrequency_MinWordLength_And_MaxCandidates_AreApplied()
    {
        var text = "alpha beta beta gamma gamma gamma delta delta delta delta";
        var analyzer = CreateAnalyzer();

        analyzer.Analyze(text, Options(o => o.MinFrequency = 3), "en", "uk", Empty, Empty)
            .Select(c => c.Lemma).Should().BeEquivalentTo("gamma", "delta");

        analyzer.Analyze(text, Options(o => o.MinFrequency = 2), "en", "uk", Empty, Empty)
            .Select(c => c.Lemma).Should().BeEquivalentTo("beta", "gamma", "delta");

        analyzer.Analyze(text, Options(o => o.MaxCandidates = 2), "en", "uk", Empty, Empty)
            .Select(c => c.Lemma).Should().Equal("delta", "gamma");

        analyzer.Analyze(text, Options(o => o.MinWordLength = 6), "en", "uk", Empty, Empty).Should().BeEmpty();

        analyzer.Analyze("alpha beta beta", Options(o => o.MinWordLength = 5), "en", "uk", Empty, Empty)
            .Select(c => c.Lemma).Should().Equal("alpha");
    }

    [Fact]
    public void Analyze_ExcludesKnownAndRejectedWords_UnlessConfiguredOtherwise()
    {
        var text = "Apple apple banana banana cherry cherry";
        var analyzer = CreateAnalyzer();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "apple" };
        var rejected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "BANANA" };

        var filtered = analyzer.Analyze(text, Options(), "en", "uk", known, rejected);
        filtered.Select(c => c.Lemma).Should().BeEquivalentTo("cherry");

        var withoutKnownFilter = analyzer.Analyze(text, Options(o => o.IgnoreKnownWords = false), "en", "uk", known, rejected);
        withoutKnownFilter.Select(c => c.Lemma).Should().BeEquivalentTo("apple", "cherry");
    }

    [Fact]
    public void Analyze_StopWords_AreExcludedByDefault_AndIncludedWhenDisabled()
    {
        var text = "the garden and the house";
        var analyzer = CreateAnalyzer();

        analyzer.Analyze(text, Options(), "en", "uk", Empty, Empty)
            .Select(c => c.Lemma).Should().BeEquivalentTo("garden", "house");

        var withStop = analyzer.Analyze(text, Options(o => o.IgnoreStopWords = false), "en", "uk", Empty, Empty);
        withStop.Single(c => c.Lemma == "the").Frequency.Should().Be(2);
        withStop.Single(c => c.Lemma == "and").Frequency.Should().Be(1);
    }

    [Fact]
    public void Analyze_ProperNouns_AreSkippedMidSentence_UnlessDisabled()
    {
        var text = "London is big. I met London and Mary in Paris. london again.";
        var analyzer = CreateAnalyzer();

        var filtered = analyzer.Analyze(text, Options(), "en", "uk", Empty, Empty);
        filtered.Single(c => c.Lemma == "london").Frequency.Should().Be(2);
        filtered.Select(c => c.Lemma).Should().NotContain(new[] { "mary", "paris" });
        filtered.Select(c => c.Lemma).Should().Contain("meet");

        var withProper = analyzer.Analyze(text, Options(o => o.IgnoreProperNouns = false), "en", "uk", Empty, Empty);
        withProper.Single(c => c.Lemma == "london").Frequency.Should().Be(3);
        withProper.Select(c => c.Lemma).Should().Contain(new[] { "mary", "paris" });
    }

    [Fact]
    public void Analyze_LongSentenceContext_IsTruncatedWithEllipsis()
    {
        var longSentence = "The " + string.Join(" ", Enumerable.Repeat("garden", 60)) + " elephant.";
        var result = CreateAnalyzer().Analyze(longSentence, Options(), "en", "uk", Empty, Empty);

        var elephant = result.Single(c => c.Lemma == "elephant");
        elephant.ContextSentence.Length.Should().BeLessOrEqualTo(240);
        elephant.ContextSentence.Should().EndWith("…");
        elephant.ContextSentence.Should().NotContain("\n");
    }

    [Fact]
    public void Analyze_UnknownOrEmptyLanguage_FallsBackToLowercaseLemma()
    {
        var analyzer = CreateAnalyzer();

        var unknown = analyzer.Analyze("Xylophone xylophone", Options(), "xx", "uk", Empty, Empty).Single();
        unknown.Lemma.Should().Be("xylophone");
        unknown.Frequency.Should().Be(2);
        unknown.LanguageRank.Should().Be(0);
        unknown.PartOfSpeech.Should().BeEmpty();
        unknown.Translation.Should().BeEmpty();

        var emptyLang = analyzer.Analyze("Xylophone xylophone", Options(), "", "uk", Empty, Empty).Single();
        emptyLang.Lemma.Should().Be("xylophone");
        emptyLang.PartOfSpeech.Should().BeEmpty();
    }

    [Fact]
    public void Analyze_SplitsSentencesByPunctuationAndNewlines()
    {
        var text = "First sentence has apple.\nSecond line with banana!\nThird question about cherry?";
        var result = CreateAnalyzer().Analyze(text, Options(), "en", "uk", Empty, Empty);

        result.Single(c => c.Lemma == "apple").ContextSentence.Should().Be("First sentence has apple.");
        result.Single(c => c.Lemma == "banana").ContextSentence.Should().Be("Second line with banana!");
        result.Single(c => c.Lemma == "cherry").ContextSentence.Should().Be("Third question about cherry?");
    }

    [Fact]
    public void Analyze_NonLatinLanguage_UsesRespectiveLemmatizer()
    {
        var analyzer = CreateAnalyzer();

        var de = analyzer.Analyze("hunden hunden", Options(o => o.SourceLang = "de"), "de", "uk", Empty, Empty).Single();
        de.Lemma.Should().Be("hund");
        de.Frequency.Should().Be(2);

        var pl = analyzer.Analyze("domami domami", Options(o => o.SourceLang = "pl"), "pl", "uk", Empty, Empty).Single();
        pl.Lemma.Should().Be("dom");
        pl.Frequency.Should().Be(2);
    }

    [Fact]
    public void EnglishTools_Lemmatize_HandlesInflectionsAndIrregulars()
    {
        English.Lemmatize("cats").Should().Be("cat");
        English.Lemmatize("studies").Should().Be("study");
        English.Lemmatize("running").Should().Be("run");
        English.Lemmatize("stopped").Should().Be("stop");
        English.Lemmatize("children").Should().Be("child");
        English.Lemmatize("mice").Should().Be("mouse");
        English.Lemmatize("better").Should().Be("good");
        English.Lemmatize("is").Should().Be("be");
        English.Lemmatize("London's").Should().Be("london");
        English.Lemmatize("watches").Should().Be("watch");
        English.Lemmatize("").Should().BeEmpty();
        English.Lemmatize("a").Should().Be("a");
    }

    [Fact]
    public void EnglishTools_FrequencyRank_StopWords_PartOfSpeech()
    {
        English.GetFrequencyRank("the").Should().BeGreaterThan(0);
        English.GetFrequencyRank("zzzzzz").Should().Be(0);
        English.GetFrequencyRank("  The ").Should().Be(English.GetFrequencyRank("the"));
        English.IsStopWord("the").Should().BeTrue();
        English.IsStopWord("garden").Should().BeFalse();
        English.IsStopWord("").Should().BeFalse();

        English.GuessPartOfSpeech("information").Should().Be("іменник");
        English.GuessPartOfSpeech("useful").Should().Be("прикметник");
        English.GuessPartOfSpeech("quickly").Should().Be("прислівник");
        English.GuessPartOfSpeech("organize").Should().Be("дієслово");
        English.GuessPartOfSpeech("went").Should().Be("дієслово");
        English.GuessPartOfSpeech("garden").Should().BeEmpty();
        English.GuessPartOfSpeech("go").Should().BeEmpty();
        English.LanguageCode.Should().Be("en");
        English.DisplayName.Should().Be("Англійська");
    }

    [Fact]
    public void GermanAndPolishTools_LemmatizeAndGuessPartOfSpeech()
    {
        var de = new GermanTools();
        de.LanguageCode.Should().Be("de");
        de.Lemmatize("Hunden").Should().Be("hund");
        de.Lemmatize("kurz").Should().Be("kurz");
        de.GuessPartOfSpeech("Freiheit").Should().Be("іменник");
        de.GuessPartOfSpeech("wunderbar").Should().Be("прикметник");
        de.GuessPartOfSpeech("schnell").Should().BeEmpty();

        var pl = new PolishTools();
        pl.LanguageCode.Should().Be("pl");
        pl.Lemmatize("domami").Should().Be("dom");
        pl.Lemmatize("kot").Should().Be("kot");
        pl.GuessPartOfSpeech("piękność").Should().Be("іменник");
        pl.GuessPartOfSpeech("nowy").Should().Be("прикметник");
        pl.GuessPartOfSpeech("szybko").Should().BeEmpty();
    }

    [Fact]
    public void LanguageToolsProvider_ReturnsToolsCaseInsensitively()
    {
        _languages.SupportedLanguages.Should().BeEquivalentTo("en", "de", "pl");
        _languages.Get("EN").Should().BeSameAs(English);
        _languages.Get(" de ").Should().BeOfType<GermanTools>();
        _languages.Get("uk").Should().BeNull();
        _languages.Get(null!).Should().BeNull();
        _languages.Get("  ").Should().BeNull();
    }

    [Fact]
    public void Dictionary_LoadsCustomTsv_AndFallsBackToSuffixStripping()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wq-dict-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "de-uk.tsv"),
                "# comment\n\nhaus\tбудинок\t/haus/\n  Hund \t  пес \t/hunt/\nbroken-line\nignore.txt\tnot loaded\n");
            File.WriteAllText(Path.Combine(dir, "README.md"), "not a tsv");
            var dict = new LocalDictionaryProvider(dir);

            dict.AvailablePairs.Should().Contain(new[] { "en-uk", "de-uk" });
            dict.Lookup("Haus", "DE", " uk ").Should().Be("будинок");
            dict.GetTranscription("haus", "de", "uk").Should().Be("/haus/");
            dict.Lookup("hund", "de", "uk").Should().Be("пес");
            dict.Lookup("broken-line", "de", "uk").Should().BeNull();
            dict.Lookup("ignore", "de", "uk").Should().BeNull();
            dict.Lookup("missing", "de", "uk").Should().BeNull();
            dict.Lookup("  ", "de", "uk").Should().BeNull();
            dict.GetTranscription("missing", "de", "uk").Should().BeNull();

            // Вбудований глосарій en→uk + відкидання закінчень.
            dict.Lookup("cat", "en", "uk").Should().NotBeNullOrWhiteSpace();
            dict.Lookup("cats", "en", "uk").Should().Be(dict.Lookup("cat", "en", "uk"));
            dict.Lookup("cat", "en", "de").Should().BeNull();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* тимчасові файли */ }
        }
    }
}
