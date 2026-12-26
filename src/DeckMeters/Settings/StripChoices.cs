using System.Globalization;
using MacroDeck.Localization;
using MacroDeck.Ui.Config.Options;

namespace DeckMeters.Settings;

/// <summary>The list of VoiceMeeter strips in the settings of a tile.</summary>
internal static class StripChoices
{
    private const int MostStrips = 8;

    /// <param name="edition">1 is VoiceMeeter, 2 Banana, 3 Potato, 0 when it is not running.</param>
    /// <param name="chosen">Stays in the list, also when this edition does not have it.</param>
    public static IReadOnlyList<UiOption> For(int edition, int chosen)
    {
        var (hardware, virtualNames) = edition switch
        {
            1 => (2, new[] { "Voicemeeter Input" }),
            2 => (3, ["Voicemeeter Input", "Voicemeeter AUX Input"]),
            3 => (5, ["Voicemeeter Input", "Voicemeeter AUX Input", "Voicemeeter VAIO3 Input"]),
            _ => (0, Array.Empty<string>()),
        };

        var options = new List<UiOption>();
        var total = edition is 1 or 2 or 3 ? hardware + virtualNames.Length : MostStrips;
        for (var strip = 1; strip <= total; strip++)
        {
            options.Add(Option(strip, total == MostStrips && hardware == 0 ? $"Strip {strip}"
                : strip <= hardware ? $"{strip}: Hardware input {strip}"
                : $"{strip}: {virtualNames[strip - hardware - 1]}"));
        }

        if (chosen < 1 || chosen > total)
        {
            options.Add(Option(chosen, $"Strip {chosen} (not in this VoiceMeeter)"));
        }

        return options;
    }

    private static UiOption Option(int strip, string label)
        => UiOption.Of(strip.ToString(CultureInfo.InvariantCulture), LocalizedText.FromLiteral(label));
}
