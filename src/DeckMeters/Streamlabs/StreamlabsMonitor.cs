using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace DeckMeters.Streamlabs;

/// <summary>
/// Asks Streamlabs Desktop for the health of the stream over its local interface: one line of JSON-RPC each
/// way on a port that only listens on this PC and needs no token. Only ever sends that one question.
/// </summary>
internal sealed class StreamlabsMonitor(ILogger logger, int port = StreamlabsMonitor.StreamlabsPort) : IDisposable
{
    internal const int StreamlabsPort = 28194;

    private const string Question =
        """{"jsonrpc":"2.0","id":1,"method":"getModel","params":{"resource":"PerformanceService","args":[]}}""" + "\n";

    private static readonly byte[] QuestionBytes = Encoding.UTF8.GetBytes(Question);
    private static readonly TimeSpan Fresh = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private volatile StreamHealth? _latest;
    private TimeSpan _next = TimeSpan.Zero;
    private Task _refresh = Task.CompletedTask;
    private TcpClient? _client;
    private StreamReader? _reader;
    private string _lastError = string.Empty;

    /// <summary>
    /// The last known values, or null while Streamlabs does not answer. Never waits: old values are renewed
    /// in the background, so a closed Streamlabs does not hold up the other variables.
    /// </summary>
    public StreamHealth? Latest()
    {
        lock (_gate)
        {
            if (!_stop.IsCancellationRequested && _refresh.IsCompleted && _clock.Elapsed >= _next)
            {
                _refresh = Task.Run(RefreshAsync);
            }
        }

        return _latest;
    }

    public void Dispose()
    {
        _stop.Cancel();
        Task refresh;
        lock (_gate)
        {
            refresh = _refresh;
        }

        refresh.Wait(TimeSpan.FromSeconds(2));
        Disconnect();
    }

    private async Task RefreshAsync()
    {
        var pause = Fresh;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(Timeout);
            _latest = Parse(await AskAsync(timeout.Token));
            if (_lastError.Length > 0)
            {
                logger.LogInformation("Streamlabs answers again");
                _lastError = string.Empty;
            }
        }
        catch (Exception exception)
        {
            Disconnect();
            _latest = null;
            pause = RetryDelay;
            if (!_stop.IsCancellationRequested && exception.Message != _lastError)
            {
                _lastError = exception.Message;
                logger.LogWarning("Bitrate and dropped frames not available: {Reason}", exception.Message);
            }
        }

        lock (_gate)
        {
            _next = _clock.Elapsed + pause;
        }
    }

    private async Task<string> AskAsync(CancellationToken cancellationToken)
    {
        if (_client is null || _reader is null)
        {
            _client = new TcpClient(AddressFamily.InterNetwork);
            await _client.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
            _reader = new StreamReader(_client.GetStream(), Encoding.UTF8);
        }

        await _client.GetStream().WriteAsync(QuestionBytes, cancellationToken);
        return await _reader.ReadLineAsync(cancellationToken)
            ?? throw new IOException("Streamlabs closed the connection.");
    }

    private void Disconnect()
    {
        _reader?.Dispose();
        _client?.Dispose();
        (_reader, _client) = (null, null);
    }

    internal static StreamHealth Parse(string line)
    {
        using var answer = JsonDocument.Parse(line);
        if (answer.RootElement.ValueKind != JsonValueKind.Object
            || !answer.RootElement.TryGetProperty("result", out var result)
            || result.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Streamlabs refused the question.");
        }

        return new StreamHealth(
            Number(result, "bandwidth"),
            Number(result, "numberDroppedFrames"),
            Number(result, "percentageDroppedFrames"));
    }

    // Before the first stream Streamlabs can leave a value empty.
    private static double Number(JsonElement result, string name)
        => result.TryGetProperty(name, out var value) switch
        {
            false => throw new InvalidDataException($"Streamlabs does not report {name}."),
            true when value.ValueKind == JsonValueKind.Number => value.GetDouble(),
            _ => 0,
        };
}
