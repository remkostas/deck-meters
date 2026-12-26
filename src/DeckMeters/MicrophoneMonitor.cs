using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace DeckMeters;

/// <summary>Reads the level of one microphone 20 times per second on its own thread, and reconnects by itself.</summary>
[SupportedOSPlatform("windows")]
internal sealed class MicrophoneMonitor : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    private readonly string _device;
    private readonly Action<MeterReading> _publish;
    private readonly SharedLevel.Share? _share;
    private readonly ILogger _logger;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;

    /// <param name="shared">Gets the exact level in dB, unless the tile does not share it.</param>
    public MicrophoneMonitor(string device, Action<MeterReading> publish, SharedLevel? shared, ILogger logger)
    {
        (_device, _publish, _share, _logger) = (device, publish, shared?.Open(), logger);
        _thread = new Thread(Run) { IsBackground = true, Name = "Microphone level" };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread.Join(TimeSpan.FromSeconds(2)))
        {
            _stop.Dispose();
        }

        _share?.Dispose();
    }

    private void Run()
    {
        var lastError = string.Empty;
        while (!_stop.IsSet)
        {
            try
            {
                using var microphone = new WindowsMicrophone(_device);
                _logger.LogInformation("Reading the level of {Microphone}", microphone.Name);
                lastError = string.Empty;
                var meter = new LevelMeter();
                var recent = new RecentLevel();
                var clock = Stopwatch.StartNew();
                while (!_stop.Wait(Interval))
                {
                    var (peak, muted) = microphone.Read();
                    _publish(meter.Next(peak, muted, clock.Elapsed));
                    _share?.Publish(recent.Next(peak, clock.Elapsed));
                }
            }
            catch (Exception exception) when (exception is COMException or InvalidOperationException
                or UnauthorizedAccessException or InvalidCastException or ArgumentException)
            {
                if (exception.Message != lastError)
                {
                    lastError = exception.Message;
                    _logger.LogWarning("Microphone level not available: {Reason}", exception.Message);
                }

                _publish(new MeterReading(MeterStatus.NoDevice));
                _share?.Publish(null);
                _stop.Wait(RetryDelay);
            }
        }
    }
}
