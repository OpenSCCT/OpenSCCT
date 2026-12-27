# Optional rifles and equipment levels

New matches enable additional rifles and sidearms by default. The creation and lobby menus use these standard rules.
The server carries `SvmRifles` and `SvmSidearms` in the round and replay options through map and mode changes.
A custom server can still set either rule to zero. Its equipment menu and grant checks honor the restriction.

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
back to the stock rifle; locked gadget choices are replaced with an available
gadget in the menu. The server checks grants independently of the menu, including
Mercenary Deathmatch's respawn weapon selection.

Levels use the current rank, so prestige relocks equipment. Custom servers can also
restrict equipment through their match rules.

## Which sessions apply the levels

The server decides, not the player's connection. A session linked to a master server
applies the levels to everyone in it. A session without a master opens all equipment
for everyone at any level (`SvmSidearmsAll=1` in the login options, `sidearms 1` in the
lobby). Practice sessions and sessions a trusted server marks as unrestricted do too.

Create Session links to the master by default, also when only bots play. Such a bot game
is an online session: it applies the levels, and a player who is signed out counts as
level 1 there.

**Unlock all equipment offline** makes the next sessions the player creates offline
ones. It is the same saved choice as **Offline session** on the Hosting tab of Create
Session. The equipment menu offers it above a list with level-locked items; Options has
it on the HUD tab under Equipment levels. It is off by default. An offline session is
not listed online, friends can join only on the same network or by direct address, and
its rounds count towards the progress kept on the PC instead of the account. The recorded
offline level is not changed. A running session keeps its rule, because others may be
playing by it. Online sessions, accounts and tickets are not affected.

Coverage: `EquipmentUnlockTests`, `RifleUnlockPickerTests`,
`RifleSessionOptionTests`, and the rendered `equipment-unlocks` smoke at
1920×1080 and 800×600.
