using System.Runtime.InteropServices;

namespace DeckMeters;

/// <summary>One measuring stream per resolved endpoint, shared by live tiles and the optional background owner.</summary>
internal sealed class MicrophoneStreams : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Stream> _streams = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, Action<MeterReading, double?>, IDisposable> _start;
    private readonly SharedLevel _level;
    private readonly Func<string, string> _resolve;
    private bool _disposed;

    public MicrophoneStreams(Func<string, Action<MeterReading, double?>, IDisposable> start, SharedLevel level,
        Func<string, string>? resolve = null)
        => (_start, _level, _resolve) = (start, level, resolve ?? Resolve);

    public SharedLevel Level => _level;

    private static string Resolve(string device)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return "endpoint:" + WindowsMicrophone.ResolveDeviceId(device);
            }
            catch (Exception exception) when (exception is COMException or InvalidOperationException
                or UnauthorizedAccessException or InvalidCastException)
            {
                // The monitor will retry when the microphone comes back; an unavailable device
                // must not prevent a background setting or tile from starting.
            }
        }
        return "reference:" + device;
    }

    public IDisposable Watch(string device, Action<MeterReading> publish, bool share, bool background = false)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var key = _resolve(device);
            if (!_streams.TryGetValue(key, out var stream))
            {
                stream = new Stream();
                _streams.Add(key, stream);
                try
                {
                    stream.Source = _start(device, (reading, value) => Publish(stream, reading, value));
                }
                catch
                {
                    _streams.Remove(key);
                    throw;
                }
            }

            var listener = new Listener(this, key, stream, publish,
                share ? background ? _level.OpenBackground() : _level.Open() : null);
            stream.Listeners.Add(listener);
            return listener;
        }
    }

    private void Publish(Stream stream, MeterReading reading, double? value)
    {
        lock (_gate)
        {
            foreach (var listener in stream.Listeners)
            {
                listener.Share?.Publish(value);
                listener.Publish(reading);
            }
        }
    }

    private void Close(Listener listener)
    {
        IDisposable? source = null;
        lock (_gate)
        {
            if (!listener.Stream.Listeners.Remove(listener)) return;
            listener.Share?.Dispose();
            if (listener.Stream.Listeners.Count == 0)
            {
                _streams.Remove(listener.Device);
                source = listener.Stream.Source;
            }
        }
        source?.Dispose();
    }

    public void Dispose()
    {
        List<IDisposable> sources;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            sources = [.. _streams.Values.Select(stream => stream.Source)];
            foreach (var stream in _streams.Values)
            {
                foreach (var listener in stream.Listeners) listener.Share?.Dispose();
                stream.Listeners.Clear();
            }
            _streams.Clear();
        }
        foreach (var source in sources) source.Dispose();
    }

    private sealed class Stream
    {
        public IDisposable Source { get; set; } = null!;
        public List<Listener> Listeners { get; } = [];
    }

    private sealed class Listener(
        MicrophoneStreams owner, string device, Stream stream, Action<MeterReading> publish, SharedLevel.Share? share)
        : IDisposable
    {
        public string Device { get; } = device;
        public Stream Stream { get; } = stream;
        public Action<MeterReading> Publish { get; } = publish;
        public SharedLevel.Share? Share { get; } = share;
        public void Dispose() => owner.Close(this);
    }
}
