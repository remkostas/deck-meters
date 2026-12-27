using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckMeters.Tests;

public class MicrophoneMonitorTests
{
    [Fact]
    public void Reopens_after_a_device_disappears_and_reappears()
    {
        var opens = 0;
        var readings = new List<double?>();
        using var monitor = new MicrophoneMonitor("usb", (_, level) =>
        {
            lock (readings) readings.Add(level);
        }, NullLogger.Instance, _ =>
        {
            if (Interlocked.Increment(ref opens) == 1) throw new InvalidOperationException("unplugged");
            return new FakeMicrophone();
        }, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1));

        Assert.True(SpinWait.SpinUntil(() =>
        {
            lock (readings) return readings.Any(level => level is not null);
        }, TimeSpan.FromSeconds(2)));
        Assert.True(opens >= 2);
        lock (readings) Assert.Contains(null, readings);
    }

    private sealed class FakeMicrophone : IMicrophoneDevice
    {
        public string Name => "usb";
        public (float Peak, bool Muted) Read() => (0.5f, false);
        public void Dispose() { }
    }

    [Fact]
    public void Read_failure_clears_the_level_and_retries()
    {
        var opens = 0;
        var readings = new List<double?>();
        using var monitor = new MicrophoneMonitor("usb", (_, level) =>
        {
            lock (readings) readings.Add(level);
        }, NullLogger.Instance, _ => Interlocked.Increment(ref opens) == 1
            ? new FailingMicrophone()
            : new FakeMicrophone(), TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1));

        Assert.True(SpinWait.SpinUntil(() =>
        {
            lock (readings) return readings.Any(level => level is not null);
        }, TimeSpan.FromSeconds(2)));
        lock (readings) Assert.Contains(null, readings);
        Assert.True(opens >= 2);
    }

    private sealed class FailingMicrophone : IMicrophoneDevice
    {
        public string Name => "usb";
        public (float Peak, bool Muted) Read() => throw new InvalidOperationException("unplugged");
        public void Dispose() { }
    }

    [Fact]
    public void Stopping_monitor_closes_its_device()
    {
        var microphone = new TrackedMicrophone();
        using (var monitor = new MicrophoneMonitor("usb", (_, _) => { }, NullLogger.Instance,
            _ => microphone, TimeSpan.FromMilliseconds(1)))
        {
            Assert.True(SpinWait.SpinUntil(() => microphone.Reads > 0, TimeSpan.FromSeconds(2)));
        }
        Assert.True(microphone.Disposed);
    }

    private sealed class TrackedMicrophone : IMicrophoneDevice
    {
        public int Reads;
        public bool Disposed;
        public string Name => "usb";
        public (float Peak, bool Muted) Read()
        {
            Interlocked.Increment(ref Reads);
            return (0.5f, false);
        }
        public void Dispose() => Disposed = true;
    }
}