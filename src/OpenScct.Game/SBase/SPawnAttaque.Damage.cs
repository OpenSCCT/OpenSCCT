using OpenScct.Core;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;
using CK = OpenScct.Game.Combat.K;

namespace OpenScct.Game.SBase;

// The spy's health refill pool, energy bar and regeneration tick (spec/combat/health.md, spec/equipment/spy-energy.md).
// The energy rules are in Equipment/SpyEnergy.cs.
public partial class SPawnAttaque
{
    internal int MineHacksUsed;

    /// <summary>Starts with no refill and full energy. The goggle glow comes first (goggle-glow.md rule 1).</summary>
    [Uc("SBase.SPawnAttaque.PostBeginPlay", Sha1 = "201580c45a704a2f61d45d41e048aa60bd8e90a2")]
    [Uc("SBase.SBasePawn.PostBeginPlay", Sha1 = "08637dbcdf555ce83c7b957ee2dfd6ca4a66196a")]
    [PortOf("uc:SBase.SBasePawn:PostBeginPlay", Spec = "spec/combat/health.md#rules")]
    [PortOf("uc:SBase.SBasePawn:PostBeginPlay", Spec = "spec/equipment/spy-energy.md#rules")]
    protected override void PostBeginPlay()
    {
        PawnVision.SpawnGoggleBeam(this);
        base.PostBeginPlay();
        NbPointsRefillable = 0;
        EnergyLevel = EnergyLevelMax;
        // Where the local player is a spy, the spy starts EMF hidden.
        RestoreSkins();
    }

    /// <summary>The spy's tick: TickNative with the default health, then the pawn tick with the refill.</summary>
    [Uc("SBase.SPawnAttaque.Tick", Sha1 = "fb2f8216d60724cc5500a39b7e9cc1a7a73d0d36")]
    [PortOf("uc:SBase.SPawnAttaque:Tick", Spec = "spec/combat/health.md#rules")]
    protected override void Tick(float DeltaTime)
    {
        TickNative(CK.DefaultHealth);
        base.Tick(DeltaTime);
        TickServerBattery();
    }

    /// <summary>
    /// TickNative (native 1414, stock 0x10af5cf0, replaced by Reloaded): only the screen glass effect
    /// (natives2-damage.md rule 9). The argument is ignored. SBasePawn.HealthTick.cs does the health refill.
    /// </summary>
    [UcNative("ASPawnAttaque::execTickNative", Exe = 0x10af5cf0)]
    [PortOf("nat:SBase.SPawnAttaque.TickNative", Spec = "spec/combat/health.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "execTickNative 0x10af5cf0: no health rule, the glass effect only")]
    public void TickNative(int DefaultHealth) => PawnVision.TickGlass(this);
}
