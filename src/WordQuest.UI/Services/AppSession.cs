using WordQuest.Application.Services;
using WordQuest.Domain.Entities;

namespace WordQuest.UI.Services;

/// <summary>Активний профіль і сповіщення про зміну його даних (XP, кристали, серія).</summary>
public sealed class AppSession
{
    private readonly ProfileService _profiles;
    private readonly SettingsService _settings;

    public AppSession(ProfileService profiles, SettingsService settings)
    {
        _profiles = profiles;
        _settings = settings;
    }

    public Profile? Current { get; private set; }

    public event Action? Changed;

    public void SetProfile(int profileId)
    {
        _settings.Invalidate(profileId);
        Current = _profiles.Get(profileId);
        Changed?.Invoke();
    }

    /// <summary>Перечитує профіль із БД (після нарахування XP, покупок, імпорту тощо).</summary>
    public void Reload()
    {
        if (Current is null) return;
        Current = _profiles.Get(Current.Id);
        Changed?.Invoke();
    }

    public AppSettings Settings => Current is null ? new AppSettings() : _settings.Get(Current.Id);

    public bool HotkeysEnabled => Settings.HotkeysEnabled;
}
