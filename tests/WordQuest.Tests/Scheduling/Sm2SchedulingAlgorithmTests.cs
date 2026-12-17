using FluentAssertions;
using WordQuest.Domain;
using WordQuest.Domain.Scheduling;

namespace WordQuest.Tests.Scheduling;

public class Sm2SchedulingAlgorithmTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 9, 0, 0, TimeSpan.Zero);

    private static SchedulingOptions Options() => new()
    {
        IntervalJitter = 0,
        InitialEase = 2.5,
        MinEase = 1.3,
        MaxEase = 3.0,
        EasePenaltyAgain = 0.20,
        EasePenaltyHard = 0.15,
        EaseBonusEasy = 0.15,
        HardMultiplier = 1.2,
        EasyMultiplier = 1.3,
        MaxIntervalDays = 365,
        LearningStepsMinutes = new[] { 1, 10 },
        GraduatingIntervalDays = 1,
        MasteredIntervalDays = 21,
        SlowResponseMs = 8000,
        SlowResponseCountsAsHard = false,
        MiniGameWeight = 0.5,
    };

    private static Sm2SchedulingAlgorithm Algorithm(double random = 0.5) => new(() => random);

    private static ScheduleRequest Request(
        ScheduleState state = ScheduleState.New,
        Grade grade = Grade.Good,
        double ease = 2.5,
        int interval = 0,
        int reps = 0,
        int lapses = 0,
        int step = 0,
        ReviewMode mode = ReviewMode.Cards,
        long? responseMs = null) => new()
    {
        State = state,
        Ease = ease,
        IntervalDays = interval,
        Repetitions = reps,
        Lapses = lapses,
        LearningStep = step,
        DueAt = Now,
        Now = Now,
        Grade = grade,
        Mode = mode,
        ResponseMs = responseMs,
    };

    // ── Preview ──────────────────────────────────────────────────────────────

    [Fact]
    public void Preview_ReturnsRequestUnchanged()
    {
        var req = Request(ScheduleState.Review, Grade.Good, interval: 15, reps: 4, mode: ReviewMode.Preview, responseMs: 20000) with { DueAt = Now.AddDays(15) };
        var o = Options();
        o.SlowResponseCountsAsHard = true;

        var result = Algorithm().Schedule(req, o);

        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(15);
        result.Ease.Should().Be(2.5);
        result.Repetitions.Should().Be(4);
        result.DueAt.Should().Be(req.DueAt);
        result.EffectiveGrade.Should().Be(Grade.Good);
        result.IsLapse.Should().BeFalse();
        result.IsNewlyLearned.Should().BeFalse();
    }

    [Fact]
    public void Preview_WithNonPositiveEase_UsesNormalizedInitialEase()
    {
        var req = Request(ScheduleState.Review, Grade.Easy, ease: 0, interval: 10, mode: ReviewMode.Preview);

        var result = Algorithm().Schedule(req, Options());

        result.Ease.Should().Be(2.5);
        result.IntervalDays.Should().Be(10);
    }

    // ── New ──────────────────────────────────────────────────────────────────

    [Fact]
    public void New_Again_EntersLearningAtFirstStep()
    {
        var result = Algorithm().Schedule(Request(ScheduleState.New, Grade.Again), Options());

        result.State.Should().Be(ScheduleState.Learning);
        result.LearningStep.Should().Be(0);
        result.IntervalDays.Should().Be(0);
        result.Repetitions.Should().Be(0);
        result.Ease.Should().BeApproximately(2.3, 1e-9);
        result.DueAt.Should().Be(Now.AddMinutes(1));
        result.Interval.Should().Be(TimeSpan.FromMinutes(1));
        result.IsNewlyLearned.Should().BeFalse();
        result.IsLapse.Should().BeFalse();
    }

    [Fact]
    public void New_Hard_EntersLearningAtFirstStepWithHardPenalty()
    {
        var result = Algorithm().Schedule(Request(ScheduleState.New, Grade.Hard), Options());

        result.State.Should().Be(ScheduleState.Learning);
        result.LearningStep.Should().Be(0);
        result.Ease.Should().BeApproximately(2.35, 1e-9);
        result.DueAt.Should().Be(Now.AddMinutes(1));
    }

    [Fact]
    public void New_Good_WithTwoSteps_MovesToSecondStep()
    {
        var result = Algorithm().Schedule(Request(ScheduleState.New, Grade.Good), Options());

        result.State.Should().Be(ScheduleState.Learning);
        result.LearningStep.Should().Be(1);
        result.IntervalDays.Should().Be(0);
        result.Ease.Should().Be(2.5);
        result.DueAt.Should().Be(Now.AddMinutes(10));
        result.IsNewlyLearned.Should().BeFalse();
    }

    [Fact]
    public void New_Good_WithSingleStep_GraduatesImmediately()
    {
        var o = Options();
        o.LearningStepsMinutes = new[] { 1 };

        var result = Algorithm().Schedule(Request(ScheduleState.New, Grade.Good), o);

        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(1);
        result.Repetitions.Should().Be(1);
        result.LearningStep.Should().Be(0);
        result.DueAt.Should().Be(Now.AddDays(1));
        result.IsNewlyLearned.Should().BeTrue();
        result.Ease.Should().Be(2.5);
    }

    [Fact]
    public void New_Easy_UsesEasyIntervalAndBoost()
    {
        var result = Algorithm().Schedule(Request(ScheduleState.New, Grade.Easy), Options());

        // 1 * 2.5 * 1.3 = 3.25 → 3
        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(3);
        result.Ease.Should().BeApproximately(2.65, 1e-9);
        result.IsNewlyLearned.Should().BeTrue();
        result.Repetitions.Should().Be(1);
    }

    [Fact]
    public void New_Easy_BecomesMasteredWhenIntervalReachesThreshold()
    {
        var o = Options();
        o.MasteredIntervalDays = 3;

        var result = Algorithm().Schedule(Request(ScheduleState.New, Grade.Easy), o);

        result.State.Should().Be(ScheduleState.Mastered);
        result.IntervalDays.Should().Be(3);
    }

    // ── Learning ─────────────────────────────────────────────────────────────

    [Fact]
    public void Learning_Again_ResetsToFirstStepWithPenalty()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Learning, Grade.Again, step: 1, reps: 0, ease: 2.5), Options());

        result.State.Should().Be(ScheduleState.Learning);
        result.LearningStep.Should().Be(0);
        result.DueAt.Should().Be(Now.AddMinutes(1));
        result.Ease.Should().BeApproximately(2.3, 1e-9);
        result.IsNewlyLearned.Should().BeFalse();
    }

    [Fact]
    public void Learning_Hard_KeepsStepAndUsesStepMinutes()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Learning, Grade.Hard, step: 1, ease: 2.5), Options());

        result.State.Should().Be(ScheduleState.Learning);
        result.LearningStep.Should().Be(1);
        result.DueAt.Should().Be(Now.AddMinutes(10));
        result.Ease.Should().BeApproximately(2.35, 1e-9);
    }

    [Fact]
    public void Learning_Hard_ClampsOutOfRangeStep()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Learning, Grade.Hard, step: 99, ease: 2.5), Options());

        result.LearningStep.Should().Be(1);
        result.DueAt.Should().Be(Now.AddMinutes(10));
    }

    [Fact]
    public void Learning_Good_AdvancesToNextStep()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Learning, Grade.Good, step: 0, ease: 2.5), Options());

        result.State.Should().Be(ScheduleState.Learning);
        result.LearningStep.Should().Be(1);
        result.DueAt.Should().Be(Now.AddMinutes(10));
        result.Ease.Should().Be(2.5);
        result.IsNewlyLearned.Should().BeFalse();
    }

    [Fact]
    public void Learning_Good_AtLastStep_Graduates()
    {
        var o = Options();
        o.GraduatingIntervalDays = 2;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Learning, Grade.Good, step: 1, ease: 2.5), o);

        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(2);
        result.Repetitions.Should().Be(1);
        result.LearningStep.Should().Be(0);
        result.IsNewlyLearned.Should().BeTrue();
        result.DueAt.Should().Be(Now.AddDays(2));
    }

    [Fact]
    public void Learning_Easy_GraduatesWithEasyInterval()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Learning, Grade.Easy, step: 0, ease: 2.5), Options());

        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(3);
        result.Ease.Should().BeApproximately(2.65, 1e-9);
        result.IsNewlyLearned.Should().BeTrue();
    }

    // ── Review ───────────────────────────────────────────────────────────────

    [Fact]
    public void Review_Again_ReturnsToLearningAndCountsLapse()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Again, interval: 10, reps: 3, lapses: 2, ease: 2.5), Options());

        result.State.Should().Be(ScheduleState.Learning);
        result.IntervalDays.Should().Be(0);
        result.LearningStep.Should().Be(0);
        result.Lapses.Should().Be(3);
        result.Repetitions.Should().Be(0);
        result.Ease.Should().BeApproximately(2.3, 1e-9);
        result.IsLapse.Should().BeTrue();
        result.DueAt.Should().Be(Now.AddMinutes(1));
        result.Interval.Should().Be(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void Review_Hard_MultipliesIntervalByHardFactor()
    {
        var o = Options();
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Hard, interval: 10, reps: 2, ease: 2.5), o);

        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(12);
        result.Ease.Should().BeApproximately(2.35, 1e-9);
        result.Repetitions.Should().Be(3);
        result.Lapses.Should().Be(0);
        result.IsLapse.Should().BeFalse();
        result.DueAt.Should().Be(Now.AddDays(12));
        result.IsNewlyLearned.Should().BeFalse();
    }

    [Fact]
    public void Review_Good_MultipliesIntervalByEaseAndKeepsEase()
    {
        var o = Options();
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, reps: 1, ease: 2.0), o);

        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(20);
        result.Ease.Should().Be(2.0);
        result.Repetitions.Should().Be(2);
        result.DueAt.Should().Be(Now.AddDays(20));
    }

    [Fact]
    public void Review_Easy_MultipliesByEaseAndMultiplierAndBoostsEase()
    {
        var o = Options();
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Easy, interval: 10, reps: 1, ease: 2.5), o);

        // 10 * 2.5 * 1.3 = 32.5 → 33
        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(33);
        result.Ease.Should().BeApproximately(2.65, 1e-9);
        result.Repetitions.Should().Be(2);
    }

    [Fact]
    public void Review_Good_BecomesMasteredWhenIntervalReachesThreshold()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 20, ease: 2.5), Options());

        result.State.Should().Be(ScheduleState.Mastered);
        result.IntervalDays.Should().Be(50);
    }

    [Fact]
    public void Mastered_Card_StaysMasteredEvenIfIntervalDropsBelowThreshold()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Mastered, Grade.Good, interval: 2, ease: 1.5), Options());

        result.State.Should().Be(ScheduleState.Mastered);
        result.IntervalDays.Should().Be(3);
    }

    [Fact]
    public void Review_IntervalIsClampedToMaxIntervalDays()
    {
        var o = Options();
        o.MaxIntervalDays = 30;
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 20, ease: 2.5), o);

        result.IntervalDays.Should().Be(30);
        result.DueAt.Should().Be(Now.AddDays(30));
    }

    [Fact]
    public void Review_IntervalIsAtLeastOneDay()
    {
        var o = Options();
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 1, ease: 1.3), o);

        // 1 * 1.3 = 1.3 → 1
        result.IntervalDays.Should().Be(1);
    }

    [Fact]
    public void Review_Ease_IsClampedToConfiguredBounds()
    {
        var o = Options();
        o.MasteredIntervalDays = 100;

        var low = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Hard, interval: 5, ease: 1.35), o);
        var high = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Easy, interval: 5, ease: 2.95), o);

        low.Ease.Should().Be(1.3);
        high.Ease.Should().Be(3.0);
    }

    [Fact]
    public void Review_WithNonPositiveEase_UsesInitialEase()
    {
        var o = Options();
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 0), o);

        result.IntervalDays.Should().Be(25);
        result.Ease.Should().Be(2.5);
    }

    // ── Jitter ───────────────────────────────────────────────────────────────

    [Fact]
    public void Jitter_AtRandomZero_AppliesNegativeFivePercent()
    {
        var o = Options();
        o.IntervalJitter = 0.05;
        o.MasteredIntervalDays = 100;

        var result = Algorithm(random: 0).Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5), o);

        // 25 * 0.95 = 23.75 → 24
        result.IntervalDays.Should().Be(24);
    }

    [Fact]
    public void Jitter_AtRandomNearOne_AppliesPositiveFivePercent()
    {
        var o = Options();
        o.IntervalJitter = 0.05;
        o.MasteredIntervalDays = 100;

        var result = Algorithm(random: 1.0).Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5), o);

        // 25 * 1.05 = 26.25 → 26
        result.IntervalDays.Should().Be(26);
    }

    [Fact]
    public void Jitter_MidRandom_KeepsIntervalUnchanged()
    {
        var o = Options();
        o.IntervalJitter = 0.05;
        o.MasteredIntervalDays = 100;

        var result = Algorithm(random: 0.5).Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5), o);

        result.IntervalDays.Should().Be(25);
    }

    [Fact]
    public void Jitter_IsNormalizedToAtMostHalf()
    {
        var o = Options();
        o.IntervalJitter = 5.0;
        o.MasteredIntervalDays = 100;

        var result = Algorithm(random: 0).Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5), o);

        // jitter → 0.5, factor = 1 + 0.5*(-1) = 0.5 → 25 * 0.5 = 12.5 → 13
        result.IntervalDays.Should().Be(13);
    }

    // ── SRS-3: повільна відповідь ───────────────────────────────────────────

    [Theory]
    [InlineData(ReviewMode.Cards)]
    [InlineData(ReviewMode.Typing)]
    [InlineData(ReviewMode.Choice)]
    [InlineData(ReviewMode.Listening)]
    public void SlowResponse_GoodIsTreatedAsHard_ForStudyModes(ReviewMode mode)
    {
        var o = Options();
        o.SlowResponseCountsAsHard = true;
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5, mode: mode, responseMs: 9000), o);

        result.EffectiveGrade.Should().Be(Grade.Hard);
        result.IntervalDays.Should().Be(12);
        result.Ease.Should().BeApproximately(2.35, 1e-9);
    }

    [Fact]
    public void SlowResponse_NotApplied_WhenOptionDisabled()
    {
        var o = Options();
        o.SlowResponseCountsAsHard = false;
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5, responseMs: 9000), o);

        result.EffectiveGrade.Should().Be(Grade.Good);
        result.IntervalDays.Should().Be(25);
    }

    [Fact]
    public void SlowResponse_NotApplied_ToMiniGameMode()
    {
        var o = Options();
        o.SlowResponseCountsAsHard = true;
        o.MasteredIntervalDays = 100;
        o.MiniGameWeight = 0.5;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5, mode: ReviewMode.MiniGame, responseMs: 9000), o);

        // Якби оцінка стала Hard: target=12, blended=11. Для Good: target=25, blended=18.
        result.EffectiveGrade.Should().Be(Grade.Good);
        result.IntervalDays.Should().Be(18);
    }

    [Fact]
    public void SlowResponse_NotApplied_WhenResponseEqualsThreshold()
    {
        var o = Options();
        o.SlowResponseCountsAsHard = true;
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5, responseMs: 8000), o);

        result.EffectiveGrade.Should().Be(Grade.Good);
        result.IntervalDays.Should().Be(25);
    }

    [Fact]
    public void SlowResponse_NotApplied_WhenResponseMissing()
    {
        var o = Options();
        o.SlowResponseCountsAsHard = true;
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5, responseMs: null), o);

        result.EffectiveGrade.Should().Be(Grade.Good);
        result.IntervalDays.Should().Be(25);
    }

    [Fact]
    public void SlowResponse_DoesNotAffectEasyOrAgain()
    {
        var o = Options();
        o.SlowResponseCountsAsHard = true;
        o.MasteredIntervalDays = 100;

        var easy = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Easy, interval: 10, ease: 2.5, responseMs: 9000), o);
        var again = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Again, interval: 10, ease: 2.5, responseMs: 9000), o);

        easy.EffectiveGrade.Should().Be(Grade.Easy);
        again.EffectiveGrade.Should().Be(Grade.Again);
    }

    // ── MG-1: міні-ігри ──────────────────────────────────────────────────────

    [Fact]
    public void MiniGame_WithZeroWeight_LeavesScheduleUnchanged()
    {
        var o = Options();
        o.MiniGameWeight = 0;
        var req = Request(ScheduleState.Review, Grade.Good, interval: 10, reps: 2, ease: 2.5, mode: ReviewMode.MiniGame);

        var result = Algorithm().Schedule(req, o);

        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(10);
        result.Ease.Should().Be(2.5);
        result.Repetitions.Should().Be(2);
        result.Lapses.Should().Be(0);
        result.EffectiveGrade.Should().Be(Grade.Good);
    }

    [Fact]
    public void MiniGame_Again_BlendsIntervalAndEaseByWeight()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Again, interval: 20, reps: 5, lapses: 1, ease: 2.5, mode: ReviewMode.MiniGame),
            Options());

        // next = round(20 * (1 - 0.5*0.5)) = 15; ease = 2.5 - 0.2*0.5 = 2.4
        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(15);
        result.Ease.Should().BeApproximately(2.4, 1e-9);
        result.Repetitions.Should().Be(5);
        result.Lapses.Should().Be(2);
        result.IsLapse.Should().BeTrue();
        result.LearningStep.Should().Be(0);
        result.DueAt.Should().Be(Now.AddDays(15));
        result.Interval.Should().Be(TimeSpan.FromDays(15));
    }

    [Fact]
    public void MiniGame_Again_ClampsIntervalToMaxAndBecomesMastered()
    {
        var o = Options();
        o.MiniGameWeight = 0.5;
        o.MaxIntervalDays = 10;
        o.MasteredIntervalDays = 8;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Again, interval: 20, ease: 2.5, mode: ReviewMode.MiniGame), o);

        // next = min(round(20*0.75)=15, 10) = 10 >= 8 → Mastered
        result.State.Should().Be(ScheduleState.Mastered);
        result.IntervalDays.Should().Be(10);
    }

    [Fact]
    public void MiniGame_Again_OnMasteredCard_StaysMasteredWhenNextNotLowerThanCurrent()
    {
        var o = Options();
        o.MiniGameWeight = 0.2;
        o.MasteredIntervalDays = 4;
        o.MaxIntervalDays = 365;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Mastered, Grade.Again, interval: 5, ease: 2.5, mode: ReviewMode.MiniGame), o);

        // next = round(5 * (1 - 0.5*0.2)) = round(4.5) = 5; isMastered && 5 >= 5 → Mastered
        result.IntervalDays.Should().Be(5);
        result.State.Should().Be(ScheduleState.Mastered);
    }

    [Fact]
    public void MiniGame_Again_OnMasteredCard_BecomesReviewWhenIntervalDrops()
    {
        var o = Options();
        o.MiniGameWeight = 0.5;
        o.MasteredIntervalDays = 30;
        o.MaxIntervalDays = 365;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Mastered, Grade.Again, interval: 6, ease: 2.5, mode: ReviewMode.MiniGame), o);

        // next = round(6 * 0.75) = round(4.5) = 5; 5 < 30 and 5 < 6 → Review
        result.IntervalDays.Should().Be(5);
        result.State.Should().Be(ScheduleState.Review);
    }

    [Fact]
    public void MiniGame_Hard_BlendsIntervalAndEase()
    {
        var o = Options();
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Hard, interval: 10, reps: 3, ease: 2.5, mode: ReviewMode.MiniGame), o);

        // target = 12, blended = round(10 + 2*0.5) = 11; ease = 2.5 + (2.35-2.5)*0.5 = 2.425
        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(11);
        result.Ease.Should().BeApproximately(2.425, 1e-9);
        result.Repetitions.Should().Be(4);
        result.Lapses.Should().Be(0);
        result.IsLapse.Should().BeFalse();
        result.EffectiveGrade.Should().Be(Grade.Hard);
        result.DueAt.Should().Be(Now.AddDays(11));
    }

    [Fact]
    public void MiniGame_Good_BlendsInterval()
    {
        var o = Options();
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, reps: 3, ease: 2.5, mode: ReviewMode.MiniGame), o);

        // target = 25, blended = round(10 + 15*0.5) = round(17.5) = 18
        result.State.Should().Be(ScheduleState.Review);
        result.IntervalDays.Should().Be(18);
        result.Ease.Should().Be(2.5);
        result.Repetitions.Should().Be(4);
        result.DueAt.Should().Be(Now.AddDays(18));
    }

    [Fact]
    public void MiniGame_Easy_BlendsIntervalAndEaseAndCanBecomeMastered()
    {
        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Easy, interval: 10, reps: 3, ease: 2.5, mode: ReviewMode.MiniGame),
            Options());

        // target = round(32.5) = 33; blended = round(10 + 23*0.5) = round(21.5) = 22
        // ease = 2.5 + (2.65-2.5)*0.5 = 2.575
        result.IntervalDays.Should().Be(22);
        result.State.Should().Be(ScheduleState.Mastered);
        result.Ease.Should().BeApproximately(2.575, 1e-9);
        result.Repetitions.Should().Be(4);
        result.EffectiveGrade.Should().Be(Grade.Easy);
    }

    [Fact]
    public void MiniGame_TargetIntervalIsClampedToMax()
    {
        var o = Options();
        o.MiniGameWeight = 0.25;
        o.MaxIntervalDays = 15;
        o.MasteredIntervalDays = 100;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Review, Grade.Good, interval: 10, ease: 2.5, mode: ReviewMode.MiniGame), o);

        // target = min(25,15) = 15; blended = round(10 + 5*0.25) = round(11.25) = 11
        result.IntervalDays.Should().Be(11);
        result.State.Should().Be(ScheduleState.Review);
    }

    [Fact]
    public void MiniGame_MasteredCard_StaysMastered()
    {
        var o = Options();
        o.MasteredIntervalDays = 5;

        var result = Algorithm().Schedule(
            Request(ScheduleState.Mastered, Grade.Hard, interval: 30, ease: 2.5, mode: ReviewMode.MiniGame), o);

        // target = 36; blended = round(30 + 6*0.5) = 33
        result.IntervalDays.Should().Be(33);
        result.State.Should().Be(ScheduleState.Mastered);
    }

    // ── Normalized ───────────────────────────────────────────────────────────

    [Fact]
    public void Options_Normalized_RepairsInvalidValues()
    {
        var raw = new SchedulingOptions
        {
            InitialEase = 0,
            MinEase = 0,
            MaxEase = -1,
            EasePenaltyAgain = -5,
            EasePenaltyHard = -1,
            EaseBonusEasy = -2,
            HardMultiplier = 0.5,
            EasyMultiplier = 0.2,
            IntervalJitter = 9,
            MaxIntervalDays = 0,
            LearningStepsMinutes = new[] { 0, -7 },
            GraduatingIntervalDays = 0,
            MasteredIntervalDays = -3,
            SlowResponseMs = -100,
            MiniGameWeight = 5,
        };

        var n = raw.Normalized();

        n.MinEase.Should().Be(1.3);
        n.MaxEase.Should().Be(1.3);
        n.InitialEase.Should().Be(1.3);
        n.EasePenaltyAgain.Should().Be(0);
        n.EasePenaltyHard.Should().Be(0);
        n.EaseBonusEasy.Should().Be(0);
        n.HardMultiplier.Should().Be(1);
        n.EasyMultiplier.Should().Be(1);
        n.IntervalJitter.Should().Be(0.5);
        n.MaxIntervalDays.Should().Be(1);
        n.LearningStepsMinutes.Should().Equal(1, 1);
        n.GraduatingIntervalDays.Should().Be(1);
        n.MasteredIntervalDays.Should().Be(1);
        n.SlowResponseMs.Should().Be(0);
        n.MiniGameWeight.Should().Be(1);
    }

    [Fact]
    public void Options_Normalized_ReplacesMissingLearningStepsAndClampsInitialEase()
    {
        var raw = new SchedulingOptions
        {
            InitialEase = 99,
            MinEase = 1.5,
            MaxEase = 2.8,
            LearningStepsMinutes = null!,
        };

        var n = raw.Normalized();

        n.InitialEase.Should().Be(2.8);
        n.LearningStepsMinutes.Should().Equal(1);
        n.MiniGameWeight.Should().Be(0.5);
    }

    [Fact]
    public void Options_Clone_IsDeepForLearningSteps()
    {
        var original = Options();
        var clone = original.Clone();
        clone.LearningStepsMinutes[0] = 99;

        original.LearningStepsMinutes[0].Should().Be(1);
    }

    [Fact]
    public void Algorithm_Name_IsNotEmpty()
    {
        Algorithm().Name.Should().Be(Sm2SchedulingAlgorithm.AlgorithmName);
    }
}
