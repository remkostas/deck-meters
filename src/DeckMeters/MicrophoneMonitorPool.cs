namespace DeckMeters;

/// <summary>Shares one capture monitor among every selector that resolves to the same Windows endpoint.</summary>
internal sealed class MicrophoneMonitorPool : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, string> _resolve;
    private readonly Func<string, string, Action<MeterReading>, Action<double?>, IDisposable> _createMonitor;
    private bool _disposed;

    public MicrophoneMonitorPool(
        Func<string, string> resolve,
        Func<string, string, Action<MeterReading>, Action<double?>, IDisposable> createMonitor)
        => (_resolve, _createMonitor) = (resolve, createMonitor);

    public IDisposable Watch(string selector, Action<MeterReading> publish, SharedLevel? shared = null, bool background = false)
    {
        string identity;
        try { identity = _resolve(selector); }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException
            or InvalidOperationException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
        { identity = "selector:" + selector; }
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_entries.TryGetValue(identity, out var entry))
            {
                entry = new Entry(identity, Remove);
                entry.SetMonitor(_createMonitor(selector, identity, entry.Publish, entry.PublishLevel));
                _entries.Add(identity, entry);
            }

            return entry.Add(publish, shared?.Open(background));
        }
    }

    public void Dispose()
    {
        Entry[] entries;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            entries = _entries.Values.ToArray();
            _entries.Clear();
        }

        foreach (var entry in entries) entry.Dispose();
    }

    private void Remove(Entry entry)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(entry.Identity, out var current) && ReferenceEquals(current, entry))
                _entries.Remove(entry.Identity);
        }
        entry.Dispose();
    }

    private sealed class Entry(string identity, Action<Entry> remove) : IDisposable
    {
        private readonly object _gate = new();
        private readonly List<Subscriber> _subscribers = [];
        private IDisposable? _monitor;
        private bool _disposed;

        public string Identity { get; } = identity;

        public void SetMonitor(IDisposable monitor) => _monitor = monitor;

        public IDisposable Add(Action<MeterReading> publish, SharedLevel.Share? share)
        {
            var subscriber = new Subscriber(publish, share);
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _subscribers.Add(subscriber);
            }
            return new Subscription(this, subscriber);
        }

        public void Publish(MeterReading reading)
        {
            Subscriber[] subscribers;
            lock (_gate) subscribers = _subscribers.ToArray();
            foreach (var subscriber in subscribers) subscriber.Publish(reading);
        }

        public void PublishLevel(double? level)
        {
            Subscriber[] subscribers;
            lock (_gate) subscribers = _subscribers.ToArray();
            foreach (var subscriber in subscribers) subscriber.Share?.Publish(level);
        }

        public void Remove(Subscriber subscriber)
        {
            var empty = false;
            lock (_gate)
            {
                if (_disposed || !_subscribers.Remove(subscriber)) return;
                empty = _subscribers.Count == 0;
            }
            subscriber.Share?.Dispose();
            if (empty) remove(this);
        }

        public void Dispose()
        {
            Subscriber[] subscribers;
            IDisposable? monitor;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                subscribers = _subscribers.ToArray();
                _subscribers.Clear();
                monitor = _monitor;
                _monitor = null;
            }
            foreach (var subscriber in subscribers) subscriber.Share?.Dispose();
            monitor?.Dispose();
        }
    }

    private sealed record Subscriber(Action<MeterReading> Publish, SharedLevel.Share? Share);

    private sealed class Subscription(Entry entry, Subscriber subscriber) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) entry.Remove(subscriber);
        }
    }
}
