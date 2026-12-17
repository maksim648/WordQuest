using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WordQuest.Application.Services;
using WordQuest.Application.Text;
using WordQuest.Domain;
using WordQuest.UI.Services;

namespace WordQuest.UI.ViewModels;

public sealed record LanguageOption(string Code, string Name);

public sealed record DeckChoice(int? Id, string Name);

public sealed partial class ImportCandidateItem : ObservableObject
{
    public ImportCandidateItem(ImportCandidate candidate) => Candidate = candidate;
    public ImportCandidate Candidate { get; }
    public string DisplayWord => Candidate.DisplayWord;
    public string Translation => string.IsNullOrWhiteSpace(Candidate.Translation) ? "—" : Candidate.Translation;
    public string Transcription => Candidate.Transcription;
    public string FrequencyText => $"×{Candidate.Frequency}";
    public string RankText => Candidate.LanguageRank > 0 ? $"ранг {Candidate.LanguageRank}" : string.Empty;
    public string PosText => Candidate.PartOfSpeech;
    public string ContextShort
    {
        get
        {
            var text = (Candidate.ContextSentence ?? string.Empty).Trim();
            if (text.Length == 0) return string.Empty;
            return text.Length <= 160 ? text : text[..157] + "…";
        }
    }
    public string MetaLine
    {
        get
        {
            var parts = new List<string> { FrequencyText };
            if (!string.IsNullOrEmpty(RankText)) parts.Add(RankText);
            if (!string.IsNullOrEmpty(PosText)) parts.Add(PosText);
            return string.Join(" · ", parts);
        }
    }
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class ImportViewModel : ObservableObject, IPageViewModel
{
    private readonly AppSession _appSession;
    private readonly ImportService _import;
    private readonly DeckService _decks;
    private readonly SettingsService _settings;
    private readonly ILanguageToolsProvider _languages;
    private ImportAnalysis? _analysis;
    private bool _defaultsLoaded;

    public ImportViewModel(AppSession appSession, ImportService import, DeckService decks, SettingsService settings, ILanguageToolsProvider languages)
    {
        _appSession = appSession;
        _import = import;
        _decks = decks;
        _settings = settings;
        _languages = languages;

        foreach (var code in _languages.SupportedLanguages)
        {
            var tools = _languages.Get(code);
            Languages.Add(new LanguageOption(code, tools?.DisplayName ?? code));
        }
        SelectedLanguage = Languages.FirstOrDefault(l => l.Code == "en") ?? Languages.FirstOrDefault();
        DeckChoices.Add(new DeckChoice(null, "＋ Нова колода"));
        SelectedDeckChoice = DeckChoices[0];
    }

    public ObservableCollection<LanguageOption> Languages { get; } = new();
    public ObservableCollection<ImportCandidateItem> Candidates { get; } = new();
    public ObservableCollection<DeckChoice> DeckChoices { get; } = new();

    public string SupportedLabel => "Підтримувані формати: " + string.Join(", ", _import.SupportedExtensions);

    [ObservableProperty] private string _filePath = string.Empty;
    [ObservableProperty] private string _pasteText = string.Empty;
    [ObservableProperty] private LanguageOption? _selectedLanguage;
    [ObservableProperty] private int _minFrequency = 2;
    [ObservableProperty] private int _minWordLength = 3;
    [ObservableProperty] private bool _ignoreStopWords = true;
    [ObservableProperty] private bool _ignoreProperNouns = true;
    [ObservableProperty] private bool _ignoreNumbers = true;
    [ObservableProperty] private bool _ignoreKnown = true;
    [ObservableProperty] private string _analysisTitle = string.Empty;
    [ObservableProperty] private string _analysisInfo = string.Empty;
    [ObservableProperty] private bool _hasCandidates;
    [ObservableProperty] private DeckChoice? _selectedDeckChoice;
    [ObservableProperty] private string _newDeckName = string.Empty;
    [ObservableProperty] private string _message = string.Empty;

    public bool IsNewDeckSelected => SelectedDeckChoice?.Id is null;
    public string SelectedCountText => $"Обрано для додавання: {Candidates.Count(c => c.IsSelected)} із {Candidates.Count}";
    public string TargetLangLabel => "Цільова мова: українська";

    public void OnActivated()
    {
        _appSession.Reload();
        RefreshDecks();
        if (!_defaultsLoaded)
        {
            _defaultsLoaded = true;
            LoadDefaults();
        }
        RaiseSelectionState();
    }

    private void LoadDefaults()
    {
        var s = _settings.Get(_appSession.Current!.Id);
        MinFrequency = s.ImportMinFrequency;
        MinWordLength = s.ImportMinWordLength;
        IgnoreStopWords = s.ImportIgnoreStopWords;
        IgnoreProperNouns = s.ImportIgnoreProperNouns;
        IgnoreNumbers = s.ImportIgnoreNumbers;
        IgnoreKnown = s.ImportIgnoreKnown;
    }

    private void RefreshDecks()
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        var keep = SelectedDeckChoice;
        DeckChoices.Clear();
        DeckChoices.Add(new DeckChoice(null, "＋ Нова колода"));
        foreach (var d in _decks.GetDecks(profile.Id))
            DeckChoices.Add(new DeckChoice(d.Id, d.Name));
        SelectedDeckChoice = DeckChoices.FirstOrDefault(d => d.Id == keep?.Id) ?? DeckChoices[0];
    }

    partial void OnSelectedDeckChoiceChanged(DeckChoice? value)
    {
        OnPropertyChanged(nameof(IsNewDeckSelected));
        OnPropertyChanged(nameof(CanCommit));
        CommitCommand.NotifyCanExecuteChanged();
    }

    partial void OnNewDeckNameChanged(string value) => CommitCommand.NotifyCanExecuteChanged();

    private void RaiseSelectionState()
    {
        OnPropertyChanged(nameof(SelectedCountText));
        OnPropertyChanged(nameof(CanCommit));
        OnPropertyChanged(nameof(HasCandidates));
        OnPropertyChanged(nameof(IsNewDeckSelected));
        CommitCommand.NotifyCanExecuteChanged();
    }

    public bool CanCommit => _analysis is not null && Candidates.Any(c => c.IsSelected) && (SelectedDeckChoice?.Id is not null || !string.IsNullOrWhiteSpace(NewDeckName));

    private ImportOptions BuildOptions() => new()
    {
        SourceLang = SelectedLanguage?.Code ?? "en",
        MinFrequency = Math.Max(1, MinFrequency),
        MinWordLength = Math.Max(2, MinWordLength),
        MaxCandidates = 200,
        IgnoreStopWords = IgnoreStopWords,
        IgnoreProperNouns = IgnoreProperNouns,
        IgnoreNumbers = IgnoreNumbers,
        IgnoreKnownWords = IgnoreKnown,
    };

    [RelayCommand]
    private void PickFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Оберіть текст або книгу",
            Filter = "Тексти та книги (*.txt;*.epub;*.fb2;*.pdf;*.docx)|*.txt;*.epub;*.fb2;*.pdf;*.docx|Усі файли (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() == true)
        {
            FilePath = dialog.FileName;
            AnalyzeFile();
        }
    }

    [RelayCommand]
    private void AnalyzeFile()
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        if (string.IsNullOrWhiteSpace(FilePath))
        {
            Message = "Спершу оберіть файл для аналізу.";
            return;
        }
        if (!File.Exists(FilePath))
        {
            Message = "Файл не знайдено: " + FilePath;
            return;
        }
        try
        {
            Message = "Аналізуємо текст…";
            var analysis = _import.AnalyzeFile(profile, FilePath, SelectedLanguage?.Code ?? "en", "uk", BuildOptions());
            LoadAnalysis(analysis);
            Message = string.Empty;
        }
        catch (Exception ex)
        {
            ClearAnalysis();
            Message = "Не вдалося прочитати файл: " + ex.Message;
        }
    }

    [RelayCommand]
    private void AnalyzeText()
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        if (string.IsNullOrWhiteSpace(PasteText))
        {
            Message = "Вставте текст для аналізу.";
            return;
        }
        try
        {
            Message = "Аналізуємо текст…";
            var analysis = _import.AnalyzeText(profile, PasteText, "Вставлений текст", SelectedLanguage?.Code ?? "en", "uk", BuildOptions());
            LoadAnalysis(analysis);
            Message = string.Empty;
        }
        catch (Exception ex)
        {
            ClearAnalysis();
            Message = "Не вдалося проаналізувати текст: " + ex.Message;
        }
    }

    [RelayCommand]
    private void AnalyzeClipboard()
    {
        try
        {
            if (!Clipboard.ContainsText())
            {
                Message = "У буфері обміну немає тексту.";
                return;
            }
            var text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text))
            {
                Message = "У буфері обміну немає тексту.";
                return;
            }
            PasteText = text;
            AnalyzeText();
        }
        catch (Exception ex)
        {
            Message = "Не вдалося прочитати буфер обміну: " + ex.Message;
        }
    }

    private void LoadAnalysis(ImportAnalysis analysis)
    {
        _analysis = analysis;
        Candidates.Clear();
        var preselected = 0;
        foreach (var candidate in analysis.Candidates)
        {
            var item = new ImportCandidateItem(candidate);
            if (preselected < 100 && !string.IsNullOrWhiteSpace(candidate.Translation))
            {
                // Попередньо позначаємо кандидатів, для яких уже є переклад у словнику.
                item.IsSelected = true;
                preselected++;
            }
            item.PropertyChanged += OnCandidatePropertyChanged;
            Candidates.Add(item);
        }
        AnalysisTitle = string.IsNullOrWhiteSpace(analysis.Source.Title) ? "Без назви" : analysis.Source.Title;
        var kind = analysis.Source.Type == SourceType.Book ? "книга" : "текст";
        var ext = analysis.Source.Path is null ? "вставлений текст" : Path.GetExtension(analysis.Source.Path);
        AnalysisInfo = $"Джерело: «{AnalysisTitle}» ({kind}, {ext}) · кандидатів: {Candidates.Count} · попередньо обрано: {preselected}";
        if (string.IsNullOrWhiteSpace(NewDeckName))
        {
            var t = AnalysisTitle.Trim();
            NewDeckName = t.Length > 60 ? t[..60] : t;
        }
        RaiseSelectionState();
    }

    private void OnCandidatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImportCandidateItem.IsSelected)) RaiseSelectionState();
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var c in Candidates) c.IsSelected = true;
        RaiseSelectionState();
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var c in Candidates) c.IsSelected = false;
        RaiseSelectionState();
    }

    [RelayCommand]
    private void SelectWithTranslation()
    {
        foreach (var c in Candidates) c.IsSelected = !string.IsNullOrWhiteSpace(c.Candidate.Translation);
        RaiseSelectionState();
    }

    [RelayCommand(CanExecute = nameof(CanCommit))]
    private void Commit()
    {
        var profile = _appSession.Current;
        var analysis = _analysis;
        if (profile is null || analysis is null) return;
        var selected = Candidates.Where(c => c.IsSelected).Select(c => c.Candidate).ToList();
        if (selected.Count == 0)
        {
            Message = "Позначте хоча б одне слово для додавання.";
            return;
        }
        var targetId = SelectedDeckChoice?.Id;
        var newDeck = NewDeckName;
        if (targetId is null && string.IsNullOrWhiteSpace(newDeck))
        {
            Message = "Вкажіть назву нової колоди.";
            return;
        }
        try
        {
            _appSession.Reload();
            profile = _appSession.Current!;
            var res = _import.Commit(profile, targetId, newDeck, SelectedLanguage?.Code ?? "en", "uk", analysis.Source, selected);
            _appSession.Reload();
            var deckName = _decks.GetDeck(res.DeckId)?.Name ?? "колоду";
            var text = $"Додано карток: {res.Added} у «{deckName}». Пропущено дублікатів: {res.DuplicatesSkipped}.";
            if (res.NewlyUnlocked.Count > 0)
                text += " Нові досягнення: " + string.Join(", ", res.NewlyUnlocked.Select(a => $"{a.Icon} {a.Name}"));
            ClearAnalysis();
            NewDeckName = string.Empty;
            RefreshDecks();
            Message = text;
        }
        catch (Exception ex)
        {
            Message = "Не вдалося додати слова: " + ex.Message;
        }
    }

    [RelayCommand]
    private void CancelAnalysis()
    {
        ClearAnalysis();
        Message = "Аналіз скасовано.";
    }

    private void ClearAnalysis()
    {
        foreach (var c in Candidates) c.PropertyChanged -= OnCandidatePropertyChanged;
        Candidates.Clear();
        _analysis = null;
        AnalysisTitle = string.Empty;
        AnalysisInfo = string.Empty;
        RaiseSelectionState();
    }
}
