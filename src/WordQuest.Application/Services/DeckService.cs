using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;

namespace WordQuest.Application.Services;

/// <summary>Керування колодами (FR-4) та їхніми зведеними показниками.</summary>
public sealed class DeckService
{
    private readonly IDeckRepository _decks;
    private readonly ICardRepository _cards;
    private readonly AchievementService _achievements;
    private readonly IClock _clock;

    public DeckService(IDeckRepository decks, ICardRepository cards, AchievementService achievements, IClock clock)
    {
        _decks = decks;
        _cards = cards;
        _achievements = achievements;
        _clock = clock;
    }

    public IReadOnlyList<Deck> GetDecks(int profileId, bool includeArchived = false)
        => _decks.GetByProfile(profileId, includeArchived);

    public Deck? GetDeck(int deckId) => _decks.Get(deckId);

    public IReadOnlyList<DeckSummary> GetSummaries(int profileId, bool includeArchived = false)
    {
        var decks = _decks.GetByProfile(profileId, includeArchived);
        var counts = _cards.GetCountsByDeck(profileId, _clock.Now);
        var list = new List<DeckSummary>(decks.Count);
        foreach (var deck in decks)
        {
            var c = counts.TryGetValue(deck.Id, out var x) ? x : new ScheduleCounts(0, 0, 0, 0, 0);
            list.Add(new DeckSummary
            {
                Deck = deck,
                TotalCards = c.Total,
                NewCards = c.New,
                LearningCards = c.Learning,
                ReviewCards = c.Review,
                MasteredCards = c.Mastered,
                DueCards = c.DueNow,
            });
        }
        return list;
    }

    public DeckSummary GetSummary(int deckId)
    {
        var deck = _decks.Get(deckId) ?? throw new InvalidOperationException("Колоду не знайдено.");
        var c = _cards.GetCounts(0, _clock.Now, deckId);
        return new DeckSummary
        {
            Deck = deck,
            TotalCards = c.Total,
            NewCards = c.New,
            LearningCards = c.Learning,
            ReviewCards = c.Review,
            MasteredCards = c.Mastered,
            DueCards = c.DueNow,
        };
    }

    public Deck Create(Profile profile, string name, string description = "", string sourceLang = "en", string targetLang = "uk", int? parentId = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0) throw new InvalidOperationException("Вкажіть назву колоди.");
        if (trimmed.Length > 80) trimmed = trimmed[..80];

        var deck = new Deck
        {
            ProfileId = profile.Id,
            Name = trimmed,
            Description = (description ?? string.Empty).Trim(),
            SourceLang = string.IsNullOrWhiteSpace(sourceLang) ? "en" : sourceLang,
            TargetLang = string.IsNullOrWhiteSpace(targetLang) ? "uk" : targetLang,
            ParentId = parentId,
            CreatedAt = _clock.Now,
        };
        deck.Id = _decks.Create(deck);

        _achievements.Increment(profile, AchievementMetrics.DecksCreated, 1);
        return deck;
    }

    public void Update(Deck deck)
    {
        if (string.IsNullOrWhiteSpace(deck.Name)) throw new InvalidOperationException("Вкажіть назву колоди.");
        deck.Name = deck.Name.Trim();
        _decks.Update(deck);
    }

    public void SetArchived(Deck deck, bool archived)
    {
        deck.IsArchived = archived;
        _decks.Update(deck);
    }

    public void Delete(int deckId) => _decks.Delete(deckId);
}
