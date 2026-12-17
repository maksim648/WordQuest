using System.Text.Json;
using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Entities;

namespace WordQuest.Application.Services;

public sealed record BackupExportResult(string Path, int Decks, int Cards);

/// <summary>Експорт/імпорт усього профілю одним файлом (FR-27).</summary>
public sealed class ProfileBackupService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IProfileRepository _profiles;
    private readonly IDeckRepository _decks;
    private readonly ICardRepository _cards;
    private readonly IReviewLogRepository _logs;
    private readonly IDailyStatsRepository _dailyStats;
    private readonly IGameResultRepository _games;
    private readonly IAchievementRepository _achievements;
    private readonly IProfileMetricRepository _metrics;
    private readonly ISettingsRepository _settings;
    private readonly ISourceRepository _sources;
    private readonly ITagRepository _tags;
    private readonly IClock _clock;

    public ProfileBackupService(
        IProfileRepository profiles,
        IDeckRepository decks,
        ICardRepository cards,
        IReviewLogRepository logs,
        IDailyStatsRepository dailyStats,
        IGameResultRepository games,
        IAchievementRepository achievements,
        IProfileMetricRepository metrics,
        ISettingsRepository settings,
        ISourceRepository sources,
        ITagRepository tags,
        IClock clock)
    {
        _profiles = profiles;
        _decks = decks;
        _cards = cards;
        _logs = logs;
        _dailyStats = dailyStats;
        _games = games;
        _achievements = achievements;
        _metrics = metrics;
        _settings = settings;
        _sources = sources;
        _tags = tags;
        _clock = clock;
    }

    public string ExportToJson(int profileId)
    {
        var profile = _profiles.Get(profileId) ?? throw new InvalidOperationException("Профіль не знайдено.");
        var dto = new BackupDto
        {
            ExportedAt = _clock.Now,
            Profile = new ProfileDto
            {
                Name = profile.Name, Avatar = profile.Avatar, Xp = profile.Xp, Level = profile.Level, Crystals = profile.Crystals,
                CreatedAt = profile.CreatedAt, CurrentStreak = profile.CurrentStreak, BestStreak = profile.BestStreak,
                Freezes = profile.Freezes, LastGoalDay = profile.LastGoalDay, LastGoalBonusDay = profile.LastGoalBonusDay,
            },
        };

        var decks = _decks.GetAllByProfile(profileId);
        var deckIds = decks.Select(d => d.Id).ToHashSet();
        foreach (var d in decks)
        {
            dto.Decks.Add(new DeckDto
            {
                OldId = d.Id, Name = d.Name, Description = d.Description, SourceLang = d.SourceLang, TargetLang = d.TargetLang,
                IsArchived = d.IsArchived, ParentId = d.ParentId is int pid && deckIds.Contains(pid) ? pid : null, CreatedAt = d.CreatedAt,
            });
        }

        var reviews = _logs.GetByProfile(profileId, 1_000_000).GroupBy(r => r.CardId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var deck in decks)
        {
            foreach (var item in _cards.GetByDeck(deck.Id))
            {
                var c = item.Card;
                var s = item.Schedule;
                var tagNames = _tags.GetTagsForCard(c.Id).Select(t => t.Name).ToList();
                dto.Cards.Add(new CardDto
                {
                    OldId = c.Id, DeckOldId = deck.Id, Word = c.Word, Translation = c.Translation, Transcription = c.Transcription,
                    PartOfSpeech = c.PartOfSpeech, Example = c.Example, Note = c.Note, ImagePath = c.ImagePath, AudioPath = c.AudioPath,
                    SourceOldId = c.SourceId, CreatedAt = c.CreatedAt, Tags = tagNames,
                    Ease = s.Ease, IntervalDays = s.IntervalDays, Repetitions = s.Repetitions, Lapses = s.Lapses, DueAt = s.DueAt,
                    State = s.State, LearningStep = s.LearningStep, LastReviewedAt = s.LastReviewedAt, FirstLearnedAt = s.FirstLearnedAt,
                });
                if (reviews.TryGetValue(c.Id, out var cardReviews))
                {
                    foreach (var r in cardReviews)
                    {
                        dto.ReviewLogs.Add(new ReviewLogDto
                        {
                            OldCardId = r.CardId, ReviewedAt = r.ReviewedAt, Grade = r.Grade, ResponseMs = r.ResponseMs, Mode = r.Mode,
                            IntervalBefore = r.IntervalBefore, IntervalAfter = r.IntervalAfter, XpAwarded = r.XpAwarded,
                        });
                    }
                }
            }
        }

        foreach (var s in _dailyStats.GetRange(profileId, new DateOnly(2000, 1, 1), new DateOnly(2100, 1, 1)))
            dto.DailyStats.Add(new DailyStatsDto { Date = s.Date, NewCards = s.NewCards, Reviews = s.Reviews, CorrectCount = s.CorrectCount, TimeSpentSec = s.TimeSpentSec, XpEarned = s.XpEarned });

        foreach (var g in _games.GetByProfile(profileId, null, 100000))
            dto.Games.Add(new GameResultDto { Mode = g.Mode, Difficulty = g.Difficulty, Score = g.Score, DurationSec = g.DurationSec, PlayedAt = g.PlayedAt });

        var catalog = _achievements.GetAll().ToDictionary(a => a.Id);
        foreach (var ua in _achievements.GetUnlocked(profileId))
        {
            if (catalog.TryGetValue(ua.AchievementId, out var a))
                dto.UnlockedAchievements.Add(new UnlockedAchievementDto { Code = a.Code, UnlockedAt = ua.UnlockedAt });
        }

        dto.Metrics = _metrics.GetAll(profileId);
        dto.Settings = _settings.GetAll(profileId).ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var src in _sources.GetByProfile(profileId))
            dto.Sources.Add(new SourceDto { OldId = src.Id, Title = src.Title, Type = src.Type, Path = src.Path, ImportedAt = src.ImportedAt });

        return JsonSerializer.Serialize(dto, Json);
    }

    public BackupExportResult ExportToFile(int profileId, string path)
    {
        var json = ExportToJson(profileId);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, json);
        var dto = JsonSerializer.Deserialize<BackupDto>(json, Json)!;
        return new BackupExportResult(path, dto.Decks.Count, dto.Cards.Count);
    }

    public int ImportFromJson(string json, string? nameOverride = null)
    {
        BackupDto? dto;
        try { dto = JsonSerializer.Deserialize<BackupDto>(json, Json); }
        catch (JsonException ex) { throw new InvalidOperationException("Файл резервної копії пошкоджено або має невідомий формат.", ex); }
        if (dto is null || dto.Format != BackupDto.FormatName || dto.Profile is null)
            throw new InvalidOperationException("Файл не є резервною копією профілю WordQuest.");

        var now = _clock.Now;
        var profile = new Profile
        {
            Name = string.IsNullOrWhiteSpace(nameOverride) ? dto.Profile.Name + " (копія)" : nameOverride!.Trim(),
            Avatar = dto.Profile.Avatar, Xp = dto.Profile.Xp, Level = dto.Profile.Level, Crystals = dto.Profile.Crystals,
            CreatedAt = dto.Profile.CreatedAt == default ? now : dto.Profile.CreatedAt,
            CurrentStreak = dto.Profile.CurrentStreak, BestStreak = dto.Profile.BestStreak, Freezes = dto.Profile.Freezes,
            LastGoalDay = dto.Profile.LastGoalDay, LastGoalBonusDay = dto.Profile.LastGoalBonusDay,
        };
        profile.Id = _profiles.Create(profile);

        var sourceMap = new Dictionary<int, int>();
        foreach (var s in dto.Sources)
        {
            var src = new Source { ProfileId = profile.Id, Title = s.Title, Type = s.Type, Path = s.Path ?? string.Empty, ImportedAt = s.ImportedAt };
            src.Id = _sources.Create(src);
            sourceMap[s.OldId] = src.Id;
        }

        var deckMap = new Dictionary<int, int>();
        foreach (var d in dto.Decks)
        {
            var deck = new Deck
            {
                ProfileId = profile.Id, Name = d.Name, Description = d.Description ?? string.Empty,
                SourceLang = string.IsNullOrWhiteSpace(d.SourceLang) ? "en" : d.SourceLang, TargetLang = string.IsNullOrWhiteSpace(d.TargetLang) ? "uk" : d.TargetLang,
                IsArchived = d.IsArchived, CreatedAt = d.CreatedAt == default ? now : d.CreatedAt,
            };
            deck.Id = _decks.Create(deck);
            deckMap[d.OldId] = deck.Id;
        }
        // Відновлюємо батьківські зв'язки колод після мапування ідентифікаторів.
        foreach (var d in dto.Decks)
        {
            if (d.ParentId is int parentOld && deckMap.TryGetValue(parentOld, out var parentNew) && deckMap.TryGetValue(d.OldId, out var ownNew))
            {
                var deck = _decks.Get(ownNew);
                if (deck is not null) { deck.ParentId = parentNew; _decks.Update(deck); }
            }
        }

        var tagCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var cardMap = new Dictionary<int, int>();
        foreach (var c in dto.Cards)
        {
            if (!deckMap.TryGetValue(c.DeckOldId, out var deckId)) continue;
            var card = new Card
            {
                DeckId = deckId, Word = c.Word, Translation = c.Translation ?? string.Empty, Transcription = c.Transcription ?? string.Empty,
                PartOfSpeech = c.PartOfSpeech ?? string.Empty, Example = c.Example ?? string.Empty, Note = c.Note ?? string.Empty,
                ImagePath = c.ImagePath ?? string.Empty, AudioPath = c.AudioPath ?? string.Empty,
                SourceId = c.SourceOldId is int so && sourceMap.TryGetValue(so, out var newSource) ? newSource : null,
                CreatedAt = c.CreatedAt == default ? now : c.CreatedAt,
            };
            var schedule = new CardSchedule
            {
                Ease = c.Ease <= 0 ? 2.5 : c.Ease, IntervalDays = c.IntervalDays, Repetitions = c.Repetitions, Lapses = c.Lapses,
                DueAt = c.DueAt, State = c.State, LearningStep = c.LearningStep, LastReviewedAt = c.LastReviewedAt, FirstLearnedAt = c.FirstLearnedAt,
            };
            card.Id = _cards.Create(card, schedule);
            _cards.SaveSchedule(schedule);
            cardMap[c.OldId] = card.Id;

            if (c.Tags is { Count: > 0 })
            {
                var ids = new List<int>();
                foreach (var tagName in c.Tags)
                {
                    if (string.IsNullOrWhiteSpace(tagName)) continue;
                    if (!tagCache.TryGetValue(tagName, out var tagId))
                    {
                        tagId = _tags.GetOrCreate(profile.Id, tagName.Trim());
                        tagCache[tagName] = tagId;
                    }
                    ids.Add(tagId);
                }
                _tags.SetCardTags(card.Id, ids);
            }
        }

        foreach (var r in dto.ReviewLogs)
        {
            if (!cardMap.TryGetValue(r.OldCardId, out var cardId)) continue;
            _logs.Add(new ReviewLog
            {
                CardId = cardId, ProfileId = profile.Id, ReviewedAt = r.ReviewedAt, Grade = r.Grade, ResponseMs = r.ResponseMs,
                Mode = r.Mode, IntervalBefore = r.IntervalBefore, IntervalAfter = r.IntervalAfter, XpAwarded = r.XpAwarded,
            });
        }

        foreach (var s in dto.DailyStats)
        {
            _dailyStats.Save(new DailyStats
            {
                ProfileId = profile.Id, Date = s.Date, NewCards = s.NewCards, Reviews = s.Reviews,
                CorrectCount = s.CorrectCount, TimeSpentSec = s.TimeSpentSec, XpEarned = s.XpEarned,
            });
        }

        foreach (var g in dto.Games)
        {
            _games.Add(new GameResult
            {
                ProfileId = profile.Id, Mode = g.Mode, Difficulty = g.Difficulty, Score = g.Score,
                DurationSec = g.DurationSec, PlayedAt = g.PlayedAt,
            });
        }

        foreach (var kv in dto.Metrics) _metrics.Set(profile.Id, kv.Key, kv.Value);
        foreach (var kv in dto.Settings) _settings.Set(profile.Id, kv.Key, kv.Value);

        var catalogByCode = _achievements.GetAll().GroupBy(a => a.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        foreach (var ua in dto.UnlockedAchievements)
        {
            if (catalogByCode.TryGetValue(ua.Code, out var achievementId))
                _achievements.Unlock(profile.Id, achievementId, ua.UnlockedAt);
        }

        return profile.Id;
    }

    public int ImportFromFile(string path, string? nameOverride = null)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Файл резервної копії не знайдено.", path);
        return ImportFromJson(File.ReadAllText(path), nameOverride);
    }

    private sealed class BackupDto
    {
        public const string FormatName = "wordquest-profile";
        public string Format { get; set; } = FormatName;
        public int Version { get; set; } = 1;
        public DateTimeOffset ExportedAt { get; set; }
        public ProfileDto? Profile { get; set; }
        public List<DeckDto> Decks { get; set; } = new();
        public List<CardDto> Cards { get; set; } = new();
        public List<ReviewLogDto> ReviewLogs { get; set; } = new();
        public List<DailyStatsDto> DailyStats { get; set; } = new();
        public List<GameResultDto> Games { get; set; } = new();
        public List<UnlockedAchievementDto> UnlockedAchievements { get; set; } = new();
        public Dictionary<string, long> Metrics { get; set; } = new();
        public Dictionary<string, string> Settings { get; set; } = new();
        public List<SourceDto> Sources { get; set; } = new();
    }

    private sealed class ProfileDto
    {
        public string Name { get; set; } = "Профіль";
        public string Avatar { get; set; } = "🦉";
        public long Xp { get; set; }
        public int Level { get; set; } = 1;
        public int Crystals { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public int CurrentStreak { get; set; }
        public int BestStreak { get; set; }
        public int Freezes { get; set; }
        public DateOnly? LastGoalDay { get; set; }
        public DateOnly? LastGoalBonusDay { get; set; }
    }

    private sealed class DeckDto
    {
        public int OldId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string SourceLang { get; set; } = "en";
        public string TargetLang { get; set; } = "uk";
        public bool IsArchived { get; set; }
        public int? ParentId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
    }

    private sealed class CardDto
    {
        public int OldId { get; set; }
        public int DeckOldId { get; set; }
        public string Word { get; set; } = string.Empty;
        public string Translation { get; set; } = string.Empty;
        public string Transcription { get; set; } = string.Empty;
        public string PartOfSpeech { get; set; } = string.Empty;
        public string Example { get; set; } = string.Empty;
        public string Note { get; set; } = string.Empty;
        public string ImagePath { get; set; } = string.Empty;
        public string AudioPath { get; set; } = string.Empty;
        public int? SourceOldId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public List<string> Tags { get; set; } = new();
        public double Ease { get; set; } = 2.5;
        public int IntervalDays { get; set; }
        public int Repetitions { get; set; }
        public int Lapses { get; set; }
        public DateTimeOffset DueAt { get; set; }
        public ScheduleState State { get; set; }
        public int LearningStep { get; set; }
        public DateTimeOffset? LastReviewedAt { get; set; }
        public DateTimeOffset? FirstLearnedAt { get; set; }
    }

    private sealed class ReviewLogDto
    {
        public int OldCardId { get; set; }
        public DateTimeOffset ReviewedAt { get; set; }
        public Grade Grade { get; set; }
        public int ResponseMs { get; set; }
        public ReviewMode Mode { get; set; }
        public int IntervalBefore { get; set; }
        public int IntervalAfter { get; set; }
        public int XpAwarded { get; set; }
    }

    private sealed class DailyStatsDto
    {
        public DateOnly Date { get; set; }
        public int NewCards { get; set; }
        public int Reviews { get; set; }
        public int CorrectCount { get; set; }
        public int TimeSpentSec { get; set; }
        public int XpEarned { get; set; }
    }

    private sealed class GameResultDto
    {
        public GameMode Mode { get; set; }
        public int Difficulty { get; set; }
        public int Score { get; set; }
        public int DurationSec { get; set; }
        public DateTimeOffset PlayedAt { get; set; }
    }

    private sealed class UnlockedAchievementDto
    {
        public string Code { get; set; } = string.Empty;
        public DateTimeOffset UnlockedAt { get; set; }
    }

    private sealed class SourceDto
    {
        public int OldId { get; set; }
        public string Title { get; set; } = string.Empty;
        public SourceType Type { get; set; }
        public string Path { get; set; } = string.Empty;
        public DateTimeOffset ImportedAt { get; set; }
    }
}
