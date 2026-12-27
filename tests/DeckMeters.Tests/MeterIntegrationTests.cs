using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckMeters.Tests;

public class MeterIntegrationTests
{
    [Fact]
    public async Task Background_microphone_is_optional_and_off_by_default()
    {
        var integration = new MeterIntegration(NullLogger<MeterIntegration>.Instance);
        Assert.False(integration.RequiresConfiguration);
        Assert.False(integration.AllowsMultipleConfigurations);

        var step = (await integration.CreateConfigFlow().StartAsync(null!, default)).NextStep!;
        Assert.Equal("off", step.Fields.Single(field => field.Name == "enabled").DefaultValue);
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
