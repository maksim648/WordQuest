using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;

namespace WordQuest.Application.Services;

public sealed class DuplicateWordException : Exception
{
    public DuplicateWordException(string word) : base($"Слово «{word}» уже є в цій колоді.") { }
}

public sealed class CardInput
{
    public string Word { get; init; } = string.Empty;
    public string Translation { get; init; } = string.Empty;
    public string Transcription { get; init; } = string.Empty;
    public string PartOfSpeech { get; init; } = string.Empty;
    public string Example { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public string ImagePath { get; init; } = string.Empty;
    public string AudioPath { get; init; } = string.Empty;
    public int? SourceId { get; init; }
}

public sealed record BulkAddResult(int Added, int SkippedDuplicates);

/// <summary>Картки: CRUD, пошук, дублікати, масові операції (FR-5 – FR-8).</summary>
public sealed class CardService
{
    private readonly ICardRepository _cards;
    private readonly AchievementService _achievements;
    private readonly IClock _clock;

    public CardService(ICardRepository cards, AchievementService achievements, IClock clock)
    {
        _cards = cards;
        _achievements = achievements;
        _clock = clock;
    }

    public CardWithSchedule? Get(int cardId) => _cards.Get(cardId);

    public IReadOnlyList<CardWithSchedule> GetByDeck(int deckId) => _cards.GetByDeck(deckId);

    public IReadOnlyList<CardWithSchedule> Search(CardFilter filter, int limit = 500) => _cards.Search(filter, limit);

    public bool IsDuplicate(int deckId, string word, int? excludeCardId = null)
        => _cards.IsWordInDeck(deckId, NormalizeWord(word), excludeCardId);

    public static string NormalizeWord(string? word) => (word ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Додає картку. Якщо слово вже є в колоді — повертає null (FR-8).</summary>
    public Card? AddCard(Profile profile, int deckId, CardInput input, bool createAchievementMetrics = true)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var word = (input.Word ?? string.Empty).Trim();
        if (word.Length == 0) throw new InvalidOperationException("Вкажіть слово.");
        if (IsDuplicate(deckId, word)) return null;

        var card = new Card
        {
            DeckId = deckId,
            Word = word,
            Translation = (input.Translation ?? string.Empty).Trim(),
            Transcription = (input.Transcription ?? string.Empty).Trim(),
            PartOfSpeech = (input.PartOfSpeech ?? string.Empty).Trim(),
            Example = (input.Example ?? string.Empty).Trim(),
            Note = (input.Note ?? string.Empty).Trim(),
            ImagePath = (input.ImagePath ?? string.Empty).Trim(),
            AudioPath = (input.AudioPath ?? string.Empty).Trim(),
            SourceId = input.SourceId,
            CreatedAt = _clock.Now,
        };
        card.Id = _cards.Create(card, NewSchedule(0));

        if (createAchievementMetrics)
            _achievements.Increment(profile, AchievementMetrics.CardsCreated, 1);
        return card;
    }

    /// <summary>Додає картки списком, пропускаючи дублікати (включно з дублями всередині списку).</summary>
    public BulkAddResult AddCards(Profile profile, int deckId, IEnumerable<CardInput> inputs, bool createAchievementMetrics = true, bool countAsImported = false)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var added = 0;
        var skipped = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var input in inputs)
        {
            var word = (input.Word ?? string.Empty).Trim();
            if (word.Length == 0) { skipped++; continue; }
            if (!seen.Add(word) || IsDuplicate(deckId, word)) { skipped++; continue; }

            var card = new Card
            {
                DeckId = deckId,
                Word = word,
                Translation = (input.Translation ?? string.Empty).Trim(),
                Transcription = (input.Transcription ?? string.Empty).Trim(),
                PartOfSpeech = (input.PartOfSpeech ?? string.Empty).Trim(),
                Example = (input.Example ?? string.Empty).Trim(),
                Note = (input.Note ?? string.Empty).Trim(),
                ImagePath = (input.ImagePath ?? string.Empty).Trim(),
                AudioPath = (input.AudioPath ?? string.Empty).Trim(),
                SourceId = input.SourceId,
                CreatedAt = _clock.Now,
            };
            _cards.Create(card, NewSchedule(0));
            added++;
        }

        if (createAchievementMetrics && added > 0)
            _achievements.Increment(profile, AchievementMetrics.CardsCreated, added);
        return new BulkAddResult(added, skipped);
    }

    public void UpdateCard(Card card, CardInput input)
    {
        var word = (input.Word ?? string.Empty).Trim();
        if (word.Length == 0) throw new InvalidOperationException("Вкажіть слово.");
        if (IsDuplicate(card.DeckId, word, card.Id)) throw new DuplicateWordException(word);

        card.Word = word;
        card.Translation = (input.Translation ?? string.Empty).Trim();
        card.Transcription = (input.Transcription ?? string.Empty).Trim();
        card.PartOfSpeech = (input.PartOfSpeech ?? string.Empty).Trim();
        card.Example = (input.Example ?? string.Empty).Trim();
        card.Note = (input.Note ?? string.Empty).Trim();
        card.ImagePath = (input.ImagePath ?? string.Empty).Trim();
        card.AudioPath = (input.AudioPath ?? string.Empty).Trim();
        card.SourceId = input.SourceId;
        _cards.Update(card);
    }

    public void DeleteCards(IReadOnlyList<int> cardIds)
    {
        if (cardIds.Count > 0) _cards.Delete(cardIds);
    }

    public void MoveCards(IReadOnlyList<int> cardIds, int targetDeckId)
    {
        if (cardIds.Count > 0) _cards.Move(cardIds, targetDeckId);
    }

    public void ResetProgress(IReadOnlyList<int> cardIds)
    {
        if (cardIds.Count > 0) _cards.ResetProgress(cardIds);
    }

    public void ResetDeckProgress(int deckId) => _cards.ResetProgressByDeck(deckId);

    public static CardSchedule NewSchedule(int cardId, double ease = 2.5) => new()
    {
        CardId = cardId,
        Ease = ease,
        IntervalDays = 0,
        Repetitions = 0,
        Lapses = 0,
        LearningStep = 0,
        State = ScheduleState.New,
        DueAt = DateTimeOffset.UnixEpoch,
    };
}
