# Retired merc weapons

Mercs carry the three guns of the original game: the rifle, the Uzi and the shotgun. Their rules are in
`spec/equipment/merc-rifle.md`, `merc-guns.md` and `merc-laser.md`. The laser and the rifle's scope belong to the guns.
No level, setting or host rule changes them.

Releases up to 0.8.172 added eight guns with attachments and five carried pistols. They are removed. The spy's Shocker
is an original weapon and is not affected. This page lists what stays reserved and how old data and old programs behave.

## Reserved names

Never reorder or reuse these. Saved files, account records and older programs refer to them.

| What | Where | Entries |
| --- | --- | --- |
| Guns | `RetiredGuns` (Core) | `Svm.M4A1S`, `AK47`, `Galil`, `Famas`, `CompactSMG`, `PumpShotgun`, `BoltRifle`, `DesignatedMarksman` |
| Pistols | `RetiredSidearms` (Core) | `OpenScct.Sidearm_` + `suppressed`, `automatic`, `magnum44`, `desert_eagle`, `unsuppressed` |
| Cosmetic slots | `CosmeticSlot` | 6 to 14, with all their item bits |
| Kill counters of the join ticket | `WeaponCareerCounters` | Indexes 3 to 15 |
| Achievements | `Achievements` | `sidearm_*` and the `primary_*` mastery ids |
| Settings | settings file | `merc_sidearm`, and any removed class name in `merc_weapon` |
| Round options | `LobbySetup` | `SvmRifles`, `SvmSidearms` |

## Saved data

- A saved loadout, a bot profile or a request that names a removed gun gives the original rifle. A map or team that
  offers no rifle gives its own gun. The gear menu starts on that gun.
- Kills, mastery, finishes and achievements earned with removed weapons stay in the player's files and on the master.
  They are not rewritten. The Armoury and the Achievements screen no longer list them. The stats pages list a removed
  weapon only for a player who has kills with it.
- A finish that was equipped on a removed weapon stays in the saved look and is not drawn.

## Older programs

The removal itself left the protocol hash of 0.8.172 as it was. The movement format `move-commands-15`
(docs/NETCODE.md) changed it later. Since then these older programs are refused when they join. The rules below describe
the releases in between and stay in the code.

- **An older client on a new server** gets an original gun, whatever it asks for. The server always sends
  `?SvmSidearms=0?SvmRifles=0`, because 0.8.172 reads a missing option as on. `SWeaponDefense.AttachmentMask` carries
  the built-in laser bit, which the older client checks before its laser key works. Nothing in this version reads it.
- **A new client on an older server** whose host has the added weapons on still receives them. The gun is drawn and
  sounds like an original one. The server's firing interval, magazine, reserve and reload time are kept so that
  prediction stays in step. The client offers no aiming down sights, attachments or weapon swap for it.
- **An older replay** plays. A removed weapon appears as an original gun.

These classes are kept for that, with no behaviour of their own: `RetiredRifle` with the eight guns above and their
`Dummy` classes (`Svm/RetiredGunActors.cs`), and `SidearmCarry`, `MercSidearm` and `MercSidearmDummy`
(`Equipment/RetiredSidearmActors.cs`). No server or offline game spawns them. `PrimaryAttachmentMask`,
`PrimaryWeapon` and `SidearmWeapon` stay as network fields.

Older content packs still contain the models and sounds of the removed weapons. The game does not read them.

Coverage: `RetiredGunTests`, `RetiredWeaponCompatibilityTests`, `RetiredWeaponCosmeticsTests`,
`RetiredWeaponSettingsTests` and the rendered `original-guns` and `equipment-unlocks` smokes.
