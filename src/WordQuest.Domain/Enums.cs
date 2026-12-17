namespace WordQuest.Domain;

/// <summary>Стан картки у системі інтервальних повторень.</summary>
public enum ScheduleState
{
    New = 0,
    Learning = 1,
    Review = 2,
    Mastered = 3,
}

/// <summary>Оцінка відповіді: 0 — «Не знаю», 1 — «Важко», 2 — «Добре», 3 — «Легко».</summary>
public enum Grade
{
    Again = 0,
    Hard = 1,
    Good = 2,
    Easy = 3,
}

/// <summary>Режим, у якому відбулося повторення.</summary>
public enum ReviewMode
{
    Cards = 0,
    Typing = 1,
    Choice = 2,
    Listening = 3,
    Preview = 4,
    MiniGame = 5,
}

/// <summary>Ігрові міні-режими.</summary>
public enum GameMode
{
    Lightning = 0,
    Pairs = 1,
    Survival = 2,
    Letters = 3,
    Duel = 4,
}

public enum AchievementCategory
{
    Progress = 0,
    Regularity = 1,
    Accuracy = 2,
    Games = 3,
    Reading = 4,
    Hidden = 5,
}

public enum SourceType
{
    Book = 0,
    Text = 1,
}

public enum CardFilterStatus
{
    All = 0,
    New = 1,
    Learning = 2,
    Review = 3,
    Mastered = 4,
    Due = 5,
}
