using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace DeckMeters;

/// <summary>Reads the level of one microphone 20 times per second on its own thread, and reconnects by itself.</summary>
internal sealed class MicrophoneMonitor : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    private readonly string _device;
    private readonly Action<MeterReading, double?> _publish;
    private readonly Func<string, IMicrophoneDevice> _open;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _retryDelay;
    private readonly ILogger _logger;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;

    public MicrophoneMonitor(string device, Action<MeterReading, double?> publish, ILogger logger,
        Func<string, IMicrophoneDevice>? open = null, TimeSpan? interval = null, TimeSpan? retryDelay = null)
    {
        (_device, _publish, _logger) = (device, publish, logger);
        _open = open ?? (name => OperatingSystem.IsWindows()
            ? new WindowsMicrophone(name)
            : throw new PlatformNotSupportedException("Microphone capture requires Windows."));
        _interval = interval ?? Interval;
        _retryDelay = retryDelay ?? RetryDelay;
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

    }

    private void Run()
    {
        var lastError = string.Empty;
        while (!_stop.IsSet)
        {
            try
            {
                using var microphone = _open(_device);
                _logger.LogInformation("Reading the level of {Microphone}", microphone.Name);
                lastError = string.Empty;
                var meter = new LevelMeter();
                var recent = new RecentLevel();
                var clock = Stopwatch.StartNew();
                while (!_stop.Wait(_interval))
                {
                    var (peak, muted) = microphone.Read();
                    _publish(meter.Next(peak, muted, clock.Elapsed), recent.Next(peak, clock.Elapsed));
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

                _publish(new MeterReading(MeterStatus.NoDevice), null);
                _stop.Wait(_retryDelay);
            }
        }
    }
}
