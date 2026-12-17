namespace WordQuest.Domain.Entities;

public sealed class Profile
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Avatar { get; set; } = "🦉";
    public long Xp { get; set; }
    public int Level { get; set; } = 1;
    public int Crystals { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    // Розширення для гейміфікації (серії та заморозки).
    public int CurrentStreak { get; set; }
    public int BestStreak { get; set; }
    public int Freezes { get; set; }
    public DateOnly? LastGoalDay { get; set; }
    public DateOnly? LastGoalBonusDay { get; set; }
}

public sealed class Deck
{
    public int Id { get; set; }
    public int ProfileId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string SourceLang { get; set; } = "en";
    public string TargetLang { get; set; } = "uk";
    public bool IsArchived { get; set; }
    public int? ParentId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Card
{
    public int Id { get; set; }
    public int DeckId { get; set; }
    public string Word { get; set; } = string.Empty;
    public string Translation { get; set; } = string.Empty;
    public string Transcription { get; set; } = string.Empty;
    public string PartOfSpeech { get; set; } = string.Empty;
    public string Example { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string ImagePath { get; set; } = string.Empty;
    public string AudioPath { get; set; } = string.Empty;
    public int? SourceId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class CardSchedule
{
    public int CardId { get; set; }
    public double Ease { get; set; } = 2.5;
    public int IntervalDays { get; set; }
    public int Repetitions { get; set; }
    public int Lapses { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public ScheduleState State { get; set; } = ScheduleState.New;
    public int LearningStep { get; set; }
    public DateTimeOffset? LastReviewedAt { get; set; }
    /// <summary>Коли картка вперше перейшла в «вивчені» (Review/Mastered); захист від повторного нарахування XP і метрик.</summary>
    public DateTimeOffset? FirstLearnedAt { get; set; }
}

public sealed class ReviewLog
{
    public long Id { get; set; }
    public int CardId { get; set; }
    public int ProfileId { get; set; }
    public DateTimeOffset ReviewedAt { get; set; }
    public Grade Grade { get; set; }
    public int ResponseMs { get; set; }
    public ReviewMode Mode { get; set; }
    public int IntervalBefore { get; set; }
    public int IntervalAfter { get; set; }
    public int XpAwarded { get; set; }
}

public sealed class Tag
{
    public int Id { get; set; }
    public int ProfileId { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class Source
{
    public int Id { get; set; }
    public int ProfileId { get; set; }
    public string Title { get; set; } = string.Empty;
    public SourceType Type { get; set; }
    public string Path { get; set; } = string.Empty;
    public DateTimeOffset ImportedAt { get; set; }
}

public sealed class Achievement
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public AchievementCategory Category { get; set; }
    public bool IsHidden { get; set; }
    public string Icon { get; set; } = string.Empty;
    public string MetricKey { get; set; } = string.Empty;
    public long Target { get; set; }
    public int CrystalReward { get; set; }
}

public sealed class ProfileAchievement
{
    public int ProfileId { get; set; }
    public int AchievementId { get; set; }
    public DateTimeOffset UnlockedAt { get; set; }
}

public sealed class DailyStats
{
    public int ProfileId { get; set; }
    public DateOnly Date { get; set; }
    public int NewCards { get; set; }
    public int Reviews { get; set; }
    public int CorrectCount { get; set; }
    public int TimeSpentSec { get; set; }
    public int XpEarned { get; set; }
}

public sealed class GameResult
{
    public long Id { get; set; }
    public int ProfileId { get; set; }
    public GameMode Mode { get; set; }
    public int Difficulty { get; set; }
    public int Score { get; set; }
    public int DurationSec { get; set; }
    public DateTimeOffset PlayedAt { get; set; }
}

/// <summary>Картка разом із розкладом — основна одиниця для списків і сесії.</summary>
public sealed class CardWithSchedule
{
    public Card Card { get; set; } = new();
    public CardSchedule Schedule { get; set; } = new();
}

public sealed class DeckSummary
{
    public Deck Deck { get; set; } = new();
    public int TotalCards { get; set; }
    public int NewCards { get; set; }
    public int LearningCards { get; set; }
    public int ReviewCards { get; set; }
    public int MasteredCards { get; set; }
    public int DueCards { get; set; }
}
