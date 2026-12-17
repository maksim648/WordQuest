namespace WordQuest.Domain.Gamification;

public sealed class StreakState
{
    public int Current { get; set; }
    public int Best { get; set; }
    public int Freezes { get; set; }
    public DateOnly? LastGoalDay { get; set; }
    public int GoalsCompleted { get; set; }
}

public sealed record StreakUpdateResult(
    StreakState State,
    bool GoalCounted,
    bool StreakBroken,
    int FreezesUsed,
    bool FreezeEarned,
    int PreviousStreak)
{
    public int NewStreak => State.Current;
    public int StreakDelta => State.Current - PreviousStreak;
}

/// <summary>
/// Логіка серій днів (5.2). Серія росте за виконану денну ціль.
/// Пропущений день можна «заморозити»: 1 заморозка за кожні 7 днів серії, максимум 3.
/// </summary>
public static class StreakLogic
{
    public const int MaxFreezes = 3;
    public const int DaysPerFreeze = 7;

    /// <summary>Скільки днів пропущено між останньою виконаною ціллю та днем D (0 — якщо ціль уже зарахована).</summary>
    public static int MissedDays(StreakState state, DateOnly day)
    {
        if (state.LastGoalDay is null) return 0;
        var gap = day.DayNumber - state.LastGoalDay.Value.DayNumber;
        return gap <= 1 ? 0 : gap - 1;
    }

    /// <summary>Серія, яку користувач реально має на день D (враховуючи заморозки для пропущених днів).</summary>
    public static int GetEffectiveStreak(StreakState state, DateOnly day)
    {
        if (state.LastGoalDay is null) return 0;
        var gap = day.DayNumber - state.LastGoalDay.Value.DayNumber;
        if (gap <= 0) return state.Current; // день цілі ще не настав / ціль виконана наперед
        var missed = gap - 1;
        return missed <= state.Freezes ? state.Current : 0;
    }

    /// <summary>
    /// Зарахувати виконання денної цілі за навчальний день <paramref name="day"/>.
    /// Повторний виклик для того самого дня нічого не змінює (GoalCounted = false).
    /// </summary>
    public static StreakUpdateResult ApplyGoalCompleted(StreakState state, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(state);
        var previous = state.Current;

        if (state.LastGoalDay == day)
            return new StreakUpdateResult(state, false, false, 0, false, previous);

        var next = new StreakState
        {
            Current = state.Current,
            Best = state.Best,
            Freezes = state.Freezes,
            LastGoalDay = state.LastGoalDay,
            GoalsCompleted = state.GoalsCompleted,
        };

        var freezesUsed = 0;
        var broken = false;

        if (next.LastGoalDay is null)
        {
            next.Current = 1;
        }
        else
        {
            var gap = day.DayNumber - next.LastGoalDay.Value.DayNumber;
            if (gap == 1)
            {
                next.Current += 1;
            }
            if (gap > 1)
            {
                var missed = gap - 1;
                if (next.Freezes >= missed)
                {
                    next.Freezes -= missed;
                    freezesUsed = missed;
                    next.Current += 1;
                }
                else
                {
                    broken = true;
                    next.Current = 1;
                }
            }
            else if (gap < 0) // ціль за минулий день не продовжує серію
            {
                broken = true;
                next.Current = 1;
            }
        }

        next.LastGoalDay = day;
        next.GoalsCompleted += 1;

        var freezeEarned = false;
        if (next.Current > 0 && next.Current % DaysPerFreeze == 0 && next.Freezes < MaxFreezes)
        {
            next.Freezes = Math.Min(MaxFreezes, next.Freezes + 1);
            freezeEarned = true;
        }

        next.Best = Math.Max(next.Best, next.Current);
        CopyTo(next, state);

        return new StreakUpdateResult(state, true, broken, freezesUsed, freezeEarned, previous);
    }

    /// <summary>Користувач пропустив день без цілі й витрачає заморозку заздалегідь (кнопка «Заморозити день»).</summary>
    public static bool TryUseFreezeForMissedDay(StreakState state, DateOnly today)
    {
        if (state.LastGoalDay is null || state.Freezes <= 0) return false;
        var missed = today.DayNumber - state.LastGoalDay.Value.DayNumber - 1;
        if (missed <= 0 || missed > state.Freezes) return false;
        state.Freezes -= missed;
        return true;
    }

    /// <summary>Кількість днів перерви перед днем D (для досягнення «Повернення в гру»).</summary>
    public static int DaysSinceLastGoal(StreakState state, DateOnly day)
    {
        if (state.LastGoalDay is null) return 0;
        return Math.Max(0, day.DayNumber - state.LastGoalDay.Value.DayNumber);
    }

    private static void CopyTo(StreakState from, StreakState to)
    {
        to.Current = from.Current;
        to.Best = from.Best;
        to.Freezes = from.Freezes;
        to.LastGoalDay = from.LastGoalDay;
        to.GoalsCompleted = from.GoalsCompleted;
    }
}
