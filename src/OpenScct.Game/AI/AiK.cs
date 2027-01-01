using OpenScct.Game.Lighting;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// Numbers used by the bots. Those not marked Decoded or Measured are tuning choices, because the original has no bots
/// (docs/AI.md).
/// </summary>
public static class AiK
{
    // ---- the pawn lighting rule: OpenScct.Game.Lighting.ActorLightRules, shared with the renderer -------------

    public const int LE_Spotlight = ActorLightRules.LE_Spotlight;

    /// <summary>The merc torch's range (EchelonRange) and half extents there (SpotWidth, SpotHeight).</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/equipment/merc-flashlight.md: EchelonRange 1500, SpotWidth / SpotHeight 400")]
    public const float TorchRange = 1500f;

    [Provenance(ProvenanceKind.Decoded, "spec/equipment/merc-flashlight.md: SpotWidth 400")]
    public const float TorchSpotSize = 400f;

    /// <summary>The torch's NearPlaneRatio. Its apex sits 3.76 uu behind the light.</summary>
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

    /// <summary>Share of body detail left in motion vision's blurred scene (bot tuning).</summary>
    public const float MotionSightFactor = 0.65f;

    /// <summary>Share of the light needed at its distance below which a body is lost in the dark (tuning).</summary>
    public const float DarkestSeen = 0.125f;

    /// <summary>Speed below which a spy counts as still (uu/s), and how much less they then show.</summary>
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

    /// <summary>A spot with no merc floor within this distance is out of their reach (uu).</summary>
    [Provenance(ProvenanceKind.Estimated, "AI tuning: a merc's reach round the place he can stand")]
    public const float MercArmsReach = 150f;

    /// <summary>Height where spy and merc fall damage starts (Fell_MinHeightForDmg).</summary>
    [Provenance(ProvenanceKind.Decoded, "SPawnAttaque defaults Fell_MinHeightForDmg 600")]
    public const float SpyFallDamageHeight = 600f;

    /// <summary>Distance of the spy's camera behind them (camera.md, the Walking mode).</summary>
    [Provenance(ProvenanceKind.Decoded, "camera.md mode table: Distance 250")]
    public const float SpyCameraDistance = 250f;

    [Provenance(ProvenanceKind.Decoded, "SPAWNDEFENSE defaults Fell_MinHeightForDmg 450")]
    public const float MercFallDamageHeight = 450f;

    /// <summary>Longest drop a spy plans. Costs a little health. SteeE's spies need it to leave their roof.</summary>
    [Provenance(ProvenanceKind.Decoded, "SPawnAttaque defaults Fell_MinHeightForDmg 600, Fell_MaxHeightForDmg 1500")]
    public const float SpyMaxDrop = 700f;

    /// <summary>Crouched collision heights (spy 50, merc 68) and the standing one (87.5); radius 35.</summary>
    [Provenance(ProvenanceKind.Decoded, "SBasePawn defaults CrouchHeight 50, CollisionHeight 87.5, CollisionRadius 35; SPAWNDEFENSE CrouchHeight 68")]
    public const float SpyCrouchHeight = 50f;

    /// <summary>Farthest down (about 3 degrees) a bot looks at a place on its own floor with nobody in sight.</summary>
    public const int PlacePitchMin = -546;

    /// <summary>Depth below the feet of another floor, and the distance at which the bot stands over it (uu).</summary>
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

    /// <summary>Lip heights a standing jump catches (263.5 is caught at a 53.4 rise, JumpZ 610 rises 124).</summary>
    [Provenance(ProvenanceKind.Estimated, "from the hang spot (lip - 117), the standing location (floor + 89) and the 124 uu jump rise")]
    public const float LedgeJumpMin = 215f;

    [Provenance(ProvenanceKind.Estimated, "from the hang spot (lip - 117), the standing location (floor + 89) and the 124 uu jump rise")]
    public const float LedgeJumpMax = 320f;

    /// <summary>A ledge grab needs 24.5 uu from either end of the LG.</summary>
    [Provenance(ProvenanceKind.Decoded, "docs/PHYSICS.md CheckArmsZone: Ledge 24.5 end margin")]
    public const float LedgeEndMargin = 24.5f;

    /// <summary>Speeds used to turn distances into time (uu/s).</summary>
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

    /// <summary>Distance from a ladder's line, on the climber's side, from which it is caught.</summary>
    [Provenance(ProvenanceKind.Decoded, "PhysicsDriver.GE CheckLadderArms: K.GE.LadderSpot 35")]
    public const float LadderGrabOut = 35f;

    /// <summary>Distance back from a ladder's line from which to get on at the top.</summary>
    [Provenance(ProvenanceKind.Decoded, "PhysicsDriver.GE CheckLadderFeet: K.GE.LadderTopSpot 72")]
    public const float LadderTopBack = 72f;

    /// <summary>Hand over hand speed (uu/s).</summary>
    [Provenance(ProvenanceKind.Measured, "spec/movement/pipe-horizontal.md: 105 uu/s measured for a request of 126")]
    public const float HohSpeed = 105f;

    /// <summary>The hand over hand move stops this far from the end of the bar.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/movement/pipe-horizontal.md physOnPipeH: stops 27 from an end")]
    public const float HohEndStop = 27f;

    /// <summary>Bar heights a standing jump catches: above the head, under 168 from the risen centre (HOH).</summary>
    [Provenance(ProvenanceKind.Estimated, "CheckHOHArms (arms zone 128, height margin 40), standing centre 87.5, 124 uu jump rise")]
    public const float HohJumpMin = 190f;

    [Provenance(ProvenanceKind.Estimated, "CheckHOHArms (arms zone 128, height margin 40), standing centre 87.5, 124 uu jump rise")]
    public const float HohJumpMax = 360f;

    /// <summary>Where the jump to a bar is made: this far in from its end. The grab needs 35 from either end.</summary>
    public const float HohGrabIn = 80f;

    /// <summary>Walk-in along the bar before the jump, because the body must face along the bar.</summary>
    public const float HohRunIn = 64f;

    /// <summary>Fence climb speed (uu/s), up, down and sideways.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/movement/fence.md OnFence: newAccel 120")]
    public const float FenceSpeed = 120f;

    /// <summary>Fence heights, over the floor on either side, that get a link.</summary>
    public const float FenceMinHeight = 120f;

    public const float FenceMaxHeight = 900f;

    /// <summary>How high a jump with forward gets onto a floor, and onto a ledge (LG) by feet or arms (uu).</summary>
    [Provenance(ProvenanceKind.Measured, "NavHopTests.AStandingJumpGetsOntoWhatThePlannerTakes: spy 120, merc 80, spy with an LG 328")]
    public const float SpyHopRise = 116f;

    public const float MercHopRise = 78f;

    public const float FeetLedgeRise = 88f;

    public const float LedgeReach = 326f;

    /// <summary>The highest rail a standing spy vaults (CheckBarrier: at most 40 above the pawn's centre).</summary>
    [Provenance(ProvenanceKind.Measured, "NavHopTests: vaulted at 128, climbed at 136")]
    public const float BarrierHopRise = 129f;

    /// <summary>Distance kept from the ends of a short fence when climbing it, besides the body's radius.</summary>
    public const float FenceEndMargin = 15f;

    // ---- bot tuning (not values of the original) -------------------------------------------------------------

    /// <summary>Spacing of the navigation grid.</summary>
    public const float NavSpacing = 32f;

    /// <summary>Eye height above the pawn's centre (standing and crouched).</summary>
    public const float EyeHeightStanding = 60f;

    public const float EyeHeightCrouched = 30f;

    /// <summary>Seconds between two full decisions of a bot. Difficulty scales it.</summary>
    public const float DecisionSeconds = 0.25f;

    /// <summary>Seconds between two sight checks of one target.</summary>
    public const float SightSeconds = 0.1f;

    /// <summary>How long a merc is blind after a flash in the face (s).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the after-image fades from 1 to 0 over 8 s; the first part of it hides everything")]
    public const float FlashedSeconds = 3f;

    /// <summary>Distance within which a merc recognises an alarm snare (uu).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a small thing on a wall")]
    public const float SnareSeenRange = 400f;

    /// <summary>Reports this close to where the enemy could have run count as the same place (uu).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the coarseness of a shape, a noise and a call together")]
    public const float SameContactRange = 300f;

    /// <summary>Range at which a merc engages.</summary>
    public const float MercEngageRange = 2500f;

    /// <summary>Another merc must be this much closer to a charge to take it over (uu).</summary>
    public const float BombNearerMargin = 300f;

    /// <summary>An enemy the bot sees this close to a person's team ping is what the ping is about (uu).</summary>
    public const float PingEnemyRange = 250f;

    /// <summary>How often a bot looks for something to say (s).</summary>
    public const float TalkLookSeconds = 0.5f;

    /// <summary>Shortest time between two lines of one bot, and what a bot without teamwork adds to it (s).</summary>
    public const float TalkGapSeconds = 8f, TalkShyness = 12f;

    /// <summary>Shortest time between two lines of one side's bots (s).</summary>
    public const float TalkTeamSeconds = 6f;

    /// <summary>How long the same enemy, or the same place, is not reported again (s).</summary>
    public const float TalkSameEnemySeconds = 10f, TalkSamePlaceSeconds = 20f;

    /// <summary>Confidence from which a noise is worth reporting.</summary>
    public const float TalkHeardConfidence = 0.5f;

    /// <summary>Shots at a charge before the merc walks to it.</summary>
    public const int BombShotTries = 6;

    /// <summary>No planting with a spy in sight within the first range or believed within the second (uu).</summary>
    public const float PlantSightRange = 2000f, PlantDoubt = 0.25f, PlantDoubtRange = 1000f;

    /// <summary>Rings around a charge to shoot it from, lines traced per decision and places tried per ring.</summary>
    public const float BombStandNear = 700f, BombStandRange = 1500f;
    public const int BombStandTraces = 40, BombStandSample = 160;

    /// <summary>Walking distance such a place must save over going to the charge.</summary>
    public const float BombStandGain = 100f;

    /// <summary>With this left on the fuse every merc who can still make it goes for the charge (s).</summary>
    public const float BombAllHands = 9f;

    /// <summary>With less than this left the merc shoots at a far charge without raising the scope (s).</summary>
    public const float BombScopeSeconds = 3f;

    /// <summary>Reach of a charge attack on a bomb, and the fuse below which a loaded merc uses it.</summary>
    public const float BombChargeReach = 450f;
    public const float BombChargeSeconds = 2f;

    /// <summary>Half the size of a planted charge as a target (uu).</summary>
    public const float BombHalfSize = 9f;

    /// <summary>Seconds between two callouts of the same enemy.</summary>
    public const float CalloutSeconds = 1.5f;

    /// <summary>A called position is rounded to this (uu).</summary>
    public const float CalloutGrid = 128f;

    /// <summary>Most decision noise for a bot whose leanings the host set, whatever its skill.</summary>
    public const float SetDecisionNoise = 0.08f;

    /// <summary>Teamwork up to which a merc plays alone, from which never, and how long in between (s).</summary>
    public const float Loner = 0.1f, TeamPlayer = 0.5f, AloneSeconds = 20f;

    /// <summary>Shortest delay before a callout reaches a teammate (s), whatever the teamwork.</summary>
    public const float CalloutDelay = 0.4f;

    /// <summary>A heard position is off by at least this share of its distance.</summary>
    public const float HearingBlur = 0.06f;

    /// <summary>How far ahead of the target's motion a merc with LeadFactor 1 aims (s).</summary>
    public const float LeadSeconds = 0.14f;

    /// <summary>How long one roll for a frag at a contact holds (s).</summary>
    public const float FragRollSeconds = 4f;

    /// <summary>Lowest chance of that roll for a merc whose only gadget is grenades.</summary>
    public const float FragOnlyChance = 0.6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: below this (none of the presets) a merc leaves its equipment alone")]
    public const float MinGadgetUse = 0.15f;

    /// <summary>Route cost per node right under a burning flare. Falls to nothing at the edge of its light.</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the same weight as a believed merc close by")]
    public const float FlarePenalty = 60f;

    /// <summary>Added to the score of that merc's throw, so the rifle does not win over it.</summary>
    public const float FragOnlyBonus = 0.5f;

    /// <summary>Nodes this close to a place where a walker got stuck are avoided too (uu).</summary>
    public const float StuckAvoidRadius = 64f;

    /// <summary>Distance a route keeps from a spot where the walker bumped into somebody.</summary>
    public const float ShunRadius = 90f;

    /// <summary>Within this distance the light ahead also decides about the torch (uu).</summary>
    public const float TorchReach = 1200f;

    /// <summary>A spread that misses a body by more than this makes the merc move closer (uu).</summary>
    public const float EngageMissWidth = 45f;

    /// <summary>Closest a merc walks in to tighten its fire (uu).</summary>
    public const float EngageCloseMin = 450f;

    /// <summary>A spy coming closer than this is backed away from while firing (uu).</summary>
    public const float EngageBackOff = 300f;

    /// <summary>Shortest sight line from a guard post that is worth watching (uu).</summary>
    public const float WatchLineMin = 600f;

    /// <summary>How long a merc looks at an unclear shape before walking up to it (s).</summary>
    public const float ShapeStareSeconds = 1.5f;

    /// <summary>Wait at the vantage with the alarm still on before walking onto the use spot (s).</summary>
    public const float RespondCloseSeconds = 2f;

    /// <summary>A teammate's sound with at least this radius is taken for gunfire (uu).</summary>
    public const float MateFireRadius = 1500f;

    /// <summary>How long decision noise is held (s), times 0.75 to 1.25.</summary>
    public const float OptionNoiseSeconds = 3.2f;

    /// <summary>How long only an option better by <see cref="GoalCommitBonus"/> interrupts a new goal (s).</summary>
    public const float GoalCommitSeconds = 1.5f;

    public const float GoalCommitBonus = 0.5f;

    /// <summary>Bonus of the current goal after that.</summary>
    public const float GoalStayBonus = 0.15f;

    /// <summary>A spy believed this close to a merc is that merc's to check, whoever else is near (uu).</summary>
    public const float MercOwnGround = 900f;

    /// <summary>A spy believed this close to an objective in a merc's sector is that merc's to check (uu).</summary>
    public const float MercSectorReach = 1200f;

    /// <summary>Seconds of a rifle burst and the pause after it.</summary>
    public const float BurstSeconds = 0.3f;

    public const float BurstPause = 0.3f;

    /// <summary>A bullet that stops this close to the aim point still reaches it (uu), as on the floor.</summary>
    public const float ShotCoverSlack = 60f;

    /// <summary>How far outside a body's cylinder a bullet may stop and still count as a hit (uu).</summary>
    public const float BodyShotMargin = 4f;

    /// <summary>Time without damage before finding a better spot (s), for an open chest and for a part.</summary>
    public const float FruitlessOpenSeconds = 4f;

    public const float FruitlessCoveredSeconds = 0.8f;

    /// <summary>Beyond this range misses come from spread, so the merc does not move for them (uu).</summary>
    public const float FruitlessRange = 900f;

    /// <summary>Longest walk to a better spot before the merc tries the rifle again (s).</summary>
    public const float RepositionSeconds = 4f;

    /// <summary>How far from the spy to look for a spot with a clear shot (uu).</summary>
    public const float ClearShotRadius = 1200f;

    /// <summary>Engagement range with the scope (uu). A scoped shot has no spread and no falloff.</summary>
    public const float MercScopeRange = 4500f;

    /// <summary>Distance from which the scope is raised on a spy (uu).</summary>
    public const float ScopeEnterRange = 1300f;

    public const float ScopeLeaveRange = 800f;

    /// <summary>No scope with another spy believed this close (uu). The view is only 30 degrees wide.</summary>
    public const float ScopeSafeRange = 900f;

    /// <summary>Share of the aim spread left through the scope (2.9 times larger picture).</summary>
    public const float ScopeSpreadFactor = 0.35f;

    /// <summary>A scoped shot is taken when the view is within the spread plus this (degrees).</summary>
    public const float ScopeAimSlack = 0.35f;

    /// <summary>Seconds between two scoped shots (the scope allows one every 0.5 s).</summary>
    public const float ScopeShotSeconds = 0.6f;

    /// <summary>Fastest turn of the scoped view (degrees per second).</summary>
    public const float ScopeTurnDegrees = 90f;

    /// <summary>Shortest open sight line that a guard post watches through the scope (uu).</summary>
    public const float OverwatchRange = 1800f;

    /// <summary>Longest charge (uu). It covers about 650 (melee-elbow-charge-berserk.md rules 16 and 18).</summary>
    [Provenance(ProvenanceKind.Estimated, "charge distance from the decoded ramp (400 to 770 uu/s, +750/s, 1.0 s) less a margin")]
    public const float MercChargeReach = 550f;

    /// <summary>Nearest spy a merc charges (uu). Closer, the spin or elbow works better.</summary>
    public const float MercChargeMin = 140f;

    /// <summary>Largest view error for a charge (degrees). It only homes within 37 degrees.</summary>
    public const float MercChargeAimDegrees = 12f;

    /// <summary>A merc bot's elbow reach (uu): the game's 150 less a margin for a moving spy.</summary>
    public const float MercElbowReach = 130f;

    /// <summary>Seconds between two looks at a close-quarters opening. Each look takes it by MeleeUse.</summary>
    public const float MeleeRollSeconds = 1f;

    /// <summary>No Use at close quarters with a teammate this close (uu). The spin hits teammates too.</summary>
    public const float MercSpinClearance = 220f;

    /// <summary>A merc holds fire when a teammate is this close to the line of fire (uu).</summary>
    public const float FriendlyClearance = 60f;

    /// <summary>How long a failed navigation link is left out of plans (s).</summary>
    public const float BadLinkSeconds = 60f;

    /// <summary>How long edges across a shut way are left out of plans (s).</summary>
    public const float BlockedEdgeSeconds = 60f;

    /// <summary>Getting stuck again this close (uu) and this soon (s) means that the way ahead is shut.</summary>
    public const float StuckRepeatRadius = 128f;

    /// <summary>See <see cref="StuckRepeatRadius"/>.</summary>
    public const float StuckRepeatSeconds = 20f;

    /// <summary>How far ahead a stuck walker looks for the obstacle (uu).</summary>
    public const float StuckProbe = 160f;

    /// <summary>Half the width blocked across a closed door (uu). A double glass door is about 256 wide.</summary>
    public const float DoorBlockHalfWidth = 160f;

    /// <summary>Half the width blocked where a walker got stuck twice with no door in front (uu).</summary>
    public const float StuckBlockHalfWidth = 64f;

    /// <summary>Longest wait before a drop for a teammate below to move away (s).</summary>
    public const float DropYieldSeconds = 4f;

    /// <summary>A teammate this close to the landing spot makes the walker wait (uu).</summary>
    public const float DropYieldRadius = 160f;

    /// <summary>Gap along the walk under which a pawn is in the way (uu).</summary>
    public const float PawnAheadGap = 40f;

    /// <summary>How close a pawn may be to the walk line from the side without being in the way (uu).</summary>
    public const float PawnPassMargin = 12f;

    /// <summary>Longest time a walker steps around a pawn before the stuck handling takes over (s).</summary>
    public const float PawnSidestepSeconds = 3f;

    /// <summary>A stuck walker does not try jumping with a pawn this close (uu between cylinders).</summary>
    public const float PawnNoJumpGap = 90f;

    /// <summary>Seconds from a goggle key to the clip's notify that switches the mode (not measured).</summary>
    public const float GoggleClipSeconds = 0.5f;

    /// <summary>Heavy work all bots of a level may do per tick, in graph nodes (0.1 to 0.45 us each).</summary>
    public const int TickWorkBudget = 6000;

    /// <summary>Budget cost of a line trace, in graph nodes (measured: about 1.6 us).</summary>
    public const int TraceWork = 8;

    /// <summary>Cost of a swept trace of a grenade's flight, in graph nodes (measured: about 20 us).</summary>
    public const int SweptTraceWork = 100;

    /// <summary>How long a whole-graph sweep stays usable (s). Longer than the slowest decision period.</summary>
    public const float FieldFreshSeconds = 1f;

    /// <summary>Budget cost of asking a penalty for a node, in graph nodes (measured: up to 0.65 us).</summary>
    public const int PenaltyWork = 3;

    /// <summary>Nodes a search runs every tick even over budget, so that it always ends.</summary>
    public const int PlanChunkNodes = 1024;

    /// <summary>Route searches a side may have running at once. Each holds storage the size of the graph.</summary>
    public const int PathSearches = 4;

    /// <summary>Ticks a route plan waits for a free search before it is made at once (0.1 s).</summary>
    public const int PlanWaitTicks = 6;

    /// <summary>Gain on a body seen through something in EMF, where it glows against a dim picture (tuning).</summary>
    public const float EmfThroughGain = 2.5f;
}
