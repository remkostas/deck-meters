using Xunit;

namespace DeckMeters.Tests;

public class RecentLevelTests
{
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Quiet_noise_keeps_its_exact_level()
        => Assert.Equal(-80, new RecentLevel().Next(0.0001f, At(0)));

    [Fact]
    public void A_short_gap_does_not_count_as_no_signal_but_a_long_one_does()
    {
        var level = new RecentLevel();
        level.Next(0.1f, At(0.5));
        Assert.Equal(-20, level.Next(0, At(1)));
        Assert.Equal(-20, level.Next(0, At(1.9)));
        Assert.Equal(RecentLevel.NoSignalDb, level.Next(0, At(2.1)));
    }

    [Fact]
    public void No_signal_requires_two_full_seconds_including_the_initial_capture_interval()
    {
        var detector = new NoSignalDetector(NoSignalDetector.DefaultSilence);
        Assert.False(detector.Next(0, At(0)));
        Assert.False(detector.Next(0, At(1.999)));
        Assert.True(detector.Next(0, At(2)));
    }

    [Fact]
    public void A_short_silence_gap_and_any_positive_peak_reset_the_no_signal_delay()
    {
        var detector = new NoSignalDetector(NoSignalDetector.DefaultSilence);
        Assert.False(detector.Next(0, At(0)));
        Assert.False(detector.Next(0, At(1.5)));
        Assert.False(detector.Next(0.0000001f, At(1.6)));
        Assert.False(detector.Next(0, At(3.599)));
        Assert.True(detector.Next(0, At(3.6)));
        Assert.False(detector.Next(float.Epsilon, At(3.61)));
    }

    [Fact]
    public void A_longer_chosen_wait_bridges_a_pause_and_still_clears_at_once()
    {
        var detector = new NoSignalDetector(At(10));
        Assert.False(detector.Next(0.1f, At(1)));
        Assert.False(detector.Next(0, At(10.9)));
        Assert.True(detector.Next(0, At(11)));
        Assert.False(detector.Next(float.Epsilon, At(11.05)));
    }

    [Fact]
    public void Sound_counts_at_once()
    {
        var level = new RecentLevel();
        level.Next(0, At(0));
        Assert.Equal(0, level.Next(1, At(0.05)));
    }
}
