using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace DeckMeters;

internal interface IMicrophoneCapture : IDisposable
{
    string Name { get; }
    (float Peak, bool Muted) Read();
}

/// <summary>Reads one endpoint on its own thread and retries after a disconnect or capture failure.</summary>
internal sealed class MicrophoneMonitor : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    private readonly Func<IMicrophoneCapture> _open;
    private readonly Action<MeterReading> _publish;
    private readonly Action<double?> _publishLevel;
    private readonly Action<bool?> _publishNoSignal;
    private readonly ILogger _logger;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _retryDelay;
    private readonly TimeSpan _noSignalAfter;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;
    private int _disposed;

    [SupportedOSPlatform("windows")]
    public MicrophoneMonitor(string device, bool useEndpointId, Action<MeterReading> publish, Action<double?> publishLevel, Action<bool?> publishNoSignal, ILogger logger, TimeSpan noSignalAfter)
        : this(() => new WindowsMicrophone(device, useEndpointId), publish, publishLevel, publishNoSignal, logger, Interval, RetryDelay, noSignalAfter)
    {
    }

    internal MicrophoneMonitor(
        Func<IMicrophoneCapture> open,
        Action<MeterReading> publish,
        Action<double?> publishLevel,
        Action<bool?> publishNoSignal,
        ILogger logger,
        TimeSpan interval,
        TimeSpan retryDelay,
        TimeSpan? noSignalAfter = null)
    {
        (_open, _publish, _publishLevel, _publishNoSignal, _logger, _interval, _retryDelay)
            = (open, publish, publishLevel, publishNoSignal, logger, interval, retryDelay);
        _noSignalAfter = noSignalAfter ?? NoSignalDetector.DefaultSilence;
        _thread = new Thread(Run) { IsBackground = true, Name = "Microphone level" };
        _thread.Start();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Set();
        if (_thread.Join(TimeSpan.FromSeconds(2))) _stop.Dispose();
    }

    private void Run()
    {
        var lastError = string.Empty;
        while (!_stop.IsSet)
        {
            try
            {
                using var microphone = _open();
                _logger.LogInformation("Reading the level of {Microphone}", microphone.Name);
                lastError = string.Empty;
                var meter = new LevelMeter();
                var recent = new RecentLevel();
                var noSignal = new NoSignalDetector(_noSignalAfter);
                var clock = Stopwatch.StartNew();
                while (!_stop.Wait(_interval))
                {
                    var (peak, muted) = microphone.Read();
                    _publish(meter.Next(peak, muted, clock.Elapsed));
                    _publishLevel(recent.Next(peak, clock.Elapsed));
                    _publishNoSignal(noSignal.Next(peak, clock.Elapsed));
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
                _publishLevel(null);
                _publishNoSignal(null);
                _stop.Wait(_retryDelay);
            }
        }
    }
}
