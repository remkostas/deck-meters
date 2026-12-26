using System.Net;
using System.Net.Sockets;
using DeckMeters.Streamlabs;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckMeters.Tests;

public class StreamlabsTests
{
    private const string Answer =
        """{"jsonrpc":"2.0","id":1,"result":{"CPU":3.1,"bandwidth":6012.5,"frameRate":60,"numberDroppedFrames":12,"percentageDroppedFrames":0.4}}""";

    [Fact]
    public void Reads_bitrate_and_dropped_frames()
        => Assert.Equal(new StreamHealth(6012.5, 12, 0.4), StreamlabsMonitor.Parse(Answer));

    [Fact]
    public void An_empty_value_counts_as_zero()
        => Assert.Equal(new StreamHealth(0, 0, 0), StreamlabsMonitor.Parse(
            """{"result":{"bandwidth":null,"numberDroppedFrames":null,"percentageDroppedFrames":0}}"""));

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":null,"error":{"code":-32603,"message":"API server is busy. Try again later"}}""")]
    [InlineData("""{"result":{"CPU":3}}""")]
    [InlineData("[]")]
    public void Anything_else_is_not_a_value(string line)
        => Assert.Throws<InvalidDataException>(() => StreamlabsMonitor.Parse(line));

    [Fact]
    public async Task Asks_over_one_connection_and_forgets_the_values_when_Streamlabs_closes()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var monitor = new StreamlabsMonitor(NullLogger.Instance, ((IPEndPoint)listener.LocalEndpoint).Port);

        Assert.Null(monitor.Latest());
        using (var client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            using var reader = new StreamReader(client.GetStream());
            await using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\n" };
            Assert.Contains("PerformanceService", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            await writer.WriteLineAsync(Answer);
            await Eventually(() => monitor.Latest() is { Bitrate: 6012.5 });

            // The next question comes over the same connection.
            var second = reader.ReadLineAsync();
            await Eventually(() => { monitor.Latest(); return second.IsCompleted; });
            Assert.Contains("getModel", await second);
        }

        listener.Stop();
        await Eventually(() => monitor.Latest() is null);
    }

    private static async Task Eventually(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("Did not happen within ten seconds.");
    }
}
