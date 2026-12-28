# Accessibility

OpenSCCT addition. The **Accessibility** page in Options holds display, sound and control aids. Every setting starts at
the original look and behaviour. The settings are the player's own: nothing here is sent to a server or changes a match.

Code: `game/Scripts/Options` (`AccessibilitySettings`, `AccessibilityView`, `AccessibilityRuntime`,
`OptionsMenu.Accessibility.cs`), `game/Scripts/Hud/HudAccessibilityFilter.cs`, `game/Scripts/Hud/HudCaptions.cs`,
`game/Scripts/Audio/SoundCaptions.cs`, `game/Scripts/Chat/ChatSpeech.cs`, `game/Scripts/Input/OneHandedLayouts.cs`.
The settings file keeps them under `accessibility`.

## Settings

| Setting | Key | Effect |
|---|---|---|
| Team colours | `team_colours` | `Original`, `Deuteranopia`, `Protanopia`, `Tritanopia` or `Custom` (`spy_colour`, `merc_colour`, `teammate_colour`). |
| High contrast HUD | `high_contrast_hud` | Dark backings behind HUD text and icons. The aim point and full-screen effects get none. |
| Text size | `text_size` | 100 to 150 %. HUD text stops growing where it would meet other text. Menus keep room for a 1152 x 648 page. |
| Flashbang colour | `flashbang_colour` | `White`, `DarkGrey` or `Black`. |
| Reduce flashing | `reduce_flashing` | Blinking, flickering and strobing lights shine at their mean. A white flash becomes dark grey. |
| Reduce camera motion | `reduce_motion` | Shake, hit roll and walking sway at 15 %, still menu backgrounds. Recoil and aim are unchanged. |
| Sound captions | `captions` | `Off`, `Important` or `All`. |
| Mono audio | `mono_audio` | Both sides of the output play their average. Headphone positioning is off. |
| Read chat aloud | `speak_chat` | The system's voice reads other players' messages (`speak_chat_volume`, `speak_chat_speed`). |
| Press instead of hold | `toggle_actions` | The held actions that a press starts and another press stops. |

| Team colours profile | Spies | Mercenaries | Teammate markers |
|---|---|---|---|
| Deuteranopia (green-blind) | `6EBEFF` | `FFA032` | `3C96FF` |
| Protanopia (red-blind) | `5AAAFF` | `FFD23C` | `3C82FF` |
| Tritanopia (blue-blind) | `46DCE6` | `FF6E8C` | `1EAFC8` |

A test simulates each deficiency and checks that the sides stay far apart. The older value `BlueOrange` loads as
`Deuteranopia`, which has the same colours.

One-handed layouts (left hand, right hand, mouse only) replace the key bindings of both sides and turn on the toggles
they need. They are ordinary bindings afterwards. Looking around still needs a mouse or a controller.

Menu controls carry names and descriptions for a screen reader.

## Fairness

- **Flash.** A flash lasts the same time in every colour. A dark fill at the white fill's strength would show more of the
  scene, because the eye sees light shapes on black better than faint ones on white. A dark fill therefore uses
  `1 - (1 - a)^3` where the white one has `a`. Spies see the original's after-image, which has no fill to colour.
- **Captions.** A caption appears only when the sound reaches the player at an audible level. It never says where the
  sound came from. The player's own footsteps and equipment have none.
- **Text over a flash.** Captions stay readable during a flash, as the sound itself stays audible.
- There are no enemy outlines, no direction indicators and no aim assistance.

## Tests

`AccessibilityTests` (settings, toggles, captions, chat words, layouts), the smokes `accessibility` (the page, flash,
captions, mono, menu size) and `accessibility-play` (the HUD in a match, `--svm-play=NAME` for another map).
