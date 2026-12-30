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
            (_, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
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
            (_, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
                created.Add(monitor);
                return monitor;
            });
        var shared = new SharedLevel();
        using var background = pool.Watch("background", _ => { }, shared, background: true);
        using var tile = pool.Watch("tile", _ => { }, shared);

        created.Single(monitor => monitor.Identity == "background").PublishLevel(-35);
        created.Single(monitor => monitor.Identity == "background").PublishNoSignal(false);
        created.Single(monitor => monitor.Identity == "tile").PublishLevel(-8);
        created.Single(monitor => monitor.Identity == "tile").PublishNoSignal(true);
        Assert.Equal<double?>(-35, shared.Value);
        Assert.False(shared.NoSignal);

        created.Single(monitor => monitor.Identity == "background").PublishLevel(null);
        created.Single(monitor => monitor.Identity == "background").PublishNoSignal(null);
        Assert.Null(shared.Value);
        Assert.Null(shared.NoSignal);
    }

    [Fact]
    public void Releasing_background_source_restores_tile_level_and_reset_clears_stale_values()
    {
        var levels = new SharedLevel();
        var tile = levels.Open();
        tile.Publish(-24);
        tile.PublishNoSignal(true);
        var background = levels.Open(background: true);
        background.Publish(-11);
        background.PublishNoSignal(false);
        Assert.Equal<double?>(-11, levels.Value);
        Assert.False(levels.NoSignal);

        background.Dispose();
        Assert.Equal<double?>(-24, levels.Value);
        Assert.True(levels.NoSignal);
        levels.Reset();
        Assert.Null(levels.Value);
        Assert.Null(levels.NoSignal);
        tile.Dispose();
    }

    [Fact]
    public void Unavailable_selector_rejoins_resolved_endpoint_after_replug()
    {
        var connected = false;
        var created = new List<FakeMonitor>();
        using var pool = new MicrophoneMonitorPool(
            selector => connected ? "endpoint:usb" : throw new InvalidOperationException("unplugged"),
            (_, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
                created.Add(monitor);
                return monitor;
            });
        var first = new List<MeterReading>();
        var second = new List<MeterReading>();
        using var background = pool.Watch("USB Audio", first.Add);
        connected = true;
        using var tile = pool.Watch("", second.Add);

        Assert.True(created[0].Disposed);
        var active = Assert.Single(created, monitor => !monitor.Disposed);
        Assert.Equal("endpoint:usb", active.Identity);
        active.Publish(new MeterReading(MeterStatus.Sound));
        Assert.Single(first);
        Assert.Single(second);
    }

    [Fact]
    public void Resolved_fallback_merges_with_an_existing_endpoint_without_losing_subscribers()
    {
        var connected = false;
        var created = new List<FakeMonitor>();
        using var pool = new MicrophoneMonitorPool(
            selector => selector == "background" && !connected
                ? throw new InvalidOperationException("unplugged")
                : selector == "different" ? "endpoint:other" : "endpoint:usb",
            (_, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
                created.Add(monitor);
                return monitor;
            });
        var levels = new SharedLevel();
        var backgroundReadings = new List<MeterReading>();
        var tileReadings = new List<MeterReading>();
        var background = pool.Watch("background", backgroundReadings.Add, levels, background: true);
        var tile = pool.Watch("USB Audio", tileReadings.Add, levels);
        using var other = pool.Watch("different", _ => { }, levels);
        Assert.Equal(3, created.Count);
        created[1].PublishLevel(-9);
        Assert.Null(levels.Value); // The unavailable background still has priority over the tile.
        connected = true;

        using var alias = pool.Watch("", _ => { });
        Assert.True(created[0].Disposed);
        Assert.Single(created, monitor => monitor.Identity == "endpoint:usb" && !monitor.Disposed);
        var endpoint = created[1];
        endpoint.Publish(new MeterReading(MeterStatus.Sound));
        endpoint.PublishLevel(-19);
        endpoint.PublishNoSignal(false);
        created[2].PublishLevel(-2);
        Assert.Single(backgroundReadings);
        Assert.Single(tileReadings);
        Assert.Equal<double?>(-19, levels.Value);
        Assert.False(levels.NoSignal);
        created[0].PublishLevel(-1); // A late callback from the retired monitor must not win.
        created[0].PublishNoSignal(true);
        Assert.Equal<double?>(-19, levels.Value);
        Assert.False(levels.NoSignal);

        background.Dispose();
        Assert.False(endpoint.Disposed);
        Assert.Equal<double?>(-19, levels.Value);
        tile.Dispose();
        Assert.False(endpoint.Disposed);
        alias.Dispose();
        Assert.True(endpoint.Disposed);
        Assert.Equal<double?>(-2, levels.Value);
        other.Dispose();
        Assert.Null(levels.Value);
    }

    [Fact]
    public void Concurrent_aliases_after_fallback_collision_share_one_live_endpoint()
    {
        var connected = false;
        var created = new List<FakeMonitor>();
        using var pool = new MicrophoneMonitorPool(
            selector => selector == "background" && !connected
                ? throw new InvalidOperationException("unplugged") : "endpoint:usb",
            (_, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
                created.Add(monitor);
                return monitor;
            });
        var levels = new SharedLevel();
        using var background = pool.Watch("background", _ => { }, levels, background: true);
        using var tile = pool.Watch("USB Audio", _ => { });
        connected = true;
        var watchers = new IDisposable[12];
        Parallel.For(0, watchers.Length, i => watchers[i] = pool.Watch("", _ => { }));
        Assert.Single(created, monitor => !monitor.Disposed);
        foreach (var watcher in watchers) watcher.Dispose();
        Assert.False(created[1].Disposed);
        created[1].PublishLevel(-15);
        Assert.Equal<double?>(-15, levels.Value);
        pool.Dispose();
        Assert.True(created[1].Disposed);
        Assert.Null(levels.Value);
    }

    [Fact]
    public void Closing_last_subscriber_cannot_dispose_a_new_watch()
    {
        var created = new List<FakeMonitor>();
        using var pool = NewPool(created);
        var level = new SharedLevel();
        var first = pool.Watch("USB Audio", _ => { }, level);
        var gate = typeof(SharedLevel).GetField("_gate", System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance)!.GetValue(level)!;
        var entries = (System.Collections.IDictionary)typeof(MicrophoneMonitorPool)
            .GetField("_entries", System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance)!.GetValue(pool)!;
        var entry = entries["USB Audio"]!;
        var subscribers = (System.Collections.ICollection)entry.GetType()
            .GetField("_subscribers", System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance)!.GetValue(entry)!;
        Thread? closer = null;
        IDisposable? next = null;
        var hold = ((Lock)gate).EnterScope();
        try
        {
            closer = new Thread(first.Dispose);
            closer.Start();
            Assert.True(SpinWait.SpinUntil(() => subscribers.Count == 0,
                TimeSpan.FromSeconds(2)), "Close did not remove the last subscriber");
            next = pool.Watch("USB Audio", _ => { });
        }
        finally
        {
            hold.Dispose();
            Assert.True(closer is null || closer.Join(TimeSpan.FromSeconds(2)));
        }

        Assert.Equal(2, created.Count);
        Assert.True(created[0].Disposed);
        Assert.False(created[1].Disposed);
        next!.Dispose();
        Assert.True(created[1].Disposed);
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
            _ => { },
            NullLogger.Instance,
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(10));

        Assert.True(read.Wait(TimeSpan.FromSeconds(2)));
        Assert.True(attempts >= 2);
    }

    [Fact]
    public void Monitor_uses_the_chosen_wait_for_no_signal()
    {
        using var reported = new ManualResetEventSlim();
        var early = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var monitor = new MicrophoneMonitor(
            () => new SilentCapture(),
            _ => { },
            _ => { },
            noSignal =>
            {
                if (noSignal != true) return;
                if (clock.Elapsed < TimeSpan.FromSeconds(3)) Interlocked.Increment(ref early);
                reported.Set();
            },
            NullLogger.Instance,
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromSeconds(3)); // longer than the default, so a wait that is not passed on fails here

        Assert.True(reported.Wait(TimeSpan.FromSeconds(20)));
        Assert.Equal(0, early);
    }

    private sealed class SilentCapture : IMicrophoneCapture
    {
        public string Name => "Silent";
        public (float Peak, bool Muted) Read() => (0, false);
        public void Dispose() { }
    }

    [Fact]
    public void Reconnected_fallback_merges_without_a_new_watch()
    {
        var connected = false;
        var created = new List<FakeMonitor>();
        using var pool = new MicrophoneMonitorPool(
            selector => selector == "fallback" && !connected
                ? throw new InvalidOperationException("unplugged") : "endpoint:usb",
            (_, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
                created.Add(monitor);
                return monitor;
            });
        var first = new List<MeterReading>();
        var second = new List<MeterReading>();
        var levels = new SharedLevel();
        var fallback = pool.Watch("fallback", first.Add, levels, background: true);
        var existing = pool.Watch("USB", second.Add, levels);
        created[1].PublishLevel(-9);
        Assert.Null(levels.Value);
        connected = true;
        created[0].Publish(new MeterReading(MeterStatus.Sound));
        Assert.True(SpinWait.SpinUntil(() => created[0].Disposed, TimeSpan.FromSeconds(2)),
            "Reconnect left the fallback capture open until another Watch");
        created[1].Publish(new MeterReading(MeterStatus.Sound));
        created[1].PublishLevel(-19);
        Assert.Equal(2, first.Count); // One recovery reading and one from the shared endpoint.
        Assert.Single(second);
        Assert.Equal<double?>(-19, levels.Value);
        created[0].PublishLevel(-1); // Retired stream cannot override the merged level.
        Assert.Equal<double?>(-19, levels.Value);
        Assert.Single(created, monitor => !monitor.Disposed);
        fallback.Dispose();
        Assert.False(created[1].Disposed);
        existing.Dispose();
        Assert.True(created[1].Disposed);
        Assert.Null(levels.Value);
    }

    [Fact]
    public void Disconnect_makes_no_signal_unavailable_before_followup_callbacks()
    {
        var created = new List<FakeMonitor>();
        using var pool = NewPool(created);
        var shared = new SharedLevel();
        using var tile = pool.Watch("USB Audio", _ => { }, shared);
        created[0].PublishLevel(RecentLevel.NoSignalDb);
        created[0].PublishNoSignal(true);
        Assert.True(shared.NoSignal);

        created[0].Publish(new MeterReading(MeterStatus.NoDevice));
        Assert.Null(shared.NoSignal);
        Assert.Null(shared.Value);
    }

    [Fact]
    public void Default_switch_to_watched_sounding_endpoint_does_not_keep_old_silence()
    {
        var currentDefault = "endpoint:silent";
        var created = new List<FakeMonitor>();
        using var pool = new MicrophoneMonitorPool(
            selector => selector == "" ? Volatile.Read(ref currentDefault) : "endpoint:sounding",
            (_, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
                created.Add(monitor);
                return monitor;
            });
        var shared = new SharedLevel();
        using var background = pool.Watch("", _ => { }, shared, background: true);
        using var namedTile = pool.Watch("Sounding mic", _ => { }, shared);
        var silent = created[0];
        var sounding = created[1];
        sounding.PublishLevel(-9);
        sounding.PublishNoSignal(false);
        silent.PublishLevel(RecentLevel.NoSignalDb);
        silent.PublishNoSignal(true);
        Assert.True(shared.NoSignal);

        Volatile.Write(ref currentDefault, "endpoint:sounding");
        silent.Publish(new MeterReading(MeterStatus.Sound));
        Assert.True(SpinWait.SpinUntil(() => silent.Disposed, TimeSpan.FromSeconds(3)),
            "Default subscriber did not transfer to the already watched endpoint");
        Assert.NotEqual(true, shared.NoSignal); // No new sample from the sounding endpoint yet.
        Assert.Null(shared.Value); // The numeric value must not describe the old microphone either.
        sounding.PublishLevel(-9);
        sounding.PublishNoSignal(false);
        Assert.Equal<double?>(-9, shared.Value);
        Assert.False(shared.NoSignal);
    }

    [Theory]
    [InlineData(true)] // The choice turns out to mean a microphone that is already watched.
    [InlineData(false)] // A new capture replaces the fallback.
    public void Resolved_fallback_does_not_keep_old_silence(bool alreadyWatched)
    {
        var connected = false;
        var created = new List<FakeMonitor>();
        using var pool = new MicrophoneMonitorPool(
            selector => selector != "fallback" ? "endpoint:" + selector
                : connected ? "endpoint:sounding" : throw new InvalidOperationException("unplugged"),
            (_, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
                created.Add(monitor);
                return monitor;
            });
        var shared = new SharedLevel();
        using var background = pool.Watch("fallback", _ => { }, shared, background: true);
        using var sounding = alreadyWatched ? pool.Watch("sounding", _ => { }, shared) : null;
        created[0].PublishLevel(RecentLevel.NoSignalDb);
        created[0].PublishNoSignal(true);
        if (alreadyWatched) created[1].PublishNoSignal(false);
        Assert.True(shared.NoSignal);

        connected = true;
        using var other = pool.Watch("other", _ => { }); // Reconciles the fallback before it returns.

        Assert.True(created[0].Disposed);
        Assert.NotEqual(true, shared.NoSignal); // No new sample from the new source yet.
        Assert.Null(shared.Value);
        var active = Assert.Single(created, monitor => monitor.Identity == "endpoint:sounding");
        active.PublishLevel(-19);
        active.PublishNoSignal(false);
        Assert.Equal<double?>(-19, shared.Value);
        Assert.False(shared.NoSignal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sample_is_written_under_the_gate_that_a_move_takes(bool level)
    {
        var created = new List<FakeMonitor>();
        using var pool = NewPool(created);
        var shared = new SharedLevel();
        using var tile = pool.Watch("USB Audio", _ => { }, shared);
        const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance;
        var shareGate = (Lock)typeof(SharedLevel).GetField("_gate", Private)!.GetValue(shared)!;
        var entries = (System.Collections.IDictionary)typeof(MicrophoneMonitorPool)
            .GetField("_entries", Private)!.GetValue(pool)!;
        var entry = entries["USB Audio"]!;
        var entryGate = entry.GetType().GetField("_gate", Private)!.GetValue(entry)!;
        var capture = new Thread(() =>
        {
            if (level) created[0].PublishLevel(-9);
            else created[0].PublishNoSignal(true);
        });

        // Stop the sample just before it reaches the share. A move must not be able to slip in here.
        var free = true;
        var hold = shareGate.EnterScope();
        try
        {
            capture.Start();
            Assert.True(SpinWait.SpinUntil(() => (capture.ThreadState & ThreadState.WaitSleepJoin) != 0,
                TimeSpan.FromSeconds(2)), "The sample did not reach the share");
            free = Monitor.TryEnter(entryGate);
            if (free) Monitor.Exit(entryGate);
        }
        finally
        {
            hold.Dispose();
            Assert.True(capture.Join(TimeSpan.FromSeconds(2)));
        }

        Assert.False(free);
    }

    [Fact]
    public void Default_switch_does_not_make_old_named_tile_share_new_default_capture()
    {
        var currentDefault = "endpoint:old";
        var created = new List<(string Selector, FakeMonitor Monitor)>();
        using var pool = new MicrophoneMonitorPool(
            selector => selector == "" ? currentDefault : "endpoint:old",
            (selector, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
                created.Add((selector, monitor));
                return monitor;
            });
        var defaultReadings = new List<MeterReading>();
        var oldReadings = new List<MeterReading>();
        var levels = new SharedLevel();
        using var defaultTile = pool.Watch("", defaultReadings.Add, levels, background: true);
        using var oldTile = pool.Watch("Old mic", oldReadings.Add, levels);
        Assert.Equal("endpoint:old", created[0].Selector); // Pin capture, not the mutable "" choice.
        currentDefault = "endpoint:new";
        created[0].Monitor.Publish(new MeterReading(MeterStatus.NoDevice));
        Assert.True(SpinWait.SpinUntil(() =>
        {
            if (created.Count != 2) return false;
            created[1].Monitor.Publish(new MeterReading(MeterStatus.Sound));
            return defaultReadings.Count > 1; // The new stream has the transferred default watcher.
        }, TimeSpan.FromSeconds(3)));
        Assert.Equal("endpoint:new", created[1].Selector);
        oldReadings.Clear();
        defaultReadings.Clear();
        created[0].Monitor.Publish(new MeterReading(MeterStatus.Sound));
        Assert.Single(oldReadings);
        Assert.Empty(defaultReadings);
        created[1].Monitor.Publish(new MeterReading(MeterStatus.Sound));
        Assert.Single(defaultReadings);
        Assert.Single(oldReadings);
        created[1].Monitor.PublishLevel(-19);
        created[0].Monitor.PublishLevel(-2);
        Assert.Equal<double?>(-19, levels.Value);
        Assert.False(created[0].Monitor.Disposed);
        Assert.False(created[1].Monitor.Disposed);
    }

    [Theory]
    [InlineData("USB Audio")]
    [InlineData("")]
    public void Microphone_that_returns_with_a_new_endpoint_id_is_found_again(string selector)
    {
        string? endpoint = "endpoint:port1";
        var created = new System.Collections.Concurrent.ConcurrentQueue<FakeMonitor>();
        using var pool = new MicrophoneMonitorPool(
            _ => Volatile.Read(ref endpoint) ?? throw new InvalidOperationException("unplugged"),
            (_, identity, publish, publishLevel, publishNoSignal) =>
            {
                var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
                created.Enqueue(monitor);
                return monitor;
            });
        var readings = new System.Collections.Concurrent.ConcurrentQueue<MeterReading>();
        var levels = new SharedLevel();
        var background = pool.Watch(selector, readings.Enqueue, levels, background: true);
        var first = created.Single();
        Volatile.Write(ref endpoint, null);
        first.Publish(new MeterReading(MeterStatus.NoDevice));
        Volatile.Write(ref endpoint, "endpoint:port2");
        Assert.True(SpinWait.SpinUntil(() =>
        {
            first.Publish(new MeterReading(MeterStatus.NoDevice));
            Thread.Sleep(20);
            return first.Disposed;
        }, TimeSpan.FromSeconds(5)), "Still waiting for the old endpoint");

        var active = Assert.Single(created, monitor => !monitor.Disposed);
        Assert.Equal("endpoint:port2", active.Identity);
        readings.Clear();
        active.Publish(new MeterReading(MeterStatus.Sound));
        active.PublishLevel(-19);
        Assert.Single(readings);
        Assert.Equal<double?>(-19, levels.Value);
        background.Dispose();
        Assert.True(active.Disposed);
    }

    [Fact]
    public void Named_choice_is_not_looked_up_again_while_its_microphone_works()
    {
        var endpoint = "endpoint:one";
        var created = new List<FakeMonitor>();
        using var pool = new MicrophoneMonitorPool(_ => Volatile.Read(ref endpoint), (_, identity, publish, publishLevel, publishNoSignal) =>
        {
            var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
            lock (created) created.Add(monitor);
            return monitor;
        });
        using var tile = pool.Watch("USB Audio", _ => { });
        Volatile.Write(ref endpoint, "endpoint:two");
        created[0].Publish(new MeterReading(MeterStatus.Sound));
        Thread.Sleep(200);
        lock (created) Assert.Single(created);
        Assert.False(created[0].Disposed);
    }

    private static MicrophoneMonitorPool NewPool(List<FakeMonitor> created)
        => new(selector => selector, (_, identity, publish, publishLevel, publishNoSignal) =>
        {
            var monitor = new FakeMonitor(identity, publish, publishLevel, publishNoSignal);
            created.Add(monitor);
            return monitor;
        });

    private sealed class FakeMonitor(
        string identity,
        Action<MeterReading> publish,
        Action<double?> publishLevel,
        Action<bool?> publishNoSignal) : IDisposable
    {
        public string Identity { get; } = identity;
        public bool Disposed { get => _disposed; private set => _disposed = value; }
        private volatile bool _disposed;
        public void Publish(MeterReading reading) => publish(reading);
        public void PublishLevel(double? level) => publishLevel(level);
        public void PublishNoSignal(bool? value) => publishNoSignal(value);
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
