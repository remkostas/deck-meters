using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckMeters.Tests;

public class MicrophoneMonitorPoolTests
{
    [Fact]
    public void Background_named_choice_and_Windows_default_tile_share_one_capture_stream()
    {
        var created = new List<FakeMonitor>();
        var pool = new MicrophoneMonitorPool(
            selector => selector is "" or "USB Audio" ? "endpoint:usb" : selector,
            (_, identity, publish, publishLevel) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel);
                created.Add(monitor);
                return monitor;
            });
        var first = new List<MeterReading>();
        var second = new List<MeterReading>();
        var shared = new SharedLevel();

        using var background = pool.Watch("USB Audio", first.Add, shared, background: true);
        using var defaultTile = pool.Watch("", second.Add, shared);
        Assert.Single(created);
        created[0].Publish(new MeterReading(MeterStatus.Sound));
        created[0].PublishLevel(-14);
        Assert.Single(first);
        Assert.Single(second);
        Assert.Equal<double?>(-14, shared.Value);
    }

    [Fact]
    public void Capture_stops_when_the_last_tile_closes_or_the_pool_is_disposed()
    {
        var created = new List<FakeMonitor>();
        var pool = NewPool(created);
        var first = pool.Watch("USB Audio", _ => { });
        var second = pool.Watch("USB Audio", _ => { });

        first.Dispose();
        Assert.False(created[0].Disposed);
        second.Dispose();
        Assert.True(created[0].Disposed);

        var third = pool.Watch("USB Audio", _ => { });
        pool.Dispose();
        Assert.True(created[1].Disposed);
        third.Dispose();
    }

    [Fact]
    public void Background_level_wins_even_when_a_tile_shares_a_different_microphone()
    {
        var created = new List<FakeMonitor>();
        var pool = new MicrophoneMonitorPool(
            selector => selector,
            (_, identity, publish, publishLevel) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel);
                created.Add(monitor);
                return monitor;
            });
        var shared = new SharedLevel();
        using var background = pool.Watch("background", _ => { }, shared, background: true);
        using var tile = pool.Watch("tile", _ => { }, shared);

        created.Single(monitor => monitor.Identity == "background").PublishLevel(-35);
        created.Single(monitor => monitor.Identity == "tile").PublishLevel(-8);
        Assert.Equal<double?>(-35, shared.Value);

        created.Single(monitor => monitor.Identity == "background").PublishLevel(null);
        Assert.Null(shared.Value);
    }

    [Fact]
    public void Releasing_background_source_restores_tile_level_and_reset_clears_stale_values()
    {
        var levels = new SharedLevel();
        var tile = levels.Open();
        tile.Publish(-24);
        var background = levels.Open(background: true);
        background.Publish(-11);
        Assert.Equal<double?>(-11, levels.Value);

        background.Dispose();
        Assert.Equal<double?>(-24, levels.Value);
        levels.Reset();
        Assert.Null(levels.Value);
        tile.Dispose();
    }

    [Fact]
    public void Monitor_retries_after_unplug_or_open_failure()
    {
        var attempts = 0;
        using var read = new ManualResetEventSlim();
        using var monitor = new MicrophoneMonitor(
            () =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                    throw new InvalidOperationException("device unplugged");
                return new FakeCapture(read);
            },
            _ => { },
            _ => { },
            NullLogger.Instance,
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(10));

        Assert.True(read.Wait(TimeSpan.FromSeconds(2)));
        Assert.True(attempts >= 2);
    }

    private static MicrophoneMonitorPool NewPool(List<FakeMonitor> created)
        => new(selector => selector, (_, identity, publish, publishLevel) =>
        {
            var monitor = new FakeMonitor(identity, publish, publishLevel);
            created.Add(monitor);
            return monitor;
        });

    private sealed class FakeMonitor(
        string identity,
        Action<MeterReading> publish,
        Action<double?> publishLevel) : IDisposable
    {
        public string Identity { get; } = identity;
        public bool Disposed { get; private set; }
        public void Publish(MeterReading reading) => publish(reading);
        public void PublishLevel(double? level) => publishLevel(level);
        public void Dispose() => Disposed = true;
    }

    private sealed class FakeCapture(ManualResetEventSlim read) : IMicrophoneCapture
    {
        public string Name => "Test microphone";
        public (float Peak, bool Muted) Read()
        {
            read.Set();
            return (0.25f, false);
        }
        public void Dispose() { }
    }
}
