using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;

namespace WordQuest.Application.Services;

public sealed record PurchaseResult(bool Success, string Message, int CrystalsLeft);

/// <summary>Магазин: теми оформлення, аватари, заморозки серії за кристали (5.4).</summary>
public sealed class ShopService
{
    private readonly IProfileRepository _profiles;
    private readonly SettingsService _settings;
    private readonly AchievementService _achievements;

    public ShopService(IProfileRepository profiles, SettingsService settings, AchievementService achievements)
    {
        _profiles = profiles;
        _settings = settings;
        _achievements = achievements;
    }

    public bool IsOwned(Profile profile, ShopItem item)
    {
        if (item.Price <= 0) return true;
        if (item.Kind == ShopCatalog.KindFreeze) return false;
        return _settings.GetOwnedItems(profile.Id).Contains(item.Id);
    }

    public bool CanUseTheme(int profileId, string themeId)
        => ShopCatalog.IsFreeTheme(themeId) || _settings.GetOwnedItems(profileId).Contains(themeId);

    public PurchaseResult Buy(Profile profile, string itemId)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var item = ShopCatalog.Find(itemId);
        if (item is null) return new PurchaseResult(false, "Товар не знайдено.", profile.Crystals);

        if (item.Kind == ShopCatalog.KindFreeze)
        {
            if (profile.Freezes >= StreakLogic.MaxFreezes)
                return new PurchaseResult(false, $"Можна мати не більше {StreakLogic.MaxFreezes} заморозок.", profile.Crystals);
            if (profile.Crystals < item.Price)
                return new PurchaseResult(false, "Недостатньо кристалів.", profile.Crystals);

            profile.Crystals -= item.Price;
            profile.Freezes += 1;
        }
        else
        {
            var owned = _settings.GetOwnedItems(profile.Id).ToList();
            if (owned.Contains(item.Id, StringComparer.OrdinalIgnoreCase))
                return new PurchaseResult(false, "Цей товар уже придбано.", profile.Crystals);

            if (profile.Crystals < item.Price)
                return new PurchaseResult(false, "Недостатньо кристалів. Виконуйте цілі та відкривайте досягнення!", profile.Crystals);

            profile.Crystals -= item.Price;
            owned.Add(item.Id);
            _settings.SetOwnedItems(profile.Id, owned);
        }

        // Метрика й досягнення (наприклад, «Перша покупка») можуть нарахувати кристали й зберегти профіль.
        _achievements.AddMetric(profile.Id, AchievementMetrics.ShopPurchases, 1);
        var unlocked = _achievements.Evaluate(profile);
        if (unlocked.Count == 0) _profiles.Update(profile);

        var message = unlocked.Count > 0
            ? $"Придбано: {item.Name}. Нове досягнення: {unlocked[0].Name}!"
            : $"Придбано: {item.Name}.";
        return new PurchaseResult(true, message, profile.Crystals);
    }
}
