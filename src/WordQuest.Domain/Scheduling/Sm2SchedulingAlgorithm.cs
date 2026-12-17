namespace WordQuest.Domain.Scheduling;

/// <summary>
/// Модифікований SM-2 (розділ 7 ТЗ).
/// Оцінки: 0 — «Не знаю», 1 — «Важко», 2 — «Добре», 3 — «Легко».
/// </summary>
public sealed class Sm2SchedulingAlgorithm : ISchedulingAlgorithm
{
    public const string AlgorithmName = "SM-2 (модифікований)";

    private readonly Func<double> _random;

    /// <param name="random">Джерело випадкових чисел [0,1) для розкиду інтервалу; за замовчуванням Random.Shared.</param>
    public Sm2SchedulingAlgorithm(Func<double>? random = null)
    {
        _random = random ?? (() => Random.Shared.NextDouble());
    }

    public string Name => AlgorithmName;

    public ScheduleResult Schedule(ScheduleRequest request, SchedulingOptions options)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);
        var o = options.Normalized();

        var ease = request.Ease <= 0 ? o.InitialEase : ClampEase(request.Ease, o);

        // SRS-5: режим «навчання наперед» не змінює розклад.
        if (request.Mode == ReviewMode.Preview)
            return ScheduleResult.FromRequest(request with { Ease = ease }, request.Grade);

        var grade = EffectiveGrade(request, o);

        return request.State switch
        {
            ScheduleState.New => HandleNew(request, grade, ease, o),
            ScheduleState.Learning => HandleLearning(request, grade, ease, o),
            _ => HandleReview(request, grade, ease, o),
        };
    }

    /// <summary>SRS-3: надто повільна правильна відповідь трактується як «Важко».</summary>
    private static Grade EffectiveGrade(ScheduleRequest r, SchedulingOptions o)
    {
        if (o.SlowResponseCountsAsHard
            && r.Grade == Grade.Good
            && r.ResponseMs.HasValue
            && r.ResponseMs.Value > o.SlowResponseMs
            && r.Mode is ReviewMode.Cards or ReviewMode.Typing or ReviewMode.Choice or ReviewMode.Listening)
        {
            return Grade.Hard;
        }

        return r.Grade;
    }

    private ScheduleResult HandleNew(ScheduleRequest r, Grade g, double ease, SchedulingOptions o)
    {
        var steps = o.LearningStepsMinutes;
        switch (g)
        {
            case Grade.Again:
                return LearningResult(r, ScheduleState.Learning, 0, ease - o.EasePenaltyAgain, o, g, minutes: steps[0]);
            case Grade.Hard:
                return LearningResult(r, ScheduleState.Learning, 0, ease - o.EasePenaltyHard, o, g, minutes: steps[0]);
            case Grade.Good when steps.Length > 1:
                return LearningResult(r, ScheduleState.Learning, 1, ease, o, g, minutes: steps[1]);
            case Grade.Good:
                // Лише один крок навчання — одразу випускаємо картку.
                return Graduate(r, ease, o.GraduatingIntervalDays, o, g);
            default: // Grade.Easy
            {
                var days = FirstEasyInterval(ease, o);
                return Graduate(r, ease + o.EaseBonusEasy, days, o, g);
            }
        }
    }

    private ScheduleResult HandleLearning(ScheduleRequest r, Grade g, double ease, SchedulingOptions o)
    {
        var steps = o.LearningStepsMinutes;
        var step = Math.Clamp(r.LearningStep, 0, steps.Length - 1);

        switch (g)
        {
            case Grade.Again:
                return LearningResult(r, ScheduleState.Learning, 0, ease - o.EasePenaltyAgain, o, g, minutes: steps[0]);
            case Grade.Hard:
                return LearningResult(r, ScheduleState.Learning, step, ease - o.EasePenaltyHard, o, g, minutes: steps[step]);
            case Grade.Good when step + 1 < steps.Length:
                return LearningResult(r, ScheduleState.Learning, step + 1, ease, o, g, minutes: steps[step + 1]);
            case Grade.Good:
                return Graduate(r, ease, o.GraduatingIntervalDays, o, g);
            default: // Grade.Easy
            {
                var days = FirstEasyInterval(ease, o);
                return Graduate(r, ease + o.EaseBonusEasy, days, o, g);
            }
        }
    }

    private ScheduleResult HandleReview(ScheduleRequest r, Grade g, double ease, SchedulingOptions o)
    {
        var current = Math.Max(1, r.IntervalDays);
        var isMastered = r.State == ScheduleState.Mastered;

        if (r.Mode == ReviewMode.MiniGame)
        {
            var weight = o.MiniGameWeight;
            if (weight <= 0)
                return ScheduleResult.FromRequest(r with { Ease = ease }, g);
            return HandleReviewMiniGame(r, g, ease, o, weight, current, isMastered);
        }

        if (g == Grade.Again)
        {
            // «Не знаю»: інтервал скидається, картка повертається в короткий цикл 1 хв → 10 хв → 1 день.
            var steps = o.LearningStepsMinutes;
            var nextEase = ClampEase(ease - o.EasePenaltyAgain, o);
            var due = r.Now.AddMinutes(steps[0]);
            return new ScheduleResult(
                ScheduleState.Learning, nextEase, 0, 0, r.Lapses + 1, 0,
                due, due - r.Now, g, IsLapse: true, IsNewlyLearned: false);
        }

        double raw;
        double nextEaseValue;
        switch (g)
        {
            case Grade.Hard:
                raw = current * o.HardMultiplier;
                nextEaseValue = ease - o.EasePenaltyHard;
                break;
            case Grade.Good:
                raw = current * ease;
                nextEaseValue = ease;
                break;
            default: // Grade.Easy
                raw = current * ease * o.EasyMultiplier;
                nextEaseValue = ease + o.EaseBonusEasy;
                break;
        }

        var interval = ApplyJitter(raw, o);
        var state = isMastered || interval >= o.MasteredIntervalDays ? ScheduleState.Mastered : ScheduleState.Review;
        var nextDue = r.Now.AddDays(interval);
        return new ScheduleResult(
            state, ClampEase(nextEaseValue, o), interval, r.Repetitions + 1, r.Lapses, 0,
            nextDue, nextDue - r.Now, g, IsLapse: false, IsNewlyLearned: false);
    }

    /// <summary>MG-1: у міні-грі інтервал змінюється лише на частку weight від звичайного.</summary>
    private ScheduleResult HandleReviewMiniGame(
        ScheduleRequest r, Grade g, double ease, SchedulingOptions o, double weight, int current, bool isMastered)
    {
        if (g == Grade.Again)
        {
            var next = Math.Max(1, (int)Math.Round(current * (1 - 0.5 * weight), MidpointRounding.AwayFromZero));
            next = Math.Min(next, o.MaxIntervalDays);
            var nextEase = ClampEase(ease - o.EasePenaltyAgain * weight, o);
            var state = next >= o.MasteredIntervalDays || (isMastered && next >= current) ? ScheduleState.Mastered : ScheduleState.Review;
            var due = r.Now.AddDays(next);
            return new ScheduleResult(state, nextEase, next, r.Repetitions, r.Lapses + 1, 0, due, due - r.Now, g, true, false);
        }

        double raw;
        double targetEase;
        switch (g)
        {
            case Grade.Hard:
                raw = current * o.HardMultiplier;
                targetEase = ease - o.EasePenaltyHard;
                break;
            case Grade.Good:
                raw = current * ease;
                targetEase = ease;
                break;
            default:
                raw = current * ease * o.EasyMultiplier;
                targetEase = ease + o.EaseBonusEasy;
                break;
        }

        var target = ClampInterval((int)Math.Round(raw, MidpointRounding.AwayFromZero), o);
        var blended = (int)Math.Round(current + (target - current) * weight, MidpointRounding.AwayFromZero);
        blended = ClampInterval(blended, o);
        var blendedEase = ClampEase(ease + (targetEase - ease) * weight, o);
        var nextState = isMastered || blended >= o.MasteredIntervalDays ? ScheduleState.Mastered : ScheduleState.Review;
        var nextDue = r.Now.AddDays(blended);
        return new ScheduleResult(nextState, blendedEase, blended, r.Repetitions + 1, r.Lapses, 0, nextDue, nextDue - r.Now, g, false, false);
    }

    private static ScheduleResult LearningResult(
        ScheduleRequest r, ScheduleState state, int step, double ease, SchedulingOptions o, Grade g, int minutes)
    {
        var due = r.Now.AddMinutes(Math.Max(1, minutes));
        return new ScheduleResult(
            state, ClampEase(ease, o), 0, r.Repetitions, r.Lapses, step, due, due - r.Now, g, false, false);
    }

    private static ScheduleResult Graduate(ScheduleRequest r, double nextEase, int rawDays, SchedulingOptions o, Grade g)
    {
        var days = ClampInterval(rawDays, o);
        var due = r.Now.AddDays(days);
        var state = days >= o.MasteredIntervalDays ? ScheduleState.Mastered : ScheduleState.Review;
        return new ScheduleResult(
            state, ClampEase(nextEase, o), days, 1, r.Lapses, 0, due, due - r.Now, g, false, IsNewlyLearned: true);
    }

    private static int FirstEasyInterval(double ease, SchedulingOptions o)
        => Math.Max(1, (int)Math.Round(o.GraduatingIntervalDays * ease * o.EasyMultiplier, MidpointRounding.AwayFromZero));


    private int ApplyJitter(double rawDays, SchedulingOptions o)
    {
        var factor = 1 + o.IntervalJitter * (2 * _random() - 1);
        var jittered = (int)Math.Round(rawDays * factor, MidpointRounding.AwayFromZero);
        return ClampInterval(jittered, o);
    }

    private static int ClampInterval(int days, SchedulingOptions o)
        => Math.Clamp(days, 1, o.MaxIntervalDays);

    private static double ClampEase(double ease, SchedulingOptions o)
        => Math.Clamp(ease, o.MinEase, o.MaxEase);
}
