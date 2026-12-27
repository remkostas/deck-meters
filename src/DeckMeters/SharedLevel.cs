namespace DeckMeters;

/// <summary>
/// A background owner takes precedence; otherwise the tile on screen longest fills the variable.
/// </summary>
internal sealed class SharedLevel
{
    private readonly Lock _gate = new();
    private readonly List<Share> _shares = [];

    /// <summary>In dB, or null while no tile shares a level or the chosen microphone is not measured.</summary>
    public double? Value
    {
        get
        {
            lock (_gate)
            {
                return (_shares.FirstOrDefault(share => share.Background) ?? _shares.FirstOrDefault())?.Level;
            }
        }
    }

    /// <returns>Dispose it when the tile closes.</returns>
    public Share Open() => Open(false);

    public Share OpenBackground() => Open(true);

    private Share Open(bool background)
    {
        var share = new Share(this, background);
        lock (_gate)
        {
            _shares.Add(share);
        }

        return share;
    }

    internal sealed class Share(SharedLevel owner, bool background) : IDisposable
    {
        internal bool Background { get; } = background;
        internal double? Level { get; private set; }

        public void Publish(double? level)
        {
            lock (owner._gate)
            {
                Level = level;
            }
        }

        public void Dispose()
        {
            lock (owner._gate)
            {
                owner._shares.Remove(this);
            }
        }
    }
}
