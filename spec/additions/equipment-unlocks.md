# Extra weapons and equipment levels

Mercs carry the three original guns unless the host turns on **Extra weapons**: the rifle (25 + 100 rounds, scope),
the Uzi (60 + 300) and the shotgun (6 + 44), each with its built-in laser. The original guns take no attachments and
behave as `spec/equipment/merc-rifle.md` and `merc-guns.md` describe, whatever the rule says.

With the rule on, the added guns replace the original three: the M4A1-S, AK-47, Galil, FAMAS, Compact SMG, pump
shotgun, bolt rifle and marksman rifle, with their attachments. A sidearm slot comes with them.

The rule is one row in Create Session and in the lobby, one server config field (`extraWeapons`), one console command
(`set extraweapons on|off`) and one launch flag (`--svm-extra-weapons`). It is off by default. On the wire and in
replays it is still the two options `SvmRifles` and `SvmSidearms`, so older servers and replays keep their rules.
A server that sets only one of them gets only that part. A missing option means off.

A request for a gun of the other set gives its counterpart: Compact SMG and Uzi, pump shotgun and shotgun, any rifle
and the original rifle. This covers saved loadouts, bots, the practice commands and Merc Deathmatch respawns. The
saved choice stays in the file and returns when a host turns the rule on.

Settings saved before this rule held the old defaults. They change once: the host's saved setup turns both options off
(`host/setup_version`), and a saved M4A1-S, Compact SMG or pump shotgun becomes the original gun (settings version 5).
Every other value stays. Mastery, stats, finishes and achievements of the added guns are untouched.

The following items have level requirements.

| Equipment | Required level |
| --- | ---: |
| Galil | 1 |
| FAMAS | 5 |
| AK-47 | 20 |
| M4A1-S | 30 |
| Mine Hack | 5 |
| Spy Clone | 10 |

Locked equipment remains visible but grey, cannot be selected, and displays its
required level on its tile and in the details. Saved locked weapon choices fall
back to an unlocked gun; locked gadget choices are replaced with an available
gadget in the menu. The server checks grants independently of the menu, including
Mercenary Deathmatch's respawn weapon selection.

Levels use the current rank, so prestige relocks equipment. Like existing sidearm
rules, offline/practice and authenticated unrestricted sessions bypass levels.
Custom servers can also restrict equipment through their match rules.

Coverage: `EquipmentUnlockTests`, `RifleUnlockPickerTests`,
`RifleSessionOptionTests`, the rendered `original-guns` smoke with the default rules and the
rendered `equipment-unlocks` smoke at 1920×1080 and 800×600.
