using FluentAssertions;
using WordQuest.Domain.Scheduling;

namespace WordQuest.Tests.Scheduling;

public class StudyDayCalculatorTests
{
    private static readonly TimeSpan DayStart = TimeSpan.FromHours(4);

    [Fact]
    public void StudyDay_BeforeDayStart_BelongsToPreviousDay()
    {
        var tz = TimeZoneInfo.Utc;
        var instant = new DateTimeOffset(2026, 5, 10, 3, 59, 59, TimeSpan.Zero);

        StudyDayCalculator.GetStudyDay(instant, DayStart, tz).Should().Be(new DateOnly(2026, 5, 9));
    }

    [Fact]
    public void StudyDay_AtDayStart_BelongsToNewDay()
    {
        var tz = TimeZoneInfo.Utc;
        var instant = new DateTimeOffset(2026, 5, 10, 4, 0, 0, TimeSpan.Zero);

        StudyDayCalculator.GetStudyDay(instant, DayStart, tz).Should().Be(new DateOnly(2026, 5, 10));
    }

    [Fact]
    public void StudyDay_LateEvening_BelongsToSameStudyDay()
    {
        var tz = TimeZoneInfo.Utc;
        var instant = new DateTimeOffset(2026, 5, 10, 23, 30, 0, TimeSpan.Zero);

        StudyDayCalculator.GetStudyDay(instant, DayStart, tz).Should().Be(new DateOnly(2026, 5, 10));
    }

    [Fact]
    public void StudyDay_DefaultDayStart_IsFourAm()
    {
        StudyDayCalculator.DefaultDayStart.Should().Be(TimeSpan.FromHours(4));
    }

    [Fact]
    public void StudyDay_ConvertsInstantToSpecifiedTimeZone()
    {
        var tz = TimeZoneInfo.CreateCustomTimeZone("Test+3", TimeSpan.FromHours(3), "Test+3", "Test+3");
        // 01:30 UTC = 04:30 за UTC+3 → навчальний день уже почався.
        var instant = new DateTimeOffset(2026, 5, 10, 1, 30, 0, TimeSpan.Zero);

        StudyDayCalculator.GetStudyDay(instant, DayStart, tz).Should().Be(new DateOnly(2026, 5, 10));
    }

    [Fact]
    public void StudyDay_NegativeOffset_ShiftsToPreviousLocalDate()
    {
        var tz = TimeZoneInfo.CreateCustomTimeZone("Test-5", TimeSpan.FromHours(-5), "Test-5", "Test-5");
        // 02:00 UTC = 21:00 попереднього дня за UTC-5 → навчальний день = попередній день.
        var instant = new DateTimeOffset(2026, 5, 10, 2, 0, 0, TimeSpan.Zero);

        StudyDayCalculator.GetStudyDay(instant, DayStart, tz).Should().Be(new DateOnly(2026, 5, 9));
    }

    [Fact]
    public void StudyDay_NullTimeZone_Throws()
    {
        var act = () => StudyDayCalculator.GetStudyDay(DateTimeOffset.UtcNow, DayStart, null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void GetStudyDayStart_ReturnsInstantOfLocalDayStart()
    {
        var tz = TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2");

        var start = StudyDayCalculator.GetStudyDayStart(new DateOnly(2026, 5, 10), DayStart, tz);

        start.UtcDateTime.Should().Be(new DateTime(2026, 5, 10, 2, 0, 0, DateTimeKind.Utc));
        start.Offset.Should().Be(TimeSpan.FromHours(2));
    }

    [Fact]
    public void GetStudyDayStart_InvalidLocalTime_IsShiftedForward()
    {
        // Часовий пояс з переходом на літній час: 01.03.2026 о 02:00 → 03:00 (проміжок 02:00–03:00).
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2020, 1, 1),
            new DateTime(2035, 12, 31),
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 1));
        var tz = TimeZoneInfo.CreateCustomTimeZone(
            "TestDstGap", TimeSpan.FromHours(1), "TestDstGap", "TestStd", "TestDst", new[] { rule });

        // Початок навчального дня 02:30 потрапляє в неіснуючий проміжок.
        var start = StudyDayCalculator.GetStudyDayStart(
            new DateOnly(2026, 3, 1), new TimeSpan(2, 30, 0), tz);

        // Зсунуто вперед щонайменше на 30 хвилин, момент коректний.
        start.Should().Be(new DateTimeOffset(2026, 3, 1, 3, 0, 0, TimeSpan.FromHours(2)));
    }

    [Fact]
    public void GetStudyDayStart_NullTimeZone_Throws()
    {
        var act = () => StudyDayCalculator.GetStudyDayStart(new DateOnly(2026, 5, 10), DayStart, null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void AcademicDay_RoundTrip_AcrossDstSpringForward()
    {
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2020, 1, 1),
            new DateTime(2035, 12, 31),
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 1));
        var tz = TimeZoneInfo.CreateCustomTimeZone(
            "TestDst", TimeSpan.FromHours(1), "TestDst", "TestStd", "TestDst", new[] { rule });

        // 29.03.2026: перехід на літній час. Початок навчального дня 04:00 залишається 04:00 за новим часом (UTC+2).
        var start = StudyDayCalculator.GetStudyDayStart(new DateOnly(2026, 3, 29), DayStart, tz);
        start.UtcDateTime.Should().Be(new DateTime(2026, 3, 29, 2, 0, 0, DateTimeKind.Utc));

        // За секунду до початку — ще попередній навчальний день; рівно о 04:00 — новий.
        StudyDayCalculator.GetStudyDay(start.AddSeconds(-1), DayStart, tz).Should().Be(new DateOnly(2026, 3, 28));
        StudyDayCalculator.GetStudyDay(start, DayStart, tz).Should().Be(new DateOnly(2026, 3, 29));

        // Наступний початок після 23:00 29.03 — 30.03 04:00 (UTC+2).
        var next = StudyDayCalculator.GetNextStudyDayStart(start.AddHours(20), DayStart, tz);
        next.UtcDateTime.Should().Be(new DateTime(2026, 3, 30, 2, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void AcademicDay_RoundTrip_AcrossDstFallBack()
    {
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2020, 1, 1),
            new DateTime(2035, 12, 31),
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 1));
        var tz = TimeZoneInfo.CreateCustomTimeZone(
            "TestDst2", TimeSpan.FromHours(1), "TestDst2", "TestStd2", "TestDst2", new[] { rule });

        // 25.10.2026: повернення на зимовий час (UTC+1). 04:00 — це вже UTC+1.
        var start = StudyDayCalculator.GetStudyDayStart(new DateOnly(2026, 10, 25), DayStart, tz);
        start.UtcDateTime.Should().Be(new DateTime(2026, 10, 25, 3, 0, 0, DateTimeKind.Utc));

        // 24.10 23:59 за літнім часом (UTC+2) = 21:59 UTC — ще 24-й навчальний день.
        var before = new DateTimeOffset(2026, 10, 24, 23, 59, 0, TimeSpan.FromHours(2));
        StudyDayCalculator.GetStudyDay(before, DayStart, tz).Should().Be(new DateOnly(2026, 10, 24));

        // О 04:00 25.10 (UTC+1) — 25-й навчальний день.
        StudyDayCalculator.GetStudyDay(start, DayStart, tz).Should().Be(new DateOnly(2026, 10, 25));
    }
}
