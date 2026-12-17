namespace WordQuest.Domain.Scheduling;

/// <summary>
/// Параметри алгоритму інтервальних повторень (SRS-2). Усі значення можна
/// змінювати в налаштуваннях; під час кожного виклику передається знімок опцій.
/// </summary>
public sealed class SchedulingOptions
{
    /// <summary>Початковий коефіцієнт легкості (EF).</summary>
    public double InitialEase { get; set; } = 2.5;
    public double MinEase { get; set; } = 1.3;
    public double MaxEase { get; set; } = 3.0;

    public double EasePenaltyAgain { get; set; } = 0.20;
    public double EasePenaltyHard { get; set; } = 0.15;
    public double EaseBonusEasy { get; set; } = 0.15;

    /// <summary>Множник інтервалу для оцінки «Важко».</summary>
    public double HardMultiplier { get; set; } = 1.2;

    /// <summary>Додатковий множник для оцінки «Легко» (інтервал × EF × 1.3).</summary>
    public double EasyMultiplier { get; set; } = 1.3;

    /// <summary>Випадковий розкид інтервалу, частка від 1 (±5%).</summary>
    public double IntervalJitter { get; set; } = 0.05;

    /// <summary>Максимальний інтервал у днях.</summary>
    public int MaxIntervalDays { get; set; } = 365;

    /// <summary>Короткі кроки навчання в хвилинах: 1 хв → 10 хв → 1 день.</summary>
    public int[] LearningStepsMinutes { get; set; } = { 1, 10 };

    /// <summary>Інтервал після виходу з короткого циклу навчання.</summary>
    public int GraduatingIntervalDays { get; set; } = 1;

    /// <summary>Інтервал, починаючи з якого картка вважається закріпленою.</summary>
    public int MasteredIntervalDays { get; set; } = 21;

    /// <summary>SRS-3: час відповіді (мс), після якого правильна відповідь трактується як «Важко».</summary>
    public int SlowResponseMs { get; set; } = 8000;

    public bool SlowResponseCountsAsHard { get; set; }

    /// <summary>MG-1: частка впливу міні-ігор на інтервал (0.5 = 50%).</summary>
    public double MiniGameWeight { get; set; } = 0.5;

    public SchedulingOptions Clone()
    {
        var copy = (SchedulingOptions)MemberwiseClone();
        copy.LearningStepsMinutes = (int[])(LearningStepsMinutes ?? Array.Empty<int>()).Clone();
        return copy;
    }

    /// <summary>Повертає копію з безпечними значеннями (захист від некоректних налаштувань).</summary>
    public SchedulingOptions Normalized()
    {
        var c = Clone();
        if (c.InitialEase <= 0) c.InitialEase = 2.5;
        if (c.MinEase <= 0) c.MinEase = 1.3;
        if (c.MaxEase < c.MinEase) c.MaxEase = c.MinEase;
        c.InitialEase = Math.Clamp(c.InitialEase, c.MinEase, c.MaxEase);
        c.EasePenaltyAgain = Math.Max(0, c.EasePenaltyAgain);
        c.EasePenaltyHard = Math.Max(0, c.EasePenaltyHard);
        c.EaseBonusEasy = Math.Max(0, c.EaseBonusEasy);
        if (c.HardMultiplier < 1) c.HardMultiplier = 1;
        if (c.EasyMultiplier < 1) c.EasyMultiplier = 1;
        c.IntervalJitter = Math.Clamp(c.IntervalJitter, 0, 0.5);
        if (c.MaxIntervalDays < 1) c.MaxIntervalDays = 1;
        if (c.LearningStepsMinutes is null || c.LearningStepsMinutes.Length == 0)
            c.LearningStepsMinutes = new[] { 1 };
        c.LearningStepsMinutes = c.LearningStepsMinutes.Select(m => Math.Max(1, m)).ToArray();
        if (c.GraduatingIntervalDays < 1) c.GraduatingIntervalDays = 1;
        if (c.MasteredIntervalDays < 1) c.MasteredIntervalDays = 1;
        if (c.SlowResponseMs < 0) c.SlowResponseMs = 0;
        c.MiniGameWeight = Math.Clamp(c.MiniGameWeight, 0, 1);
        return c;
    }
}

public sealed record ScheduleRequest
{
    public ScheduleState State { get; init; } = ScheduleState.New;
    public double Ease { get; init; } = 2.5;
    public int IntervalDays { get; init; }
    public int Repetitions { get; init; }
    public int Lapses { get; init; }
    public int LearningStep { get; init; }
    public DateTimeOffset DueAt { get; init; }
    public DateTimeOffset Now { get; init; }
    public Grade Grade { get; init; }
    public ReviewMode Mode { get; init; } = ReviewMode.Cards;
    public long? ResponseMs { get; init; }
}

public sealed record ScheduleResult(
    ScheduleState State,
    double Ease,
    int IntervalDays,
    int Repetitions,
    int Lapses,
    int LearningStep,
    DateTimeOffset DueAt,
    TimeSpan Interval,
    Grade EffectiveGrade,
    bool IsLapse,
    bool IsNewlyLearned)
{
    public static ScheduleResult FromRequest(ScheduleRequest r, Grade effectiveGrade) => new(
        r.State, r.Ease, r.IntervalDays, r.Repetitions, r.Lapses, r.LearningStep,
        r.DueAt, r.DueAt - r.Now, effectiveGrade, false, false);
}

/// <summary>
/// Ізольований інтерфейс алгоритму планування (SRS-1): реалізації (SM-2, пізніше FSRS)
/// взаємозамінні без змін у застосунку.
/// </summary>
public interface ISchedulingAlgorithm
{
    string Name { get; }
    ScheduleResult Schedule(ScheduleRequest request, SchedulingOptions options);
}
