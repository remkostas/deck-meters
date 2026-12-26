using System.Text.Json;
using DeckMeters.Settings;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using Xunit;

namespace DeckMeters.Tests;

public class SettingsTests
{
    private const string Usb = "Microphone (3- USB Audio)";
    private const string Headset = "Headset (Contoso(R) Wireless)";

    [Fact]
    public void A_microphone_is_stored_without_the_number_of_its_port()
    {
        Assert.Equal(["", "USB Audio", "Contoso(R) Wireless"], Values(MicrophoneChoices.For([Usb, Headset], "")));
        Assert.Equal("USB Audio", MicrophoneChoices.KeyOf("Microphone (USB Audio)", ["Microphone (USB Audio)"]));
        Assert.Equal("Virtual Cable", MicrophoneChoices.KeyOf("Virtual Cable", ["Virtual Cable"]));
    }

    [Fact]
    public void Microphones_that_look_alike_keep_their_full_name()
    {
        string[] connected = ["Microphone (USB Audio)", "Microphone (2- USB Audio)"];
        Assert.Equal(["", .. connected], Values(MicrophoneChoices.For(connected, "")));
    }

    [Fact]
    public void A_name_typed_earlier_stays_chosen()
        => Assert.Equal(["", "usb", "Contoso(R) Wireless"], Values(MicrophoneChoices.For([Usb, Headset], "usb")));

    [Fact]
    public void An_unplugged_microphone_stays_chosen()
    {
        var option = MicrophoneChoices.For([Headset], "USB Audio")[^1];
        Assert.Equal("USB Audio", option.Value);
        Assert.Contains("not connected", JsonSerializer.Serialize(option.Label));
    }

    [Theory]
    [InlineData(0, 1, 8)]
    [InlineData(1, 1, 3)]
    [InlineData(2, 4, 5)]
    [InlineData(3, 8, 8)]
    [InlineData(1, 5, 4)] // strip 5 is not in this edition, but was chosen
    public void Every_strip_can_be_chosen(int edition, int chosen, int count)
    {
        var values = Values(StripChoices.For(edition, chosen));
        Assert.Equal(count, values.Length);
        Assert.Contains(chosen.ToString(), values);
    }

    [Theory]
    [InlineData("""{"strip":4}""", 4)]
    [InlineData("""{"strip":"4"}""", 4)]
    [InlineData("""{"strip":"x"}""", 1)]
    [InlineData("{}", 1)]
    public void A_strip_may_be_a_number_or_text(string data, int expected)
        => Assert.Equal(expected, TileData.Number(Json(data), "strip", 1));

    [Fact]
    public void The_microphone_settings_show_what_is_stored()
    {
        var fields = Fields(TileSettingsView.Microphone(
            Json("""{"device":"usb","name":"Desk mic","orientation":"horizontal"}"""), [Usb]));

        Assert.Equal("usb", fields["device"].GetString());
        Assert.True(fields["share"].GetBoolean()); // on for tiles from before this setting
        Assert.Equal("Desk mic", fields["name"].GetString());
        Assert.Equal("horizontal", fields["orientation"].GetString());
    }

    [Fact]
    public void The_strips_follow_VoiceMeeter_while_the_settings_are_open()
    {
        var edition = new UiState<int>(0);
        using var view = View(TileSettingsView.VoiceMeeter(Json("""{"strip":5}"""), edition));
        Assert.DoesNotContain("AUX", Node(view, "strip").Properties["options"].GetRawText());

        edition.Value = 2;
        Assert.Contains("AUX", Node(view, "strip").Properties["options"].GetRawText());
        Assert.Equal("5", Node(view, "strip").Properties["value"].GetString());
    }

    private static string[] Values(IEnumerable<MacroDeck.Ui.Config.Options.UiOption> options)
        => [.. options.Select(option => option.Value)];

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static UiView View(UiElement root)
        => new(new UiSurface { Kind = UiSurfaceKinds.Config, SessionMode = UiSessionModes.Exclusive }, root);

    private static Dictionary<string, JsonElement> Fields(UiElement root)
    {
        using var view = View(root);
        return All(view.Tree.Root).Where(node => node.Properties.ContainsKey("value"))
            .ToDictionary(node => node.Id, node => node.Properties["value"]);
    }

    private static UiNode Node(UiView view, string id) => All(view.Tree.Root).Single(node => node.Id == id);

    private static IEnumerable<UiNode> All(UiNode node) => node.Children.SelectMany(All).Prepend(node);
}
