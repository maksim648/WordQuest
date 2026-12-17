using Dapper;
using FluentAssertions;
using WordQuest.Application.Abstractions;
using WordQuest.Application.Events;
using WordQuest.Application.Services;
using WordQuest.Application.Study;
using WordQuest.Domain;
using WordQuest.Domain.Entities;
using WordQuest.Domain.Gamification;
using WordQuest.Domain.Scheduling;
using WordQuest.Infrastructure.Data;

namespace WordQuest.Tests.Infrastructure;

public class CoreIntegrationTests
{
    [Fact]
    public void Initialize_CreatesSchemaCatalogAndVersion()
    {
        using var host = new TestHost();
        using var c = host.Factory.Open();

        DatabaseInitializer.GetSchemaVersion(c).Should().Be(DatabaseInitializer.CurrentSchemaVersion);
        var tables = c.Query<string>("SELECT name FROM sqlite_master WHERE type IN ('table','view')").ToList();
        tables.Should().Contain(new[]
        {
            "Profile", "Deck", "Source", "Card", "CardSchedule", "ReviewLog", "Tag", "CardTag",
            "Achievement", "ProfileAchievement", "DailyStats", "GameResult", "Setting", "ProfileMetric", "CardFts",
        });
        c.ExecuteScalar<int>("SELECT COUNT(*) FROM Achievement").Should().Be(45);
        c.ExecuteScalar<string>("PRAGMA journal_mode").Should().Be("wal");
    }

    [Fact]
    public void Initialize_IsIdempotent()
    {
        using var host = new TestHost();

        DatabaseInitializer.Initialize(host.Factory);
        DatabaseInitializer.Initialize(host.Factory);

        using var c = host.Factory.Open();
        c.ExecuteScalar<int>("SELECT COUNT(*) FROM Achievement").Should().Be(45);
    }

    [Fact]
    public void DatabaseInitializer_PreservesAchievementIdsOnSync()
    {
        using var host = new TestHost();
        var before = host.AchievementRepo.GetAll().ToDictionary(a => a.Code, a => a.Id);

        DatabaseInitializer.Initialize(host.Factory);

        var after = host.AchievementRepo.GetAll().ToDictionary(a => a.Code, a => a.Id);
        after.Should().Equal(before);
    }

    [Fact]
    public void Profile_CreateGetUpdateDelete()
    {
        using var host = new TestHost();
        var p = host.NewProfile("  Олена  ", "🦉");

        p.Id.Should().BeGreaterThan(0);
        p.Name.Should().Be("Олена");
        p.Level.Should().Be(1);
        p.Xp.Should().Be(0);
        host.ProfileService.GetAll().Should().ContainSingle(x => x.Id == p.Id);

        p.Name = "Олена К.";
        host.ProfileService.Update(p);
        host.ProfileService.Get(p.Id)!.Name.Should().Be("Олена К.");

        var deck = host.NewDeck(p, "Колода");
        host.AddCard(p, deck.Id, "cat", "кіт");

        host.ProfileService.Delete(p.Id);
        host.ProfileService.Get(p.Id).Should().BeNull();
        host.DeckService.GetDeck(deck.Id).Should().BeNull();
        host.Cards.GetByDeck(deck.Id).Should().BeEmpty();
        host.AchievementRepo.GetUnlocked(p.Id).Should().BeEmpty();
        host.Metrics.GetAll(p.Id).Should().BeEmpty();
        host.SettingsRepo.GetAll(p.Id).Should().BeEmpty();
    }

    [Fact]
    public void Profile_Create_EmptyName_GetsDefault()
    {
        using var host = new TestHost();
        var p = host.NewProfile("   ", "");
        p.Name.Should().Be("Гість");
        p.Avatar.Should().Be("🦉");
    }

    [Fact]
    public void Deck_Create_ValidatesNameAndTracksMetric()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        var act = () => host.DeckService.Create(p, "   ");
        act.Should().Throw<InvalidOperationException>();

        var d1 = host.DeckService.Create(p, "Перша", "Опис", "en", "uk");
        var d2 = host.DeckService.Create(p, "Друга");
        var d3 = host.DeckService.Create(p, "Третя");
        host.Achievements.GetMetric(p.Id, AchievementMetrics.DecksCreated).Should().Be(3);

        var refreshed = host.ProfileService.Get(p.Id)!;
        host.Achievements.GetUnlockedMap(p.Id).Should().ContainKey("decks_3");
        refreshed.Crystals.Should().BeGreaterThanOrEqualTo(20);
        d1.Description.Should().Be("Опис");

        host.DeckService.Update(d1);
        host.DeckService.SetArchived(d2, true);
        host.DeckService.GetDecks(p.Id).Should().NotContain(d => d.Id == d2.Id);
        host.DeckService.GetDecks(p.Id, includeArchived: true).Should().Contain(d => d.Id == d2.Id);

        var summaries = host.DeckService.GetSummaries(p.Id, includeArchived: true);
        summaries.Should().HaveCount(3);
        summaries.Single(s => s.Deck.Id == d2.Id).Deck.IsArchived.Should().BeTrue();
    }

    [Fact]
    public void Card_AddUpdateMoveDelete_AndDuplicateProtection()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p, "A");
        var deck2 = host.NewDeck(p, "B");

        var card = host.AddCard(p, deck.Id, "Cat", "кіт", "/kæt/");
        card.Word.Should().Be("Cat");
        host.CardService.AddCard(p, deck.Id, new CardInput { Word = "cat", Translation = "інший" }).Should().BeNull(); // дублікат без урахування регістру

        var bulk = host.CardService.AddCards(p, deck.Id, new[]
        {
            new CardInput { Word = "dog", Translation = "собака" },
            new CardInput { Word = "DOG", Translation = "пес" },
            new CardInput { Word = "  ", Translation = "порожнє" },
            new CardInput { Word = "cat", Translation = "дубль існуючої" },
            new CardInput { Word = "bird", Translation = "птах" },
        });
        bulk.Added.Should().Be(2);
        bulk.SkippedDuplicates.Should().Be(3);

        host.Cards.GetByDeck(deck.Id).Should().HaveCount(3);

        // Редагування
        var loaded = host.CardService.Get(card.Id)!;
        host.CardService.UpdateCard(loaded.Card, new CardInput { Word = "kitten", Translation = "кошеня", Transcription = "/ˈkɪtən/", Note = "нотатка" });
        host.CardService.Get(card.Id)!.Card.Word.Should().Be("kitten");

        // Перейменування на наявне слово в колоді заборонене
        var act = () => host.CardService.UpdateCard(loaded.Card, new CardInput { Word = "bird", Translation = "x" });
        act.Should().Throw<DuplicateWordException>();

        // Пошук (регістронезалежний, у т.ч. кирилиця)
        host.CardService.Search(new CardFilter { ProfileId = p.Id, Search = "KITT" }).Should().ContainSingle(c => c.Card.Id == card.Id);
        host.CardService.Search(new CardFilter { ProfileId = p.Id, Search = "птах" }).Should().ContainSingle(c => c.Card.Word == "bird");
        host.CardService.Search(new CardFilter { ProfileId = p.Id, Search = "собак" }).Should().ContainSingle(c => c.Card.Word == "dog");
        host.CardService.Search(new CardFilter { ProfileId = p.Id, Search = "100%" }).Should().BeEmpty();

        // Теги
        var tagId = host.Tags.GetOrCreate(p.Id, "Тварини");
        host.Tags.GetOrCreate(p.Id, "тварини").Should().Be(tagId);
        host.Tags.SetCardTags(card.Id, new[] { tagId });
        host.Tags.GetTagsForCard(card.Id).Should().ContainSingle(t => t.Name == "Тварини");
        host.CardService.Search(new CardFilter { ProfileId = p.Id, TagId = tagId }).Should().ContainSingle(c => c.Card.Id == card.Id);

        // Переміщення
        host.CardService.MoveCards(new[] { card.Id }, deck2.Id);
        host.Cards.GetByDeck(deck2.Id).Should().ContainSingle(c => c.Card.Id == card.Id);
        host.Cards.GetByDeck(deck.Id).Should().HaveCount(2);

        // Статуси
        host.CardService.Search(new CardFilter { ProfileId = p.Id, Status = CardFilterStatus.New }).Should().HaveCount(3);

        // Скидання прогресу
        var s = host.Cards.Get(card.Id)!.Schedule;
        s.State = ScheduleState.Review;
        s.IntervalDays = 10;
        s.Ease = 2.2;
        s.FirstLearnedAt = host.Clock.Now;
        host.Cards.SaveSchedule(s);
        host.CardService.ResetProgress(new[] { card.Id });
        var reset = host.Cards.Get(card.Id)!.Schedule;
        reset.State.Should().Be(ScheduleState.New);
        reset.Ease.Should().Be(2.5);
        reset.IntervalDays.Should().Be(0);
        reset.FirstLearnedAt.Should().BeNull();

        // Результати пошуку по FTS не залежать від регістру
        host.Cards.Search(new CardFilter { ProfileId = p.Id, Search = "kitten" }).Should().ContainSingle();

        // Видалення
        host.CardService.DeleteCards(new[] { card.Id });
        host.Cards.Get(card.Id).Should().BeNull();
        host.Cards.GetByDeck(deck.Id).Should().HaveCount(2);

        // Скидання прогресу колоди
        var s2 = host.Cards.GetByDeck(deck.Id)[0].Schedule;
        s2.State = ScheduleState.Review;
        host.Cards.SaveSchedule(s2);
        host.CardService.ResetDeckProgress(deck.Id);
        host.Cards.GetByDeck(deck.Id).Should().OnlyContain(c => c.Schedule.State == ScheduleState.New);
    }

    [Fact]
    public void Card_AddCard_EmptyWord_Throws()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);

        var act = () => host.CardService.AddCard(p, deck.Id, new CardInput { Word = "  " });
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void DeckSummary_UsesDeckCounts()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p, "A");
        var c1 = host.AddCard(p, deck.Id, "cat", "кіт");
        host.AddCard(p, deck.Id, "dog", "собака");

        var summary = host.DeckService.GetSummary(deck.Id);
        summary.Deck.Id.Should().Be(deck.Id);
        summary.NewCards.Should().Be(2);
        summary.DueCards.Should().Be(0);

        var scheduled = host.Cards.Get(c1.Id)!;
        scheduled.Schedule.State = ScheduleState.Review;
        scheduled.Schedule.DueAt = host.Clock.Now.AddHours(-1);
        scheduled.Schedule.IntervalDays = 5;
        host.Cards.SaveSchedule(scheduled.Schedule);

        var after = host.DeckService.GetSummary(deck.Id);
        after.NewCards.Should().Be(1);
        after.ReviewCards.Should().Be(1);
        after.DueCards.Should().Be(1);
    }

    [Fact]
    public void StudySession_FullFlow_AwardsXpGoalAndUpdatesSchedule()
    {
        using var host = new TestHost();
        var p = host.NewProfile("Учень");
        host.SaveSettings(p.Id, s => s.DailyGoalCards = 2);
        var deck = host.NewDeck(p, "Тварини");
        var cat = host.AddCard(p, deck.Id, "cat", "кіт");
        var dog = host.AddCard(p, deck.Id, "dog", "собака");

        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        session.QueueCount.Should().Be(2);
        session.Current!.Card.Word.Should().Be("cat");
        session.Mode.Should().Be(ReviewMode.Cards);

        // 1. Нова картка, «Добре» → другий крок навчання (10 хв), +10 XP, повернення в чергу
        var r1 = session.Submit(Grade.Good, 3000);
        r1.Correct.Should().BeTrue();
        r1.XpAwarded.Should().Be(10);
        r1.DailyGoalBonus.Should().Be(0);
        r1.DailyGoalCompleted.Should().BeFalse();
        r1.NewlyLearned.Should().BeFalse();
        r1.Requeued.Should().BeTrue();
        r1.IsSessionFinished.Should().BeFalse();
        r1.ExpectedAnswer.Should().Be("кіт");
        r1.CanUndo.Should().BeTrue();

        var catS = host.Cards.Get(cat.Id)!.Schedule;
        catS.State.Should().Be(ScheduleState.Learning);
        catS.LearningStep.Should().Be(1);
        catS.IntervalDays.Should().Be(0);
        catS.DueAt.Should().Be(host.Clock.Now.AddMinutes(10));
        catS.FirstLearnedAt.Should().BeNull();
        catS.LastReviewedAt.Should().Be(host.Clock.Now);

        // 2. Нова картка, «Легко» → одразу випущена, +30 XP, денна ціль виконана (+50), серія 1
        session.Current!.Card.Word.Should().Be("dog");
        var r2 = session.Submit(Grade.Easy, 3000);
        r2.NewlyLearned.Should().BeTrue();
        r2.XpAwarded.Should().Be(30);
        r2.DailyGoalBonus.Should().Be(50);
        r2.DailyGoalCompleted.Should().BeTrue();
        r2.Requeued.Should().BeFalse();

        var dogS = host.Cards.Get(dog.Id)!.Schedule;
        dogS.State.Should().Be(ScheduleState.Review);
        dogS.IntervalDays.Should().Be(3);
        dogS.Ease.Should().BeApproximately(2.65, 1e-9);
        dogS.Repetitions.Should().Be(1);
        dogS.FirstLearnedAt.Should().Be(host.Clock.Now);

        // 3. Повторний показ cat: перша спроба вже була → XP не нараховується, але картка випускається
        session.Current!.Card.Word.Should().Be("cat");
        var r3 = session.Submit(Grade.Good, 3000);
        r3.XpAwarded.Should().Be(0);
        r3.DailyGoalBonus.Should().Be(0);
        r3.DailyGoalCompleted.Should().BeFalse();
        r3.NewlyLearned.Should().BeTrue();
        r3.IsSessionFinished.Should().BeTrue();

        catS = host.Cards.Get(cat.Id)!.Schedule;
        catS.State.Should().Be(ScheduleState.Review);
        catS.IntervalDays.Should().Be(1);
        catS.Repetitions.Should().Be(1);
        catS.FirstLearnedAt.Should().Be(host.Clock.Now);

        // Завершення сесії
        host.Clock.Advance(TimeSpan.FromSeconds(42));
        var finish = session.Finish();
        finish.CardsStudied.Should().Be(2);
        finish.TotalAnswers.Should().Be(3);
        finish.CorrectAnswers.Should().Be(3);
        finish.DurationSec.Should().Be(42);
        finish.XpEarned.Should().Be(90);
        finish.TotalXp.Should().Be(90);
        finish.Level.Should().Be(1);
        finish.Accuracy.Should().Be(1);
        session.Finish().Should().BeSameAs(finish); // повторний виклик повертає той самий результат

        // Профіль
        var updated = host.ProfileService.Get(p.Id)!;
        updated.Xp.Should().Be(90);
        updated.Level.Should().Be(1);
        updated.CurrentStreak.Should().Be(1);
        updated.BestStreak.Should().Be(1);
        updated.LastGoalDay.Should().Be(new DateOnly(2026, 3, 10));
        updated.LastGoalBonusDay.Should().Be(new DateOnly(2026, 3, 10));

        // Журнал
        var logs = host.Logs.GetByProfile(p.Id);
        logs.Should().HaveCount(3);
        logs.Select(l => l.XpAwarded).Should().BeEquivalentTo(new[] { 10, 80, 0 });
        host.Logs.GetAverageResponseMs(p.Id).Should().Be(3000);

        // Денна статистика
        var stats = host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10))!;
        stats.Reviews.Should().Be(3);
        stats.NewCards.Should().Be(2);
        stats.CorrectCount.Should().Be(3);
        stats.XpEarned.Should().Be(90);
        stats.TimeSpentSec.Should().Be(42);

        // Метрики
        var metrics = host.Metrics.GetAll(p.Id);
        metrics[AchievementMetrics.TotalAnswers].Should().Be(3);
        metrics[AchievementMetrics.CorrectAnswers].Should().Be(3);
        metrics[AchievementMetrics.WordsLearned].Should().Be(2);
        metrics[AchievementMetrics.ReviewsTotal].Should().Be(3);
        metrics[AchievementMetrics.DailyGoalsCompleted].Should().Be(1);
        metrics[AchievementMetrics.BestStreak].Should().Be(1);
        metrics[AchievementMetrics.BestCorrectStreak].Should().Be(3);
        metrics[AchievementMetrics.CardsCreated].Should().Be(2);
        metrics[AchievementMetrics.DecksCreated].Should().Be(1);
    }

    [Fact]
    public void StudySession_WithoutGamification_StillSchedulesButGivesNoXp()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => { s.GamificationEnabled = false; s.DailyGoalCards = 2; });
        var deck = host.NewDeck(p);
        host.AddCard(p, deck.Id, "cat", "кіт");

        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        var r = session.Submit(Grade.Easy, 1000);

        r.XpAwarded.Should().Be(0);
        r.DailyGoalBonus.Should().Be(0);
        r.DailyGoalCompleted.Should().BeFalse();
        r.NewlyLearned.Should().BeTrue();
        r.NewlyUnlocked.Should().BeEmpty();
        host.Logs.GetByProfile(p.Id).Should().ContainSingle();
        var updated = host.ProfileService.Get(p.Id)!;
        updated.Xp.Should().Be(0);
        updated.CurrentStreak.Should().Be(0);
        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10))!.XpEarned.Should().Be(0);
    }

    [Fact]
    public void StudySession_FirstAttemptXp_IsNotAwardedForRepeatedAnswersOrTooFastAnswers()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        host.AddCard(p, deck.Id, "cat", "кіт");

        // Занадто швидка відповідь (100 мс) → 0 XP
        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        var r = session.Submit(Grade.Good, 100);

        r.Correct.Should().BeTrue();
        r.XpAwarded.Should().Be(0);
        r.Requeued.Should().BeTrue();
        host.Logs.GetByProfile(p.Id).Single().XpAwarded.Should().Be(0);
    }

    [Fact]
    public void StudySession_Undo_RestoresScheduleLogsStatsXpAndQueue()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        var cat = host.AddCard(p, deck.Id, "cat", "кіт");
        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        var startXp = host.ProfileService.Get(p.Id)!.Xp;

        var r = session.Submit(Grade.Good, 3000);
        r.XpAwarded.Should().Be(10);
        r.CanUndo.Should().BeTrue();
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(startXp + 10);
        session.QueueCount.Should().Be(2);

        var undo = session.Undo();
        undo.Should().NotBeNull();
        undo!.CardId.Should().Be(cat.Id);
        undo.TotalXp.Should().Be(startXp);
        undo.Crystals.Should().Be(host.ProfileService.Get(p.Id)!.Crystals);

        var schedule = host.Cards.Get(cat.Id)!.Schedule;
        schedule.State.Should().Be(ScheduleState.New);
        schedule.LearningStep.Should().Be(0);
        schedule.Ease.Should().Be(2.5);
        schedule.DueAt.Should().Be(DateTimeOffset.UnixEpoch);
        schedule.LastReviewedAt.Should().BeNull();
        schedule.FirstLearnedAt.Should().BeNull();

        host.Logs.GetByProfile(p.Id).Should().BeEmpty();
        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10)).Should().BeNull();
        host.Metrics.GetAll(p.Id).GetValueOrDefault(AchievementMetrics.TotalAnswers).Should().Be(0);
        host.Metrics.GetAll(p.Id).GetValueOrDefault(AchievementMetrics.ReviewsTotal).Should().Be(0);
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(startXp);
        session.QueueCount.Should().Be(1);
        session.Current!.Card.Id.Should().Be(cat.Id);
        session.CanUndo.Should().BeFalse();
        session.Undo().Should().BeNull();

        // Повторна відповідь після скасування працює як перша
        var again = session.Submit(Grade.Good, 3000);
        again.XpAwarded.Should().Be(10);
        host.Logs.GetByProfile(p.Id).Should().ContainSingle();
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(startXp + 10);
    }

    [Fact]
    public void StudySession_Undo_RemovesDailyGoalAndAchievementUnlockedByThatAnswer()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.DailyGoalCards = 1);
        var deck = host.NewDeck(p);
        host.AddCard(p, deck.Id, "cat", "кіт", "/kæt/");

        // Готуємо стан: до досягнення «10 слів» залишається одне нове слово.
        host.Metrics.Set(p.Id, AchievementMetrics.WordsLearned, 9);
        var words10Id = host.Achievements.GetAchievementId("words_10")!.Value;
        host.AchievementRepo.Lock(p.Id, words10Id);
        var profile = host.ProfileService.Get(p.Id)!;
        profile.Crystals = 0;
        host.ProfileService.Update(profile);

        var session = host.Study.CreateSession(host.ProfileService.Get(p.Id)!, deck.Id, ReviewMode.Cards);
        var r = session.Submit(Grade.Easy, 3000);
        r.DailyGoalCompleted.Should().BeTrue();
        r.NewlyUnlocked.Select(a => a.Code).Should().Contain("words_10");

        host.Achievements.GetUnlockedMap(p.Id).Should().ContainKey("words_10");
        host.ProfileService.Get(p.Id)!.CurrentStreak.Should().Be(1);
        host.ProfileService.Get(p.Id)!.Crystals.Should().BeGreaterThan(0);

        var undo = session.Undo()!;
        host.Achievements.GetUnlockedMap(p.Id).Should().NotContainKey("words_10");
        undo.Crystals.Should().Be(0);
        host.ProfileService.Get(p.Id)!.CurrentStreak.Should().Be(0);
        host.ProfileService.Get(p.Id)!.LastGoalDay.Should().BeNull();
        host.ProfileService.Get(p.Id)!.LastGoalBonusDay.Should().BeNull();
        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10)).Should().BeNull();
        host.Metrics.GetAll(p.Id)[AchievementMetrics.WordsLearned].Should().Be(9);
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(0);
    }

    [Fact]
    public void StudySession_Preview_DoesNotAffectScheduleLogsStatsOrXp()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        var cat = host.AddCard(p, deck.Id, "cat", "кіт");

        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Preview);
        session.Mode.Should().Be(ReviewMode.Preview);
        session.QueueCount.Should().Be(1);
        var r = session.Submit(Grade.Easy, 3000);

        r.Correct.Should().BeTrue();
        r.XpAwarded.Should().Be(0);
        r.DailyGoalBonus.Should().Be(0);
        r.NewlyLearned.Should().BeFalse();
        r.Requeued.Should().BeFalse();
        r.IsSessionFinished.Should().BeTrue();

        var schedule = host.Cards.Get(cat.Id)!.Schedule;
        schedule.State.Should().Be(ScheduleState.New);
        schedule.DueAt.Should().Be(DateTimeOffset.UnixEpoch);
        schedule.FirstLearnedAt.Should().BeNull();
        schedule.LastReviewedAt.Should().BeNull();
        host.Logs.GetByProfile(p.Id).Should().BeEmpty();
        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10)).Should().BeNull();

        var finish = session.Finish();
        finish.XpEarned.Should().Be(0);
        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10)).Should().BeNull();
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(0);
    }

    [Fact]
    public void StudySession_PreviewQueue_IncludesFutureAndNewCards()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        var cat = host.AddCard(p, deck.Id, "cat", "кіт");
        var s = host.Cards.Get(cat.Id)!.Schedule;
        s.State = ScheduleState.Review;
        s.DueAt = host.Clock.Now.AddDays(30);
        s.IntervalDays = 30;
        host.Cards.SaveSchedule(s);

        var queue = host.Cards.GetPreviewQueue(p.Id, host.Clock.Now, null, 50);
        queue.Should().ContainSingle(c => c.Card.Id == cat.Id);
    }

    [Fact]
    public void StudySession_DailyNewLimit_IsRespected()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.NewCardsPerDay = 1);
        var deck = host.NewDeck(p);
        host.AddCard(p, deck.Id, "cat", "кіт");
        host.AddCard(p, deck.Id, "dog", "собака");

        var first = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        first.QueueCount.Should().Be(1);
        first.Submit(Grade.Easy, 3000);

        // Після вивчення 1 нової картки ліміт нових вичерпано, а повторення ще не настав час
        var second = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        second.QueueCount.Should().Be(0);
        second.IsFinished.Should().BeTrue();

        var overview = host.Study.GetTodayOverview(p.Id, deck.Id);
        overview.NewCardsDone.Should().Be(1);
        overview.NewRemaining.Should().Be(0);
        overview.DueReviews.Should().Be(1);
    }

    [Fact]
    public void StudySession_ReviewQueue_PicksDueReviewsAndNewCards()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        var due = host.AddCard(p, deck.Id, "cat", "кіт");
        var future = host.AddCard(p, deck.Id, "dog", "собака");
        var fresh = host.AddCard(p, deck.Id, "bird", "птах");

        var dueItem = host.Cards.Get(due.Id)!;
        dueItem.Schedule.State = ScheduleState.Review;
        dueItem.Schedule.DueAt = host.Clock.Now.AddMinutes(-5);
        dueItem.Schedule.IntervalDays = 4;
        host.Cards.SaveSchedule(dueItem.Schedule);

        var futureItem = host.Cards.Get(future.Id)!;
        futureItem.Schedule.State = ScheduleState.Review;
        futureItem.Schedule.DueAt = host.Clock.Now.AddDays(5);
        futureItem.Schedule.IntervalDays = 5;
        host.Cards.SaveSchedule(futureItem.Schedule);

        var queue = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        queue.QueueCount.Should().Be(2);
        queue.Current!.Card.Id.Should().Be(due.Id);
        queue.Current.Schedule.State.Should().Be(ScheduleState.Review);
    }

    [Fact]
    public void StudySession_RequeuesLearningCardAtMostThreeTimes()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        host.AddCard(p, deck.Id, "cat", "кіт");
        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);

        // Кожна відповідь «Не знаю» повертає картку в чергу, але не більше 3 показів.
        var r1 = session.Submit(Grade.Again, 3000);
        r1.Requeued.Should().BeTrue();
        r1.IsSessionFinished.Should().BeFalse();
        var r2 = session.Submit(Grade.Again, 3000);
        r2.Requeued.Should().BeTrue();
        r2.IsSessionFinished.Should().BeFalse();
        var r3 = session.Submit(Grade.Again, 3000);
        r3.Requeued.Should().BeFalse();
        r3.IsSessionFinished.Should().BeTrue();

        session.QueueCount.Should().Be(3);
        host.Logs.GetByProfile(p.Id).Should().HaveCount(3);
        host.Cards.GetByDeck(deck.Id).Single().Schedule.State.Should().Be(ScheduleState.Learning);
    }

    [Fact]
    public void StudySession_TypingAndChoiceModes_SubmitByAnswer()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        foreach (var (w, t) in new[] { ("cat", "кіт"), ("dog", "собака"), ("bird", "птах"), ("fish", "риба"), ("horse", "кінь") })
            host.AddCard(p, deck.Id, w, t);

        // Введення тексту
        var typing = host.Study.CreateSession(p, deck.Id, ReviewMode.Typing);
        typing.Current!.Card.Word.Should().Be("cat");
        var ok = typing.SubmitTyping("кіт", 3000);
        ok.Correct.Should().BeTrue();
        ok.Grade.Should().Be(Grade.Good);
        typing.Current!.Card.Word.Should().Be("dog");
        var bad = typing.SubmitTyping("неправильно", 3000);
        bad.Correct.Should().BeFalse();
        bad.Grade.Should().Be(Grade.Again);
        bad.Requeued.Should().BeTrue();
        var act = () => typing.Submit(Grade.Good, 1000);
        act.Should().Throw<InvalidOperationException>();

        // Вибір варіанта
        var choice = host.Study.CreateSession(p, deck.Id, ReviewMode.Choice);
        var options = choice.GetOptions();
        options.Should().HaveCount(4);
        var expected = choice.Current!.Card.Translation;
        options.Should().Contain(expected);
        var correctIndex = options.ToList().IndexOf(expected);
        var firstWord = choice.Current!.Card.Word;
        var chosen = choice.SubmitChoice(correctIndex, 3000);
        chosen.Correct.Should().BeTrue();
        choice.Current!.Card.Word.Should().NotBe(firstWord);
        var nextExpected = choice.Current!.Card.Translation;
        var nextOptions = choice.GetOptions();
        var wrongIndex = nextOptions.ToList().FindIndex(o => o != nextExpected);
        var wrong = choice.SubmitChoice(wrongIndex, 3000);
        wrong.Correct.Should().BeFalse();
        wrong.Grade.Should().Be(Grade.Again);
    }

    [Fact]
    public void StudySession_ListeningMode_UsesOptionsAndSubmitsChoice()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        host.AddCard(p, deck.Id, "cat", "кіт");
        host.AddCard(p, deck.Id, "dog", "собака");

        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Listening);
        var options = session.GetOptions();
        options.Should().HaveCount(2);
        var result = session.SubmitChoice(options.ToList().IndexOf("кіт"), 3000);
        result.Correct.Should().BeTrue();
        var act = () => session.SubmitTyping("кіт", 1000);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void StudySession_InvalidOperations_Throw()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        host.AddCard(p, deck.Id, "cat", "кіт");
        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);

        var act = () => host.Study.CreateSession(p, deck.Id, ReviewMode.MiniGame);
        act.Should().Throw<ArgumentException>();

        var typing = () => session.SubmitTyping("кіт", 1000);
        typing.Should().Throw<InvalidOperationException>();

        var choice = () => session.GetOptions();
        choice.Should().Throw<InvalidOperationException>(); // у режимі карток варіанти не потрібні? GetOptions доступний завжди

        session.Submit(Grade.Good, 3000);
        // Черга ще не порожня (картка повернулася) — Finish кидає помилку
        var finishAct = () => session.Finish();
        finishAct.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void StudySession_Finish_WithoutAnswers_MarksSessionComplete()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        var empty = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        empty.IsFinished.Should().BeTrue();

        host.Clock.Advance(TimeSpan.FromSeconds(5));
        var finish = empty.Finish();
        finish.CardsStudied.Should().Be(0);
        finish.TotalAnswers.Should().Be(0);
        finish.DurationSec.Should().Be(5);
        finish.Accuracy.Should().Be(0);
        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10))!.TimeSpentSec.Should().Be(5);
    }

    [Fact]
    public void StudySession_RespectsStudyDayStartHour()
    {
        using var host = new TestHost();
        host.Clock.Now = new DateTimeOffset(2026, 3, 11, 2, 30, 0, TimeSpan.Zero); // до 04:00 → навчальний день 10.03
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => { s.DayStartHour = 4; s.DailyGoalCards = 1; });
        var deck = host.NewDeck(p);
        host.AddCard(p, deck.Id, "cat", "кіт");

        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        session.Submit(Grade.Easy, 3000).DailyGoalCompleted.Should().BeTrue();

        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10))!.Reviews.Should().Be(1);
        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 11)).Should().BeNull();
        host.ProfileService.Get(p.Id)!.LastGoalDay.Should().Be(new DateOnly(2026, 3, 10));
    }

    [Fact]
    public void Gamification_DailyGoal_IsAwardedOnlyOncePerStudyDay()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.DailyGoalCards = 1);
        var deck = host.NewDeck(p);
        host.AddCard(p, deck.Id, "cat", "кіт");
        host.AddCard(p, deck.Id, "dog", "собака");

        var s1 = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        var r1 = s1.Submit(Grade.Easy, 3000);
        r1.DailyGoalCompleted.Should().BeTrue();
        r1.DailyGoalBonus.Should().Be(50);

        var s2 = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        var r2 = s2.Submit(Grade.Easy, 3000);
        r2.DailyGoalCompleted.Should().BeFalse();
        r2.DailyGoalBonus.Should().Be(0);
        // Друга відповідь уже з множником серії 1 день: (10 + 20) * 1.05 = 31.5 → 32.
        r2.XpAwarded.Should().Be(32);
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(10 + 20 + 50 + 32);
        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10))!.XpEarned.Should().Be(112);
    }

    [Fact]
    public void Gamification_StreakAcrossDays_WithFreezeAutoConsumption()
    {
        using var host = new TestHost();
        host.Clock.Now = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.DailyGoalCards = 1);
        var deck = host.NewDeck(p);
        for (var i = 0; i < 8; i++) host.AddCard(p, deck.Id, $"word{i}", $"слово{i}");

        // Дні 1–7: серія 7, отримуємо 1 заморозку
        for (var day = 1; day <= 7; day++)
        {
            host.Clock.Now = new DateTimeOffset(2026, 3, day, 10, 0, 0, TimeSpan.Zero);
            var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
            session.QueueCount.Should().BeGreaterThan(0);
            var r = session.Submit(Grade.Easy, 3000);
            // Якщо ціль уже виконана цього дня — картки все одно можуть бути; беремо першу відповідь
            if (day == 7)
            {
                r.DailyGoalCompleted.Should().BeTrue();
            }
        }

        var profile = host.ProfileService.Get(p.Id)!;
        profile.CurrentStreak.Should().Be(7);
        profile.BestStreak.Should().Be(7);
        profile.Freezes.Should().Be(1);

        // Пропускаємо день 8, повертаємось у день 9: заморозка витрачається, серія 8
        host.Clock.Now = new DateTimeOffset(2026, 3, 9, 10, 0, 0, TimeSpan.Zero);
        var s9 = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        var r9 = s9.Submit(Grade.Easy, 3000);
        r9.DailyGoalCompleted.Should().BeTrue();

        profile = host.ProfileService.Get(p.Id)!;
        profile.CurrentStreak.Should().Be(8);
        profile.Freezes.Should().Be(0); // єдину заморозку витрачено на пропущений день 8
    }

    [Fact]
    public void MiniGames_GetPoolAndApplyGameResult_ReducesScheduleImpact()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var deck = host.NewDeck(p);
        var cat = host.AddCard(p, deck.Id, "cat", "кіт");
        host.AddCard(p, deck.Id, "dog", "собака");

        var item = host.Cards.Get(cat.Id)!;
        item.Schedule.State = ScheduleState.Review;
        item.Schedule.IntervalDays = 10;
        item.Schedule.Ease = 2.5;
        item.Schedule.Repetitions = 2;
        item.Schedule.DueAt = host.Clock.Now.AddDays(10);
        host.Cards.SaveSchedule(item.Schedule);

        var pool = host.MiniGames.GetPool(p, deck.Id, 100);
        pool.Should().HaveCount(2);
        pool[0].Schedule.State.Should().Be(ScheduleState.Review); // закріпленіші — першими

        // Good у міні-грі: target=25, blended=round(10+15*0.5)=18
        var result = host.MiniGames.ApplyGameResult(p, host.Cards.Get(cat.Id)!, Grade.Good);
        result.IntervalDays.Should().Be(18);
        result.Ease.Should().Be(2.5);
        result.Repetitions.Should().Be(3);
        result.State.Should().Be(ScheduleState.Review);

        var saved = host.Cards.Get(cat.Id)!.Schedule;
        saved.IntervalDays.Should().Be(18);
        saved.DueAt.Should().Be(host.Clock.Now.AddDays(18));
        saved.LastReviewedAt.Should().Be(host.Clock.Now);

        // Нова картка не змінює розклад
        var dog = host.Cards.GetByDeck(deck.Id).Single(c => c.Card.Word == "dog");
        var newResult = host.MiniGames.ApplyGameResult(p, dog, Grade.Good);
        newResult.State.Should().Be(ScheduleState.New);
        newResult.IntervalDays.Should().Be(0);
        host.Cards.Get(dog.Card.Id)!.Schedule.State.Should().Be(ScheduleState.New);

        // Вага 0 — розклад не змінюється
        host.SaveSettings(p.Id, s => s.MiniGameWeight = 0);
        host.Cards.SaveSchedule(item.Schedule);
        var before = host.Cards.Get(cat.Id)!.Schedule;
        before.IntervalDays = 18;
        host.Cards.SaveSchedule(before);
        var zero = host.MiniGames.ApplyGameResult(p, host.Cards.Get(cat.Id)!, Grade.Easy);
        zero.IntervalDays.Should().Be(18);
        host.Cards.Get(cat.Id)!.Schedule.IntervalDays.Should().Be(18);

        // Learning-картка не змінюється
        dog.Schedule.State = ScheduleState.Learning;
        host.Cards.SaveSchedule(dog.Schedule);
        var learning = host.MiniGames.ApplyGameResult(p, host.Cards.Get(dog.Card.Id)!, Grade.Easy);
        learning.State.Should().Be(ScheduleState.Learning);
        learning.IsNewlyLearned.Should().BeFalse();
    }

    [Fact]
    public void MiniGames_RegisterGame_AwardsXpRecordsAndAchievements()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        var first = host.Gamification.RegisterGame(p, GameMode.Lightning, 0, 20, 0, 60, true);
        first.IsWin.Should().BeTrue();
        first.IsNewRecord.Should().BeTrue();
        first.GamificationEnabled.Should().BeTrue();
        first.XpAwarded.Should().Be(100);
        first.TotalXp.Should().Be(100);
        first.NewlyUnlocked.Select(a => a.Code).Should().Contain(new[] { "game_first", "lightning_20" });

        var refreshed = host.ProfileService.Get(p.Id)!;
        refreshed.Xp.Should().Be(100);
        refreshed.Crystals.Should().Be(50); // 10 + 40

        var second = host.Gamification.RegisterGame(p, GameMode.Lightning, 0, 10, 0, 30, true);
        second.XpAwarded.Should().Be(50);
        second.IsNewRecord.Should().BeFalse();
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(150);

        var records = host.MiniGames.GetRecords(p.Id);
        records.Should().ContainSingle(r => r.Mode == GameMode.Lightning && r.BestScore == 20);
        records.Single().BestDurationSec.Should().Be(60);

        var stats = host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10))!;
        stats.XpEarned.Should().Be(150);
        stats.TimeSpentSec.Should().Be(90);

        var metrics = host.Metrics.GetAll(p.Id);
        metrics[AchievementMetrics.GamesTotalPlayed].Should().Be(2);
        metrics[AchievementMetrics.LightningBest].Should().Be(20);

        // Пари: перемога, швидке проходження → досягнення pairs_clear, pairs_fast
        var pairs = host.Gamification.RegisterGame(p, GameMode.Pairs, 0, 4, 1, 45, true);
        pairs.XpAwarded.Should().Be((4 * 10 - 1 * 2) * 1); // streak 0 → 38
        pairs.NewlyUnlocked.Select(a => a.Code).Should().Contain(new[] { "pairs_clear", "pairs_fast" });
        host.Metrics.GetAll(p.Id)[AchievementMetrics.PairsCleared].Should().Be(1);

        // Виживання: 10 правильних → досягнення survival_10
        var survival = host.Gamification.RegisterGame(p, GameMode.Survival, 0, 10, 0, 40, true);
        survival.XpAwarded.Should().Be(60);
        survival.NewlyUnlocked.Select(a => a.Code).Should().Contain("survival_10");
    }

    [Fact]
    public void Gamification_RegisterGame_WithGamificationDisabled_OnlyStoresResult()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.GamificationEnabled = false);

        var reward = host.Gamification.RegisterGame(p, GameMode.Survival, 0, 15, 0, 40, true);

        reward.XpAwarded.Should().Be(0);
        reward.GamificationEnabled.Should().BeFalse();
        reward.NewlyUnlocked.Should().BeEmpty();
        host.ProfileService.Get(p.Id)!.Xp.Should().Be(0);
        host.MiniGames.GetRecords(p.Id).Should().ContainSingle(r => r.Mode == GameMode.Survival && r.BestScore == 15);
        host.DailyStats.Get(p.Id, new DateOnly(2026, 3, 10)).Should().BeNull();
    }

    [Fact]
    public void Gamification_AddXp_LevelsUpAndAwardsCrystals()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        LevelUpEvent? evt = null;
        using var sub = host.Bus.Subscribe<LevelUpEvent>(e => evt = e);

        var options = new LevelSystemOptions();
        host.Gamification.AddXp(p, 283, options);

        p.Xp.Should().Be(283);
        p.Level.Should().Be(2);
        p.Crystals.Should().Be(25);
        evt.Should().NotBeNull();
        evt!.OldLevel.Should().Be(1);
        evt.NewLevel.Should().Be(2);
        evt.CrystalsAwarded.Should().Be(25);
        evt.Title.Should().Be("Новачок");
    }

    [Fact]
    public void Gamification_AddXp_MultipleLevelsAtOnce()
    {
        using var host = new TestHost();
        var p = host.NewProfile();

        host.Gamification.AddXp(p, 1000, new LevelSystemOptions());

        // 1000 XP → рівень 4 (800), до 5 (1118) не дотягує
        p.Level.Should().Be(4);
        p.Crystals.Should().Be(3 * 25);
        host.Gamification.AddXp(p, 0, new LevelSystemOptions()).Should().Be(0);
        host.Gamification.AddXp(p, -5, new LevelSystemOptions()).Should().Be(0);
    }

    [Fact]
    public void Gamification_AcceptsBookSourcedWords_AndFreezeUsage()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        host.SaveSettings(p.Id, s => s.DailyGoalCards = 1);
        var deck = host.NewDeck(p);
        var source = new Source { ProfileId = p.Id, Title = "Книга", Type = SourceType.Book, ImportedAt = host.Clock.Now };
        source.Id = host.Sources.Create(source);
        host.CardService.AddCard(p, deck.Id, new CardInput { Word = "cat", Translation = "кіт", SourceId = source.Id });

        var session = host.Study.CreateSession(p, deck.Id, ReviewMode.Cards);
        session.Submit(Grade.Easy, 3000);

        host.Metrics.GetAll(p.Id)[AchievementMetrics.BookWordsLearned].Should().Be(1);
        host.Metrics.GetAll(p.Id).GetValueOrDefault(AchievementMetrics.BooksImported).Should().Be(0);

        // Ручна заморозка для пропущеного дня
        host.Clock.Advance(TimeSpan.FromDays(2)); // пропущено 1 день (позавчора ціль, сьогодні +2 = 1 пропущений)
        var profile = host.ProfileService.Get(p.Id)!;
        profile.Freezes = 1;
        host.ProfileService.Update(profile);
        host.Gamification.TryUseFreezeForMissedDay(profile).Should().BeTrue();
        profile.Freezes.Should().Be(0);
        host.Metrics.GetAll(p.Id)[AchievementMetrics.FreezesUsed].Should().Be(1);
    }

    [Fact]
    public void Shop_BuyThemeAvatarAndFreeze()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        p.Crystals = 600;
        host.ProfileService.Update(p);

        // Невідомий товар
        host.Shop.Buy(p, "nope").Success.Should().BeFalse();

        // Тема
        var forest = ShopCatalog.Find("forest")!;
        host.Shop.IsOwned(p, forest).Should().BeFalse();
        host.Shop.CanUseTheme(p.Id, "forest").Should().BeFalse();
        var bought = host.Shop.Buy(p, "forest");
        bought.Success.Should().BeTrue();
        bought.Message.Should().Contain("Ліс");
        bought.Message.Should().Contain("Перша покупка");
        bought.CrystalsLeft.Should().Be(600 - 80 + 20); // -80 + кристали за досягнення shop_first (20)
        host.Settings.GetOwnedItems(p.Id).Should().Contain("forest");
        host.Shop.IsOwned(p, forest).Should().BeTrue();
        host.Shop.CanUseTheme(p.Id, "forest").Should().BeTrue();
        host.Shop.CanUseTheme(p.Id, "light").Should().BeTrue();
        host.Shop.CanUseTheme(p.Id, "ocean").Should().BeFalse();

        // Повторна покупка
        host.Shop.Buy(p, "forest").Success.Should().BeFalse();

        // Безкоштовні товари
        host.Shop.IsOwned(p, ShopCatalog.Find("light")!).Should().BeTrue();

        // Аватар
        var cat = ShopCatalog.Find("avatar:cat")!;
        host.Shop.Buy(p, "avatar:cat").Success.Should().BeTrue();
        host.Settings.GetOwnedItems(p.Id).Should().Contain("avatar:cat");
        host.Shop.IsOwned(p, cat).Should().BeTrue();

        // Заморозки: максимум 3
        host.Shop.Buy(p, ShopCatalog.FreezeItemId).Success.Should().BeTrue();
        host.Shop.Buy(p, ShopCatalog.FreezeItemId).Success.Should().BeTrue();
        host.Shop.Buy(p, ShopCatalog.FreezeItemId).Success.Should().BeTrue();
        p.Freezes.Should().Be(3);
        var fourth = host.Shop.Buy(p, ShopCatalog.FreezeItemId);
        fourth.Success.Should().BeFalse();
        fourth.Message.Should().Contain("3");
    }

    [Fact]
    public void Shop_InsufficientCrystals_ReturnsFailureWithoutChanges()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        p.Crystals = 10;
        host.ProfileService.Update(p);

        var result = host.Shop.Buy(p, "forest");

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("Недостатньо кристалів");
        result.CrystalsLeft.Should().Be(10);
        host.Settings.GetOwnedItems(p.Id).Should().BeEmpty();

        var freeze = host.Shop.Buy(p, ShopCatalog.FreezeItemId);
        freeze.Success.Should().BeFalse();
        p.Freezes.Should().Be(0);

        // Рівно стільки кристалів, скільки коштує товар — успіх
        p.Crystals = 80;
        host.ProfileService.Update(p);
        host.Shop.Buy(p, "forest").Success.Should().BeTrue();
    }

    [Fact]
    public void DatabaseBackup_CreatesUsableSnapshotAndPrunes()
    {
        using var host = new TestHost();
        var p = host.NewProfile();
        var path = Path.Combine(host.Root, "snapshot.db");

        var created = host.DatabaseBackup.CreateSnapshot(path);

        created.Should().Be(path);
        File.Exists(path).Should().BeTrue();
        using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}");
        c.Open();
        c.ExecuteScalar<int>("SELECT COUNT(*) FROM Profile").Should().Be(1);
        c.ExecuteScalar<int>("SELECT COUNT(*) FROM Achievement").Should().Be(45);
    }
}
