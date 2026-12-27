using Xunit;

namespace DeckMeters.Tests;

public class MicrophoneStreamsTests
{
    [Fact]
    public void Same_reference_uses_one_stream_until_last_owner_closes()
    {
        var sources = new List<FakeSource>();
        using var streams = new MicrophoneStreams((_, publish) =>
        {
            var source = new FakeSource(publish);
            sources.Add(source);
            return source;
        }, new SharedLevel());

        var first = streams.Watch("USB Audio", _ => { }, true);
        var second = streams.Watch("USB Audio", _ => { }, false);
        Assert.Single(sources);
        first.Dispose();
        Assert.False(sources[0].Disposed);
        second.Dispose();
        Assert.True(sources[0].Disposed);
    }

    [Fact]
    public void Default_and_explicit_name_for_same_endpoint_start_only_one_source()
    {
        var starts = 0;
        using var streams = new MicrophoneStreams((_, publish) =>
        {
            starts++;
            return new FakeSource(publish);
        }, new SharedLevel(), device => device is "" or "USB Audio" ? "endpoint-42" : device);

        using var background = streams.Watch("", _ => { }, true, background: true);
        using var tile = streams.Watch("USB Audio", _ => { }, true);
        Assert.Equal(1, starts);
    }

    [Fact]
    public void Background_remains_the_variable_source_while_another_tile_is_visible()
    {
        var sources = new Dictionary<string, FakeSource>();
        var level = new SharedLevel();
        using var streams = new MicrophoneStreams((device, publish) =>
            sources[device] = new FakeSource(publish), level);
        using var tile = streams.Watch("headset", _ => { }, true);
        using var background = streams.Watch("usb", _ => { }, true, background: true);
        sources["headset"].Send(-12);
        sources["usb"].Send(-35);
        Assert.Equal(-35, level.Value);
        background.Dispose();
        Assert.Equal(-12, level.Value);
    }

    [Fact]
    public void Disabling_background_releases_only_its_stream_and_shutdown_releases_everything()
    {
        var sources = new Dictionary<string, FakeSource>();
        var level = new SharedLevel();
        var streams = new MicrophoneStreams((device, publish) =>
            sources[device] = new FakeSource(publish), level);
        using var tile = streams.Watch("usb", _ => { }, true);
        var background = streams.Watch("usb", _ => { }, true, background: true);
        background.Dispose();
        Assert.False(sources["usb"].Disposed);
        streams.Dispose();
        Assert.True(sources["usb"].Disposed);
        Assert.Null(level.Value);
    }

    private sealed class FakeSource(Action<MeterReading, double?> publish) : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Send(double? level) => publish(new MeterReading(MeterStatus.Sound), level);
        public void Dispose() => Disposed = true;
    }
}