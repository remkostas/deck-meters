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

    /// <summary>Whether the selected microphone has had no raw signal for two seconds, or null while unavailable.</summary>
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

        public void Publish(double? level) => Publish(level, null);

        public void Publish(double? level, bool? noSignal)
        {
            lock (owner._gate)
            {
                if (!_disposed) (Level, NoSignal) = (level, noSignal);
            }
        }

        public void Dispose()
        {
            lock (owner._gate)
            {
                if (_disposed) return;
                _disposed = true;
                Level = null;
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
