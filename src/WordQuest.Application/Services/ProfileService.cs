using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Entities;

namespace WordQuest.Application.Services;

public sealed class ProfileService
{
    private readonly IProfileRepository _repo;
    private readonly IClock _clock;
    private readonly SettingsService _settings;

    public ProfileService(IProfileRepository repo, IClock clock, SettingsService settings)
    {
        _repo = repo;
        _clock = clock;
        _settings = settings;
    }

    public IReadOnlyList<Profile> GetAll() => _repo.GetAll();

    public Profile? Get(int id) => _repo.Get(id);

    public Profile Create(string name, string avatar = "🦉")
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0) trimmed = "Гість";
        if (trimmed.Length > 40) trimmed = trimmed[..40];
        if (string.IsNullOrWhiteSpace(avatar)) avatar = "🦉";

        var profile = new Profile
        {
            Name = trimmed,
            Avatar = avatar,
            CreatedAt = _clock.Now,
            Level = 1,
        };
        profile.Id = _repo.Create(profile);
        // Початкові метрики для досягнень (рівень 1).
        _settings.Invalidate(profile.Id);
        return profile;
    }

    public void Update(Profile profile) => _repo.Update(profile);

    public void Delete(int profileId)
    {
        _repo.Delete(profileId);
        _settings.Invalidate(profileId);
    }
}
