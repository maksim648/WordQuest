using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WordQuest.Application.Services;
using WordQuest.Domain;
using WordQuest.Domain.Text;
using WordQuest.UI.Services;
using WordQuest.UI.Theme;

namespace WordQuest.UI.ViewModels;

public sealed class HeatCell
{
    public string ToolTip { get; init; } = string.Empty;
    public Brush Brush { get; init; } = Brushes.Transparent;
    public DateOnly Date { get; init; }
    public int Reviews { get; init; }
}

public sealed class ForecastItem
{
    public string DayLabel { get; init; } = string.Empty;
    public string CountText { get; init; } = string.Empty;
    public double BarWidth { get; init; }
    public bool IsToday { get; init; }
    public int DueCount { get; init; }
}

public sealed class ActivityBar
{
    public string Label { get; init; } = string.Empty;
    public double Height { get; init; }
    public double BarWidth { get; init; }
    public string ToolTip { get; init; } = string.Empty;
    public string CountLabel { get; init; } = string.Empty;
    public int Reviews { get; init; }
    public int Xp { get; init; }
}

public sealed partial class StatisticsViewModel : ObservableObject, IPageViewModel
{
    private readonly AppSession _appSession;
    private readonly StatisticsService _stats;
    private readonly SettingsService _settings;

    public StatisticsViewModel(AppSession appSession, StatisticsService stats, SettingsService settings)
    {
        _appSession = appSession;
        _stats = stats;
        _settings = settings;
    }

    public ObservableCollection<HeatCell> Heatmap { get; } = new();
    public ObservableCollection<ForecastItem> Forecast { get; } = new();
    public ObservableCollection<ActivityBar> ActivityBars { get; } = new();
    public IReadOnlyList<string> Periods { get; } = new[] { "Тиждень", "Місяць", "Рік" };

    [ObservableProperty] private int _periodIndex;
    [ObservableProperty] private string _accuracyText = "—";
    [ObservableProperty] private string _avgResponseText = "—";
    [ObservableProperty] private string _totalReviewsText = "0";
    [ObservableProperty] private string _wordsLearnedText = "0";
    [ObservableProperty] private string _totalXpText = "0";
    [ObservableProperty] private string _levelText = "Рівень 1";
    [ObservableProperty] private string _streakText = "0 дн.";
    [ObservableProperty] private string _bestStreakText = "0 дн.";
    [ObservableProperty] private string _achievementsText = "0 / 45";
    [ObservableProperty] private string _cardsBreakdownText = string.Empty;
    [ObservableProperty] private string _heatmapSummary = string.Empty;
    [ObservableProperty] private string _forecastSummary = string.Empty;
    [ObservableProperty] private string _activitySummary = string.Empty;
    [ObservableProperty] private string _activityTotalText = string.Empty;

    public void OnActivated()
    {
        _appSession.Reload();
        var profile = _appSession.Current;
        if (profile is null) return;

        var endDay = _stats.Today(profile.Id);
        var d = _stats.GetDashboard(profile);
        AccuracyText = d.Accuracy > 0 ? $"{d.Accuracy * 100:0.#}%" : "—";
        AvgResponseText = d.AvgResponseMs is double ms ? $"{ms / 1000.0:0.0} с" : "—";
        TotalReviewsText = d.TotalReviews.ToString();
        WordsLearnedText = d.WordsLearned.ToString();
        TotalXpText = d.TotalXp.ToString();
        LevelText = $"Рівень {d.Level} · {d.LevelTitle}";
        StreakText = Pluralizer.Days(d.CurrentStreak);
        BestStreakText = Pluralizer.Days(d.BestStreak);
        AchievementsText = $"{d.UnlockedAchievements} / {d.TotalAchievements}";
        CardsBreakdownText = $"Усього карток: {d.TotalCards} · нові: {d.NewCount} · у навчанні: {d.LearningCount} · повторення: {d.ReviewCount} · засвоєні: {d.MasteredCount}";

        RefreshHeatmap(profile.Id, endDay);
        RefreshForecast(profile.Id, endDay);
        RefreshActivity(profile.Id, endDay);
    }

    private void RefreshHeatmap(int profileId, DateOnly endDay)
    {
        Heatmap.Clear();
        var days = _stats.GetHeatmap(profileId, endDay, 371);
        var totalReviews = 0;
        var activeDays = 0;
        foreach (var day in days)
        {
            totalReviews += day.Reviews;
            if (day.Reviews > 0) activeDays++;
            var color = (Color)ColorConverter.ConvertFromString(ThemeManager.HeatHex(day.Level))!;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Heatmap.Add(new HeatCell
            {
                Date = day.Date,
                Reviews = day.Reviews,
                Brush = brush,
                ToolTip = $"{day.Date:dd.MM.yyyy}: {Pluralizer.Reviews(day.Reviews)}, {day.Xp} XP",
            });
        }
        HeatmapSummary = $"Останні 12 місяців: {Pluralizer.Reviews(totalReviews)} за {activeDays} активних днів";
    }

    private void RefreshForecast(int profileId, DateOnly endDay)
    {
        Forecast.Clear();
        var days = _stats.GetForecast(profileId, 14);
        var maxDue = Math.Max(1, days.Count == 0 ? 0 : days.Max(d => d.DueCount));
        var total = 0;
        var peakDay = endDay;
        var peak = 0;
        for (var i = 0; i < days.Count; i++)
        {
            var d = days[i];
            total += d.DueCount;
            if (d.DueCount > peak) { peak = d.DueCount; peakDay = d.Date; }
            var label = i == 0 ? "Сьогодні" : i == 1 ? "Завтра" : d.Date.ToString("dd.MM");
            Forecast.Add(new ForecastItem
            {
                DayLabel = label,
                DueCount = d.DueCount,
                CountText = d.DueCount.ToString(),
                BarWidth = d.DueCount == 0 ? 0 : Math.Max(4, 180.0 * d.DueCount / maxDue),
                IsToday = d.IsToday,
            });
        }
        ForecastSummary = peak > 0
            ? $"Прогноз на 14 днів: {Pluralizer.Reviews(total)} · пік {peakDay:dd.MM} — {Pluralizer.Reviews(peak)}"
            : "Прогноз на 14 днів: запланованих повторень немає";
    }

    private void RefreshActivity(int profileId, DateOnly endDay)
    {
        ActivityBars.Clear();
        var period = (ActivityPeriod)Math.Clamp(PeriodIndex, 0, 2);
        var points = _stats.GetActivity(profileId, period, endDay);
        var maxReviews = Math.Max(1, points.Count == 0 ? 0 : points.Max(p => p.Reviews));
        var barWidth = period switch { ActivityPeriod.Week => 46, ActivityPeriod.Month => 14, _ => 34 };
        foreach (var p in points)
        {
            var label = p.Reviews > 0 ? p.Reviews.ToString() : string.Empty;
            ActivityBars.Add(new ActivityBar
            {
                Label = p.Label,
                Reviews = p.Reviews,
                Xp = p.Xp,
                Height = p.Reviews == 0 ? 2 : Math.Max(4, 110.0 * p.Reviews / maxReviews),
                BarWidth = barWidth,
                CountLabel = label,
                ToolTip = $"{p.Label}: {Pluralizer.Reviews(p.Reviews)}, {p.Xp} XP, нових слів: {p.NewCards}, правильних: {p.Correct}",
            });
        }
        var totalReviews = points.Sum(p => p.Reviews);
        var totalXp = points.Sum(p => p.Xp);
        var active = points.Count(p => p.Reviews > 0);
        ActivitySummary = period switch
        {
            ActivityPeriod.Week => "Активність за 7 днів",
            ActivityPeriod.Month => "Активність за 30 днів",
            _ => "Активність за 12 місяців",
        };
        ActivityTotalText = $"Разом: {Pluralizer.Reviews(totalReviews)} · {totalXp} XP · активних періодів: {active} із {points.Count}";
    }

    partial void OnPeriodIndexChanged(int value)
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        RefreshActivity(profile.Id, _stats.Today(profile.Id));
    }
}
