using WordQuest.Domain;

namespace WordQuest.Application.Abstractions;

/// <summary>Джерело поточного часу (інжектується для тестованості).</summary>
public interface IClock
{
    DateTimeOffset Now { get; }
    TimeZoneInfo TimeZone { get; }
}

public interface IEventBus
{
    void Publish<T>(T evt);
    IDisposable Subscribe<T>(Action<T> handler);
}
