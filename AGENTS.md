# Working on Deck Meters

A plugin for Macro Deck 3 on Windows: tiles with live sound levels, and a few variables. What it does for users is in the [README](README.md).

## Layout

- `src/DeckMeters/MeterIntegration.cs`: start and stop of the plugin, the tiles and the variables
- `src/DeckMeters/VoiceMeeter`, `Streamlabs`: the two other sources
- `src/DeckMeters/Settings`: the settings screen of the tiles
- `tests/DeckMeters.Tests`: unit tests, which must also run on Linux

## Test and build

- `dotnet test tests/DeckMeters.Tests` needs the .NET 10 SDK. On a Linux machine without ICU, set `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`.
- `dotnet build src/DeckMeters -c Release` must give no warnings.
- The full plugin build runs on GitHub for every pull request, on Windows. Real sound can only be tested by a person on a Windows PC, so say what is still untested.
- Code that only works on Windows sits behind an interface, so tests can use a fake. Mark it with `[SupportedOSPlatform("windows")]`. The platform check CA1416 stops the build when a call is not guarded, also inside a lambda.

## Must stay the same

- Tile IDs, variable names and saved tile settings
- Sound is only measured, never recorded, stored or sent

## Known traps

Try each one that your change touches.

- Saving the plugin's settings calls `ShutdownAsync` and then `InitializeAsync` on the same object. Everything must work again after that, also VoiceMeeter and Streamlabs.
- A microphone can be missing at the start, disappear, or come back with another Windows ID, for example on another USB port.
- The Windows default microphone can change while the plugin runs. A tile with a named microphone must not move along.
- "Windows default" and a name can mean the same microphone. Open it only once, also after it reconnects.
- One tile can open while the last other one closes.
- A variable without a value counts as below any number in a Macro Deck condition.
- When documenting microphone silence checks, recommend `deck_meters_microphone_no_signal` as the single yes/no condition and explain its unavailable state.

A trap is one line: the situation to test. Add one when a bug is found late and could happen again.
