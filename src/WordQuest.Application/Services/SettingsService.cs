using System.Text.Json;
using WordQuest.Application.Abstractions;
using WordQuest.Domain.Gamification;
using WordQuest.Domain.Scheduling;

namespace WordQuest.Application.Services;

/// <summary>Налаштування застосунку для профілю (зберігаються як JSON у таблиці Setting).</summary>
public sealed class AppSettings
{
    // Навчання
    public int DailyGoalCards { get; set; } = 30;
    public int NewCardsPerDay { get; set; } = 10;
    public int ReviewsPerDay { get; set; } = 100;
    public double DayStartHour { get; set; } = 4;

    // Інтерфейс
    public string Theme { get; set; } = "light";
    public bool SoundEnabled { get; set; } = true;
    public bool HotkeysEnabled { get; set; } = true;
    public double UiScale { get; set; } = 1.0;

    // Нагадування
    public bool ReminderEnabled { get; set; } = true;
    public string ReminderTime { get; set; } = "19:00";
    public string? LastReminderDay { get; set; }

    // Гейміфікація
    public bool GamificationEnabled { get; set; } = true;
    public double XpBase { get; set; } = 100;
    public double XpExponent { get; set; } = 1.5;
    public int MaxLevel { get; set; } = 50;
    public int CrystalsPerLevel { get; set; } = 25;
    public int CorrectAnswerXp { get; set; } = 10;
    public int NewWordBonusXp { get; set; } = 20;
    public int DailyGoalBonusXp { get; set; } = 50;
    public int StreakStepPercent { get; set; } = 5;
    public int StreakMaxPercent { get; set; } = 50;
    public int MinResponseMsForXp { get; set; } = 300;

    // SRS (розділ 7)
    public double InitialEase { get; set; } = 2.5;
    public double MinEase { get; set; } = 1.3;
    public double MaxEase { get; set; } = 3.0;
    public double EasePenaltyAgain { get; set; } = 0.20;
    public double EasePenaltyHard { get; set; } = 0.15;
    public double EaseBonusEasy { get; set; } = 0.15;
    public double HardMultiplier { get; set; } = 1.2;
    public double EasyMultiplier { get; set; } = 1.3;
    public double IntervalJitter { get; set; } = 0.05;
    public int MaxIntervalDays { get; set; } = 365;
    public string LearningStepsMinutes { get; set; } = "1,10";
    public int GraduatingIntervalDays { get; set; } = 1;
    public int MasteredIntervalDays { get; set; } = 21;
    public int SlowResponseMs { get; set; } = 8000;
    public bool SlowResponseCountsAsHard { get; set; }
    public double MiniGameWeight { get; set; } = 0.5;

    // Міні-ігри
    public int LightningDurationSec { get; set; } = 60;
    public int LightningPenaltySec { get; set; } = 3;
    public int PairsFastSeconds { get; set; } = 60;

    // Імпорт
    public int ImportMinFrequency { get; set; } = 2;
    public int ImportMinWordLength { get; set; } = 3;
    public bool ImportIgnoreStopWords { get; set; } = true;
    public bool ImportIgnoreProperNouns { get; set; } = true;
    public bool ImportIgnoreNumbers { get; set; } = true;
    public bool ImportIgnoreKnown { get; set; } = true;

    // Резервні копії
    public bool AutoBackupEnabled { get; set; } = true;
    public string BackupFolder { get; set; } = string.Empty;
    public int BackupKeepCount { get; set; } = 7;
    public string? LastAutoBackupDay { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}

public sealed class SettingsService
{
    public const string AppSettingsKey = "app.settings";
    public const string OwnedItemsKey = "shop.owned";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private readonly ISettingsRepository _repo;
    private readonly Dictionary<int, AppSettings> _cache = new();
    private readonly object _gate = new();

    public SettingsService(ISettingsRepository repo) => _repo = repo;

    public AppSettings Get(int profileId)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(profileId, out var cached)) return cached;
            var raw = _repo.Get(profileId, AppSettingsKey);
            AppSettings settings;
            if (string.IsNullOrWhiteSpace(raw))
            {
                settings = new AppSettings();
            }
            else
            {
                try { settings = JsonSerializer.Deserialize<AppSettings>(raw, JsonOptions) ?? new AppSettings(); }
                catch (JsonException) { settings = new AppSettings(); }
                settings = Normalize(settings);
            }
            _cache[profileId] = settings;
            return settings;
        }
    }

    public void Save(int profileId, AppSettings settings)
    {
        var normalized = Normalize(settings.Clone());
        _repo.Set(profileId, AppSettingsKey, JsonSerializer.Serialize(normalized, JsonOptions));
        lock (_gate) { _cache[profileId] = normalized; }
    }

    public void Invalidate(int profileId)
    {
        lock (_gate) { _cache.Remove(profileId); }
    }

    public string? GetRaw(int profileId, string key) => _repo.Get(profileId, key);
    public void SetRaw(int profileId, string key, string value) => _repo.Set(profileId, key, value);

    public IReadOnlySet<string> GetOwnedItems(int profileId)
    {
        var raw = _repo.Get(profileId, OwnedItemsKey) ?? string.Empty;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            set.Add(part);
        return set;
    }

    public void SetOwnedItems(int profileId, IEnumerable<string> items)
        => _repo.Set(profileId, OwnedItemsKey, string.Join(",", items.Distinct(StringComparer.OrdinalIgnoreCase)));

    public TimeSpan DayStart(int profileId) => TimeSpan.FromHours(Math.Clamp(Get(profileId).DayStartHour, 0, 23.99));

    public SchedulingOptions GetSchedulingOptions(int profileId)
    {
        var s = Get(profileId);
        return new SchedulingOptions
        {
            InitialEase = s.InitialEase,
            MinEase = s.MinEase,
            MaxEase = s.MaxEase,
            EasePenaltyAgain = s.EasePenaltyAgain,
            EasePenaltyHard = s.EasePenaltyHard,
            EaseBonusEasy = s.EaseBonusEasy,
            HardMultiplier = s.HardMultiplier,
            EasyMultiplier = s.EasyMultiplier,
            IntervalJitter = s.IntervalJitter,
            MaxIntervalDays = s.MaxIntervalDays,
            LearningStepsMinutes = ParseSteps(s.LearningStepsMinutes),
            GraduatingIntervalDays = s.GraduatingIntervalDays,
            MasteredIntervalDays = s.MasteredIntervalDays,
            SlowResponseMs = s.SlowResponseMs,
            SlowResponseCountsAsHard = s.SlowResponseCountsAsHard,
            MiniGameWeight = s.MiniGameWeight,
        };
    }

    public XpOptions GetXpOptions(int profileId)
    {
        var s = Get(profileId);
        return new XpOptions
        {
            GamificationEnabled = s.GamificationEnabled,
            CorrectAnswerXp = s.CorrectAnswerXp,
            NewWordBonusXp = s.NewWordBonusXp,
            DailyGoalBonusXp = s.DailyGoalBonusXp,
            StreakMultiplierStepPercent = s.StreakStepPercent,
            StreakMultiplierMaxPercent = s.StreakMaxPercent,
            MinResponseMsForXp = s.MinResponseMsForXp,
        };
    }

    public LevelSystemOptions GetLevelOptions(int profileId)
    {
        var s = Get(profileId);
        return new LevelSystemOptions
        {
            BaseXp = s.XpBase,
            Exponent = s.XpExponent,
            MaxLevel = s.MaxLevel,
            CrystalsPerLevel = s.CrystalsPerLevel,
        };
    }

    public static int[] ParseSteps(string? raw)
    {
        var list = new List<int>();
        foreach (var part in (raw ?? string.Empty).Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var v) && v > 0) list.Add(v);
        }
        if (list.Count == 0) list.AddRange(new[] { 1, 10 });
        return list.ToArray();
    }

    private static AppSettings Normalize(AppSettings s)
    {
        s.DailyGoalCards = Math.Clamp(s.DailyGoalCards, 1, 2000);
        s.NewCardsPerDay = Math.Clamp(s.NewCardsPerDay, 0, 500);
        s.ReviewsPerDay = Math.Clamp(s.ReviewsPerDay, 0, 2000);
        s.DayStartHour = Math.Clamp(s.DayStartHour, 0, 23.99);
        if (string.IsNullOrWhiteSpace(s.Theme)) s.Theme = "light";
        s.UiScale = Math.Clamp(s.UiScale, 0.8, 1.5);
        if (string.IsNullOrWhiteSpace(s.ReminderTime)) s.ReminderTime = "19:00";
        s.XpBase = Math.Max(1, s.XpBase);
        s.XpExponent = Math.Clamp(s.XpExponent, 1.0, 3.0);
        s.MaxLevel = Math.Clamp(s.MaxLevel, 2, 200);
        s.CrystalsPerLevel = Math.Max(0, s.CrystalsPerLevel);
        s.StreakStepPercent = Math.Clamp(s.StreakStepPercent, 0, 100);
        s.StreakMaxPercent = Math.Clamp(s.StreakMaxPercent, 0, 500);
        s.MinEase = Math.Max(1.01, s.MinEase);
        s.MaxEase = Math.Max(s.MinEase, s.MaxEase);
        s.InitialEase = Math.Clamp(s.InitialEase, s.MinEase, s.MaxEase);
        s.IntervalJitter = Math.Clamp(s.IntervalJitter, 0, 0.5);
        s.MaxIntervalDays = Math.Clamp(s.MaxIntervalDays, 1, 3650);
        s.GraduatingIntervalDays = Math.Clamp(s.GraduatingIntervalDays, 1, 365);
        s.MasteredIntervalDays = Math.Clamp(s.MasteredIntervalDays, 1, 3650);
        s.SlowResponseMs = Math.Clamp(s.SlowResponseMs, 500, 600000);
        s.MiniGameWeight = Math.Clamp(s.MiniGameWeight, 0, 1);
        s.LightningDurationSec = Math.Clamp(s.LightningDurationSec, 15, 300);
        s.LightningPenaltySec = Math.Clamp(s.LightningPenaltySec, 0, 30);
        s.PairsFastSeconds = Math.Clamp(s.PairsFastSeconds, 10, 600);
        s.ImportMinFrequency = Math.Clamp(s.ImportMinFrequency, 1, 100);
        s.ImportMinWordLength = Math.Clamp(s.ImportMinWordLength, 2, 20);
        s.BackupKeepCount = Math.Clamp(s.BackupKeepCount, 1, 60);
        s.UiScale = Math.Round(s.UiScale, 2);
        return s;
    }
}
