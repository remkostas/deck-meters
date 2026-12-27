namespace DeckMeters;

/// <summary>Shares one capture monitor among every selector that resolves to the same Windows endpoint.</summary>
internal sealed class MicrophoneMonitorPool : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, string> _resolve;
    private readonly Func<string, string, Action<MeterReading>, Action<double?>, Action<bool?>, IDisposable> _createMonitor;
    private bool _disposed;
    private int _reconcileQueued;
    private long _nextDefaultCheck;

    public MicrophoneMonitorPool(
        Func<string, string> resolve,
        Func<string, string, Action<MeterReading>, Action<double?>, Action<bool?>, IDisposable> createMonitor)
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
                    ? selector : identity, identity, entry.Publish, entry.PublishLevel, entry.PublishNoSignal));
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
                    ReconcileEndpoints();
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
                replacement.SetMonitor(_createMonitor(resolved, resolved, replacement.Publish, replacement.PublishLevel, replacement.PublishNoSignal));
                pair.Value.TransferTo(replacement);
                _entries.Remove(pair.Key);
                _entries.Add(resolved, replacement);
                pair.Value.Dispose();
            }
        }
    }

    // Capture streams use fixed endpoint IDs, but a choice can start to mean another endpoint. The Windows
    // default can change at any time. A name is only looked up again while its microphone is gone: it can come
    // back with a new ID, for example on another USB port. Until then, a named tile stays where it is.
    private void ReconcileEndpoints()
    {
        foreach (var pair in _entries.ToArray())
        {
            if (pair.Key.StartsWith("selector:", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var selector in pair.Value.SelectorsToResolve())
            {
                string resolved;
                try { resolved = _resolve(selector); }
                catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException
                    or InvalidOperationException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
                { continue; }
                if (StringComparer.OrdinalIgnoreCase.Equals(resolved, pair.Key)) continue;
                if (!_entries.TryGetValue(resolved, out var target))
                {
                    target = new Entry(resolved, Release, QueueReconcile);
                    target.SetMonitor(_createMonitor(resolved, resolved, target.Publish, target.PublishLevel, target.PublishNoSignal));
                    _entries.Add(resolved, target);
                }
                if (pair.Value.MoveTo(target, selector))
                {
                    _entries.Remove(pair.Key);
                    pair.Value.Dispose();
                }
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
        private volatile bool _missing;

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
                foreach (var subscriber in _subscribers)
                {
                    subscriber.Share?.Clear(); // The fallback's reading cannot describe the resolved endpoint.
                    subscriber.Owner = target;
                }
                _subscribers.Clear();
                _replacement = target;
            }
        }

        /// <summary>The choices that may mean another endpoint now: the default always, names while it is gone.</summary>
        public string[] SelectorsToResolve()
        {
            lock (_gate)
            {
                return _subscribers.Select(subscriber => subscriber.Selector)
                    .Where(selector => _missing || selector.Length == 0).Distinct().ToArray();
            }
        }

        // Called with the pool gate held, so subscription releases cannot race with a move.
        public bool MoveTo(Entry target, string selector)
        {
            lock (_gate)
            lock (target._gate)
            {
                foreach (var subscriber in _subscribers.Where(item => item.Selector == selector).ToArray())
                {
                    _subscribers.Remove(subscriber);
                    subscriber.Share?.Clear(); // Old endpoint's reading cannot describe the new selection.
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
            _missing = reading.Status == MeterStatus.NoDevice;
            lock (_gate) subscribers = _subscribers.ToArray();
            foreach (var subscriber in subscribers)
                if (ReferenceEquals(subscriber.Owner, this))
                {
                    if (reading.Status == MeterStatus.NoDevice) subscriber.Share?.Clear();
                    subscriber.Publish(reading);
                }
            if (Identity.StartsWith("selector:", StringComparison.OrdinalIgnoreCase))
            {
                if (reading.Status is MeterStatus.Sound or MeterStatus.Silent or MeterStatus.Muted)
                    reconcile(true);
            }
            else if (_missing || subscribers.Any(item => item.Selector.Length == 0)) reconcile(false);
        }

        // Shares are written under the gate that a move also takes, so a sample that is still on its
        // way from the old endpoint cannot land after the move has cleared the share.
        public void PublishLevel(double? level)
        {
            lock (_gate)
                foreach (var subscriber in _subscribers) subscriber.Share?.Publish(level);
        }

        public void PublishNoSignal(bool? noSignal)
        {
            lock (_gate)
                foreach (var subscriber in _subscribers) subscriber.Share?.PublishNoSignal(noSignal);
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
