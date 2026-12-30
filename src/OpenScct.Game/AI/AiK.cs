using OpenScct.Game.Lighting;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// Numbers of the bots. The original has no bots: values marked Decoded or Measured come from the original game (the
/// rules the bots perceive and move by); the others are tuning choices of the bots, documented in docs/AI.md.
/// </summary>
public static class AiK
{
    // ---- the pawn lighting rule: OpenScct.Game.Lighting.ActorLightRules, shared with the renderer -------------

    public const int LE_Spotlight = ActorLightRules.LE_Spotlight;

    /// <summary>
    /// The merc torch's range (EchelonRange) and spot size at that range (SpotWidth and SpotHeight, half extents: the
    /// lit patch is 800 x 800 uu at the range, docs/RENDERING.md#spot-shadow-lights).
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "spec/equipment/merc-flashlight.md: EchelonRange 1500, SpotWidth / SpotHeight 400")]
    public const float TorchRange = 1500f;

    [Provenance(ProvenanceKind.Decoded, "spec/equipment/merc-flashlight.md: SpotWidth 400")]
    public const float TorchSpotSize = 400f;

    /// <summary>The torch's NearPlaneRatio (its apex sits 3.76 uu behind the light).</summary>
    [Provenance(ProvenanceKind.Decoded, "SBase.SGadTorche defaults NearPlaneRatio 0.0025")]
    public const float TorchNearPlaneRatio = 0.0025f;

    /// <summary>The torch light: brightness 304, hue 21, saturation 255.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/equipment/merc-flashlight.md: LightBrightness 304, LightHue 21, LightSaturation 255")]
    public const float TorchBrightness = 304f;

    [Provenance(ProvenanceKind.Decoded, "spec/equipment/merc-flashlight.md: LightHue 21")]
    public const byte TorchHue = 21;

    [Provenance(ProvenanceKind.Decoded, "spec/equipment/merc-flashlight.md: LightSaturation 255")]
    public const byte TorchSaturation = 255;

    /// <summary>Night vision's light boost on lit surfaces: 1.4 x 30 / 255.</summary>
    [Provenance(ProvenanceKind.Measured, "docs/RENDERING.md vision modes: mode 34 boost 1.4 x 30 / 255")]
    public const float NightBoost = 1.4f * 30f / 255f;

    /// <summary>Night vision's post gain: saturate(4 n L).</summary>
    [Provenance(ProvenanceKind.Decoded, "docs/RENDERING.md vision modes: mode 34 post saturate(4 n L)")]
    public const float NightGain = 4f;

    /// <summary>Thermal vision fades with view depth: 1 - viewZ / 5000.</summary>
    [Provenance(ProvenanceKind.Decoded, "docs/RENDERING.md vision modes: thermal Z pass (0, heat, 1 - viewZ / 5000)")]
    public const float ThermalRange = 5000f;

    /// <summary>Body detail retained by motion vision's blurred normal scene (bot perception tuning).</summary>
    public const float MotionSightFactor = 0.65f;

    /// <summary>The share of the light a distance asks for below which a body is part of the dark (bot perception tuning).</summary>
    public const float DarkestSeen = 0.125f;

    /// <summary>Below this speed (uu/s) a spy sits still, and shows this much less in poor light (bot perception tuning).</summary>
    public const float StillSpeed = 20f, StillSightFactor = 0.5f;

    /// <summary>A smoke cloud's effect radius (SSmokeEmitter.RadiusEffect) and life.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/equipment/smoke-grenade.md: RadiusEffect 300, LifeSpan 10")]
    public const float SmokeRadius = 300f;

    // ---- hearing (spec/native/make-noise.md, spec/native/audio.md) ----------------------------------------

    /// <summary>MakeNoise's repeat window, distance (squared) and loudness ratio per instigator slot.</summary>
    [Provenance(ProvenanceKind.Decoded, "CheckNoiseHearing 0x109f1a50: 0.2 s, 2500 uu^2, 0.9")]
    public const float NoiseRepeatSeconds = 0.2f;

    [Provenance(ProvenanceKind.Decoded, "CheckNoiseHearing 0x109f1a50: 2500 uu^2")]
    public const float NoiseRepeatDistanceSquared = 2500f;

    [Provenance(ProvenanceKind.Decoded, "CheckNoiseHearing 0x109f1a50: 0.9 x Loudness")]
    public const float NoiseRepeatRatio = 0.9f;

    [Provenance(ProvenanceKind.Decoded, "CheckNoiseHearing 0x109f1a50: slot reuse after 0.18 s")]
    public const float NoiseSlotSeconds = 0.18f;

    /// <summary>Pawn.HearingThreshold default: the bots' hearing radius of a noise of loudness 1.</summary>
    [Provenance(ProvenanceKind.Decoded, "Engine.u Pawn defaults HearingThreshold 2800")]
    public const float HearingThreshold = 2800f;

    /// <summary>A PlaySound radius of 0 reaches hearers as 80.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/native/audio.md rule 4: execPlaySound, ClientHearSound")]
    public const float SoundDefaultRadius = 80f;

    /// <summary>The listener roll-off: gain R / (R + 0.5 (d - R)) beyond the radius.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/native/audio.md rule 11: Default.ini Rolloff 0.5")]
    public const float SoundRolloff = 0.5f;

    // ---- movement facts the planner uses -------------------------------------------------------------------

    /// <summary>A place with no floor for mercs this near is out of their reach.</summary>
    [Provenance(ProvenanceKind.Estimated, "AI tuning: a merc's reach round the place he can stand")]
    public const float MercArmsReach = 150f;

    /// <summary>Spy and merc fall damage starts (Fell_MinHeightForDmg).</summary>
    [Provenance(ProvenanceKind.Decoded, "SPawnAttaque defaults Fell_MinHeightForDmg 600")]
    public const float SpyFallDamageHeight = 600f;

    /// <summary>The spy's camera hangs this far behind him (camera.md, the Walking mode).</summary>
    [Provenance(ProvenanceKind.Decoded, "camera.md mode table: Distance 250")]
    public const float SpyCameraDistance = 250f;

    [Provenance(ProvenanceKind.Decoded, "SPAWNDEFENSE defaults Fell_MinHeightForDmg 450")]
    public const float MercFallDamageHeight = 450f;

    /// <summary>
    /// Longest drop a spy plans: a little over its fall damage height (full damage at Fell_MaxHeightForDmg 1500), so a
    /// 700 uu drop costs a few points. SteeE's spies leave their roof this way.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "SPawnAttaque defaults Fell_MinHeightForDmg 600, Fell_MaxHeightForDmg 1500")]
    public const float SpyMaxDrop = 700f;

    /// <summary>Crouched collision heights (spy 50, merc 68) and the standing one (87.5); radius 35.</summary>
    [Provenance(ProvenanceKind.Decoded, "SBasePawn defaults CrouchHeight 50, CollisionHeight 87.5, CollisionRadius 35; SPAWNDEFENSE CrouchHeight 68")]
    public const float SpyCrouchHeight = 50f;

    /// <summary>The furthest down (about 3 degrees) a bot looks at a place on its own floor with nobody in sight.</summary>
    public const int PlacePitchMin = -546;

    /// <summary>A place this far (uu) below his feet is on another floor; nearer than the second he stands over it.</summary>
    public const float PlaceBelow = 60f, PlaceUnderfoot = 120f;

    [Provenance(ProvenanceKind.Decoded, "SPAWNDEFENSE defaults CrouchHeight 68")]
    public const float MercCrouchHeight = 68f;

    [Provenance(ProvenanceKind.Decoded, "SBasePawn defaults CollisionHeight 87.5")]
    public const float StandingHeight = 87.5f;

    [Provenance(ProvenanceKind.Decoded, "SBasePawn defaults CollisionRadius 35")]
    public const float PawnRadius = 35f;

    /// <summary>The ledge hang spot is 117 uu under the lip and 39 uu out from it.</summary>
    [Provenance(ProvenanceKind.Measured, "docs/spikes/R4-traversal.md spy-ledge-grab: hang at lip - 39 horizontally, LG z - 117")]
    public const float LedgeHangDrop = 117f;

    [Provenance(ProvenanceKind.Decoded, "SBasePawn defaults m_LedgeGrabArmsZone.X 39, m_LedgeGrabArmsRadius 40")]
    public const float LedgeHangReach = 39f;
    public const float LedgeArmsRadius = 40f;

    /// <summary>Lip heights above the floor a standing jump catches (container A: 263.5, caught at a 53.4 rise; JumpZ 610 rises 124).</summary>
    [Provenance(ProvenanceKind.Estimated, "from the hang spot (lip - 117), the standing location (floor + 89) and the 124 uu jump rise")]
    public const float LedgeJumpMin = 215f;

    [Provenance(ProvenanceKind.Estimated, "from the hang spot (lip - 117), the standing location (floor + 89) and the 124 uu jump rise")]
    public const float LedgeJumpMax = 320f;

    /// <summary>A ledge grab needs 24.5 uu from either end of the LG.</summary>
    [Provenance(ProvenanceKind.Decoded, "docs/PHYSICS.md CheckArmsZone: Ledge 24.5 end margin")]
    public const float LedgeEndMargin = 24.5f;

    /// <summary>Speeds (uu/s) the planner turns distances into time with.</summary>
    [Provenance(ProvenanceKind.Measured, "docs/spikes/R4-traversal.md: crouched 221.4, pipe 145, zip 423.3; run 385 (RunningSpeed)")]
    public const float CrouchSpeed = 221.4f;

    [Provenance(ProvenanceKind.Decoded, "SBasePawn defaults RunningSpeed 385")]
    public const float RunSpeed = 385f;

    [Provenance(ProvenanceKind.Measured, "docs/spikes/R4-traversal.md spy-pipe-climb-up: 145.0 uu/s")]
    public const float PipeClimbSpeed = 145f;

    [Provenance(ProvenanceKind.Measured, "docs/spikes/R4-traversal.md spy-zip-line-13: 423.3 uu/s")]
    public const float ZipSpeed = 423.3f;

    /// <summary>Ladder climb speed (uu/s), both ways.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/movement/ladder.md: SpeedForLadder 126")]
    public const float LadderSpeed = 126f;

    /// <summary>A ladder is caught from a spot this far out from its line on the climber's side.</summary>
    [Provenance(ProvenanceKind.Decoded, "PhysicsDriver.GE CheckLadderArms: K.GE.LadderSpot 35")]
    public const float LadderGrabOut = 35f;

    /// <summary>Getting on a ladder from the top starts from this far back from its line.</summary>
    [Provenance(ProvenanceKind.Decoded, "PhysicsDriver.GE CheckLadderFeet: K.GE.LadderTopSpot 72")]
    public const float LadderTopBack = 72f;

    /// <summary>Hand over hand speed (uu/s).</summary>
    [Provenance(ProvenanceKind.Measured, "spec/movement/pipe-horizontal.md: 105 uu/s measured for a request of 126")]
    public const float HohSpeed = 105f;

    /// <summary>The hand over hand move stops this far from the end of the bar.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/movement/pipe-horizontal.md physOnPipeH: stops 27 from an end")]
    public const float HohEndStop = 27f;

    /// <summary>
    /// Bar heights over the floor a standing jump catches: the HOH arm test wants the bar under 168 above the pawn's
    /// centre while it rises (centre at floor + 87.5, JumpZ 610 rises 124), and the bar over a standing pawn's head.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "CheckHOHArms (arms zone 128, height margin 40), standing centre 87.5, 124 uu jump rise")]
    public const float HohJumpMin = 190f;

    [Provenance(ProvenanceKind.Estimated, "CheckHOHArms (arms zone 128, height margin 40), standing centre 87.5, 124 uu jump rise")]
    public const float HohJumpMax = 360f;

    /// <summary>Where the jump to a bar is made: this far in from its end (the grab wants 35 from either end).</summary>
    public const float HohGrabIn = 80f;

    /// <summary>The walk-in before a jump to a bar, along the bar (a standing spy's body faces where he walks, and the move along the bar follows the body).</summary>
    public const float HohRunIn = 64f;

    /// <summary>Fence climb speed (uu/s), up, down and sideways.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/movement/fence.md OnFence: newAccel 120")]
    public const float FenceSpeed = 120f;

    /// <summary>Fence tops (over the floor on either side) the links take.</summary>
    public const float FenceMinHeight = 120f;

    public const float FenceMaxHeight = 900f;

    /// <summary>
    /// How high a floor may lie over a walker who stands against its side, jumps and holds forward (uu). With a ledge
    /// (LG) on the edge a spy gets higher: the feet catch it up to the first height, the waist or the arms up to the
    /// last.
    /// </summary>
    [Provenance(ProvenanceKind.Measured, "NavHopTests.AStandingJumpGetsOntoWhatThePlannerTakes: spy 120, merc 80, spy with an LG 328")]
    public const float SpyHopRise = 116f;

    public const float MercHopRise = 78f;

    public const float FeetLedgeRise = 88f;

    public const float LedgeReach = 326f;

    /// <summary>The highest rail a standing spy vaults (CheckBarrier: the rail at most 40 above the pawn's centre).</summary>
    [Provenance(ProvenanceKind.Measured, "NavHopTests: vaulted at 128, climbed at 136")]
    public const float BarrierHopRise = 129f;

    /// <summary>How far from the ends of a short fence it is climbed, besides the body's own radius.</summary>
    public const float FenceEndMargin = 15f;

    // ---- bot tuning (not values of the original) -------------------------------------------------------------

    /// <summary>Spacing of the navigation grid.</summary>
    public const float NavSpacing = 32f;

    /// <summary>Eye height above the pawn's centre (standing and crouched).</summary>
    public const float EyeHeightStanding = 60f;

    public const float EyeHeightCrouched = 30f;

    /// <summary>Seconds between two full decisions of a bot (difficulty scales it).</summary>
    public const float DecisionSeconds = 0.25f;

    /// <summary>Seconds between two sight checks of one target.</summary>
    public const float SightSeconds = 0.1f;

    /// <summary>A merc sees nothing for this long after a flash in his face.</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the after-image fades from 1 to 0 over 8 s; the first part of it hides everything")]
    public const float FlashedSeconds = 3f;

    /// <summary>From this near a merc sees an alarm snare for what it is.</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a small thing on a wall")]
    public const float SnareSeenRange = 400f;

    /// <summary>News of an enemy this near where he could have run to since the last is news of the same place (uu).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the coarseness of a shape, a noise and a call together")]
    public const float SameContactRange = 300f;

    /// <summary>Range at which a merc engages.</summary>
    public const float MercEngageRange = 2500f;

    /// <summary>A spy in sight with a clear shot within this of a merc going for a charge is fought first (uu).</summary>
    public const float BombThreatRange = 800f;

    /// <summary>Another merc must be this much nearer a charge to be the one who deals with it (uu).</summary>
    public const float BombNearerMargin = 300f;

    /// <summary>An enemy this near a person's team ping is what the ping is about, if he sees him (uu).</summary>
    public const float PingEnemyRange = 250f;

    /// <summary>How often a bot thinks of something to say (s).</summary>
    public const float TalkLookSeconds = 0.5f;

    /// <summary>The least time between two lines of one bot, and what a bot without teamwork adds to it (s).</summary>
    public const float TalkGapSeconds = 8f, TalkShyness = 12f;

    /// <summary>The least time between two lines of one side's bots (s).</summary>
    public const float TalkTeamSeconds = 6f;

    /// <summary>The same enemy is not told of again for this long, nor the same place (s).</summary>
    public const float TalkSameEnemySeconds = 10f, TalkSamePlaceSeconds = 20f;

    /// <summary>A noise worth a line was heard this clearly.</summary>
    public const float TalkHeardConfidence = 0.5f;

    /// <summary>Shots at a charge before the merc walks to it instead.</summary>
    public const int BombShotTries = 6;

    /// <summary>
    /// He plants nothing with a spy in sight within the first range (uu), or one he believes in this firmly within the
    /// second.
    /// </summary>
    public const float PlantSightRange = 2000f, PlantDoubt = 0.25f, PlantDoubtRange = 1000f;

    /// <summary>How far round a charge a merc looks for a place to shoot it from (the near ring first), the lines he traces a decision and the places he tries a ring.</summary>
    public const float BombStandNear = 700f, BombStandRange = 1500f;
    public const int BombStandTraces = 40, BombStandSample = 160;

    /// <summary>Way a place to shoot from must save over the spot the charge is removed at.</summary>
    public const float BombStandGain = 100f;

    /// <summary>What a shot at a charge and its removal by hand take, once he is there.</summary>
    public const float BombShotSeconds = 1.5f;
    public const float BombRemoveSeconds = 2f;

    /// <summary>
    /// Fuse seconds left over the way to the charge: under the first a spy in sight counts only when he is close, under
    /// the second not at all.
    /// </summary>
    public const float BombShortSpare = 8f;
    public const float BombNoSpare = 2.5f;

    /// <summary>A spy this near can stop a merc who hurries to a charge.</summary>
    public const float BombCloseThreat = 400f;

    /// <summary>With this left on the fuse every merc who may still make it goes for the charge.</summary>
    public const float BombAllHands = 9f;

    /// <summary>With less than this left he shoots at a far charge without raising the scope first.</summary>
    public const float BombScopeSeconds = 3f;

    /// <summary>How far he charges at a bomb, and the fuse under which he does so with a loaded rifle.</summary>
    public const float BombChargeReach = 450f;
    public const float BombChargeSeconds = 2f;

    /// <summary>Half the size of a planted charge as a target (uu).</summary>
    public const float BombHalfSize = 9f;

    /// <summary>Seconds between two callouts of the same enemy.</summary>
    public const float CalloutSeconds = 1.5f;

    /// <summary>A called position is rounded to this (uu).</summary>
    public const float CalloutGrid = 128f;

    /// <summary>The most noise in the choices of a bot whose leanings were set by hand, whatever its skill.</summary>
    public const float SetDecisionNoise = 0.08f;

    /// <summary>
    /// The will to help (<see cref="AiDifficulty.Teamwork"/>) up to which a merc bot plays for itself (Easy's), and from
    /// which it always shares the work out (Normal's). In between it goes its own way now and then, this long a time (s).
    /// </summary>
    public const float Loner = 0.1f, TeamPlayer = 0.5f, AloneSeconds = 20f;

    /// <summary>A callout reaches a team mate no sooner than this (s), whatever the teamwork.</summary>
    public const float CalloutDelay = 0.4f;

    /// <summary>A heard position is off by at least this share of its distance.</summary>
    public const float HearingBlur = 0.06f;

    /// <summary>Seconds of the target's motion a merc with LeadFactor 1 aims ahead by.</summary>
    public const float LeadSeconds = 0.14f;

    /// <summary>Seconds one roll for a frag at a contact stands.</summary>
    public const float FragRollSeconds = 4f;

    /// <summary>The least chance of that roll for a merc whose host chose grenades as his only gadget.</summary>
    public const float FragOnlyChance = 0.6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: below this (none of the presets) a merc leaves its equipment alone")]
    public const float MinGadgetUse = 0.15f;

    /// <summary>What a route pays per node right under a burning flare, falling to nothing at the edge of its light.</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the same weight as a believed merc close by")]
    public const float FlarePenalty = 60f;

    /// <summary>What his throw then scores above the usual one, so that the rifle does not win over it.</summary>
    public const float FragOnlyBonus = 0.5f;

    /// <summary>A place a walker stuck at is avoided with the nodes this near it (uu).</summary>
    public const float StuckAvoidRadius = 64f;

    /// <summary>How far (uu) a route keeps from a spot the walker felt somebody at (<see cref="NavFollower.Shun"/>).</summary>
    public const float ShunRadius = 90f;

    /// <summary>The torch lights a place this near (uu): its light there decides the torch, as the light at the feet does.</summary>
    public const float TorchReach = 1200f;

    /// <summary>A spread that misses a body by more than this at the target's range sends the merc closer (uu).</summary>
    public const float EngageMissWidth = 45f;

    /// <summary>The merc does not walk in nearer than this to tighten its fire (uu).</summary>
    public const float EngageCloseMin = 450f;

    /// <summary>A spy coming on within this is backed away from while firing (uu).</summary>
    public const float EngageBackOff = 300f;

    /// <summary>A sight line at least this long from a guard post is a way in worth watching (uu).</summary>
    public const float WatchLineMin = 600f;

    /// <summary>Seconds a merc looks at a shape it cannot make out before it walks up to it.</summary>
    public const float ShapeStareSeconds = 1.5f;

    /// <summary>Seconds at the vantage with the alarm still on before the responding merc walks onto the use spot.</summary>
    public const float RespondCloseSeconds = 2f;

    /// <summary>A played sound of a team mate with at least this radius is taken for gunfire (uu).</summary>
    public const float MateFireRadius = 1500f;

    /// <summary>Seconds a drawn decision noise is held on an option (0.75 to 1.25 times this).</summary>
    public const float OptionNoiseSeconds = 3.2f;

    /// <summary>Seconds a new goal is committed to: only an option better by <see cref="GoalCommitBonus"/> interrupts it.</summary>
    public const float GoalCommitSeconds = 1.5f;

    public const float GoalCommitBonus = 0.5f;

    /// <summary>The bonus of the current goal after the commitment.</summary>
    public const float GoalStayBonus = 0.15f;

    /// <summary>A spy believed this near a merc is his to check, whoever else is about (uu).</summary>
    public const float MercOwnGround = 900f;

    /// <summary>A spy believed this near an objective of a merc's sector is his to check (uu).</summary>
    public const float MercSectorReach = 1200f;

    /// <summary>Seconds of a rifle burst and the pause after it.</summary>
    public const float BurstSeconds = 0.3f;

    public const float BurstPause = 0.3f;

    /// <summary>A bullet line that stops within this distance of the aim point (uu) reaches the target: the floor under a lying body, the wall at his back.</summary>
    public const float ShotCoverSlack = 60f;

    /// <summary>How far outside a standing or crouched body's cylinder (uu) the world may stop a bullet that still counts as reaching it.</summary>
    public const float BodyShotMargin = 4f;

    /// <summary>Seconds a merc shoots at one spy without hurting him before he looks for a better spot: his chest in the open, and only a part of him showing.</summary>
    public const float FruitlessOpenSeconds = 4f;

    public const float FruitlessCoveredSeconds = 0.8f;

    /// <summary>Beyond this range (uu) misses are spread, not cover, and a merc does not move for them.</summary>
    public const float FruitlessRange = 900f;

    /// <summary>The longest a merc walks to a better spot before he tries his rifle again.</summary>
    public const float RepositionSeconds = 4f;

    /// <summary>A merc whose shot is blocked looks for a spot with a clear shot within this distance of the spy (uu).</summary>
    public const float ClearShotRadius = 1200f;

    /// <summary>Range at which a merc with the rifle's scope engages (uu): the scoped shot has no spread and no falloff.</summary>
    public const float MercScopeRange = 4500f;

    /// <summary>A merc bot raises the scope on a spy at least this far (uu), and lowers it when he is nearer than <see cref="ScopeLeaveRange"/>.</summary>
    public const float ScopeEnterRange = 1300f;

    public const float ScopeLeaveRange = 800f;

    /// <summary>With the scope up no other spy may be believed this close (uu): the view is 30 degrees wide and the merc can be grabbed.</summary>
    public const float ScopeSafeRange = 900f;

    /// <summary>The share of the difficulty's aim spread left through the scope (the picture is 2.9 times larger at 30 degrees).</summary>
    public const float ScopeSpreadFactor = 0.35f;

    /// <summary>A scoped shot is taken with the view within the spread plus this (degrees).</summary>
    public const float ScopeAimSlack = 0.35f;

    /// <summary>Seconds between two scoped shots (the scope allows one every 0.5 s).</summary>
    public const float ScopeShotSeconds = 0.6f;

    /// <summary>The fastest a bot turns the scoped view (degrees per second): the scope's aim is slow.</summary>
    public const float ScopeTurnDegrees = 90f;

    /// <summary>A guard post watches a sight line through the scope when one is open at least this far (uu).</summary>
    public const float OverwatchRange = 1800f;

    /// <summary>
    /// Furthest spy a merc bot charges (uu). The charge runs 1.0 s from 400 uu/s, gaining 750 uu/s each second up to
    /// 770 (melee-elbow-charge-berserk.md rules 16 and 18), about 650 uu on open floor; the bot keeps a margin for the
    /// spy stepping away.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "charge distance from the decoded ramp (400 to 770 uu/s, +750/s, 1.0 s) less a margin")]
    public const float MercChargeReach = 550f;

    /// <summary>Nearest spy a merc bot charges (uu): nearer, the Use key without forward (spin or elbow) does better.</summary>
    public const float MercChargeMin = 140f;

    /// <summary>
    /// Largest view error (degrees) at which a merc bot starts a charge: the charge heads along the view and homes
    /// only within the 0.8 cone (37 degrees) of the aim, so the bot lines up first.
    /// </summary>
    public const float MercChargeAimDegrees = 12f;

    /// <summary>A merc bot's elbow reach (uu): the game's 150 less a margin for the spy moving off.</summary>
    public const float MercElbowReach = 130f;

    /// <summary>Seconds between a merc bot's looks at a close-quarters chance (each look takes it by MeleeUse).</summary>
    public const float MeleeRollSeconds = 1f;

    /// <summary>A team mate this near (uu) keeps a merc bot from Use at close quarters: the spin hits team mates too.</summary>
    public const float MercSpinClearance = 220f;

    /// <summary>A merc holds fire when a teammate stands this close to the line of fire.</summary>
    public const float FriendlyClearance = 60f;

    /// <summary>Seconds a navigation link that failed is left out of plans.</summary>
    public const float BadLinkSeconds = 60f;

    /// <summary>Seconds the walk edges across a shut way (a closed door, a place a walker stuck at twice) are left out of plans.</summary>
    public const float BlockedEdgeSeconds = 60f;

    /// <summary>A walker stuck again within this distance (uu) and <see cref="StuckRepeatSeconds"/> of its last stuck place takes the way ahead as shut.</summary>
    public const float StuckRepeatRadius = 128f;

    /// <summary>See <see cref="StuckRepeatRadius"/>.</summary>
    public const float StuckRepeatSeconds = 20f;

    /// <summary>How far ahead (uu) a stuck walker looks for what shuts its way.</summary>
    public const float StuckProbe = 160f;

    /// <summary>Half the width (uu) of the line left out across a closed door (a double glass door is about 256 wide).</summary>
    public const float DoorBlockHalfWidth = 160f;

    /// <summary>Half the width (uu) of the line left out across a place a walker stuck at twice with no door in front.</summary>
    public const float StuckBlockHalfWidth = 64f;

    /// <summary>A walker about to drop waits up to this long for a teammate under the landing spot to move on.</summary>
    public const float DropYieldSeconds = 4f;

    /// <summary>How near the landing spot a teammate makes a dropping walker wait (two collision radii and the drift).</summary>
    public const float DropYieldRadius = 160f;

    /// <summary>
    /// A pawn counts as in a walker's way when the gap between the two cylinders along the walk is under this (uu): the
    /// walker steps around him instead of pushing into him.
    /// </summary>
    public const float PawnAheadGap = 40f;

    /// <summary>How far to the side of the walk line a pawn's cylinder may reach and still not be in the way (uu).</summary>
    public const float PawnPassMargin = 12f;

    /// <summary>
    /// A walker blocked by a pawn steps around him for at most this long before the usual stuck handling (a wiggle,
    /// then a new plan) takes over.
    /// </summary>
    public const float PawnSidestepSeconds = 3f;

    /// <summary>The wiggle that frees a stuck walker leaves out its jump with a pawn this near (uu between cylinders).</summary>
    public const float PawnNoJumpGap = 90f;

    /// <summary>Seconds from a goggle key to the clip's notify that starts or ends the mode (not measured).</summary>
    public const float GoggleClipSeconds = 0.5f;

    /// <summary>
    /// The heavy work all the bots of a level may do in one tick before the jobs that can wait are put off to the
    /// next tick (<see cref="AiWorld.BudgetSpent"/>), in graph nodes expanded. A node costs 0.1 to 0.45 us on a
    /// desktop (the larger the graph, the more), so this is one to three milliseconds. A tick then holds this
    /// much plus, at most, the one job that crossed the line, however many bots there are and whatever the map.
    /// </summary>
    public const int TickWorkBudget = 6000;

    /// <summary>What a line trace through the level counts for against <see cref="TickWorkBudget"/>, in graph nodes (measured: about 1.6 us).</summary>
    public const int TraceWork = 8;

    /// <summary>What a swept trace of a grenade's flight counts for, in graph nodes (measured: about 20 us).</summary>
    public const int SweptTraceWork = 100;

    /// <summary>
    /// A bot's sweep of its whole graph (<see cref="AiBrain.WholeGraphCosts"/>) answers for this long after it
    /// ends (s), from wherever the bot has walked to since: longer than the slowest decision period, so a choice
    /// that waited for the sweep finds it on its next look.
    /// </summary>
    public const float FieldFreshSeconds = 1f;

    /// <summary>What asking a route's penalty for a node counts for, in graph nodes (measured: up to 0.65 us with contacts and devices known).</summary>
    public const int PenaltyWork = 3;

    /// <summary>
    /// A bot's route search runs this many nodes at a time, checking the tick's budget between; it gets this many
    /// every tick even when the budget is spent, so a search always ends.
    /// </summary>
    public const int PlanChunkNodes = 1024;

    /// <summary>Route searches a side's bots may have under way at once (each holds storage the size of the graph).</summary>
    public const int PathSearches = 4;

    /// <summary>A route plan that waits for one of the side's searches is made at once after this many ticks in a row (0.1 s).</summary>
    public const int PlanWaitTicks = 6;

    /// <summary>
    /// How a body behind something see-through counts in EMF, by the share of its picture that is left: a body glows
    /// against a dim picture, so four tenths of it are as good as all (play choice).
    /// </summary>
    public const float EmfThroughGain = 2.5f;
}
