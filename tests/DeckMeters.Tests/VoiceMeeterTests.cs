using System.Collections.Concurrent;
using DeckMeters.VoiceMeeter;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckMeters.Tests;

public class VoiceMeeterTests
{
    // First channel and count, from the tables in VoicemeeterRemote.h.
    [Theory]
    [InlineData(1, 2, 2, 2)]
    [InlineData(1, 3, 4, 8)]
    [InlineData(2, 1, 0, 2)]
    [InlineData(2, 4, 6, 8)]
    [InlineData(2, 5, 14, 8)]
    [InlineData(3, 6, 10, 8)]
    [InlineData(3, 8, 26, 8)]
    public void A_strip_has_its_own_channels(int edition, int strip, int first, int count)
        => Assert.Equal((first, count), VoiceMeeterLayout.Channels(edition, strip));

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 6)]
    [InlineData(0, 1)]
    public void A_strip_that_does_not_exist_has_none(int edition, int strip)
        => Assert.Null(VoiceMeeterLayout.Channels(edition, strip));

    [Fact]
    public void Tiles_share_one_connection_and_get_their_own_strip()
    {
        var remote = new FakeRemote { Type = 2 };
        var connections = 0;
        var input = new ConcurrentQueue<MeterReading>();
        var aux = new ConcurrentQueue<MeterReading>();
        using (var monitor = new VoiceMeeterMonitor(() => { connections++; return remote; }, NullLogger.Instance))
        {
            using (monitor.Watch(4, input.Enqueue))
            using (monitor.Watch(5, aux.Enqueue))
            {
                Eventually(() => input.Any(r => r is { Status: MeterStatus.Sound, Decibels: 0 }));
                Eventually(() => aux.Any(r => r.Status == MeterStatus.Muted));
            }

            // A tile that opens later uses the same connection.
            var later = new ConcurrentQueue<MeterReading>();
            using (monitor.Watch(9, later.Enqueue))
            {
                Eventually(() => later.Any(r => r.Status == MeterStatus.NoStrip));
            }

            Assert.False(remote.Disposed);
        }

        Assert.Equal(1, connections);
        Assert.True(remote.Disposed);
        Assert.Single(remote.Threads.Distinct());
    }

    [Fact]
    public void The_bar_comes_back_when_VoiceMeeter_starts()
    {
        var remote = new FakeRemote();
        var readings = new ConcurrentQueue<MeterReading>();
        using var monitor = new VoiceMeeterMonitor(() => remote, NullLogger.Instance);
        using var tile = monitor.Watch(4, readings.Enqueue);
        Eventually(() => readings.Any(r => r.Status == MeterStatus.NotRunning));

        remote.Type = 2;
        Eventually(() => readings.Any(r => r.Status == MeterStatus.Sound));
    }

    [Fact]
    public void Without_VoiceMeeter_the_tile_says_so()
    {
        var readings = new ConcurrentQueue<MeterReading>();
        using var monitor = new VoiceMeeterMonitor(
            () => throw new InvalidOperationException("VoiceMeeter is not installed."), NullLogger.Instance);
        using var tile = monitor.Watch(1, readings.Enqueue);
        Eventually(() => readings.Any(r => r.Status == MeterStatus.NotRunning));
    }

    private static void Eventually(Func<bool> condition)
        => Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5)));

    // Strip 4 plays at full volume, strip 5 is muted.
    private sealed class FakeRemote : IVoiceMeeterRemote
    {
        public volatile int Type;

        public bool Disposed { get; private set; }

        public ConcurrentBag<int> Threads { get; } = [];

        public int Edition()
        {
            Threads.Add(Environment.CurrentManagedThreadId);
            return Type;
        }

        public float Peak(int firstChannel, int count) => firstChannel == 6 ? 1f : 0f;

        public bool Muted(int strip) => strip == 5;

        public void Dispose() => Disposed = true;
    }
}
