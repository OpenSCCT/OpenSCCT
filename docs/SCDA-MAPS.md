# Double Agent maps

[Documentation](README.md)

`svmbuild.scda` converts the eight versus maps of *Splinter Cell: Double Agent* from an installed copy into svmap packs.
It only reads the installation. The packs contain game data. They stay on the computer that made them and never go into
this repository.

```powershell
cd content
python -m pip install -r requirements.txt -r requirements-scda.txt
python -m svmbuild.scda --install "<Double Agent>\SCDA-Online" --out ..\local\content\svmap
```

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

The *Enhanced SCDA Online 2.2* build carries the same eight places under these names. Its files have the same sizes and
differ in 16 to 144 bytes each. The converter reads the Steam files. Enhanced also has a ninth file, `KIN01_VS.sds`. It is
not in the Steam copy and is not converted.

## What comes from the game

- **Geometry, materials and collision.** Collision follows each mesh's own setting: its simple shape where it has one,
  else its triangles. A collision type of 0 only says that there is no simple shape.
- **Lighting.** The files hold no baked light, and the ambient colour of every zone is black. The placed lights are all
  the light there is. The converter evaluates each of them with the program's own formulas, with the pictures that spots
  project and with their shadows. It bakes the sum into vertex colours and adds corners where light changes inside a
  triangle. `lighting.py` lists the formulas and their addresses.
- **Climbing.** Ledges, pipes, ladders, zip lines and the rest, one for one.
- **Starts, sliding doors, breakable windows and the mercenaries' ammunition**, apart from USS Wisdom (below).
- **Terminals.** Each map has four. They keep their places and become the terminals of Story mode, named after the map's
  own areas.
- **Texts and pictures.** Area names, briefings and the loading picture are read from the installation.

## What is chosen here

- **Each terminal's trigger moves to where it can be used.** Double Agent hacks from afar, so a terminal may hang on a wall
  or stand on a machine. The spy here stands 64 units before the trigger, which is 76 above his floor, as in Chaos
  Theory's own maps. `places.stands` puts the trigger so that he has room there. The model does not move.
- **Three of the four terminals win.** Double Agent has spies carry a file from a terminal back to their insertion point.
  Story mode has nothing like it, so the drop zone is left out. A terminal takes ten seconds at the terminal itself. The
  original hacks from a distance.
- **Disk Hunt.** Double Agent has no disks. Each map gets twelve, on floors a mercenary can walk to, as far apart as
  possible and away from the spawns. They hang on the mission itself, as in Chaos Theory's maps: the game
  counts and activates only those. Bots took five of them in one Hard round on Dawn Waves (2026-12-29).
- **Crawlspaces.** Double Agent marks none: its spies crawl into any low opening. The converter's place finder looks for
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
| `exact` | actors that collide with their triangles, because their simple shape lacks a floor |

## What is missing

- Sounds and music of the maps. The packs name none.
- Hacked doors, lights that switch, the generator, drones, laser grids and cameras. Doors open to everybody.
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
sides reached all four terminals and all twelve disks of every map.

Bots play them too. In three Hard rounds of two against two on each map (2026-12-29, 24 rounds) the spies hacked 37
terminals and won 5 rounds. In 3 rounds they hacked none. They still get stuck now and then at their insertion points on
Motorway 90, Terminus and Slaughterhouse, and lose time there.
