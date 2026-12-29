using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using EquipmentK = OpenScct.Game.Equipment.K;

namespace OpenScct.Server.Online;

/// <summary>An ability the host turns on or off in Alternate Mode (the AlternateModeSettings check boxes).</summary>
[Flags]
public enum AlternateAbility : ushort
{
    None = 0,
    SpyThermalVision = 1 << 0,
    SpyNightVision = 1 << 1,
    SpyGrab = 1 << 2,
    SpyElbow = 1 << 3,
    SpyLethalDrop = 1 << 4,
    MercEmfVision = 1 << 5,
    MercMotionTracking = 1 << 6,
    MercElbow = 1 << 7,
    MercLethalDrop = 1 << 8,
    MercTorch = 1 << 9,
    MercLaser = 1 << 10,
    MercBerserk = 1 << 11,
    MercCharge = 1 << 12,
    CinematicCamera = 1 << 13,

    /// <summary>A spy's grab never kills. Set for off, so rules saved before it keep the lethal grab.</summary>
    SpyNonLethalGrab = 1 << 14,

    /// <summary>The Shocker does not fire. Set for off, so rules saved before it keep the shot.</summary>
    SpyShockerDisabled = 1 << 15,
}

/// <summary>
/// Enhanced 4.0's Alternate Mode (Create Session's "Alternate" box and the AlternateModeSettings page,
/// spec/game/lobby-and-match-creation.md "Alternate Mode"): with it on, the host chooses which abilities each side
/// has, which of the eight gadgets of each side may be taken and how many gadget slots each side gets. Off, the match
/// uses the stock values (InitPersistentData), with Deathmatch's own gadget rule. Gadget masks: a set bit allows the
/// side's option of that index (STeamInfo.ClassInventory order), as SPersistentData.GetGadgetRestriction reads it.
/// </summary>
public readonly record struct AlternateRules(bool On, AlternateAbility Abilities, byte SpyGadgets, byte SpyGadgetCount, byte MercGadgets, byte MercGadgetCount)
{
    /// <summary>The page's untouched values: InitPersistentData's (every ability but the lethal drops, every gadget, four slots).</summary>
    [Provenance(ProvenanceKind.Decoded, "Engine.PersistentData.InitPersistentData; SPersistentData.InitPersistentData (no cinematic camera)")]
    public static AlternateRules Default { get; } = new(false, DefaultAbilities, EquipmentK.AllGadgetsAllowed, (byte)EquipmentK.GadgetSlots,
        EquipmentK.AllGadgetsAllowed, (byte)EquipmentK.GadgetSlots)
    { AdditionalSpyGadgets = STeamAttaquant.AllAdditionalGadgets };

    public byte AdditionalSpyGadgets { get; init; }

    /// <summary>Seconds added to every hack, 0 (the maps' own times) to <see cref="USPersistentData.MaxExtraHackSeconds"/>.</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT addition: the setting is not in the game files on hand")]
    public byte ExtraHackSeconds { get; init; }

    /// <summary>Seconds a full knock-out lasts, or 0 for the original's 7 (so older saved rules read as stock).</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT addition")]
    public byte KnockoutTime { get; init; }

    /// <summary>Spies cannot use the cloak. Set for off, so rules saved before it keep the cloak (every ability bit is taken).</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT addition")]
    public bool CloakDisabled { get; init; }

    /// <summary>Spies hack from a distance as in Double Agent (docs/REMOTE-HACKING.md). Rules saved before it read as off.</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT addition")]
    public bool RemoteHacking { get; init; }

    private readonly byte _mercWeaponsOff;

    /// <summary>
    /// The guns mercs cannot use, a bit for each of <see cref="MercPrimarySelection.Guns"/>. Set for off, so rules saved
    /// before it keep every gun. One always stays: with all of them off the rifle is on.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT addition")]
    public byte MercWeaponsOff
    {
        get => _mercWeaponsOff;
        init => _mercWeaponsOff = MercPrimarySelection.KeepOne(value);
    }

    /// <summary><see cref="KnockoutTime"/> with the stock value filled in.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int KnockoutSeconds => KnockoutTime == 0 ? USPersistentData.DefaultKnockoutSeconds : KnockoutTime;

    /// <summary>These rules with another knock-out time, kept in range.</summary>
    public AlternateRules WithKnockoutSeconds(int seconds)
    {
        int s = Math.Clamp(seconds, USPersistentData.MinKnockoutSeconds, USPersistentData.MaxKnockoutSeconds);
        return this with { KnockoutTime = (byte)(s == USPersistentData.DefaultKnockoutSeconds ? 0 : s) };
    }

    /// <summary>The abilities InitPersistentData gives: all but Lethal Drop Tech on both sides and the cinematic camera.</summary>
    public const AlternateAbility DefaultAbilities = AlternateAbility.SpyThermalVision | AlternateAbility.SpyNightVision |
        AlternateAbility.SpyGrab | AlternateAbility.SpyElbow | AlternateAbility.MercEmfVision | AlternateAbility.MercMotionTracking |
        AlternateAbility.MercElbow | AlternateAbility.MercTorch | AlternateAbility.MercLaser | AlternateAbility.MercBerserk |
        AlternateAbility.MercCharge;

    /// <summary>Every ability bit the page has.</summary>
    public const AlternateAbility AllAbilities = (AlternateAbility)((1 << 16) - 1);

    /// <summary>Most gadget slots the page's "Number of gadgets" offers.</summary>
    [Provenance(ProvenanceKind.Decoded, "GUI.AlternateModeSettings NbGadgetSpy / NbGadgetMerc MaxValue 4")]
    public const int MaxGadgetCount = 4;

    /// <summary>These rules with Clone and Mine Hack allowed.</summary>
    public AlternateRules WithAdditionalGadgets() => this with { AdditionalSpyGadgets = STeamAttaquant.AllAdditionalGadgets };

    /// <summary>Gadget options of each side on the page.</summary>
    public const int GadgetOptions = 8;

    /// <summary>The spy abilities in the page's order, with their captions (GUI.AlternateModeSettings).</summary>
    [Provenance(ProvenanceKind.Decoded, "GUI.AlternateModeSettings captions ThermalVision, NightVision, GrabPlayer, ElbowHit, LethalDropTech")]
    public static IReadOnlyList<(AlternateAbility Ability, string Caption)> SpyAbilityRows { get; } =
    [
        (AlternateAbility.SpyThermalVision, "Thermal Vision"),
        (AlternateAbility.SpyNightVision, "Night Vision"),
        (AlternateAbility.SpyGrab, "Grab Player"),
        (AlternateAbility.SpyElbow, "Elbow Hit"),
        (AlternateAbility.SpyLethalDrop, "Lethal Drop Tech"),
    ];

    /// <summary>The merc abilities in the page's order, with their captions (GUI.AlternateModeSettings).</summary>
    [Provenance(ProvenanceKind.Decoded, "GUI.AlternateModeSettings captions EMFVision, MotionTracking, ElbowHitMerc, LethalDropTechMErc, TorcheLight, LaserLight, Berserk, Charge")]
    public static IReadOnlyList<(AlternateAbility Ability, string Caption)> MercAbilityRows { get; } =
    [
        (AlternateAbility.MercEmfVision, "EMF Vision"),
        (AlternateAbility.MercMotionTracking, "Motion Tracking Vision"),
        (AlternateAbility.MercElbow, "Elbow Hit"),
        (AlternateAbility.MercLethalDrop, "Lethal Drop Tech"),
        (AlternateAbility.MercTorch, "Torch Light"),
        (AlternateAbility.MercLaser, "Laser Sight"),
        (AlternateAbility.MercBerserk, "Berserk"),
        (AlternateAbility.MercCharge, "Charge"),
    ];

    /// <summary>Deathmatch without Alternate Mode: spies only the flash bang (option 6), mercs only the flare launcher (option 7), one slot each.</summary>
    [Provenance(ProvenanceKind.Decoded, "GUI.Create_Match.ApplyMatchRules, Deathmatch branch: b_SPY_GadgetRestriction 64, b_MERC_GadgetRestriction 128, NBGadget 1")]
    private const byte DeathMatchSpyGadgets = 64;

    private const byte DeathMatchMercGadgets = 128;

    public bool Has(AlternateAbility ability) => (Abilities & ability) == ability;

    public AlternateRules With(AlternateAbility ability, bool on) => this with { Abilities = on ? Abilities | ability : Abilities & ~ability };

    /// <summary>Whether a side's gadget option is allowed (SPersistentData.GetGadgetRestriction).</summary>
    public bool GadgetAllowed(int team, int option) =>
        !(team == 0 && option == OpenScct.Game.Equipment.SpyCloak.LegacyGadgetOption) &&
        option >= 0 && option < (team == 0 ? STeamAttaquant.GadgetOptions : GadgetOptions) &&
        (((team == 0 ? SpyGadgets | (AdditionalSpyGadgets << GadgetOptions) : MercGadgets) >> option) & 1) != 0;

    [System.Text.Json.Serialization.JsonIgnore]
    public int AvailableSpyGadgets => BitOperations.PopCount((uint)(SpyGadgets & ~(1 << OpenScct.Game.Equipment.SpyCloak.LegacyGadgetOption))) +
        BitOperations.PopCount((uint)(AdditionalSpyGadgets & STeamAttaquant.AllAdditionalGadgets));

    /// <summary>A side's gadget option allowed or not (SetGadgetRestriction sets the page's checked boxes).</summary>
    public AlternateRules WithGadget(int team, int option, bool allowed)
    {
        if (option < 0 || option >= (team == 0 ? STeamAttaquant.GadgetOptions : GadgetOptions)) return this;
        if (option >= GadgetOptions)
        {
            int additionalBit = 1 << (option - GadgetOptions);
            return this with
            {
                AdditionalSpyGadgets = (byte)(allowed ? AdditionalSpyGadgets | additionalBit : AdditionalSpyGadgets & ~additionalBit),
            };
        }

        byte bit = (byte)(1 << option);
        byte mask = team == 0 ? SpyGadgets : MercGadgets;
        mask = allowed ? (byte)(mask | bit) : (byte)(mask & ~bit);
        return team == 0 ? this with { SpyGadgets = mask } : this with { MercGadgets = mask };
    }

    /// <summary>What the console and the descriptions call <see cref="MercPrimarySelection.Guns"/>, as <c>botweapon</c> does.</summary>
    public static IReadOnlyList<string> MercWeaponKeys { get; } = ["rifle", "uzi", "shotgun"];

    /// <summary>Whether mercs can use a gun (<see cref="MercPrimarySelection.Guns"/>).</summary>
    public bool MercWeaponAllowed(int gun) => ((MercWeaponsOff >> gun) & 1) == 0;

    /// <summary>It is the only gun left, which cannot be switched off.</summary>
    public bool IsLastMercWeapon(int gun) => MercWeaponAllowed(gun) &&
        BitOperations.PopCount(MercWeaponsOff) == MercPrimarySelection.Guns.Count - 1;

    /// <summary>A merc gun on or off. The last one stays on.</summary>
    public AlternateRules WithMercWeapon(int gun, bool allowed) =>
        gun < 0 || gun >= MercPrimarySelection.Guns.Count || (!allowed && IsLastMercWeapon(gun)) ? this
            : this with { MercWeaponsOff = (byte)(allowed ? MercWeaponsOff & ~(1 << gun) : MercWeaponsOff | (1 << gun)) };

    /// <summary>
    /// The values within the page's ranges: "Number of gadgets" is 0 to 4 and, when four or fewer gadgets are allowed,
    /// at most that many (AlternateModeSettings.SpyGadgetChange, MercGadgetChange).
    /// </summary>
    public AlternateRules Clamped() => this with
    {
        Abilities = Abilities & AllAbilities,
        KnockoutTime = WithKnockoutSeconds(KnockoutSeconds).KnockoutTime,
        ExtraHackSeconds = (byte)Math.Min((int)ExtraHackSeconds, USPersistentData.MaxExtraHackSeconds),
        AdditionalSpyGadgets = (byte)(AdditionalSpyGadgets & STeamAttaquant.AllAdditionalGadgets),
        SpyGadgetCount = (byte)Math.Clamp((int)SpyGadgetCount, 0, Math.Min(MaxGadgetCount, AvailableSpyGadgets)),
        MercGadgetCount = (byte)Math.Clamp((int)MercGadgetCount, 0, Math.Min(MaxGadgetCount, BitOperations.PopCount(MercGadgets))),
    };

    /// <summary>
    /// The host settings object as Create Session's Apply leaves it: Alternate Mode copies the page's values;
    /// without it the stock values (InitPersistentData), and in Deathmatch the lethal drop for spies, no merc EMF,
    /// motion tracking, laser or berserk, and one gadget a side (flash bang, flare launcher).
    /// </summary>
    [PortOf("uc:GUI.AlternateModeSettings:AlternateKeyEvent", Spec = "spec/game/lobby-and-match-creation.md#alternate-mode")]
    [PortOf("uc:GUI.Create_Match:ApplyMatchRules", Spec = "spec/game/lobby-and-match-creation.md#alternate-mode")]
    public void ApplyTo(USPersistentData pd, EGameMode mode)
    {
        ArgumentNullException.ThrowIfNull(pd);
        pd.bAlternateMode = On;
        if (!On)
        {
            pd.InitPersistentData();
            if (mode == EGameMode.GM_DeathMatch)
            {
                pd.bAvlb_SPY_LeathalDropTech = true;
                pd.bAvlb_MERC_EMFVision = false;
                pd.bAvlb_MERC_MotiontrackingVision = false;
                pd.bAvlb_MERC_Laser = false;
                pd.bAvlb_MERC_Berserk = false;
                pd.b_SPY_GadgetRestriction = DeathMatchSpyGadgets;
                pd.AdditionalSpyGadgets = 0;
                pd.b_SPY_NBGadget = 1;
                pd.b_MERC_GadgetRestriction = DeathMatchMercGadgets;
                pd.b_MERC_NBGadget = 1;
            }

            return;
        }

        AlternateRules r = Clamped();
        pd.bAvlb_SPY_ThermalVision = r.Has(AlternateAbility.SpyThermalVision);
        pd.bAvlb_SPY_NightVision = r.Has(AlternateAbility.SpyNightVision);
        pd.bAvlb_SPY_Grab = r.Has(AlternateAbility.SpyGrab);
        pd.bAvlb_SPY_Elbow = r.Has(AlternateAbility.SpyElbow);
        pd.bAvlb_SPY_LeathalDropTech = r.Has(AlternateAbility.SpyLethalDrop);
        pd.bAvlb_MERC_EMFVision = r.Has(AlternateAbility.MercEmfVision);
        pd.bAvlb_MERC_MotiontrackingVision = r.Has(AlternateAbility.MercMotionTracking);
        pd.bAvlb_MERC_Elbow = r.Has(AlternateAbility.MercElbow);
        pd.bAvlb_MERC_LeathalDropTech = r.Has(AlternateAbility.MercLethalDrop);
        pd.bAvlb_MERC_Torche = r.Has(AlternateAbility.MercTorch);
        pd.bAvlb_MERC_Laser = r.Has(AlternateAbility.MercLaser);
        pd.bAvlb_MERC_Berserk = r.Has(AlternateAbility.MercBerserk);
        pd.bAvlb_MERC_Charge = r.Has(AlternateAbility.MercCharge);
        pd.bAvlb_CinematicCamera = r.Has(AlternateAbility.CinematicCamera);
        pd.b_SPY_GadgetRestriction = r.SpyGadgets;
        pd.AdditionalSpyGadgets = r.AdditionalSpyGadgets;
        pd.b_SPY_NBGadget = r.SpyGadgetCount;
        pd.b_MERC_GadgetRestriction = r.MercGadgets;
        pd.b_MERC_NBGadget = r.MercGadgetCount;
        pd.ExtraHackSeconds = r.ExtraHackSeconds;
        pd.KnockoutSeconds = (byte)r.KnockoutSeconds;
        pd.NonLethalGrabs = r.Has(AlternateAbility.SpyNonLethalGrab);
        pd.ShockerDisabled = r.Has(AlternateAbility.SpyShockerDisabled);
        pd.CloakDisabled = r.CloakDisabled;
        pd.RemoteHacking = r.RemoteHacking;
        pd.MercWeaponsOff = r.MercWeaponsOff;
    }

    /// <summary>
    /// A running map's replication info and teams, as the page's validation writes them on the host (the GRI's
    /// switches and each side's gadget mask and slot count, which replicate to every client).
    /// </summary>
    public static void ApplyTo(GameReplicationInfo gri, USPersistentData pd)
    {
        ArgumentNullException.ThrowIfNull(gri);
        ArgumentNullException.ThrowIfNull(pd);
        gri.bAlternateMode = pd.bAlternateMode;
        gri.bAvlb_SPY_ThermalVision = pd.bAvlb_SPY_ThermalVision;
        gri.bAvlb_SPY_NightVision = pd.bAvlb_SPY_NightVision;
        gri.bAvlb_SPY_Grab = pd.bAvlb_SPY_Grab;
        gri.bAvlb_SPY_Elbow = pd.bAvlb_SPY_Elbow;
        gri.bAvlb_SPY_LeathalDropTech = pd.bAvlb_SPY_LeathalDropTech;
        gri.bAvlb_MERC_EMFVision = pd.bAvlb_MERC_EMFVision;
        gri.bAvlb_MERC_MotiontrackingVision = pd.bAvlb_MERC_MotiontrackingVision;
        gri.bAvlb_MERC_Elbow = pd.bAvlb_MERC_Elbow;
        gri.bAvlb_MERC_LeathalDropTech = pd.bAvlb_MERC_LeathalDropTech;
        gri.bAvlb_MERC_Torche = pd.bAvlb_MERC_Torche;
        gri.bAvlb_MERC_Laser = pd.bAvlb_MERC_Laser;
        gri.bAvlb_MERC_Berserk = pd.bAvlb_MERC_Berserk;
        gri.bAvlb_MERC_Charge = pd.bAvlb_MERC_Charge;
        gri.bAvlb_CinematicCamera = pd.bAlternateMode && pd.bAvlb_CinematicCamera;
        if (gri.Teams.Length > 0 && gri.Teams[0] is STeamInfo spies)
        {
            spies.bDisallowedInv = pd.b_SPY_GadgetRestriction;
            if (spies is STeamAttaquant attackers) attackers.TakeRules(pd);
            spies.iNBGadgets = pd.b_SPY_NBGadget;
        }

        if (gri.Teams.Length > 1 && gri.Teams[1] is STeamInfo mercs)
        {
            mercs.bDisallowedInv = pd.b_MERC_GadgetRestriction;
            if (mercs is STeamDefenseur defenders) defenders.TakeRules(pd);
            mercs.iNBGadgets = pd.b_MERC_NBGadget;
        }
    }

    /// <summary>
    /// The rules as one session option (part of <see cref="LobbySetup.ToOptions"/>), kept short because the setup
    /// line must stay under the control message's 512 bytes: <c>?SvmAlt=</c> then the original eleven hex digits and a trailing Spy gadget mask. The original fields are the switch (1),
    /// the abilities (4), the spy gadgets (2) and slots (1), the merc gadgets (2) and slots (1).
    /// Extra hack time follows as <c>?SvmHack=</c> seconds, only when it is not 0,
    /// and the knock-out time as <c>?SvmKo=</c> seconds, only when it is not the stock 7.
    /// <c>?SvmCloak=</c> is 1 for the cloak plus 2 for hacking from a distance. It follows only when that is not 1. The two
    /// share a key because the longest line has no room for another. Versions before the second read 2 and 3 as "cloak on".
    /// <c>?SvmGunsOff=</c> is the mask of <see cref="MercWeaponsOff"/>, only when a gun is off. Older versions ignore all four.
    /// </summary>
    public string ToOptions() => string.Create(CultureInfo.InvariantCulture,
        $"?SvmAlt={(On ? 1 : 0):X1}{(int)Abilities:X4}{SpyGadgets:X2}{SpyGadgetCount:X1}{MercGadgets:X2}{MercGadgetCount:X1}{AdditionalSpyGadgets:X1}") +
        (ExtraHackSeconds > 0 ? string.Create(CultureInfo.InvariantCulture, $"?SvmHack={ExtraHackSeconds}") : string.Empty) +
        (KnockoutTime > 0 ? string.Create(CultureInfo.InvariantCulture, $"?SvmKo={KnockoutTime}") : string.Empty) +
        (CloakDisabled || RemoteHacking ? string.Create(CultureInfo.InvariantCulture, $"?SvmCloak={(CloakDisabled ? 0 : 1) + (RemoteHacking ? 2 : 0)}") : string.Empty) +
        (MercWeaponsOff > 0 ? string.Create(CultureInfo.InvariantCulture, $"?SvmGunsOff={MercWeaponsOff}") : string.Empty);

    /// <summary>Reads the rules from options (as <see cref="ToOptions"/> writes them); a missing or bad value keeps <paramref name="fallback"/>.</summary>
    public static AlternateRules FromOptions(string options, AlternateRules fallback)
    {
        string text = UcOptions.ParseOption(options ?? string.Empty, "SvmAlt");
        if (text.Length is not (11 or 12) || !ulong.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong v))
        {
            return fallback;
        }

        byte additional = text.Length == 12 ? (byte)(v & 0xF) : STeamAttaquant.AllAdditionalGadgets;
        if (text.Length == 12) v >>= 4;
        return new AlternateRules(
            (v >> 40 & 0xF) != 0,
            (AlternateAbility)((int)(v >> 24 & 0xFFFF) & (int)AllAbilities),
            (byte)(v >> 16 & 0xFF),
            (byte)(v >> 12 & 0xF),
            (byte)(v >> 4 & 0xFF),
            (byte)(v & 0xF)) 
        {
            AdditionalSpyGadgets = additional,
            ExtraHackSeconds = (byte)Math.Clamp(UcOptions.GetIntOption(options!, "SvmHack", 0), 0, USPersistentData.MaxExtraHackSeconds),
            CloakDisabled = (UcOptions.GetIntOption(options!, "SvmCloak", 1) & 1) == 0,
            RemoteHacking = (UcOptions.GetIntOption(options!, "SvmCloak", 1) & 2) != 0,
            MercWeaponsOff = (byte)(UcOptions.GetIntOption(options!, "SvmGunsOff", 0) & 0xFF),
        }.WithKnockoutSeconds(UcOptions.GetIntOption(options!, "SvmKo", USPersistentData.DefaultKnockoutSeconds)).Clamped();
    }

    /// <summary>A short line for the setup's description: what differs from the stock values.</summary>
    public string Describe()
    {
        if (!On)
        {
            return string.Empty;
        }

        var off = new List<string>();
        foreach ((AlternateAbility a, string caption) in SpyAbilityRows)
        {
            if (Has(a) != DefaultAbilities.HasFlag(a))
            {
                off.Add((Has(a) ? "spy " : "no spy ") + caption);
            }
        }

        foreach ((AlternateAbility a, string caption) in MercAbilityRows)
        {
            if (Has(a) != DefaultAbilities.HasFlag(a))
            {
                off.Add((Has(a) ? "merc " : "no merc ") + caption);
            }
        }

        if (Has(AlternateAbility.SpyNonLethalGrab)) off.Add("no lethal spy grabs");
        if (Has(AlternateAbility.SpyShockerDisabled)) off.Add("no spy Shocker shots");
        if (CloakDisabled) off.Add("no spy cloak");
        if (RemoteHacking) off.Add("remote hacking");
        for (int g = 0; g < MercWeaponKeys.Count; g++)
            if (!MercWeaponAllowed(g)) off.Add("no merc " + MercWeaponKeys[g]);
        if (KnockoutTime > 0) off.Add(string.Create(CultureInfo.InvariantCulture, $"knock-out {KnockoutTime} s"));

        if (ExtraHackSeconds > 0)
        {
            off.Add(string.Create(CultureInfo.InvariantCulture, $"hacking +{ExtraHackSeconds} s"));
        }

        string gadgets = string.Create(CultureInfo.InvariantCulture,
            $"spy gadgets {AvailableSpyGadgets}/{STeamAttaquant.GadgetOptions - 1} ({SpyGadgetCount} slots), merc gadgets {BitOperations.PopCount(MercGadgets)}/8 ({MercGadgetCount} slots)");
        return ", alternate (" + (off.Count > 0 ? string.Join(", ", off) + ", " : string.Empty) + gadgets + ")";
    }
}
