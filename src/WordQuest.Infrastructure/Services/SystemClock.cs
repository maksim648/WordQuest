using WordQuest.Application.Abstractions;
using WordQuest.Domain;
using WordQuest.Domain.Scheduling;
using WordQuest.Domain.Text;

namespace WordQuest.Infrastructure.Services;

/// <summary>Системний годинник і локальний часовий пояс.</summary>
public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;
    public TimeZoneInfo TimeZone => TimeZoneInfo.Local;

    public DateOnly Today(int dayStartHour)
        => StudyDayCalculator.GetStudyDay(Now, TimeSpan.FromHours(dayStartHour), TimeZone);
}
