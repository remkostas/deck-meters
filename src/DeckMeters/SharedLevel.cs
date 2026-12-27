namespace DeckMeters;

/// <summary>Background reading takes priority; otherwise the oldest sharing tile supplies the variable.</summary>
internal sealed class SharedLevel
{
    private readonly Lock _gate = new();
    private readonly List<Share> _shares = [];
    private Share? _background;

    /// <summary>In dB, or null while the selected source is not measured.</summary>
    public double? Value
    {
        get
        {
            lock (_gate)
            {
                return _background is not null ? _background.Level : _shares.FirstOrDefault()?.Level;
            }
        }
    }

    /// <summary>True only when the selected, measured microphone has had zero signal for two seconds.</summary>
    public bool? NoSignal
    {
        get
        {
            lock (_gate)
            {
                return _background is not null ? _background.NoSignal : _shares.FirstOrDefault()?.NoSignal;
            }
        }
    }

    public Share Open(bool background = false)
    {
        var share = new Share(this, background);
        lock (_gate)
        {
            if (background) _background = share;
            else _shares.Add(share);
        }
        return share;
    }

    public void Reset()
    {
        lock (_gate)
        {
            _background = null;
            _shares.Clear();
        }
    }

    internal sealed class Share(SharedLevel owner, bool background) : IDisposable
    {
        internal double? Level { get; private set; }
        internal bool? NoSignal { get; private set; }
        private bool _disposed;

        public void Publish(double? level)
        {
            lock (owner._gate)
            {
                if (!_disposed) Level = level;
            }
        }

        public void PublishNoSignal(bool? noSignal)
        {
            lock (owner._gate)
            {
                if (!_disposed) NoSignal = noSignal;
            }
        }

        public void Clear()
        {
            lock (owner._gate)
            {
                if (_disposed) return;
                Level = null;
                NoSignal = null;
            }
        }

        public void Dispose()
        {
            lock (owner._gate)
            {
                if (_disposed) return;
                _disposed = true;
                Level = null;
                NoSignal = null;
                if (background)
                {
                    if (ReferenceEquals(owner._background, this)) owner._background = null;
                }
                else
                {
                    owner._shares.Remove(this);
                }
            }
        }
    }
}
