using WordQuest.Domain;
using WordQuest.Domain.Gamification;

namespace WordQuest.Application.Events;

public sealed record CardReviewedEvent(
    int ProfileId, int CardId, Grade Grade, ReviewMode Mode, int ResponseMs, int XpAwarded, bool IsNewlyLearned);

public sealed record SessionCompletedEvent(
    int ProfileId, ReviewMode Mode, int TotalAnswers, int CorrectAnswers, int DurationSec, int XpEarned);

public sealed record GameFinishedEvent(
    int ProfileId, GameMode Mode, int Difficulty, int Score, int DurationSec, int XpAwarded, bool IsWin, bool IsNewRecord);

public sealed record DailyGoalCompletedEvent(int ProfileId, DateOnly StudyDay, int Streak, int XpBonus);

public sealed record AchievementUnlockedEvent(int ProfileId, AchievementDefinition Achievement);

public sealed record LevelUpEvent(int ProfileId, int OldLevel, int NewLevel, int CrystalsAwarded, string Title, string Icon);

public sealed record StreakFreezeUsedEvent(int ProfileId, int FreezesUsed, int FreezesLeft);

public sealed record FreezeEarnedEvent(int ProfileId, int Freezes);
