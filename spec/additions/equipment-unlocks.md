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
with an available gadget in the menu. The server checks grants independently of the menu.

Levels use the current rank, so prestige relocks equipment. Offline and practice rounds and
authenticated unrestricted sessions bypass levels. Custom servers can also restrict equipment
through their match rules.

Coverage: `EquipmentUnlockTests`, `GearPickerTests` and the rendered
`equipment-unlocks` smoke at 1920×1080 and 800×600.
