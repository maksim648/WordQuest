using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WordQuest.Application.Abstractions;
using WordQuest.Application.Services;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Text;
using WordQuest.UI.Services;

namespace WordQuest.UI.ViewModels;

public sealed class DeckItem
{
    public DeckItem(DeckSummary summary) => Summary = summary;
    public DeckSummary Summary { get; }
    public Deck Deck => Summary.Deck;
    public int Id => Summary.Deck.Id;
    public string Name => Summary.Deck.Name;
    public string Description => string.IsNullOrWhiteSpace(Summary.Deck.Description) ? "Без опису" : Summary.Deck.Description;
    public string TotalText => Pluralizer.Cards(Summary.TotalCards);
    public string DueText => Summary.DueCards > 0 ? $"До повторення: {Summary.DueCards}" : "Немає карток до повторення";
    public string CountsText => $"Нові: {Summary.NewCards} · У навчанні: {Summary.LearningCards} · Повторення: {Summary.ReviewCards} · Засвоєні: {Summary.MasteredCards}";
    public string ArchiveText => Summary.Deck.IsArchived ? "↩️ Відновити з архіву" : "📦 Архівувати";
    public string ArchivedBadge => Summary.Deck.IsArchived ? "В архіві" : string.Empty;
}

public sealed partial class CardItem : ObservableObject
{
    public CardItem(CardWithSchedule item) => Item = item;
    public CardWithSchedule Item { get; }
    public Card Card => Item.Card;
    public CardSchedule Schedule => Item.Schedule;
    public int Id => Card.Id;
    public string Word => Card.Word;
    public string Translation => string.IsNullOrWhiteSpace(Card.Translation) ? "—" : Card.Translation;
    public string Transcription => Card.Transcription;
    public string Pos => Card.PartOfSpeech;
    public string Details
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Card.PartOfSpeech)) parts.Add(Card.PartOfSpeech);
            if (!string.IsNullOrWhiteSpace(Card.Example)) parts.Add($"«{Card.Example}»");
            if (!string.IsNullOrWhiteSpace(Card.Note)) parts.Add(Card.Note);
            return string.Join(" · ", parts);
        }
    }
    public string StateText => Schedule.State switch
    {
        ScheduleState.New => "Нове",
        ScheduleState.Learning => "У навчанні",
        ScheduleState.Review => "Повторення",
        ScheduleState.Mastered => "Засвоєне",
        _ => "—",
    };
    public string DueText
    {
        get
        {
            if (Schedule.State == ScheduleState.New) return "Ще не вивчалося";
            if (Schedule.DueAt <= DateTimeOffset.Now) return "До повторення";
            var span = Schedule.DueAt - DateTimeOffset.Now;
            if (span.TotalHours < 24) return $"Через {(int)Math.Max(1, Math.Ceiling(span.TotalHours))} год.";
            return $"Через {(int)Math.Ceiling(span.TotalDays)} дн.";
        }
    }
    public string ScheduleLine => $"{StateText} · {DueText} · Інтервал: {Schedule.IntervalDays} дн. · Полегшеність: {Schedule.Ease:0.00}";

    [ObservableProperty] private bool _isSelected;
}

public sealed partial class DecksViewModel : ObservableObject, IPageViewModel
{
    private readonly AppSession _session;
    private readonly DeckService _decks;
    private readonly CardService _cards;
    private bool _suppressDeck;
    private bool _suppressSearch;
    private Card? _editingCard;

    public DecksViewModel(AppSession session, DeckService decks, CardService cards)
    {
        _session = session;
        _decks = decks;
        _cards = cards;
    }

    public ObservableCollection<DeckItem> Decks { get; } = new();
    public ObservableCollection<CardItem> Cards { get; } = new();
    public IReadOnlyList<string> StatusOptions { get; } = new[] { "Усі", "Нові", "У навчанні", "Повторення", "Засвоєні", "До повторення" };

    [ObservableProperty] private DeckItem? _selectedDeck;
    [ObservableProperty] private DeckItem? _moveTargetDeck;
    [ObservableProperty] private string _newDeckName = string.Empty;
    [ObservableProperty] private string _newDeckDescription = string.Empty;
    [ObservableProperty] private string _editDeckName = string.Empty;
    [ObservableProperty] private string _editDeckDescription = string.Empty;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private int _statusIndex;
    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private bool _cardEditorOpen;
    [ObservableProperty] private string _editorTitle = "Нова картка";
    [ObservableProperty] private string _word = string.Empty;
    [ObservableProperty] private string _translation = string.Empty;
    [ObservableProperty] private string _transcription = string.Empty;
    [ObservableProperty] private string _partOfSpeech = string.Empty;
    [ObservableProperty] private string _example = string.Empty;
    [ObservableProperty] private string _note = string.Empty;
    [ObservableProperty] private string _cardsSummary = "Оберіть колоду ліворуч";

    public bool HasSelectedDeck => SelectedDeck is not null;

    public void OnActivated()
    {
        var keepId = SelectedDeck?.Id;
        RefreshDecks(keepId);
    }

    partial void OnSelectedDeckChanged(DeckItem? value)
    {
        if (_suppressDeck) return;
        _editingCard = null;
        CardEditorOpen = false;
        Message = string.Empty;
        if (value is not null)
        {
            EditDeckName = value.Deck.Name;
            EditDeckDescription = value.Deck.Description;
        }
        OnPropertyChanged(nameof(HasSelectedDeck));
        LoadCards();
        LoadCardsForSelectedDeck();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (_suppressSearch) return;
        LoadCards();
    }

    partial void OnStatusIndexChanged(int value)
    {
        if (_suppressSearch) return;
        LoadCards();
    }

    private void RefreshDecks(int? selectId)
    {
        var profile = _session.Current;
        if (profile is null) return;
        var summaries = _decks.GetSummaries(profile.Id, includeArchived: true);
        _suppressDeck = true;
        try
        {
            Decks.Clear();
            foreach (var s in summaries) Decks.Add(new DeckItem(s));
            var target = selectId is int id ? Decks.FirstOrDefault(d => d.Id == id) : null;
            target ??= Decks.FirstOrDefault();
            SelectedDeck = target;
            MoveTargetDeck = Decks.FirstOrDefault(d => d.Id != target?.Id);
            EditDeckName = target?.Deck.Name ?? string.Empty;
            EditDeckDescription = target?.Deck.Description ?? string.Empty;
        }
        finally
        {
            _suppressDeck = false;
        }
        OnPropertyChanged(nameof(HasSelectedDeck));
        LoadCards();
        LoadCardsForSelectedDeck();
    }

    private void LoadCardsForSelectedDeck()
    {
        if (SelectedDeck is null)
        {
            Cards.Clear();
            CardsSummary = "Оберіть колоду ліворуч";
            return;
        }
        var summary = SelectedDeck.Summary;
        CardsSummary = $"{SelectedDeck.Name}: {Pluralizer.Cards(summary.TotalCards)} · нових {summary.NewCards}, у навчанні {summary.LearningCards}, повторень {summary.ReviewCards}, засвоєних {summary.MasteredCards}";
    }

    private void LoadCards()
    {
        Cards.Clear();
        var profile = _session.Current;
        var deck = SelectedDeck?.Deck;
        if (profile is null || deck is null) return;
        _suppressSearch = true;
        try
        {
            var filter = new CardFilter
            {
                ProfileId = profile.Id,
                DeckId = deck.Id,
                Search = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
                Status = (CardFilterStatus)Math.Clamp(StatusIndex, 0, 5),
            };
            foreach (var item in _cards.Search(filter, 1000)) Cards.Add(new CardItem(item));
        }
        finally
        {
            _suppressSearch = false;
        }
    }

    [RelayCommand]
    private void CreateDeck()
    {
        var profile = _session.Current;
        if (profile is null) return;
        try
        {
            var deck = _decks.Create(profile, NewDeckName, NewDeckDescription);
            NewDeckName = string.Empty;
            NewDeckDescription = string.Empty;
            _session.Reload();
            RefreshDecks(deck.Id);
            Message = $"Колоду «{deck.Name}» створено.";
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    [RelayCommand]
    private void SaveDeckEdits()
    {
        var item = SelectedDeck;
        if (item is null) return;
        var deck = _decks.GetDeck(item.Id);
        if (deck is null) return;
        try
        {
            deck.Name = EditDeckName;
            deck.Description = EditDeckDescription;
            _decks.Update(deck);
            RefreshDecks(deck.Id);
            Message = "Опис колоди збережено.";
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    [RelayCommand]
    private void ToggleArchive()
    {
        var item = SelectedDeck;
        if (item is null) return;
        var deck = _decks.GetDeck(item.Id);
        if (deck is null) return;
        _decks.SetArchived(deck, !deck.IsArchived);
        RefreshDecks(deck.Id);
        Message = deck.IsArchived ? $"Колоду «{deck.Name}» архівовано." : $"Колоду «{deck.Name}» відновлено з архіву.";
    }

    [RelayCommand]
    private void DeleteDeck()
    {
        var item = SelectedDeck;
        if (item is null) return;
        var answer = MessageBox.Show(
            $"Видалити колоду «{item.Name}» і всі її картки ({item.TotalText})?",
            "WordQuest", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        var id = item.Id;
        _decks.Delete(id);
        RefreshDecks(null);
        Message = "Колоду видалено.";
    }

    [RelayCommand]
    private void ResetDeckProgress()
    {
        var item = SelectedDeck;
        if (item is null) return;
        var answer = MessageBox.Show($"Скинути прогрес вивчення всіх карток колоди «{item.Name}»?",
            "WordQuest", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        _cards.ResetDeckProgress(item.Id);
        RefreshDecks(item.Id);
        Message = "Прогрес колоди скинуто.";
    }

    [RelayCommand]
    private void NewCard()
    {
        if (SelectedDeck is null)
        {
            Message = "Спершу оберіть або створіть колоду.";
            return;
        }
        _editingCard = null;
        EditorTitle = "Нова картка";
        Word = Translation = Transcription = PartOfSpeech = Example = Note = string.Empty;
        CardEditorOpen = true;
    }

    [RelayCommand]
    private void EditCard(CardItem? item)
    {
        if (item is null) return;
        _editingCard = item.Card;
        EditorTitle = "Редагувати картку";
        Word = item.Card.Word;
        Translation = item.Card.Translation;
        Transcription = item.Card.Transcription;
        PartOfSpeech = item.Card.PartOfSpeech;
        Example = item.Card.Example;
        Note = item.Card.Note;
        CardEditorOpen = true;
    }

    [RelayCommand]
    private void CancelCardEdit()
    {
        CardEditorOpen = false;
        _editingCard = null;
    }

    [RelayCommand]
    private void SaveCard()
    {
        var profile = _session.Current;
        var deck = SelectedDeck?.Deck;
        if (profile is null || deck is null) return;
        var input = new CardInput
        {
            Word = Word,
            Translation = Translation,
            Transcription = Transcription,
            PartOfSpeech = PartOfSpeech,
            Example = Example,
            Note = Note,
        };
        try
        {
            if (_editingCard is null)
            {
                var created = _cards.AddCard(profile, deck.Id, input);
                if (created is null)
                {
                    Message = $"Слово «{Word.Trim()}» уже є в цій колоді.";
                    return;
                }
                Message = $"Картку «{created.Word}» додано.";
            }
            else
            {
                _cards.UpdateCard(_editingCard, input);
                Message = "Картку оновлено.";
            }
            CardEditorOpen = false;
            _editingCard = null;
            _session.Reload();
            RefreshDecks(deck.Id);
        }
        catch (DuplicateWordException ex)
        {
            Message = ex.Message;
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    [RelayCommand]
    private void DeleteCard(CardItem? item)
    {
        if (item is null) return;
        var deckId = SelectedDeck?.Id;
        _cards.DeleteCards(new[] { item.Id });
        _session.Reload();
        RefreshDecks(deckId);
        Message = $"Картку «{item.Word}» видалено.";
    }

    [RelayCommand]
    private void ToggleSelectAll()
    {
        var select = Cards.Any(c => !c.IsSelected);
        foreach (var c in Cards) c.IsSelected = select;
    }

    [RelayCommand]
    private void DeleteSelected()
    {
        var ids = Cards.Where(c => c.IsSelected).Select(c => c.Id).ToList();
        if (ids.Count == 0)
        {
            Message = "Позначте картки для видалення.";
            return;
        }
        var deckId = SelectedDeck?.Id;
        _cards.DeleteCards(ids);
        _session.Reload();
        RefreshDecks(deckId);
        Message = $"Видалено карток: {ids.Count}.";
    }

    [RelayCommand]
    private void MoveSelected()
    {
        var ids = Cards.Where(c => c.IsSelected).Select(c => c.Id).ToList();
        if (ids.Count == 0)
        {
            Message = "Позначте картки для перенесення.";
            return;
        }
        var target = MoveTargetDeck;
        if (target is null || target.Id == SelectedDeck?.Id)
        {
            Message = "Оберіть іншу колоду як ціль перенесення.";
            return;
        }
        var deckId = SelectedDeck?.Id;
        _cards.MoveCards(ids, target.Id);
        _session.Reload();
        RefreshDecks(deckId);
        Message = $"Перенесено карток: {ids.Count} → «{target.Name}».";
    }

    [RelayCommand]
    private void ResetSelected()
    {
        var ids = Cards.Where(c => c.IsSelected).Select(c => c.Id).ToList();
        if (ids.Count == 0)
        {
            Message = "Позначте картки для скидання прогресу.";
            return;
        }
        var deckId = SelectedDeck?.Id;
        _cards.ResetProgress(ids);
        _session.Reload();
        RefreshDecks(deckId);
        Message = $"Прогрес скинуто для карток: {ids.Count}.";
    }
}
