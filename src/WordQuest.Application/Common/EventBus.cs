using WordQuest.Application.Abstractions;

namespace WordQuest.Application.Common;

/// <summary>Синхронна шина подій у межах процесу. Помилки підписників не зривають основну дію.</summary>
public sealed class EventBus : IEventBus
{
    private readonly object _gate = new();
    private readonly Dictionary<Type, List<Delegate>> _handlers = new();

    public void Publish<T>(T evt)
    {
        Action<T>[] snapshot;
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(T), out var list) || list.Count == 0) return;
            snapshot = list.Cast<Action<T>>().ToArray();
        }

        foreach (var handler in snapshot)
        {
            try { handler(evt); }
            catch { /* подія не має зривати основну операцію */ }
        }
    }

    public IDisposable Subscribe<T>(Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(T), out var list))
            {
                list = new List<Delegate>();
                _handlers[typeof(T)] = list;
            }
            list.Add(handler);
        }
        return new Subscription(this, typeof(T), handler);
    }

    private void Unsubscribe(Type type, Delegate handler)
    {
        lock (_gate)
        {
            if (_handlers.TryGetValue(type, out var list)) list.Remove(handler);
        }
    }

    private sealed class Subscription : IDisposable
    {
        private readonly EventBus _bus;
        private readonly Type _type;
        private readonly Delegate _handler;
        private bool _disposed;
        public Subscription(EventBus bus, Type type, Delegate handler) { _bus = bus; _type = type; _handler = handler; }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _bus.Unsubscribe(_type, _handler);
        }
    }
}
