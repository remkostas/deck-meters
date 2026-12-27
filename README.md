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

In the plugin-wide settings, you can keep one selected microphone measured while no microphone tile is on screen. It is off by default and Windows will show the microphone as in use while enabled. A tile selecting the same physical microphone shares its capture stream. The background microphone remains the source of `deck_meters_microphone_db` even when a sharing tile watches another microphone. Turning the setting off or shutting down the plugin stops the background capture. If the selected microphone disconnects, its level becomes unavailable until it reconnects, also on another USB port. A Windows-default choice follows changes to the default microphone while measurement is running; a tile naming the previous microphone stays on that physical microphone. Saving the plugin setting restarts its monitors without requiring a Macro Deck restart.

## Variables

| Variable | Value |
| :--- | :--- |
| `deck_meters_microphone_db` | Loudest level of the last two seconds in dB, -200 without any signal. Known while background measurement is on or a microphone tile with "Share this level" is on screen; without background measurement, the oldest sharing tile counts |
| `deck_meters_microphone_no_signal` | Boolean on after two full seconds of exactly zero microphone peak; any nonzero peak turns it off immediately. Tracks the same source as `deck_meters_microphone_db`; unavailable when no source is measured or the selected microphone is disconnected |
| `deck_meters_streamlabs_bitrate_kbps` | Bitrate of the stream in Streamlabs Desktop |
| `deck_meters_streamlabs_dropped_frames` | Dropped frames of the stream |
| `deck_meters_streamlabs_dropped_percent` | The same, as a share of all frames |

A microphone muted with its own button often still counts as open in Windows. Use `deck_meters_microphone_no_signal` for a muted-microphone button condition: it turns on only after two full seconds of exactly zero microphone peak, and turns off immediately on any nonzero peak (including quiet-room noise). Its reading is unavailable, rather than on, when no microphone source is being measured or the selected microphone is disconnected; check availability explicitly because an unavailable variable can count as below a numeric threshold. The dB variable remains useful for level display but is not a reliable silence detector because its recent-level window and -200 floor have different semantics.

## Privacy

The plugin measures loudness only. It never records, stores or sends sound. It talks to VoiceMeeter and Streamlabs Desktop
on the same PC and to nothing on the internet.

## Build

Needs the .NET 10 SDK and `dotnet tool install --global MacroDeck.Plugin.Cli --version 3.1.2`.

```
dotnet test tests/DeckMeters.Tests
macrodeck-plugin build --source src/DeckMeters --output artifacts
```

Install the file from `artifacts` in Macro Deck under Integrations > Install from file.

This is an independent project, not made or endorsed by Macro Deck, VoiceMeeter (VB-Audio) or Streamlabs.

Made with help from AI (Claude). Licence: [Apache 2.0](LICENSE).
