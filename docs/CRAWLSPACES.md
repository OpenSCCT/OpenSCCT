# Crawlspaces

OpenSCCT addition. `Svm.CrawlSpace` is a map actor that marks a low space a spy can crawl through. *Double Agent*'s
versus mode has this move and calls it HyperCrouch. A map without the actor plays exactly as before: the actor is the
only thing that lets a pawn crawl.

One actor with `"bAnywhere": true` lets spies crawl into every low opening of the map, as in *Double Agent*. It needs no
place and no size. The openings are found from the walls while a spy pushes against one. Stairs, kerbs and slopes are no
openings: where the crouched body goes on after a normal step up (34 uu), it walks. A spy who hangs from a ledge also
climbs into a low vent behind it, over a frame that stands up to 6 uu above the ledge. Bots plan only through marked
spaces, so mark the ones they should use as well.

## Map data

One actor in `sim/gameplay.json` for each straight piece of crawlspace. It has no mesh and no collision of its own.
The map's own walls, floor and ceiling make the space.

```json
{
  "class": "Svm.CrawlSpace",
  "id": "CrawlSpace0",
  "props": {
    "Location": {"X": 1200, "Y": -640, "Z": 0},
    "Rotation": {"Pitch": 0, "Yaw": 16384, "Roll": 0},
    "Length": 384,
    "Width": 128,
    "Height": 80
  }
}
```

| Property | Default | Meaning |
|---|---|---|
| `Location` | | The middle of the space's **floor** (not of the box): `Z` is the floor height. |
| `Rotation` | 0 | Only `Yaw` counts. The space runs along the actor's forward axis. Both ends are entrances. 16384 is a quarter turn. |
| `Length` | 256 | uu along the forward axis, from mouth to mouth. |
| `Width` | 128 | uu across. |
| `Height` | 80 | uu from the floor up to the ceiling. |

Only values that differ from the defaults need to be written. A map with the actor declares `formatVersion` `1.2.x`.
`sim/classes.json` need not list the class.

### Rules for whoever writes one

- **Height: 80 to 100.** The crawling body is 76 uu high and floats up to 2.4 uu above the floor, so 80 is the lowest
  space it can use. A crouched spy is 100 uu high. A space higher than about 103 needs no crawlspace: a spy walks
  through it crouched, and the actor does nothing there.
- **Width: 72 or more** for a space along a map axis. The body is a 70 uu wide box that never turns, so a space at 45
  degrees needs about 102.
- **The mouths are the box's two end faces.** Put them level with the wall the opening is in, or up to 16 uu outside
  it. A box that ends more than about 14 uu inside the wall is not found from outside.
- **A spy beside the opening** is slid in line with it at 120 uu a second while he pushes against the wall.
- **Outside each mouth** a crouched spy needs floor within a step (35 uu) of the crawlspace's floor and room to
  stand there: 70 by 70 uu, 100 high.
- **Corners and long ducts** take one actor per straight piece. The boxes must touch or overlap. The spy crawls until
  he is outside all of them.
- **Slopes** are not described. A step of up to 35 uu inside is climbed when the ceiling leaves room above it.
- A length below 32, a width below 70 or a height below 76 is ignored. The editor reports it.

## Play

| Rule | Value | Source |
|---|---|---|
| Who | spies only, crouched and with nothing in their hands | decoded |
| Entering | push into a low opening while crouched, no key | decoded |
| Facing and push | body facing within about 45 degrees of the push (0.7) and the push within about 45 degrees of the opening's axis (0.7) | decoded |
| Reach | 50 uu ahead is blocked for the crouched body and free for the crawling body | decoded, tested with our boxes |
| Body height | 76 (half height 38) | decoded |
| Body width | 70 (radius 35), upright | ours: the original's body is a lying capsule 120 long and 76 wide |
| Turning | 20000 rotator units a second | decoded |
| Backing out | a push more than about 107 degrees off the facing (-0.3) crawls backwards without turning | decoded |
| Speed | 110 uu a second | ours: the original takes it from its animations |
| Leaving | by himself into a crouch, outside every box and as soon as the crouched body fits | decoded, apart from the box |
| Jump, roll, weapon, gadget, use, grab, back to wall | none while crawling | decoded |
| Camera | 70 uu behind, pitch -4500 to 3000, not drawn nearer when it looks up. After he is out it backs away to 125 uu at 100 uu a second at most | decoded. How fast a steeper view is brought inside the limits is ours |
| Pose | hands and knees, laid over the crouched animations. The hit zones follow it | ours, fitted to measurements of the original's (below) |

Double Agent places nothing in the map: every low opening can be crawled into. OpenSCCT asks for the actor, because
its maps were built for spies who cannot crawl and some low gaps would open ways their authors closed.

While he crawls:

- He cannot stand up or crouch higher. The crouch key keeps its meaning for when he is out.
- Bullets, sticky cameras, gas, flashes and explosions reach him as they reach anybody, by collision.
- A stun, a shock or gas takes effect where he lies. He keeps the low body and crawls on afterwards.
- A death inside leaves the body inside. An explosion does not throw him.
- He cannot be grabbed and cannot grab.
- Mercenaries never enter. They can shoot and throw into the mouths.

## The original PC game

*Chaos Theory* has no crawling body, so the original game cannot use these actors. An export to `.sdc` or to the
original editor leaves them out and says so. The low space itself is exported like any other geometry. A spy cannot
pass it there, so such a map needs another way round for the original game.

## What was read, and where

Names and values of the versus mode of *Double Agent*, read from `SCDA_Online.exe` of the community's Enhanced 2.2
build (SHA-256 `5ab41100bf370ca51a95b936b53c76bd1b8ed22a8e874c380b2f7c48eb5a61a1`, image base `0x10900000`). Steam's
`SCDA_online.exe` keeps its code encrypted on disk and was not read further. The campaign is a separate program with
a different move (`Prone`), which is not used here.

| Fact | Address |
|---|---|
| Entering, tested in the unarmed spy's walk (`execSpyWalking_PawnMove`) | `0x10bbddc0` |
| 50 uu trace ahead | `0x10bbe4a7` |
| 0.7 for facing and wall | `0x10bbe675` to `0x10bbe6f7`, constant at `0x10fe7814` |
| Room test for the crawling body | `0x10bbabf0` |
| State change to `SpyHyperCrouch` | `0x10bbe82c` |
| Crawling (`execSpyHyperCrouch_PawnMove`) | `0x10bc5490` |
| Turn rate 20000 a second | `0x10bc5560` |
| Backing out below -0.3 | `0x10bc55f3` |
| Speed from the animations' own motion | `0x10bc5877` to `0x10bc588b`, `0x10c35280` to `0x10c35399` |
| Leaving, room to rise, else 32 uu ahead | `0x10c25650` |
| Slow, fast and idle animation blend, reversed when backing out | `0x10c20170` |
| Knocked out inside, stays low, crawls on afterwards | `0x10bade29` to `0x10bade50`, `0x10bcc2ca` |
| Not grabbable, no quick gadget | `0x10a6ca50` |
| Body: capsule 60 half length, 38 radius | `Engine.u` defaults of `LevelInfo` (file offset `0x29448`) |
| Camera: distance 70, pitch -4500 to 3000 | `ShadowStrikeSettings.ini`, `[ECM_HyperCrouch]` |

## The pose

No asset of *Double Agent* is used: the pose is built from the crouched animations the game already has. Its proportions
follow what was measured on the original's three clips (`HypCr_Nt`, `HypCr_FdSlow` and `HypCr_FdFast` in `SC4_PERSO.ukx`).

| Measured, in uu above the floor or ahead of the pawn's middle | Original | Here |
|---|---|---|
| Hips above the floor | 34 to 43 | 37 |
| Chest above the floor | 39 to 44 | level with the hips or above |
| Knees above the floor, planted and swinging | 0 to 15, up to 39 | 7, up to 19 |
| Ankles above the floor | 12 to 19, on the toes | 15, on the toes |
| Palms ahead of the shoulder, front and back | about 38 and -25 | 32 and -18, nearer where the arm is too short |
| One cycle | 32 frames slow, 23 frames fast, at 30 a second | 89 uu of way |

Opposite hand and knee go together and the hand leads. The planted palms move back at about 95 uu a second in the slow
clip and 160 in the fast one, which is the original's crawl speed. OpenSCCT's 110 lies between the two.
