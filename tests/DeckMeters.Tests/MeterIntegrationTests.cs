using System.Text.Json;
using MacroDeck.Sdk;
using MacroDeck.Sdk.ConfigFlow;
using DeckMeters.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckMeters.Tests;

public class MeterIntegrationTests
{
    [Fact]
    public async Task Shutdown_then_initialize_restores_streamlabs_and_voicemeeter()
    {
        var integration = new MeterIntegration(NullLogger<MeterIntegration>.Instance);
        var context = System.Reflection.DispatchProxy.Create<IIntegrationContext, EmptyContext>();
        await integration.InitializeAsync(context);
        var streamlabs = PrivateMonitor<Streamlabs.StreamlabsMonitor>(integration, "_streamlabs");
        var voiceMeeter = PrivateMonitor<VoiceMeeter.VoiceMeeterMonitor>(integration, "_voiceMeeter");

        await integration.ShutdownAsync();
        await integration.InitializeAsync(context);
        var restartedStreamlabs = PrivateMonitor<Streamlabs.StreamlabsMonitor>(integration, "_streamlabs");
        var restartedVoiceMeeter = PrivateMonitor<VoiceMeeter.VoiceMeeterMonitor>(integration, "_voiceMeeter");
        Assert.NotSame(streamlabs, restartedStreamlabs);
        Assert.NotSame(voiceMeeter, restartedVoiceMeeter);
        using var tile = restartedVoiceMeeter.Watch(1, _ => { });
        restartedStreamlabs.Latest();
        var stop = (CancellationTokenSource)typeof(Streamlabs.StreamlabsMonitor)
            .GetField("_stop", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(restartedStreamlabs)!;
        Assert.False(stop.IsCancellationRequested);
        await integration.ShutdownAsync();
    }

    private static T PrivateMonitor<T>(MeterIntegration integration, string name) where T : class
        => (T)typeof(MeterIntegration).GetField(name,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(integration)!;

    public class EmptyContext : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
            => method?.Name == "get_Config"
                ? System.Reflection.DispatchProxy.Create<IIntegrationConfig, EmptyConfig>()
                : throw new NotSupportedException(method?.Name);
    }

    public class EmptyConfig : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
            => method?.Name == "GetEntriesAsync"
                ? Task.FromResult<IReadOnlyList<ConfigEntrySnapshot>>([])
                : throw new NotSupportedException(method?.Name);
    }

    [Fact]
    public void Every_tile_has_a_schema_that_describes_its_default_data()
    {
        var types = new MeterIntegration(NullLogger<MeterIntegration>.Instance).GetWidgetTypes();

        Assert.NotEmpty(types);
        foreach (var type in types)
        {
            Assert.NotNull(type.DataSchema);
            Assert.NotNull(type.DefaultData);
            using var schema = JsonDocument.Parse(type.DataSchema);
            using var data = JsonDocument.Parse(type.DefaultData);
            var properties = schema.RootElement.GetProperty("properties");
            foreach (var field in data.RootElement.EnumerateObject())
            {
                Assert.True(properties.TryGetProperty(field.Name, out _), field.Name);
            }
        }
    }

    [Fact]
    public void Integration_is_enabled_without_an_entry_and_only_offers_one_optional_settings_entry()
    {
        var integration = new MeterIntegration(NullLogger<MeterIntegration>.Instance);
        Assert.False(integration.RequiresConfiguration);
        Assert.False(integration.AllowsMultipleConfigurations);
        Assert.NotNull(integration.CreateConfigFlow());
    }

    [Fact]
    public async Task Settings_flow_exposes_fields_and_completes_with_an_entry()
    {
        var flow = new BackgroundMicrophoneFlow();
        var step = await flow.StartAsync(null!, default);
        var fields = JsonSerializer.Serialize(step);
        Assert.Contains("enabled", fields);
        Assert.Contains("device", fields);

        var saved = await flow.SubmitAsync("background-microphone",
            new Dictionary<string, object?> { ["enabled"] = true, ["device"] = "usb" }, null!, default);
        Assert.True(saved.StoresEntry);
    }
}
