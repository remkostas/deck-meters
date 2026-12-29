using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using DeckMeters.Settings;
using DeckMeters.Streamlabs;
using DeckMeters.VoiceMeeter;
using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.ConfigFlow;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.Ui;
using MacroDeck.Sdk.Variables;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using Microsoft.Extensions.Logging;

namespace DeckMeters;

/// <summary>
/// Offers two tiles, a microphone level and a VoiceMeeter level, with their settings. Also offers variables: the
/// exact microphone level, and the bitrate and dropped frames of Streamlabs Desktop.
/// </summary>
public sealed class MeterIntegration(ILogger<MeterIntegration> logger)
    : IPluginIntegration, IWidgetTypeProvider, IUiProvider, IVariableProvider, IUiConfigFlowProvider
{
    // Without a schema, Macro Deck's AI client tools refuse the tile as an unknown type. Other keys stay
    // allowed: Macro Deck stores its own next to these.
    private const string MicrophoneSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "properties": {
            "device": {
              "type": "string",
              "description": "Part of the microphone's name in Windows. Empty uses the Windows default microphone."
            },
            "share": {
              "type": "boolean",
              "description": "Whether this tile fills the variable deck_meters_microphone_db. On when absent."
            },
            "name": { "type": "string", "description": "Text on the tile." },
            "orientation": { "type": "string", "enum": ["vertical", "horizontal"] }
          }
        }
        """;

    private static readonly WidgetTypeDescriptor Microphone = new(
        "microphone",
        LocalizedText.FromLiteral("Microphone level"),
        LocalizedText.FromLiteral("A moving bar that shows whether your microphone picks up sound."),
        DefaultData: """{"device":"","share":true,"name":"Mic","orientation":"vertical"}""",
        DataSchema: MicrophoneSchema,
        HasConfiguration: true);

    private const string VoiceMeeterSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "properties": {
            "strip": {
              "type": ["integer", "string"],
              "minimum": 1,
              "maximum": 8,
              "pattern": "^[1-8]$",
              "description": "The input strip in VoiceMeeter, counted from the left. In Banana the virtual inputs are 4 and 5."
            },
            "name": { "type": "string", "description": "Text on the tile." },
            "orientation": { "type": "string", "enum": ["vertical", "horizontal"] }
          }
        }
        """;

    private static readonly WidgetTypeDescriptor VoiceMeeterStrip = new(
        "voicemeeter",
        LocalizedText.FromLiteral("VoiceMeeter level"),
        LocalizedText.FromLiteral("A moving bar for one VoiceMeeter input strip, after its fader and mute."),
        DefaultData: """{"strip":1,"name":"Strip 1","orientation":"vertical"}""",
        DataSchema: VoiceMeeterSchema,
        HasConfiguration: true);

    private static readonly VariableDefinition MicrophoneLevel = VariableDefinition.Eager(
        "deck_meters_microphone_db", VariableType.Numeric, 1, TimeSpan.FromSeconds(1)) with
    {
        DisplayName = LocalizedText.FromLiteral("Microphone level"),
        Description = LocalizedText.FromLiteral(
            "Loudest level of the last two seconds, -200 without any signal. Available while background measurement is on or a sharing microphone tile is on screen."),
        Unit = "dB",
    };

    private static readonly VariableDefinition MicrophoneNoSignal = VariableDefinition.Eager(
        "deck_meters_microphone_no_signal", VariableType.Boolean, 0, TimeSpan.FromMilliseconds(50)) with
    {
        DisplayName = LocalizedText.FromLiteral("Microphone has no signal"),
        Description = LocalizedText.FromLiteral(
            "On after some seconds of zero signal from the microphone selected for deck_meters_microphone_db: two, or as chosen in the plugin's settings. Unavailable when no microphone is being measured or it is disconnected."),
    };

    private static readonly VariableDefinition Bitrate = Health(
        "deck_meters_streamlabs_bitrate_kbps", 0, "Streamlabs bitrate",
        "Bitrate of the stream in Streamlabs Desktop, 0 while not streaming.", "kbps");

    private static readonly VariableDefinition DroppedFrames = Health(
        "deck_meters_streamlabs_dropped_frames", 0, "Streamlabs dropped frames",
        "Frames of this stream that never reached the platform.", null);

    private static readonly VariableDefinition DroppedPercent = Health(
        "deck_meters_streamlabs_dropped_percent", 1, "Streamlabs dropped frames in percent",
        "Share of all frames of this stream that never reached the platform.", "%");

    private StreamlabsMonitor _streamlabs = new(logger);

    private VoiceMeeterMonitor _voiceMeeter = new(
        () => OperatingSystem.IsWindows()
            ? new WindowsVoiceMeeterRemote()
            : throw new PlatformNotSupportedException("VoiceMeeter only exists for Windows."),
        logger);

    private bool _monitorsDisposed;
    private readonly SharedLevel _microphoneLevel = new();
    private MicrophoneMonitorPool? _microphonePool;
    private IDisposable? _backgroundSubscription;
    private bool _backgroundEnabled;
    private string _backgroundDevice = string.Empty;
    private TimeSpan _noSignalAfter = NoSignalDetector.DefaultSilence;
    private string _microphoneId = string.Empty;
    private string _voiceMeeterId = string.Empty;

    public string ProviderName => "Deck Meters";

    public IReadOnlyList<IActionDefinition> Actions { get; } = [];

    public IReadOnlyList<VariableDefinition> Variables { get; } =
        [MicrophoneLevel, MicrophoneNoSignal, Bitrate, DroppedFrames, DroppedPercent];

    public IReadOnlyList<UiSurfaceDeclaration> Surfaces { get; } =
    [
        new() { Kind = UiSurfaceKinds.Widget, SessionMode = UiSessionModes.Shared },
        new() { Kind = UiSurfaceKinds.Preview, SessionMode = UiSessionModes.Shared },
        new() { Kind = UiSurfaceKinds.Config, SessionMode = UiSessionModes.Exclusive },
    ];

    public bool RequiresConfiguration => false;

    public bool AllowsMultipleConfigurations => false;

    public bool ServesConfigUiTree => false;

    public IConfigFlow CreateConfigFlow()
        => new BackgroundMicrophoneSettingsFlow(_backgroundEnabled, _backgroundDevice, _noSignalAfter, ConnectedMicrophones);

    public async Task InitializeAsync(IIntegrationContext context)
    {
        if (_monitorsDisposed)
        {
            _voiceMeeter = new VoiceMeeterMonitor(
                () => OperatingSystem.IsWindows()
                    ? new WindowsVoiceMeeterRemote()
                    : throw new PlatformNotSupportedException("VoiceMeeter only exists for Windows."), logger);
            _streamlabs = new StreamlabsMonitor(logger);
            _monitorsDisposed = false;
        }
        ResetMicrophoneResources();
        _backgroundEnabled = false;
        _backgroundDevice = string.Empty;
        _noSignalAfter = NoSignalDetector.DefaultSilence;
        var entries = await context.Config.GetEntriesAsync();
        if (entries.FirstOrDefault() is { } entry)
        {
            _backgroundEnabled = string.Equals(
                await context.Config.GetStringAsync(entry.Id, "enabled"), "on", StringComparison.OrdinalIgnoreCase);
            _backgroundDevice = await context.Config.GetStringAsync(entry.Id, "device") ?? string.Empty;
            _noSignalAfter = BackgroundMicrophoneSettingsFlow.NoSignalAfter(
                await context.Config.GetStringAsync(entry.Id, BackgroundMicrophoneSettingsFlow.NoSignalAfterKey));
        }

        if (!OperatingSystem.IsWindows()) return;
        StartMicrophoneMonitoring();
    }

    [SupportedOSPlatform("windows")]
    private void StartMicrophoneMonitoring()
    {
        _microphonePool = new MicrophoneMonitorPool(
            WindowsMicrophone.ResolveDeviceId,
            (selector, identity, publish, publishLevel, publishNoSignal) =>
                new MicrophoneMonitor(selector, !identity.StartsWith("selector:", StringComparison.OrdinalIgnoreCase),
                    publish, publishLevel, publishNoSignal, logger, _noSignalAfter));
        if (_backgroundEnabled)
        {
            _backgroundSubscription = _microphonePool.Watch(
                _backgroundDevice, _ => { }, _microphoneLevel, background: true);
        }
    }

    public Task ShutdownAsync()
    {
        ResetMicrophoneResources();
        if (!_monitorsDisposed)
        {
            _voiceMeeter.Dispose();
            _streamlabs.Dispose();
            _monitorsDisposed = true;
        }
        return Task.CompletedTask;
    }

    private void ResetMicrophoneResources()
    {
        _backgroundSubscription?.Dispose();
        _backgroundSubscription = null;
        _microphonePool?.Dispose();
        _microphonePool = null;
        _microphoneLevel.Reset();
    }

    public async Task InitializeAsync(IWidgetTypeProviderContext context, CancellationToken cancellationToken = default)
    {
        _microphoneId = (await context.RegisterWidgetTypeAsync(Microphone, cancellationToken)).WidgetTypeId;
        _voiceMeeterId = (await context.RegisterWidgetTypeAsync(VoiceMeeterStrip, cancellationToken)).WidgetTypeId;
    }

    public ValueTask<VariableReading> ReadAsync(string localId, CancellationToken cancellationToken = default)
    {
        object? value = localId == MicrophoneLevel.ResolvedId ? _microphoneLevel.Value
            : localId == MicrophoneNoSignal.ResolvedId ? _microphoneLevel.NoSignal
            : localId == Bitrate.ResolvedId ? _streamlabs.Latest()?.Bitrate
            : localId == DroppedFrames.ResolvedId ? _streamlabs.Latest()?.DroppedFrames
            : localId == DroppedPercent.ResolvedId ? _streamlabs.Latest()?.DroppedPercent
            : null;
        return ValueTask.FromResult(value is null ? VariableReading.Unavailable : VariableReading.Of(value));
    }

    public IReadOnlyList<WidgetTypeDescriptor> GetWidgetTypes() => [Microphone, VoiceMeeterStrip];

    public Task<IUiSession?> CreateSessionAsync(UiSessionRequest request, CancellationToken cancellationToken)
    {
        var surface = request.Surface;
        if (surface.Kind == UiSurfaceKinds.Config)
        {
            return Task.FromResult(CreateSettings(surface));
        }

        var isMicrophone = IsFor(surface, _microphoneId);
        if (!isMicrophone && !IsFor(surface, _voiceMeeterId))
        {
            return Task.FromResult<IUiSession?>(null);
        }

        // Only a tile on the deck measures; the editor, the picker and drag ghosts get a drawing.
        var live = surface.Kind == UiSurfaceKinds.Widget
            && !(surface.Attributes.TryGetValue(UiWidgetSurfaceAttributes.Ghost, out var ghost)
                && ghost.ValueKind == JsonValueKind.True);
        var state = new UiState<MeterReading>(live
            ? new MeterReading(MeterStatus.Starting)
            : new MeterReading(MeterStatus.Sound, 0.72, 0.85, -9));

        var data = UiWidgetSurface.Data(surface);
        var view = new UiView(surface, MeterView.Build(
            TileData.Text(data, "name") is { Length: > 0 } name ? name : isMicrophone ? "Mic" : "VoiceMeeter",
            TileData.IsHorizontal(data),
            state,
            UiWidgetSafeArea.For(surface)));

        IDisposable? source = null;
        if (live && !isMicrophone)
        {
            source = _voiceMeeter.Watch(TileData.Number(data, "strip", 1), reading => state.Value = reading);
        }
        else if (live && OperatingSystem.IsWindows())
        {
            source = _microphonePool?.Watch(TileData.Text(data, "device"), reading => state.Value = reading,
                TileData.Flag(data, "share", true) ? _microphoneLevel : null);
        }

        return Task.FromResult<IUiSession?>(new MeterSession(view, source));
    }

    private IUiSession? CreateSettings(UiSurface surface)
    {
        var data = UiWidgetSurface.Data(surface);
        if (_microphoneId.Length > 0 && UiWidgetSurface.IsConfigurationFor(surface, _microphoneId))
        {
            return new MeterSession(new UiView(surface, TileSettingsView.Microphone(data, ConnectedMicrophones())), null);
        }

        if (_voiceMeeterId.Length > 0 && UiWidgetSurface.IsConfigurationFor(surface, _voiceMeeterId))
        {
            // Watching a strip is how the monitor learns which VoiceMeeter runs, also when no tile is on screen.
            var edition = new UiState<int>(_voiceMeeter.Edition);
            var view = new UiView(surface, TileSettingsView.VoiceMeeter(data, edition));
            return new MeterSession(view, _voiceMeeter.Watch(1, _ => edition.Value = _voiceMeeter.Edition));
        }

        return null;
    }

    private IReadOnlyList<string> ConnectedMicrophones()
    {
        try
        {
            return OperatingSystem.IsWindows() ? WindowsMicrophone.Names() : [];
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or InvalidCastException)
        {
            logger.LogWarning("Microphones not listed: {Reason}", exception.Message);
            return [];
        }
    }

    private static VariableDefinition Health(string name, int decimals, string title, string description, string? unit)
        => VariableDefinition.Eager(name, VariableType.Numeric, decimals, TimeSpan.FromSeconds(2)) with
        {
            DisplayName = LocalizedText.FromLiteral(title),
            Description = LocalizedText.FromLiteral(description),
            Unit = unit,
        };

    private static bool IsFor(UiSurface surface, string typeId)
        => typeId.Length > 0 && UiWidgetSurface.IsFor(surface, typeId);
}
