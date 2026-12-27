using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using MacroDeck.Sdk.Variables;
using Xunit;

namespace DeckMeters.Tests;

public class MeterIntegrationTests
{
    [Fact]
    public async Task Background_microphone_is_optional_and_off_by_default()
    {
        var integration = new MeterIntegration(NullLogger<MeterIntegration>.Instance);
        var variable = integration.Variables.Single(item => item.Name == "deck_meters_microphone_no_signal");
        Assert.Equal(MacroDeck.Sdk.Variables.VariableType.Boolean, variable.Type);
        var reading = await integration.ReadAsync(variable.ResolvedId!);
        Assert.Equal(VariableReading.Unavailable, reading);

        Assert.False(integration.RequiresConfiguration);
        Assert.False(integration.AllowsMultipleConfigurations);

        var step = (await integration.CreateConfigFlow().StartAsync(null!, default)).NextStep!;
        Assert.Equal("off", step.Fields.Single(field => field.Name == "enabled").DefaultValue);
    }

    [Fact]
    public async Task Same_instance_restart_recreates_voice_meeter_and_streamlabs_monitors()
    {
        var integration = new MeterIntegration(NullLogger<MeterIntegration>.Instance);
        var voice = typeof(MeterIntegration).GetField("_voiceMeeter", System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.NonPublic)!;
        var stream = typeof(MeterIntegration).GetField("_streamlabs", System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.NonPublic)!;
        var originalVoice = voice.GetValue(integration);
        var originalStream = stream.GetValue(integration);
        await integration.ShutdownAsync();
        var context = System.Reflection.DispatchProxy.Create<MacroDeck.Sdk.IIntegrationContext, EmptyContext>();
        await integration.InitializeAsync(context);
        Assert.NotSame(originalVoice, voice.GetValue(integration));
        Assert.NotSame(originalStream, stream.GetValue(integration));
        Assert.False(Stopped(voice.GetValue(integration)!));
        Assert.False(Stopped(stream.GetValue(integration)!));
        await integration.ShutdownAsync();

        static bool Stopped(object monitor)
            => ((CancellationTokenSource)monitor.GetType().GetField("_stop",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(monitor)!).IsCancellationRequested;
    }

    public class EmptyContext : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
            => System.Reflection.DispatchProxy.Create<MacroDeck.Sdk.ConfigFlow.IIntegrationConfig, EmptyConfig>();
    }

    public class EmptyConfig : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
            => Task.FromResult<IReadOnlyList<MacroDeck.Sdk.ConfigFlow.ConfigEntrySnapshot>>([]);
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
}
