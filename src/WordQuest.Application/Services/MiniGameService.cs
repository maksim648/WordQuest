using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Scheduling;

namespace WordQuest.Application.Services;

/// <summary>Підготовка пулу слів для міні-ігор і зменшений вплив ігор на розклад (MG-1).</summary>
public sealed class MiniGameService
{
    private readonly ICardRepository _cards;
    private readonly IGameResultRepository _results;
    private readonly SettingsService _settings;
    private readonly ISchedulingAlgorithm _algorithm;
    private readonly IClock _clock;

    public MiniGameService(ICardRepository cards, IGameResultRepository results, SettingsService settings, ISchedulingAlgorithm algorithm, IClock clock)
    {
        _cards = cards;
        _results = results;
        _settings = settings;
        _algorithm = algorithm;
        _clock = clock;
    }

    public IReadOnlyList<CardWithSchedule> GetPool(Profile profile, int? deckId, int limit = 300)
        => _cards.GetGamePool(profile.Id, deckId, limit);

    public IReadOnlyList<GameRecord> GetRecords(int profileId) => _results.GetRecords(profileId);

    /// <summary>
    /// Застосувати відповідь із міні-гри до розкладу картки. Змінюються лише картки
    /// в станах Review/Mastered і лише на частку MiniGameWeight від звичайної зміни.
    /// </summary>
    public ScheduleResult ApplyGameResult(Profile profile, CardWithSchedule card, Grade grade)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(card);
        var now = _clock.Now;
        var options = _settings.GetSchedulingOptions(profile.Id);
        var s = card.Schedule;
        var request = new ScheduleRequest
        {
            State = s.State,
            Ease = s.Ease,
            IntervalDays = s.IntervalDays,
            Repetitions = s.Repetitions,
            Lapses = s.Lapses,
            LearningStep = s.LearningStep,
            DueAt = s.DueAt,
            Now = now,
            Grade = grade,
            Mode = ReviewMode.MiniGame,
            ResponseMs = null,
        };

        // Нові картки та картки в короткому циклі міні-ігри не змінюють.
        if (s.State is ScheduleState.New or ScheduleState.Learning || options.MiniGameWeight <= 0)
            return ScheduleResult.FromRequest(request, grade);

        var result = _algorithm.Schedule(request, options);
        s.State = result.State;
        s.Ease = result.Ease;
        s.IntervalDays = result.IntervalDays;
        s.Repetitions = result.Repetitions;
        s.Lapses = result.Lapses;
        s.LearningStep = result.LearningStep;
        s.DueAt = result.DueAt;
        s.LastReviewedAt = now;
        _cards.SaveSchedule(s);
        return result;
    }
}
