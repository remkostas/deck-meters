using MacroDeck.Localization;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.ConfigFlow;

namespace DeckMeters.Settings;

/// <summary>Optional integration-wide settings; Macro Deck persists the completed form as one config entry.</summary>
internal sealed class BackgroundMicrophoneFlow : IConfigFlow
{
    private static ConfigFlowStep Step() => new()
    {
        StepId = "background-microphone",
        Title = LocalizedText.FromLiteral("Background microphone"),
        Description = LocalizedText.FromLiteral(
            "When enabled, Windows keeps the selected microphone open even without a microphone tile on screen."),
        Fields =
        [
            ActionParameter.Toggle("enabled", label: LocalizedText.FromLiteral("Keep measuring in the background")),
            ActionParameter.Text("device", label: LocalizedText.FromLiteral(
                "Microphone name (or part of it; blank uses the Windows default)")),
        ],
    };

    public Task<ConfigFlowResult> StartAsync(IConfigFlowContext context, CancellationToken cancellationToken)
        => Task.FromResult(ConfigFlowResult.Step(Step()));

    public Task<ConfigFlowResult> SubmitAsync(string stepId, IReadOnlyDictionary<string, object?> input,
        IConfigFlowContext context, CancellationToken cancellationToken)
        => Task.FromResult(stepId == "background-microphone"
            ? ConfigFlowResult.Complete("Background microphone")
            : ConfigFlowResult.Error(Step(), LocalizedText.FromLiteral("Unknown settings step.")));
}