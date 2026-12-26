using System.Text.RegularExpressions;
using MacroDeck.Localization;
using MacroDeck.Ui.Config.Options;

namespace DeckMeters.Settings;

/// <summary>The list of microphones in the settings of a tile.</summary>
internal static partial class MicrophoneChoices
{
    /// <param name="connected">Names as Windows shows them.</param>
    /// <param name="chosen">What the tile has stored: part of a name, or empty for the Windows default.</param>
    public static IReadOnlyList<UiOption> For(IReadOnlyList<string> connected, string chosen)
    {
        var options = new List<UiOption>
        {
            new() { Value = string.Empty, Label = LocalizedText.FromLiteral("Windows default") },
        };

        // The same rule as when measuring: the first name that contains the stored text.
        var current = chosen.Length == 0 ? null : connected.FirstOrDefault(name => Contains(name, chosen));
        foreach (var name in connected.Distinct())
        {
            options.Add(UiOption.Of(name == current ? chosen : KeyOf(name, connected), LocalizedText.FromLiteral(name)));
        }

        if (chosen.Length > 0 && current is null)
        {
            options.Add(UiOption.Of(chosen, LocalizedText.FromLiteral($"{chosen} (not connected)")));
        }

        return options;
    }

    /// <summary>
    /// The text to store for a microphone. Windows calls one "Microphone (3- USB Audio)" and can change the
    /// number when it moves to another port, so only "USB Audio" is stored, unless other names contain that too.
    /// </summary>
    internal static string KeyOf(string name, IReadOnlyList<string> connected)
    {
        var device = DeviceName().Match(name);
        return device.Success && connected.Count(other => Contains(other, device.Groups[1].Value)) == 1
            ? device.Groups[1].Value
            : name;
    }

    private static bool Contains(string name, string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^[^(]*\((?:\d+- )?(.+)\)$")]
    private static partial Regex DeviceName();
}
