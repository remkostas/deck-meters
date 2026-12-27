# Deck Meters

Live level bars for [Macro Deck](https://macro-deck.app) 3 on Windows: see on your deck whether your microphone and
your VoiceMeeter strips really have sound.

<img src="docs/tiles.png" width="636" alt="Five tiles: talking, too loud, no sound, talking sideways and muted">

## Install

Download the `.macroDeckPlugin` file from [Releases](https://github.com/remkostas/deck-meters/releases), then choose
Integrations > "Install from file…" in Macro Deck. It needs Macro Deck 3.1.2 or newer on Windows. This is an early version.

## Tiles

| Tile | Shows |
| :--- | :--- |
| Microphone level | A moving bar for one microphone, with "No sound" and "Muted" |
| VoiceMeeter level | A moving bar for one input strip, after its fader and mute |

Add a tile in Macro Deck and open its settings to choose the microphone or strip, the text on the tile and the direction.

## Background microphone

In Integrations > Deck Meters, open the optional background microphone settings. Turn on “Keep measuring in the
background” and enter the microphone name (or a distinctive part of it); leave the name blank for the Windows default.
The setting is off by default, applies to the whole plugin, and is saved by Macro Deck across restarts. Turn it off
to stop background measurement. If the microphone is unplugged, its level becomes unavailable until it reconnects.
An on-screen tile using the same physical microphone shares its measuring stream with the background setting,
including when one chooses the Windows default and the other chooses that microphone by name.

## Variables

| Variable | Value |
| :--- | :--- |
| `deck_meters_microphone_db` | Loudest level of the last two seconds in dB, -200 without any signal. When background measurement is on, it always uses that microphone, even if tiles for other microphones share their levels. Otherwise it is known only while a microphone tile with "Share this level" is on screen; with several, the one on screen longest counts |
| `deck_meters_streamlabs_bitrate_kbps` | Bitrate of the stream in Streamlabs Desktop |
| `deck_meters_streamlabs_dropped_frames` | Dropped frames of the stream |
| `deck_meters_streamlabs_dropped_percent` | The same, as a share of all frames |

A microphone muted with its own button often still counts as open in Windows. Without any signal the level is -200, while a
quiet room is usually far above -120. To detect a muted microphone, check that the variable is available
before testing whether its value is below -120; a missing/unavailable value is not a measured level.

## Privacy

The plugin measures loudness only. It never records, stores or sends sound. It talks to VoiceMeeter and Streamlabs Desktop
on the same PC and to nothing on the internet.
With background measurement enabled, Windows keeps the selected microphone open even when no tile is visible. This may
light the Windows microphone privacy indicator continuously. Disable the option to close the background stream.

## Build

Needs the .NET 10 SDK and `dotnet tool install --global MacroDeck.Plugin.Cli --version 3.1.2`.

```
dotnet test tests/DeckMeters.Tests
macrodeck-plugin build --source src/DeckMeters --output artifacts
```

Install the file from `artifacts` in Macro Deck under Integrations > Install from file.

This is an independent project, not made or endorsed by Macro Deck, VoiceMeeter (VB-Audio) or Streamlabs.

Made with help from AI (Claude). Licence: [Apache 2.0](LICENSE).
