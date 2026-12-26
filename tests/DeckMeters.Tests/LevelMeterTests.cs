using Xunit;

namespace DeckMeters.Tests;

public class LevelMeterTests
{
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData(1f, 1)]
    [InlineData(0.1f, 0.67)]
    [InlineData(0.001f, 0)]
    public void The_bar_follows_the_loudness(float peak, double expected)
        => Assert.Equal(expected, new LevelMeter().Next(peak, false, At(0)).Level, 2);

    [Fact]
    public void The_bar_falls_slowly_and_the_peak_stays_a_moment()
    {
        var meter = new LevelMeter();
        meter.Next(1f, false, At(0));
        var next = meter.Next(0f, false, At(0.1));
        Assert.Equal(0.88, next.Level, 2);
        Assert.Equal(1, next.Hold);
    }

    [Fact]
    public void Silence_is_reported_after_three_seconds_and_ends_with_the_first_sound()
    {
        var meter = new LevelMeter();
        meter.Next(0.5f, false, At(0));
        Assert.Equal(MeterStatus.Sound, meter.Next(0f, false, At(2.9)).Status);
        Assert.Equal(MeterStatus.Silent, meter.Next(0f, false, At(3)).Status);
        Assert.Equal(MeterStatus.Sound, meter.Next(0.5f, false, At(3.1)).Status);
    }

    [Fact]
    public void A_muted_microphone_shows_no_level()
        => Assert.Equal(new MeterReading(MeterStatus.Muted), new LevelMeter().Next(1f, true, At(0)));

    [Fact]
    public void An_empty_bar_draws_nothing_and_a_full_one_fills_the_box()
    {
        Assert.Equal("M0 0 Z", MeterView.Box(true, 0, 0));
        Assert.Equal("M0 0 L1 0 L1 1 L0 1 Z", MeterView.Box(true, 0, 1));
    }
}
