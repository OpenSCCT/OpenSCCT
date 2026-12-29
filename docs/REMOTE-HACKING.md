# Remote hacking

An option of [Alternate Mode](MENUS.md#alternate-mode), off by default. With it on, spies hack the way they do in
*Double Agent*'s versus mode: from a distance, with a hacking unit in their hands, while they walk, crouch and turn. Only
the way of hacking changes. A hacked computer counts as it always did in *Chaos Theory*.

## How to use it

- Aim at a computer within 12 metres that you can see. The HUD shows the Use key and "Hack".
- Press Use. The spy raises the unit, which takes 0.6 s. Then the hack starts.
- Nearer is faster. The three signal bars show the zone.
- You can walk slowly, crouch and look around. Keep the computer in sight.
- Press Use again to stop. What was hacked stays hacked.
- Panels that have a hacking time can be hacked the same way. That takes twice as long as by hand.

The same keys work on a controller, since the option uses the ordinary Use action.

## Rules

| What | Value | Double Agent's evidence |
|---|---|---|
| Range and speed | up to 400 uu full speed, up to 700 uu half, up to 1200 uu a quarter | `GameReplicationInfo.iDistanceToHack` 400, 700, 1200 and `fMultForHack` 1.0, 0.5, 0.25. The zone test at `0x10dee750` takes the 3D distance from the pawn to the target |
| Sight | needed: from the camera or the eyes, to the target or 60 uu above or below it | `0x10def3e0` |
| Sight lost | forgiven for 1 s. After that the hack stops | `PipoGun.fLatenceTime` 1.0, used in `0x10defa90` |
| Aim | the target must be in the middle half of the screen to start. After that the view is free | `PipoGun.fSquareOfDetection` 0.5, tested by `0x10def170` only until `bTargetVerified` |
| Moving | walking, crouching, standing up and turning are fine. Top speed is 250 uu/s. The body faces the target | `execSpyWalkHacking_PawnMove` `0x10bbb050`, `PawnSpy.MaxSpeedWithWeapon` 250, turning to `HackedActor` at `0x10c227b0` |
| Jumping, falling, putting the unit away | stop it | `0x10bbb9a6` (to `SpyInTheAir`), `0x10bbb860` (to `SpyWalking`) |
| Grabbed, knocked out, dead, a gadget or weapon in use | stop it | `0x10dee530`, `0x10df0050`, `0x10dee990` |
| Progress | kept when the hack stops. It does not fall back | `PlayerReplicationInfo.fHackingPercent` (`+0x434`) only grows, at `0x10d975c0` |
| Several spies | can work on one computer. Their speeds add up | every spy with a unit on an objective is credited at `0x10d99710`, toward one team total |
| Mercs | see and hear an ordinary hack: message, alarm, red marker, percent | objective state `sOBJR_HACKING` at `0x10d99d60`: a voice for both sides at most every 3 s, the under-hacking material, the map's event and a sound |
| Panels | from a distance twice the time by hand, with the same zones | `HackingPanel.hackingDuration` 10, `hackingDurationDist` 20 |

The addresses are those of `SCDA_online.exe` from Enhanced SCDA Online 2.2 (image base `0x10900000`, SHA-256 starts
`5ab41100bf37`). Its code is the game's own. The Steam copy of the program is encrypted on disk. Property values come from
the packages in `SCDA-Online/System/PC`. The game's help texts say the same: "You can hack a terminal within 10 meters
providing you see it."

### What differs from Double Agent

- **Time.** Double Agent needs 25 s for 100 % in the nearest zone (`Mission.fPercentPerSecHack` 4.0). So does OpenSCCT,
  unless the map gives the computer a longer time by hand, which then counts. The host's additional hacking time comes on
  top.
- **Where progress is kept.** In Double Agent it belongs to the spy, who can go on at any terminal and has to bring the
  files home. Here it belongs to the computer, as in Chaos Theory.
- **Under a horizontal pipe.** Double Agent allows hacking there. OpenSCCT does not yet.
- **Other targets.** Double Agent can also hack generators, windows, lights, lasers and mercs. OpenSCCT has computers and
  panels only.

### Estimates

Marked `[Provenance(ProvenanceKind.Estimated, ...)]` in the code:

- A hit stops the hack. That is Chaos Theory's rule. Double Agent's hacking state has no damage handler of its own.
- A second press of Use lowers the unit. Double Agent puts it away with the weapon key.
- Among several targets the one nearest to the middle of the screen is taken. Double Agent's choice (`0x10deeeb0`) is not
  decoded.
- The server does not run a remote player's camera. It works out the camera's place from the pawn and the view. It
  accepts an aim 2.2 times as wide as the client's.
- The unit's model, its place on the arm and the whole first-person view of it.
- The order in which the fingers press. Double Agent draws it at random.

## In code

| Part | Where |
|---|---|
| Rule, setup line | `AlternateRules.RemoteHacking`, `SvmCloak` (1 for the cloak, 2 for this) |
| Range, sight, start, stop, progress | `Objectives/RemoteHacking.cs`. `Tick` runs on the server only |
| A computer's side | `SComputerObjectiveTrigger.Remote.cs`, through the game's own start, stop and take |
| Input, walk, camera | `SPlayerController.RemoteHack.cs`, called from the unarmed walk's `PlayerMove` |
| Pose | `Animation/RemoteHackPose.cs`, drawn by `ChannelPoseApplier`, `SpyFirstPersonHack` and the server's hit zones |
| Unit | `Views/HackingUnitView.cs` |
| HUD | `SpyHudPage.DrawRemoteHack` |
| Bots | `AI/SpyAi.RemoteHack.cs` |

The client asks with one reliable call, `ServerRemoteHack`, that names the target or nothing. The server checks the rule,
range, sight, aim and the spy's state itself. `SPawnAttaque.RemoteHackTarget` holds its answer and is replicated to
everyone, so late joiners and spectators see the pose. The owner's own arms go up at once and come down when the server
does not agree.

The rule and the target are two new replicated properties. They change the protocol hash
([NETCODE.md](NETCODE.md)). An older client is told to update when it joins. Demos recorded
before the change ask for the game version that recorded them.

## The animation

No file of Double Agent is shipped and none is needed. As with the [crawl](CRAWLSPACES.md), the pose is written as data in
the code and laid over the spy's own walk. The numbers were measured on Double Agent's clips on `SPY_01_SC4`
(`SC4_PERSO.ukx`):

| Clip | Taken from it |
|---|---|
| `0WaitSTSpFd2`, `0WaitCrSpFd2` | the direction of both upper arms, forearms and hands. The right forearm lies across in front of the face, the left hand supports it |
| `AimUpStSpFd2` | how far the arms follow a target above or below |
| `DrawStSpBg2`, `DrawStSpEd2` | 19 frames at 30 a second to raise and to lower |
| `Palm_Index_P` and its siblings | the right hand's fingers press one after another, 6 frames each, bent 14, 39 and 44 degrees |

`HackStAl*` are the hack by hand at an upright panel, not this one. While the unit is up the camera goes over the right
shoulder: 27 uu to the right and 30 back, crouched 10 back and 20 up. That is `ECM_SecondPerson` in Double Agent's
`ShadowStrikeSettings.ini`. Chaos Theory's camera of that name has the same numbers.

`--svm-smoke=play-remote-hack` plays all of it on SteeE and saves pictures ([TESTING-PLAY.md](TESTING-PLAY.md)).
