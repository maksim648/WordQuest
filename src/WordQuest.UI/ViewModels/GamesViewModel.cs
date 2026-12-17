using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WordQuest.Application.Services;
using WordQuest.Application.Study;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.UI.Services;

namespace WordQuest.UI.ViewModels;

public enum GameKind { Lightning, Pairs, Survival }

public sealed record GameTypeOption(GameKind Kind, string Title, string Icon, string Description);
public sealed record DifficultyOption(int Value, string Title);
public sealed record RecordItem(string Game, string Difficulty, string BestScore, string Duration, string Date);

public sealed class GameOptionItem
{
    public GameOptionItem(int index, string text)
    {
        Index = index;
        Text = text;
    }
    public int Index { get; }
    public string Text { get; }
    public string Display => $"{Index + 1}. {Text}";
}

public sealed partial class PairTile : ObservableObject
{
    public int Id { get; init; }
    public int PairId { get; init; }
    public string Text { get; init; } = string.Empty;
    public CardWithSchedule Card { get; init; } = null!;
    public bool IsWord { get; init; }
    public bool IsCenter { get; init; }
    [ObservableProperty] private bool _isMatched;
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class GamesViewModel : ObservableObject, IPageViewModel
{
    private readonly AppSession _appSession;
    private readonly MiniGameService _miniGames;
    private readonly GamificationService _gamification;
    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private readonly DispatcherTimer _lightningTimer;
    private readonly DispatcherTimer _pairsRevertTimer;
    private readonly Random _rng = new();

    private readonly List<CardWithSchedule> _pool = new();
    private int _poolIndex;
    private CardWithSchedule? _lastServed;
    private GameKind _currentKind;
    private Stopwatch _elapsed = new();

    // Блискавка
    private int _secondsLeft;
    private int _lightningDuration;
    private int _lightningPenalty;
    private int _lightningScore;
    private int _lightningWrong;
    private int _lightningCombo;
    private int _lightningDifficulty;

    // Пари
    private int _pairsTotal;
    private int _pairsMatched;
    private int _pairsWrong;
    private PairTile? _firstTile;
    private PairTile? _secondTile;
    private bool _pairsChecking;

    // Виживання
    private int _survivalDifficulty;
    private int _survivalLives;
    private int _survivalCorrect;
    private int _survivalWrong;
    private bool _survivalTyping;

    private CardWithSchedule? _currentCard;

    public GamesViewModel(AppSession appSession, MiniGameService miniGames, GamificationService gamification, SettingsService settings, SoundService sound)
    {
        _appSession = appSession;
        _miniGames = miniGames;
        _gamification = gamification;
        _settings = settings;
        _sound = sound;

        GameTypes = new List<GameTypeOption>
        {
            new(GameKind.Lightning, "Блискавка", "⚡", "60 секунд, щоб дати якомога більше правильних відповідей. Правильна відповідь додає очки й збільшує серію, помилка забирає час."),
            new(GameKind.Pairs, "Пари", "🧩", "Відкривайте картки та знаходьте пари «слово — переклад». На полі 4×4 — 8 пар, на полі 5×5 — 12 пар і центральна зірочка."),
            new(GameKind.Survival, "Виживання", "🛡️", "Три життя. Кожні 10 правильних відповідей підвищують складність: більше варіантів, а з 20 правильних — письмове введення."),
        };

        _lightningTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lightningTimer.Tick += OnLightningTick;
        _pairsRevertTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _pairsRevertTimer.Tick += OnPairsRevertTick;

        SelectedGameType = GameTypes[0];
    }

    public IReadOnlyList<GameTypeOption> GameTypes { get; }
    public ObservableCollection<DifficultyOption> Difficulties { get; } = new();
    public ObservableCollection<RecordItem> Records { get; } = new();
    public ObservableCollection<GameOptionItem> Options { get; } = new();
    public ObservableCollection<PairTile> PairsTiles { get; } = new();

    [ObservableProperty] private GameTypeOption? _selectedGameType;
    [ObservableProperty] private DifficultyOption? _selectedDifficulty;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isGameOver;
    [ObservableProperty] private string _message = string.Empty;

    // HUD
    [ObservableProperty] private string _gameTitle = string.Empty;
    [ObservableProperty] private string _hpText = string.Empty;
    [ObservableProperty] private string _scoreText = string.Empty;
    [ObservableProperty] private string _comboText = string.Empty;
    [ObservableProperty] private string _questionWord = string.Empty;
    [ObservableProperty] private string _questionHint = string.Empty;
    [ObservableProperty] private string _feedbackText = string.Empty;
    [ObservableProperty] private string _typingInput = string.Empty;
    [ObservableProperty] private int _pairsSize = 4;

    // Підсумок
    [ObservableProperty] private string _summaryTitle = string.Empty;
    [ObservableProperty] private string _summaryScore = string.Empty;
    [ObservableProperty] private string _summaryXp = string.Empty;
    [ObservableProperty] private string _summaryDetails = string.Empty;
    [ObservableProperty] private string _summaryUnlocked = string.Empty;

    public bool IsHub => !IsPlaying && !IsGameOver;
    public bool IsPairsPlaying => IsPlaying && _currentKind == GameKind.Pairs;
    public bool IsQuizPlaying => IsPlaying && _currentKind != GameKind.Pairs;
    public bool IsSurvivalTyping => IsPlaying && _currentKind == GameKind.Survival && _survivalTyping;
    public bool ShowOptions => IsQuizPlaying && !IsSurvivalTyping;
    public bool ShowTyping => IsSurvivalTyping;
    public bool ShowFinishButton => IsPlaying && _currentKind is GameKind.Pairs or GameKind.Survival;
    public bool IsPairsSelected => SelectedGameType?.Kind == GameKind.Pairs;
    public string SelectedGameDescription => SelectedGameType?.Description ?? string.Empty;
    public string HubHint => IsPairsSelected
        ? "Керування: мишка. Прогрес пари зберігається у розкладі карток із вагою 50%."
        : "Керування: клавіші 1–6 — вибір варіанта, Enter — підтвердити введення, Esc — завершити гру.";

    public void OnActivated()
    {
        _appSession.Reload();
        if (!IsPlaying) RefreshRecords();
        if (Difficulties.Count == 0) RebuildDifficulties();
    }

    partial void OnSelectedGameTypeChanged(GameTypeOption? value)
    {
        RebuildDifficulties();
        OnPropertyChanged(nameof(IsPairsSelected));
        OnPropertyChanged(nameof(SelectedGameDescription));
        OnPropertyChanged(nameof(HubHint));
        Message = string.Empty;
    }

    private void RebuildDifficulties()
    {
        var kind = SelectedGameType?.Kind ?? GameKind.Lightning;
        var previous = SelectedDifficulty?.Value;
        Difficulties.Clear();
        if (kind == GameKind.Pairs)
        {
            Difficulties.Add(new DifficultyOption(4, "4×4 · 8 пар"));
            Difficulties.Add(new DifficultyOption(5, "5×5 · 12 пар"));
        }
        else
        {
            Difficulties.Add(new DifficultyOption(1, "Легка"));
            Difficulties.Add(new DifficultyOption(2, "Середня"));
            Difficulties.Add(new DifficultyOption(3, "Складна"));
        }
        SelectedDifficulty = Difficulties.FirstOrDefault(d => d.Value == previous) ?? Difficulties[0];
    }

    private void RefreshRecords()
    {
        Records.Clear();
        var profile = _appSession.Current;
        if (profile is null) return;
        foreach (var r in _miniGames.GetRecords(profile.Id))
        {
            Records.Add(new RecordItem(
                GameModeName(r.Mode),
                DifficultyName(r.Mode, r.Difficulty),
                r.BestScore.ToString(),
                $"{r.BestDurationSec} с",
                r.AchievedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm")));
        }
    }

    public static string GameModeName(GameMode mode) => mode switch
    {
        GameMode.Lightning => "Блискавка",
        GameMode.Pairs => "Пари",
        GameMode.Survival => "Виживання",
        _ => mode.ToString(),
    };

    public static string DifficultyName(GameMode mode, int difficulty)
    {
        if (mode == GameMode.Pairs) return difficulty switch { 4 => "4×4", 5 => "5×5", _ => difficulty.ToString() };
        return difficulty switch { 1 => "Легка", 2 => "Середня", 3 => "Складна", _ => difficulty.ToString() };
    }

    private void RaiseGameState()
    {
        OnPropertyChanged(nameof(IsHub));
        OnPropertyChanged(nameof(IsPairsPlaying));
        OnPropertyChanged(nameof(IsQuizPlaying));
        OnPropertyChanged(nameof(IsSurvivalTyping));
        OnPropertyChanged(nameof(ShowOptions));
        OnPropertyChanged(nameof(ShowTyping));
        OnPropertyChanged(nameof(ShowFinishButton));
    }

    // ── Запуск гри ──────────────────────────────────────────────────────────

    [RelayCommand]
    private void StartGame()
    {
        var profile = _appSession.Current;
        var option = SelectedGameType;
        if (profile is null || option is null) return;
        var difficulty = SelectedDifficulty?.Value ?? 1;
        var settings = _settings.Get(profile.Id);

        var pool = _miniGames.GetPool(profile, null, 300)
            .Where(c => !string.IsNullOrWhiteSpace(c.Card.Translation))
            .GroupBy(c => c.Card.Id)
            .Select(g => g.First())
            .ToList();

        var needed = option.Kind switch
        {
            GameKind.Pairs => difficulty == 4 ? 8 : 12,
            _ => 2,
        };
        if (pool.Count < needed)
        {
            Message = option.Kind == GameKind.Pairs
                ? $"Для поля {difficulty}×{difficulty} потрібно щонайменше {needed} карток із перекладом. Доступно: {pool.Count}. Додайте картки в колодах."
                : "Для гри потрібно щонайменше 2 картки з непорожнім перекладом. Додайте картки в колодах.";
            return;
        }

        _lightningTimer.Stop();
        _pairsRevertTimer.Stop();
        Message = string.Empty;
        FeedbackText = string.Empty;
        Options.Clear();
        PairsTiles.Clear();
        SummaryTitle = SummaryScore = SummaryXp = SummaryDetails = SummaryUnlocked = string.Empty;
        _pool.Clear();
        _pool.AddRange(pool);
        Shuffle(_pool);
        _poolIndex = 0;
        _lastServed = null;
        _currentCard = null;
        _currentKind = option.Kind;
        _elapsed = Stopwatch.StartNew();

        IsGameOver = false;
        IsPlaying = true;
        GameTitle = $"{option.Icon} {option.Title} · {DifficultyName(ModeOf(option.Kind), difficulty)}";

        switch (option.Kind)
        {
            case GameKind.Lightning:
                StartLightning(difficulty, settings);
                break;
            case GameKind.Pairs:
                StartPairs(difficulty);
                break;
            default:
                StartSurvival(difficulty);
                break;
        }
        RaiseGameState();
    }

    private static GameMode ModeOf(GameKind kind) => kind switch
    {
        GameKind.Lightning => GameMode.Lightning,
        GameKind.Pairs => GameMode.Pairs,
        _ => GameMode.Survival,
    };

    private void Shuffle<T>(IList<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = _rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private CardWithSchedule? NextPoolCard()
    {
        if (_pool.Count == 0) return null;
        if (_poolIndex >= _pool.Count)
        {
            Shuffle(_pool);
            _poolIndex = 0;
            if (_pool.Count > 1 && ReferenceEquals(_pool[0], _lastServed))
                (_pool[0], _pool[^1]) = (_pool[^1], _pool[0]);
        }
        var card = _pool[_poolIndex++];
        _lastServed = card;
        return card;
    }

    private void FillOptions(IReadOnlyList<string> options)
    {
        Options.Clear();
        for (var i = 0; i < options.Count; i++) Options.Add(new GameOptionItem(i, options[i]));
    }

    private void ApplyGameSrs(CardWithSchedule card, Grade grade)
    {
        var profile = _appSession.Current;
        if (profile is null) return;
        try { _miniGames.ApplyGameResult(profile, card, grade); }
        catch { /* гра не повинна падати через розклад */ }
    }

    // ── Блискавка ───────────────────────────────────────────────────────────

    private void StartLightning(int difficulty, AppSettings settings)
    {
        _lightningDuration = settings.LightningDurationSec;
        _secondsLeft = _lightningDuration;
        _lightningPenalty = settings.LightningPenaltySec;
        _lightningScore = 0;
        _lightningWrong = 0;
        _lightningCombo = 0;
        _lightningDifficulty = difficulty;
        NextLightningQuestion();
        UpdateHud();
        _lightningTimer.Start();
    }

    private void NextLightningQuestion()
    {
        var card = NextPoolCard();
        if (card is null) { EndLightning(); return; }
        _currentCard = card;
        var optionCount = _lightningDifficulty >= 3 ? 5 : 4;
        var options = ChoiceOptions.Build(card.Card.Translation, _pool.Select(c => c.Card.Translation), optionCount);
        FillOptions(options);
        QuestionWord = card.Card.Word;
        QuestionHint = "Оберіть правильний переклад";
    }

    private void OnLightningTick(object? sender, EventArgs e)
    {
        if (!IsPlaying || _currentKind != GameKind.Lightning)
        {
            _lightningTimer.Stop();
            return;
        }
        _secondsLeft = Math.Max(0, _secondsLeft - 1);
        UpdateHud();
        if (_secondsLeft <= 0) EndLightning();
    }

    private void HandleLightningAnswer(int index)
    {
        if (_currentCard is null || index < 0 || index >= Options.Count) return;
        var correct = AnswerChecker.IsChoiceCorrect(_currentCard.Card.Translation, Options[index].Text);
        ApplyGameSrs(_currentCard, correct ? Grade.Good : Grade.Again);
        if (correct)
        {
            _lightningCombo++;
            var points = 1 + _lightningCombo / 5;
            _lightningScore += points;
            FeedbackText = $"✔ {_currentCard.Card.Word} — {_currentCard.Card.Translation} · +{points}";
            _sound.Correct();
        }
        else
        {
            _lightningCombo = 0;
            _lightningWrong++;
            _secondsLeft = Math.Max(0, _secondsLeft - _lightningPenalty);
            FeedbackText = $"✘ Правильно: {_currentCard.Card.Translation} · −{_lightningPenalty} с";
            _sound.Wrong();
        }
        UpdateHud();
        if (_secondsLeft <= 0) { EndLightning(); return; }
        NextLightningQuestion();
    }

    private void EndLightning()
    {
        if (!IsPlaying || _currentKind != GameKind.Lightning) return;
        _lightningTimer.Stop();
        var duration = Math.Max(1, _lightningDuration - _secondsLeft);
        CompleteGame(GameMode.Lightning, _lightningDifficulty, _lightningScore, _lightningWrong, duration, isWin: false);
    }

    // ── Пари ────────────────────────────────────────────────────────────────

    private void StartPairs(int size)
    {
        PairsSize = size;
        _pairsRevertTimer.Stop();
        _firstTile = null;
        _secondTile = null;
        _pairsChecking = false;
        _pairsWrong = 0;
        _pairsMatched = 0;
        _pairsTotal = size == 4 ? 8 : 12;
        PairsTiles.Clear();

        var tiles = new List<PairTile>();
        var id = 0;
        for (var i = 0; i < _pairsTotal && i < _pool.Count; i++)
        {
            var card = _pool[i];
            tiles.Add(new PairTile { Id = id++, PairId = i + 1, Text = card.Card.Word, Card = card, IsWord = true });
            tiles.Add(new PairTile { Id = id++, PairId = i + 1, Text = card.Card.Translation, Card = card, IsWord = false });
        }
        Shuffle(tiles);
        if (size == 5)
        {
            // 25 клітинок: 12 пар + центральна декоративна зірочка.
            tiles.Insert(tiles.Count / 2, new PairTile { Id = -1, PairId = -1, Text = "★", IsCenter = true, Card = _pool[0] });
        }
        foreach (var t in tiles) PairsTiles.Add(t);
        QuestionWord = "Знайдіть пари";
        QuestionHint = "Слово → переклад";
        UpdateHud();
    }

    [RelayCommand]
    private void ClickTile(PairTile? tile)
    {
        if (tile is null || !IsPlaying || _currentKind != GameKind.Pairs || _pairsChecking) return;
        if (tile.IsCenter || tile.IsMatched) return;

        if (_firstTile is null)
        {
            _firstTile = tile;
            tile.IsSelected = true;
            return;
        }
        if (ReferenceEquals(_firstTile, tile))
        {
            _firstTile.IsSelected = false;
            _firstTile = null;
            return;
        }
        if (tile.IsSelected) return;

        _secondTile = tile;
        tile.IsSelected = true;

        if (_firstTile.PairId == tile.PairId)
        {
            var first = _firstTile;
            _firstTile = null;
            _secondTile = null;
            first.IsSelected = false;
            tile.IsSelected = false;
            first.IsMatched = true;
            tile.IsMatched = true;
            _pairsMatched++;
            ApplyGameSrs(first.Card, Grade.Good);
            _sound.Correct();
            FeedbackText = $"✔ Пара: {first.Card.Card.Word} — {first.Card.Card.Translation}";
            UpdateHud();
            if (_pairsMatched >= _pairsTotal) EndPairs(won: true);
        }
        else
        {
            _pairsWrong++;
            _pairsChecking = true;
            ApplyGameSrs(_firstTile.Card, Grade.Again);
            _sound.Wrong();
            FeedbackText = $"✘ Не збігається: {_firstTile.Text} і {tile.Text}";
            UpdateHud();
            _pairsRevertTimer.Stop();
            _pairsRevertTimer.Start();
        }
    }

    private void OnPairsRevertTick(object? sender, EventArgs e)
    {
        _pairsRevertTimer.Stop();
        if (_firstTile is not null) _firstTile.IsSelected = false;
        if (_secondTile is not null) _secondTile.IsSelected = false;
        _firstTile = null;
        _secondTile = null;
        _pairsChecking = false;
    }

    private void EndPairs(bool won)
    {
        if (!IsPlaying || _currentKind != GameKind.Pairs) return;
        _pairsRevertTimer.Stop();
        _firstTile = null;
        _secondTile = null;
        _pairsChecking = false;
        var duration = (int)Math.Max(1, Math.Round(_elapsed.Elapsed.TotalSeconds));
        CompleteGame(GameMode.Pairs, PairsSize, _pairsMatched, _pairsWrong, duration, isWin: won);
    }

    // ── Виживання ───────────────────────────────────────────────────────────

    private void StartSurvival(int difficulty)
    {
        _survivalDifficulty = difficulty;
        _survivalLives = 3;
        _survivalCorrect = 0;
        _survivalWrong = 0;
        _survivalTyping = false;
        NextSurvivalQuestion();
    }

    private static int BaseSurvivalOptions(int difficulty) => difficulty >= 3 ? 5 : 4;

    private void NextSurvivalQuestion()
    {
        var card = NextPoolCard();
        if (card is null) { EndSurvival(); return; }
        _currentCard = card;
        _survivalTyping = _survivalCorrect >= 20;
        Options.Clear();
        if (_survivalTyping)
        {
            TypingInput = string.Empty;
            QuestionWord = card.Card.Word;
            QuestionHint = "Напишіть переклад українською";
        }
        else
        {
            var count = Math.Min(8, BaseSurvivalOptions(_survivalDifficulty) + _survivalCorrect / 10);
            var options = ChoiceOptions.Build(card.Card.Translation, _pool.Select(c => c.Card.Translation), count);
            FillOptions(options);
            QuestionWord = card.Card.Word;
            QuestionHint = "Оберіть правильний переклад";
        }
        UpdateHud();
        RaiseGameState();
    }

    private void HandleSurvivalAnswer(bool correct)
    {
        if (_currentCard is null) return;
        ApplyGameSrs(_currentCard, correct ? Grade.Good : Grade.Again);
        if (correct)
        {
            _survivalCorrect++;
            _sound.Correct();
            FeedbackText = _survivalCorrect % 10 == 0
                ? $"✔ Правильно! Складність підвищено (правильних: {_survivalCorrect})."
                : "✔ Правильно!";
            NextSurvivalQuestion();
        }
        else
        {
            _survivalLives--;
            _survivalWrong++;
            _sound.Wrong();
            FeedbackText = $"✘ Правильно: {_currentCard.Card.Translation}";
            if (_survivalLives <= 0) { EndSurvival(); return; }
            NextSurvivalQuestion();
        }
    }

    [RelayCommand]
    private void SubmitSurvivalTyping()
    {
        if (!IsPlaying || _currentKind != GameKind.Survival || !_survivalTyping || _currentCard is null) return;
        if (string.IsNullOrWhiteSpace(TypingInput)) return;
        HandleSurvivalAnswer(AnswerChecker.IsTypingCorrect(_currentCard.Card.Translation, TypingInput));
    }

    private void EndSurvival()
    {
        if (!IsPlaying || _currentKind != GameKind.Survival) return;
        var duration = (int)Math.Max(1, Math.Round(_elapsed.Elapsed.TotalSeconds));
        CompleteGame(GameMode.Survival, _survivalDifficulty, _survivalCorrect, _survivalWrong, duration, isWin: false);
    }

    // ── Спільне ─────────────────────────────────────────────────────────────

    /// <summary>Вибір варіанта з клавіатури або кнопкою (індекс з нуля).</summary>
    public void SelectOption(int index)
    {
        if (!IsPlaying || _currentKind == GameKind.Pairs) return;
        if (_currentKind == GameKind.Lightning)
        {
            HandleLightningAnswer(index);
            return;
        }
        if (_survivalTyping || _currentCard is null || index < 0 || index >= Options.Count) return;
        HandleSurvivalAnswer(AnswerChecker.IsChoiceCorrect(_currentCard.Card.Translation, Options[index].Text));
    }

    [RelayCommand]
    private void Choose(GameOptionItem? option)
    {
        if (option is not null) SelectOption(option.Index);
    }

    [RelayCommand]
    private void GiveUp()
    {
        if (!IsPlaying) return;
        switch (_currentKind)
        {
            case GameKind.Lightning: EndLightning(); break;
            case GameKind.Pairs: EndPairs(won: false); break;
            default: EndSurvival(); break;
        }
    }

    /// <summary>Esc під час гри.</summary>
    public void Escape()
    {
        if (IsPlaying) GiveUp();
    }

    private void UpdateHud()
    {
        switch (_currentKind)
        {
            case GameKind.Lightning:
                HpText = $"⏱ {_secondsLeft} с";
                ScoreText = $"Очки: {_lightningScore}";
                ComboText = $"Серія: {_lightningCombo} · множник ×{1 + _lightningCombo / 5}";
                break;
            case GameKind.Pairs:
                HpText = $"Пари: {_pairsMatched} / {_pairsTotal}";
                ScoreText = $"Помилки: {_pairsWrong}";
                ComboText = $"Поле {PairsSize}×{PairsSize}";
                break;
            default:
                HpText = string.Concat(Enumerable.Repeat("❤", Math.Max(0, _survivalLives))) + string.Concat(Enumerable.Repeat("🤍", Math.Max(0, 3 - _survivalLives)));
                ScoreText = $"Правильних: {_survivalCorrect}";
                var level = 1 + _survivalCorrect / 10;
                var modeText = _survivalTyping ? "введення тексту" : $"{Options.Count} варіантів";
                ComboText = $"Складність: {level} · {modeText}";
                break;
        }
    }

    private void CompleteGame(GameMode mode, int difficulty, int score, int wrongAttempts, int durationSec, bool isWin)
    {
        _lightningTimer.Stop();
        _pairsRevertTimer.Stop();
        try
        {
            _appSession.Reload();
            var profile = _appSession.Current;
            if (profile is null) return;
            var reward = _gamification.RegisterGame(profile, mode, difficulty, score, wrongAttempts, durationSec, isWin);
            _appSession.Reload();

            SummaryTitle = reward.IsWin ? $"{GameTitle.Split('·')[0].Trim()} — перемога!" : "Гру завершено";
            SummaryScore = $"Результат: {score}";
            SummaryXp = reward.GamificationEnabled ? $"+{reward.XpAwarded} XP" : "Гейміфікацію вимкнено — XP не нараховано";
            var details = reward.IsWin ? "✔ Перемога" : "Поразка";
            if (reward.IsNewRecord) details += " · 🏆 Новий рекорд!";
            if (reward.GamificationEnabled) details += $" · Усього XP: {reward.TotalXp}";
            SummaryDetails = details;
            SummaryUnlocked = reward.NewlyUnlocked.Count > 0
                ? "🏅 Досягнення: " + string.Join(", ", reward.NewlyUnlocked.Select(a => $"{a.Icon} {a.Name}"))
                : "Нових досягнень немає.";
            _sound.Finish();
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
        finally
        {
            IsPlaying = false;
            IsGameOver = true;
            Options.Clear();
            FeedbackText = string.Empty;
            RefreshRecords();
            RaiseGameState();
        }
    }

    /// <summary>Перериває активну гру при зміні профілю без запису результатів.</summary>
    public void ResetForProfileSwitch()
    {
        if (!IsPlaying && !IsGameOver) { Message = string.Empty; return; }
        _lightningTimer.Stop();
        _pairsRevertTimer.Stop();
        IsPlaying = false;
        IsGameOver = false;
        Message = string.Empty;
        FeedbackText = string.Empty;
        Options.Clear();
        RaiseGameState();
    }

    [RelayCommand]
    private void BackToHub()
    {
        IsGameOver = false;
        IsPlaying = false;
        Message = string.Empty;
        RefreshRecords();
        RaiseGameState();
    }
}
