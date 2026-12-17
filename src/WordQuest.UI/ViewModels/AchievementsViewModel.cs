using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WordQuest.Application.Services;
using WordQuest.Domain;
using WordQuest.Domain.Gamification;
using WordQuest.UI.Services;

namespace WordQuest.UI.ViewModels;

public sealed partial class AchievementsViewModel : ObservableObject, IPageViewModel
{
    private readonly AppSession _appSession;
    private readonly AchievementService _achievements;
    private List<AchievementStatus> _all = new();

    public AchievementsViewModel(AppSession appSession, AchievementService achievements)
    {
        _appSession = appSession;
        _achievements = achievements;
        Categories.Add("Усі категорії");
        foreach (var cat in new[]
                 {
                     AchievementCategory.Progress, AchievementCategory.Regularity, AchievementCategory.Accuracy,
                     AchievementCategory.Games, AchievementCategory.Reading, AchievementCategory.Hidden,
                 })
            Categories.Add(AchievementCategoryNames.Get(cat));
    }

    public ObservableCollection<AchievementStatus> Items { get; } = new();
    public ObservableCollection<string> Categories { get; } = new();

    [ObservableProperty] private int _categoryIndex;
    [ObservableProperty] private string _unlockedText = "0 / 45";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private string _filterText = string.Empty;
    [ObservableProperty] private string _crystalSummary = string.Empty;

    public void OnActivated()
    {
        _appSession.Reload();
        var profile = _appSession.Current;
        if (profile is null) return;
        _all = _achievements.GetStatuses(profile).ToList();
        var unlocked = _all.Count(a => a.IsUnlocked);
        UnlockedText = $"{unlocked} / {_all.Count}";
        Progress = _all.Count == 0 ? 0 : unlocked / (double)_all.Count;
        ProgressText = $"Відкрито {unlocked} із {_all.Count} досягнень";
        CrystalSummary = $"За досягнення можна отримати ще {_all.Where(a => !a.IsUnlocked).Sum(a => a.CrystalReward)} 💎";
        ApplyFilter();
    }

    partial void OnCategoryIndexChanged(int value) => ApplyFilter();

    private void ApplyFilter()
    {
        Items.Clear();
        IEnumerable<AchievementStatus> source = _all;
        var index = Math.Clamp(CategoryIndex, 0, Categories.Count - 1);
        if (index > 0)
        {
            var category = (AchievementCategory)(index - 1);
            source = source.Where(a => a.Definition.Category == category);
        }
        foreach (var item in source) Items.Add(item);
        FilterText = $"Показано: {Items.Count} із {_all.Count}";
    }
}
