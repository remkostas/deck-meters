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
    public void Sound_counts_at_once()
    {
        var level = new RecentLevel();
        level.Next(0, At(0));
        Assert.Equal(0, level.Next(1, At(0.05)));
    }
}
