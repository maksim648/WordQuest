using System.Text;
using FluentAssertions;
using WordQuest.Application.Services;
using WordQuest.Application.Text;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.Tests.Infrastructure;

namespace WordQuest.Tests.Infrastructure;

public class ImportServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wq-import-" + Guid.NewGuid().ToString("N"));

    public ImportServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* тимчасові файли */ }
    }

    private static void AllowAll(TestHost host, int profileId)
    {
        host.SaveSettings(profileId, s =>
        {
            s.ImportMinFrequency = 1;
            s.ImportMinWordLength = 3;
            s.ImportIgnoreStopWords = true;
            s.ImportIgnoreProperNouns = true;
            s.ImportIgnoreNumbers = true;
            s.ImportIgnoreKnown = true;
        });
    }

    private static ImportCandidate Cand(string word, string translation = "переклад", int frequency = 1, string context = "context") => new()
    {
        Lemma = word,
        DisplayWord = word,
        Translation = translation,
        Transcription = $"/{word}/",
        PartOfSpeech = "іменник",
        ContextSentence = context,
        Frequency = frequency,
        LanguageRank = 7,
    };

    [Fact]
    public void SupportedExtensions_DelegatesToExtractorRegistry()
    {
        using var host = new TestHost();
        host.Import.SupportedExtensions.Should().Equal(".txt", ".epub", ".fb2", ".pdf", ".docx");
    }

    [Fact]
    public void CreateOptions_UsesProfileImportSettings()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s =>
        {
            s.ImportMinFrequency = 4;
            s.ImportMinWordLength = 5;
            s.ImportIgnoreStopWords = false;
            s.ImportIgnoreProperNouns = false;
            s.ImportIgnoreNumbers = false;
            s.ImportIgnoreKnown = false;
        });

        var o = host.Import.CreateOptions(p.Id, "de");

        o.SourceLang.Should().Be("de");
        o.MinFrequency.Should().Be(4);
        o.MinWordLength.Should().Be(5);
        o.IgnoreStopWords.Should().BeFalse();
        o.IgnoreProperNouns.Should().BeFalse();
        o.IgnoreNumbers.Should().BeFalse();
        o.IgnoreKnownWords.Should().BeFalse();
    }

    [Fact]
    public void AnalyzeText_ExtractsCandidates_WithSourceMetadata()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        AllowAll(host, p.Id);

        var analysis = host.Import.AnalyzeText(p, "Cats sleep. The cat sleeps again.", "Мій текст", "en", "uk", host.Import.CreateOptions(p.Id, "en"));

        analysis.Source.Title.Should().Be("Мій текст");
        analysis.Source.Type.Should().Be(SourceType.Text);
        analysis.Source.Path.Should().BeNull();
        analysis.Candidates.Select(c => c.Lemma).Should().Contain(new[] { "cat", "sleep" });
        analysis.Candidates.Single(c => c.Lemma == "cat").Frequency.Should().Be(2);
        analysis.Candidates.Single(c => c.Lemma == "cat").Translation.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void AnalyzeFile_ReadsTxtAndAppliesProfileKnownWords()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        AllowAll(host, p.Id);
        var deck = host.NewDeck(p, "Базова");
        host.AddCard(p, deck.Id, "Cat", "кіт");

        var path = Path.Combine(_dir, "story.txt");
        File.WriteAllText(path, "The cat sleeps. A cat runs. Dogs bark.", Encoding.UTF8);

        var analysis = host.Import.AnalyzeFile(p, path, "en", "uk", host.Import.CreateOptions(p.Id, "en"));

        analysis.Source.Title.Should().Be("story");
        analysis.Source.Type.Should().Be(SourceType.Text);
        analysis.Source.Path.Should().Be(path);
        // «cat» уже є в картках профілю (known words) — виключається, включно з формами.
        analysis.Candidates.Select(c => c.Lemma).Should().NotContain("cat");
        analysis.Candidates.Select(c => c.Lemma).Should().Contain(new[] { "sleep", "run", "dog", "bark" });
    }

    [Fact]
    public void Analyze_ExcludesMarkedKnownAndRejectedWords_FromSettings()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        AllowAll(host, p.Id);
        host.Settings.SetRaw(p.Id, ImportService.KnownKeyPrefix + "en", "dog\ngarden");
        host.Settings.SetRaw(p.Id, ImportService.RejectedKeyPrefix + "en", "sleep");

        var analysis = host.Import.AnalyzeText(p, "Dogs sleep in the garden. Cats sleep.", "t", "en", "uk", host.Import.CreateOptions(p.Id, "en"));

        analysis.Candidates.Select(c => c.Lemma).Should().BeEquivalentTo("cat");
        host.Import.GetWordList(p.Id, ImportService.KnownKeyPrefix + "en").Should().Equal("dog", "garden");
        host.Import.GetWordSet(p.Id, ImportService.RejectedKeyPrefix + "en").Should().Contain("sleep");
        host.Import.GetWordList(p.Id, "missing.key").Should().BeEmpty();
    }

    [Fact]
    public void Analyze_NullProfileOrSource_Throws()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var options = host.Import.CreateOptions(p.Id, "en");
        var source = host.Extractors.FromPlainText("abc", "t");

        var act1 = () => host.Import.Analyze(null!, source, "en", "uk", options);
        act1.Should().Throw<ArgumentNullException>();
        var act2 = () => host.Import.Analyze(p, null!, "en", "uk", options);
        act2.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Commit_CreatesDeckSourceAndCards_AndTracksMetrics()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var source = host.Extractors.FromPlainText("Cats sleep. The cat sleeps again. Dogs bark at cats.", "Мій текст");

        var selected = new[] { Cand("cat", "кіт", 3), Cand("sleep", "спати", 2), Cand("bark", "гавкати", 1) };
        var result = host.Import.Commit(p, null, null, "en", "uk", source, selected);

        result.Added.Should().Be(3);
        result.DuplicatesSkipped.Should().Be(0);
        result.NewlyUnlocked.Select(a => a.Code).Should().Contain("first_card");
        result.DeckId.Should().BeGreaterThan(0);

        var deck = host.DeckService.GetDeck(result.DeckId)!;
        deck.ProfileId.Should().Be(p.Id);
        deck.Name.Should().Be("Мій текст");
        deck.Description.Should().Be("Імпорт: Мій текст");
        deck.SourceLang.Should().Be("en");
        deck.TargetLang.Should().Be("uk");

        var sources = host.Sources.GetByProfile(p.Id);
        sources.Should().ContainSingle();
        sources[0].Title.Should().Be("Мій текст");
        sources[0].Type.Should().Be(SourceType.Text);

        var cards = host.Cards.GetByDeck(result.DeckId);
        cards.Should().HaveCount(3);
        var cat = cards.Single(c => c.Card.Word == "cat");
        cat.Card.Translation.Should().Be("кіт");
        cat.Card.Transcription.Should().Be("/cat/");
        cat.Card.PartOfSpeech.Should().Be("іменник");
        cat.Card.Example.Should().Be("context");
        cat.Card.Note.Should().Contain("Частота в тексті: 3").And.Contain("ранг у мові: 7");
        cat.Card.SourceId.Should().Be(sources[0].Id);
        cards.Single(c => c.Card.Word == "bark").Card.Note.Should().Contain("Частота в тексті: 1");

        host.Achievements.GetMetric(p.Id, AchievementMetrics.CardsCreated).Should().Be(3);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.BooksImported).Should().Be(0);
        host.ProfileService.Get(p.Id)!.Crystals.Should().Be(p.Crystals).And.BeGreaterThan(0);
        host.Achievements.GetUnlockedMap(p.Id).Should().ContainKey("first_card");
    }

    [Fact]
    public void Commit_WithName_UsesProvidedDeckName_AndSkipsBlankCandidates()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var source = new ExtractedText("fb2 title", "text", SourceType.Text, null);

        var selected = new[] { Cand("cat"), Cand("   "), Cand("dog") };
        var result = host.Import.Commit(p, null, "  Власна назва  ", "en", "uk", source, selected);

        result.Added.Should().Be(2);
        host.DeckService.GetDeck(result.DeckId)!.Name.Should().Be("Власна назва");
        host.Cards.GetByDeck(result.DeckId).Select(c => c.Card.Word).Should().BeEquivalentTo("cat", "dog");
    }

    [Fact]
    public void Commit_BlankSourceTitle_FallsBackToDefaultDeckAndSourceNames()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var source = new ExtractedText("   ", "text", SourceType.Text, null);

        var result = host.Import.Commit(p, null, "", "en", "uk", source, new[] { Cand("cat") });

        host.DeckService.GetDeck(result.DeckId)!.Name.Should().Be("Імпорт");
        host.Sources.GetByProfile(p.Id)[0].Title.Should().Be("Без назви");
    }

    [Fact]
    public void Commit_LongTitle_IsTruncatedForDeckName()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var longTitle = new string('A', 80);
        var source = new ExtractedText(longTitle, "text", SourceType.Text, null);

        var result = host.Import.Commit(p, null, null, "en", "uk", source, new[] { Cand("cat") });

        host.DeckService.GetDeck(result.DeckId)!.Name.Should().Be(new string('A', 60));
        host.Sources.GetByProfile(p.Id)[0].Title.Should().Be(longTitle);
    }

    [Fact]
    public void Commit_IntoExistingDeck_AddsCards_AndCountsDuplicates()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p, "Існуюча");
        var source = new ExtractedText("Book", "text", SourceType.Text, null);
        var cards = new[] { Cand("cat", "кіт"), Cand("dog", "пес") };

        var first = host.Import.Commit(p, deck.Id, null, "en", "uk", source, cards);
        first.DeckId.Should().Be(deck.Id);
        first.Added.Should().Be(2);
        first.DuplicatesSkipped.Should().Be(0);
        host.Achievements.GetMetric(p.Id, AchievementMetrics.DecksCreated).Should().Be(1);

        var second = host.Import.Commit(p, deck.Id, "Ігнорується", "en", "uk", source, new[] { Cand("cat"), Cand("bird") });
        second.DeckId.Should().Be(deck.Id);
        second.Added.Should().Be(1);
        second.DuplicatesSkipped.Should().Be(1);
        host.Cards.GetByDeck(deck.Id).Select(c => c.Card.Word).Should().BeEquivalentTo("cat", "dog", "bird");

        // Невідомий deckId (> 0, але відсутній) → створюється нова колода.
        var third = host.Import.Commit(p, 99999, "Нова", "en", "uk", source, new[] { Cand("fish") });
        third.DeckId.Should().NotBe(deck.Id).And.BeGreaterThan(0);
        host.DeckService.GetDeck(third.DeckId)!.Name.Should().Be("Нова");
    }

    [Fact]
    public void Commit_BookSource_TracksBooksImportedAndSourceMetadata()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var bookPath = Path.Combine(_dir, "book.fb2");
        File.WriteAllText(bookPath, """
            <?xml version="1.0" encoding="utf-8"?>
            <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0">
              <description><title-info><book-title>Казка</book-title></title-info></description>
              <body><p>Dogs bark. Dogs run. Cats sleep.</p></body>
            </FictionBook>
            """, Encoding.UTF8);
        AllowAll(host, p.Id);

        var analysis = host.Import.AnalyzeFile(p, bookPath, "en", "uk", host.Import.CreateOptions(p.Id, "en"));
        analysis.Source.Type.Should().Be(SourceType.Book);
        analysis.Source.Title.Should().Be("Казка");

        var result = host.Import.Commit(p, null, null, "en", "uk", analysis.Source, analysis.Candidates);

        result.Added.Should().BeGreaterThan(0);
        host.DeckService.GetDeck(result.DeckId)!.Name.Should().Be("Казка");
        host.Achievements.GetMetric(p.Id, AchievementMetrics.BooksImported).Should().Be(1);
        host.Sources.GetByProfile(p.Id)[0].Type.Should().Be(SourceType.Book);
        host.Sources.GetByProfile(p.Id)[0].Path.Should().Be(bookPath);
        host.Sources.GetByProfile(p.Id)[0].ImportedAt.Should().Be(host.Clock.Now);
        host.Cards.GetByDeck(result.DeckId).Should().OnlyContain(c => c.Card.SourceId == host.Sources.GetByProfile(p.Id)[0].Id);
    }

    [Fact]
    public void Commit_AppendsKnownAndRejectedWords_DeduplicatedAndTrimmed()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var source = new ExtractedText("Text", "text", SourceType.Text, null);

        host.Import.Commit(p, null, null, "en", "uk", source, new[] { Cand("cat") },
            knownMarked: new[] { "dog", "  ", "cat", "dog" },
            rejectedMarked: new[] { "sleep" });

        host.Import.GetWordList(p.Id, ImportService.KnownKeyPrefix + "en").Should().BeEquivalentTo("cat", "dog");
        host.Import.GetWordList(p.Id, ImportService.RejectedKeyPrefix + "en").Should().Equal("sleep");

        host.Import.Commit(p, null, null, "en", "uk", source, new[] { Cand("bird") },
            knownMarked: new[] { "DOG", "fish" },
            rejectedMarked: new[] { "sleep", "jump" });

        var known = host.Import.GetWordList(p.Id, ImportService.KnownKeyPrefix + "en");
        known.Should().HaveCount(3).And.BeEquivalentTo("cat", "dog", "fish");
        host.Import.GetWordList(p.Id, ImportService.RejectedKeyPrefix + "en").Should().BeEquivalentTo("sleep", "jump");

        // Мова зберігається в окремому ключі.
        host.Import.Commit(p, null, null, "de", "uk", source, new[] { Cand("Hund") }, knownMarked: new[] { "hund" });
        host.Import.GetWordList(p.Id, ImportService.KnownKeyPrefix + "de").Should().Equal("hund");
        host.Import.GetWordList(p.Id, ImportService.KnownKeyPrefix + "en").Should().HaveCount(3);
    }

    [Fact]
    public void Commit_NullArguments_Throw()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var source = host.Extractors.FromPlainText("abc", "t");
        var selected = Array.Empty<ImportCandidate>();

        var act1 = () => host.Import.Commit(null!, null, null, "en", "uk", source, selected);
        var act2 = () => host.Import.Commit(p, null, null, "en", "uk", null!, selected);
        var act3 = () => host.Import.Commit(p, null, null, "en", "uk", source, null!);

        act1.Should().Throw<ArgumentNullException>();
        act2.Should().Throw<ArgumentNullException>();
        act3.Should().Throw<ArgumentNullException>();
    }
}
