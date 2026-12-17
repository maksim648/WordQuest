using WordQuest.Application.Abstractions;
using WordQuest.Application.Common;
using WordQuest.Application.Services;
using WordQuest.Application.Study;
using WordQuest.Application.Text;
using WordQuest.Domain;
using WordQuest.Domain.Scheduling;
using WordQuest.Infrastructure.Data;
using WordQuest.Infrastructure.Data.Repositories;
using WordQuest.Infrastructure.Import;
using WordQuest.Infrastructure.Services;

namespace WordQuest.Tests.Infrastructure;

public sealed class FakeClock : IClock
{
    public DateTimeOffset Now { get; set; } = new(2026, 3, 10, 10, 0, 0, TimeSpan.Zero);
    public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Utc;

    public void Advance(TimeSpan by) => Now = Now.Add(by);
}

/// <summary>Тестовий вузол: справжня тимчасова БД SQLite + усі репозиторії та сервіси застосунку.</summary>
public sealed class TestHost : IDisposable
{
    public string Root { get; }
    public string DbPath { get; }
    public FakeClock Clock { get; } = new();
    public EventBus Bus { get; } = new();
    public SqliteConnectionFactory Factory { get; }
    public Sm2SchedulingAlgorithm Algorithm { get; }
    public ISchedulingAlgorithm SchedulingAlgorithm => Algorithm;

    public ProfileRepository Profiles { get; }
    public DeckRepository Decks { get; }
    public CardRepository Cards { get; }
    public ReviewLogRepository Logs { get; }
    public DailyStatsRepository DailyStats { get; }
    public GameResultRepository Games { get; }
    public AchievementRepository AchievementRepo { get; }
    public ProfileMetricRepository Metrics { get; }
    public SettingsRepository SettingsRepo { get; }
    public SourceRepository Sources { get; }
    public TagRepository Tags { get; }

    public SettingsService Settings { get; }
    public AchievementService Achievements { get; }
    public ProfileService ProfileService { get; }
    public DeckService DeckService { get; }
    public CardService CardService { get; }
    public GamificationService Gamification { get; }
    public StudySessionService Study { get; }
    public MiniGameService MiniGames { get; }
    public ShopService Shop { get; }
    public StatisticsService Statistics { get; }
    public ImportService Import { get; }
    public ProfileBackupService Backup { get; }
    public DatabaseBackupService DatabaseBackup { get; }
    public TextExtractorRegistry Extractors { get; }
    public ILanguageToolsProvider Languages { get; }
    public LocalDictionaryProvider Dictionary { get; }
    public TextAnalyzer Analyzer { get; }

    public TestHost()
    {
        Root = Path.Combine(Path.GetTempPath(), "wordquest-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        DbPath = Path.Combine(Root, "test.db");

        Factory = new SqliteConnectionFactory(DbPath);
        DatabaseInitializer.Initialize(Factory);

        Profiles = new ProfileRepository(Factory);
        Decks = new DeckRepository(Factory);
        Cards = new CardRepository(Factory);
        Logs = new ReviewLogRepository(Factory);
        DailyStats = new DailyStatsRepository(Factory);
        Games = new GameResultRepository(Factory);
        AchievementRepo = new AchievementRepository(Factory);
        Metrics = new ProfileMetricRepository(Factory);
        SettingsRepo = new SettingsRepository(Factory);
        Sources = new SourceRepository(Factory);
        Tags = new TagRepository(Factory);

        Settings = new SettingsService(SettingsRepo);
        Achievements = new AchievementService(AchievementRepo, Metrics, Profiles, Settings, Bus, Clock);
        ProfileService = new ProfileService(Profiles, Clock, Settings);
        DeckService = new DeckService(Decks, Cards, Achievements, Clock);
        CardService = new CardService(Cards, Achievements, Clock);
        Algorithm = new Sm2SchedulingAlgorithm(() => 0.5);
        Gamification = new GamificationService(Profiles, DailyStats, Games, Achievements, Settings, Bus, Clock);
        Study = new StudySessionService(Cards, Logs, DailyStats, Metrics, AchievementRepo, Profiles, Sources, Settings, Gamification, Algorithm, Clock);
        MiniGames = new MiniGameService(Cards, Games, Settings, Algorithm, Clock);
        Shop = new ShopService(Profiles, Settings, Achievements);
        Statistics = new StatisticsService(Cards, Logs, DailyStats, Metrics, Achievements, Study, Settings, Clock);
        Extractors = new TextExtractorRegistry();
        Languages = new LanguageToolsProvider(new ILanguageTools[]
        {
            new EnglishTools(EnglishTools.LoadStopWords(), EnglishTools.LoadFrequencyRanks()),
            new GermanTools(),
            new PolishTools(),
        });
        Dictionary = new LocalDictionaryProvider(Path.Combine(Root, "dictionaries"));
        Analyzer = new TextAnalyzer(Languages, Dictionary);
        Import = new ImportService(Extractors, Analyzer, Cards, Sources, Settings, DeckService, CardService, Achievements, Profiles, Clock);
        Backup = new ProfileBackupService(Profiles, Decks, Cards, Logs, DailyStats, Games, AchievementRepo, Metrics, SettingsRepo, Sources, Tags, Clock);
        DatabaseBackup = new DatabaseBackupService(Factory);
    }

    public Domain.Entities.Profile NewProfile(string name = "Тест", string avatar = "🦉")
    {
        var p = ProfileService.Create(name, avatar);
        return p;
    }

    public Domain.Entities.Deck NewDeck(Domain.Entities.Profile profile, string name = "Колода")
        => DeckService.Create(profile, name);

    public Domain.Entities.Card AddCard(Domain.Entities.Profile profile, int deckId, string word, string translation, string? transcription = null)
    {
        var card = CardService.AddCard(profile, deckId, new CardInput
        {
            Word = word,
            Translation = translation,
            Transcription = transcription ?? string.Empty,
        });
        return card ?? throw new InvalidOperationException("Картку не додано (дублікат?).");
    }

    public TestHost SaveSettings(int profileId, Action<AppSettings> mutate)
    {
        var s = Settings.Get(profileId).Clone();
        mutate(s);
        Settings.Save(profileId, s);
        return this;
    }

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
        catch { /* тимчасові файли */ }
    }
}
