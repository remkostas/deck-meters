using Xunit;

namespace DeckMeters.Tests;

public class SharedLevelTests
{
    [Fact]
    public void The_tile_on_screen_longest_counts_and_the_next_takes_over()
    {
        var shared = new SharedLevel();
        Assert.Null(shared.Value);

        var first = shared.Open();
        var second = shared.Open();
        first.Publish(-20, false);
        second.Publish(-200, true);
        Assert.Equal(-20, shared.Value);
        Assert.False(shared.NoSignal);

        first.Dispose();
        Assert.Equal(-200, shared.Value);
        Assert.True(shared.NoSignal);

        first.Publish(-5); // a late value of a closed tile
        Assert.Equal(-200, shared.Value);

        second.Dispose();
        Assert.Null(shared.Value);
    }

    [Fact]
    public void No_signal_uses_the_same_priority_and_availability_as_the_selected_level()
    {
        var shared = new SharedLevel();
        using var tile = shared.Open();
        tile.Publish(-12, false);
        Assert.False(shared.NoSignal);

        using var background = shared.Open(background: true);
        background.Publish(-200, true);
        Assert.Equal<double?>(-200, shared.Value);
        Assert.True(shared.NoSignal);

        background.Publish(null, null); // The selected background source disconnected.
        Assert.Null(shared.Value);
        Assert.Null(shared.NoSignal); // Do not fall back to a different tile.
    }

    [Fact]
    public void An_unplugged_microphone_has_no_level()
    {
        var shared = new SharedLevel();
        using var share = shared.Open();
        share.Publish(-20);
        share.Publish(null);
        Assert.Null(shared.Value);
    }
}
