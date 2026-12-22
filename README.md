<img align="right" src="game/branding/icon.svg" width="88" alt="OpenSCCT logo">

# OpenSCCT<br clear="right">

OpenSCCT is a fan project that keeps **Tom Clancy’s Splinter Cell Chaos Theory** alive.
You can play the original game from your own copy. You can also play Spies vs. Mercenaries rebuilt with modern graphics and features.

[![Latest release](https://img.shields.io/github/v/release/OpenSCCT/OpenSCCT?style=for-the-badge&label=Download&color=2ea44f)](https://github.com/OpenSCCT/OpenSCCT/releases/latest)

[Website](https://master.lumbridge.co.uk) ·
[Guides](docs/README.md) ·
[Report a bug](https://github.com/OpenSCCT/OpenSCCT/issues/new/choose)

## Play

Start with **OpenSCCT Godot**, our rebuilt Spies vs. Mercenaries. It needs Chaos Theory installed from Steam. The launcher doesn't accept other copies for the rebuilt versions yet. It copies the maps, characters and sounds it needs and leaves your original files alone.

1. Download **OpenSCCT.Launcher.exe** from the [latest release](https://github.com/OpenSCCT/OpenSCCT/releases/latest) and put it in its own folder.
2. Open it, choose **OpenSCCT Godot** and install it. The launcher looks for your Steam copy of the game.
3. Wait for it to build the game content.
4. Press **Play**.

Stuck? Read the [launcher guide](docs/LAUNCHER.md).

It runs on 64-bit Windows 10 and 11. Linux and Steam Deck support is experimental. [Linux guide](docs/LINUX.md)

## What can I play?

The launcher has four versions of the game:

| Version | What it is |
|---|---|
| **OpenSCCT Godot** | Spies vs. Mercenaries rebuilt, with the most features. Start here. Needs the Steam version. |
| **OpenSCCT Unreal** | Spies vs. Mercenaries rebuilt with Unreal Engine 5 graphics. Windows only. Needs the Steam version. |
| **Original PC** | The original campaign, co-op and Versus. You can choose any installed PC copy, not just Steam. |
| **Original PlayStation 2** | The original PS2 game, from your own disc image. You also need the PCSX2 emulator and your PS2 BIOS. [PS2 guide](docs/editions/ps2.md) |

In OpenSCCT Godot you can:

- play online, on your home network or against bots
- play Story, Disk Hunt, Deathmatch and Merc Deathmatch
- earn ranks and unlocks
- save replays of your matches
- download maps made by the community

Want to make your own maps? Get the [map editor](https://github.com/OpenSCCT/OpenSCCT-Editor).

OpenSCCT is still being built. Expect bugs and differences from the original.

## Rebuilding the original code

We are also rebuilding the original game's source code, piece by piece.

> [!IMPORTANT]
> | Original PC game | Matched so far |
> | --- | --- |
> | **Versus** (Spies vs. Mercenaries) | [![Versus matched](https://img.shields.io/badge/dynamic/regex?url=https%3A%2F%2Fraw.githubusercontent.com%2FOpenSCCT%2Fscct-decomp%2Fmain%2Freports%2Fprogress.json&search=%22steam-252084-versus%22%5B%5Cs%5CS%5D%2A%3F%22percent%22%3A%20%28%5Cd%2B%28%3F%3A%5C.%5Cd%7B1%2C2%7D%29%3F%29&replace=%241%25&label=&color=2ea44f&style=for-the-badge&cacheSeconds=300)](https://github.com/OpenSCCT/scct-decomp) |
> | **Campaign and co-op** | [![Campaign matched](https://img.shields.io/badge/dynamic/regex?url=https%3A%2F%2Fraw.githubusercontent.com%2FOpenSCCT%2Fscct-decomp%2Fmain%2Freports%2Fprogress.json&search=%22steam-252084-campaign%22%5B%5Cs%5CS%5D%2A%3F%22percent%22%3A%20%28%5Cd%2B%28%3F%3A%5C.%5Cd%7B1%2C2%7D%29%3F%29&replace=%241%25&label=&color=2ea44f&style=for-the-badge&cacheSeconds=300)](https://github.com/OpenSCCT/scct-decomp) |
>
> **Matched** code rebuilds into exactly the same bytes as the original game. These numbers update by themselves.

[See how it works](https://github.com/OpenSCCT/scct-decomp)

## Want to help?

You don't need to be a programmer. Playing, testing and [reporting bugs](https://github.com/OpenSCCT/OpenSCCT/issues/new/choose) all help.

To work on the code, start with the [contributing guide](CONTRIBUTING.md) and the [development guide](docs/DEVELOPMENT.md).
Never upload original game files. [Full rules](re/PROVENANCE.md)

## Legal

OpenSCCT is a fan project. It is not affiliated with or endorsed by Ubisoft.
Splinter Cell and Chaos Theory are trademarks of Ubisoft Entertainment.

[Project notice](https://master.lumbridge.co.uk/legal) · [Terms](docs/legal/TERMS.md) · [Privacy](docs/legal/PRIVACY.md)
