namespace WordQuest.UI.Services;

/// <summary>Навігація між сторінками оболонки за ключем.</summary>
public interface INavigator
{
    void Navigate(string key);
}

/// <summary>Сторінка, яка оновлює дані при кожному відкритті.</summary>
public interface IPageViewModel
{
    void OnActivated();
}
