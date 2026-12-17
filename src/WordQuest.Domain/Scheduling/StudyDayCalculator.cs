namespace WordQuest.Domain.Scheduling;

/// <summary>
/// SRS-6: навчальний день починається о налаштованій годині (за замовчуванням 04:00)
/// у локальному часовому поясі користувача; перехід на літній/зимовий час враховується.
/// </summary>
public static class StudyDayCalculator
{
    public static readonly TimeSpan DefaultDayStart = TimeSpan.FromHours(4);

    public static DateOnly GetStudyDay(DateTimeOffset instant, TimeSpan dayStart, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        var local = TimeZoneInfo.ConvertTime(instant, timeZone).DateTime;
        return DateOnly.FromDateTime(local - dayStart);
    }

    public static DateOnly GetStudyDay(DateTimeOffset instant, TimeSpan dayStart)
        => GetStudyDay(instant, dayStart, TimeZoneInfo.Local);

    /// <summary>Момент (UTC) початку навчального дня.</summary>
    public static DateTimeOffset GetStudyDayStart(DateOnly studyDay, TimeSpan dayStart, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        var local = studyDay.ToDateTime(TimeOnly.MinValue) + dayStart;

        // Неіснуючий локальний час (проміжок переходу на літній час) зсуваємо вперед.
        var guard = 0;
        while (timeZone.IsInvalidTime(local) && guard++ < 8)
            local = local.AddMinutes(30);

        var offset = timeZone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    public static DateTimeOffset GetStudyDayStart(DateOnly studyDay, TimeSpan dayStart)
        => GetStudyDayStart(studyDay, dayStart, TimeZoneInfo.Local);

    public static DateTimeOffset GetNextStudyDayStart(DateTimeOffset instant, TimeSpan dayStart, TimeZoneInfo timeZone)
    {
        var day = GetStudyDay(instant, dayStart, timeZone);
        return GetStudyDayStart(day.AddDays(1), dayStart, timeZone);
    }
}
