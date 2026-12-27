using MacroDeck.Localization;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.ConfigFlow;

namespace DeckMeters.Settings;

/// <summary>Optional plugin-wide microphone selection; Macro Deck persists the completed config entry.</summary>
internal sealed class BackgroundMicrophoneSettingsFlow(
    bool enabled,
    string device,
    Func<IReadOnlyList<string>> connectedMicrophones) : IConfigFlow
{
    public Task<ConfigFlowResult> StartAsync(IConfigFlowContext context, CancellationToken cancellationToken)
        => Task.FromResult(ConfigFlowResult.Step(BuildStep()));

    public Task<ConfigFlowResult> SubmitAsync(
        string stepId,
        IReadOnlyDictionary<string, object?> input,
        IConfigFlowContext context,
        CancellationToken cancellationToken)
    {
        if (stepId != "background-microphone")
            return Task.FromResult(ConfigFlowResult.Error(BuildStep()));

        return Task.FromResult(ConfigFlowResult.Complete("Background microphone"));
    }

    private ConfigFlowStep BuildStep()
    {
        var names = connectedMicrophones();
        var options = new List<ActionParameterOption>
        {
            new() { Value = string.Empty, Label = LocalizedText.FromLiteral("Windows default") },
        };
        options.AddRange(names.Distinct().Select(name => new ActionParameterOption
        {
            Value = MicrophoneChoices.KeyOf(name, names),
            Label = LocalizedText.FromLiteral(name),
        }));
        if (device.Length > 0 && !options.Any(option => option.Value == device))
            options.Add(new ActionParameterOption
            {
                Value = device,
                Label = LocalizedText.FromLiteral($"{device} (not connected)"),
            });

        return new ConfigFlowStep
        {
            StepId = "background-microphone",
            Title = LocalizedText.FromLiteral("Background microphone"),
            Description = LocalizedText.FromLiteral(
                "Measure this microphone while no microphone tile is on screen. Windows will show it as in use."),
            Fields =
            [
                ActionParameter.Choice("enabled",
                    [
                        new() { Value = "off", Label = LocalizedText.FromLiteral("Off") },
                        new() { Value = "on", Label = LocalizedText.FromLiteral("On") },
                    ],
                    label: LocalizedText.FromLiteral("Keep measuring in the background"),
                    defaultValue: enabled ? "on" : "off"),
                ActionParameter.Choice("device", options, label: LocalizedText.FromLiteral("Microphone"),
                    defaultValue: device),
            ],
        };
    }
}
