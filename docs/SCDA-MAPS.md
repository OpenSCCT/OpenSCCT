# Double Agent maps

[Documentation](README.md)

`svmbuild.scda` converts the ten versus maps of *Splinter Cell: Double Agent* from an installed copy into svmap packs.
It only reads the installation. The packs contain game data. They stay on the computer that made them and never go into
this repository.

```powershell
cd content
python -m pip install -r requirements.txt -r requirements-scda.txt
python -m svmbuild.scda --install "<Double Agent>\SCDA-Online" --out ..\local\content\svmap
```

`--lit <folder of earlier packs>` keeps the light and drawn files of those packs and writes only the rest, for a change that
does not touch what is drawn.

Name maps at the end to convert only those. A map takes one to three minutes with ten processes (`--jobs`). `--no-light`
leaves everything evenly lit and takes seconds. Beside each pack lies `<MAP>.report.json` with the counts of what was
drawn, lit, made solid and placed. ffmpeg is optional: with it the terminals' screens show a picture of their film.

| Map | Files | Name |
|---|---|---|
| SCDA_BLKG1 | `01\ind01_VS.sds` | Blackwing |
| SCDA_MOTG4 | `02\ind02_VS.sds` | Motorway 90 |
| SCDA_TERG5 | `03\ind03_VS.sds` | Terminus |
| SCDA_REDG6 | `04\frq01_VS.sds` | Red Diamond |
| SCDA_BOSG2 | `05\frq02_VS.sds` | Boss House |
| SCDA_DWG | `06\shp_VS.sds` | Dawn Waves |
| SCDA_USSG8 | `07\shp02_VS.sds` | USS Wisdom |
| SCDA_SLHG7 | `08\ind04_VS.sds` | Slaughterhouse |
| SCDA_KIN01 | `_Common\KIN01_VS.sds` | Kinshasa |
| SCDA_NSA01 | `_Common\NSA01_VS.sds` | Secret Base |

The *Enhanced SCDA Online 2.2* build carries the same eight places under these names. Its files have the same sizes and
differ in 16 to 144 bytes each. The converter reads the Steam files. Kinshasa
and Secret Base are not in the Steam release. The *SCDA Community Edition* build carries both with their models and
textures, so name its folder with `--install` for those two. Enhanced has a different `KIN01_VS.sds`, which is not used.

## What comes from the game

- **Geometry, materials and collision.** A mesh blocks with its drawn triangles and with its simple shape, each part
  filtered by its material. The simple shape is an addition: the steps of a stair let bodies pass and an undrawn ramp
  carries them, while the landing is a drawn floor only. `m_eCollisionType` does not tell which of the two is needed.
  A simple shape is made of convex bodies, boxes, capsules and balls (`body_shape` in `formats.py`). Many floors, stairs
  and cabins consist of boxes alone.
- **Plants.** Leaves, fronds, ivy, grass and hedges stop nothing. Trunks, pots and soil are solid. The modelled stems of the
  Red District's wall ivy stop nothing either, because they hang in front of windows spies climb through. The Red District marks
  its plants so itself; the other maps use the same plants without the mark (`is_foliage` in `build.py`). A plant whose
  material the original marks as climbable stays solid.
- **Fences.** A surface the original marks as climbable keeps the mark. A spy jumps on it, climbs over the top and lets go
  on the far side. Many fences have a ledge along the top and no `FENCE` edge. There he takes the ledge and climbs on
  from it, if there is room behind. On these maps he also reaches up to 16 uu further over a `FENCE` edge, because the
  fences are up to 10 uu deep. Maps without `"climber": "round"` keep the original's rule for both.
- **Windows and ropes.** The original draws the panes of its breakable windows and the ropes of its zip lines by itself.
  `fittings.py` adds both to the drawn files, also when the light is kept from an earlier build (`--lit`).
- **Lighting.** The files hold no baked light, and the ambient colour of every zone is black. The placed lights are all
  the light there is. The converter evaluates each of them with the program's own formulas, with the pictures that spots
  project and with their shadows. It bakes the sum into vertex colours and adds corners where light changes inside a
  triangle. `lighting.py` lists the formulas and their addresses.
- **What passes a surface.** A material's physics material (`.bpm`) says which bodies it stops. Drawn stairs let pawns
  through to an undrawn ramp. Cables stop bullets only. Some surfaces stop one side only. The pack cannot say that, so
  they stop both.
- **Climbing.** Ledges, pipes, ladders, zip lines and the rest, one for one. The packs also say `"climber": "round"`
  (see "Pipes and ladders").
- **Doors.** A door opens by itself for mercenaries only. A spy walks into a zone the map has for spies, or hacks a panel
  beside the door. It then stays open until a mercenary uses a panel of that door
  ([hack-panels.md](../spec/svmap/1.2/hack-panels.md)). Panels and doors that hear each other's messages form one circuit.
- **Starts, sliding doors, breakable windows and the mercenaries' ammunition**, apart from USS Wisdom (below).
- **Terminals.** Each map has four. They keep their places and become the terminals of Story mode, named after the map's
  own areas.
- **Texts and pictures.** Area names and briefings are read from the installation. The original's loading pictures are dimmed
  under two text panels, so `docs/images/scda-maps` holds one of each map taken in the game (`--svm-smoke=map-pictures`).

## What is chosen here

- **Each terminal's trigger moves to where it can be used.** Double Agent hacks from afar, so a terminal may hang on a wall
  or stand on a machine. The spy here stands 64 units before the trigger, which is 76 above his floor, as in Chaos
  Theory's own maps. `places.stands` puts the trigger so that he has room there. A terminal on top of a machine
  is used from the foot of that machine (Secret Base, Assembly room). The model does not move.
- **A panel's use spot moves out of the wall.** The game walks a spy to an exact spot before a panel. A few panels hang so
  close to a corner that this spot lies partly in the wall, and the spy would never arrive. `places.panel_spots` shifts it
  sideways. The report lists panels without any floor before them. Those hang outside, over a drop, and their door has
  another panel inside.
- **A repair takes no time.** Bots do not repair panels.
- **Three of the four terminals win.** Double Agent has spies carry a file from a terminal back to their insertion point.
  Story mode has nothing like it, so the drop zone is left out. A terminal takes ten seconds at the terminal itself. The
  original hacks from a distance.
- **Disk Hunt.** Double Agent has no disks. Each map gets twelve, on floors a mercenary can walk to, as far apart as
  possible and away from the spawns. They hang on the mission itself, as in Chaos Theory's maps: the game
  counts and activates only those. Bots took five of them in one Hard round on Dawn Waves (2026-12-29).
- **Crawlspaces.** Double Agent marks none: its spies crawl into any low opening. Each pack says so with `bAnywhere`
  ([CRAWLSPACES.md](CRAWLSPACES.md)). Bots need marked ones, so the converter's place finder also looks for
  straight passages between 76 and 103 units high that save a detour, and writes them as `Svm.CrawlSpace`. A pack with
  crawlspaces has format 1.2. A wall across the way out rules a passage out. `MapCrawlSpaceTests` (with `SVM_REACH_MAPS`
  naming the maps) sends the crawling body through every one, both ways. Passages it finds shut are taken out of the
  recipe by hand, so run it again after the place finder.
- **USS Wisdom's mercenaries** start on the deck, with their ammunition. The original starts them in a cabin above it and
  has them jump down 512 units. That hurts a mercenary here, and bots do not do it.
- **One exposure for each zone.** The original adapts to what is on screen. Baked light uses the mean of the zone's lit
  surfaces and never less than the mean of the map, which keeps dim rooms dim.
- **Softer highlights.** The original tone maps every texel. A corner colour is one factor for a whole texture, so it is
  chosen for the texture's brighter texels. Otherwise floors under lamps turn white.
- **Darker than the formulas say.** Measured over 360 views of each map, the first conversions averaged 63 to 104 of 255
  with 1 to 10 % of the picture in shadow. Five of Chaos Theory's own maps average 19 to 35 with 54 to 72 %. `DIM` and
  `PEAK` in `lighting.py` and `FILL` in `build.py` were set by that. Blackwing now averages 28 with 54 % (2026-12-29).
- **A faint fill light** where no lamp reaches. The original leaves such places entirely black, some terminals included.
- **The strategic map** is drawn from the floors people can reach.

Disks, crawlspaces and storeys are in `content/svmbuild/scda/recipes/<MAP>.json`, together with anything written by hand.
To find them again after a change to the collision, convert the maps and run:

```powershell
python -m svmbuild.scda.places ..\local\content\svmap SCDA_DWG
```

Convert the map once more afterwards. The finder leaves these keys as they are, because people write them:

| Key | Meaning |
|---|---|
| `mercenaries`, `ammunition` | places that replace the original's: x, y, z, yaw |
| `avoid` | where a reach test found that somebody cannot get to a disk: x, y, z and optionally a radius |
| `exact` | actors that collide with their triangles, because their simple shape lacks a floor or shuts a ledge the drawn shape leaves free |
| `headroom` | ceiling rims over a stair whose corners between `from` and `to` move by `by` in the collision. The original's bodies are capsules whose round heads slide past a rim. Ours are cylinders and catch on it |
| `openings` | windows people climb through although bars or pieces of glass are drawn across them: boxes with `from` and `to`. Bodies pass the drawn triangles and the capsules that reach into a box. The hull of the wall has the hole already |

## Windows and vents

Double Agent asks "is there room for a spy up there?" with a capsule, a body whose two ends are round. Its room test
(online game, `0x10bdfca0`) runs every sweep through the capsule sweep at `0x109f06c0`. Chaos Theory asks with a box 70
wide and with a cylinder whose ends are flat. The corners and the flat ends catch on window frames, on the rims of round
vents and on sloped roofs, so a spy hung in front of an open hole and could not get in.

On these maps (`"climber": "round"`) the game asks twice. The box goes first, so everything it allows stays as it was.
Where it finds no way, a capsule of the same size asks again (`RoundBody`, `ICollisionWorld.RoundClear`). It only
answers for a crouched spy: pulling himself up, vaulting, climbing over a barrier, hanging and crossing from a pipe to a
ledge.

Climbing straight off a pipe's top keeps the box. The move ends where the pipe says, not where the roof is. With the round
body a spy sank into the roof of Blackwing's cabin and fell into the shut room below.

After a change here, check two things. The bots' rounds show whether spies get stuck somewhere, which no test of single
ledges does. A spy placed where each newly opened ledge leads must find a way on from there.

These are choices made here, not the original's:

- He rises along the wall with a radius of 30 instead of 35, because frames stick out over their ledges.
- He may end up to 8 higher than usual, in steps of 2, to pass the lip of a frame. The action then lifts him that much.
- A sill of about 92 can be climbed with a jump on the spot. He passes the hold's height too fast both on the way up and
  on the way down, so he catches it when he lands and still pushes forward.

- A crouched spy tries a lower step where a whole one (34) meets something. Vents have a lip about 2 high at the mouth and
  a low top, so a whole step put his back against the frame. He could climb into such a vent and not crawl out.

An opening that is shut on one of these maps is therefore a fault of the game first. A box in `openings` is the last
resort, for things drawn across a hole that the original's bodies pass.

A breakable pane is a wall until something breaks it. The packs store a pane the way it stands in the map. The engine must
not turn it by its actor's yaw as well (`CollisionWorld.FacingOf`). It did so until 2027-01-01: 205 panes on eight maps
then let people through and blocked the way a quarter turn off, across their window.

## Pipes and ladders

Chaos Theory's spy climbs as a box 70 units wide. Double Agent's is round. Its pipe movement (online game, `0x10c11d50`)
pushes him aside when he meets an edge, takes him up, and brings him back to the pipe. Double Agent's pipes therefore have
collars, brackets and lips that would stop a box. On these maps only the middle of his body has to be clear. That middle is
2 units wide, which is a choice made here.

Double Agent also ends a pipe up to 40 units above or below the ledge it leads to. Chaos Theory wants both level within 2.
The original's rule is at `0x10c14378` to `0x10c14f22`: the ledge is level within 1.2, at most 40 from the hands in
height, passes the pipe or ends within 10 of it, and lies 6 to 10 or 14 to 18 from the pipe's line. The way across (45
aside, then the hang) is this game's own. Up crosses to such a ledge, and so do left and right. A ledge that a pipe passes
on the way is taken with left or right while the climber is at rest beside it.

More rules for these maps only:

- **Any side.** A pole is taken from every side, not only from the one the map names. It may start 27 above the floor.
- **Round the pole.** Left and right take the climber round it, as in the original (`0x10c139ac` to `0x10c13ab3`). The
  speed is a choice made here. He stops where a wall comes too near.
- **The way off.** At the top, or under something that stops him, Up takes him round to the nearest side with a ledge, a
  floor, a bar or a cable. The original leaves this to left and right.
- **Cables and bars.** One that passes within 8 of the pipe, goes on for more than 70 and leads away behind him is the way
  on (`0x10c13d83` to `0x10c14373` for cables, `0x10c156fc` to `0x10c16b2a` for bars). A cable that comes down to the
  foot of a pipe cannot be climbed from there. The original does not take it either.
- **Along a ledge.** A round body of 20 passes the posts, pipes and frames that stand out of a wall. Ledges that meet
  within 20 count as joined: straight on, round corners and round bends such as the bow of a ship. These numbers are
  choices made here. While he is guided onto the next ledge the keys wait, so turning back there cannot push his hands
  off the end. Ledges that run straight on are held as one long ledge. The server works that line out for itself.
  On a ledge shorter than 72 he hangs in the middle.

Some poles are dead ends in the original too: nothing within its reach leads on from their top. Panes of glass stop a
climber on a ledge until they are broken.

### Door panels

Each side of a door has its own panel, and the one the player stands at is the one he hacks. He walks to the spot in front
of it first. When something blocks that walk he works from where he is, as long as he can reach the panel.

### The sweeps

| Test | What it does | Report in `local/test-results` |
|---|---|---|
| `ClimbSweepTests` | climbs every pipe and ladder with Up held and looks for a way on, also at the ledges it passes; takes every pole from eight sides | `climb` |
| `LedgeSweepTests` | moves along every ledge both ways and names the places where he stops with nothing in the way or loses his hold | `ledges` |
| `HackPanelSweepTests` | uses every door sensor and panel with both sides, then each panel alone from many spots and angles | `panels` |

```powershell
$env:SVM_CONTENT = "$PWD\local\content"; $env:SVM_AUDIO_MUTE = "1"; $env:SVM_REACH_MAPS = "SCDA_BLKG1"
dotnet test tests/OpenScct.Integration.Tests --filter "FullyQualifiedName~ClimbSweepTests|FullyQualifiedName~HackPanelSweepTests"
```

`SVM_CLIMB`, `SVM_LEDGE` and `SVM_PANEL` name single ones. A large map takes 5 to 15 minutes in the ledge sweep.

Three more checks run only when asked, with `SVM_CONTENT` set as above. Each names its switches in its own comment:

- `StairWalkTests` walks both sides up and down the stairs of a map.
- `PlaceWalkTests` walks a player along any points and says what stopped them. Use it for a report from a player.
- `BotRouteProbeTests` plays matches and lists the places where bots get stuck.

## What is missing

- Sounds and music of the maps. The packs name none.
- Light switches. The light is baked, so a switch would do nothing, and none is placed.
- The central panel that hacks all others (ECC), circuit breakers, the generator, drones, laser grids, cameras and
  movement alarms.
- Room below some ledges, where a wall stands too close under them even for the round body.
- Environment and normal maps, moving textures, films (one picture is used), particle effects, animated meshes and
  advertising boards. Lights that flicker or only shine during an alarm keep their first state.
- Shadows of the characters' own lights on the world: the baked light does not change when something moves.

## Checks

`python -m pytest tests/content/test_scda.py` covers the parts that need no game files. With the packs in
`local\content\svmap` and the shared content beside them:

```powershell
$env:SVM_CONTENT = "$PWD\local\content"; $env:SVM_REACH_MAPS = "SCDA_DWG"
dotnet test tests/OpenScct.Game.Tests --filter "FullyQualifiedName~NoSideIsSealedInItsSpawn"
```

It writes which objectives each side's bots reach to `local/test-results/ai/objective-reach.txt`. On 2026-12-29 both
sides reached all four terminals of every map, apart from the Hangar on Terminus, which mercenaries do not walk to.

Bots play them too. In three Hard rounds of two against two on each map (2026-12-29, 24 rounds) the spies hacked 37
terminals and won 5 rounds. In 3 rounds they hacked none. They still get stuck now and then at their insertion points on
Motorway 90, Terminus and Slaughterhouse, and lose time there.
