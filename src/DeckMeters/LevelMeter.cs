namespace DeckMeters;

public enum MeterStatus
{
    Starting,
    Sound,
    Silent,
    Muted,
    NoDevice,
    NotRunning,
    NoStrip,
}

/// <param name="Level">Length of the bar, 0 to 1.</param>
/// <param name="Hold">Recent loudest point, 0 to 1.</param>
/// <param name="Decibels">The hold value in dB, 0 is the loudest possible.</param>
public sealed record MeterReading(MeterStatus Status, double Level = 0, double Hold = 0, int Decibels = LevelMeter.FloorDb);

/// <summary>Turns raw peak values into a calm bar: up at once, down slowly, with a short peak hold.</summary>
public sealed class LevelMeter
{
    public const int FloorDb = -60;

    private const double FallPerSecond = 1.2;
    private const double HoldFallPerSecond = 0.5;
    private static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SilenceTime = TimeSpan.FromSeconds(3);

    private double _level;
    private double _hold;
    private TimeSpan _holdSince;
    private TimeSpan _lastSound;
    private TimeSpan? _last;

    public static double Position(double decibels) => Math.Clamp((decibels - FloorDb) / -FloorDb, 0, 1);

    public MeterReading Next(float peak, bool muted, TimeSpan now)
    {
        var elapsed = _last is { } last ? (now - last).TotalSeconds : 0;
        if (_last is null)
        {
            _lastSound = now;
        }

        _last = now;
        if (muted)
        {
            _level = _hold = 0;
            _lastSound = now;
            return new MeterReading(MeterStatus.Muted);
        }

        var target = peak > 0 ? Position(20 * Math.Log10(peak)) : 0;
        _level = Math.Max(target, _level - (FallPerSecond * elapsed));
        if (_level >= _hold)
        {
            (_hold, _holdSince) = (_level, now);
        }
        else if (now - _holdSince > HoldTime)
        {
            _hold = Math.Max(_level, _hold - (HoldFallPerSecond * elapsed));
        }

        if (target > 0)
        {
            _lastSound = now;
        }

        // Rounded, so a steady sound does not send updates that nobody can see.
        return now - _lastSound >= SilenceTime
            ? new MeterReading(MeterStatus.Silent)
            : new MeterReading(MeterStatus.Sound, Math.Round(_level, 2), Math.Round(_hold, 2),
                (int)Math.Round(FloorDb + (_hold * -FloorDb)));
    }
}
