using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Game.Combat;

namespace OpenScctGame.Hud;

public enum HudSide
{
    Spy,
    Merc,
}

/// <summary>
/// The selected gadget. Unavailable (an OpenSCCT addition) means it cannot work on this level, like the camera network
/// without cameras.
/// </summary>
public sealed record HudGadget(string Name, int Charge, string MagmaIconName, int IconU, int IconV, bool Unavailable = false,
    byte MineHackPercent = 0, float RechargeRemaining = 0f, bool MineInReach = false);

/// <summary>
/// A hack from a distance (docs/REMOTE-HACKING.md), running or offered. Zone 0 is the fastest. Percent is -1 for a
/// panel, which has its own countdown.
/// </summary>
public readonly record struct HudRemoteHack(bool Running, int Zone, int Percent);

/// <summary>A countdown box, in whole seconds.</summary>
public readonly record struct HudCountdown(int Seconds);

/// <summary>
/// The trigger classes with an icon in SHud.BuildObjectivesAndTriggersList (game 0x10af80b0,
/// <see cref="HudMarkers.IconTile"/>). Other has no marker.
/// </summary>
public enum HudObjectiveKind
{
    /// <summary>SComputerObjectiveTrigger (terminals and laptops): the computer.</summary>
    Terminal,
    /// <summary>SFlag (the Story disk): the disc.</summary>
    Disk,
    /// <summary>SFlagDropZone: the down arrows.</summary>
    DropZone,
    /// <summary>SBombTargetObjectiveTrigger: the explosion.</summary>
    Bomb,
    /// <summary>SDisk (Disk Hunt): the server rack.</summary>
    HuntDisk,
    Other,
}

/// <summary>The pass of ASHud::ERDrawObjectives (game 0x10af8c00) that draws a marker.</summary>
public enum HudErRole
{
    /// <summary>An objective's trigger, shown inside the objective's zones.</summary>
    Trigger,
    /// <summary>The objective itself, shown while the viewer is outside its zones.</summary>
    Objective,
    /// <summary>A free SFlagDropZone, shown while it is triggering.</summary>
    DropZone,
    /// <summary>A Disk Hunt SDisk, shown when active or locked within 1500 uu.</summary>
    HuntDisk,
}

/// <summary>An Enhanced Reality marker.</summary>
public sealed record HudObjective(
    string Name,
    HudObjectiveKind Kind,
    FVector Location,
    bool Triggering,
    bool Locked,
    bool Taken,
    int Percent,
    HudErRole Role = HudErRole.Trigger,
    bool Alert = false);

public enum HudBlipKind
{
    Teammate,
    Enemy,
    Alarm,
}

public readonly record struct HudBlip(HudBlipKind Kind, FVector Location);

/// <summary>A row of the connected players list.</summary>
/// <param name="Rank">OpenScct.Net.Cosmetics.PlayerRank packed. 0 for guests and bots.</param>
public sealed record HudPlayerRow(string Name, int Team, bool Spectator, int ObjOrKills, int Lives, int Ping = 0, int Rank = 0);

/// <summary>The merc's reticle by weapon class.</summary>
public enum HudWeaponKind
{
    Rifle,
    Uzi,
    Shotgun,
}

/// <summary>What the objective counter counts.</summary>
public enum HudCounterMode
{
    Story,
    DeathMatch,
    DiskHunt,
    Kills,
}

/// <summary>The coop icon on the spy page (A_Coop, spec/hud/counters-and-prompts.md).</summary>
public enum HudCoopIcon
{
    None,
    OfferLadder,
    ClimbMate,
    LedgeHoist,
    BoostedUp,
}

/// <summary>The merc page's screen effects (spec/hud/screen-effects.md rules 9 to 16).</summary>
public sealed class HudMercEffects
{
    /// <summary>SHud.bPerturbation or the HUD's own damage perturbation.</summary>
    public bool Perturbed { get; set; }

    /// <summary>Shutdowns so far. A change starts one.</summary>
    public int ShutDowns { get; set; }

    /// <summary>SBasePawn.bStickyShocking and bStickyShockedInTheHead.</summary>
    public bool StickyShocking { get; set; }

    public bool StickyShockHead { get; set; }

    /// <summary>SBasePawn.CurrentRainVolume is set.</summary>
    public bool Wet { get; set; }

    /// <summary>The foam: bProjection, bNeigeDisp, TimeStopProj and TimeSnowToStay.</summary>
    public bool Projection { get; set; }

    public bool NeigeDisp { get; set; }

    public int TimeStopProj { get; set; }

    public int TimeSnowToStay { get; set; }

    /// <summary>Flashes so far. A change restarts the white-out.</summary>
    public int Flashes { get; set; }

    /// <summary>Pawn.bIsCrouched.</summary>
    public bool Crouched { get; set; }

    public void Clear()
    {
        Perturbed = StickyShocking = StickyShockHead = Wet = Projection = NeigeDisp = Crouched = false;
        ShutDowns = Flashes = TimeStopProj = TimeSnowToStay = 0;
    }
}

/// <summary>The spectator page (P_SpectatorMode, spec/hud/spectator-page.md).</summary>
public sealed class HudSpectator
{
    public bool Active { get; set; }

    /// <summary>SPlayerController.bGameEnded: the panel hides and the end banner shows.</summary>
    public bool GameEnded { get; set; }

    /// <summary>PRI.bOnlySpectator: a visitor and not a dead player.</summary>
    public bool Visitor { get; set; }

    public string Objectives { get; set; } = "";

    public string RemainingTime { get; set; } = "";

    /// <summary>A dead player's own lives or a visitor's watched player's. Empty keeps the last value.</summary>
    public string Lives { get; set; } = "";

    public bool ShowTeamLives { get; set; }

    public string TeamLives { get; set; } = "";

    public string Watched { get; set; } = "";

    public bool ShowWatching { get; set; }

    public bool ShowSwitchPlayer { get; set; }

    public string Tip { get; set; } = "";

    /// <summary>Seconds to the respawn (1 to 49), or 0 for none.</summary>
    public int RespawnIn { get; set; }

    /// <summary>No life left: "No respawn left."</summary>
    public bool NoRespawn { get; set; }

    public void Clear()
    {
        Active = GameEnded = Visitor = ShowTeamLives = ShowWatching = ShowSwitchPlayer = NoRespawn = false;
        Objectives = RemainingTime = Lives = TeamLives = Watched = Tip = "";
        RespawnIn = 0;
    }
}

/// <summary>Which binocular page is active (spec/hud/binoculars.md rule 1).</summary>
public enum HudBinocularMode
{
    None,

    /// <summary>The spy in s_Binoculars_Att.</summary>
    Spy,

    /// <summary>The merc's raised scope in s_Binoculars_Def, not while reloading.</summary>
    Merc,
}

/// <summary>An objective trigger in the spy's binoculars (spec/hud/binoculars.md rules 12 to 17).</summary>
public sealed record HudBinocularTarget(
    string Name,
    HudObjectiveKind Kind,
    FVector Location,
    bool Triggering,
    bool Locked,
    int Percent,
    bool Marked);

/// <summary>The state of the binocular pages (spec/hud/binoculars.md).</summary>
public sealed class HudBinoculars
{
    public HudBinocularMode Mode { get; set; }

    /// <summary>SPlayerController.fBinocularVisionFOV: 30, 20 or 10.</summary>
    public float Fov { get; set; } = 30f;

    /// <summary>SPlayerController.bHoldBreath (merc): centres the sights.</summary>
    public bool HoldBreath { get; set; }

    /// <summary>SPlayerController.BinocularHoldBreathTime: seconds of breath left, at most 5.</summary>
    public float BreathTime { get; set; } = 5f;

    /// <summary>Red sights for 0.4 s after the merc hits a pawn (fDateLastShootedPawn).</summary>
    public bool Hit { get; set; }

    /// <summary>The Hack prompt while SPlayerController.VoiceChatTarget is set.</summary>
    public string HackPrompt { get; set; } = "";

    /// <summary>The range finder's distance in uu, or null without a weapon.</summary>
    public float? Distance { get; set; }

    /// <summary>The merc's aim point, 1000 uu along MyDesiredRotation (SHud s_H_Binoculars_Def.PostRender).</summary>
    public FVector? AimLocation { get; set; }

    /// <summary>The spy's objective triggers (SHud.ObjectivesAndTriggersList without the objectives).</summary>
    public List<HudBinocularTarget> Targets { get; } = new();

    /// <summary>SHud.BinocularsAttLock, BinocularAttLocked and DropZone.</summary>
    public string LockText { get; set; } = "";

    public string LockedText { get; set; } = "";

    public string DropZoneText { get; set; } = "";

    public void Clear()
    {
        Mode = HudBinocularMode.None;
        Fov = 30f;
        HoldBreath = Hit = false;
        BreathTime = 5f;
        HackPrompt = LockText = LockedText = DropZoneText = "";
        Distance = null;
        AimLocation = null;
        Targets.Clear();
    }
}

/// <summary>A scoreboard row (spec/hud/scoreboard.md).</summary>
public sealed record HudScoreRow(string Name, int Team, bool Spectator, int ObjOrKills, int Kills, int Deaths, int Lives, int Ping, bool Local,
    int Rank = 0);

/// <summary>An objective on the mission status page (View_GameStatus).</summary>
public sealed record HudObjectiveLine(string Text, bool Done);

/// <summary>All the HUD pages show, filled by <see cref="HudSimReader"/> or a test. Pages read nothing else.</summary>
public sealed class HudSnapshot
{
    /// <summary>False without a local player.</summary>
    public bool Valid { get; set; }

    public HudSide Side { get; set; }

    public float TimeSeconds { get; set; }

    public bool HideHud { get; set; }

    public bool LifeOff { get; set; }

    public bool GadgetOff { get; set; }

    public bool TimeOff { get; set; }

    public bool AmmoOff { get; set; }

    public bool HasPawn { get; set; }

    public int Health { get; set; }

    public bool Poisoned { get; set; }

    /// <summary>The merc's protection against the shocker and its remaining time, from the server.</summary>
    public ShockImmunityView ShockImmunity { get; set; }

    public FVector PawnLocation { get; set; }

    /// <summary>|Pawn.Velocity| in uu/s. The spy's markers fade with it.</summary>
    public float PawnSpeed { get; set; }

    /// <summary>Controller yaw, 65536 units a turn.</summary>
    public int Yaw { get; set; }

    public float EnergyLevel { get; set; }

    public int EnergyLevelMax { get; set; }

    public bool CloakEngaged { get; set; }

    /// <summary>SPlayerController.bFastSpeed. The sneak icon shows while it is false.</summary>
    public bool FastSpeed { get; set; } = true;

    public bool HasWeapon { get; set; }
    public string ActiveWeaponName { get; set; } = "";

    public int ClipAmmo { get; set; }

    public int Ammo { get; set; }

    /// <summary>SWeaponDefense.ROFMode: 0 single, 1 burst, 2 auto.</summary>
    public int FireMode { get; set; }

    public string FireModeName { get; set; } = "";

    /// <summary>Whether the reticle shows: weapon drawn and SPlayerController.bNoReticule clear.</summary>
    public bool ShowReticle { get; set; }

    /// <summary>The reticle's spread frame, trunc(10 x accuracy / (MaxDispersion - MinDispersion)).</summary>
    public int ReticleFrame { get; set; }

    /// <summary>Red reticle for 0.4 s after the merc hits a pawn.</summary>
    public bool ReticleHit { get; set; }

    /// <summary>HUD.BallisticValue: the throw charge, 0 for none.</summary>
    public float Ballistic { get; set; }

    public int TeamGadgetSlots { get; set; }

    public HudGadget? Gadget { get; set; }

    public HudRemoteHack? RemoteHack { get; set; }

    /// <summary>The next step with the modem at a PS2 bomb target.</summary>
    public OpenScct.Game.Objectives.Ps2ModemStep Modem { get; set; }

    // Vision
    /// <summary>PlayerController.RendMap (34 night, 36 thermal, 37 motion, 38 EMF...).</summary>
    public int VisionMode { get; set; }

    public string VisionName { get; set; } = "";

    // Game clock (GRI)
    public int TimeLimit { get; set; }

    public int ElapsedTime { get; set; }

    public int ObjectivesLeft { get; set; }

    public int NumObjectives { get; set; }

    public HudCountdown? HackCountdown { get; set; }

    public List<HudCountdown> ObjectiveCountdowns { get; } = new();

    public List<HudObjective> Objectives { get; } = new();

    /// <summary>HUD.EnhancedRealityLevel is not 0, or the HUD's options force it.</summary>
    public bool EnhancedReality { get; set; }

    /// <summary>SHud.ObjectiveHackingSpy ("Under hacking") and ObjectiveSecuredSpy ("Access denied").</summary>
    public string HackingText { get; set; } = "";

    public string SecuredText { get; set; } = "";

    /// <summary>HUD.StrDistanceUnit and fDistanceUnit (metres per uu).</summary>
    public string DistanceUnit { get; set; } = "";

    public float DistanceScale { get; set; }

    // Messages (SHud stacks, oldest first)
    public List<string> SystemMessages { get; } = new();

    public List<string> StateMessages { get; } = new();

    public List<string> InfoMessages { get; } = new();

    public List<string> GameMessages { get; } = new();

    public List<HudBlip> Blips { get; } = new();

    /// <summary>SHud.MalfunctionGamePlayObjects: the spy's orange markers and the merc's alarm blips.</summary>
    public List<FVector> Gpos { get; } = new();

    // Interaction list (spies)
    public bool ShowInteractions { get; set; }

    public List<string> Interactions { get; } = new();

    public int SelectedInteraction { get; set; } = -1;

    public bool InteractionFocus { get; set; }

    public bool ShowPlayers { get; set; }

    public List<HudPlayerRow> Players { get; } = new();

    public int Lives { get; set; }

    // Speak / Hack prompt (spies)
    public string SpeakPrompt { get; set; } = "";

    // ---- merc page effects, reticle, prompts -------------------------------------------------------------------

    public HudMercEffects Merc { get; } = new();

    /// <summary>The merc's weapon class.</summary>
    public HudWeaponKind WeaponKind { get; set; }

    /// <summary>SPAWNDEFENSE.TorcheLaser.bInUse: the laser sight hides the reticle.</summary>
    public bool LaserOn { get; set; }

    /// <summary>SHud.SpotReticule (640 x 480 canvas units), or null for the page centre.</summary>
    public Godot.Vector2? SpotReticule { get; set; }

    /// <summary>When each sound arrow ends (HUD.*ArrowTime): left, right, top, bottom, forward, backward.</summary>
    public float[] ArrowTimes { get; } = new float[6];

    /// <summary>SHud.ReticuleMessage while it lasts.</summary>
    public string ReticleMessage { get; set; } = "";

    /// <summary>Seconds of the most urgent alarm, or null.</summary>
    public int? AlarmSeconds { get; set; }

    /// <summary>The objective counter's mode and text.</summary>
    public HudCounterMode CounterMode { get; set; }

    public string CounterText { get; set; } = "";

    /// <summary>The coop move icon (spies).</summary>
    public HudCoopIcon Coop { get; set; }

    /// <summary>SHud.sTutoMap: the tutorial message.</summary>
    public string Tutorial { get; set; } = "";

    // ---- spectator, scoreboard, status ---------------------------------------------------------------------

    public HudSpectator Spectator { get; } = new();

    /// <summary>Every player: spies, mercs, then spectators.</summary>
    public List<HudScoreRow> Score { get; } = new();

    /// <summary>The mission's objectives for the status page.</summary>
    public List<HudObjectiveLine> ObjectiveLines { get; } = new();

    /// <summary>Whether GRI.GameMode is a deathmatch, which counts kills.</summary>
    public bool DeathMatch { get; set; }

    /// <summary>The deathmatch respawn weapon, or null.</summary>
    public HudRespawnWeapon? RespawnWeapon { get; set; }

    /// <summary>The knock-out screen's text and seconds.</summary>
    public string SleepingText { get; set; } = "";

    public int SleepSeconds { get; set; }

    /// <summary>The binocular pages' state.</summary>
    public HudBinoculars Binoculars { get; } = new();

    public void Clear()
    {
        Valid = false;
        HideHud = LifeOff = GadgetOff = TimeOff = AmmoOff = false;
        HasPawn = false;
        Health = 0;
        Poisoned = false;
        ShockImmunity = default;
        PawnLocation = default;
        PawnSpeed = 0f;
        HackingText = SecuredText = DistanceUnit = "";
        EnhancedReality = false;
        DistanceScale = 0f;
        Yaw = 0;
        EnergyLevel = 0f;
        EnergyLevelMax = 0;
        CloakEngaged = false;
        RemoteHack = null;
        Modem = default;
        FastSpeed = true;
        HasWeapon = false;
        ActiveWeaponName = "";
        ClipAmmo = Ammo = FireMode = 0;
        FireModeName = "";
        ShowReticle = ReticleHit = false;
        ReticleFrame = 0;
        Ballistic = 0f;
        TeamGadgetSlots = 0;
        Gadget = null;
        VisionMode = 0;
        VisionName = "";
        TimeLimit = ElapsedTime = 0;
        ObjectivesLeft = NumObjectives = 0;
        HackCountdown = null;
        ObjectiveCountdowns.Clear();
        Objectives.Clear();
        SystemMessages.Clear();
        StateMessages.Clear();
        InfoMessages.Clear();
        GameMessages.Clear();
        Blips.Clear();
        Gpos.Clear();
        ShowInteractions = false;
        Interactions.Clear();
        SelectedInteraction = -1;
        InteractionFocus = false;
        ShowPlayers = false;
        Players.Clear();
        Lives = 0;
        SpeakPrompt = "";
        Merc.Clear();
        WeaponKind = HudWeaponKind.Rifle;
        LaserOn = false;
        SpotReticule = null;
        System.Array.Clear(ArrowTimes);
        ReticleMessage = "";
        AlarmSeconds = null;
        CounterMode = HudCounterMode.Story;
        CounterText = "";
        Coop = HudCoopIcon.None;
        Tutorial = "";
        Spectator.Clear();
        Score.Clear();
        ObjectiveLines.Clear();
        DeathMatch = false;
        RespawnWeapon = null;
        SleepingText = "";
        SleepSeconds = 0;
        Binoculars.Clear();
    }
}

/// <summary>Fills the HUD's snapshot each frame.</summary>
public interface IHudSource
{
    /// <summary>Fills a cleared <paramref name="snapshot"/>. Valid stays false without a local player.</summary>
    void Fill(HudSnapshot snapshot);
}
