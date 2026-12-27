namespace DeckMeters;

/// <summary>Shares one capture monitor among every selector that resolves to the same Windows endpoint.</summary>
internal sealed class MicrophoneMonitorPool : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, string> _resolve;
    private readonly Func<string, string, Action<MeterReading>, Action<double?>, IDisposable> _createMonitor;
    private bool _disposed;
    private int _reconcileQueued;
    private long _nextDefaultCheck;

    public MicrophoneMonitorPool(
        Func<string, string> resolve,
        Func<string, string, Action<MeterReading>, Action<double?>, IDisposable> createMonitor)
        => (_resolve, _createMonitor) = (resolve, createMonitor);

    public IDisposable Watch(string selector, Action<MeterReading> publish, SharedLevel? shared = null, bool background = false)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ReconcileFallbacks();
            string identity;
            try { identity = _resolve(selector); }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException
                or InvalidOperationException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
            { identity = "selector:" + selector; }
            if (!_entries.TryGetValue(identity, out var entry))
            {
                entry = new Entry(identity, Release, QueueReconcile);
                entry.SetMonitor(_createMonitor(identity.StartsWith("selector:", StringComparison.OrdinalIgnoreCase)
                    ? selector : identity, identity, entry.Publish, entry.PublishLevel));
                _entries.Add(identity, entry);
            }

            return entry.Add(selector, publish, shared?.Open(background));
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

    // The monitor calls Publish on its capture thread. Never dispose it from that thread: joining
    // there would stall the stream, and taking the pool gate could invert the lock order.
    private void QueueReconcile(bool fallback)
    {
        if (!fallback && Environment.TickCount64 < Interlocked.Read(ref _nextDefaultCheck)) return;
        if (Interlocked.Exchange(ref _reconcileQueued, 1) != 0) return;
        if (!fallback) Interlocked.Exchange(ref _nextDefaultCheck, Environment.TickCount64 + 1000);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                lock (_gate) if (!_disposed)
                {
                    ReconcileFallbacks();
                    ReconcileDefault();
                }
            }
            finally { Interlocked.Exchange(ref _reconcileQueued, 0); }
        });
    }

    // An unavailable selector can later resolve to an endpoint already watched by another alias.
    // Re-key it, or transfer its subscribers and retire the duplicate stream.
    private void ReconcileFallbacks()
    {
        foreach (var pair in _entries.ToArray())
        {
            if (!pair.Key.StartsWith("selector:", StringComparison.OrdinalIgnoreCase)) continue;
            string resolved;
            try { resolved = _resolve(pair.Key["selector:".Length..]); }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException
                or InvalidOperationException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
            { continue; }
            if (_entries.TryGetValue(resolved, out var existing))
            {
                pair.Value.TransferTo(existing);
                _entries.Remove(pair.Key);
                pair.Value.Dispose();
            }
            else
            {
                var replacement = new Entry(resolved, Release, QueueReconcile);
                replacement.SetMonitor(_createMonitor(resolved, resolved, replacement.Publish, replacement.PublishLevel));
                pair.Value.TransferTo(replacement);
                _entries.Remove(pair.Key);
                _entries.Add(resolved, replacement);
                pair.Value.Dispose();
            }
        }
    }

    // A default choice is dynamic. Move only its subscribers; a named tile on the old
    // endpoint must remain there. Capture streams themselves always use fixed endpoint IDs.
    private void ReconcileDefault()
    {
        foreach (var pair in _entries.ToArray())
        {
            if (pair.Key.StartsWith("selector:", StringComparison.OrdinalIgnoreCase)
                || !pair.Value.HasDefault) continue;
            string resolved;
            try { resolved = _resolve(string.Empty); }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException
                or InvalidOperationException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
            { continue; }
            if (StringComparer.OrdinalIgnoreCase.Equals(resolved, pair.Key)) continue;
            if (!_entries.TryGetValue(resolved, out var target))
            {
                target = new Entry(resolved, Release, QueueReconcile);
                target.SetMonitor(_createMonitor(resolved, resolved, target.Publish, target.PublishLevel));
                _entries.Add(resolved, target);
            }
            if (pair.Value.MoveDefaultTo(target))
            {
                _entries.Remove(pair.Key);
                pair.Value.Dispose();
            }
        }
    }

    private void Release(Entry entry, Subscriber subscriber)
    {
        bool empty;
        lock (_gate)
        {
            entry = subscriber.Owner.Active;
            empty = entry.Remove(subscriber);
            if (empty)
            {
                var key = _entries.FirstOrDefault(pair => ReferenceEquals(pair.Value, entry)).Key;
                if (key is not null) _entries.Remove(key);
            }
        }
        subscriber.Share?.Dispose();
        if (empty) entry.Dispose();
    }

    private sealed class Entry(string identity, Action<Entry, Subscriber> release, Action<bool> reconcile) : IDisposable
    {
        private readonly object _gate = new();
        private readonly List<Subscriber> _subscribers = [];
        private IDisposable? _monitor;
        private Entry? _replacement;
        private bool _disposed;

        public string Identity { get; } = identity;

        // Read under the pool gate, which also guards every transfer. Existing subscription
        // handles still refer to the old entry after its monitor has been retired.
        public Entry Active => _replacement?.Active ?? this;

        public void TransferTo(Entry target)
        {
            lock (_gate)
            lock (target._gate)
            {
                target._subscribers.AddRange(_subscribers);
                foreach (var subscriber in _subscribers) subscriber.Owner = target;
                _subscribers.Clear();
                _replacement = target;
            }
        }

        public bool HasDefault
        {
            get { lock (_gate) return _subscribers.Any(subscriber => subscriber.Selector.Length == 0); }
        }

        // Called with the pool gate held, so subscription releases cannot race with a move.
        public bool MoveDefaultTo(Entry target)
        {
            lock (_gate)
            lock (target._gate)
            {
                foreach (var subscriber in _subscribers.Where(item => item.Selector.Length == 0).ToArray())
                {
                    _subscribers.Remove(subscriber);
                    subscriber.Owner = target;
                    target._subscribers.Add(subscriber);
                }
                return _subscribers.Count == 0;
            }
        }

        public void SetMonitor(IDisposable monitor) => _monitor = monitor;

        public IDisposable Add(string selector, Action<MeterReading> publish, SharedLevel.Share? share)
        {
            var subscriber = new Subscriber(selector, publish, share, this);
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
            foreach (var subscriber in subscribers)
                if (ReferenceEquals(subscriber.Owner, this)) subscriber.Publish(reading);
            if (Identity.StartsWith("selector:", StringComparison.OrdinalIgnoreCase))
            {
                if (reading.Status is MeterStatus.Sound or MeterStatus.Silent or MeterStatus.Muted)
                    reconcile(true);
            }
            else if (subscribers.Any(item => item.Selector.Length == 0)) reconcile(false);
        }

        public void PublishLevel(double? level)
        {
            Subscriber[] subscribers;
            lock (_gate) subscribers = _subscribers.ToArray();
            foreach (var subscriber in subscribers)
                if (ReferenceEquals(subscriber.Owner, this)) subscriber.Share?.Publish(level);
        }

        public bool Remove(Subscriber subscriber)
        {
            lock (_gate)
            {
                if (_disposed || !_subscribers.Remove(subscriber)) return false;
                return _subscribers.Count == 0;
            }
        }

        public void Release(Subscriber subscriber) => release(this, subscriber);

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

    private sealed class Subscriber(string selector, Action<MeterReading> publish, SharedLevel.Share? share, Entry owner)
    {
        public string Selector { get; } = selector;
        private volatile Entry _owner = owner;
        public Entry Owner { get => _owner; set => _owner = value; }
        public Action<MeterReading> Publish { get; } = publish;
        public SharedLevel.Share? Share { get; } = share;
    }

    private sealed class Subscription(Entry entry, Subscriber subscriber) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) entry.Release(subscriber);
        }
    }
}
