using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WordQuest.Application.Services;
using WordQuest.Domain.Text;
using WordQuest.UI.Services;

namespace WordQuest.UI.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject, IPageViewModel
{
    private readonly AppSession _session;
    private readonly StatisticsService _stats;
    private readonly SettingsService _settings;
    private readonly INavigator _navigator;
    private readonly StudyViewModel _study;

    public DashboardViewModel(AppSession session, StatisticsService stats, SettingsService settings, INavigator navigator, StudyViewModel study)
    {
        _session = session;
        _stats = stats;
        _settings = settings;
        _navigator = navigator;
        _study = study;
    }

    [ObservableProperty] private string _greeting = "Вітаю!";
    [ObservableProperty] private string _levelText = string.Empty;
    [ObservableProperty] private string _levelIcon = "🌱";
    [ObservableProperty] private string _levelTitle = string.Empty;
    [ObservableProperty] private string _xpText = string.Empty;
    [ObservableProperty] private double _levelProgress;
    [ObservableProperty] private string _xpToNextText = string.Empty;
    [ObservableProperty] private string _crystalsText = "0";
    [ObservableProperty] private string _streakText = "0";
    [ObservableProperty] private string _bestStreakText = "0";
    [ObservableProperty] private string _freezesText = "0";
    [ObservableProperty] private string _accuracyText = "0%";
    [ObservableProperty] private string _averageResponseText = "—";
    [ObservableProperty] private string _totalReviewsText = "0";
    [ObservableProperty] private string _wordsLearnedText = "0";
    [ObservableProperty] private string _achievementsText = "0 / 45";
    [ObservableProperty] private double _achievementsProgress;
    [ObservableProperty] private string _goalText = "0 / 30";
    [ObservableProperty] private double _goalProgress;
    [ObservableProperty] private string _goalHint = string.Empty;
    [ObservableProperty] private bool _goalCompleted;
    [ObservableProperty] private string _totalCardsText = "0";
    [ObservableProperty] private string _newCardsText = "0";
    [ObservableProperty] private string _learningCardsText = "0";
    [ObservableProperty] private string _reviewCardsText = "0";
    [ObservableProperty] private string _masteredCardsText = "0";
    [ObservableProperty] private string _dueNowText = "0";
    [ObservableProperty] private string _todayDoneText = string.Empty;

    public void OnActivated()
    {
        var profile = _session.Current;
        if (profile is null) return;
        var d = _stats.GetDashboard(profile);
        var today = d.Today;

        Greeting = $"Вітаю, {profile.Name}!";
        LevelText = $"Рівень {d.Level}";
        LevelIcon = d.LevelIcon;
        LevelTitle = d.LevelTitle;
        var info = WordQuest.Domain.Gamification.LevelSystem.GetLevelInfo(profile.Xp, _settings.GetLevelOptions(profile.Id));
        XpText = Pl(profile.Xp);
        LevelProgress = info.Progress;
        XpToNextText = info.NextLevelXp is null ? "Максимальний рівень досягнуто" : $"До наступного рівня: {info.XpToNextLevel} XP";
        CrystalsText = d.Crystals.ToString();
        StreakText = Pl(d.CurrentStreak, "день", "дні", "днів");
        BestStreakText = Pl(d.BestStreak, "день", "дні", "днів");
        FreezesText = d.Freezes.ToString();
        AccuracyText = d.Accuracy > 0 ? $"{d.Accuracy * 100:0.#}%" : "—";
        AverageResponseText = d.AvgResponseMs is double ms ? $"{ms / 1000.0:0.0} с" : "—";
        TotalReviewsText = d.TotalReviews.ToString();
        WordsLearnedText = d.WordsLearned.ToString();
        AchievementsText = $"{d.UnlockedAchievements} / {d.TotalAchievements}";
        AchievementsProgress = d.TotalAchievements == 0 ? 0 : d.UnlockedAchievements / (double)d.TotalAchievements;
        GoalText = $"{today.TotalDone} / {today.DailyGoal}";
        GoalProgress = today.GoalProgress;
        GoalCompleted = today.GoalCompleted;
        GoalHint = today.GoalCompleted
            ? "Денну ціль виконано — чудова робота!"
            : $"Залишилось {today.DailyGoal - today.TotalDone} до денної цілі";
        TotalCardsText = d.TotalCards.ToString();
        NewCardsText = d.NewCount.ToString();
        LearningCardsText = d.LearningCount.ToString();
        ReviewCardsText = d.ReviewCount.ToString();
        MasteredCardsText = d.MasteredCount.ToString();
        DueNowText = d.Today.DueReviews + d.Today.DueLearning > 0
            ? Pl(d.Today.DueReviews + d.Today.DueLearning, "картка", "картки", "карток")
            : "Немає";
        TodayDoneText = $"Нових: {today.NewCardsDone} · Повторень: {today.ReviewsDone} · Доступно нових: {today.NewAvailable}";
    }

    private static string Pl(long n, string one = "XP", string few = "XP", string many = "XP") => Pluralizer.Format(n, one, few, many);

    [RelayCommand]
    private void StartStudy()
    {
        _navigator.Navigate("study");
        _study.QuickStart();
    }

    [RelayCommand] private void OpenDecks() => _navigator.Navigate("decks");
    [RelayCommand] private void OpenGames() => _navigator.Navigate("games");
    [RelayCommand] private void OpenImport() => _navigator.Navigate("import");
    [RelayCommand] private void OpenStats() => _navigator.Navigate("stats");
    [RelayCommand] private void OpenAchievements() => _navigator.Navigate("achievements");
}
