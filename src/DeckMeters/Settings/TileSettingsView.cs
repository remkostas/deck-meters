using System.Globalization;
using System.Text.Json;
using MacroDeck.Localization;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Config.Options;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Runtime;

namespace DeckMeters.Settings;

/// <summary>The settings of a tile in Macro Deck's editor. The key of a field is the name it is stored under.</summary>
internal static class TileSettingsView
{
    public static UiElement Microphone(JsonElement data, IReadOnlyList<string> connected)
    {
        var device = TileData.Text(data, "device");
        return Page(data, "Mic",
            new UiChoiceInput
            {
                Key = "device",
                Label = "Microphone",
                Binding = Bind.To(new UiState<string>(device)),
                Options = UiValue.Of(MicrophoneChoices.For(connected, device)),
            },
            new UiBooleanInput
            {
                Key = "share",
                Label = "Share this level",
                Description = "Fills the variable deck_meters_microphone_db, for use in buttons and automations. "
                    + "If several tiles do, the one on screen longest counts.",
                Binding = Bind.To(new UiState<bool>(TileData.Flag(data, "share", true))),
            });
    }

    /// <param name="edition">Changes while the settings are open when VoiceMeeter starts or answers.</param>
    public static UiElement VoiceMeeter(JsonElement data, UiState<int> edition)
    {
        var strip = TileData.Number(data, "strip", 1);
        return Page(data, "VoiceMeeter",
            new UiChoiceInput
            {
                Key = "strip",
                Label = "Input strip",
                Binding = Bind.To(new UiState<string>(strip.ToString(CultureInfo.InvariantCulture))),
                Options = UiValue.From(() => StripChoices.For(edition.Value, strip)),
            });
    }

    private static UiWidgetConfiguration Page(JsonElement data, string fallbackName, params UiElement[] source)
        => new()
        {
            Key = "root",
            Properties = new UiWidgetProperties
            {
                Key = "properties",
                Children =
                [
                    .. source,
                    new UiStringInput
                    {
                        Key = "name",
                        Label = "Text on the tile",
                        Placeholder = fallbackName,
                        Binding = Bind.To(new UiState<string>(TileData.Text(data, "name"))),
                    },
                    new UiChoiceInput
                    {
                        Key = "orientation",
                        Label = "Direction",
                        Segmented = true,
                        Binding = Bind.To(new UiState<string>(TileData.IsHorizontal(data) ? "horizontal" : "vertical")),
                        Options = UiValue.Of<IReadOnlyList<UiOption>>(
                        [
                            UiOption.Of("vertical", LocalizedText.FromLiteral("Upright")),
                            UiOption.Of("horizontal", LocalizedText.FromLiteral("Sideways")),
                        ]),
                    },
                ],
            },
        };
}
