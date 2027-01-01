# Equipment levels

Two added spy gadgets have level requirements.

| Equipment | Required level |
| --- | ---: |
| Mine Hack | 5 |
| Spy Clone | 10 |

Merc guns have no level requirement. Mercs always choose from the original rifle, Uzi and shotgun
([retired weapons](retired-weapons.md)).

Locked equipment remains visible but grey, cannot be selected, and displays its
required level on its tile and in the details. Locked gadget choices are replaced
with an available gadget in the menu. A saved kit that still holds one gets the first
available gadget in that slot at the next spawn, as for a gadget the host banned. The
server checks grants independently of the menu.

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

Coverage: `EquipmentUnlockTests`, `GearPickerTests` and the rendered
`equipment-unlocks` smoke at 1920×1080 and 800×600.
