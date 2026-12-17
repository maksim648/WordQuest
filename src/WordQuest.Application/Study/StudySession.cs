using WordQuest.Application.Abstractions;
using WordQuest.Application.Services;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.Domain.Scheduling;

namespace WordQuest.Application.Study;

public sealed record GradeResult(
    bool Correct,
    Grade Grade,
    int XpAwarded,
    int DailyGoalBonus,
    bool DailyGoalCompleted,
    bool NewlyLearned,
    bool Requeued,
    string ExpectedAnswer,
    IReadOnlyList<AchievementDefinition> NewlyUnlocked,
    bool IsSessionFinished,
    bool CanUndo)
{
    public int TotalXpAwarded => XpAwarded + DailyGoalBonus;
}

public sealed record UndoResult(int CardId, long TotalXp, int Crystals);

public sealed record SessionFinishResult(
    ReviewMode Mode,
    int CardsStudied,
    int TotalAnswers,
    int CorrectAnswers,
    int DurationSec,
    int XpEarned,
    IReadOnlyList<AchievementDefinition> NewlyUnlocked,
    long TotalXp,
    int Level)
{
    public double Accuracy => TotalAnswers == 0 ? 0 : CorrectAnswers / (double)TotalAnswers;
}

/// <summary>Одна сесія навчання: черга, оцінювання, повторні покази, скасування останньої оцінки.</summary>
public sealed class StudySession
{
    /// <summary>Максимум показів тієї самої картки за сесію (захист від нескінченного циклу та накрутки XP).</summary>
    public const int MaxAppearancesPerCard = 3;

    private readonly List<StudyCard> _queue;
    private readonly List<string> _translationPool;
    private readonly ICardRepository _cards;
    private readonly IReviewLogRepository _logs;
    private readonly IDailyStatsRepository _dailyStats;
    private readonly IProfileMetricRepository _metrics;
    private readonly IAchievementRepository _achievementRepo;
    private readonly IProfileRepository _profiles;
    private readonly ISourceRepository _sources;
    private readonly SettingsService _settings;
    private readonly GamificationService _gamification;
    private readonly ISchedulingAlgorithm _algorithm;
    private readonly IClock _clock;
    private readonly Dictionary<int, int> _appearances = new();
    private readonly HashSet<int> _definedCards = new();

    private int _index;
    private UndoSnapshot? _undo;
    private bool _finishRecorded;
    private SessionFinishResult? _finishResult;
    private IReadOnlyList<string>? _currentOptions;

    internal StudySession(
        Profile profile,
        int? deckId,
        ReviewMode mode,
        List<CardWithSchedule> items,
        List<string> translationPool,
        ICardRepository cards,
        IReviewLogRepository logs,
        IDailyStatsRepository dailyStats,
        IProfileMetricRepository metrics,
        IAchievementRepository achievementRepo,
        IProfileRepository profiles,
        ISourceRepository sources,
        SettingsService settings,
        GamificationService gamification,
        ISchedulingAlgorithm algorithm,
        IClock clock)
    {
        Profile = profile;
        DeckId = deckId;
        Mode = mode;
        _cards = cards;
        _logs = logs;
        _dailyStats = dailyStats;
        _metrics = metrics;
        _achievementRepo = achievementRepo;
        _profiles = profiles;
        _sources = sources;
        _settings = settings;
        _gamification = gamification;
        _algorithm = algorithm;
        _clock = clock;
        StartedAt = clock.Now;
        _translationPool = translationPool;
        _queue = items.Select((it, i) => new StudyCard(it, i + 1)).ToList();
        UniqueCardsPlanned = items.Select(i => i.Card.Id).Distinct().Count();
    }

    public Profile Profile { get; }
    public int? DeckId { get; }
    public ReviewMode Mode { get; }
    public DateTimeOffset StartedAt { get; }
    public int UniqueCardsPlanned { get; }

    public int XpEarned { get; private set; }
    public int TotalAnswers { get; private set; }
    public int CorrectAnswers { get; private set; }
    public int UniqueCardsCompleted { get; private set; }

    public bool IsRevealed { get; private set; }
    public bool IsFinished => _index >= _queue.Count;
    public bool CanUndo => _undo is not null && !_finishRecorded;
    public StudyCard? Current => _index < _queue.Count ? _queue[_index] : null;
    public int Position => Math.Min(_index + 1, _queue.Count);
    public int QueueCount => _queue.Count;
    public int RemainingCards => Math.Max(0, _queue.Count - _index);

    public void Reveal() => IsRevealed = true;

    /// <summary>Варіанти відповіді для поточного слова (режими «Вибір» і «Зі слуху»).</summary>
    public IReadOnlyList<string> GetOptions()
    {
        var entry = RequireCurrent();
        if (Mode is not (ReviewMode.Choice or ReviewMode.Listening))
            throw new InvalidOperationException("Цей режим не передбачає варіантів відповіді.");
        if (_currentOptions is not null) return _currentOptions;
        var pool = new List<string>(_translationPool);
        _currentOptions = ChoiceOptions.Build(entry.Card.Translation, pool, 4);
        return _currentOptions;
    }

    /// <summary>Самооцінка в режимі карток або навчання наперед.</summary>
    public GradeResult Submit(Grade grade, int responseMs)
    {
        if (Mode is not (ReviewMode.Cards or ReviewMode.Preview))
            throw new InvalidOperationException("У цьому режимі оцінка визначається автоматично.");
        return ApplyGrade(grade, responseMs);
    }

    /// <summary>Введення відповіді з тексту (FR-10): правильна — «Добре», помилка — «Не знаю».</summary>
    public GradeResult SubmitTyping(string input, int responseMs)
    {
        if (Mode != ReviewMode.Typing) throw new InvalidOperationException("Режим не передбачає введення тексту.");
        var entry = RequireCurrent();
        var correct = AnswerChecker.IsTypingCorrect(entry.Card.Translation, input);
        return ApplyGrade(correct ? Grade.Good : Grade.Again, responseMs);
    }

    /// <summary>Вибір варіанта (FR-11): правильний — «Добре», хибний — «Не знаю».</summary>
    public GradeResult SubmitChoice(int optionIndex, int responseMs)
    {
        if (Mode is not (ReviewMode.Choice or ReviewMode.Listening))
            throw new InvalidOperationException("Режим не передбачає вибір варіанта.");
        var entry = RequireCurrent();
        var options = GetOptions();
        var picked = optionIndex >= 0 && optionIndex < options.Count ? options[optionIndex] : null;
        var correct = AnswerChecker.IsChoiceCorrect(entry.Card.Translation, picked);
        return ApplyGrade(correct ? Grade.Good : Grade.Again, responseMs);
    }

    /// <summary>Скасувати останню оцінку (FR-14): розклад, журнал, статистика, XP і досягнення повертаються назад.</summary>
    public UndoResult? Undo()
    {
        if (_undo is null || _finishRecorded) return null;
        var snap = _undo;
        _undo = null;

        if (snap.Requeued && _queue.Count > snap.QueueCount) _queue.RemoveAt(_queue.Count - 1);
        _index = snap.Index;

        RestoreSchedule(snap.Entry.Schedule, snap.Schedule);
        _cards.SaveSchedule(snap.Entry.Schedule);
        if (snap.LogId is long logId) _logs.Delete(logId);

        if (snap.StatsBefore is not null)
            _dailyStats.Save(snap.StatsBefore);
        else
            _dailyStats.Delete(Profile.Id, snap.StudyDay);

        _metrics.ReplaceAll(Profile.Id, snap.MetricsBefore);

        var currentUnlocked = _achievementRepo.GetUnlocked(Profile.Id).Select(u => u.AchievementId).ToHashSet();
        foreach (var id in currentUnlocked.Except(snap.UnlockedBefore)) _achievementRepo.Lock(Profile.Id, id);

        snap.ProfileBefore.Restore(Profile);
        _profiles.Update(Profile);

        _appearances[snap.Entry.Card.Id] = snap.AppearancesBefore;
        if (snap.AppearancesBefore == 0) _appearances.Remove(snap.Entry.Card.Id);
        _definedCards.Remove(snap.Entry.Card.Id);

        XpEarned = snap.XpEarnedBefore;
        TotalAnswers = snap.TotalAnswersBefore;
        CorrectAnswers = snap.CorrectAnswersBefore;
        UniqueCardsCompleted = snap.UniqueCardsCompletedBefore;
        IsRevealed = false;
        _currentOptions = null;
        return new UndoResult(snap.Entry.Card.Id, Profile.Xp, Profile.Crystals);
    }

    /// <summary>Завершити сесію: облік часу, бездоганних сесій, нічних/ранкових сесій тощо.</summary>
    public SessionFinishResult Finish()
    {
        if (_finishResult is not null) return _finishResult;
        if (!IsFinished) throw new InvalidOperationException("Сесія ще не завершена.");

        var now = _clock.Now;
        var duration = Math.Max(1, (int)Math.Round((now - StartedAt).TotalSeconds, MidpointRounding.AwayFromZero));
        var studied = _queue.Select(q => q.Card.Id).Distinct().Count();

        var reward = _gamification.RegisterSessionCompleted(Profile, new SessionSummaryInput(
            Mode, TotalAnswers, CorrectAnswers, duration, studied, XpEarned));

        _finishRecorded = true;
        _undo = null;
        _finishResult = new SessionFinishResult(
            Mode, studied, TotalAnswers, CorrectAnswers, duration, XpEarned,
            reward.NewlyUnlocked, Profile.Xp, Profile.Level);
        return _finishResult;
    }

    private GradeResult ApplyGrade(Grade requestedGrade, int responseMs)
    {
        var entry = RequireCurrent();
        var now = _clock.Now;
        responseMs = Math.Max(0, responseMs);
        var appearancesBefore = _appearances.GetValueOrDefault(entry.Card.Id);
        var firstAttempt = appearancesBefore == 0;

        var settings = _settings.Get(Profile.Id);
        var scheduling = _settings.GetSchedulingOptions(Profile.Id);
        var studyDay = StudyDayCalculator.GetStudyDay(now, TimeSpan.FromHours(settings.DayStartHour), _clock.TimeZone);
        var statsBeforeRow = _dailyStats.Get(Profile.Id, studyDay);

        var snapshot = new UndoSnapshot
        {
            Index = _index,
            QueueCount = _queue.Count,
            Entry = entry,
            AppearancesBefore = appearancesBefore,
            Schedule = CloneSchedule(entry.Schedule),
            ProfileBefore = ProfileSnapshot.Capture(Profile),
            StudyDay = studyDay,
            StatsBefore = statsBeforeRow is null ? null : CloneStats(statsBeforeRow),
            StatsRowExisted = statsBeforeRow is not null,
            MetricsBefore = _metrics.GetAll(Profile.Id),
            UnlockedBefore = _achievementRepo.GetUnlocked(Profile.Id).Select(u => u.AchievementId).ToHashSet(),
            XpEarnedBefore = XpEarned,
            TotalAnswersBefore = TotalAnswers,
            CorrectAnswersBefore = CorrectAnswers,
            UniqueCardsCompletedBefore = UniqueCardsCompleted,
        };

        var request = BuildRequest(entry, requestedGrade, responseMs, now, scheduling);
        var result = _algorithm.Schedule(request, scheduling);
        var effectiveGrade = result.EffectiveGrade;
        var isPreview = Mode == ReviewMode.Preview;

        var newlyLearned = false;
        if (!isPreview)
        {
            ApplyToSchedule(entry.Schedule, result, now);
            newlyLearned = result.IsNewlyLearned && entry.Schedule.FirstLearnedAt is null;
            if (newlyLearned) entry.Schedule.FirstLearnedAt = now;
            _cards.SaveSchedule(entry.Schedule);
        }

        var correct = XpRules.IsCorrect(effectiveGrade);
        var isBook = entry.Card.SourceId is int sourceId && _sources.Get(sourceId)?.Type == SourceType.Book;

        ReviewReward reward;
        if (isPreview)
        {
            reward = _gamification.RegisterReview(Profile, new ReviewCompletion
            {
                CardId = entry.Card.Id,
                IsBookSourced = isBook,
                IsNewlyLearned = false,
                FirstAttemptForCardInSession = firstAttempt,
                Grade = effectiveGrade,
                Mode = Mode,
                ResponseMs = responseMs,
            });
        }
        else
        {
            reward = _gamification.RegisterReview(Profile, new ReviewCompletion
            {
                CardId = entry.Card.Id,
                IsBookSourced = isBook,
                IsNewlyLearned = newlyLearned,
                FirstAttemptForCardInSession = firstAttempt,
                Grade = effectiveGrade,
                Mode = Mode,
                ResponseMs = responseMs,
            });

            var log = new ReviewLog
            {
                CardId = entry.Card.Id,
                ProfileId = Profile.Id,
                ReviewedAt = now,
                Grade = effectiveGrade,
                ResponseMs = responseMs,
                Mode = Mode,
                IntervalBefore = snapshot.Schedule.IntervalDays,
                IntervalAfter = result.IntervalDays,
                XpAwarded = reward.XpAwarded + reward.DailyGoalBonus,
            };
            _logs.Add(log);
            snapshot.LogId = log.Id;
        }

        TotalAnswers++;
        if (correct) CorrectAnswers++;
        XpEarned += reward.XpAwarded + reward.DailyGoalBonus;
        _appearances[entry.Card.Id] = appearancesBefore + 1;

        var requeued = !isPreview
            && result.State == ScheduleState.Learning
            && appearancesBefore + 1 < MaxAppearancesPerCard;

        if (requeued)
        {
            _queue.Add(entry);
        }
        else if (_definedCards.Add(entry.Card.Id))
        {
            UniqueCardsCompleted++;
        }

        snapshot.Requeued = requeued;
        _index++;
        IsRevealed = false;
        _currentOptions = null;
        _undo = snapshot;

        return new GradeResult(
            Correct: correct,
            Grade: effectiveGrade,
            XpAwarded: reward.XpAwarded,
            DailyGoalBonus: reward.DailyGoalBonus,
            DailyGoalCompleted: reward.DailyGoalCompleted,
            NewlyLearned: newlyLearned,
            Requeued: requeued,
            ExpectedAnswer: entry.Card.Translation,
            NewlyUnlocked: reward.NewlyUnlocked,
            IsSessionFinished: IsFinished,
            CanUndo: CanUndo);
    }

    private StudyCard RequireCurrent()
        => Current ?? throw new InvalidOperationException("Сесію вже завершено.");

    private ScheduleRequest BuildRequest(StudyCard entry, Grade grade, int responseMs, DateTimeOffset now, SchedulingOptions options)
    {
        var s = entry.Schedule;
        return new ScheduleRequest
        {
            State = s.State,
            Ease = s.State == ScheduleState.New ? options.InitialEase : s.Ease,
            IntervalDays = s.IntervalDays,
            Repetitions = s.Repetitions,
            Lapses = s.Lapses,
            LearningStep = s.LearningStep,
            DueAt = s.DueAt,
            Now = now,
            Grade = grade,
            Mode = Mode,
            ResponseMs = responseMs,
        };
    }

    private static void ApplyToSchedule(CardSchedule s, ScheduleResult r, DateTimeOffset now)
    {
        s.State = r.State;
        s.Ease = r.Ease;
        s.IntervalDays = r.IntervalDays;
        s.Repetitions = r.Repetitions;
        s.Lapses = r.Lapses;
        s.LearningStep = r.LearningStep;
        s.DueAt = r.DueAt;
        s.LastReviewedAt = now;
    }

    private static CardSchedule CloneSchedule(CardSchedule s) => new()
    {
        CardId = s.CardId,
        Ease = s.Ease,
        IntervalDays = s.IntervalDays,
        Repetitions = s.Repetitions,
        Lapses = s.Lapses,
        DueAt = s.DueAt,
        State = s.State,
        LearningStep = s.LearningStep,
        LastReviewedAt = s.LastReviewedAt,
        FirstLearnedAt = s.FirstLearnedAt,
    };

    private static void RestoreSchedule(CardSchedule target, CardSchedule source)
    {
        target.Ease = source.Ease;
        target.IntervalDays = source.IntervalDays;
        target.Repetitions = source.Repetitions;
        target.Lapses = source.Lapses;
        target.DueAt = source.DueAt;
        target.State = source.State;
        target.LearningStep = source.LearningStep;
        target.LastReviewedAt = source.LastReviewedAt;
        target.FirstLearnedAt = source.FirstLearnedAt;
    }

    private static DailyStats CloneStats(DailyStats s) => new()
    {
        ProfileId = s.ProfileId,
        Date = s.Date,
        NewCards = s.NewCards,
        Reviews = s.Reviews,
        CorrectCount = s.CorrectCount,
        TimeSpentSec = s.TimeSpentSec,
        XpEarned = s.XpEarned,
    };

    private sealed class UndoSnapshot
    {
        public int Index;
        public int QueueCount;
        public StudyCard Entry = null!;
        public int AppearancesBefore;
        public CardSchedule Schedule = null!;
        public ProfileSnapshot ProfileBefore = null!;
        public DateOnly StudyDay;
        public DailyStats? StatsBefore;
        public bool StatsRowExisted;
        public Dictionary<string, long> MetricsBefore = null!;
        public HashSet<int> UnlockedBefore = null!;
        public int XpEarnedBefore;
        public int TotalAnswersBefore;
        public int CorrectAnswersBefore;
        public int UniqueCardsCompletedBefore;
        public long? LogId;
        public bool Requeued;
    }

    private sealed class ProfileSnapshot
    {
        private long _xp;
        private int _level, _crystals, _currentStreak, _bestStreak, _freezes;
        private DateOnly? _lastGoalDay, _lastGoalBonusDay;

        public static ProfileSnapshot Capture(Profile p) => new()
        {
            _xp = p.Xp,
            _level = p.Level,
            _crystals = p.Crystals,
            _currentStreak = p.CurrentStreak,
            _bestStreak = p.BestStreak,
            _freezes = p.Freezes,
            _lastGoalDay = p.LastGoalDay,
            _lastGoalBonusDay = p.LastGoalBonusDay,
        };

        public void Restore(Profile p)
        {
            p.Xp = _xp;
            p.Level = _level;
            p.Crystals = _crystals;
            p.CurrentStreak = _currentStreak;
            p.BestStreak = _bestStreak;
            p.Freezes = _freezes;
            p.LastGoalDay = _lastGoalDay;
            p.LastGoalBonusDay = _lastGoalBonusDay;
        }
    }
}

public sealed class StudyCard
{
    public StudyCard(CardWithSchedule item, int uniqueIndex)
    {
        Item = item;
        UniqueIndex = uniqueIndex;
    }

    public CardWithSchedule Item { get; }
    public Card Card => Item.Card;
    public CardSchedule Schedule => Item.Schedule;
    public int UniqueIndex { get; }
}
