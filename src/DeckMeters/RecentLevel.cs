namespace DeckMeters;

/// <summary>
/// The loudest level of the last one to two seconds, without the lower limit of the bar. An open
/// microphone always gives some noise; one that is muted with its own button often gives none at all,
/// and Windows does not know about that button.
/// </summary>
public sealed class RecentLevel
{
    /// <summary>Stands for no signal at all.</summary>
    public const double NoSignalDb = -200;

    private static readonly TimeSpan Window = TimeSpan.FromSeconds(1);

    private float _previous;
    private float _current;
    private TimeSpan _since;

    public double Next(float peak, TimeSpan now)
    {
        if (now - _since >= Window)
        {
            (_previous, _current, _since) = (_current, 0, now);
        }

        _current = Math.Max(_current, peak);
        var loudest = Math.Max(_previous, _current);
        return loudest > 0 ? Math.Round(Math.Max(20 * Math.Log10(loudest), NoSignalDb), 1) : NoSignalDb;
    }
}

/// <summary>
/// Detects uninterrupted exact-zero peaks from capture start; any positive peak clears immediately. Noise
/// reduction can also give exact zero while nobody talks, so the user can choose a longer wait.
/// </summary>
internal sealed class NoSignalDetector(TimeSpan requiredSilence)
{
    public static readonly TimeSpan DefaultSilence = TimeSpan.FromSeconds(2);

    private TimeSpan _silentSince;

    public bool Next(float peak, TimeSpan now)
    {
        if (peak != 0)
        {
            _silentSince = now;
            return false;
        }

        return now - _silentSince >= requiredSilence;
    }
}
