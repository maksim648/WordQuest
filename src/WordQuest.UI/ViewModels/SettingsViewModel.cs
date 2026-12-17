using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WordQuest.Application.Services;
using WordQuest.Infrastructure.Data;
using WordQuest.Infrastructure.Services;
using WordQuest.UI.Services;
using WordQuest.UI.Theme;

namespace WordQuest.UI.ViewModels;

public sealed record ThemeOption(string Id, string Name);

public sealed partial class SettingsViewModel : ObservableObject, IPageViewModel
{
    private readonly AppSession _appSession;
    private readonly SettingsService _settings;
    private readonly ShopService _shop;
    private readonly ProfileBackupService _profileBackup;
    private readonly DatabaseBackupService _dbBackup;
    private readonly SoundService _sound;

    public SettingsViewModel(
        AppSession appSession,
        SettingsService settings,
        ShopService shop,
        ProfileBackupService profileBackup,
        DatabaseBackupService dbBackup,
        SoundService sound)
    {
        _appSession = appSession;
        _settings = settings;
        _shop = shop;
        _profileBackup = profileBackup;
        _dbBackup = dbBackup;
        _sound = sound;
    }

    public ObservableCollection<ThemeOption> Themes { get; } = new();

    // Навчання
    [ObservableProperty] private int _dailyGoalCards = 30;
    [ObservableProperty] private int _newCardsPerDay = 10;
    [ObservableProperty] private int _reviewsPerDay = 100;
    [ObservableProperty] private double _dayStartHour = 4;

    // Інтерфейс і нагадування
    [ObservableProperty] private ThemeOption? _selectedTheme;
    [ObservableProperty] private bool _soundEnabled = true;
    [ObservableProperty] private bool _hotkeysEnabled = true;
    [ObservableProperty] private bool _reminderEnabled = true;
    [ObservableProperty] private string _reminderTime = "19:00";

    // Гейміфікація
    [ObservableProperty] private bool _gamificationEnabled = true;
    [ObservableProperty] private int _correctAnswerXp = 10;
    [ObservableProperty] private int _newWordBonusXp = 20;
    [ObservableProperty] private int _dailyGoalBonusXp = 50;
    [ObservableProperty] private int _streakStepPercent = 5;
    [ObservableProperty] private int _streakMaxPercent = 50;
    [ObservableProperty] private int _minResponseMsForXp = 300;
    [ObservableProperty] private int _crystalsPerLevel = 25;

    // SRS
    [ObservableProperty] private double _initialEase = 2.5;
    [ObservableProperty] private double _minEase = 1.3;
    [ObservableProperty] private double _maxEase = 3.0;
    [ObservableProperty] private double _easePenaltyAgain = 0.20;
    [ObservableProperty] private double _easePenaltyHard = 0.15;
    [ObservableProperty] private double _easeBonusEasy = 0.15;
    [ObservableProperty] private double _hardMultiplier = 1.2;
    [ObservableProperty] private double _easyMultiplier = 1.3;
    [ObservableProperty] private double _intervalJitter = 0.05;
    [ObservableProperty] private int _maxIntervalDays = 365;
    [ObservableProperty] private string _learningStepsMinutes = "1,10";
    [ObservableProperty] private int _graduatingIntervalDays = 1;
    [ObservableProperty] private int _masteredIntervalDays = 21;
    [ObservableProperty] private int _slowResponseMs = 8000;
    [ObservableProperty] private bool _slowResponseCountsAsHard;
    [ObservableProperty] private double _miniGameWeight = 0.5;

    // Міні-ігри
    [ObservableProperty] private int _lightningDurationSec = 60;
    [ObservableProperty] private int _lightningPenaltySec = 3;
    [ObservableProperty] private int _pairsFastSeconds = 60;

    // Імпорт
    [ObservableProperty] private int _importMinFrequency = 2;
    [ObservableProperty] private int _importMinWordLength = 3;
    [ObservableProperty] private bool _importIgnoreStopWords = true;
    [ObservableProperty] private bool _importIgnoreProperNouns = true;
    [ObservableProperty] private bool _importIgnoreNumbers = true;
    [ObservableProperty] private bool _importIgnoreKnown = true;

    // Резервні копії
    [ObservableProperty] private bool _autoBackupEnabled = true;
    [ObservableProperty] private int _backupKeepCount = 7;

    [ObservableProperty] private string _message = string.Empty;

    public string DataFolderHint => $"Дані застосунку: {AppPaths.DataDirectory}";

    public void OnActivated()
    {
        _appSession.Reload();
        var profile = _appSession.Current;
        if (profile is null) return;
        var s = _settings.Get(profile.Id);
        LoadFrom(s);
        RebuildThemes(profile.Id, s.Theme);
        Message = string.Empty;
    }

    private void RebuildThemes(int profileId, string theme)
    {
        Themes.Clear();
        foreach (var p in ThemeManager.Palettes)
            if (_shop.CanUseTheme(profileId, p.Id))
                Themes.Add(new ThemeOption(p.Id, p.DisplayName));
        SelectedTheme = Themes.FirstOrDefault(t => t.Id == theme) ?? Themes.FirstOrDefault();
    }

    private void LoadFrom(AppSettings s)
    {
        DailyGoalCards = s.DailyGoalCards;
        NewCardsPerDay = s.NewCardsPerDay;
        ReviewsPerDay = s.ReviewsPerDay;
        DayStartHour = s.DayStartHour;

        SoundEnabled = s.SoundEnabled;
        HotkeysEnabled = s.HotkeysEnabled;
        ReminderEnabled = s.ReminderEnabled;
        ReminderTime = s.ReminderTime;

        GamificationEnabled = s.GamificationEnabled;
        CorrectAnswerXp = s.CorrectAnswerXp;
        NewWordBonusXp = s.NewWordBonusXp;
        DailyGoalBonusXp = s.DailyGoalBonusXp;
        StreakStepPercent = s.StreakStepPercent;
        StreakMaxPercent = s.StreakMaxPercent;
        MinResponseMsForXp = s.MinResponseMsForXp;
        CrystalsPerLevel = s.CrystalsPerLevel;

        InitialEase = s.InitialEase;
        MinEase = s.MinEase;
        MaxEase = s.MaxEase;
        EasePenaltyAgain = s.EasePenaltyAgain;
        EasePenaltyHard = s.EasePenaltyHard;
        EaseBonusEasy = s.EaseBonusEasy;
        HardMultiplier = s.HardMultiplier;
        EasyMultiplier = s.EasyMultiplier;
        IntervalJitter = s.IntervalJitter;
        MaxIntervalDays = s.MaxIntervalDays;
        LearningStepsMinutes = s.LearningStepsMinutes;
        GraduatingIntervalDays = s.GraduatingIntervalDays;
        MasteredIntervalDays = s.MasteredIntervalDays;
        SlowResponseMs = s.SlowResponseMs;
        SlowResponseCountsAsHard = s.SlowResponseCountsAsHard;
        MiniGameWeight = s.MiniGameWeight;

        LightningDurationSec = s.LightningDurationSec;
        LightningPenaltySec = s.LightningPenaltySec;
        PairsFastSeconds = s.PairsFastSeconds;

        ImportMinFrequency = s.ImportMinFrequency;
        ImportMinWordLength = s.ImportMinWordLength;
        ImportIgnoreStopWords = s.ImportIgnoreStopWords;
        ImportIgnoreProperNouns = s.ImportIgnoreProperNouns;
        ImportIgnoreNumbers = s.ImportIgnoreNumbers;
        ImportIgnoreKnown = s.ImportIgnoreKnown;

        AutoBackupEnabled = s.AutoBackupEnabled;
        BackupKeepCount = s.BackupKeepCount;
    }

    private AppSettings BuildSettings(int profileId)
    {
        var s = _settings.Get(profileId).Clone();
        s.DailyGoalCards = DailyGoalCards;
        s.NewCardsPerDay = NewCardsPerDay;
        s.ReviewsPerDay = ReviewsPerDay;
        s.DayStartHour = DayStartHour;

        s.Theme = SelectedTheme?.Id ?? s.Theme;
        s.SoundEnabled = SoundEnabled;
        s.HotkeysEnabled = HotkeysEnabled;
        s.ReminderEnabled = ReminderEnabled;
        s.ReminderTime = string.IsNullOrWhiteSpace(ReminderTime) ? "19:00" : ReminderTime.Trim();

        s.GamificationEnabled = GamificationEnabled;
        s.CorrectAnswerXp = CorrectAnswerXp;
        s.NewWordBonusXp = NewWordBonusXp;
        s.DailyGoalBonusXp = DailyGoalBonusXp;
        s.StreakStepPercent = StreakStepPercent;
        s.StreakMaxPercent = StreakMaxPercent;
        s.MinResponseMsForXp = MinResponseMsForXp;
        s.CrystalsPerLevel = CrystalsPerLevel;

        s.InitialEase = InitialEase;
        s.MinEase = MinEase;
        s.MaxEase = MaxEase;
        s.EasePenaltyAgain = EasePenaltyAgain;
        s.EasePenaltyHard = EasePenaltyHard;
        s.EaseBonusEasy = EaseBonusEasy;
        s.HardMultiplier = HardMultiplier;
        s.EasyMultiplier = EasyMultiplier;
        s.IntervalJitter = IntervalJitter;
        s.MaxIntervalDays = MaxIntervalDays;
        s.LearningStepsMinutes = string.IsNullOrWhiteSpace(LearningStepsMinutes) ? "1,10" : LearningStepsMinutes.Trim();
        s.GraduatingIntervalDays = GraduatingIntervalDays;
        s.MasteredIntervalDays = MasteredIntervalDays;
        s.SlowResponseMs = SlowResponseMs;
        s.SlowResponseCountsAsHard = SlowResponseCountsAsHard;
        s.MiniGameWeight = MiniGameWeight;

        s.LightningDurationSec = LightningDurationSec;
        s.LightningPenaltySec = LightningPenaltySec;
        s.PairsFastSeconds = PairsFastSeconds;

        s.ImportMinFrequency = ImportMinFrequency;
        s.ImportMinWordLength = ImportMinWordLength;
        s.ImportIgnoreStopWords = ImportIgnoreStopWords;
        s.ImportIgnoreProperNouns = ImportIgnoreProperNouns;
        s.ImportIgnoreNumbers = ImportIgnoreNumbers;
        s.ImportIgnoreKnown = ImportIgnoreKnown;

        s.AutoBackupEnabled = AutoBackupEnabled;
        s.BackupKeepCount = BackupKeepCount;
        return s;
    }

    [RelayCommand]
    private void Save()
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        try
        {
            _settings.Save(profile.Id, BuildSettings(profile.Id));
            var saved = _settings.Get(profile.Id);
            if (_shop.CanUseTheme(profile.Id, saved.Theme)) ThemeManager.Apply(saved.Theme);
            _sound.Enabled = saved.SoundEnabled;
            LoadFrom(saved);
            RebuildThemes(profile.Id, saved.Theme);
            _appSession.Reload();
            Message = "Налаштування збережено.";
        }
        catch (Exception ex)
        {
            Message = "Не вдалося зберегти: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ResetDefaults()
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        var defaults = new AppSettings();
        var keepTheme = SelectedTheme;
        LoadFrom(defaults);
        SelectedTheme = keepTheme ?? Themes.FirstOrDefault(t => t.Id == defaults.Theme) ?? Themes.FirstOrDefault();
        Message = "Відновлено типові значення. Натисніть «Зберегти», щоб застосувати.";
    }

    [RelayCommand]
    private void ExportProfile()
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        var dialog = new SaveFileDialog
        {
            Title = "Експорт профілю",
            Filter = "Резервна копія WordQuest (*.json)|*.json",
            FileName = $"wordquest-{Sanitize(profile.Name)}-{DateTime.Now:yyyyMMdd}.json",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var res = _profileBackup.ExportToFile(profile.Id, dialog.FileName);
            Message = $"Профіль експортовано: колод — {res.Decks}, карток — {res.Cards}. Файл: {res.Path}";
        }
        catch (Exception ex)
        {
            Message = "Помилка експорту: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ImportProfile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Імпорт профілю",
            Filter = "Резервна копія WordQuest (*.json)|*.json|Усі файли (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var newId = _profileBackup.ImportFromFile(dialog.FileName);
            _appSession.SetProfile(newId);
            OnActivated();
            Message = $"Профіль імпортовано як «{_appSession.Current?.Name}».";
        }
        catch (Exception ex)
        {
            Message = "Помилка імпорту: " + ex.Message;
        }
    }

    [RelayCommand]
    private void CreateSnapshot()
    {
        try
        {
            var path = _dbBackup.CreateSnapshot();
            var removed = _dbBackup.PruneSnapshots(BackupKeepCount);
            Message = $"Створено резервну копію бази даних: {path}" + (removed > 0 ? $" (прибрано старих: {removed})" : string.Empty);
        }
        catch (Exception ex)
        {
            Message = "Не вдалося створити копію БД: " + ex.Message;
        }
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        var result = new string(chars);
        return result.Length == 0 ? "profile" : result;
    }
}
