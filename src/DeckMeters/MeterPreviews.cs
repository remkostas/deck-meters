using System.Text.Json;
using DeckMeters.Settings;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Previews;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;

namespace DeckMeters;

internal static class MeterPreviews
{
    private static readonly MeterReading Talking = new(MeterStatus.Sound, 0.72, 0.85, -9);

    [UiPreview("Talking wide", Profile = UiPreviewProfiles.Widget)]
    public static UiElement TalkingWide() => Draw(true, Talking);

    [UiPreview("Too loud wide", Profile = UiPreviewProfiles.Widget)]
    public static UiElement TooLoudWide() => Draw(true, new MeterReading(MeterStatus.Sound, 0.98, 1, 0));

    [UiPreview("No sound wide", Profile = UiPreviewProfiles.Widget)]
    public static UiElement NoSoundWide() => Draw(true, new MeterReading(MeterStatus.Silent));

    [UiPreview("Muted wide", Profile = UiPreviewProfiles.Widget)]
    public static UiElement MutedWide() => Draw(true, new MeterReading(MeterStatus.Muted));

    [UiPreview("Talking tall", Profile = UiPreviewProfiles.Widget)]
    public static UiElement TalkingTall() => Draw(false, Talking);

    [UiPreview("Too loud tall", Profile = UiPreviewProfiles.Widget)]
    public static UiElement TooLoudTall() => Draw(false, new MeterReading(MeterStatus.Sound, 0.98, 1, 0));

    [UiPreview("No sound tall", Profile = UiPreviewProfiles.Widget)]
    public static UiElement NoSoundTall() => Draw(false, new MeterReading(MeterStatus.Silent));

    [UiPreview("Not running wide", Profile = UiPreviewProfiles.Widget)]
    public static UiElement NotRunningWide() => Draw(true, new MeterReading(MeterStatus.NotRunning));

    [UiPreview("Microphone settings", Profile = UiPreviewProfiles.Config)]
    public static UiElement MicrophoneSettings() => TileSettingsView.Microphone(
        JsonDocument.Parse("{\"device\":\"USB Audio\",\"name\":\"Mic\"}").RootElement.Clone(),
        ["Microphone (3- USB Audio)", "Headset (Wireless)"]);

    private static UiElement Draw(bool horizontal, MeterReading reading)
        => MeterView.Build("Mic", horizontal, new UiState<MeterReading>(reading),
            UiWidgetSafeArea.For(UiWidgetSafeArea.DefaultCornerRadius));
}
