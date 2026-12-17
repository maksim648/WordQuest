using FluentAssertions;
using WordQuest.Application.Services;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.Tests.Infrastructure;

namespace WordQuest.Tests.Infrastructure;

public class ProfileBackupServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wq-backup-" + Guid.NewGuid().ToString("N"));
    private readonly TestHost _host = new();

    public ProfileBackupServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { /* тимчасові файли */ }
    }

    private static readonly DateOnly Day = new(2026, 3, 10);

    private sealed class Seed
    {
        public required Profile Profile { get; init; }
        public required int ParentDeckId { get; init; }
        public int ChildDeckId { get; init; }
        public int CatId { get; init; }
        public int DogId { get; init; }
        public int SourceId { get; init; }
    }

    private Seed SeedRichProfile()
    {
        var host = _host;
        var p = host.NewProfile("Мій профіль", "🦊");
        p.Xp = 12_345;
        p.Level = 7;
        p.Crystals = 321;
        p.CurrentStreak = 6;
        p.BestStreak = 11;
        p.Freezes = 2;
        p.LastGoalDay = Day;
        p.LastGoalBonusDay = Day;
        host.Profiles.Update(p);

        var sourceId = host.Sources.Create(new Source
        {
            ProfileId = p.Id,
            Title = "Книга казок",
            Type = SourceType.Book,
            Path = "/books/tales.fb2",
            ImportedAt = host.Clock.Now.AddDays(-2),
        });

        var parent = host.NewDeck(p, "Батьківська");
        var child = host.NewDeck(p, "Дочірня");
        child.ParentId = parent.Id;
        child.Description = "Опис дочірньої";
        child.SourceLang = "de";
        child.TargetLang = "en";
        child.IsArchived = true;
        host.Decks.Update(child);

        var cat = host.CardService.AddCard(p, parent.Id, new CardInput
        {
            Word = "cat",
            Translation = "кіт",
            Transcription = "/kæt/",
            PartOfSpeech = "іменник",
            Example = "The cat sleeps.",
            Note = "Нотатка",
            ImagePath = "img/cat.png",
            AudioPath = "audio/cat.mp3",
            SourceId = sourceId,
        })!;
        var dog = host.CardService.AddCard(p, child.Id, new CardInput { Word = "dog", Translation = "пес" })!;

        var catSchedule = host.Cards.Get(cat.Id)!.Schedule;
        catSchedule.Ease = 2.1;
        catSchedule.IntervalDays = 12;
        catSchedule.Repetitions = 4;
        catSchedule.Lapses = 1;
        catSchedule.DueAt = host.Clock.Now.AddDays(12);
        catSchedule.State = ScheduleState.Review;
        catSchedule.LearningStep = 2;
        catSchedule.LastReviewedAt = host.Clock.Now.AddHours(-3);
        catSchedule.FirstLearnedAt = host.Clock.Now.AddDays(-9);
        host.Cards.SaveSchedule(catSchedule);

        var t1 = host.Tags.GetOrCreate(p.Id, "тварини");
        var t2 = host.Tags.GetOrCreate(p.Id, "їжа");
        host.Tags.SetCardTags(cat.Id, new[] { t1, t2 });

        host.Logs.Add(new ReviewLog
        {
            CardId = cat.Id, ProfileId = p.Id, ReviewedAt = host.Clock.Now.AddHours(-3), Grade = Grade.Good,
            ResponseMs = 1500, Mode = ReviewMode.Typing, IntervalBefore = 6, IntervalAfter = 12, XpAwarded = 10,
        });
        host.Logs.Add(new ReviewLog
        {
            CardId = dog.Id, ProfileId = p.Id, ReviewedAt = host.Clock.Now.AddDays(-1), Grade = Grade.Again,
            ResponseMs = 5000, Mode = ReviewMode.Choice, IntervalBefore = 3, IntervalAfter = 1, XpAwarded = 0,
        });

        host.DailyStats.Save(new DailyStats { ProfileId = p.Id, Date = Day, NewCards = 2, Reviews = 9, CorrectCount = 7, TimeSpentSec = 240, XpEarned = 120 });
        host.DailyStats.Save(new DailyStats { ProfileId = p.Id, Date = Day.AddDays(-1), NewCards = 0, Reviews = 4, CorrectCount = 3, TimeSpentSec = 100, XpEarned = 40 });

        host.Games.Add(new GameResult { ProfileId = p.Id, Mode = GameMode.Pairs, Difficulty = 5, Score = 12, DurationSec = 40, PlayedAt = host.Clock.Now.AddHours(-1) });
        host.Games.Add(new GameResult { ProfileId = p.Id, Mode = GameMode.Lightning, Difficulty = 1, Score = 7, DurationSec = 60, PlayedAt = host.Clock.Now.AddHours(-2) });

        host.Achievements.Increment(p, AchievementMetrics.CardsCreated, 2);
        host.Achievements.SetMetric(p.Id, "custom.metric", 77);
        host.SaveSettings(p.Id, s => { s.Theme = "dark"; s.DailyGoalCards = 42; s.DayStartHour = 5.5; s.SoundEnabled = false; });
        host.Settings.SetRaw(p.Id, "raw.extra", "raw value");

        return new Seed { Profile = p, ParentDeckId = parent.Id, ChildDeckId = child.Id, CatId = cat.Id, DogId = dog.Id, SourceId = sourceId };
    }

    [Fact]
    public void ExportToJson_ProducesJsonWithFormatAndProfileData()
    {
        var seed = SeedRichProfile();

        var json = _host.Backup.ExportToJson(seed.Profile.Id);

        json.Should().Contain("\"wordquest-profile\"").And.Contain("Мій профіль").And.Contain("cat").And.Contain("dog");
        var act = () => _host.Backup.ExportToJson(987654);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ImportFromJson_RoundTripsProfileDecksCardsSchedulesTagsAndSources()
    {
        var seed = SeedRichProfile();
        var json = _host.Backup.ExportToJson(seed.Profile.Id);

        var newId = _host.Backup.ImportFromJson(json, "  Відновлений  ");

        newId.Should().NotBe(seed.Profile.Id);
        var np = _host.ProfileService.Get(newId)!;
        np.Name.Should().Be("Відновлений");
        np.Avatar.Should().Be("🦊");
        np.Xp.Should().Be(12_345);
        np.Level.Should().Be(7);
        np.Crystals.Should().Be(seed.Profile.Crystals).And.BeGreaterThan(321);
        np.CurrentStreak.Should().Be(6);
        np.BestStreak.Should().Be(11);
        np.Freezes.Should().Be(2);
        np.LastGoalDay.Should().Be(Day);
        np.LastGoalBonusDay.Should().Be(Day);
        np.CreatedAt.Should().Be(seed.Profile.CreatedAt);

        // Колоди та відновлення батьківських зв'язків.
        var decks = _host.Decks.GetAllByProfile(newId);
        decks.Should().HaveCount(2);
        var parent = decks.Single(d => d.Name == "Батьківська");
        var child = decks.Single(d => d.Name == "Дочірня");
        parent.Id.Should().NotBe(seed.ParentDeckId);
        child.Id.Should().NotBe(seed.ChildDeckId);
        parent.ParentId.Should().BeNull();
        child.ParentId.Should().Be(parent.Id);
        child.Description.Should().Be("Опис дочірньої");
        child.SourceLang.Should().Be("de");
        child.TargetLang.Should().Be("en");
        child.IsArchived.Should().BeTrue();
        parent.IsArchived.Should().BeFalse();
        parent.CreatedAt.Should().Be(seed.Profile.CreatedAt);

        // Джерела.
        var sources = _host.Sources.GetByProfile(newId);
        var src = sources.Should().ContainSingle().Subject;
        src.Id.Should().NotBe(seed.SourceId);
        src.Title.Should().Be("Книга казок");
        src.Type.Should().Be(SourceType.Book);
        src.Path.Should().Be("/books/tales.fb2");
        src.ImportedAt.Should().Be(_host.Clock.Now.AddDays(-2));

        // Картки.
        var cat = _host.Cards.GetByDeck(parent.Id).Should().ContainSingle().Subject;
        cat.Card.Id.Should().NotBe(seed.CatId);
        cat.Card.Word.Should().Be("cat");
        cat.Card.Translation.Should().Be("кіт");
        cat.Card.Transcription.Should().Be("/kæt/");
        cat.Card.PartOfSpeech.Should().Be("іменник");
        cat.Card.Example.Should().Be("The cat sleeps.");
        cat.Card.Note.Should().Be("Нотатка");
        cat.Card.ImagePath.Should().Be("img/cat.png");
        cat.Card.AudioPath.Should().Be("audio/cat.mp3");
        cat.Card.SourceId.Should().Be(src.Id);

        cat.Schedule.CardId.Should().Be(cat.Card.Id);
        cat.Schedule.Ease.Should().Be(2.1);
        cat.Schedule.IntervalDays.Should().Be(12);
        cat.Schedule.Repetitions.Should().Be(4);
        cat.Schedule.Lapses.Should().Be(1);
        cat.Schedule.DueAt.Should().Be(_host.Clock.Now.AddDays(12));
        cat.Schedule.State.Should().Be(ScheduleState.Review);
        cat.Schedule.LearningStep.Should().Be(2);
        cat.Schedule.LastReviewedAt.Should().Be(_host.Clock.Now.AddHours(-3));
        cat.Schedule.FirstLearnedAt.Should().Be(_host.Clock.Now.AddDays(-9));

        _host.Tags.GetTagsForCard(cat.Card.Id).Select(t => t.Name).Should().BeEquivalentTo("тварини", "їжа");
        _host.Tags.GetByProfile(newId).Should().HaveCount(2).And.OnlyContain(t => t.ProfileId == newId);

        var dog = _host.Cards.GetByDeck(child.Id).Should().ContainSingle().Subject;
        dog.Card.Word.Should().Be("dog");
        dog.Card.SourceId.Should().BeNull();
        dog.Schedule.State.Should().Be(ScheduleState.New);
        dog.Schedule.Ease.Should().Be(2.5);
        _host.Tags.GetTagsForCard(dog.Card.Id).Should().BeEmpty();

        // Стара колода не змінилася.
        _host.Cards.GetByDeck(seed.ParentDeckId).Should().ContainSingle().Which.Card.Id.Should().Be(seed.CatId);
    }

    [Fact]
    public void ImportFromJson_RoundTripsLogsStatsGamesMetricsSettingsAndAchievements()
    {
        var seed = SeedRichProfile();
        var json = _host.Backup.ExportToJson(seed.Profile.Id);

        var newId = _host.Backup.ImportFromJson(json);

        var np = _host.ProfileService.Get(newId)!;
        np.Name.Should().Be("Мій профіль (копія)");

        var newCat = _host.Cards.GetByDeck(_host.Decks.GetAllByProfile(newId).Single(d => d.Name == "Батьківська").Id).Single().Card;

        var logs = _host.Logs.GetByProfile(newId, 1000);
        logs.Should().HaveCount(2).And.OnlyContain(l => l.ProfileId == newId);
        var catLog = logs.Single(l => l.CardId == newCat.Id);
        catLog.Grade.Should().Be(Grade.Good);
        catLog.ResponseMs.Should().Be(1500);
        catLog.Mode.Should().Be(ReviewMode.Typing);
        catLog.IntervalBefore.Should().Be(6);
        catLog.IntervalAfter.Should().Be(12);
        catLog.XpAwarded.Should().Be(10);
        catLog.ReviewedAt.Should().Be(_host.Clock.Now.AddHours(-3));

        var stats = _host.DailyStats.GetRange(newId, Day.AddDays(-5), Day.AddDays(5));
        stats.Should().HaveCount(2);
        stats.Single(s => s.Date == Day).Should().BeEquivalentTo(new DailyStats
        {
            ProfileId = newId, Date = Day, NewCards = 2, Reviews = 9, CorrectCount = 7, TimeSpentSec = 240, XpEarned = 120,
        });
        stats.Single(s => s.Date == Day.AddDays(-1)).Reviews.Should().Be(4);

        var games = _host.Games.GetByProfile(newId, null, 100);
        games.Should().HaveCount(2);
        var pairs = games.Single(g => g.Mode == GameMode.Pairs);
        pairs.ProfileId.Should().Be(newId);
        pairs.Difficulty.Should().Be(5);
        pairs.Score.Should().Be(12);
        pairs.DurationSec.Should().Be(40);
        pairs.PlayedAt.Should().Be(_host.Clock.Now.AddHours(-1));
        games.Single(g => g.Mode == GameMode.Lightning).Score.Should().Be(7);

        var metrics = _host.Achievements.GetMetrics(newId);
        metrics["custom.metric"].Should().Be(77);
        metrics[AchievementMetrics.CardsCreated].Should().Be(4);
        metrics.Should().NotContainKey("missing");
        _host.Achievements.GetMetric(newId, "custom.metric").Should().Be(77);
        _host.Achievements.CountUnlocked(newId).Should().Be(_host.Achievements.CountUnlocked(seed.Profile.Id));

        var settings = _host.Settings.Get(newId);
        settings.Theme.Should().Be("dark");
        settings.DailyGoalCards.Should().Be(42);
        settings.DayStartHour.Should().Be(5.5);
        settings.SoundEnabled.Should().BeFalse();
        settings.GamificationEnabled.Should().BeTrue();
        _host.Settings.GetRaw(newId, "raw.extra").Should().Be("raw value");

        var oldUnlocked = _host.AchievementRepo.GetUnlocked(seed.Profile.Id).ToDictionary(u => u.AchievementId, u => u.UnlockedAt);
        var newUnlocked = _host.AchievementRepo.GetUnlocked(newId).ToDictionary(u => u.AchievementId, u => u.UnlockedAt);
        newUnlocked.Keys.Should().BeEquivalentTo(oldUnlocked.Keys);
        newUnlocked.Should().ContainKey(_host.Achievements.GetAchievementId("first_card")!.Value);
        var firstCardId = _host.Achievements.GetAchievementId("first_card")!.Value;
        newUnlocked[firstCardId].Should().Be(oldUnlocked[firstCardId]);
    }

    [Fact]
    public void ImportFromJson_IsIndependentOfOriginalProfile()
    {
        var seed = SeedRichProfile();
        var json = _host.Backup.ExportToJson(seed.Profile.Id);
        var newId = _host.Backup.ImportFromJson(json);

        _host.ProfileService.Delete(seed.Profile.Id);
        _host.ProfileService.Get(seed.Profile.Id).Should().BeNull();

        var np = _host.ProfileService.Get(newId)!;
        np.Name.Should().Be("Мій профіль (копія)");
        _host.Decks.GetAllByProfile(newId).Should().HaveCount(2);
        _host.Logs.GetByProfile(newId, 100).Should().HaveCount(2);
        _host.DailyStats.GetRange(newId, Day.AddDays(-5), Day.AddDays(5)).Should().HaveCount(2);
        _host.Games.GetByProfile(newId, null, 100).Should().HaveCount(2);
        _host.Sources.GetByProfile(newId).Should().ContainSingle();
        _host.Settings.Get(newId).Theme.Should().Be("dark");
    }

    [Fact]
    public void ExportToFile_AndImportFromFile_RoundTrip()
    {
        var seed = SeedRichProfile();
        var path = Path.Combine(_dir, "nested", "backup.json");

        var result = _host.Backup.ExportToFile(seed.Profile.Id, path);

        result.Path.Should().Be(path);
        result.Decks.Should().Be(2);
        result.Cards.Should().Be(2);
        File.Exists(path).Should().BeTrue();
        File.ReadAllText(path).Should().Contain("Мій профіль");

        var newId = _host.Backup.ImportFromFile(path, "З файлу");
        _host.ProfileService.Get(newId)!.Name.Should().Be("З файлу");
        _host.Decks.GetAllByProfile(newId).Should().HaveCount(2);
        _host.Cards.GetByDeck(_host.Decks.GetAllByProfile(newId).Single(d => d.Name == "Дочірня").Id).Should().ContainSingle();
        _host.Settings.Get(newId).Theme.Should().Be("dark");

        var act = () => _host.Backup.ImportFromFile(Path.Combine(_dir, "missing.json"));
        act.Should().Throw<FileNotFoundException>();
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{ broken")]
    [InlineData("[]")]
    public void ImportFromJson_MalformedJson_ThrowsInvalidOperation(string json)
    {
        var act = () => _host.Backup.ImportFromJson(json);
        act.Should().Throw<InvalidOperationException>().WithMessage("*пошкоджено*");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{\"format\":\"other-format\",\"profile\":{}}")]
    [InlineData("{\"format\":\"wordquest-profile\"}")]
    [InlineData("{\"format\":\"wordquest-profile\",\"profile\":null}")]
    public void ImportFromJson_ForeignOrIncompleteFormat_ThrowsInvalidOperation(string json)
    {
        var act = () => _host.Backup.ImportFromJson(json);
        act.Should().Throw<InvalidOperationException>().WithMessage("*резервною копією*");
    }

    [Fact]
    public void ImportFromJson_EmptyBackup_CreatesProfileWithDefaultsAndNoChildren()
    {
        const string json = """
            {"format":"wordquest-profile","version":1,"exportedAt":"2026-03-10T10:00:00+00:00",
             "profile":{"name":"Порожній","avatar":"🐙","xp":0,"level":1,"crystals":0},
             "decks":[],"cards":[],"reviewLogs":[],"dailyStats":[],"games":[],"unlockedAchievements":[],
             "metrics":{},"settings":{},"sources":[]}
            """;

        var newId = _host.Backup.ImportFromJson(json, "");

        var np = _host.ProfileService.Get(newId)!;
        np.Name.Should().Be("Порожній (копія)");
        np.Avatar.Should().Be("🐙");
        np.CreatedAt.Should().Be(_host.Clock.Now);
        _host.Decks.GetAllByProfile(newId).Should().BeEmpty();
        _host.Sources.GetByProfile(newId).Should().BeEmpty();
        _host.Achievements.GetMetrics(newId).Should().BeEmpty();
        _host.Achievements.CountUnlocked(newId).Should().Be(0);
    }
}
