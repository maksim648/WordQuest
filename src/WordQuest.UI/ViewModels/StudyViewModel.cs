using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WordQuest.Application.Services;
using WordQuest.Application.Study;
using WordQuest.Domain;
using WordQuest.Domain.Text;
using WordQuest.Infrastructure.Speech;
using WordQuest.UI.Services;

namespace WordQuest.UI.ViewModels;

public sealed record StudyModeOption(ReviewMode Mode, string Title, string Icon, string Description, string Hint);

public sealed record DeckOption(int? Id, string Name, string SourceLang);

public sealed class OptionItem
{
    public OptionItem(int index, string text)
    {
        Index = index;
        Text = text;
    }
    public int Index { get; }
    public string Text { get; }
    public string Display => $"{Index + 1}. {Text}";
}

public sealed partial class StudyViewModel : ObservableObject, IPageViewModel
{
    public const string PreviewNoticeText = "Режим перегляду: оцінки не впливають на розклад, статистику та XP.";

    private readonly AppSession _appSession;
    private readonly StudySessionService _sessionService;
    private readonly DeckService _decks;
    private readonly TtsService _tts;
    private readonly SoundService _sound;

    private StudySession? _session;
    private Stopwatch _cardShownAt = Stopwatch.StartNew();

    public StudyViewModel(AppSession appSession, StudySessionService sessionService, DeckService decks, TtsService tts, SoundService sound)
    {
        _appSession = appSession;
        _sessionService = sessionService;
        _decks = decks;
        _tts = tts;
        _sound = sound;

        Modes = new List<StudyModeOption>
        {
            new(ReviewMode.Cards, "Картки", "🃏", "Самооцінка", "Згадайте переклад і оцініть себе: Знову / Важко / Добре / Легко."),
            new(ReviewMode.Typing, "Введення", "⌨️", "Письмова відповідь", "Напишіть переклад українською. Допускаються дрібні помилки."),
            new(ReviewMode.Choice, "Вибір", "🔤", "4 варіанти", "Оберіть правильний переклад з-поміж варіантів (клавіші 1–4)."),
            new(ReviewMode.Listening, "Зі слуху", "🎧", "Аудіювання", "Прослухайте слово та оберіть переклад (клавіші 1–4)."),
            new(ReviewMode.Preview, "Навчання наперед", "👀", "Без зміни розкладу", "Перегляньте майбутні картки без впливу на розклад і статистику."),
        };
        SelectedMode = Modes[0];
        SelectedDeck = new DeckOption(null, "Усі колоди", "en");
    }

    public IReadOnlyList<StudyModeOption> Modes { get; }
    public ObservableCollection<DeckOption> Decks { get; } = new();
    public ObservableCollection<OptionItem> Options { get; } = new();

    [ObservableProperty] private StudyModeOption? _selectedMode;
    [ObservableProperty] private DeckOption? _selectedDeck;
    [ObservableProperty] private bool _isStudying;
    [ObservableProperty] private bool _isSummary;
    [ObservableProperty] private bool _awaitingContinue;
    [ObservableProperty] private bool _isRevealed;
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private string _message = string.Empty;

    // Поточна картка
    [ObservableProperty] private string _word = string.Empty;
    [ObservableProperty] private string _transcription = string.Empty;
    [ObservableProperty] private string _partOfSpeech = string.Empty;
    [ObservableProperty] private string _example = string.Empty;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private string _remainingText = string.Empty;
    [ObservableProperty] private string _typingInput = string.Empty;

    // Відгук після відповіді
    [ObservableProperty] private string _feedbackTitle = string.Empty;
    [ObservableProperty] private string _feedbackExpected = string.Empty;
    [ObservableProperty] private string _feedbackNotes = string.Empty;
    [ObservableProperty] private bool _feedbackIsCorrect;

    // Підсумок сесії
    [ObservableProperty] private string _summaryTitle = "Сесію завершено!";
    [ObservableProperty] private string _summaryStats = string.Empty;
    [ObservableProperty] private string _summaryXp = string.Empty;
    [ObservableProperty] private string _summaryUnlocked = string.Empty;
    [ObservableProperty] private string _summaryLevel = string.Empty;

    public ReviewMode Mode => SelectedMode?.Mode ?? ReviewMode.Cards;
    public bool IsCardMode => Mode is ReviewMode.Cards or ReviewMode.Preview;
    public bool IsPreview => Mode == ReviewMode.Preview;
    public bool IsTypingMode => Mode == ReviewMode.Typing;
    public bool IsChoiceMode => Mode is ReviewMode.Choice or ReviewMode.Listening;
    public bool IsListening => Mode == ReviewMode.Listening;
    public bool IsSelfGrade => Mode is ReviewMode.Cards or ReviewMode.Preview;
    public bool ShowSetup => !IsStudying && !IsSummary;
    public bool ShowOptions => IsStudying && !AwaitingContinue && IsChoiceMode;
    public bool ShowTyping => IsStudying && !AwaitingContinue && IsTypingMode;
    public bool ShowListenButton => IsStudying && IsListening;
    public bool ShowRevealButton => IsStudying && !AwaitingContinue && IsSelfGrade && !IsRevealed;
    public bool ShowGradeButtons => IsStudying && !AwaitingContinue && IsSelfGrade && IsRevealed;
    public bool ShowHardEasy => ShowGradeButtons && !IsPreview;
    public bool ShowAgainGood => ShowGradeButtons;
    public bool ShowFeedback => IsStudying && AwaitingContinue;
    public bool ShowUndo => IsStudying && CanUndo;
    public bool ShowInterrupt => IsStudying;
    public bool ShowPreviewBanner => IsPreview;
    public string SelectedModeDescription => SelectedMode?.Hint ?? string.Empty;
    public string ModeTitle => SelectedMode?.Title ?? string.Empty;
    public string PreviewNotice => PreviewNoticeText;

    public void OnActivated()
    {
        _appSession.Reload();
        if (!IsStudying) RefreshDecks();
        if (IsSummary) { /* підсумок лишається до дії користувача */ }
    }

    private void RefreshDecks()
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        var keep = SelectedDeck;
        Decks.Clear();
        Decks.Add(new DeckOption(null, "Усі колоди", "en"));
        foreach (var d in _decks.GetDecks(profile.Id))
            Decks.Add(new DeckOption(d.Id, d.Name, d.SourceLang));
        SelectedDeck = Decks.FirstOrDefault(d => d.Id == keep?.Id) ?? Decks[0];
    }

    partial void OnSelectedModeChanged(StudyModeOption? value) => RaiseAllState();

    partial void OnSelectedDeckChanged(DeckOption? value) => OnPropertyChanged(nameof(SelectedModeDescription));

    private void RaiseAllState()
    {
        CanUndo = IsStudying && (_session?.CanUndo ?? false);
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsCardMode));
        OnPropertyChanged(nameof(IsPreview));
        OnPropertyChanged(nameof(IsTypingMode));
        OnPropertyChanged(nameof(IsChoiceMode));
        OnPropertyChanged(nameof(IsListening));
        OnPropertyChanged(nameof(IsSelfGrade));
        OnPropertyChanged(nameof(ShowSetup));
        OnPropertyChanged(nameof(ShowOptions));
        OnPropertyChanged(nameof(ShowTyping));
        OnPropertyChanged(nameof(ShowListenButton));
        OnPropertyChanged(nameof(ShowRevealButton));
        OnPropertyChanged(nameof(ShowGradeButtons));
        OnPropertyChanged(nameof(ShowHardEasy));
        OnPropertyChanged(nameof(ShowAgainGood));
        OnPropertyChanged(nameof(ShowFeedback));
        OnPropertyChanged(nameof(ShowUndo));
        OnPropertyChanged(nameof(ShowInterrupt));
        OnPropertyChanged(nameof(ShowPreviewBanner));
        OnPropertyChanged(nameof(SelectedModeDescription));
        OnPropertyChanged(nameof(ModeTitle));
        UndoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Швидкий старт із головної сторінки: усі колоди, режим «Картки».</summary>
    public void QuickStart()
    {
        if (IsStudying) return;
        if (Modes.Count > 0) SelectedMode = Modes[0];
        if (Decks.Count == 0) RefreshDecks();
        if (Decks.Count > 0) SelectedDeck = Decks[0];
        StartSession();
    }

    [RelayCommand]
    private void Start()
    {
        if (IsSummary) { IsSummary = false; }
        StartSession();
    }

    private void StartSession()
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        if (Decks.Count == 0) RefreshDecks();
        try
        {
            var session = _sessionService.CreateSession(profile, SelectedDeck?.Id, Mode);
            if (session.QueueCount == 0)
            {
                _session = null;
                Message = Mode == ReviewMode.Preview
                    ? "Немає карток для перегляду. Додайте картки до колод."
                    : "На сьогодні немає карток для навчання: або все вивчено, або досягнуто денних лімітів. Додайте нові картки або змініть ліміти в налаштуваннях.";
                RaiseAllState();
                return;
            }
            _session = session;
            Message = string.Empty;
            IsSummary = false;
            IsStudying = true;
            AwaitingContinue = false;
            IsRevealed = false;
            LoadCurrentCard();
        }
        catch (Exception ex)
        {
            Message = ex.Message;
            _session = null;
            IsStudying = false;
            RaiseAllState();
        }
    }

    private void LoadCurrentCard()
    {
        var entry = _session?.Current;
        if (_session is null) return;
        if (entry is null)
        {
            FinishSession();
            return;
        }

        Word = entry.Card.Word;
        Transcription = entry.Card.Transcription;
        PartOfSpeech = entry.Card.PartOfSpeech;
        Example = entry.Card.Example;
        TypingInput = string.Empty;
        AwaitingContinue = false;
        IsRevealed = false;
        Options.Clear();
        if (IsChoiceMode)
        {
            var options = _session.GetOptions();
            for (var i = 0; i < options.Count; i++) Options.Add(new OptionItem(i, options[i]));
        }
        _cardShownAt = Stopwatch.StartNew();
        UpdateProgress();
        if (IsListening) SpeakCurrent();
        RaiseAllState();
    }

    private void UpdateProgress()
    {
        if (_session is null) return;
        ProgressText = $"Картка {_session.Position} з {_session.QueueCount}";
        ProgressValue = _session.QueueCount == 0 ? 0 : Math.Clamp(_session.Position / (double)_session.QueueCount, 0, 1);
        RemainingText = $"Залишилось: {Pluralizer.Cards(_session.RemainingCards)}";
    }

    private int ElapsedMs() => (int)Math.Min(int.MaxValue, _cardShownAt.ElapsedMilliseconds);

    [RelayCommand]
    private void Reveal()
    {
        if (_session is null || !IsStudying || AwaitingContinue || !IsSelfGrade || IsRevealed) return;
        _session.Reveal();
        IsRevealed = true;
        RaiseAllState();
    }

    [RelayCommand] private void GradeAgain() => SubmitGrade(Grade.Again);
    [RelayCommand] private void GradeHard() => SubmitGrade(Grade.Hard);
    [RelayCommand] private void GradeGood() => SubmitGrade(Grade.Good);
    [RelayCommand] private void GradeEasy() => SubmitGrade(Grade.Easy);

    private void SubmitGrade(Grade grade)
    {
        if (_session is null || !IsStudying || AwaitingContinue || !IsSelfGrade || !IsRevealed) return;
        if (IsPreview && grade is Grade.Hard or Grade.Easy) return;
        try
        {
            ApplyResult(_session.Submit(grade, ElapsedMs()));
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    [RelayCommand]
    private void SubmitTyping()
    {
        if (_session is null || !IsStudying || AwaitingContinue || !IsTypingMode) return;
        if (string.IsNullOrWhiteSpace(TypingInput)) return;
        try
        {
            ApplyResult(_session.SubmitTyping(TypingInput, ElapsedMs()));
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    public void ChooseOption(int index)
    {
        if (_session is null || !IsStudying || AwaitingContinue || !IsChoiceMode) return;
        if (index < 0 || index >= Options.Count) return;
        try
        {
            ApplyResult(_session.SubmitChoice(Options[index].Index, ElapsedMs()));
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    [RelayCommand]
    private void Choose(OptionItem? option)
    {
        if (option is not null) ChooseOption(option.Index);
    }

    private void ApplyResult(GradeResult r)
    {
        if (_session is null) return;
        var mode = _session.Mode;
        AwaitingContinue = true;
        if (IsSelfGrade)
        {
            FeedbackTitle = r.Grade switch
            {
                Grade.Again => "Повторимо ще",
                Grade.Hard => "Важко",
                Grade.Good => "Добре!",
                Grade.Easy => "Легко!",
                _ => string.Empty,
            };
            FeedbackExpected = $"Переклад: {r.ExpectedAnswer}";
            FeedbackIsCorrect = r.Correct;
        }
        else
        {
            FeedbackTitle = r.Correct ? "Правильно!" : "Помилка";
            FeedbackExpected = r.Correct ? r.ExpectedAnswer : $"Правильна відповідь: {r.ExpectedAnswer}";
            FeedbackIsCorrect = r.Correct;
        }

        var notes = new StringBuilder();
        if (mode == ReviewMode.Preview)
        {
            notes.Append("Режим перегляду: розклад, статистика та XP не змінилися.");
        }
        else
        {
            if (r.XpAwarded > 0) notes.Append($"+{r.XpAwarded} XP");
            if (r.DailyGoalBonus > 0) notes.Append(notes.Length > 0 ? " · " : string.Empty).Append($"+{r.DailyGoalBonus} XP за денну ціль");
            if (r.NewlyLearned) notes.Append(notes.Length > 0 ? "\n" : string.Empty).Append("🎉 Нове слово вивчено!");
            if (r.DailyGoalCompleted) notes.Append(notes.Length > 0 ? "\n" : string.Empty).Append("🎯 Денну ціль виконано!");
            if (r.XpAwarded == 0 && r.DailyGoalBonus == 0 && r.Correct && !r.NewlyLearned)
                notes.Append(notes.Length > 0 ? "\n" : string.Empty).Append("XP не нараховано: повторний показ картки або надто швидка відповідь.");
            if (r.Requeued) notes.Append(notes.Length > 0 ? "\n" : string.Empty).Append("🔁 Картку буде показано ще раз у цій сесії.");
            if (r.NewlyUnlocked.Count > 0)
                notes.Append(notes.Length > 0 ? "\n" : string.Empty).Append("🏅 Досягнення: " + string.Join(", ", r.NewlyUnlocked.Select(a => a.Name)));
        }
        FeedbackNotes = notes.ToString();

        if (r.Correct) _sound.Correct(); else _sound.Wrong();
        _appSession.Reload();
        UpdateProgress();
        RaiseAllState();
    }

    [RelayCommand]
    private void Next()
    {
        if (_session is null || !IsStudying || !AwaitingContinue) return;
        AwaitingContinue = false;
        if (_session.IsFinished)
        {
            FinishSession();
            return;
        }
        LoadCurrentCard();
    }

    private void FinishSession()
    {
        if (_session is null) return;
        try
        {
            var res = _session.Finish();
            SummaryTitle = res.Mode == ReviewMode.Preview ? "Перегляд завершено!" : "Сесію завершено!";
            var accuracy = res.TotalAnswers == 0 ? 0 : res.CorrectAnswers * 100.0 / res.TotalAnswers;
            SummaryStats = $"Вивчено карток: {res.CardsStudied}\nВідповідей: {res.TotalAnswers} · правильних: {res.CorrectAnswers} · точність: {accuracy:0}%\nТривалість: {res.DurationSec} с";
            SummaryXp = res.Mode == ReviewMode.Preview ? "XP не нараховано (режим перегляду)" : $"+{res.XpEarned} XP за сесію";
            SummaryLevel = $"Рівень {res.Level} · {res.TotalXp} XP";
            SummaryUnlocked = res.NewlyUnlocked.Count > 0
                ? "🏅 Нові досягнення: " + string.Join(", ", res.NewlyUnlocked.Select(a => $"{a.Icon} {a.Name}"))
                : "Нових досягнень немає.";
            _sound.Finish();
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
        _session = null;
        IsStudying = false;
        IsSummary = true;
        AwaitingContinue = false;
        IsRevealed = false;
        _appSession.Reload();
        RaiseAllState();
    }

    [RelayCommand]
    private void Undo()
    {
        if (_session is null || !IsStudying) return;
        try
        {
            var undone = _session.Undo();
            if (undone is null) return;
            AwaitingContinue = false;
            _appSession.Reload();
            LoadCurrentCard();
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    /// <summary>Скидає активну сесію при зміні профілю (щоб не нарахувати XP не тому профілю).</summary>
    public void ResetForProfileSwitch()
    {
        if (!IsStudying) { IsSummary = false; Message = string.Empty; return; }
        _session = null;
        IsStudying = false;
        IsSummary = false;
        AwaitingContinue = false;
        IsRevealed = false;
        Message = string.Empty;
        RaiseAllState();
    }

    [RelayCommand]
    private void Interrupt()
    {
        if (!IsStudying) return;
        _session = null;
        IsStudying = false;
        IsSummary = false;
        AwaitingContinue = false;
        IsRevealed = false;
        Message = "Сесію перервано без збереження результатів.";
        RefreshDecks();
        RaiseAllState();
    }

    [RelayCommand]
    private void BackToSetup()
    {
        IsSummary = false;
        Message = string.Empty;
        RefreshDecks();
        RaiseAllState();
    }

    [RelayCommand]
    private void SpeakAgain() => SpeakCurrent();

    private void SpeakCurrent()
    {
        var entry = _session?.Current;
        if (entry is null) return;
        _tts.Speak(entry.Card.Word, SelectedDeck?.SourceLang ?? "en");
    }
}
