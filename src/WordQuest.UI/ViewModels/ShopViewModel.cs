using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WordQuest.Application.Services;
using WordQuest.Domain.Gamification;
using WordQuest.UI.Services;
using WordQuest.UI.Theme;

namespace WordQuest.UI.ViewModels;

public sealed class ShopItemVM
{
    public ShopItemVM(ShopItem item, bool owned, bool active, string actionText, string badge)
    {
        Item = item;
        IsOwned = owned;
        IsActive = active;
        ActionText = actionText;
        Badge = badge;
    }
    public ShopItem Item { get; }
    public bool IsOwned { get; }
    public bool IsActive { get; }
    public string ActionText { get; }
    public string Badge { get; }
    public string Icon => Item.Icon;
    public string Name => Item.Name;
    public string Description => string.IsNullOrWhiteSpace(Item.Description) ? Item.Kind switch
    {
        ShopCatalog.KindTheme => "Тема оформлення інтерфейсу",
        ShopCatalog.KindAvatar => "Аватар профілю",
        _ => "Додатковий предмет",
    } : Item.Description;
    public string PriceText => Item.Price <= 0 ? "Безкоштовно" : $"{Item.Price} 💎";
}

public sealed partial class ShopViewModel : ObservableObject, IPageViewModel
{
    private readonly AppSession _appSession;
    private readonly ShopService _shop;
    private readonly SettingsService _settings;
    private readonly ProfileService _profiles;

    public ShopViewModel(AppSession appSession, ShopService shop, SettingsService settings, ProfileService profiles)
    {
        _appSession = appSession;
        _shop = shop;
        _settings = settings;
        _profiles = profiles;
    }

    public ObservableCollection<ShopItemVM> ThemeItems { get; } = new();
    public ObservableCollection<ShopItemVM> AvatarItems { get; } = new();
    public ObservableCollection<ShopItemVM> FreezeItems { get; } = new();

    [ObservableProperty] private string _crystalsText = "0 💎";
    [ObservableProperty] private string _activeThemeText = string.Empty;
    [ObservableProperty] private string _freezesText = string.Empty;
    [ObservableProperty] private string _message = string.Empty;

    public void OnActivated()
    {
        _appSession.Reload();
        Refresh();
    }

    private void Refresh()
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        var s = _settings.Get(profile.Id);
        var owned = _settings.GetOwnedItems(profile.Id);
        CrystalsText = PluralizerCrystals(profile.Crystals);
        ActiveThemeText = $"Активна тема: {ThemeManager.Get(s.Theme).DisplayName}";
        FreezesText = $"Заморозки серії: {profile.Freezes} із {StreakLogic.MaxFreezes}";

        ThemeItems.Clear();
        AvatarItems.Clear();
        FreezeItems.Clear();
        foreach (var item in ShopCatalog.Items)
        {
            var isOwned = _shop.IsOwned(profile, item);
            switch (item.Kind)
            {
                case ShopCatalog.KindTheme:
                {
                    var canUse = _shop.CanUseTheme(profile.Id, item.Id);
                    var active = string.Equals(s.Theme, item.Id, StringComparison.OrdinalIgnoreCase);
                    var action = active ? "✓ Активна" : canUse ? "Застосувати" : $"Купити · {item.Price} 💎";
                    var badge = active ? "Активна" : canUse ? "Доступна" : $"Ціна: {item.Price} 💎";
                    ThemeItems.Add(new ShopItemVM(item, canUse, active, action, badge));
                    break;
                }
                case ShopCatalog.KindAvatar:
                {
                    var active = string.Equals(profile.Avatar, item.Icon, StringComparison.Ordinal);
                    var action = active ? "✓ Обрано" : isOwned ? "Обрати" : $"Купити · {item.Price} 💎";
                    var badge = active ? "Активний" : isOwned ? "Придбано" : $"Ціна: {item.Price} 💎";
                    AvatarItems.Add(new ShopItemVM(item, isOwned, active, action, badge));
                    break;
                }
                default:
                {
                    var limit = profile.Freezes >= StreakLogic.MaxFreezes;
                    var action = limit ? "Ліміт досягнуто" : $"Купити · {item.Price} 💎";
                    FreezeItems.Add(new ShopItemVM(item, false, false, action, limit ? $"Максимум {StreakLogic.MaxFreezes}" : $"Заморозок: {profile.Freezes}"));
                    break;
                }
            }
        }
    }

    private static string PluralizerCrystals(int n) => WordQuest.Domain.Text.Pluralizer.Crystals(n);

    [RelayCommand]
    private void ActivateItem(ShopItemVM? entry)
    {
        if (entry is null) return;
        var profile = _appSession.Current;
        if (profile is null) return;
        var item = entry.Item;
        try
        {
            if (item.Kind == ShopCatalog.KindFreeze)
            {
                var res = _shop.Buy(profile, item.Id);
                Message = res.Message;
                _appSession.Reload();
                Refresh();
                return;
            }

            var canUse = item.Kind == ShopCatalog.KindTheme
                ? _shop.CanUseTheme(profile.Id, item.Id)
                : _shop.IsOwned(profile, item);

            if (!canUse)
            {
                var res = _shop.Buy(profile, item.Id);
                _appSession.Reload();
                if (!res.Success)
                {
                    Message = res.Message;
                    Refresh();
                    return;
                }
                Message = res.Message;
                profile = _appSession.Current!;
            }

            if (item.Kind == ShopCatalog.KindTheme)
            {
                var s = _settings.Get(profile.Id).Clone();
                s.Theme = item.Id;
                _settings.Save(profile.Id, s);
                ThemeManager.Apply(item.Id);
                Message = $"Тему «{item.Name}» застосовано.";
            }
            else if (item.Kind == ShopCatalog.KindAvatar)
            {
                profile.Avatar = item.Icon;
                _profiles.Update(profile);
                Message = $"Аватар «{item.Name}» обрано.";
            }
            _appSession.Reload();
            Refresh();
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }
}
