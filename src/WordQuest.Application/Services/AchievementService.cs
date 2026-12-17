using WordQuest.Application.Abstractions;
using WordQuest.Application.Events;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;

namespace WordQuest.Application.Services;

public sealed record AchievementStatus(
    AchievementDefinition Definition,
    bool IsUnlocked,
    DateTimeOffset? UnlockedAt,
    long Current,
    double Progress,
    string ProgressText)
{
    public string DisplayName => IsUnlocked || !Definition.IsHidden ? Definition.Name : "Таємне досягнення";
    public string DisplayDescription => IsUnlocked || !Definition.IsHidden ? Definition.Description : "Приховане досягнення. Відкриється після виконання умови.";
    public string DisplayIcon => IsUnlocked ? Definition.Icon : Definition.IsHidden ? "❓" : Definition.Icon;
    public string CategoryName => AchievementCategoryNames.Get(Definition.Category);
    public int CrystalReward => Definition.CrystalReward;
}

/// <summary>Облік метрик, перевірка та видача досягнень (5.3, 5.4).</summary>
public sealed class AchievementService
{
    private readonly IAchievementRepository _repo;
    private readonly IProfileMetricRepository _metrics;
    private readonly IProfileRepository _profiles;
    private readonly SettingsService _settings;
    private readonly IEventBus _bus;
    private readonly IClock _clock;
    private readonly object _gate = new();
    private Dictionary<string, int>? _idsByCode;

    public AchievementService(
        IAchievementRepository repo,
        IProfileMetricRepository metrics,
        IProfileRepository profiles,
        SettingsService settings,
        IEventBus bus,
        IClock clock)
    {
        _repo = repo;
        _metrics = metrics;
        _profiles = profiles;
        _settings = settings;
        _bus = bus;
        _clock = clock;
    }

    public IReadOnlyDictionary<string, long> GetMetrics(int profileId) => _metrics.GetAll(profileId);

    public long GetMetric(int profileId, string key)
        => _metrics.GetAll(profileId).TryGetValue(key, out var value) ? value : 0;

    public void AddMetric(int profileId, string key, long delta = 1)
    {
        if (delta == 0) return;
        var all = _metrics.GetAll(profileId);
        _metrics.Set(profileId, key, all.GetValueOrDefault(key) + delta);
    }

    public void SetMetric(int profileId, string key, long value) => _metrics.Set(profileId, key, value);

    public void MaxMetric(int profileId, string key, long value)
    {
        var all = _metrics.GetAll(profileId);
        if (value > all.GetValueOrDefault(key)) _metrics.Set(profileId, key, value);
    }

    /// <summary>Ідентифікатор досягнення в БД за кодом (каталог синхронізується під час ініціалізації БД).</summary>
    public int? GetAchievementId(string code)
    {
        EnsureIds();
        return _idsByCode!.TryGetValue(code, out var id) ? id : null;
    }

    /// <summary>Перевіряє всі досягнення; нові — фіксує, нараховує кристали й повідомляє подією. Зберігає профіль.</summary>
    public IReadOnlyList<AchievementDefinition> Evaluate(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        EnsureIds();
        var metrics = _metrics.GetAll(profile.Id);

        // Рівень завжди актуальний у метриках (використовується досягненнями рівнів).
        var level = LevelSystem.LevelFromXp(profile.Xp, _settings.GetLevelOptions(profile.Id));
        if (metrics.GetValueOrDefault(AchievementMetrics.Level) != level)
        {
            metrics[AchievementMetrics.Level] = level;
            _metrics.Set(profile.Id, AchievementMetrics.Level, level);
        }

        var catalogById = _repo.GetAll().ToDictionary(a => a.Id);
        var unlockedCodes = new HashSet<string>(
            _repo.GetUnlocked(profile.Id)
                .Select(u => catalogById.TryGetValue(u.AchievementId, out var a) ? a.Code : null)
                .Where(c => c is not null)!,
            StringComparer.Ordinal);

        var newly = AchievementEvaluator.FindNewlyUnlocked(AchievementCatalog.Defaults, metrics, unlockedCodes);
        if (newly.Count == 0) return Array.Empty<AchievementDefinition>();

        var now = _clock.Now;
        foreach (var def in newly)
        {
            if (!_idsByCode!.TryGetValue(def.Code, out var achievementId)) continue;
            _repo.Unlock(profile.Id, achievementId, now);
            profile.Crystals += def.CrystalReward;
        }

        _profiles.Update(profile);
        foreach (var def in newly) _bus.Publish(new AchievementUnlockedEvent(profile.Id, def));
        return newly;
    }

    /// <summary>Зручний хелпер: збільшити метрику, перевірити досягнення, зберегти профіль.</summary>
    public IReadOnlyList<AchievementDefinition> Increment(Profile profile, string key, long delta = 1)
    {
        AddMetric(profile.Id, key, delta);
        var unlocked = Evaluate(profile);
        if (unlocked.Count == 0) _profiles.Update(profile);
        return unlocked;
    }

    public IReadOnlyList<AchievementDefinition> Maximize(Profile profile, string key, long value)
    {
        MaxMetric(profile.Id, key, value);
        var unlocked = Evaluate(profile);
        if (unlocked.Count == 0) _profiles.Update(profile);
        return unlocked;
    }

    public IReadOnlyList<AchievementStatus> GetStatuses(Profile profile)
    {
        var metrics = GetMetrics(profile.Id);
        var unlocked = GetUnlockedMap(profile.Id);
        var list = new List<AchievementStatus>(AchievementCatalog.Defaults.Count);
        foreach (var def in AchievementCatalog.Defaults)
        {
            var isUnlocked = unlocked.TryGetValue(def.Code, out var at);
            var current = AchievementEvaluator.GetMetric(metrics, def.MetricKey);
            list.Add(new AchievementStatus(
                def,
                isUnlocked,
                isUnlocked ? at : null,
                Math.Min(current, def.Target),
                AchievementEvaluator.GetProgress(def, metrics),
                isUnlocked ? "Отримано" : AchievementEvaluator.FormatProgress(def, metrics)));
        }
        return list;
    }

    public int CountUnlocked(int profileId) => GetUnlockedMap(profileId).Count;

    public IReadOnlyDictionary<string, DateTimeOffset> GetUnlockedMap(int profileId)
    {
        var catalogById = _repo.GetAll().ToDictionary(a => a.Id);
        var map = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var ua in _repo.GetUnlocked(profileId))
        {
            if (catalogById.TryGetValue(ua.AchievementId, out var a)) map[a.Code] = ua.UnlockedAt;
        }
        return map;
    }

    /// <summary>Скидання прогресу досягнень (використовується лише при видаленні профілю).</summary>
    public void ResetProfile(int profileId)
    {
        _repo.DeleteUnlockedByProfile(profileId);
        _metrics.DeleteByProfile(profileId);
    }

    private void EnsureIds()
    {
        if (_idsByCode is not null) return;
        lock (_gate)
        {
            if (_idsByCode is not null) return;
            _idsByCode = _repo.GetAll().GroupBy(a => a.Code, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        }
    }
}
