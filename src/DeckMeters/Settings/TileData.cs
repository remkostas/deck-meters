using System.Globalization;
using System.Text.Json;

namespace DeckMeters.Settings;

/// <summary>Reads what a tile has stored. Missing or strange values give the fallback.</summary>
internal static class TileData
{
    public static bool IsHorizontal(JsonElement data) => Text(data, "orientation") == "horizontal";

    public static string Text(JsonElement data, string name)
        => Find(data, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() ?? string.Empty : string.Empty;

    public static bool Flag(JsonElement data, string name, bool fallback)
        => Find(data, name)?.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback,
        };

    /// <summary>Accepts 4 and "4": a list in the settings always stores text.</summary>
    public static int Number(JsonElement data, string name, int fallback)
        => Find(data, name) switch
        {
            { ValueKind: JsonValueKind.Number } value when value.TryGetInt32(out var number) => number,
            { ValueKind: JsonValueKind.String } value when int.TryParse(
                value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) => number,
            _ => fallback,
        };

    private static JsonElement? Find(JsonElement data, string name)
        => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var value) ? value : null;
}
