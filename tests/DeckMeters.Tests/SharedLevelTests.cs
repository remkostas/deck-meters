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
        first.Publish(-20);
        second.Publish(-200);
        Assert.Equal(-20, shared.Value);

        first.Dispose();
        Assert.Equal(-200, shared.Value);

        first.Publish(-5); // a late value of a closed tile
        Assert.Equal(-200, shared.Value);

        second.Dispose();
        Assert.Null(shared.Value);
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

    [Fact]
    public void Background_is_the_source_even_when_other_tiles_are_open()
    {
        var shared = new SharedLevel();
        using var tile = shared.Open();
        tile.Publish(-10);
        using (var background = shared.OpenBackground())
        {
            background.Publish(-40);
            Assert.Equal(-40, shared.Value);
            background.Publish(null);
            Assert.Null(shared.Value);
        }
        Assert.Equal(-10, shared.Value);
    }
}
