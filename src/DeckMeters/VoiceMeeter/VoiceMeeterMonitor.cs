using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace DeckMeters.VoiceMeeter;

/// <summary>
/// Reads VoiceMeeter for all its tiles together, 20 times per second. VoiceMeeter allows one sign-in per
/// program and wants its levels read from one thread, so the thread starts with the first tile, rests
/// while no tile is on screen, and signs out when the plugin stops.
/// </summary>
internal sealed class VoiceMeeterMonitor(Func<IVoiceMeeterRemote> connect, ILogger logger) : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    private readonly Lock _gate = new();
    private readonly List<Tile> _tiles = [];
    private readonly ManualResetEventSlim _hasTiles = new();
    private readonly CancellationTokenSource _stop = new();
    private Thread? _thread;
    private volatile int _edition;

    /// <summary>1 is VoiceMeeter, 2 Banana, 3 Potato; 0 when it is not running or not read yet.</summary>
    public int Edition => _edition;

    /// <returns>Dispose it when the tile closes.</returns>
    public IDisposable Watch(int strip, Action<MeterReading> publish)
    {
        var tile = new Tile(this, strip, publish);
        lock (_gate)
        {
            _tiles.Add(tile);
            _hasTiles.Set();
            if (_thread is null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "VoiceMeeter levels" };
                _thread.Start();
            }
        }

        return tile;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _thread?.Join(TimeSpan.FromSeconds(2));
    }

    private void Run()
    {
        IVoiceMeeterRemote? remote = null;
        var lastError = string.Empty;
        var clock = Stopwatch.StartNew();
        try
        {
            while (true)
            {
                _hasTiles.Wait(_stop.Token);
                Tile[] tiles;
                lock (_gate)
                {
                    tiles = [.. _tiles];
                }

                var pause = Interval;
                try
                {
                    remote ??= connect();
                    var edition = remote.Edition();
                    _edition = edition;
                    foreach (var tile in tiles)
                    {
                        tile.Publish(Read(remote, edition, tile, clock.Elapsed));
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    if (exception.Message != lastError)
                    {
                        lastError = exception.Message;
                        logger.LogWarning("VoiceMeeter levels not available: {Reason}", exception.Message);
                    }

                    _edition = 0;
                    foreach (var tile in tiles)
                    {
                        tile.Publish(new MeterReading(MeterStatus.NotRunning));
                    }

                    pause = RetryDelay;
                }

                _stop.Token.WaitHandle.WaitOne(pause);
            }
        }
        catch (OperationCanceledException)
        {
            // The plugin stops.
        }
        finally
        {
            remote?.Dispose();
        }
    }

    private static MeterReading Read(IVoiceMeeterRemote remote, int edition, Tile tile, TimeSpan now)
    {
        if (edition == 0)
        {
            return new MeterReading(MeterStatus.NotRunning);
        }

        return VoiceMeeterLayout.Channels(edition, tile.Strip) is { } channels
            ? tile.Meter.Next(remote.Peak(channels.First, channels.Count), remote.Muted(tile.Strip), now)
            : new MeterReading(MeterStatus.NoStrip);
    }

    private void Remove(Tile tile)
    {
        lock (_gate)
        {
            _tiles.Remove(tile);
            if (_tiles.Count == 0)
            {
                _hasTiles.Reset();
            }
        }
    }

    private sealed class Tile(VoiceMeeterMonitor owner, int strip, Action<MeterReading> publish) : IDisposable
    {
        private volatile bool _closed;

        public int Strip => strip;

        public LevelMeter Meter { get; } = new();

        public void Publish(MeterReading reading)
        {
            if (!_closed)
            {
                publish(reading);
            }
        }

        public void Dispose()
        {
            _closed = true;
            owner.Remove(this);
        }
    }
}
