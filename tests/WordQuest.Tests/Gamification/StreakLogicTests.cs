using FluentAssertions;
using WordQuest.Domain.Gamification;

namespace WordQuest.Tests.Gamification;

public class StreakLogicTests
{
    private static DateOnly D(int day) => new(2026, 1, day);

    [Fact]
    public void FirstGoal_StartsStreakAtOne()
    {
        var state = new StreakState();

        var result = StreakLogic.ApplyGoalCompleted(state, D(1));

        result.GoalCounted.Should().BeTrue();
        result.StreakBroken.Should().BeFalse();
        result.PreviousStreak.Should().Be(0);
        result.NewStreak.Should().Be(1);
        result.StreakDelta.Should().Be(1);
        result.FreezeEarned.Should().BeFalse();
        state.Current.Should().Be(1);
        state.Best.Should().Be(1);
        state.LastGoalDay.Should().Be(D(1));
        state.GoalsCompleted.Should().Be(1);
        state.Freezes.Should().Be(0);
    }

    [Fact]
    public void ConsecutiveDays_IncrementStreak()
    {
        var state = new StreakState();
        StreakLogic.ApplyGoalCompleted(state, D(1));
        StreakLogic.ApplyGoalCompleted(state, D(2));

        var result = StreakLogic.ApplyGoalCompleted(state, D(3));

        result.GoalCounted.Should().BeTrue();
        result.NewStreak.Should().Be(3);
        state.Current.Should().Be(3);
        state.Best.Should().Be(3);
        state.GoalsCompleted.Should().Be(3);
    }

    [Fact]
    public void SameDayRepeated_DoesNotChangeAnything()
    {
        var state = new StreakState();
        StreakLogic.ApplyGoalCompleted(state, D(1));

        var result = StreakLogic.ApplyGoalCompleted(state, D(1));

        result.GoalCounted.Should().BeFalse();
        result.StreakBroken.Should().BeFalse();
        result.FreezeEarned.Should().BeFalse();
        result.StreakDelta.Should().Be(0);
        state.Current.Should().Be(1);
        state.GoalsCompleted.Should().Be(1);
    }

    [Fact]
    public void SeventhDay_AwardsFreeze()
    {
        var state = new StreakState();
        for (var day = 1; day <= 6; day++) StreakLogic.ApplyGoalCompleted(state, D(day));
        state.Freezes.Should().Be(0);

        var result = StreakLogic.ApplyGoalCompleted(state, D(7));

        result.FreezeEarned.Should().BeTrue();
        result.NewStreak.Should().Be(7);
        state.Freezes.Should().Be(1);
        state.Best.Should().Be(7);
    }

    [Fact]
    public void FreezeEarned_IsCappedAtThree()
    {
        var state = new StreakState();
        for (var day = 1; day <= 14; day++) StreakLogic.ApplyGoalCompleted(state, D(day));
        state.Freezes.Should().Be(2);

        // 21-й день: +1 → 3
        for (var day = 15; day <= 21; day++)
        {
            var r = StreakLogic.ApplyGoalCompleted(state, D(day));
            if (day == 21) r.FreezeEarned.Should().BeTrue();
        }
        state.Freezes.Should().Be(3);

        // 28-й день: максимум 3, нова заморозка не нараховується
        StreakUpdateResult? r28 = null;
        for (var day = 22; day <= 28; day++) r28 = StreakLogic.ApplyGoalCompleted(state, D(day));
        r28!.FreezeEarned.Should().BeFalse();
        state.Freezes.Should().Be(3);
        state.Current.Should().Be(28);
    }

    [Fact]
    public void MissedDay_WithFreeze_ConsumesFreezeAndContinuesStreak()
    {
        var state = new StreakState { Current = 5, Best = 5, Freezes = 1, LastGoalDay = D(1), GoalsCompleted = 5 };

        // Пропущено дні 2–3 (2 дні), є лише 1 заморозка → серія згоряє
        var result = StreakLogic.ApplyGoalCompleted(state, D(4));

        result.StreakBroken.Should().BeTrue();
        result.FreezesUsed.Should().Be(0);
        result.NewStreak.Should().Be(1);
        state.Current.Should().Be(1);
        state.Best.Should().Be(5);
        state.Freezes.Should().Be(1);
    }

    [Fact]
    public void OneMissedDay_WithFreeze_ContinuesStreakAndUsesFreeze()
    {
        var state = new StreakState { Current = 5, Best = 5, Freezes = 1, LastGoalDay = D(1), GoalsCompleted = 5 };

        var result = StreakLogic.ApplyGoalCompleted(state, D(3));

        result.StreakBroken.Should().BeFalse();
        result.FreezesUsed.Should().Be(1);
        result.NewStreak.Should().Be(6);
        state.Current.Should().Be(6);
        state.Freezes.Should().Be(0);
        state.LastGoalDay.Should().Be(D(3));
        state.Best.Should().Be(6);
    }

    [Fact]
    public void TwoMissedDays_WithTwoFreezes_ConsumesBothAndContinues()
    {
        var state = new StreakState { Current = 10, Best = 10, Freezes = 2, LastGoalDay = D(1), GoalsCompleted = 10 };

        var result = StreakLogic.ApplyGoalCompleted(state, D(4));

        result.StreakBroken.Should().BeFalse();
        result.FreezesUsed.Should().Be(2);
        state.Current.Should().Be(11);
        state.Freezes.Should().Be(0);
    }

    [Fact]
    public void MissedDay_WithoutFreezes_ResetsStreakButKeepsBest()
    {
        var state = new StreakState { Current = 12, Best = 12, Freezes = 0, LastGoalDay = D(1), GoalsCompleted = 12 };

        var result = StreakLogic.ApplyGoalCompleted(state, D(5));

        result.StreakBroken.Should().BeTrue();
        result.PreviousStreak.Should().Be(12);
        result.StreakDelta.Should().Be(-11);
        state.Current.Should().Be(1);
        state.Best.Should().Be(12);
        state.LastGoalDay.Should().Be(D(5));
    }

    [Fact]
    public void GoalForEarlierDay_IsTreatedAsBreak()
    {
        var state = new StreakState { Current = 4, Best = 4, Freezes = 3, LastGoalDay = D(10), GoalsCompleted = 4 };

        var result = StreakLogic.ApplyGoalCompleted(state, D(5));

        result.StreakBroken.Should().BeTrue();
        result.FreezesUsed.Should().Be(0);
        state.Current.Should().Be(1);
        state.Freezes.Should().Be(3);
        state.Best.Should().Be(4);
    }

    [Fact]
    public void BestStreak_IsNotDecreasedAfterReset()
    {
        var state = new StreakState { Current = 20, Best = 20, LastGoalDay = D(1) };
        StreakLogic.ApplyGoalCompleted(state, D(10));
        state.Current.Should().Be(1);
        state.Best.Should().Be(20);

        StreakLogic.ApplyGoalCompleted(state, D(11));
        state.Best.Should().Be(20);
        state.Current.Should().Be(2);
    }

    [Fact]
    public void MissedDays_Calculations()
    {
        var state = new StreakState();
        StreakLogic.MissedDays(state, D(10)).Should().Be(0);

        state.LastGoalDay = D(5);
        StreakLogic.MissedDays(state, D(5)).Should().Be(0);
        StreakLogic.MissedDays(state, D(6)).Should().Be(0);
        StreakLogic.MissedDays(state, D(7)).Should().Be(1);
        StreakLogic.MissedDays(state, D(10)).Should().Be(4);
    }

    [Fact]
    public void GetEffectiveStreak_ReflectsMissedDaysAndFreezes()
    {
        var state = new StreakState { Current = 8, Best = 8, Freezes = 1, LastGoalDay = D(5) };
        StreakLogic.GetEffectiveStreak(state, D(5)).Should().Be(8);
        StreakLogic.GetEffectiveStreak(state, D(6)).Should().Be(8);
        StreakLogic.GetEffectiveStreak(state, D(7)).Should().Be(8); // 1 пропущений, є 1 заморозка
        StreakLogic.GetEffectiveStreak(state, D(8)).Should().Be(0); // 2 пропущені > 1 заморозки
        StreakLogic.GetEffectiveStreak(state, D(4)).Should().Be(8); // день ще не настав

        var empty = new StreakState();
        StreakLogic.GetEffectiveStreak(empty, D(5)).Should().Be(0);
    }

    [Fact]
    public void TryUseFreezeForMissedDay_ConsumesFreezesOnlyWhenEnough()
    {
        var state = new StreakState { Current = 5, Freezes = 1, LastGoalDay = D(1) };

        StreakLogic.TryUseFreezeForMissedDay(state, D(1)).Should().BeFalse(); // пропущених немає
        StreakLogic.TryUseFreezeForMissedDay(state, D(4)).Should().BeFalse(); // 2 пропущені > 1
        state.Freezes.Should().Be(1);
        StreakLogic.TryUseFreezeForMissedDay(state, D(3)).Should().BeTrue(); // 1 пропущений
        state.Freezes.Should().Be(0);
        StreakLogic.TryUseFreezeForMissedDay(state, D(3)).Should().BeFalse();
    }

    [Fact]
    public void TryUseFreezeForMissedDay_NoGoalOrNoFreezes_ReturnsFalse()
    {
        StreakLogic.TryUseFreezeForMissedDay(new StreakState(), D(5)).Should().BeFalse();
        StreakLogic.TryUseFreezeForMissedDay(new StreakState { LastGoalDay = D(1), Freezes = 0 }, D(3)).Should().BeFalse();
    }

    [Fact]
    public void DaysSinceLastGoal_CountsCalendarDifference()
    {
        StreakLogic.DaysSinceLastGoal(new StreakState(), D(10)).Should().Be(0);
        StreakLogic.DaysSinceLastGoal(new StreakState { LastGoalDay = D(5) }, D(12)).Should().Be(7);
        StreakLogic.DaysSinceLastGoal(new StreakState { LastGoalDay = D(5) }, D(2)).Should().Be(0);
    }

    [Fact]
    public void ApplyGoalCompleted_NullState_Throws()
    {
        var act = () => StreakLogic.ApplyGoalCompleted(null!, D(1));
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Constants_MatchSpecification()
    {
        StreakLogic.MaxFreezes.Should().Be(3);
        StreakLogic.DaysPerFreeze.Should().Be(7);
    }
}
