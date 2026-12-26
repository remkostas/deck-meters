namespace DeckMeters;

/// <summary>
/// Decides which tile fills the microphone level variable when several do: the one that has been on screen
/// longest. When it closes, the next one takes over.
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
                return _shares.Count > 0 ? _shares[0].Level : null;
            }
        }
    }

    /// <returns>Dispose it when the tile closes.</returns>
    public Share Open()
    {
        var share = new Share(this);
        lock (_gate)
        {
            _shares.Add(share);
        }

        return share;
    }

    internal sealed class Share(SharedLevel owner) : IDisposable
    {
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
