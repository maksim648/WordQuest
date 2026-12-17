using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WordQuest.Application.Abstractions;
using WordQuest.Application.Events;
using WordQuest.Application.Services;
using WordQuest.Application.Study;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using WordQuest.UI.Services;
using WordQuest.UI.Theme;

namespace WordQuest.UI.ViewModels;

public sealed record NavItem(string Key, string Title, string Icon);

/// <summary>Спливне повідомлення (досягнення, рівень, нагадування).</summary>
public sealed class Toast
{
    public string Icon { get; init; } = "✨";
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public DateTime ExpiresAt { get; init; }
}

public sealed partial class MainViewModel : ObservableObject, INavigator
{
    private static readonly string[] DefaultAvatars = { "🦉", "🐱", "🦊", "🐼", "🦁", "🚀", "🤖", "🐉", "🧙", "🦄" };

    private readonly IServiceProvider _sp;
    private readonly ProfileService _profiles;
    private readonly SettingsService _settings;
    private readonly ShopService _shop;
    private readonly StudySessionService _study;
    private readonly DatabaseBackupService _backups;
    private readonly IEventBus _bus;
    private readonly IClock _clock;
    private readonly AppSession _session;
    private readonly SoundService _sound;
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _backgroundTimer;
    private readonly Dictionary<string, Type> _pageTypes;
    private bool _suppressProfile;

    public MainViewModel(
        IServiceProvider sp,
        ProfileService profiles,
        SettingsService settings,
        ShopService shop,
        StudySessionService study,
        DatabaseBackupService backups,
        IEventBus bus,
        IClock clock,
        AppSession session,
        SoundService sound)
    {
        _sp = sp;
        _profiles = profiles;
        _settings = settings;
        _shop = shop;
        _study = study;
        _backups = backups;
        _bus = bus;
        _clock = clock;
        _session = session;
        _sound = sound;

        NavItems = new ObservableCollection<NavItem>
        {
            new("home", "Головна", "🏠"),
            new("decks", "Колоди", "🗂️"),
            new("study", "Навчання", "🎓"),
            new("games", "Ігри", "🎮"),
            new("import", "Імпорт", "📥"),
            new("achievements", "Досягнення", "🏆"),
            new("stats", "Статистика", "📊"),
            new("shop", "Магазин", "💎"),
            new("settings", "Налаштування", "⚙️"),
        };
        _pageTypes = new Dictionary<string, Type>
        {
            ["home"] = typeof(DashboardViewModel),
            ["decks"] = typeof(DecksViewModel),
            ["study"] = typeof(StudyViewModel),
            ["games"] = typeof(GamesViewModel),
            ["import"] = typeof(ImportViewModel),
            ["achievements"] = typeof(AchievementsViewModel),
            ["stats"] = typeof(StatisticsViewModel),
            ["shop"] = typeof(ShopViewModel),
            ["settings"] = typeof(SettingsViewModel),
        };

        _session.Changed += OnSessionChanged;

        _bus.Subscribe<AchievementUnlockedEvent>(OnAchievementUnlocked);
        _bus.Subscribe<LevelUpEvent>(OnLevelUp);
        _bus.Subscribe<DailyGoalCompletedEvent>(OnDailyGoal);
        _bus.Subscribe<FreezeEarnedEvent>(OnFreezeEarned);
        _bus.Subscribe<StreakFreezeUsedEvent>(OnFreezeUsed);

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _toastTimer.Tick += (_, _) => PruneToasts();
        _toastTimer.Start();

        _backgroundTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _backgroundTimer.Tick += (_, _) => OnBackgroundTick();
        _backgroundTimer.Start();
    }

    public bool HotkeysEnabled => _session.HotkeysEnabled;

    public ObservableCollection<NavItem> NavItems { get; }
    public ObservableCollection<Profile> Profiles { get; } = new();
    public ObservableCollection<Toast> Toasts { get; } = new();

    [ObservableProperty] private Profile? _currentProfile;
    [ObservableProperty] private NavItem? _selectedNav;
    [ObservableProperty] private object? _currentPage;
    [ObservableProperty] private string _newProfileName = string.Empty;
    [ObservableProperty] private string _avatarText = "🦉";
    [ObservableProperty] private string _profileName = "Гравець";
    [ObservableProperty] private string _levelText = "Рівень 1";
    [ObservableProperty] private string _levelTitle = "Новачок";
    [ObservableProperty] private string _xpText = "0 / 100 XP";
    [ObservableProperty] private double _xpProgress;
    [ObservableProperty] private string _crystalsText = "💎 0";
    [ObservableProperty] private string _streakText = "🔥 0";
    [ObservableProperty] private string _freezesText = "🧊 0";
    [ObservableProperty] private string _totalXpText = "0 XP";

    /// <summary>Викликається один раз після побудови DI-контейнера.</summary>
    public void Initialize()
    {
        LoadProfiles(selectId: null);
        if (Profiles.Count == 0)
        {
            var created = _profiles.Create("Гравець", "🦉");
            LoadProfiles(selectId: created.Id);
        }

        SelectedNav = NavItems[0];
        ActivatePage(SelectedNav, force: true);
    }

    private void LoadProfiles(int? selectId)
    {
        _suppressProfile = true;
        try
        {
            Profiles.Clear();
            foreach (var p in _profiles.GetAll()) Profiles.Add(p);
            var target = (selectId is int id ? Profiles.FirstOrDefault(p => p.Id == id) : null) ?? Profiles.FirstOrDefault();
            CurrentProfile = target;
            if (target is not null) SwitchTo(target);
        }
        finally
        {
            _suppressProfile = false;
        }
    }

    private void SwitchTo(Profile profile)
    {
        if (_session.Current is not null && _session.Current.Id != profile.Id)
        {
            _sp.GetRequiredService<StudyViewModel>().ResetForProfileSwitch();
            _sp.GetRequiredService<GamesViewModel>().ResetForProfileSwitch();
        }
        _session.SetProfile(profile.Id);
        ApplyProfileSettings();
        RefreshHeader();
    }

    private void ApplyProfileSettings()
    {
        var p = _session.Current;
        if (p is null) return;
        var s = _session.Settings;
        _sound.Enabled = s.SoundEnabled;
        ThemeManager.Apply(_shop.CanUseTheme(p.Id, s.Theme) ? s.Theme : ThemeManager.DefaultTheme);
    }

    private void RefreshHeader()
    {
        var p = _session.Current;
        if (p is null) return;
        var info = LevelSystem.GetLevelInfo(p.Xp, _settings.GetLevelOptions(p.Id));
        var effective = StreakLogic.GetEffectiveStreak(GamificationService.ToStreak(p), _study.GetTodayOverview(p.Id).StudyDay);

        AvatarText = p.Avatar;
        ProfileName = p.Name;
        LevelText = $"Рівень {info.Level}";
        LevelTitle = info.Title;
        XpText = info.NextLevelXp is null ? "Максимальний рівень" : $"{info.XpInLevel} / {info.LevelSpanXp} XP";
        TotalXpText = $"{p.Xp} XP";
        XpProgress = info.Progress;
        CrystalsText = $"💎 {p.Crystals}";
        StreakText = $"🔥 {effective}";
        FreezesText = $"🧊 {p.Freezes}";
    }

    partial void OnCurrentProfileChanged(Profile? value)
    {
        if (_suppressProfile || value is null) return;
        if (_session.Current?.Id == value.Id) return;
        SwitchTo(value);
        ActivateSelectedPage();
    }

    private void OnSessionChanged()
    {
        var cur = _session.Current;
        if (cur is not null && CurrentProfile?.Id != cur.Id && Profiles.All(p => p.Id != cur.Id))
        {
            LoadProfiles(cur.Id);
            return;
        }
        RefreshHeader();
        _sound.Enabled = _session.Settings.SoundEnabled;
    }

    public void Navigate(string key)
    {
        var nav = NavItems.FirstOrDefault(n => n.Key == key);
        if (nav is null) return;
        if (ReferenceEquals(SelectedNav, nav))
        {
            ActivatePage(nav, force: true);
            return;
        }
        SelectedNav = nav;
    }

    partial void OnSelectedNavChanged(NavItem? value)
    {
        if (value is null) return;
        ActivatePage(value, force: false);
    }

    private void ActivatePage(NavItem nav, bool force)
    {
        if (!_pageTypes.TryGetValue(nav.Key, out var type)) return;
        var page = _sp.GetRequiredService(type);
        if (page is IPageViewModel vm) vm.OnActivated();
        CurrentPage = page;
    }

    private void ActivateSelectedPage()
    {
        if (SelectedNav is not null) ActivatePage(SelectedNav, force: true);
    }

    [RelayCommand]
    private void CreateProfile()
    {
        var name = (NewProfileName ?? string.Empty).Trim();
        if (name.Length == 0) name = "Гравець";
        var existing = Profiles.Count;
        var created = _profiles.Create(name, DefaultAvatars[existing % DefaultAvatars.Length]);
        NewProfileName = string.Empty;
        LoadProfiles(selectId: created.Id);
        ShowToast("👤", "Профіль створено", $"Вітаємо, {created.Name}!");
    }

    [RelayCommand]
    private void DeleteProfile()
    {
        var current = _session.Current;
        if (current is null) return;
        if (Profiles.Count <= 1)
        {
            ShowToast("⚠️", "Неможливо видалити", "Має залишитися принаймні один профіль.");
            return;
        }
        var answer = MessageBox.Show(
            $"Видалити профіль «{current.Name}» разом з усіма колодами, картками та статистикою?",
            "WordQuest", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        _profiles.Delete(current.Id);
        LoadProfiles(selectId: null);
        ShowToast("🗑️", "Профіль видалено", current.Name);
    }

    public void ShowToast(string icon, string title, string message)
    {
        if (!System.Windows.Application.Current.Dispatcher.CheckAccess())
        {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => ShowToast(icon, title, message));
            return;
        }
        Toasts.Add(new Toast { Icon = icon, Title = title, Message = message, ExpiresAt = DateTime.Now.AddSeconds(6) });
        while (Toasts.Count > 5) Toasts.RemoveAt(0);
    }

    private void PruneToasts()
    {
        var now = DateTime.Now;
        for (var i = Toasts.Count - 1; i >= 0; i--)
            if (Toasts[i].ExpiresAt <= now) Toasts.RemoveAt(i);
    }

    private void OnAchievementUnlocked(AchievementUnlockedEvent e)
    {
        if (e.ProfileId != _session.Current?.Id) return;
        var crystals = e.Achievement.CrystalReward > 0 ? $" · +{e.Achievement.CrystalReward} 💎" : string.Empty;
        ShowToast(string.IsNullOrEmpty(e.Achievement.Icon) ? "🏅" : e.Achievement.Icon,
            $"Досягнення: {e.Achievement.Name}", e.Achievement.Description + crystals);
        _sound.Achievement();
    }

    private void OnLevelUp(LevelUpEvent e)
    {
        if (e.ProfileId != _session.Current?.Id) return;
        ShowToast(string.IsNullOrEmpty(e.Icon) ? "⭐" : e.Icon, $"Новий рівень — {e.NewLevel}!",
            $"{e.Title}" + (e.CrystalsAwarded > 0 ? $" · +{e.CrystalsAwarded} 💎" : string.Empty));
        _sound.LevelUp();
    }

    private void OnDailyGoal(DailyGoalCompletedEvent e)
    {
        if (e.ProfileId != _session.Current?.Id) return;
        var bonus = e.XpBonus > 0 ? $" · +{e.XpBonus} XP" : string.Empty;
        ShowToast("🎯", "Денну ціль виконано!", $"Серія: {e.Streak} дн.{bonus}");
        _sound.Finish();
    }

    private void OnFreezeEarned(FreezeEarnedEvent e)
    {
        if (e.ProfileId != _session.Current?.Id) return;
        ShowToast("🧊", "Отримано заморозку серії!", $"Усього заморозок: {e.Freezes}");
    }

    private void OnFreezeUsed(StreakFreezeUsedEvent e)
    {
        if (e.ProfileId != _session.Current?.Id) return;
        ShowToast("🧊", "Заморозку використано", $"Пропущений день збережено. Залишилось: {e.FreezesLeft}");
    }

    /// <summary>Нагадування про навчання та щоденна автоматична резервна копія БД.</summary>
    private void OnBackgroundTick()
    {
        var p = _session.Current;
        if (p is null) return;
        try
        {
            var settings = _settings.Get(p.Id);
            var now = _clock.Now;
            var local = now.ToLocalTime();
            var today = local.ToString("yyyy-MM-dd");

            if (settings.ReminderEnabled && settings.LastReminderDay != today && TimeSpan.TryParse(settings.ReminderTime, out var reminderAt))
            {
                if (local.TimeOfDay >= reminderAt)
                {
                    var overview = _study.GetTodayOverview(p.Id);
                    if (!overview.GoalCompleted)
                    {
                        ShowToast("⏰", "Час повторити слова!", $"Сьогодні ще {overview.TotalDone} / {overview.DailyGoal} — продовжуйте серію.");
                        _sound.Reminder();
                    }
                    var updated = settings.Clone();
                    updated.LastReminderDay = today;
                    _settings.Save(p.Id, updated);
                }
            }

            if (settings.AutoBackupEnabled && settings.LastAutoBackupDay != today)
            {
                var path = _backups.CreateSnapshot();
                _backups.PruneSnapshots(settings.BackupKeepCount);
                var updated = settings.Clone();
                updated.LastAutoBackupDay = today;
                _settings.Save(p.Id, updated);
                _ = path;
            }
        }
        catch
        {
            // Фонові задачі не повинні аварійно завершувати застосунок.
        }
    }
}
