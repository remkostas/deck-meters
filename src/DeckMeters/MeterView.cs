using System.Globalization;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Runtime;

namespace DeckMeters;

public static class MeterView
{
    private const string Off = "#39445c";

    // From, to, colour when lit, colour of the empty track.
    private static readonly (string Key, double From, double To, string Lit, string Dim)[] Zones =
    [
        ("normal", 0, LevelMeter.Position(-12), "#2fb36d", "#1d3a35"),
        ("loud", LevelMeter.Position(-12), LevelMeter.Position(-3), "#f09a1a", "#43351f"),
        ("tooLoud", LevelMeter.Position(-3), 1, "#e23b3b", "#46232b"),
    ];

    public static UiElement Build(string name, bool horizontal, UiState<MeterReading> reading, UiSize padding)
    {
        var bar = new UiLayer { Key = "bar", Fill = true, Children = [.. BarParts(horizontal, reading)] };
        var status = UiText.From(() => StatusText(reading.Value));

        return horizontal
            ? new UiStack
            {
                Key = "meter",
                Padding = padding,
                Gap = 0.08,
                Children =
                [
                    new UiStack
                    {
                        Key = "header",
                        MainSize = 0.22, // without it the row takes the whole height and the bar disappears
                        Direction = UiComponentDirections.Horizontal,
                        Children =
                        [
                            new UiTextRun { Key = "name", Text = name, Size = 0.17, Fill = true },
                            new UiTextRun { Key = "status", Text = status, Size = 0.17, MainSize = 0.95, Align = UiComponentAlignments.End },
                        ],
                    },
                    bar,
                ],
            }
            : new UiStack
            {
                Key = "meter",
                Padding = padding,
                Gap = 0.05,
                Children =
                [
                    new UiTextRun { Key = "name", Text = name, Size = 0.14, Align = UiComponentAlignments.Center },
                    bar,
                    new UiTextRun { Key = "status", Text = status, Size = 0.14, Align = UiComponentAlignments.Center },
                ],
            };
    }

    public static string StatusText(MeterReading reading) => reading.Status switch
    {
        MeterStatus.Sound => $"{reading.Decibels} dB",
        MeterStatus.Silent => "No sound",
        MeterStatus.Muted => "Muted",
        MeterStatus.NoDevice => "No mic",
        MeterStatus.NotRunning => "Not running",
        MeterStatus.NoStrip => "No strip",
        _ => "...",
    };

    private static IEnumerable<UiElement> BarParts(bool horizontal, UiState<MeterReading> reading)
    {
        foreach (var (key, from, to, lit, dim) in Zones)
        {
            yield return new UiShape
            {
                Key = $"track.{key}",
                Shape = UiComponentShapes.Path,
                Path = Box(horizontal, from, to),
                Color = UiValue.From(() => reading.Value.Status == MeterStatus.Sound ? dim : Off),
            };
            yield return new UiShape
            {
                Key = $"level.{key}",
                Shape = UiComponentShapes.Path,
                Path = UiValue.From(() => Box(horizontal, from, Math.Min(reading.Value.Level, to))),
                Color = lit,
            };
        }

        yield return new UiShape
        {
            Key = "hold",
            Shape = UiComponentShapes.Path,
            Path = UiValue.From(() => Box(horizontal, reading.Value.Hold - 0.012, reading.Value.Hold)),
            Color = "#ffffff",
        };
    }

    /// <summary>A block of the bar in the unit box; the shape stretches it to the tile.</summary>
    public static string Box(bool horizontal, double from, double to)
    {
        if (to <= from || to <= 0.012)
        {
            return "M0 0 Z";
        }

        var (a, b) = (Math.Max(from, 0), to);
        return horizontal
            ? string.Create(CultureInfo.InvariantCulture, $"M{a:0.###} 0 L{b:0.###} 0 L{b:0.###} 1 L{a:0.###} 1 Z")
            : string.Create(CultureInfo.InvariantCulture, $"M0 {1 - a:0.###} L0 {1 - b:0.###} L1 {1 - b:0.###} L1 {1 - a:0.###} Z");
    }
}
