# AI bots

OpenSCCT adds bots for solo matches and automated tests. They use player inputs and
perceive opponents through sight and hearing. Decisions and pathfinding run locally;
no trained model, GPU or external AI service is required.

For a two-versus-two match with three bots:

**On this page:** [Principles](#principles) · [Navigation](#navigation) · [Behaviour](#behaviour) · [Difficulty](#difficulty) · [Using it](#using-it) · [Deviations and open issues](#deviations-and-open-issues)

```powershell
OpenSCCT.exe -- --svm-play=SteeE --side=spy --bots=3 --difficulty=normal   # a 2v2 with three bots
```

## Principles

- **Server-side controllers on the player input path.** A bot is an `SPlayerController` logged in through the game's
  own `Login` and `PostLogin`, with an `AiViewport` as its player object (a player of the server's machine, never the
  level's local player). Before every world tick the bot writes the same input bytes a human's input layer writes
  (`BT_Up`, `bCrouch`, `bUsing`, `bFire`, `bFireMode`...), the view rotation a mouse would produce, and the exec
  commands a key press runs (`Jump`, `Fire`, `AltFire`, `SelectGadget`, `GadgetQuickChoice`, `SwitchHeadset`,
  `GadTorcheSwitch`). `NativeComputeControlVariables`, the movement states and the combat code then do the rest, so
  every movement and combat rule binds the bots. The view turns no faster than the difficulty's turn rate, and its
  pitch is written signed as a player's is: the rifle's recoil clamps the pitch to +-13000, and a view looking down
  written as an unsigned value was thrown 71 degrees up by every shot.
- **No hidden state.** Sight goes through the bot's own view (rotation, FovAngle), a line of sight, range and the light
  on the target; hearing through the sounds and noises of the level; objectives through what the HUD shows (the merc
  objective radar, and the warning that a door switch is being hacked). The existence of the other players is public (the scoreboard); their
  positions are not read unless perceived. One exception, on purpose: Hard and Expert spies are told where the mercs are
  (see "What the spies are told").
- **Godot-free and deterministic.** [src/OpenScct.Game/AI](../src/OpenScct.Game/AI) follows the simulation rules (no Godot, no banned APIs, seeded
  random streams from the match seed and the bot index, ordered collections where order matters).

## Practice and Visit Map commands

Use these in the console, or prefix them with `!` in chat. Online practice requires the host/admin's session-control
permission (including ordinary players on open dedicated servers). Visit Map accepts them from its local player.
Type `help` for a command overview, `help bots` for bot usage, or `help botweapon` (or another command) for details.
Chat supports `!help`, `!help bots` and `!help <bot command>`, including in Visit Map.

| Command | Effect |
|---|---|
| `addbot <team> [number]` | Spawn bots on that side; number defaults to 1. |
| `kickbot <team> [number]` | Remove the newest bots on that side; number defaults to 1. |
| `kickbot all` | Remove every bot, leaving human players in the round. |
| `placebot <team>` | Spawn one bot on clear floor a short distance ahead, facing you. Fails without adding a bot when blocked. |
| `botstop` | Stop AI input and stand up where possible. Applies to existing bots, respawns and future spawns. Damage and physics still apply. |
| `botresume` | Resume AI for all bots. |
| `bothealth <team\|all> <health>` | Set living bots' current health to 1–10000. Resets on respawn. |
| `botweapon <rifle\|uzi\|shotgun>` | Equip all living **merc bots** with the chosen gun. `rifle` restores their normal weapon. Resets on respawn. |
| `botteam <from> <to> [number]` | Move bots between sides; number defaults to 1. Each respawns as a bot of its new side, with that side's kit. Online it also takes the skill and the play style set for that bot of the new side. |

Teams accept `spy`/`spies`/`0` and `merc`/`mercs`/`mercenary`/`mercenaries`/`1`, ignoring case. Counts are 1–24,
subject to the session's player limit (24 including the player in Visit Map). Merc Deathmatch only accepts mercs.
Online roster edits carry into the next lobby. Stop/resume lasts for the session, across map changes, until resumed
or practice is disabled. These commands are unavailable in ordinary matches and tutorials.

## Layout

| Path | What |
|---|---|
| [src/OpenScct.Game/AI/AiController.cs](../src/OpenScct.Game/AI/AiController.cs) | one bot: perception, memory, the side's brain, turn-rate limited view, stance key |
| [src/OpenScct.Game/AI/AiInput.cs](../src/OpenScct.Game/AI/AiInput.cs) | a tick of input (bytes, view, aim, two commands) and `AiViewport` |
| [src/OpenScct.Game/AI/AiWorld.cs](../src/OpenScct.Game/AI/AiWorld.cs) | per level: graphs, light field, noise board, team boards, HUD warning tap, smoke and torch lists; `AiWorld.Sides.cs`: Merc Deathmatch; `AiWorld.Humans.cs`: what the people of a side go for; `AiWorld.Places.cs`: words for a place |
| [src/OpenScct.Game/AI/AiLightField.cs](../src/OpenScct.Game/AI/AiLightField.cs) | the pawn light level by the renderer's rules (`Lighting/ActorLightRules.cs`): zone ambient, four strongest lights, spot shadow lights and torches, trigger light switches |
| [src/OpenScct.Game/AI/AiPerception.cs](../src/OpenScct.Game/AI/AiPerception.cs), `AiShimmer.cs` | `AiSight`, what shows of a camo suit, `AiNoiseBoard` (MakeNoise hearing and sounds), `AiMemory` |
| [src/OpenScct.Game/AI/AiSearch.cs](../src/OpenScct.Game/AI/AiSearch.cs) | reachable search locations, observed travel direction, visual inspection and teammate assignments |
| [src/OpenScct.Game/AI/NavBuilder.cs](../src/OpenScct.Game/AI/NavBuilder.cs), `NavGraph.cs`, `NavFollower.cs` | navigation from collision and GEs, A*, following with keys |
| [src/OpenScct.Game/AI/DoorAi.cs](../src/OpenScct.Game/AI/DoorAi.cs) | closed doors on a route: wait, hack the door's switch, or shut its edges |
| [src/OpenScct.Game/AI/AiBrain.cs](../src/OpenScct.Game/AI/AiBrain.cs), `SpyAi.cs`, `MercAi.cs` | utility choice and the two sides' goals |
| [src/OpenScct.Game/AI/RouteAi.cs](../src/OpenScct.Game/AI/RouteAi.cs) | a route bot for test rounds (`--svm-route`): walks stops in order on its side's navigation and reports each one reached or where it got stuck; no fighting or gadgets |
| [src/OpenScct.Game/AI/LiftAi.cs](../src/OpenScct.Game/AI/LiftAi.cs), `NavLift.cs`, `NavLifts.cs`, `SwitchPress.cs` | the map's lifts: found when a match starts, added to the graphs as links, called and ridden |
| [src/OpenScct.Game/AI/SpyAi.HackSense.cs](../src/OpenScct.Game/AI/SpyAi.HackSense.cs), `SpyAi.Cloak.cs`, `SpyAi.Hiding.cs`, `SpyAi.Nerve.cs` | a spy's hack against a merc on his way, the camouflage suit, hide spots, the risk he takes |
| [src/OpenScct.Game/AI/SpyAi.Intel.cs](../src/OpenScct.Game/AI/SpyAi.Intel.cs), `SpyAi.Timing.cs`, `SpyAi.Retreat.cs`, `AiWorld.MercWays.cs` | what Hard and Expert spies are told of the mercs, the routes, hacks and retreats planned by it |
| [src/OpenScct.Game/AI/AiSpyPlays.cs](../src/OpenScct.Game/AI/AiSpyPlays.cs), `SpyAi.Plays.cs` | what two spies agree on: a diversion, two hacks at once, a merc out of action |
| [src/OpenScct.Game/AI/Evasion.cs](../src/OpenScct.Game/AI/Evasion.cs), `SpyGadgets.cs` | a spy's play round the motion tracker; its smoke, flash, chaff, heartbeat and sticky cam; `SpyGadgets.Decoys.cs`: its alarm snare, spy bullet, clone and mine hack; `AiController.Marks.cs`: what those tell or make a bot believe |
| [src/OpenScct.Game/AI/MercDefence.cs](../src/OpenScct.Game/AI/MercDefence.cs), `MercAi.Defence.cs`, `MercAi.Traps.cs` | the mercs' defence: objectives shared out in sectors, the patrol and its posts, mines and trackers, the scope |
| [src/OpenScct.Game/AI/TeamAi.cs](../src/OpenScct.Game/AI/TeamAi.cs), `TeamAi.Will.cs`, `TeamAi.Supplies.cs`, `TeamAi.Hoist.cs`, `AiController.Talk.cs` | team play: whether to help at all, revive, heal and unspy a mate, share gadget charges, stand still for a helper, climb on a mate's boost or hoist, offer a boost, tell people what was seen |
| [src/OpenScct.Game/AI/AiRequests.cs](../src/OpenScct.Game/AI/AiRequests.cs), `AiController.Requests.cs`, `TeamAi.Asking.cs`, `AiWorld.Requests.cs`, `SpyAi.Requests.cs` | what a bot asks its side for, the lines, the rests between them, who answers, and the wait at a ledge for two |
| [src/OpenScct.Game/AI/AiDevices.cs](../src/OpenScct.Game/AI/AiDevices.cs) | what the map's switches and computers do, read from their wiring; the ammo crates and health stations |
| [src/OpenScct.Game/AI/AiBrain.Errands.cs](../src/OpenScct.Game/AI/AiBrain.Errands.cs), `MercAi.Errands.cs`, `SpyAi.Errands.cs` | errands: a switch, an ammo crate, a health station, moving a mine |
| [src/OpenScct.Game/AI/AiWorld.Downtime.cs](../src/OpenScct.Game/AI/AiWorld.Downtime.cs), `MercAi.Downtime.cs` | who is up, how long every spy is still away, and what the mercs do meanwhile |
| [src/OpenScct.Game/AI/AiDifficulty.cs](../src/OpenScct.Game/AI/AiDifficulty.cs), `AiK.cs` | presets and constants (decoded ones carry their provenance) |
| [src/OpenScct.Game/AI/AiTraits.cs](../src/OpenScct.Game/AI/AiTraits.cs) | what a host sets for one bot, its text form and its effect on the presets |
| [src/OpenScct.Game/AI/MercAi.Blind.cs](../src/OpenScct.Game/AI/MercAi.Blind.cs), `MercAi.Through.cs`, `AiWorld.WaysIn.cs` | fire at a spy who is suddenly gone, fire through cover, the ways in that mercs mine |
| [src/OpenScct.Bots/ServerBots.cs](../src/OpenScct.Bots/ServerBots.cs) | adds bots to a `ServerHost` (login, per-tick drive) |
| [src/OpenScct.Game/AI/AiEmfView.cs](../src/OpenScct.Game/AI/AiEmfView.cs), `MercAi.Through.cs`, `SpyAi.Emf.cs`, [MapEmfView.cs](../src/OpenScct.Server/Maps/MapEmfView.cs) | what EMF shows through, the look and the burst through cover, the spy's answer |
| [src/OpenScct.Bots/AiNavCache.cs](../src/OpenScct.Bots/AiNavCache.cs), [MapAiLight.cs](../src/OpenScct.Server/Maps/MapAiLight.cs) | graphs per map content hash with a disk cache; lights from `render/lighting.json` |
| [src/OpenScct.TestBots/AiBotMatch.cs](../src/OpenScct.TestBots/AiBotMatch.cs) | a headless bot-versus-bot match with a report |
| [game/Scripts/Play](../game/Scripts/Play) | `--bots=` and `--difficulty=` for offline play |
| [tests/OpenScct.Game.Tests/AI](../tests/OpenScct.Game.Tests/AI) | perception, navigation, following and match tests |

The scripted client bots of `OpenScct.TestBots` (`BotClient`, `SpyBrain`, `MercBrain`, `NavGrid`) are not these bots: they are
network test players for the netcode checks (docs/NETCODE.md, "Bot matches").

## Perception

### Sight (`AiSight.Look`)

1. On screen: body samples inside a rectangular view, with the renderer's 4:3 reference FovAngle and Hor+ at a fixed
   16:9 bot viewport. Pitch and both screen axes count. Inside the difficulty's focus angle a target counts fully;
   outside it (peripheral) range and strength are scaled by the peripheral factor.
2. In range: the difficulty's sight range (thermal: at most 5000 uu, its fade depth).
3. A line: from the eye (location + 60 standing, + 30 crouched) to five body samples (head, chest, feet, shoulders)
   through level geometry and movers; each sample must also be on screen. A prone body's samples follow the body
   along the floor, below its unchanged collision cylinder's centre. The share that is open scales strength. Smoke clouds (a 300 uu
   sphere round each `SSmokeEmitter`) block normal, night and motion vision; thermal sees through at 0.8. EMF draws no
   particles, yet a cloud blocks it for the bots too (a play choice). In EMF the line also passes what that picture
   shows through: see "Seeing and shooting through cover".
4. Lit enough, by vision mode:

| Mode (RendMap) | Shows the target when |
|---|---|
| Normal (5) | strength is `clamp(L / (LightThreshold x (0.5 + d / 1000)), 0, 1)`; dim light accumulates evidence slowly, down to an eighth of what the distance asks for; darker gives none. A running target shows 1.5 times better; within 100 uu on the floor (and 250 uu in all) a dark shape shows anyway |
| Night (34) | as normal with the light boosted: `(L + 1.4 x 30 / 255) x 4` (the mode's boost and post gain) |
| Thermal (36) | always (pawns are hot), strength `1 - d / 5000` |
| Motion (37) | the normal scene is still drawn under the blurred colour pass: ordinary body sight at 0.65 strength, plus the bot's own tracker brackets at full strength (`AiMotionSense`, spec/equipment/motion-tracking.md). A stationary or prone body can therefore be seen without a lock. Fully cloaked spy bodies are hidden, matching the renderer. A lock out of view is only a beep |
| EMF (38) | a spy only with its electronics on (`PawnVision.IsSpyEmfVisible`: weapon out, goggles on, binoculars, spy bullet, cloak, phosphorus); mercs always. Nobody past 2000 uu: the EMF pass fades into its fog from 1500 uu |

A spy whose camo suit is up (`AiSight.IsCloaked`) shows whole to a merc in EMF only, in any light (night
vision, which mercs do not have, draws the body whole as the renderer does); a suit fading in
or out hides him in proportion (`GlassEffect`). The motion pass has nothing of him. The normal view has a shimmer
(`AiShimmer`, below). A touch, a noise and a tracker bracket taken before he cloaked still
count, as they do for a player. No other knowledge path gives him away: a hidden spy is not called out, and a merc has
only the last place he saw him at. Below an eighth of the light his distance asks for a spy is part of the dark, and a
spy who sits still in poor light takes twice as long to make out. Each look feeds a spotting meter
that fills in `SpotSeconds / strength`; at 1 the contact is confirmed and its position known exactly.

**The shimmer of a camo suit** (`AiShimmer`, estimated). The renderer bends the picture behind the suit by up to 10 of 640
pixels close by, less with distance and not at all from 1500 uu. A merc makes something of it within 1100 uu. Its strength
is `0.38 x (1 - d / 1100) x speed x light x view`:

- speed: all of it from 170 uu/s. A spy who stands still keeps 18 %, up to 45 % at arm's length;
- light: on him or on what is 150 uu behind him, whichever is stronger. In the dark there is nothing to bend;
- view: all of it in the middle, a quarter at the edge of what he pays attention to, nothing outside.

Below 0.05 it is no sight at all. It fills the spotting meter as any weak sight does, so with the bot's skill, but only up
to `strength / 0.12`. Below 0.12 it stays something odd: he turns to it, goes nearer, stares for 5 s and then lets that
place be for 20 s. A shimmer where he has just bumped into something is a spy. He aims 1.5 times worse at one.

### Light (`AiLightField`)

The rules the renderer lights pawns with, Godot-free in `OpenScct.Game.Lighting.ActorLightRules`, which the renderer's
`ActorLighting`, `SpotShadowLight` and `WorldLights` call too (docs/RENDERING.md, "Actor lighting", "Dynamic lights",
"Spot shadow lights"). A pawn's term is `min(2, min(2, A + four lights) + spot shadow lights)`, the level its
luminance:

- **A**: the zone ambient of the pawn's zone (m_RefAmbientColor / 255, each channel at most 1; pawns take no
  AmbientGlow). The 2x `ZoneAmbientVertexGain` is for baked static meshes, not actors.
- **Four lights**: the lights kept for run time, `bApplyToInGameLighting` or `bDynamicLight`, with a light type, not
  ESpotShadow (until now the bots took only the in-game ones); own-zone lights only in their zone; ranked by
  `brightness x (1 - d^2 / (R + r)^2)`, suns first, spots outside their cone at 0; each adds
  `k C S(d / R) max(0, N.L)` (k 2, suns 1.75; C the FGetHSV colour; R = 25 (LightRadius + 1); S the smoothstep; the
  spot ramp from phi to theta = 0.05 phi), LE_QuadraticNonIncidence with `1 / (8 d^2 / R^2)`, LE_PointAmbient also
  its attenuated colour whatever the normal. The light type scales the colour at the level's time (pulse, subtle
  pulse, blink; flicker at its mean 0.375, strobe on).
- **Spot shadow lights**: every map LE_ESpotShadow light with brightness above 0 (window and sun projectors,
  searchlight patches) and every other merc torch that is on: `2 C' x attenuation x mix(1, N.L, influence)` inside
  the decoded frustum (apex `p x Range / (1 - p)` behind the light, +-SpotWidth x +-SpotHeight at the range: the torch
  lights 800 x 800 uu at 1500 uu, where the bots read 400 x 400 before), C' the colour scaled so its brightest channel
  is at most 1, the attenuation the linear or late ramp over the depth past the light, and only where the line from
  the light (the torch: the merc's eye) to the pawn is open. Own-zone limits do not apply to actors (as on screen).
  The cookie is taken as 1 (its texture is not on the server).
- **Switches**: every STriggerLight of the map switches the lights of its name (its actor id), as the client's
  `DeviceViews` does; the field follows them each tick (`AiWorld.BeginTick`).

N faces the observer, so a spy lit from behind stays dark to a merc in front. Route costs and hiding spots
(`LevelAround`) count every light as facing and take animated lights at their mean. The lights come from the map's
`render/lighting.json`; a server with only the sim part reads every point as 0.6 (`AiLightField.Unknown`), plus the
torches.

The original has no light meter for its AI to copy: Versus has no bots, `SCamera.CheckPresence` (game 0x10ab5df0)
detects by cone, range and an open line with no light test, and `Pawn.Visibility` / `bLightingVisibility` are only
read by `MakeNoise` (Visibility below 2 scales loudness by 0.3); no decoded native sets them from the lighting. The screen
is the only judge of how lit a spy is, so the bots read the screen's rules.

### Hearing (`AiNoiseBoard`)

- **MakeNoise**, decoded in [spec/native/make-noise.md](../spec/native/make-noise.md): server only, needs an Instigator, dampened by its
  `SoundDampening` when it made the noise, x 0.3 when its `Visibility` is below 2; `CheckNoiseHearing` keeps two noise
  slots per instigator and drops repeats within 0.2 s and 50 uu that are not louder than 1 / 0.9. The native has no
  distance test (the original delivers `HearNoise`, which no SBase controller implements); bots hear a noise within
  `HearingThreshold x sqrt(Loudness)` (2800 uu at loudness 1, the Pawn default), halved through walls, scaled by the
  difficulty. `Actor.MakeNoise` now runs the decoded part and hands the noise to the level's `INoiseHearing` (none
  outside bot matches, so nothing changes for players).
- **Sounds**: every `PlaySound` event of the last tick, as a player's audio plays it (spec/native/audio.md): radius 80
  for 0, full volume within the radius and `R / (R + 0.5 (d - R))` beyond, halved through walls; heard above the
  difficulty's threshold. The crouched and walking footsteps resolve to no sound in the original and are not heard;
  running steps, gear, landings, gunfire, doors and gadgets are.
- No sound counts louder than 1, as in the game. The faintest sound that is still heard has a loudness of 0.18 on Normal,
  0.15 on Hard and 0.13 on Expert. Until 2026-12-29 it was 0.12, 0.08 and 0.05, and mercs heard a running spy through
  half the map.
- Reports of an enemy at least 0.4 s apart tell which way he walks (`AiContact.Drift`).
- A heard noise gives a blurred position (the farther and fainter, the vaguer) and a confidence up to 0.85; noises of
  the bot's own side are ignored.

### Signs (`AiController.Signs.cs`)

Two things show a merc that a spy is there without showing the spy. Both go through his own view: the field of view,
an open line and no smoke between.

- **Dust from a thin ceiling.** A spy who runs over a fake ceiling shakes dust out of it with each step. A merc who has
  the puff in view within 1800 uu notices it by skill (25% of the puffs on Easy, 90% on Expert). He looks up at it,
  takes the place for the spy's and follows the next puffs. He may shoot through the tile there as he does after a
  noise. EMF and thermal vision do not show the dust.
- **The shocker's laser.** The merc sees the red dot up to 1500 uu away, or the laser on himself when the spy's side
  is in his view. He does not look at it or for its owner. For a few seconds he takes a little less time to notice a spy
  camera (`CameraReactionTime`, `LaserAlert`). That is all it does.

A sign never confirms a contact. It is reported as `AiContactSource.Sign`, so the merc goes to look.

### Memory and team

`AiMemory` keeps one contact per enemy: position, time, velocity, confidence (halving every `MemoryHalfLife` seconds
without news) and the spotting meter. Confirmed sightings are called out on the team board. Teammates hear them later
and trust them less the lower their teamwork is. Mercs see terminals being hacked as the HUD's objective radar shows
them (the trigger's replicated `bTriggering`). The other messages of the HUD repeat what those markers show. Two do
not: the warning that a door switch is being hacked, which `AiObjectiveTap` hands to the bots, and the map's alarms
(see "Alarms").

News only adds to what a bot knows. A shape made out faintly, or a weak noise, does not wipe out a sure sighting of the
same enemy. It does not inherit that certainty for a new place either: a report far from the known spot counts with its
own confidence.

Direct confirmed sight also stores an immutable `AiObservedPose`: position, velocity, facing, stance and visible
combat state. Remembered grabs, drops, evasion, gadget aim and finishing approaches use these observations rather
than following a hidden enemy's live transform. A tracker bracket supplies a position, not hidden posture or health.
Contacts and team callouts expire by time, without polling an unseen enemy's health. Repeated or older callouts cannot
refresh confidence or rewind newer evidence. Missing pawns are marked unseen at the end of every sight scan.

A brief loss of sight preserves recognition for 1.5 s and the original reaction start for gaps below 0.5 s. A merc
inspects an unconfirmed visible shape before attacking, rather than turning away or walking through it while its
spotting meter fills. When approaching a downed spy it watches the remembered prone body instead of the standing
collision centre, and uses normal vision and the torch when appropriate.

A merc of any skill, where the rules allow EMF, looks through it for 2.2 s when a spy he had confirmed
within 4 s is gone from a place in open view, and every 7 to 12 s at the end of a search that shows nothing. He keeps
it while it shows somebody, and does not throw a grenade at the empty place first. On his way through a search he also
looks when see-through cover hides the place he is after, or when he has just heard somebody in a lit place in plain
view and nobody is to be seen there.

A merc whose walk is stopped by a spy he does not see stops and looks at the spot for 2 s (`MercAi.Feel`). When he
bumps into him there again within 8 s he takes the way for blocked: he drops the contact, his routes go round the spot
for 20 s and his next post is away from it. Before this, a merc whose post was where a cloaked spy sat pushed against
him until his time at the post was over, up to half a minute.

**Feeling for a spy who may be there** (`MercAi.Probe.cs`). For 7 s after a bump, a shimmer, a noise in plain view
within 450 uu with nobody there, or a spy who vanished, the merc may try the place: a spin or an elbow within 125 uu, else
one short burst. There are three chances at most, 1.6 to 4 s apart, and each is a roll:

| | Chance |
|---|---|
| Swing | 0.6 x MeleeUse, more or less by Aggression, and 0.35 more after a bump. None at Close combat 0 |
| Burst | 0.4 x the will to fire blind, more or less by Aggression. None at Blind fire 0 |

He may also run the laser over it, by his gadget sense. The swing lands up to 70 uu beside the place, or 15 uu after a
bump or at a shimmer. All of it goes to the place he felt, heard or saw, never to where the spy is. Moves the host has
switched off are left out.

### Seeing and shooting through cover

`AiEmfView.cs`, `MercAi.Through.cs`, `SpyAi.Emf.cs`; the map's part is read by `MapEmfView.cs` in OpenScct.Server.

**What EMF shows through** is what the renderer draws (docs/RENDERING.md, vision modes). An actor with `EMFOpacity` 0 is
not drawn. Below 0.99 it is blended over what is behind it by that share. From 0.99 up it is solid. Movers and game
objects carry the value; still scenery has it in `render/world.glb`, matched to its collider by the collision data's CSRC
chunk. A translucent material hides half of that (estimated: the glass textures average an alpha near 0.45). BSP walls
are always solid. `AiWorld.EmfThrough` multiplies what each thing leaves; below a tenth nothing is made out. So a wood
crate of the Bank (0.8) shows a glowing spy faintly, and two in a row hide him. The strength of a look falls with it.
The rules of the mode stay: a spy with his electronics off does not show, and a host who forbids EMF has none. A server
without the render part, or a map converted without the CSRC chunk, treats still scenery as solid.

**The look.** When the place a contact was at within 8 s, or the place the search has come to, is behind such
cover within 1500 uu, the merc stops, turns to it, puts EMF on and watches it for the 2.2 s of a sweep
(`EmfWouldShow`). The usual 5 to 10 s pass before the next.

**What a bullet passes** (`ThroughShot.Reaches`) is asked of the shot's own trace: actors with `bBulletGoTru` (curtains,
grilles, fences, the factory's windows) and one fake ceiling panel. A breakable object with at most 60 hit points counts
as passed when bullets open it. Everything else stops the bullet. No blind burst is fired where it would meet an
objective's device or something that blows up, up to 700 uu behind the spy. A team mate in that line holds it as well.

**The burst.** A merc who saw a spy within 2.5 s, or heard or was told of one within 1.5 s, and has him behind such cover
within 1800 uu, may shoot at that place. He aims at the body he last saw or the place he heard, never at where the spy is
now. One roll per contact holds for 4 s:

| | Easy | Normal | Hard | Expert |
|---|---|---|---|---|
| Shoots | 10 % | 35 % | 70 % | 95 % |
| Bursts | 1 | 2 | 3 | 4 |

He waits for his reaction time, has the aim error of a target just acquired and stands while he fires. A merc still
setting up his mines does this for a spy he saw, not for a noise. A spy he sees in EMF through cover that bullets pass is
an ordinary target; when the cover stops them he walks to a clear spot as for any other.

**When the spy is suddenly gone** (`MercAi.Blind.cs`). A spy cloaks or switches off what showed them in EMF. The merc
had them in his sights up to 0.35 s ago. He does not let go of the trigger in that instant. He works from the place and the
speed he last saw, never from where the spy is:

- *Vanished in plain view.* He fires at that place and along the way the spy was going. He expects the
  spy to slow down and to stop at walls. How far he follows that way, how close his shots stay and how long he goes on all come from his
  LeadFactor, so from his aim. The best follow it fully, start 1.2 degrees off and fire for about 2.4 s. The worst stay near
  the last place, start 9 degrees off, spread by 9 degrees more a second and stop after about 0.8 s. This holds for any
  spy he had made out, not only one he was already fighting. Close by and on the same floor he may run the place down or
  strike there instead, by MeleeUse and Aggression. He does not with much Caution or on his last life. At a spy on
  another level, or farther off than a charge reaches, the grenade does not wait for the EMF look.
- *Lost through cover that bullets pass* (thin ceilings, grilles). One roll decides whether he goes on wildly: 35, 50, 65 or
  80 % by skill, a little more for an aggressive one. Wild fire lasts 0.6 to 1.6 s. Its spread grows by 7 degrees a second.
- *Otherwise* his finger comes off the trigger after 0.7 to 1.1 of his reaction time (0.12 to 0.6 s).

A spy whose way led behind a corner has not vanished. That is the second or third case. A noise or a call that comes in
meanwhile moves his aim there. He stops for smoke, a team mate in the line, something that must not be shot at, an empty
magazine and any spy he does see. The EMF sweep and the search follow as before.

**Spies.** A spy who sees a merc with the EMF glow facing him within 2000 uu, nothing solid between, turns his goggles off
(`WatchedInEmf`).

### Searching after a lost contact (`AiSearch`)

Search locations spread from the last observed position through the side's navigation graph. The uncertainty radius
grows with elapsed time (250 to 1200 uu), with the last observed velocity a directional prior and travel distance a
cost. Each expansion visits at most 4096 graph entries and retains at most 32 spaced locations. Failed route choices
are limited to one per 0.4 s; the normal follower still handles doors and blocked edges.

Looking at a location supplies negative evidence only through the bot's view, clear geometry, smoke, range and
lighting, using the same spotting time. EMF cannot rule out an unarmed spy. Inspected places and failed approaches
are remembered for that search. Team assignments prefer separate areas and expire after 2 s without renewal.

Search duration is 5/10/14/18 s for Easy/Normal/Hard/Expert. Exhaustion discounts confidence once, rather than every
frame, and a fresh report at the same location must wait 3 s before another search. Repeated callouts cannot keep
restarting the deadline. A displaced observation can start a new search immediately. Reports include search plans
and visual inspections. These are bounded heuristic beliefs; learned policies and human imitation remain future work.

## Navigation

`NavBuilder.Build(collision, min, max, profile, GEs, activationMask)`:

- **Floors**: a pawn-width support probe traced down each column of a 32 uu grid, walkable at normal Z >= MINFLOORZ
  0.7. This finds the highest stair tread under the body; a separate centre probe rejects unsupported gaps. Body fit
  uses movement's collision shape, and queries use a pawn source so decorative meshes that do not block players
  cannot cut off a route. Nodes are flagged standing when the standing body fits too. After a surface, sampling
  clears the same pawn-width footprint before descending again; this prevents overlapping ledge and stair probes
  from producing repeated floors inside the same solid. Clearance steps cannot skip a usable crouch-height gap.
  A passage narrower than the body plus one cell (a 96 uu doorway, a 93 uu stair lane; MoonD's spy station) can lie
  between the columns so that no column centre fits in it: the pawn-width probe clips a jamb all the way down and
  never sees the floor. A column whose footprint was blocked by something as tall as a crouched body, or whose floor
  the body does not fit, is sampled again 6 and 12 uu from its centre (the four axes, and the diagonals at 6) and
  takes the floors found there that it lacks; the node stands at the middle of the free run and keeps its column.
- **Walk and crouch edges** to the eight neighbours a swept body reaches with at most MAXSTEPHEIGHT 34 up, standing when
  both ends and the sweep fit a standing pawn, crouched otherwise (vents and crawl spaces; a crouched merc is 136 tall
  and fits fewer of them). A small step can leave a gap of two or three sampled cells because the lower cylinder
  overlaps its riser. Short connections across those gaps require continuous walkable floor at half-cell intervals
  and a clear body sweep, including equal-height endpoints around thresholds; they never bridge unsupported holes.
  Narrow stairs may span several treads between grid columns; each half-cell transition must remain within
  MAXSTEPHEIGHT, with support under the centre as well as the footprint. Immediate neighbours are connected first;
  longer edges are omitted only when a standing walk chain through the exact intermediate columns already reaches
  the target. Crouched chains still allow a faster standing shortcut. A shifted node is also reached by a sidestep
  at either end of the edge when the straight sweep grazes a jamb. `NavGraph.FormatVersion` (18) rebuilds older graphs.
- **Drops**: one way, up to three cells out, cleared all the way down; spies to 700 uu (a few points of damage past
  Fell_MinHeightForDmg 600), mercs to 400 (their damage starts at 450); deeper than the damage height costs extra.
  The landing floor must go on for two cells past the landing node in the direction of the drop: a narrow shelf over
  a deeper drop catches a walker by the arms or lets it fall on past, so it is no landing.
- **Traversal links**: ladders (LADDER) for both sides, up from the grab spot 35 uu out on the climber's side to the
  floor beyond the top, and down from the floor 72 uu back from the top. For spies also: ledges (LG) whose lip is 215
  to 320 uu above a floor with a wall under it, one link every 35 uu along the lip; vertical pipes (PIPE) from 100 uu
  out on the climber's side to the floor 60 to 120 uu beyond the top; zip lines (ZL) from a run-up 250 to 330 uu under
  the line near its high end to the floor under the low end; horizontal pipes (HOH) 190 to 360 uu above a floor, from
  80 uu in from one end (walked into along the bar, then a jump straight up), hand over hand to the far end and a
  drop; fences (FENCE) from the floor on one side, up, over the top and down to the floor on the other, one
  link every 96 uu along the fence. Only GEs active under the level's activation mask at the start take part. No running jump is planned whose run-up
or flight passes within a body's reach of a ladder: the pawn takes hold of it (a jump across a hatch with a ladder in
it sent the bot back down the ladder it had just climbed). Poles get no links
  (no pole states, and no converted map has a POLE GE). Short jumps between floors, a spy's hop over a low rail, and the
  chains pipe to bar, bar to zip line and pipe to bar to zip line are links too (`NavBuilder.Jumps.cs`,
  `NavBuilder.Chains.cs`). Wall jumps, splits and back-to-wall gaps are not planned: they come from geometry, not GEs.

Graphs are cached per map (name, sim hash, activation mask) and profile: in memory for the process and on disk
(`%LOCALAPPDATA%/SVM/ai-nav`, or `SVM_AI_NAV_CACHE`; empty disables it), never in the checkout. Cold builds take longer
than loading cached graphs. Options > General > Disk space shows their size and clears them. Local play prints `SVM_PLAY load seconds=... nav` progress for each side, including whether
the graph was built or cached and its node/edge counts, so startup work is visible before the match begins.
Node light levels (`ApplyLight`) let a route weigh the
dark: the stealth cost is `cost x (1 + 3 stealth x light)`, plus a danger cost near believed enemies.

Doors are planned as open. `DoorAi` (from `AiBrain.MoveTo`) looks about 220 uu along the route for a closed mover. It
waits for one that is opening and leaves bump-opened or trigger-opened doors to the walk.
A door opened by a switch the
bot's side can use, on its side of the door (a hack panel such as Cinema's), it opens as a player would: walk to the
use spot, hold Use until the menu opens, select the switch with S, let go, and keep off the keys through the hack.
Switch lookup follows active `SMagicEvent` relay groups as well as direct events. Accepted delayed events (including
a teammate's press) are waited for without another press; actual switch reuse locks are also waited out. Aquarius's
interior waterproof-door button queues a single toggle after 10 seconds, rather than requiring repeated clicks.
An `SAlarm` between the switch and the door is followed too. Schermerhorn's two buttons share one that moves the grates only
when it is raised anew, so `PressesToOpen` counts the presses needed (up to three) and the bot stays at the button for them.
A switch past the plane of the door is taken only when the
walk to it does not go through the door: the corridor behind those grates bends round.
Both spies and mercs use it. Plain buttons with an obstructed authored use spot can be approached from a reachable
point inside their interaction volume, without routing through a closed door to get there.
Clearance is checked across the original blocked passage: Aquarius's lowered key 1 blocks it, and raised key 0 opens it.
A door nobody on the side can open, or one whose hack failed twice, is shut. A walker that sticks twice within 128 uu and
20 s does the same: the walk edges across a line in front of it (160 uu each way along a door's face, 64 otherwise)
are left out of the side's plans for 60 s, so later plans, even for a new goal, go another way.

#### Doors with a sensor

`SensorDoors` reads every door that an `SPresenceTrigger` or a `Trigger` opens, directly or through relays, once per
side. It takes the class the sensor notices, the reach of its cylinder and the two faces of the door. A face opens to a
side when a body of that side can stand in one of its sensors before that face.

- Many doors open one way. Aquarius's five service doors have the mercenaries' sensor on the door and the spies'
  110 uu out on one side. A spy gets out through them and not in.
- The edges into a shut face are left out of the side's plans, the ones from an opening face are not. Such a door costs
  about 1 s in a plan.
- A sensor beside the way is stepped into first (`DoorAi`, `Phase.Sensor`).
- **A door that somebody else opened** is a way for as long as it stands open. A bot knows the map, so it needs no line
  of sight. What counts is whether its run gets there before the door shuts (`TimeLeft`), as far as 6 s away. The route
  is then looked for again. A door that stays open, or has stood open for 10 s, is open to everybody's plans.
  Such a door is news once. It is not looked at again until it has been out of the question for 20 s: a spy on OrphE's
  ladder at (-1216, 1433) had the door within reach at the top and not at the bottom, and turned round at both ends.
- A door is asked for from the side the bot stands on. A keypad on one face leaves the way from the other face shut.
- With a mate at the door's switch the bot waits for him instead of pressing as well (`Phase.Queue`).
- A jump through a door is shut together with the door.
- Without a whole way the bot walks to the reachable place nearest to its goal, and goes on when a door opens.

#### Ways that break open

The stored graphs take every breakable object as solid. On Factory that hid six of the eight objectives from the bots
behind boarded windows and wooden doors, so every spy went for the same one. `NavOpenings` adds the missing ways when a
match starts, in memory only: stored and downloaded graphs keep their format and stay valid. An object counts when it
can be damaged, leaves the way free at 100 % damage and does not come back. Each way passes the graph builder's own
tests with these objects taken away, and is left out where the graph already has a way of 1200 uu or less.

- Spies get the hops over the sill of a boarded window. Their Shocker breaks the boards (`SDTStickyShocker`).
- Mercs get the walk through a wooden door. Their rifle breaks it (`SDTBase`). The same way is shut for spies until a
  merc has shot the door away.
- `AiBrain.BreakOpen` does the work: about 330 uu before such a way the bot stops, fires at what it sees of the
  boards, and walks on when the last one is gone. After 9 s without success the way is left out like any failed link.
- Followers that do not shoot (team orders, course runners) treat these ways as walls (`NavFollower.BreaksBoards`).

Walls that a map event breaks are ways as well (`NavBuilder.Events.cs`): the object swaps its mesh for a broken one, such
as the wall that Factory's digger goes through. The search swaps the wall's colliders for a moment and looks for walks of
up to 10 cells over the rubble. These ways are shut for both sides until the wall has fallen. The matches of a map share
what the first one found.

Three of Factory's terminals still have no route: the offices lie 511 uu above the floor, which takes two spies and a
co-op boost. No merc gets there.

#### Short climbs

`NavHops` adds the climbs that the stored graphs lack when a graph is taken from the cache, in memory only. On nine
retail maps the spies' way out of their spawn is one of them (Deftech, the snow versions of Orphanage and Shadow, Sancta,
Terminus), so both spies stood there for the whole match. Only a climb that opens a part of the map with 80 nodes or
more is added. All of them are tested with the builder's rules (`NavBuilder.Hops.cs`):

- **Hops** (`NavEdgeKind.HopUp`) onto a floor too high to walk up. The bot stands against the side, jumps and keeps
  forward held. That takes a spy 116 uu up and a merc 78. With an LG on the edge a spy gets up to 326: by the feet to 88,
  by the waist or the arms above. An edge hardly wider than the body, such as the mouth of Bank's vault duct, is climbed
  at its middle.
- **Vaults** over rails with a floor behind them that lies lower, as far as the planned drop. Each one passes the room
  test of the game's own `CheckBarrier` (`NavBuilder.Vaults`). Vaults of stored graphs that fail it are left out.
- **Fences** shorter than 230 uu, which the builder's end margin left out. Deftech's gate has two of 220 uu.
- **Zip lines** taken where they pass over a roof or a walkway, when the upper end itself is out of reach.

`ObjectiveReachTests` is the permanent check. It writes every objective a side cannot reach, per map and mode, to
`local/test-results/ai/objective-reach.txt`, and fails when a side reaches none of a mode. `SVM_REACH_MAPS=all` looks at
every converted map.

#### Changing the route on the way

- `AiWorld.WayCost` adds the state of the map to every plan: 3000 uu per node in a running hazard, about 1 s for a shut
  door that opens by itself, about 5 s for one with a switch.
- Every 0.5 s a walker compares the next 40 steps with what they cost when they were planned (`AiBrain.Danger.cs`). When
  500 uu have been added for 1.5 s, another route is searched. A route is kept for 3 s at least.
- The old path is walked until the new one is found. The same holds for a goal that moved less than 600 uu.
- Standing in one place for 3 s counts as stuck even when the goal keeps moving. For a spy who runs and does not move at
  all it is 0.7 s, also on the way to the foot of a climb. A spy who ends up on another floor than his way (a missed hop,
  a fall, a blow) plans again at once. A side step round a teammate that meets a wall goes to the other side. Places avoided are forgotten after 60 s.
  Earlier troubles no longer count once the walker is 300 uu further. After 6 plans in a row, or 20 for one goal, he gives up.
- A door's switch is looked for with one sweep of 3000 uu and a few searches. It waits a tick when the budget is spent.

#### Giving way (`NavFollower.GiveWay.cs`)

- Two bots of a side stuck against each other: the one with room behind him steps back, up to 330 uu for 3.5 s. With
  room behind both it is the later one in the level's list.
- Held at one place of a fence he goes the other way for 4 s. On a bar that leads nowhere he lets go over a floor within
  a safe drop.

#### Lifts

`NavLift.Find` looks for cabins when a match starts: every `SLift`, and every plain `Mover` that a switch toggles between
two heights 130 uu or more apart and that has a floor a body can stand on. It finds the place in the cabin, up to two
landings per floor and the switches. `NavLifts` adds a link (`NavEdgeKind.Lift`) for every pair of floors the side can
call the cabin to and send it from. The stored graphs stay as they are. The cost is the time a rider can expect: half a
trip of waiting, the doors, the press and the ride, in uu of a run. So a bot takes a lift only where it is quicker or the
only way. Nobody plans through a shaft: the graph does not know the cabin, and it could come down on him.

`LiftAi` rides. The bot walks to the landing, presses the call switch if the cabin is away and waits clear of the doors.
Then it steps in, holds the switch up to 2.5 s for a mate who is about to follow, presses it, stands still and steps out.
It gives the lift up for a minute when the cabin does not come, does not go or stays blocked. A door in front of the
landing is opened with its own switch. When the side has none the lift is out of use until that door moves: the
mercs' lifts of Bank and Orphanage open with an event of the round. A bot that a fight drew into a cabin steps out first.

TSP20 has lift doors and no cabin that moves. The two `SLift`s of VertE have all their floors at one height. Neither can
be ridden. `LiftAiTests` stages both kinds; `LiftRideTests` rides every lift of twelve real maps.

An automatic ladder grab or a route change halfway along a ladder is recovered before replanning: climb toward the
goal's height, then plan again from a floor. A missing floor node in midair must not strand the controller on a rung.
Fence grabs and top crossings are likewise recovered before floor planning. The brain finishes an active traversal
before choosing a new tactical goal, so a decision cannot discard the climb halfway up a spawn fence.

When a complete route is unavailable, the follower can advance to the closest reachable point in the graph. It
reports failure there, rather than arrival or steering across the missing connection, so the brain can choose
another route or objective instead of remaining motionless at spawn.

`NavFollower` plays a path with keys: it faces the next waypoint and holds forward, passes waypoints early when the
next is in a clear straight line, crouches for crawl edges, stands and walks (not runs) off ledges for drops and lets
the keys go while falling, waits up to 4 s while a teammate is under the landing spot or under the edge (a body
falling on a pawn drop-attacks it), then plans another way down without the ground near him (or gives the goal up),
and plays each link
as the recorded moves do (docs/spikes/R4-traversal.md): run at the wall, stop, jump, hold forward to pull up; walk into
a pipe and hold forward; face down a zip line, wait out the 2 s special-move cooldown, run 0.2 s, jump, ride. A pawn
caught hanging from a ledge it did not plan climbs when the next waypoint is on top and lets go otherwise (back on the
stick, which OnLedge reads; the crouch key too). A pawn standing in the way (cylinders less than 40 uu apart along
the walk, overlapping its width) is stepped round with a side step away from his side, chosen once per pawn, for up
to 3 s; a waypoint he stands on is passed. A walker that makes no progress wiggles free (forward, a side step, a jump,
the jump left out within 90 uu of another pawn: it landed on his head), then plans around the place; a link that
fails is left out of the side's plans for 60 s. On a level with conveyors the planner weighs each walk by the belt
under it (quicker with it, slower against it, all but shut against a belt faster than a bot runs) as the belts run
when it plans, and on a belt the follower aims so its walk and the belt together head for the waypoint
(`NavConveyors`, [conveyors](../spec/additions/conveyors.md#bots)).

## Behaviour

A utility choice every decision period (the difficulty's), with noise and a bonus for the current goal.

| Spy goal | When | What |
|---|---|---|
| Hack | a terminal is left | the cheapest terminal (distance plus known danger, teammates' claims pushed back); sneak there crouched (silent) by a dark route, or run when no merc is about; stand still, hold Use until the menu opens, release; wait while the terminal states hack |
| Evade | a merc it sees faces it while it is lit, it was hurt, it is hunted (see "Hunted"), a frag lies near, or it left a hack in time | run to the best spot within 900 uu (see "Hiding"; gadgets: see "Spy gadgets") |
| Divert | the other spy waits at a guarded objective | show himself to the guard from 900 to 2100 uu for up to 3 s, then evade (see "Two spies together") |
| Hide | a merc nearby looks elsewhere and the spy is in the dark | crouch, freeze and watch, up to 5 s at a time |
| Shock | a merc within 550 uu facing the spy, any merc within 350 uu, one facing it at mid range while it is exposed, or one near the target terminal; the spy has the pistol and 15 energy; gadget use rolls for it | tap the fire-mode key (the evasion's silent long press unless the merc is closing in), wait for the armed stance (Fire is ignored during the draw), aim at the chest after the reaction time, Fire; one more shot on a miss; then the holster; the 4.5 s after a hit favour the hack. A hit from a merc beyond 550 uu breaks the shock off |
| Grab | a merc seen in the last 1.5 s, on the spy's floor, turned away, alone (no other merc known within 1200 uu), not shocked in the last 5.5 s, and the spy in the dark or the merc near the target terminal or within 500 uu; decided once for each merc met. A blinded merc within 600 uu may be walked round | creep to a spot behind him (his yaw + 1200), walk the last steps standing, press Use when the controller's grab test passes; in the hold release Use and press it again (neck break), Fire (knock-out) after three tries |
| Drop | a merc standing still 120 to 650 uu below, on the landing of a drop edge of the spy's graph near the spy, not facing it, without sticky skin; decided once for each merc met | walk to the top of that drop, stand, walk off toward him, steer at him in the air (the drop attack knocks him down); a spy hanging from a ledge right above a merc lets go onto him |

The walk up to a grab or a drop is kept until he turns, is lost or gets away, or until 5 s pass without gaining on him.
A hit breaks it off, and so does another merc with his eyes on the spy. A merc not seen for 8 s, or watched for 15 s, is
a new opportunity with a new roll.

A drawn shocker with no shock under way (a goal or team goal took over, a roll with the fire-mode key) is holstered
with one fire-mode tap at least a second apart; the gadget layer's sequences (heartbeat, aimed throw, cam) own the key
while they run. Spies roll (the roll key, unarmed, running) to dodge while evading or when seen or hurt on the way to a
terminal, and to go faster with no merc about, only along a straight open stretch of the route at least 450 (dodge) or
650 uu (speed) long, the view and the body lined up.

Spies switch night vision on in the dark and off in the light, and thermal near smoke.

Spies remember visible laser emitters and security cameras, penalize routes through their active coverage, and
use the normal shocker draw/aim/fire sequence to disable security blocking their route. They retain the selected
security target while turning and drawing, correct their aim against the pistol's actual muzzle ray, and keep
gadget/evasion inputs from interrupting the shot. Alarm-locked terminals
are excluded. Objective selection includes reachable disk pickups and bomb sites with a carried bomb gadget;
the normal interaction menu performs pickup/planting. Failed or stalled objectives receive a temporary cooldown
so another terminal, disk, or bomb site can be attempted. A spy who evades, was hit in the last 3 s, or has 35 health or
less with mercs about does not stop for a camera or a beam. Short of energy he waits outside the coverage with his hands
free. He remembers cameras and beams for the whole match, and the mercs' traps for one life. Terminal approach heights come from a support trace
at the actual interaction point, and off-grid route endpoints require a clear final walking segment.

**Beams and the terminals behind them.** On KrauE, MounE, OrphE and PolaE a broken beam or a motion sensor raises an alarm
(`SAlarm.ObjectiveTriggersToLock`) that locks the terminals of its sector for about 30 s and calls the mercs. So a spy:

- knows those beams and sensors from the start of the match, as he knows the terminals (stealth 0.3 and up;
  one that is not there in every match he has to see first). All other beams and cameras he learns by sight. A motion sensor
  whose alarm locks nothing is ignored: minding those cost the spies most of their wins on CineE;
- gives up on a beam because of a merc only if that merc could see him now and the pistol is not out yet. A merc behind a wall
  is no reason to walk into the beam;
- aims at the edge of the emitter on the side of its beam when a door frame covers its middle. Where even that cannot be
  hit he takes up to 240 uu to a place with a shot, outside every coverage;
- stops farther away, up to 400 uu, from a beam that comes from high up, since the pistol does not aim straight up. He
  does not run up to a beam whose emitter is not in sight yet;
- tries such a beam again after 5 s, any other after 15 s;
- turns away from a terminal that gets locked before the hack began.

A higher route cost for these beams was tried and made things worse: the detours led past the mercs. Some emitters stay out of
the pistol's reach, such as the pair behind a door leaf on PolaE. Chaff takes those out. Without any left the alarm is
still raised.

**Chaff against beams** (`SpySecurity.Chaff.cs`, `SpyGadgets.Chaff.cs`). A burst locks every beam, motion sensor and laser
mine whose emitter is within 300 uu, needs no line to it and costs no energy. Beams and sensors stay locked for 30 s, mines
for 10 s. A spy with chaff in his kit uses it in two ways:

- **Dropped at the feet** (the quick launch) when the coverage is up to 180 to 400 uu ahead and the burst would reach the
  emitter from here or from a few steps on. He runs on if the beam is far enough away for the burst to come first. Otherwise
  he stands until it has, and the burst is counted from where he stands. Emitters within 100 uu of each other have to be
  in reach together: OrphE has two one above the other, and a burst that took only one let the other lock the flags. He
  always takes it when the pistol is the wrong tool: a merc could see him aim, the energy is
  short, there is no shot, two emitters stand together, or it is a laser mine. In all other cases he takes it by a roll of
  0.6 times his gadget skill, and keeps the last charge. Running from a merc he drops one on the run.
- **Fired from the gun** at the first beam 450 to 1500 uu along his route, with no merc who could see him. The fuse burns
  3 s, so it has burst when he gets there. If not, he waits 90 uu before the beam. The flight and its bounces are worked out
  beforehand, and he fires only if the grenade comes to rest within 275 uu of the emitter. The chance is 0.4 times his
  gadget skill where a dropped one would do, 0.9 where the emitter is out of its reach.

Each throw is in the bot's record (`chaff dropped`, `chaff fired`, `chaff missed`), and so is the reason a spy gives up on
a beam (`given up`).

| Merc goal | When | What |
|---|---|---|
| Defuse | an active planted bomb that is his to see to. It comes before everything else (see "A planted bomb") | go for it and shoot it from the first place that has a line of fire, run into it with an empty rifle, or remove it by hand |
| Finish | a spy it saw go down (lying, in sight or seen lying in the last 7 s; also one he had in sight within 2 s of the fall and within 700 uu, with the fall inside his view, where the floor is too dark to make the body out: he goes there with the torch). A spy on his feet in sight comes first, unless he is over 900 uu off and looks elsewhere while the lying one is a clear shot | with a clear shot from 320 uu out to 500 uu (Easy) or 1100 uu (Expert), stand and shoot him where he lies. Otherwise run to him, face him, press Use when the game's finishing search would take him (FindPawnToReanimateOrTerminate: 250 uu, in front, feet within 10 uu, clear box to the spot 110 uu behind him), then Use again in the hold to kill at once; shoot him low (0.8 of his height under his centre, the middle of the lying trunk) until then. A press that has him walking again with the spy still down was refused: that spy is shot instead |
| Engage | a confirmed spy in sight, within 2500 uu (4500 uu with a scope to raise) | after the reaction time aim at the chest (leading by the lead factor) with an error that shrinks from the first-shot to the settled spread while tracking; fire short bursts, not through a teammate (with one in the line he steps to where it is clear); side-step at range; reload on an empty clip. A spy 1300 uu or farther is taken through the scope (see "The scope") |
| Respond | the objective radar reports an active hack | one Merc approaches the use spot. With enough teamwork a second watches a different angle. If multiple terminals go hot, Mercs prioritize the nearest alarm. One nearly through goes first (see "A hack nearly through"). When the hack stops he carries on and searches there (see "A hack that stops") |
| Frag | a recent visual or teammate report, or a hack alert that is distant, on a different floor, or behind cover | fire from the normal rifle launcher. For a hack alert, sample arcs near the terminal use spot and predict the bounce and blast through openings. A viable blast must reach the use spot with the Merc team clear |
| Answer alarm | an alarm of the map marks a device, or a door switch is being hacked | run there, search round it, then look at the terminals the alarm locks (see "Alarms") |
| Go for vial | a PS2 vial was stolen or lies about | one merc holds the drop zone and the others cut the carrier off, or the nearest walks over the vial (see docs/PS2-OBJECTIVES.md, "Bots") |
| Investigate | a visible shape, noise, callout, lost spy, or hurt by something unseen | inspect visible shapes without attacking; search reachable locations around lost contacts, retaining checked places and dividing areas with teammates |
| Cut off | a mate is after a spy this merc does not see | go to the way out the spy is likely to take and wait there (see "Merc traps") |
| Feint | a search ended with nobody found and dark places left, now and then | walk off, come back crouched and watch them (see "Merc traps") |
| Watch bomb | a charge a mate deals with, within 2600 uu | stand off it on the other side and watch the ways to it |
| Guard | otherwise | defend its sector: mine each objective of it, then patrol between them, stopping at a reachable standing post beside each (see "Defending the objectives") |

Mercs light the torch in the dark (on below light 0.15, off above 0.35) while responding, investigating or engaging
(and while guarding, by gadget use) and use motion tracking while investigating a noise in the dark (something moved
there) or on some dark posts; a terminal alert gets the torch, since a hacker stands still. A fight switches motion tracking
off, except for a spy only the tracker shows beyond the torch's reach. Grenade opportunities
use a recent visual position or teammate callout, with a ten-second cooldown between accepted throws. The bot
waits for the selected gadget and rifle to be ready, and counts a throw only when a charge is consumed.

A throw is rolled for every 4 s, with the bot's gadget use as the chance. The chance is at least 0.6 at every skill,
and the throw goes before the rifle, for a merc who carries only grenades because the host wanted that: they were
chosen for the bot, or are the one gadget the match allows the mercs (`MercAi.FragsChosen`). The usual kit of a map with
one gadget slot is a grenade too and changes nothing.

### Alarms (`AiWorld.Alarms.cs`, `MercAi.Alarms.cs`)

A broken laser beam, a camera or a sensor raises an `SAlarm`. Every merc's HUD then shows its line and marks the device
that set it off. Merc bots get exactly that, from the replicated state the HUD reads: `bAlarmOn`, the countdown that
starts again with each further call, and `TriggerActor` where its priority puts a mark on the HUD. An alarm without a
mark sends them to the first terminal it locks. One with neither names no place and sends nobody. A noise emitter that
fools a sensor fools the bots as well. The warning that a door switch is being hacked is answered the same way.

A terminal that has just been hacked through and a disk that has just been picked up are calls of the same kind
(`AiWorld.Taken.cs`). Both are on every merc's HUD. The spy is still near, so somebody searches round the place.

- **Who goes.** The nearest free merc, by distance and aggression. A second one goes along where a third stays behind. He
  takes the locked terminals first. One merc of two always holds. A person of the team within 900 uu of the place sees to
  it alone. A merc who plays for himself (see "Traits", Teamwork) goes whoever else does.
- **How.** After his reaction time and 0.8 s more, at a run. The objective trait makes that 0.2 to 3.2 s. He searches round
  the device as for a lost spy, then looks at up to two of the locked terminals. He does not turn back for a noise.
- **What outranks it.** A spy in sight, a bomb and a running hack that is his. The alarm outranks mines, errands and the
  patrol.
- **Again and again.** A search that found nobody makes the team leave calls from within 700 uu of that place alone for
  20 s. The time grows by 20 s with each empty search, up to 80 s, and only one merc goes. A spy found there or two quiet
  minutes end that.

A tracker that has just caught a spy also takes a merc off his mines and errands. A search there for nothing keeps him
from the next call of that tracker for 25 s.

### A hack that stops (`MercAi.HackTrail.cs`)

A merc on his way to a hacked terminal carries on when the hack stops. A spy stood there a moment ago. He has 20 s for
the rest of the walk. Then he searches round the terminal for up to 18 s. The one who covers the way out keeps to his
place for 7 s. A spy in sight, a hit, a bomb, another hack or an alarm of the map ends it. So does the terminal being
taken. When the hack goes on he answers it as a new one, from a vantage, with the same mate as before.

### Hacking with a merc on his way (`SpyAi.HackSense.cs`)

At each decision a hacking spy compares the time left, which the HUD percent shows, with the time until a merc he knows
of could stop him. A merc who has him in sight needs 0.8 to 2.6 s by the spy's health. Any other merc needs the way here
first. A merc last seen from behind gets 2.5 s to turn round.

- The hack ends first: he finishes it, under fire as well.
- It does not, and the merc has him or arrives within about 1.6 s: he leaves and keeps away for 5 to 8 s while the merc
  is about. An aggressive spy who was not seen waits near the terminal for the merc's back.
- What was hacked is kept. A terminal three quarters done draws him back sooner.

A stealthy spy leaves up to 1.8 s earlier than that: getting out of sight takes time as well.
A weak spy misjudges the time by up to 60 %.

### The camouflage suit (`SpyAi.Cloak.cs`)

The bot presses the suit's key (`AiInput.bCloak`). The rules are the player's: hands empty, at most 240 uu/s, no rain,
about 12 s of energy. He puts it on

- in the light when a merc comes within 900 uu with a line to him and does not look at him. He stands still for up to
  5 s and does that again after 20 s at the earliest;
- during a hack with a merc within 1600 uu, when the energy lasts until about the end;
- to walk past a camera with mercs about. `SCamera` does not see a spy in the suit.

He does not wait in it for a merc who walks right at him, and a shock he has decided on ends the wait.
He leaves it off with a merc looking at him, or with the glow of EMF goggles in sight. He knows that the suit shimmers
and reckons by the rule the mercs see by (`SuitHidesFrom`, `AiShimmer`): still, far off or in the dark it hides him. On
the move near a merc he takes himself for seen.

### Hiding (`SpyAi.Hiding.cs`)

A hide spot is weighed against up to four mercs believed near. It should be out of their lines, dark, away from the
threat, above him, and have a second way out. While the sweep of the graph runs he takes a few steps out of the line. The
spot of an earlier evasion is never used again. A place that no merc can walk to is worth more. A way there that leads
up to the threat, or through its view, costs more.

- A merc within 800 uu who walks at him makes him leave before he is there.
- Under 65 health with nobody after him he sits still until he has 95, as long as a minute is left on the clock after
  that. Health only comes back to a spy who stands still.

### Hunted (`SpyAi.Hiding.cs`, `SpyAi.Blast.cs`)

A merc who hit the spy is after him for up to 8 s more, one who only noticed him for up to 4 s, both times the spy's
stealth. It does not matter whether the spy still sees that merc. It ends early when the merc is out of action.

He also senses a merc who has had him in view for a moment, even one behind him (`FeelEyes`). It takes his reaction time,
and up to 1.5 s more with little stealth. A bot merc counts once he has made the spy out. A person counts when his view
rests on a spy who is lit, or near, and not cloaked. This is the one thing about a merc a spy knows without seeing or
hearing it. It tells him where that merc is at that moment.

- He does not go back to a terminal or an objective in that time. A spy with a flag runs on with it.
- He does not creep, freeze or crouch. He runs, and he moves while he turns. Every spy on a walk does that.
- After 0.4 s behind the first cover he goes on, until the merc is 1800 uu away.
- He helps no team mate and stops for none.
- The way to walk to cover counts more than the dark. Places past the merc cost more. Cover has to be 45 uu wide on both
  sides, and he walks the last step to it.
- He keeps to a chosen spot while it is still cover. In a merc's line, or with him within 600 uu and coming on, he goes
  to another one at once.
- Held up for 0.7 s, he tries another way. Time on the ground after a blow does not count.
- With no cover and no straight way out he runs on, away from the merc, and does not wait where he is.
- He starts no sticky cam, sensor sweep, snare or mine hack, and he breaks off one under way. Smoke, flash and chaff are
  launched on the run.

He also runs from a live frag within 900 uu with a line to it, after his reaction time. He goes where its blast does not
reach. A careless spy misses some frags: all spies heed at least 35 %, Expert all of them.

### How much a spy risks (`SpyAi.Nerve.cs`)

`Nerve` runs from -1 to 1. It comes from the public clock, the objectives left and his own lives. A side behind on the
clock makes him bolder and the last life makes him careful, until the last minute. Above 0 he creeps less, hides less,
skips errands and takes shorter ways. Below 0 he takes longer to come out and keeps further from mercs.

### What the spies are told (`SpyAi.Intel.cs`, `SpyAi.Timing.cs`, `SpyAi.Retreat.cs`, `AiWorld.MercWays.cs`)

Spy bots are meant to be strong enough for good players. Two Expert spies who play by what they see and hear win about 30 %
of their rounds against two Expert mercs. So a spy from Hard up knows more than a player does (`AiDifficulty.MercIntel`).
Easy and Normal spies are told nothing, and nobody is in Merc Deathmatch.

| | Hard (0.5) | Expert (1) |
|---|---|---|
| Where each living merc is and looks | every 2 s, up to 200 uu off along each axis | at every moment |
| A merc in sight | as seen | as seen |
| The mercs' mines, trackers and detectors | all of them | all of them |

What a spy makes of it:

- **The way.** On the way to an objective a floor in a merc's line costs up to 300 uu a step within 2500 uu. It costs more
  when it is near, lit or looked at. A merc's turned back still counts a third. A floor within 620 uu of a merc costs up to
  60 more. The way is weighed again every 0.25 s and changed when it got 300 uu worse.
- **The terminal.** The walk from every floor of the mercs to the nearest one with a shot at the terminal is measured once a
  match. It tells how long a spy would have each terminal alone. The part of the hack that does not fit costs up to 3000 uu.
  The choice is open again every 2 s until the spy is within 600 uu. A terminal behind a mine's beam costs 5000 uu more.
- **Leaving a hack.** Spies stay while the hack ends before a merc could reach a shot and kill them. Otherwise they leave
  1.2 s before that shot and come back for the rest.
- **Waiting.** With a merc within 900 uu of the objective they wait in the dark, out of that merc's line, 700 to 2000 uu off.
  It lasts 20 s at most and then not again there for 40 s. They do not wait where 2.5 s of hacking would be possible.
- **Quiet.** Within 620 uu of a merc, or 1300 uu with an open line, they walk without a sound while nobody has noticed them.
  They land from a drop in a crouch, which makes no noise.
- **Running away.** They go where they are well before any merc, out of every line and not into a dead end. In a merc's line
  they run in short slants to the left and right, changed every 0.3 to 0.65 s. They never stand there while a route is
  searched: they start on the plain short way and the careful one takes over when it is found.
- **Gadgets.** Flash-bang, smoke and chaff are thrown the moment they help, without stopping and with 2.5 s between two of a
  kind. A spy sees whether a flash-bang blinded the merc and throws another if not. A merc who can see comes before a blind
  one. Alarm snares, sticky cams and sleep gas are used whenever there is a use for them. The kit always holds a flash-bang
  and never the heartbeat sensor or the spy bullet.
- **Gun.** They draw no shocker in the view of a merc within 2000 uu. They stun no guard to get at a terminal, because the
  guard is up again long before the hack is done. Stuns to help the other spy and grabs from behind stay.
- **Mines.** They creep through the range of a proximity mine even under fire when its blast would kill them. Hunted, they go
  round it.
- They ask for no diversion, go straight back to an objective they were chased off, and rest from below 80 health.

Measured on 2027-01-02 against the build before it, on the same seeds of 16 maps, which no tuning had used:

| Difficulty | Rounds each | Before | After |
|---|---:|---:|---:|
| Expert | 192 | 28 % | 51 % |
| Hard | 128 | 27 % | 45 % |

Lives lost in an Expert round fell from 6.3 of 8 to 5.3. PolaE (0 of 12 rounds), SancE (1 of 12) and AquaE (2 of 12) are
still hardly ever won. Starting at once on the plain way changes the win rate by less than chance (51.0 % with it, 50.5 %
without). It stays because a spy who stops in a merc's view looks wrong.

Tried and dropped, each against the same rounds: moving without any sound all the time (17 % of 48 rounds won against 39 %),
waiting under cover until a terminal is free for long enough (11 % against 39 %), smoke at every terminal with a merc near
(53 % against 58 %), smoke before the flash-bang (22 points fewer wins over 80 rounds), and resting from below 95 health
(also 22 points fewer).

### Two spies together (`AiSpyPlays`, `SpyAi.Plays.cs`)

- **Diversion.** A spy 750 to 2500 uu from an objective with a guard asks the other one to draw the guard. A mate about to
  hack elsewhere starts that hack, and leaves it early. Any other mate sets an alarm snare or shows himself. The first
  spy waits out of the light for 4 to 8 s at most.
- **Two hacks at once.** The first spy at a terminal waits up to 3 to 8 s for a mate who is that near to another one. He
  does it once for each terminal, and not with a merc within 1100 uu.
- **Holding a merc up** (`SpyAi.Cover.cs`). A spy with a merc in sight within 1300 uu shocks him when the other spy hacks,
  plants a bomb, takes or carries a disk, or while a planted charge burns. He also does it to a merc who is shooting at the
  other spy. It breaks into the creep up for a grab, unless the back is within 350 uu. The chance is 0.35, up to 1 with full
  teamwork, rolled once per merc every 8 s. He does not do it with his own objective within 1100 uu, with a disk in hand,
  when just hit, or in another merc's eyes.
- **A merc out of action.** A merc who was shocked, flashed or knocked down counts for nothing in the spies' plans for
  that time, and an objective he guarded is worth more. The mate learns of it 0.4 s later.

A person counts as the other spy by what he visibly does: the terminal he stands near, and the one he hacks. The plays
need Teamwork above 0.3. A helper who dies, is hit or gives up ends the play.

### Variety (`AiTaste`)

Each bot draws a taste for each life from its own seeded stream (`CreateRandom(1000 + index, 80)`), so rounds, lives
and bots differ while one match seed always replays the same. A taste only decides between choices that are about
equally good:

- **Objectives**: a spy sees the way to an objective stretched by up to 0.8, and by 0.4 more for the one of its last
  life. The danger and team-mate terms are added after that as before.
- **Routes**: a long walk to an objective costs up to 0.9 of its length extra through the parts of the map the spy does
  not like in this life. Danger, light and security devices weigh on top. A disk carrier on the run takes the short way.
  The last 500 uu are never bent.
- **Side routes** (`SpyAi.SideRoute.cs`): on a way of 1800 uu or more to an objective a spy plans the direct way first.
  With a chance of 0.5 to 0.85 by his stealth its middle then costs 1.6 steps extra a step and he plans again, so he
  goes round by another way where the map has one. The first 400 and the last 700 uu stay as they are. Not when hunted,
  in a hurry or with a disk. Normal, 16 maps, 112 rounds each: spies won 37 % without, 33 % with it, 29 % at 2.5 steps.
  Crouching for a merc believed within 800 uu behind a wall was tried on top and dropped: 21 %.
- **Patrols**: a merc may live the whole round. His taste changes with each leg of the patrol. It costs up to 0.6 of a
  walk extra through the parts he does not like, and weighs the next stop and the spot beside it. Not while he owes mines.
- **Mines**: a wall may score up to 420 worse than the best wall (1.1 per uu of distance) and still be taken.

`BotVarietyTests` measures it over many seeds. It runs only when `SVM_AI_VARIETY` names the maps. Twenty rounds of
150 s, two Hard spies against two Hard mercs, 2026-12-27:

| | FAC05 before | FAC05 after | BNK11 before | BNK11 after |
|---|---|---|---|---|
| Objectives gone for first, spy 1 / spy 2 | 1 / 1 | 3 / 4 | 1 / 1 | 4 / 4 |
| Part of the route not shared with another round | 0.21 / 0.08 | 0.38 / 0.54 | 0.44 / 0.33 | 0.46 / 0.51 |
| The same from one life to the next | 0.38 | 0.60 | 0.43 | 0.57 |
| Mine spots used (mines) | 13 (113) | 22 (182) | 24 (171) | 35 (183) |
| Mines where one lay in another round | 79 % | 57 % | 58 % | 49 % |
| Average score lost to the best wall | 17 | 47 | 34 | 68 |
| Uu walked per spy and round | 9171 / 8170 | 9166 / 10362 | 8327 / 7903 | 9038 / 7255 |
| Objectives taken, all rounds | 4 | 14 | 1 | 2 |

A hosted lobby draws a random match seed. A dedicated server uses the seed of its configuration.

With nobody in sight a merc keeps his eyes up (`LookAtPlace`): a place to search on his own floor is looked at no more
than 8 degrees down. A lower floor, a downed body, a mine and a spy he walked into are looked at directly. At arm's
length he strikes only when the elbow's own box test reaches the spy, and otherwise steps back while firing. Before
this he struck the air over a spy beside a wall for as long as the spy stayed there, his view on the floor.

### Defending the objectives (`MercDefence`, `MercAi.Defence.cs`)

The mercs divide the objectives that are left, as a team of players does. `MercDefence` (one per level) groups the
defensible objectives (terminals not taken, active bomb sites, disks on the map) into as many groups as there are merc
bots, objectives that lie together in one group, and gives each bot the group nearest to it: its sector.

- A human merc keeps the objective he stays within 1500 uu of; the bots share out the others (see also "Playing with
  people"). When humans hold every
  objective the bots back them up everywhere.
- With more bots than groups (one objective left, two mercs) the extra bots roam over all the open objectives, and
  avoid the post a team mate holds, the more so the higher their teamwork.
- The sectors are worked out again when an objective is taken or a merc dies or respawns, and every 10 s for where the
  humans stand. A bot keeps the sector it has unless another is less than half as far.
- Only public facts are read: the objectives the HUD lists and the positions of team mates.

A guarding bot walks its sector as a patrol. The next stop is, in order: the nearest objective of the sector that
still lacks its traps while the bot carries one (unless it stopped there in the last 45 s and found no wall), then the
objective it has left alone the longest, never the one it just left. At each stop it stands at a post 150 to 300 uu
from the use spot with a line to it and looks round for 7 to 15 s (12 to 30 s when the sector is a single objective),
timed from the arrival and shortened by the bot's aggression. Posts and stops near where spies were seen before (the
patrol memory) are preferred, by the bot's curiosity. Combat, a hack alert, a noise or a planted bomb interrupt the patrol as before; afterwards it
resumes at the stop that is due.

**Mines first.** While the bot carries a trap it may place and an objective of its sector lacks its traps (SettingUp),
guarding outweighs a noise or a callout: only a spy in sight, a hack alert, a hit or a bomb takes the bot off its
mines. It skips the overwatch, stops no longer than 6 s where no wall is found, walks on as soon as the objective has
its traps, and looks for the next wall after 1.5 to 2 s instead of 4 to 7 s.

**A hack nearly through.** From 80 to 90 % on, a hack goes before a spy in front of him (`LateHack`). The chance is rolled
once a hack: 0.65, more or less by his objective trait. He must be able to get there in time. A spy who stands at that
terminal is fought as usual.

**One spy, one merc.** A spy the bot does not see (heard, called out by a team mate, or lost) is left to a nearer
merc when it is more than 900 uu from the bot and more than 1200 uu from every objective of the bot's sector
(LeftToMate; not with teamwork at or under 0.3, nor within 3 s of being hit). One callout no longer draws the
whole team to the same spot.

**Mines do not pile up.** Every mine and tracker of the team counts, and so does the wall a mate is on his way to
(`TrapPlaces`, `TrapClaim`). A mine in a lane up to 950 uu out counts for the objective it is nearest to. No place gets
more than two within 450 uu. A heal station gets one. With every objective looked after, a switch by which the spies open
a way (a door, the fans of a duct) gets one too. When there is nowhere left he keeps the rest. Walking routes take no
notice of his own mines. Of two spots to stand guard he prefers the one without his mine beside it.

**Mines and trackers.** An objective wants two traps within 600 uu (its own walls and the lanes into it) while the
bot's sector is one or two objectives, and one each over a wider sector, so the charges go round. Arriving at a stop
that lacks a trap starts the placement at once. The sites are the use spots of the three nearest objectives within
1100 uu that still want a trap, the two narrowest lanes into each (floor 190 to 490 uu out with a line to the objective
and a wall on both sides), and heal stations within 700 uu. Round each site the bot probes the walls within 400 uu in
16 directions at six heights from 54 to 152 uu above the floor (shin to above the head). Each placement prefers one
band, low half the time (where players hide them), chest height or head height a quarter each, and takes the nearest
reachable height where the band cannot be had. The probes are ranked first (near the bot, about 120 uu from the site,
lanes above plain walls); only the best wall spots get a route, one route per spot for all its heights, around tables
and pillars, never through a closed door and no longer than 1450 uu. Heights up to about 105 uu are placed crouched
(eye 88 uu), the others standing (eye 143 uu), judged from the floor the bot will stand on.

At the wall the bot stands 38 uu out (just clear of its cylinder, which leaves reach for the low and high spots),
turns to the spot, takes the stance and waits for the stance clip and the eye height to settle. If the eye is still
farther than 53.5 uu from the spot it steps in until it is within reach; it never places from the wrong stance. Then
it selects the launcher and presses Alt-fire through the normal placement states, keeping its stance until the clip
ends. A wall the launcher refuses, one too steep to look at, or one it could not get into reach of within 2.5 s is
left alone for a minute and another is tried 3 s later. After the Alt-fire the bot waits up to 4 s for the charge to
be used before it plans the next trap. Placement respects charges, ownership limits and the 220 uu spacing between
traps. Waking or being revived restores the merc's armed state as well as its rifle.

**Which trap.** `TypeFor` looks at the wall the bot chose. A lane is a place with a fixed wall opposite, 90 to 640 uu
away. The trap is at most 100 uu above the floor there.

| Launcher | Kind | Where a merc bot puts it |
|---|---|---|
| Mines | proximity mine | in the open, high on a wall, and where two beams guard the place already |
| Mines | laser mine | across a lane. It also catches a spy who creeps, whom a proximity mine lets pass |
| Mines | poison mine | across a lane, in turn with the laser mine |
| Presence detectors | tracker beam | across a lane |
| Presence detectors | presence detector | in the open and high on a wall |

Where the launcher refuses the kind (`CanUse`), the bot takes one it allows. Mines go to the objectives first and trackers
where they have none left. Once the objectives in reach have their traps the rest goes to **the ways in** (`AiWorld.WaysIn`),
trackers first: the end of a ladder, pipe, zip line or crawlspace, and the mouth of a duct, within 1300 uu of an objective
of the bot's sector. Ways where the team has seen spies count more. One trap within 350 uu is enough for each.

A placed device reports to its team as it does for people. A tripped tracker beam or a presence detector gives every merc
the spy's place (`ReadMarks`, `MercAlerts`). An exploding mine, and the hiss of a poison mine that went off, bring the bots
that can hear it to the place. They already used the camera network, the tazer, frag, flash and smoke grenades, the flare,
the backpack and the gas mask.

**The crouch key.** The key flips the controller's crouch latch and the walking state turns the latch into the
stance. The bot presses it when the latch differs from the stance it wants, not when the body does: pressing again
while the body had not followed yet flipped the latch back, which made mercs stand up and crouch again round a
placement.

### The scope (`MercAi.Defence.cs`)

Mercs of every skill carrying the rifle use its scope through the scope key
(`SwitchBinocularVision`); the uzi and the shotgun have none.

- **Far shots.** A confirmed spy in sight at 1300 uu or more (800 uu once the scope is up) is taken through the scope
  when the merc was not hurt in the last 2 s and no other spy is believed within 900 uu: the scoped view is 30 degrees
  wide and a scoped merc can be grabbed. The bot stands still, waits for the raise clip and the zoom, then fires one
  shot every 0.6 s while its view is on the target, never through a team mate. The scoped shot has no spread and no
  distance falloff, so the bot's own aim error decides the hit: 0.35 of the difficulty's spread, since the picture is
  2.9 times larger. An empty clip is reloaded inside the scope.
- **Overwatch.** Arriving at a patrol stop, a bot (by its gadget use) looks for the longest open line from the post in
  16 directions. With one of 1800 uu or more it raises the scope along it for 4 to 7 s of the stop and sweeps about 6
  degrees each way.
- **What it sees.** Sight already goes through the view's FovAngle, so the scope narrows what is on screen. A target
  on screen is judged at the distance it appears at (the distance divided by the magnification), in range and in how
  lit it must be.
- **Limits.** The scoped view turns at 90 degrees a second at most. The controller lowers the scope for anything else:
  a walk, a team goal, a traversal, a trap. The breath sway is corrected by re-aiming each tick; the bot does not hold
  its breath and stays on the first zoom level.

Merc bots spawn with mines and a varied rest (see "Varied kits"), subject to host equipment restrictions. Wall approaches
leave clearance above the floor; placements use the real eye height. Where a tracker beam has no opposite wall,
the bot selects the launcher's available presence detector instead.

Smoke blocks direct sight. Mercs may fire for up to 2.5 seconds at a recently confirmed visual snapshot inside a
new smoke cloud, with at least eight degrees of aim error and no tracking of unseen movement. Motion contacts do
not grant precise fire through smoke. Every skill also enables the laser at that remembered
spot, holding it for a total window of seven seconds to allow the normal marking dwell. Server bots
run the laser's normal beam tracing and mark timer on dedicated servers too.

In and around smoke (`MercAi.Smoke.cs`):

- A merc who is after a spy goes through the cloud, toward where the spy was heading (`PushesThrough`, `PushOn`). He
  follows a spy who ran at once. After one who stood there he goes when the short burst above is over. Without his mask
  he has about 6 s before he faints: when his breath does not last for the way through he does not go in, or comes out.
- A merc in a cloud for any other reason steps out of it after his reaction time, on the side that suits what he was
  doing and no farther than his breath lasts. A bomb, a downed spy and a terminal being hacked keep him in for as long as
  he has breath.
- With a cloud between him and a spy he cannot follow he fires the burst, then moves (never less than 200 uu, not where
  he fired from) to a floor 380 to 1000 uu from the cloud that sees most of its edges, and watches the last known place
  and the edges in turn until the cloud thins. The search starts then.
- The route of a merc who is not after a spy waits at the edge of a cloud.

Bots under a host's rules (Alternate Mode):

- Restricted gadgets are replaced as a player's are (`Loadouts.ApplyRestrictions`): the first allowed option not carried.
- A merc with a **taser** (`MercAi.Kit.cs`) selects it when a spy in view is within 650 uu. By a roll a second on the
  higher of gadget and melee use, he steps up to a spy within 330 uu for 1.5 s at most, rifle and charge held. He fires it
  when the shot would reach the spy and no team mate. The rifle or the finishing move follows on the stunned spy.
- A merc with a **back pack** fills a gadget that ran out from it in a quiet moment. As in the original the pack's own
  share needs a full kit (as many gadgets as the team's count).
- With the Shocker's shot off a spy does not try to shock mercs, boards or devices, and looks for another way.
- A bot whose gun is off carries the one a player would get (`MercPrimarySelection.Resolve`).
- With [remote hacking](REMOTE-HACKING.md) on a spy bot stops on the way to a terminal as soon as it can hack from there
  (`SpyAi.RemoteHack.cs`): within 380 uu in the dark, within 220 uu in the light, or within 680 uu in the dark while it
  believes a merc to be near the terminal. It hacks crouched. Mercs react as to any hack.
- With the cloak off a spy never presses its key. He hides, waits or shoots cameras instead.
- Switched off abilities are not tried: merc charge, spin, elbow, EMF, motion tracking, torch and laser; spy grab, night
  and thermal vision. Without the torch a merc searches the dark in motion tracking. Without night vision a spy uses thermal in
  the dark.
- A merc with a **flare launcher** (`MercAi.Flares.cs`) lobs a flare into a dark place (light below 0.18) 380 to 1500 uu
  away where he believes a spy to be and cannot see him. A burning flare counts in the bots' light model with its own
  colour, radius and shadow line. It shows a spy to every merc. Spies route round its light and do not hide in it.
- A merc with the **camera network** (`MercAi.Cameras.cs`) looks through the map's cameras in quiet moments at his post.
  He sees from the camera then. A spy he finds there goes into his memory and to his team mates. A camera that was shot
  out shows nothing. His body stands blind meanwhile (`MercAi.CameraSpot.cs`, `AiWorld.Shelter.cs`). He opens the view only
  with a mate on his feet within 700 uu and in line, or with walls round him: at most 5 of 16 directions open past
  600 uu, and at most 3 past 1400 uu. From an open post he walks to such a place within 700 uu first. With none near he
  leaves the cameras alone for 35 s.

Mercs and their own frags (`MercAi.Blast.cs`): a merc knows his own live frag at once and a mate's within 900 uu with a
line to it after 0.6 of his reaction time. When its blast (500 uu plus 60) would reach him he runs to the nearest floor
out of its reach or fully behind something, by open floor only since a door costs more time than the 2 s fuse. With no such floor, in a blast or in smoke, he looks
again after 0.6 s. Routes
and side-steps stop at the edge of a blast. He does not throw where a mate stands within 550 uu, or comes that near in the
next 2.8 s by his present walk or, for a bot, by his planned route.

Mercs equip their carried mask after noticing nearby smoke, visible spy cameras/gas, or an audible nearby spy
camera. Reaction takes 1.5 times the difficulty's reaction time (easy 1.35 s, normal 0.675 s, hard 0.42 s,
expert 0.27 s). They retain the mask while the hazard remains and remove it after two safe seconds to conserve
its normal air supply. The goggles, torch and laser keys go through while the mask is worn. Silent unseen cameras and friendly network cameras do not trigger this response.

At close quarters an engaging merc presses the Use key as a player does (spec/combat/melee-elbow-charge-berserk.md
rule 1), only when the controller's rules would take it: with a spy 140 to 550 uu ahead, lined up within 12 degrees,
on a clear line with room for his body (no prop or crate in the way) and with the charge and spin cooldowns met, forward and Use (the charge, which homes within the 0.8
cone); within 130 uu in front, out of the spy's wake protection and with no team mate within 220 uu, Use alone (the
berserk spin when ready, the elbow while it cools). Each chance is taken by MeleeUse, looked at once a second; hard
and expert mercs leave a spy holding his shocker alone (a charge into him shocks the merc). During a charge or a spin
the bot leaves the keys and the view to the state.

**Cover.** Seen is not shootable: sight and bullets are different lines, and glass or a grate shows a spy while it
stops the bullet (Clubhouse's glass ceiling). Before any shot the bot runs the bullet's own trace (`AiBrain.ShotBlocked`:
TraceBone's world pass from the gun's fire start). Level geometry, movers and objects that take no damage block it when
they stop the line more than 60 uu short of the aim point; a fake ceiling is passed once, as the rifle's trace passes
it, and an object bullets break is not cover. An engaging merc whose line to the chest is blocked aims at the head when
that line is open. With both blocked it holds its fire, keeps watching the spy and walks to the nearest reachable
standing spot within 1200 uu of him from which a bullet reaches (looked for every 1.5 s among up to 64 nodes); with
none it walks at him, which opens the line round any cover. Bursts, scoped shots and the blind shots into smoke all pass the same check. A spy calls
its shock off when the line to the merc is blocked.

At point blank (under 110 uu), when the spy's body blocks the muzzle (the game's CheckIfCanFire), the strike is always
taken; without one the merc steps back to shoot. A charge is not started with a team mate within 120 uu of its line or
of the spy. A merc whose walk is stopped against a spy's body (a player sees his walk blocked) stops and looks at the
spot for 2 s; a spy who keeps still beside a still merc gives no cue.

### Merc traps and habits (`MercAi.Hunt.cs`, `MercAi.Footwork.cs`, `MercAi.Habits.cs`)

- **Heading a spy off.** A merc who does not see the spy, 500 to 3200 uu from his last known place, with a mate at least
  200 uu nearer who is in a fight or a search (or a player within 1200 uu), may cut him off. The floors are walked from
  the last known place out to 1150 uu. The floors where a way crosses 700 uu are the ways out. The best one has the
  most floor behind it, lies the way the spy was heading and not towards the mate, and can be reached in time. He
  stands beyond it with a line to it for about 6 s. One roll per spy per 12 s: teamwork x (0.25 + 0.2 per skill step).
- **The feint.** After a search that found nobody or was given up, with floors left that he could not see into, he runs off 600 uu or
  more, waits 0.8 to 2.2 s, comes back crouched (which makes no sound) to a floor that sees those places and watches them
  for 7 s. Chance 0.08 (easy) to 0.5 (expert) x curiosity, at most once in 45 s. Any contact ends it.
- **A mate in the line of fire.** He looks for a step of 90 to 240 uu to a side with a clear line, floor and room.
  With none he walks to the nearest floor within 900 uu that has one. This also takes him round a spy who holds a mate as a shield.
- **A fresh clip.** After 3 quiet seconds on guard, a clip under 0.3 (easy) to 0.75 (expert) of its size is changed.
- **Spy cameras.** A sticky camera in view within 1300 uu is shot with single shots, four at most. Whether he notices it is rolled
  once a camera: 0.3 (easy) to 0.9 (expert).

### Mercs and the state of the match (`MercAi.Match.cs`)

`World.Match.Urgency(1)` (the clock and the objectives left) is weighed by skill: nothing for easy, all of it for expert.
Ahead on the clock a merc guards more, stands nearer to the objective, stays longer at a post and leaves a spy he only
heard of alone when that spy is 1500 to 3000 uu from every objective of his sector. Behind he moves on sooner and
prefers a search. With one life left on the scoreboard a merc from Normal up backs away from 420 uu instead of 300, starts
no charge and does not go off alone to head a spy off.

### Spies and the motion tracker (`SpyEvasion`, Evasion.cs)

After the spy brain plans a tick, the evasion adjusts it from what the bot knows of the mercs (its memory, never a
merc's vision mode, which a player cannot see): a merc within the tracker's reach (2600 uu plus the spy's radius, plus
a margin by stealth) with an open line makes a walk a crouched creep at the slow speed (88.5 uu/s, under the 150
threshold; standing slow is 169 and is locked); on Hard and Expert a merc in sight that faces the spy within about
1760 (Hard) or 2000 uu (Expert) makes it keep still, and a draw of the gun is held past 0.5 s (no laser). A hurt or hunted spy runs. Easy
does not evade. The creep is kept for the dark: when the light on the spy, as a remembered merc would see it, is
above 0.25 (the level the hide choice calls dark; a map without light data reads 0.6 everywhere), the merc sees the
spy whatever its speed and the bot walks on at full speed (with creeping everywhere, Normal spies crossed TestBox at
88 uu/s under the guards' eyes and reached a terminal in 1 of 12 matches).

### Varied kits (`BotKits`, Equipment/BotKits.cs)

A bot whose host chose no gadgets gets a mix of those the match allows. The deal comes from the match seed, so another
match gives other kits and a bot keeps its own through its lives.

- Every spy gets smoke to get away with, or a flash-bang or chaff where the host has taken smoke out.
- On a map whose beams or motion sensors lock terminals (KrauE, OrphE, FactE and others) every spy with three slots or more also
  gets chaff (`BotKits.BeamsLockTerminals`).
- A merc gets his mines, which the defence is built on. With one gadget slot, mercs take turns at frags and mines.
- The other slots are dealt from the shuffled rest, each bot taking the cards after its team mate's. Two spies with four
  slots carry every other spy gadget between them.
- A spy who is told where the mercs are also gets a flash-bang, and neither the heartbeat sensor nor the spy bullet.
- `ServerBotSpec.VariedKit = false` gives the standard kit, which most bot tests use.

### Spy gadgets (`SpyGadgets`, SpyGadgets.cs)

After the spy brain (and before the evasion) the bot may use a gadget of its loadout, looked at every 0.25 s while it
walks free (not shocking, in a melee move, at the terminal or helping a mate). Everything goes through the keys:
GadgetQuickChoice with the Shocker holstered (the quick launch: 2 s apart, the grenade pops where it first lands at
the feet), SelectGadget, the fire-mode key held past 0.5 s to draw (no laser) and tapped to holster, AltFire tapped for
an aimed throw at full strength (2010 uu/s, falling at 750 uu/s^2: the bot aims the low arc) or to shoot a cam, Use for
the cam's gas. Charges and refire times are checked; a use counts when the gadget's LastUsed changes.

| Gadget | When | What |
|---|---|---|
| Flash-bang | a seen merc 200 to 1800 uu away faces the spy and has noticed him, or is about to | holstered: quick launch at the feet (it flashes every merc within 2500 uu facing it with an open line); drawn: thrown at him (it pops on touch). He counts as blind for 4 s (`BlindFor`), a moment to slip past, hack or grab |
| Smoke | the spy was just hurt, or a facing merc within 1100 uu has noticed him; the last 450 uu to a terminal with a merc about (once per terminal) | quick launch at the feet (a 300 uu cloud for 10 s that blocks the merc's sight) |
| Smoke | a seen guard of the target terminal without a gas mask, within 1200 uu | thrown at him: he coughs, faints after 6 s inside |
| Chaff | a merc within 550 uu closing in | quick launch at the feet: within 300 uu his goggles go back to normal vision and his HUD is jammed while he stays; torches fail for 5 s |
| Chaff | a beam, a motion sensor or a laser mine on the way | dropped at the feet when close, fired from the gun when farther along the route (see "Chaff against beams") |
| Chaff | a guard of the target terminal (believed within 800 uu of it), 300 to 1500 uu away, open line | thrown short of his feet (bursts at the 3 s fuse) |
| Stun combo (`SpyGadgets.Combo.cs`) | his Shocker has just frozen a merc and no other merc has him; by chance (0.25 + 0.55 x gadget skill); not when his objective is within 1100 uu and free of other mercs (he goes in instead) | up to two grenades of different kinds with the gun still out, before the freeze ends: smoke, then a flash-bang (if the merc faces him) or chaff. No smoke on a merc within 900 uu of the objective: the cloud would lie on the spy's own way |
| Heartbeat | on the way to a terminal (400 to 3500 uu out), or when no merc is known; no merc in sight | select the sensor, draw, sweep the view +-60 degrees toward the terminal (all round when nothing is known) for 1.6 to 2.4 s while walking on, holster. Each merc the radar shows (2200 uu, 30 degree half cone, through walls) goes into memory at confidence 0.8 (`AiContactSource.Sensed`), blurred by 3 % of its distance |
| Sticky cam | a guard standing still near the target terminal | a wall is searched (33 lines round the guard) where the cam's gas point lands within 90 uu of him: the cam faces the spy after the entry and the gas goes 192 uu along its view. Shoot it, watch through it (the bot's sight then comes from the cam), press Use when a merc is within 168 uu of the gas point with an open line, leave with Alt-fire right after the gas, when hurt, when a merc is believed within 600 uu of the spy's body, or after 1.6 s (0.55 s when nobody was seen there lately) |
| Alarm snare | a merc believed within 1500 uu of the objective the spy is after | shot onto a wall at least 550 uu from the objective and 400 uu from the spy, within 1200 uu of the guard, best beside a camera or a beam (it sets off their alarm). Merc bots take its sounds for a spy and go there, until they stand within 400 uu and see what it is |
| Spy bullet | a merc seen 300 to 2600 uu away who does not face the spy from near, not marked yet | shot at him: he shows on every spy's radar for 90 s |
| Spy bullet | nobody in sight and a merc believed within 1200 uu of the objective | shot at the wall there, once an objective: its marker shows every merc within 500 uu for 45 s |
| Clone | the spy was just hurt or a merc within 1800 uu has noticed him; a guard at the objective | sent running over open floor across that merc's view, away from the spy's own way. Merc bots take a clone for a spy. Shooting it flashes them |
| Mine hack | a proximity, poison or laser mine he has seen within 600 uu, with a straight walk to it that crosses no beam; no merc near | creep up, look at it and hold Alt-fire for the 3 s. Spies treat the hacked mine as harmless |

A mark on a merc (spy bullet) goes into every spy bot's memory while it lasts, as the radar shows it. A spy marked by a
trap mine or a laser shows to every merc bot in the same way. A merc bot with a flash-bang or a shot clone in his face sees
nothing for 3 s. The clone and the mine hack are a player's level rewards. A bot carries them at any level.

A merc has noticed the spy (`SpyAi.NoticedBy`) when he faces him and the spy stands in the light, is within 350 uu or
glows in EMF. Half light or a merc walking at him count within 1100 uu. Used unseen in the dark, a flash, smoke or clone
only gives the spy away.

GadgetUse sets how readily each gadget is tried, the aim tolerance of a throw and the pause between uses. No skill is
kept from a gadget: Easy bots use all of them, less often and less exactly.

### Errands (`AiBrain.Errands.cs`)

In a quiet moment a bot may go off to use something of the map. A merc is quiet with no spy believed about, no alarm,
no hit in the last 8 s and his mines up (ammo and health do not wait for the mines). A spy is quiet when nobody watches
him and no merc is near. An enemy believed within 900 uu of the place calls the errand off. The errands draw from
their own random stream (81).

| Errand | When | What |
|---|---|---|
| Ammo (mercs) | fewer than 40 % of the rounds left; under 12 % it goes before the patrol and the mines | the nearest crate within a walk of 7000; the crate fills every gun |
| Health (both) | under 60 % health, urgent under 35 % | the nearest station within 4500 that is not recharging |
| Device (both) | looked for every 9 s or so, by the bot's gadget sense, at most three a life | see "Map devices" |
| Move a mine (mercs) | one roll a life: 0.35 x gadget sense, or 0.8 x for a mine that no longer guards an objective or a station | one own proximity, laser or poison mine that has lain for a minute is taken up. The next mine search leaves out the walls within 320 uu of the old place |

All of it goes through the player's keys: walk to a floor from which the server takes the use (`InteractionReach`),
turn to the thing, hold Use, move the selection with S, let go. Three presses that open nothing leave the thing alone
for a minute. A thing the bot was called away from is left
alone for 20 s. A mate's errand to the same thing is respected. Trackers are never taken up, because the game gives no
charge back for them. Neither is any mine while the launcher is full.

**Every spy is down** (`AiWorld.Downtime.cs`, `MercAi.Downtime.cs`). The kill feed tells the mercs, and the match rules
tell how long a respawn takes. Until the first spy is due back a merc uses the time. A bomb, a hack and an alarm go first,
and so does a disk that lies about: the nearest merc walks over it, which sends it back. After that

- what he needs badly comes before his mines, and no hit holds him up;
- he also fills up under 85 % health and 75 % of his rounds, when the way there fits in the time left;
- by 0.8 x his gadget sense he moves a mine that guards nothing any more;
- a post near him counts for more. From 8 s before the first spy is back until 6 s after it he stays where he is posted.

With fewer spies alive than mercs he throws frags and flares less often, by spies / mercs and at least 0.35 of the usual. A
merc whose host gave him nothing but frags does not hold back.

**Walls** (`SpyAi.Walls.cs`). Where a wall or a grate that a switch moves stands between a spy and an objective nobody can
reach, the way to the switch is an errand of its own. The spy looks for one every 3 s. A hop on the way does not end it.

**Map devices** (`AiDevices`). No map is known by name. A press is followed along the level's own events (the switch,
its relays with their delays, the tagged actors) and compared with the present state of what it reaches. Hazards,
cameras, laser beams, volume sensors and lights help the mercs while they are on, so a merc presses what would turn
them on and a spy hacks what would turn them off. On River Mall a spy stops the vent fans and the seven cameras. The
mercs' switches come alive after that and a merc starts them again. A switch is left alone when its effect is unknown
(a mover alone, an objective), when it helps both sides about equally, or while an earlier press is still running. One
exception is a mercs' switch that starts out of use and shares its event with a spies' switch: it puts back what the
spy moved. An effect that ends by itself (the gas of map MIS02) is used only with a spy believed in it and no merc
inside. A team leaves a switch it used alone for a minute.

### Helping team mates (`TeamAi.cs`)

Before the side's brain, every tick, the bot looks at its team mates (any player of its side, human or bot) and may
take a team goal instead; while one runs the brain waits, and it plans afresh after. The goals in their order of
worth follow. None is taken while a confirmed enemy is within 1500 uu, except a revive. Such an enemy also calls off a
help already on the way. A mate who lost health in the last 6 s is in a fight and is not walked up to for a heal or
unspy.

| Goal | When | What, through the keys |
|---|---|---|
| Revive | a mate lies knocked out (`bLyingOnGround`, `bSleeping`) within the bot's help range | walk to 110 uu of him, look at him, step closer if his own body faces away (a standing spy's does not turn with the view), press Use (the revive search of the walking states) |
| Unspy | a mate carries a spy mark | stand in front of him, facing him (the menu's mate search wants both: 200 uu, 0.75 both ways), press Use, move the selection with S to Unspy Mate, release Use |
| Heal | a mate is under the share of his class health the bot cares about | the same with Heal Mate |
|  | (Unspy and Heal only for a mate on his feet: walking, not hanging, climbing or falling) | |
| Refill | a mate's back pack holds a charge for a gadget the bot has used up | the same with Refill |
| Give | the bot has two or more charges of a grenade or mine launcher that a mate carries empty | select it, then the same with Give: one charge changes hands |
| Climb on a boost | a spy mate crouches ready to boost (`bReadyForShortLadder`) | walk in front of him, press the co-op key (T) when the mate search answers 1 (the HUD's "climb on him"), let the moves run, then the second part below |
| Climb on a hoist | a spy mate hangs ready to hoist | stand under him, facing the wall, press T when the search answers 3 |
| Offer a boost | a human spy mate stands still for 1 s within 260 uu of a boost spot, looking up at its ledge | walk to a spot of that ledge beside him, press T (the helper walks onto it and crouches); stand down after 20 s ready with nobody climbing |

**Whether he helps** (`TeamAi.Will.cs`). Teamwork is the difficulty's knob times the personality's, about 0.1 for an
Easy bot and 1 for an Expert one. The Support style has a third more. It sets four things:

- how far he goes: 2500 uu times 0.4 (none) to 1.15 (a Support bot at Expert);
- how badly hurt a mate must be: under 50 % (none) to 85 % of his health;
- how long the need stands before he leaves what he does: up to 2.2 s;
- what the help is worth to him. That is weighed against his own business: a fight or an alarm counts most, a patrol or
  a walk to a terminal little.

Some work no wound can wait for (`WorkFirst`). A merc needed at a hacked terminal or an armed bomb goes there first
(`AiWorld.NeededForAlarm`, `NeededForBomb`), except that he picks up a mate lying within 300 uu. A spy who hacks, has a
merc in his hands or draws his shocker finishes that.

**The way there.** The walk opens doors as the bot's own walks do (`DoorAi`). A spy keeps away from believed mercs, mines
and sensors, and crouches where it is dark with a merc about. When the mate himself stands in the way in a corner, the
bot takes a few steps back so that both can turn. A bot who dies or leaves forgets his team goal and what he knew of his
mates' health.

Refill and Give wait for a quiet moment within 1200 uu and a minute between two times. The original has no way to hand
over rifle ammo: mercs fill their guns at the crates.

**Standing still for a helper.** The mate entries want both players face to face. A bot that is being helped by a bot
within 500 uu stops and turns to him, for 9 s at most, unless it is in a fight or at a terminal. Hurt or marked, it
does the same for a human team mate who looks at it from within 260 uu. Before, a hurt bot walked on and its helper
followed it until he gave up.

**Both parts of a co-op climb** (`TeamAi.Hoist.cs`, [spec/movement/coop.md](../spec/movement/coop.md)). A boost leaves
the climber hanging from the ledge. The partner on the ground gets up over him.

- *The bot was boosted*: it lets the hang settle for 0.4 s and presses T once, which bends its legs up. It offers only
  where `FindHoistClimbType` finds room. Then it presses nothing at all, because T again, the stick, jump, fire or
  reload would take the offer back. It hangs for 12 s at most, longer only while the partner is already climbing. It
  stops sooner when he dies or lies on the ground, is over 600 uu away or busy elsewhere for 1.5 s, when a merc is
  believed within 900 uu of either, or when it is hit. Forward then takes the offer back and pulls it up. It is not offered again
  on that ledge visit. With somebody standing on the edge above, it shimmies aside to find room and lets go after 8 s.
- *The bot gave the boost*: it stands up and waits under the hanging partner for up to 8 s. When he bends his legs up it
  climbs over him with T, then walks clear of the edge so that he can follow. When he goes on up or drops, it leaves.

Bots do this with players and with each other. A bot offers the first boost to a player, on a Co-op Boost ping, or to a
bot that waits at a ledge for one ("What they ask for").

The menu approach: the bot walks to a point 190 uu out along the line the mate faces (shorter when that line is
blocked), then straight at him so its body turns with the walk, stops 125 uu short (closer, a walk into him starts
the spy's vault), backs off when its body still points elsewhere, and presses Use in short presses (the walking
states act on the press). A goal with no route and no open line for 3 s, or unfinished after 25 s, is given up for
a while. A bot caught hanging from a ledge on the way keeps its route's goal, so a ledge of the route is pulled up
(steered at the mate himself it planned anew from the hang, whose first point was the floor below, and let go of
the ledge every time it caught it); off the route the walk climbs or lets go. The bots' choice of when to help is their own (the original has no bots); every move they make is the
original's (spec/objectives/team-interactions.md, spec/movement/coop.md, spec/combat/knockout-and-terminate.md).

Every Use press of a team goal is made only when the game's own search would take it, 25 uu inside its reach, with no
movement key on that tick: a merc's Use that finds nothing is the berserk spin or the elbow, and Use with forward is the
charge. A revive presses only while the mate still sleeps (one who is getting up, revived by this bot or another, ends
the goal) and within 225 uu in 3D (a mate lying lower or higher gets a step closer). A menu press waits until the bot
and the mate are nearly still, the bot is within 175 uu and both facings are above 0.8.

### Team pings and coordinated plays

Watch, Check and Co-op Boost pings can assign one available teammate. The host checks the ping and finds a reachable
position before replying privately in team chat. Watch holds an angle, Check approaches and sweeps the area, and
Co-op Boost uses the normal boost move under a valid ledge near the ping. Bots can decline or abandon
an order under pressure. A ping names a place. It tells the bots of an enemy only when the person who sent it can see
one there (see "Playing with people").

A Spy with smoke can cover a teammate approaching a terminal when there is recent evidence of a nearby guard.
The hacker waits briefly at the terminal for the screen when safe. Mercs split an active hack response between
the use spot and another angle, with familiar enemy approaches weighing on cover and patrol choices. Only confirmed
sightings feed patrol history. It fades across rounds and is kept per map variant in the current online session.

Mercs prioritize explosive mines at active objectives and the narrow routes leading to them. They look for a new
placement after a short cooldown, spread mines across distinct sites, and use normal gadget charges, placement
rules and loadout restrictions. Presence detectors are a fallback when an explosive mine launcher is unavailable.

### Playing with people

Bots treat a person on their side as one of the team.

**What he goes for** (`AiWorld.Humans.cs`). Four times a second the world looks at each living person: where he is and
where he walks, as his team's radar shows it. An objective within 2500 uu counts as his once he has closed in on it at
more than 100 uu/s, or stayed within 500 uu of it, for 1.5 s. Within 250 uu it counts at once. The belief ends 4 s after
the last sign, when he dies or when the objective is done. A merc who only stands near an alarm or an armed bomb may not
have noticed it. He must walk towards it within 900 uu, or be beside it. `HumanIntent(team)` and `IsHumanTarget(actor, team)` give
the answer.

- `AiTeamBoard.IsClaimedByOther` is true for his objective, so a spy bot prefers another one. A spy bot already on its
  way there chooses again unless it is within 600 uu.
- At an alarm he goes in and the nearest merc bot covers another angle. With several alarms the bots prefer one he does
  not go for. An armed bomb he goes for is left to him.

**His marks.** A ping within 250 uu of an enemy he can see reaches the bots as a team mate's callout. The server checks
his view, the light and the line, as it does for a bot. A ping on a hidden enemy tells the bots nothing. Neither does it
tell the person anything.

**What they say** (`AiController.Talk.cs`). Bots write short lines in the team chat: "Spy near Vault chamber.", "Noise at
Gold reserve." Only an enemy the bot itself sees for sure, or a noise it heard itself, is told. A noise does not name who
made it. A clone passes for a spy. The lines go to the people who play on that side and to an enemy who has tapped the
bot that writes, never to anybody else (`ChatRelay.SayToTeam`). A side writes one line in 6 s at most, a bot one in 8 to 20 s by its teamwork, about
one enemy once in 10 s and about one place once in 20 s. With no person on the side nothing is written, unless the bot's
comms are tapped.

**When an enemy listens in** (`SPlayerController.ReadsHackedComms`, `AiWorld.IsTapped`). A person reads what a bot of the
other side writes while his side has tagged that bot with a spy bullet or the merc laser (90 s), or while his scope or
binoculars rest on it. Both must be on their feet and he must hold nobody. In the Team voice mode nothing can be tapped. These are the
rules of hacked comms for voice (spec/game/voice-chat.md rules 11 to 13) with one difference: the Hack Comm key need not be
held. A side of bots alone starts to write for him, but only the tapped bot does and only while a mate of it is alive. It
says what it would tell a person on its side, at the same pace. Marks are not shown to him. The bots do not know that he
listens. What they ask of each other, and when, stays as it is without him. The words draw on random numbers of their own.

**What they ask for** (`AiController.Requests.cs`, `AiRequests.cs`). A bot knows its own state, its HUD and what it sees
and believes. It asks from that only.

| Request | When | Mark |
|---|---|---|
| Down, grabbed | he lies knocked out, or a spy holds him. In the classic voice mode the downed say nothing | where he is |
| Under fire | hit in the last 1.5 s with half his health or less | where he is |
| Objective | a merc sees an alarm he is over 3500 uu from, or too busy for, and no mate is on it | the objective |
| Guarded | a spy believes a merc at the objective he wants, for 4 s | the objective |
| Healing | under 55 % health, 4 s without a hit, no health station within 1500 uu, a mate with a heal left within 5000 uu, nobody on his way | where he is, when no person is near and in view |
| Refill | a person's back pack holds what he has run out of | the same |
| Boost | he stands under a ledge that takes two | the ledge (Co-op Boost) |
| Climb over me, climb on | he hangs ready for the person below, or crouches ready for him | none |
| Going for it | he has set out for an objective over 900 uu away that no person goes for. Not every time | none |

One bot asks for the same thing again after 20 s (down, grabbed) to 60 s, up to 2.5 times that with little teamwork.
Nobody of the side brings the same matter up within 12 to 60 s. The small talk of one bot is 8 s apart and shares the
side's 6 s with the sightings. Cries for help wait 2 s after another line. A bot with no teamwork asks for nothing.

The words are team chat and the marks are team pings (`ServerHost.SendBotPing`), sent to the people of that side. An enemy
who has tapped the bot reads the words as well.
The player's own switches for the chat area and for team pings hide them. With no person on the side nothing is written
or marked. The bots answer each other all the same.

*Answers.* The nearest willing bot with nothing better to do goes to a downed or hurt mate, half as far again as unasked.
The others leave that heal to it. A free merc within 2500 uu looks where a mate is under fire or held. A spy draws the
guard off as in "plays". The one who comes says so once ("On my way."). A person who heals, revives, boosts or refills a
bot is thanked two times in three, at most once in 45 s.

*A ledge for two* (`TeamAi.Asking.cs`). With a person on his feet within 5000 uu, a spy looks every 3 s for a ledge at
boost height within 3000 uu of path. It must open the way to an objective or save him 30 % of it. In a side of bots only
he looks when he has nothing else to go for. He walks under it, lets the game's own search confirm the move, steps back
and asks. Then he waits 14 to 24 s, facing the ledge. A mate who crouches ready is climbed on. A person who stands by
him for 1.5 s without crouching is boosted instead. A willing bot is sent at once when no person is about, else after 6 s
with none near. With nobody coming he goes on alone. That ledge then rests for 90 s. A merc in sight or a hit ends the wait.

**Place names** (`AiWorld.Places.cs`). The map's name for the volume or zone comes first, where it is written for
players. Most maps have only working names or "unspecified". The nearest objective serves then: "at", "near", "above" or
"below" it, or "about 40 m from" it.

### Merc Deathmatch

`AiWorld.FreeForAll` is true in this mode. Every other merc is an enemy. Nobody has a mate, so there are no callouts, team
goals, claims or shared defence. With nothing to guard a merc bot roams (`MercAi.Roam.cs`): it walks from one end of the
map to another, looks round at each stop and follows what it sees and hears. It never presses Use on a downed rival,
because Use would revive him. It shoots him.

### Goggles, torch and the host's ability switches

- **Goggles**: the game spawns a player's SGoggle on the machine that draws (never on a dedicated host), so a server
  bot's controller gets one from `AiController` when its pawn arrives, as a listen host's own player has it. The mode
  starts at the goggle clip's notify (`AnimEvent_GoggleSwitchDown`, and ends at `AnimEvent_GoggleSwitchUp`); the port
  raises no animation notifies yet, so a bot's notify comes `AiK.GoggleClipSeconds` (0.5 s, not measured) after the
  key.
- **Ability switches**: the host's settings object starts from the original's `InitPersistentData`
  (`USPersistentData.Init`: night and thermal vision, grab, elbows, EMF and motion tracking, torch, laser, berserk and
  charge on, both lethal drops off; spec/equipment/loadouts.md rule 7), whether the play session installs it or the
  rules make it (`SGameInfo.PersistentData`). PostLogin copies the switches into the replicated game info at every
  login, bots included, and the controllers read them there. The bots play with the switches as the host has them.

## Difficulty

`AiDifficulty.For(AiSkill)`; every knob can be set on its own.

| Knob | Easy | Normal | Hard | Expert |
|---|---|---|---|---|
| ReactionTime (s) | 0.9 | 0.45 | 0.28 | 0.18 |
| AimErrorDegrees / AimSettledDegrees | 10 / 4 | 6 / 1.5 | 4 / 0.8 | 2.5 / 0.4 |
| AimSettleSeconds | 2 | 1.2 | 0.8 | 0.5 |
| TurnRateDegrees (per s) | 200 | 360 | 540 | 720 |
| LeadFactor | 0 | 0.5 | 0.8 | 1 |
| SightRange (uu) | 2000 | 3000 | 3500 | 4000 |
| LightThreshold | 0.3 | 0.18 | 0.12 | 0.08 |
| FocusHalfAngle (deg) / PeripheralFactor | 25 / 0.3 | 35 / 0.5 | 40 / 0.65 | 45 / 0.8 |
| SpotSeconds | 1.2 | 0.6 | 0.4 | 0.25 |
| HearingScale / SoundThreshold | 0.6 / 0.25 | 1 / 0.12 | 1.2 / 0.08 | 1.4 / 0.05 |
| MemoryHalfLife (s) | 3 | 6 | 10 | 15 |
| DecisionPeriod (s) / DecisionNoise | 0.5 / 0.35 | 0.25 / 0.15 | 0.2 / 0.08 | 0.15 / 0.03 |
| SearchSeconds | 5 | 10 | 14 | 18 |
| GadgetUse / Teamwork / Stealth | 0.2 / 0.1 / 0.2 | 0.6 / 0.5 / 0.6 | 0.85 / 0.8 / 0.85 | 1 / 1 / 1 |
| MeleeUse | 0.15 | 0.45 | 0.7 | 0.9 |
| MercIntel (spies) | 0 | 0 | 0.5 | 1 |

Each bot also has a seeded profile, independent of its difficulty preset. Patient, Aggressive, Support and Scout
profiles start from different aggression, teamwork, utility and curiosity weights. Each bot varies those weights
and its timing, aiming and burst habits. A profile persists through respawns. Heartbeat likelihood, scan timing and
retry intervals vary independently for each Spy. The layered design is inspired by the shipped Counter-Strike 2 bot profiles, which combine
aggression, teamwork, reaction and attack timing, and equipment preferences with difficulty.

## Traits

A host can set 18 traits of a bot, 0 to 100 each (`AiTraits`, docs/MENUS.md, "Traits"). One that is not set follows the bot's
skill and play style. A bot without any plays by those alone. No trait gives a bot knowledge it could not have.

Skill traits run through the presets of the table above: Easy at 25, Normal at 50, Hard at 75 and Expert at 100, in between in
proportion. For the others 50 is the usual play. "Factor" goes from a half at 0 to double at 100.

A leaning off the middle (aggression, caution, nerve, curiosity, objectives, hunting, roam or hold) also limits the noise in
the bot's choices to 0.08. The leanings weigh those choices by 0.1 to 0.35. An Easy bot's own noise of 0.35 would hide them.
`AiTraitEffectTests` compares 0 with 100 for every trait and side.

| Trait | Spies | Mercs |
|---|---|---|
| Aim | aim error, settling and lead of throws and shots | the same, and how well he fires at a spy who vanished |
| Reaction | reaction time, turning speed, how often it thinks | the same |
| Awareness | sight range and angle, light it needs, hearing, memory | the same |
| Aggression | taking on a merc | chasing, shorter stays, wild fire. In a fight: closing in to 320 uu while firing, longer bursts, shorter pauses, more strikes and charges |
| Patience | how long it hides and keeps away | time at a post, length of a search |
| Caution | how much it risks (`Nerve`) | distance in a fight (gives ground below 900 uu at 100), longer pauses, fewer strikes, chasing less, no charge from 80 up |
| Nerve under fire | goes on hacking when hit, or breaks off | aim within 1.5 s of a hit: up to twice the error, or 0.7 of it |
| Teamwork | plays with team mates | the same, answering calls. Below 50 he goes his own way now and then, up to always at 25: he answers every alarm himself |
| Curiosity | looking behind on a walk (4 times as often at 100, a quarter at 0), errands | errands, going after noises |
| Objective focus | hacks and objectives first, fewer errands | sets off for an alarm in 0.2 s at 100 and 3.2 s at 0 after his reaction time, for a hack up to 4 s later below 50, does not chase far from the objectives |
| Hunting | chances at mercs, shocks and grabs | going after a lost spy, chase distance, cutting off |
| Roam or hold | | length of a stay (a quarter at 0, double at 100), going back to the same post |
| Stealth | how much it keeps to the dark | |
| Gadget use | how often | how often. A flare at a dark place: 2 % at 0, 60 % at 50, always at 100 |
| Vision modes | light at which it uses night vision, none at 0 | EMF sweeps, motion detection on guard (12 % of the posts for an Expert, 48 % at 100), light on the torch, none at 0 |
| Close combat | grabs and strikes | elbow and charge |
| Mines | | traps wanted at an objective (one more or one less at the more objectives the farther from 50), time between them, none at 0 |
| Blind fire | | shooting through cover, into smoke and at a spy who is gone, none at 0 |

## Customized bots

A host can choose a bot's skill, play style, traits, weapon and gadgets (docs/ONLINE.md, "Customized bots"). The bots receive
them through what they already had:

- `ServerBotSpec.Difficulty` is the bot's own skill, and `ServerBotSpec.Style` replaces the style the match would have
  picked. The random draws are the same with and without a chosen style, so the other bots play as before.
- The traits travel inside the difficulty (`AiDifficulty.With`). `AiController` puts them in the place of the style's weights.
- `ServerBotSpec.Gear` (`BotGear`) goes to the bot's `AiViewport`, where `Loadouts` reads it in place of the usual kit
  and then applies the round's restrictions. A bot on the other side from its gear spawns with the usual kit. A bot moved
  with `botteam` takes over the choices made for that bot of its new side.
- The AI has a use for every gadget, at every skill.

Saved bot profiles (docs/MENUS.md, "Bot profiles") hold these same choices and nothing more. What no trait sets
(`AiPersonality`'s tempo and aim height, `AiTaste`) is still drawn from the match seed around the play style. Two bots with
one profile therefore play differently.

## Using it

- Offline play: `--bots=N` (up to 15) fills the other slots around the local player's side, `--difficulty=` picks the
  preset. The graphs are prepared before the host starts. With `--svm-host=inline` the play scene prints each bot's
  status every 10 s.
- Code: `new ServerBots(host, new ServerBotSettings { Bots = ServerBotSettings.Fill(3, humanTeam, difficulty) })`; the
  bots log in on the host's first tick (or `LoginAll()` before a listen host's own player starts the match).
- Headless: `new AiBotMatch(new AiBotMatchSettings { Map = "SteeE", Bots = ... }).Run(660f)` returns an
  `AiBotMatchReport` (winner, reason, round time, objectives, kills, what each bot did).
- Tests: `dotnet test --project tests/OpenScct.Game.Tests/OpenScct.Game.Tests.csproj -- --filter-namespace OpenScct.Game.Tests.AI`;
  SteeE's normal match runs when SteeE is converted, every difficulty with `SVM_AI_MATCHES=1`. Reports go to
  `local/test-results/ai/`.

## Win rate against that of people

`BotWinRateTests` plays full 2v2 Story rounds of bots and writes one line for each. The mark is the share of rounds that
people win as spies on 16 maps (sc-panel.com, read on 2026-12-28), 34.9 % on average.

```powershell
$env:SVM_WINRATE = "SteeE,MuseD"; $env:SVM_WINRATE_SEEDS = "5-12"; $env:SVM_WINRATE_SKILL = "Hard"
$env:SVM_WINRATE_OUT = "local\winrate.txt"
```

Measured on 2026-12-29 on seeds that no tuning had used, over the last two builds, which differ only in the spare gadgets:

| Difficulty | Rounds | Spies win |
|---|---:|---:|
| Normal | 256 | 38.7 % |
| Hard | 256 | 32.0 % |
| Expert | 384 | 27.1 % |
| All | 896 | 31.8 % |
| People | | 34.9 % |

These rates are from before the spies were told where the mercs are (see "What the spies are told").

The average is close. Single maps are not:

| Map | People | Bots |
|---|---:|---:|
| KrauE | 41.9 % | 2 % |
| MounE | 43.9 % | 7 % |
| OrphE | 39.3 % | 4 % |
| PolaE | 28.6 % | 7 % |
| SkysD | 34.7 % | 18 % |
| ClubE | 29.1 % | 14 % |
| VertE | 57.7 % | 45 % |
| SancE | 31.1 % | 21 % |
| ShadD | 27.9 % | 21 % |
| FactE | 31.6 % | 30 % |
| AquaE | 29.2 % | 32 % |
| RiveD | 28.1 % | 36 % |
| SteeE | 32.2 % | 45 % |
| CineE | 41.6 % | 77 % |
| MuseD | 34.5 % | 75 % |
| MissE | 26.9 % | 75 % |

On the four maps at the top the spies used up nearly all their lives in every round and rarely got to a terminal. One cause
was found later that day: broken beams locked the terminals 3 to 5 times a round (see "Beams and the terminals behind them").
The table is from before that fix. Old against new on the same seeds, which the tuning had not used:

| Rounds | Before | After |
|---|---:|---:|
| Hard: KrauE | 1 of 16 | 6 of 16 |
| Hard: MounE | 1 of 16 | 7 of 16 |
| Hard: OrphE | 1 of 16 | 1 of 16 |
| Hard: PolaE | 2 of 16 | 0 of 16 |
| Normal: all 16 maps | 31 of 80 | 37 of 80 |

On the four maps the spies now take 1.4 objectives a round instead of 0.9. OrphE and PolaE are still hardly ever won. The
difference over all 16 maps is within chance.

Chaff against beams came after that table. Old against new on the same fresh seeds: on the four maps (Hard, 96 rounds each)
the terminals were locked 0.6 instead of 1.1 times a round, with 19 wins instead of 17. On the other twelve maps (Normal, 48
rounds each) they were locked 2.3 instead of 3.9 times, with 22 wins instead of 20. The wins are within chance. The runs
predate the grenades that follow a Shocker hit. Chaff only for the spies who happened to be dealt it hardly changed the locks
(1.0 a round), which is why every spy brings it to those maps.

Why OrphE and PolaE stay hard for the spies:

- **OrphE** has three stages in a row: any bomb, then any terminal, then a flag carried to a drop zone far outside. Without
  mercs the bots always win, but take about 300 s (74 s on MounE, 119 s on PolaE). With Hard mercs half the rounds never
  reached the last stage, and the spies' lives were mostly gone by then.
- **PolaE** has a moon (`Light13074`, level 0.36) that lights the whole map, indoors too. No place is dark: a Hard merc
  first sees a spy from 1546 uu, against 722 to 859 uu on KrauE, MounE and OrphE.

Two faults of the bots cost time there and are fixed: turning back for a door that comes and goes (see "Doors with a
sensor") and a chaff that takes only one of two beams (see "Chaff against beams"). On OrphE without mercs the last stage
fell from 167 to 140 s and the flags were locked for 3 s of it instead of 19. Fresh seeds, Normal, the ten maps with beams,
160 rounds each:

| | Before | Door fix | Both |
|---|---:|---:|---:|
| Spies win | 56 | 56 | 73 |
| Alarms that locked objectives, a round | 3.6 | 3.9 | 3.1 |
| Chaffs that missed their beam, all rounds | 86 | 102 | 50 |

The wins are at the edge of chance. On Hard, 48 rounds a map, the two fixes together with the moonlight change below won
5 rounds on OrphE and 12 on PolaE, against 5 and 10 before.

Tried and dropped: spies who keep away from where a mate has just died (15 of 104 wins with it, 15 of 104 without), and
spies who creep within earshot of a merc they believe near (fewer objectives). Spies who stick to one kind of target on
PolaE (5 of 24 against 4 of 24). A moon that counts a third for how well a spy shows: no clear gain on PolaE (12 of 48
against 10 of 48), and ShadD, which has a weaker moon of that kind, went from 5 of 8 to 1 of 8.

Each map had 56 rounds, all three difficulties together. Bots with human opponents have not been
measured.

## Historical matches (before the vision and search improvements)

These earlier Debug 2v2 results used equal difficulty and terminals that did not block players; they are not a
current balance benchmark. Current converted-map tests keep production terminal collision and report wall time.
The synthetic TestBox objective checks retain their explicit collision workaround because that fixture's
primitive terminal collider overlaps the use spot. Set `SVM_AI_MATCHES=1` for all difficulties and AquaE/ClubD matches.

| Map | Difficulty | End | Round | Kills (spies / mercs) | Merc bursts / frags |
|---|---|---|---|---|---|
| SteeE | easy | spies, END_STORY | 95 s | 0 / 0 | 1 / 0 |
| SteeE | normal | spies, END_STORY | 112 s | 0 / 0 | 6 / 0 |
| SteeE | hard | spies, END_STORY | 187 s | 0 / 3 | 26 / 1 |
| SteeE | expert | spies, END_STORY | 157 s | 0 / 4 | 26 / 3 |
| TestBox (no light data: every point lit) | normal | mercs, END_TEAMDEATH | 128 s | 0 / 8 | 92 / 1 |
| TestBox, mercs that neither see nor hear | normal | spies, END_STORY | 32 s | 0 / 0 | 0 / 0 |

Every SteeE round ends with the spies' fourth terminal. A SteeE match takes well under a minute of wall time in a
Debug build once the graphs are cached. The spies use ledges, drops and crawl spaces on the way (up to four
traversal links each). SteeE's darkness favours them: the mercs find them by the hack alerts, torches and motion
tracking, and the harder mercs kill more. The reports are in `local/test-results/ai/`.

## Work per tick

The bots' heavy work is metered per tick, so that it costs a tick about the same on every map and with any number
of bots. Constants are in `AiK`.

- **The budget** (`AiWorld.BudgetSpent`, `AiK.TickWorkBudget`): graph nodes expanded by the bots' searches this tick,
  plus what jobs that trace a lot charge (`AiWorld.ChargeWork`; a line trace counts 8 nodes, a swept grenade trace
  100). It is counted in work, not time, so a match plays the same on any machine. A job that can wait asks first and
  waits a tick when the budget is spent. One chunk of a search (1024 nodes) runs every tick whatever the budget, so
  every search ends.
- **Route plans** (`AiBrain.MoveTo`, `SearchRoute`): the path search runs a chunk at a time while the budget lasts and
  goes on next tick (`NavGraph.PathSearch`, `NavFollower.BeginGoal` and `ContinuePlan`); the bot keeps still
  meanwhile. The follower's own new plans (out of path, stuck, a link failed, a door shut) go the same way: it drops
  its path and asks its owner (`NavFollower.WantsPlan`). A side has four such searches; with all in use a plan waits
  up to six ticks, then is made at once.
- **The sweep of the whole graph** (`AiBrain.WholeGraphCosts`): the cost from the bot to every node, read by the
  choice of a terminal, an objective, a post, a vantage, a spot to shoot from, a wall for a mine, a hide or wander
  spot and an armed bomb. A choice asks; the sweep runs over the next ticks; the choice is made when it has ended
  (it gets null until then and keeps what it had). A finished sweep answers for a second, from wherever the bot has
  walked to since. On a graph of 100,000 nodes one sweep took 15 to 30 ms in a single tick before.
- **A merc's search for a mine wall** (`MercAi.Traps.cs`): one tick probes the walls round one objective or heal
  station, the spots are ranked from the sweep, then the route to one spot at a time is searched, best first, eight
  at most. It ran whole in one tick before, with up to 36 path searches.
- **The arcs for a frag at a hacked terminal** (`MercAi.Grenades.cs`): a few arcs a tick instead of up to 55 in one
  decision; the decision takes the arc the sweep found.
- **A spy's scan of the other objectives** (`SpyAi.Objectives.cs`): asked again after 2, 4, then every 8 s while the
  same objectives stay out of reach, instead of every second.
- **Looks through cover** (`AiWorld.EmfThrough`, `ThroughShot`): the second trace of an EMF look runs only when the
  open line is blocked. The merc asks whether a burst or an EMF look is worth it four times a second, not every tick. Each
  such trace is charged.
- **Hide and wander spots** (`AiBrain.ReachableAround`): picked among nodes the spy can walk to, not by radius alone.

Not metered: the walk to a door's switch (`DoorAi`), the routes of ping orders (`TeamAi`), the route
test bot (`RouteAi`), and a path search made at once when all four of a side's searches are in use.

## Deviations and open issues

- **Terminals**: players collide with the terminal mesh's simple collision (it ends 28.2 uu out, the per-poly
  triangles 33.2 uu), so a 35 uu pawn reaches the 64 uu use spot and terminals block players again in offline play
  with bots (`PlaySettings.TerminalsBlockPlayers` defaults to blocking; false still lets players walk through them).
  A spy stuck in that walk gives the terminal up after 8 s.
- **Spy melee**: the bots break necks (grab from behind, Use twice; or choke after 15 s), knock mercs down by dropping
  on them from drop edges or a ledge hang, and shock (stun). They grab standing: the port's grab from a crouch fell
  through to the elbow in a TestBox run. They do not elbow on purpose, and do not use the hoist ledge grab or drops
  from pipes and zip lines.
- **Sticky cam for server bots**: the smooth entry into a cam view ends in the camera code of the machine that draws
  it; a server bot draws none, so the bot changes to the view after the flight time. The bot turns the cam
  through the mouse input within the cam's limits.
- **Map changes at run time**: the graphs use the GE activation mask at the start and the static geometry; doors are
  planned as open at a price and handled on the way (`DoorAi`). A door that stands open when the match starts has no price
  when it shuts later.
- **Hazards on a route**: a running fan or gas volume is walked round. Where there is no other way a bot still walks in.
- **Spawn floors**: on MIS02 the merc bots can wedge on the sloped floor of their base for a whole round (seen on some
  seeds with the errands switched off too).
- **Sticky cams** are not picked up again by spy bots.
- **Pipes**: the movement port's pipe hold compares NewZipP with ZipP, which a plain grab does not set (see the
  traversal tests); a pipe link that fails is left out for a minute.
- **Torch placement** in the light rule is the merc's eye along its view (NativeTickTorche is not decoded; the
  renderer puts it on the `Laser` bone).
- **Light the bots do not see**: lights spawned by effects on clients (muzzle flashes, SFlashLight, spy
  shock bullets: `EffectViews`), map lights riding movers or bones (`MoveLight`), spot shadow cookies (taken as 1)
  and glass: a shadow line through a window mesh with collision cuts the projector's patch that the screen draws.
- **HUD noise markers** (`ClientNotifyNoise`) are not read by the bots; the sounds behind them are.
- **A drop attack on a pawn hanging from a ledge** (fixed): `s_FallDropAttacked` plays SA_FALL_INERTE (106), whose
  falling physics and clip are the combat port's case; the walking-side fall group caught the action first, so the
  pawn stayed in PHYS_Ledge with no control for the rest of the match. The group now hands 106 (and the landings 92
  and 101) on (DropAttackedOnLedgeTests).
- **Balance**: search and vision have automated coverage, but perception thresholds, the motion blur factor and
  approximate prone samples still need visual gameplay calibration. Additional objective modes and learned policies
  remain future work.
- **Defence**: sectors group objectives by straight-line distance, not by route. The scope's enter range, shot
  interval and spread share are bot choices, not measured from players.

### Traversal navigation in 0.8.108

Bots reject landings on the wrong floor, plan short jumps and Spy barrier hops, and sample ledges and fences more
densely. Spies can chain pipes, overhead bars and ziplines without requiring an intermediate floor. Navigation
caches rebuild once for the updated graph format. These changes extend route planning; map-specific playtesting
remains useful for identifying difficult approaches.

Version 0.8.109 accepts hyphens in map file stems, including the community map `new-island`. Actor, class and GE
names retain their existing validation rules. Its prebuilt navigation uses the same graph format as 0.8.108.

## Decision, awareness and movement rules added in 0.8.136

These came out of a review of the bot logic (goal flapping, clumping, spies walking into mines, ladders written off).
Constants are in `AiK`, `SpyAiK`, `SpyGadgetK`, `EvasionK` and `TeamAiK`.

**Decisions** (`AiBrain.Pick`). The difficulty's noise is drawn per option and held 2.5 to 4 s instead of being drawn
at every decision, and a goal under 1.5 s old is only interrupted by an option better by 0.5 (0.15 afterwards). A
weaker bot makes a wrong choice and keeps to it; it no longer turns to and fro.

**Spies.**
- The terminal, disk or bomb site in hand is chosen again (at most every 2 s) when the spy was chased off it (30 s), a merc is believed
  within 700 uu of it, or the mate is hacking it. A given-up terminal is sticky again after 25 s.
- Claims last through a detour (evade, shock, grab) and cover bombs, disks and drop zones, so the two spies split.
- Evade remembers a merc that faced the spy for 4 s after the spy turns its back, while he is believed to have a line.
- Merc laser mines, proximity mines and presence detectors are seen (900 uu, in view, in line). A laser mine's beam
  costs 4000 on a route, and so does a poison mine's; a proximity mine's or detector's range is crept through, since both fire on speed.
- The sleep cam (`SpyGadgets.SleepCam`): a sticky cam with gas is tried on any merc seen, or believed there within
  3 s (heard, sensed, called out), 200 to 2600 uu away, not running and not facing the spy from within 1100 uu. One
  roll per merc per 5 s, chance 0.35 + 0.6 x gadget skill. Lining it up takes up to 0.9 s, the gas is pressed after
  the reaction time (times 0.5 to 1.5, shorter with skill) and the view is left at once. A merc who does not come into
  reach is waited for 1.6 s. With no merc within 500 uu of the gas point the view is left after 0.55 s.
- A downed mate is not walked to while an enemy is believed within 800 uu of him.
- With no merc about a spy runs, and crouches only within 650 uu of its objective (stealth 0.5 and up). A disk
  carrier seen or hit in the last 8 s runs. Hit from beyond 550 uu, a spy evades instead of drawing the shocker.
- A freeze in the dark lasts 6 s at most; standing still for a gadget, a door or a freeze is not being stuck.

**Mercs.**
- **A planted bomb** is defused by any damage, so a merc shoots it like a player does (`MercAi.Bombs.cs`):
  - He takes the alarm in first: 4.5 s (Easy), 3.5, 2.5 or 1.8 s (Expert) times his tempo, half of it for one he looks at.
  - He goes to the nearest place with a line of fire, or to the spot it is removed at when that is about as near
    (`BombStand`: 700 uu round the bomb first, then 1500, a few traces a decision). He shoots from the first place on the
    way that has a line, up to 700, 1000, 1400 or 1900 uu by skill. The line is the bullet's own trace to the bomb.
  - Single shots after the reaction time, through the scope beyond `ScopeEnterRange` unless under 3 s are left. Six
    without effect and he tries from somewhere else or removes it by hand.
  - With no round in the rifle, or under 2 s on the fuse, he charges into it from 450 uu (`ChargeBomb`). A charge into a
    bomb defuses it for players too. The elbow does not reach it.
  - It comes first. No spy in sight, hit, bump, downed mate, hack or alarm takes him off it, and he helps nobody up on
    the way. He may fire at a spy he passes, without stopping or turning aside for them.
  - The merc with a line, or the nearest by 300 uu, goes. One who is fighting, and one who is stunned, does not
    count as nearer. With under 9 s
    left everybody who may still make it goes.
- **No gadgets on walls with a spy about** (`SpyAbout`): one in sight within 2000 uu, one believed within 1000 uu
  (confidence 0.25), or a hit in the last 5 s. Mines and detectors wait, and one on its way to a wall is put off.
  Only a spy in sight or a hit takes him off the round of his objectives. When a belief did too, Hard spies won 31 %
  against 35 % on the same 160 matches.
- With nobody in sight his eyes stay level: a place on his own floor is looked at no more than 3 degrees down, and one
  on a lower floor only while he has a line to it (`LookAtPlace`).
- A presence detector that caught a spy puts him in memory at the detector (confidence 0.6). A mate's gunfire in
  earshot (a played sound of radius 1500 or more) or a mate going down is looked into (0.9) by a merc with no contact.
- A mine of the team heard going off is looked into by the nearest merc with no contact.
- Hit by somebody he neither saw nor heard, a merc turns to where the push of the hit came from
  (`SPlayerController.HitFrom`: a direction, no place) and looks there for 2.5 s before he looks round.
- The seconds of a search (`SearchSeconds`) run from the arrival at the place. The walk there is left out, up to 20 s.
- In Disk Hunt each disk a spy carries makes them count as 250 uu nearer and adds to the hunt for them when they are lost.
  A merc walks over a disk that lies near when he has nothing better to do.
- The disk at home and, once a spy carries it, its drop zones are objectives to defend.
- A shape not made out after 1.5 s is walked up to. A hack still running 2 s after the first responder reached his
  vantage is walked onto. With several alarms each merc takes the one it is relatively nearest to.
- At a post the merc looks down the three longest open lines (600 uu or more, 45 degrees apart) in turn, with a
  glance at the objective one time in five; no overwatch with a spy believed within `ScopeSafeRange`.
- In a fight it walks in when its spread misses a body at that range (beyond 450 uu), backs away from a spy coming
  on within 300 uu. Normal side-steps too. A side-step lasts 0.45 to 1.25 s for Hard and Expert, 0.9 to 2 s for Normal,
  with a repeat or a stand now and then. It is taken only where his body has room and floor (`Strafe`). It makes his aim
  error 1.5 times as large. Aim lead is 0.14 s x LeadFactor.
- Motion tracking is used on the way to a noise only; the torch goes by the light at the feet or at the place
  searched (within 1200 uu), whichever is darker.
- A frag at a contact is rolled once per 4 s, before the arc is traced; the banked objective frag is open to every skill.

**Team talk and hearing.** A callout is one per enemy per 1.5 s, to the nearest 128 uu, heard 0.4 s later at the
earliest. A heard position is off by at least 6% of its distance.

**Movement.**
- The stuck clock runs only while the follower steers. A goal that keeps failing is retried after 1.5 s, 5 s, then
  every 15 s, keeping the places found blocked; the avoided place is 64 uu wide.
- A traversal that fails while the pawn was hit or crowded is tried once more before the link is left out for the side.
- Ladders and pipes: a pawn that took hold by itself on the way in goes straight to the climb; one already at the
  link's far level has done it; one at neither end plans again. On a ladder with no link in hand the follower takes
  over the route's ladder link when there is one near, else climbs one way until off it. (Before, a crouched bot
  that grabbed a ladder early was waited on for 4.5 s and the ladder written off, the fallback climb turned round
  near the top, and at the top the bot "walked into" the ladder again and fell down the hatch.)

**Event log** (`AiEventLog`, `AiController.Events`): the last 64 events of a bot: goal changes with every option's
score, links failed or interrupted with the phase and place, stuck walks. `SVM_AI_LOG=1` prints the new ones with an
inline host's 10 s bot status.

**Goal endings** (`AiGoalLog`, `AiBrain.Endings`): how each goal of a bot ended over the match. It was done, it failed, it was
left for something else, or the bot died on it. Each ending is counted with how far the goal had come and why, for example "hack
left on the way: hit x7 52s". The event log carries the reason on every goal change, and the report of a bot match lists the
totals. Nothing a bot decides reads it. A build with it played the same rounds (23 of 23, same seeds) as one without.

**Finding out what stops the bots on a map.** `SVM_WINRATE_LOG=1` adds each round's report and a line for every life of a spy:
where he was noticed and hit, by whom, and how he ended (`AiLifeTrace`). `SVM_WINRATE_TRACE=1` adds every decision with
its time and place.
