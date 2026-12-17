using Microsoft.Extensions.DependencyInjection;
using WordQuest.Application.Abstractions;
using WordQuest.Application.Common;
using WordQuest.Application.Services;
using WordQuest.Application.Study;
using WordQuest.Application.Text;
using WordQuest.Domain.Scheduling;
using WordQuest.Infrastructure.Data;
using WordQuest.Infrastructure.Data.Repositories;
using WordQuest.Infrastructure.Import;
using WordQuest.Infrastructure.Services;
using WordQuest.Infrastructure.Speech;

namespace WordQuest.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>Реєструє всю інфраструктуру, репозиторії та сервіси застосунку. Ініціалізує БД і каталог досягнень.</summary>
    public static IServiceCollection AddWordQuestInfrastructure(this IServiceCollection services, string? databasePath = null)
    {
        AppPaths.EnsureDirectories();
        var factory = new SqliteConnectionFactory(databasePath ?? AppPaths.DatabasePath);
        DatabaseInitializer.Initialize(factory);

        services.AddSingleton<IDbConnectionFactory>(factory);
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IEventBus, EventBus>();
        services.AddSingleton<ISchedulingAlgorithm, Sm2SchedulingAlgorithm>();

        // Репозиторії
        services.AddSingleton<IProfileRepository, ProfileRepository>();
        services.AddSingleton<IDeckRepository, DeckRepository>();
        services.AddSingleton<ICardRepository, CardRepository>();
        services.AddSingleton<IReviewLogRepository, ReviewLogRepository>();
        services.AddSingleton<IDailyStatsRepository, DailyStatsRepository>();
        services.AddSingleton<IGameResultRepository, GameResultRepository>();
        services.AddSingleton<IAchievementRepository, AchievementRepository>();
        services.AddSingleton<IProfileMetricRepository, ProfileMetricRepository>();
        services.AddSingleton<ISettingsRepository, SettingsRepository>();
        services.AddSingleton<ISourceRepository, SourceRepository>();
        services.AddSingleton<ITagRepository, TagRepository>();

        // Імпорт і мова
        services.AddSingleton<ITextExtractorRegistry, TextExtractorRegistry>();
        services.AddSingleton<ILanguageTools>(_ => new EnglishTools(EnglishTools.LoadStopWords(), EnglishTools.LoadFrequencyRanks()));
        services.AddSingleton<ILanguageTools, GermanTools>();
        services.AddSingleton<ILanguageTools, PolishTools>();
        services.AddSingleton<ILanguageToolsProvider, LanguageToolsProvider>();
        services.AddSingleton<IDictionaryProvider>(_ => new LocalDictionaryProvider());
        services.AddSingleton<ITextAnalyzer, TextAnalyzer>();

        // Сервіси застосунку
        services.AddSingleton<SettingsService>();
        services.AddSingleton<AchievementService>();
        services.AddSingleton<ProfileService>();
        services.AddSingleton<DeckService>();
        services.AddSingleton<CardService>();
        services.AddSingleton<GamificationService>();
        services.AddSingleton<StudySessionService>();
        services.AddSingleton<MiniGameService>();
        services.AddSingleton<ShopService>();
        services.AddSingleton<StatisticsService>();
        services.AddSingleton<ImportService>();
        services.AddSingleton<ProfileBackupService>();
        services.AddSingleton<DatabaseBackupService>();
        services.AddSingleton<TtsService>();

        return services;
    }
}
