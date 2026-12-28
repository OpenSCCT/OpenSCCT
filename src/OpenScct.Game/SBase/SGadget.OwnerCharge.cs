using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

/// <summary>
/// The server's account of a remote owner's charges (spec/equipment/gadget-natives.md, "Server checks"; an OpenSCCT
/// addition). In the original the owner reports each charge he spends or gets back, and the server believes him. Here
/// the use itself costs the charge. His reports still move <c>Charge</c> as before, so the replicated count an honest
/// owner sees is unchanged, but each one is settled against a use or a refill the server knows of.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT server checks; the original applies owner calls as they arrive")]
public partial class SGadget
{
    private CallAllowance _ownerUses;
    private int _usedUnreported;   // Uses the server ran whose ServerDecCharge has not come.
    private int _reportedUnused;   // Charges reported spent whose use has not come (a mine sends its report first).
    private int _refillsIssued;    // Charges the server gave the owner that he has not claimed.
    private int _backPackTaken;
    private float _fullReloadUntil = float.MinValue;

    private bool EndlessCharge => Modes.PracticeRules.ResourcesInfinite(this) || GadgetWorld.CurLevelIsTutorial(this);

    /// <summary>What the owner really has left: his count less the uses he has not reported.</summary>
    internal int ChargeLeft => Charge - _usedUnreported + _reportedUnused;

    /// <summary>
    /// True when a remote owner may use this gadget now: he lives, has a charge, and the refire time has passed on the
    /// server's clock. Takes the refire time. The caller spends the charge once the use has worked.
    /// </summary>
    internal bool TakeOwnerUse(bool needsCharge = true)
    {
        if (OwnerPawn is not { Health: > 0, bDeleteMe: false })
        {
            return OwnerCallGuard.Refuse(this, OwnerCheck.GadgetState);
        }

        if (needsCharge && !EndlessCharge && ChargeLeft < 1)
        {
            return OwnerCallGuard.Refuse(this, OwnerCheck.GadgetCharge);
        }

        return OwnerCallGuard.Take(ref _ownerUses, this, RefireRate, RefireRate + K.OwnerGadgetSlack, OwnerCheck.GadgetRate);
    }

    /// <summary>A use that the owner reports himself (ServerDecCharge) has worked.</summary>
    internal void SpendOwnerUse()
    {
        if (EndlessCharge)
        {
            return;
        }

        if (_reportedUnused > 0)
        {
            _reportedUnused--;
        }
        else
        {
            _usedUnreported++;
        }
    }

    /// <summary>ServerDecCharge from a remote owner: one use, settled against the uses the server has seen.</summary>
    internal void ReceiveOwnerDecCharge()
    {
        if (this is Svm.SpyDeployableGadget || Modes.PracticeRules.ResourcesInfinite(this))
        {
            return;
        }

        if (Charge < 1 && !GadgetWorld.CurLevelIsTutorial(this))
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.ChargeReport);
            return;
        }

        ServerDecCharge();
        if (_usedUnreported > 0)
        {
            _usedUnreported--;
        }
        else
        {
            _reportedUnused++;
        }
    }

    /// <summary>The server tells the owner to take charges back (a picked up mine or cam, a mate's gift).</summary>
    internal void IssueRefill(int amount) => _refillsIssued += amount;

    /// <summary>ServerAddCharge from a remote owner: only what the server gave him or his backpack still holds.</summary>
    internal void ReceiveOwnerAddCharge(int amount)
    {
        if (amount < 1)
        {
            return;
        }

        int issued = System.Math.Min(amount, _refillsIssued);
        _refillsIssued -= issued;
        int packed = 0;
        if (issued < amount && SBackPackInteraction.Refillable(this) && BackPackOf(OwnerPawn) is { } pack)
        {
            int missing = SBackPackInteraction.DefaultCharge(this) - ChargeLeft - issued;
            packed = System.Math.Clamp(System.Math.Min(amount - issued, missing), 0,
                System.Math.Max(0, pack.GetBackPackCharge(this) - _backPackTaken));
            _backPackTaken += packed;
        }

        if (issued + packed < amount)
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.Refill);
        }

        if (issued + packed > 0)
        {
            ServerAddCharge(issued + packed);
        }
    }

    /// <summary>The server sent the owner to the ammo crate's refill, which his machine answers with FullReload.</summary>
    internal void IssueFullReload() => _fullReloadUntil = OwnerCallGuard.Now(this) + K.OwnerFullReloadWindow;

    /// <summary>FullReload from a remote owner: once for each refill the server gave.</summary>
    internal void ReceiveOwnerFullReload()
    {
        if (OwnerCallGuard.Now(this) > _fullReloadUntil)
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.Refill);
            return;
        }

        _fullReloadUntil = float.MinValue;
        _usedUnreported = _reportedUnused = 0;
        FullReload();
    }

    private static SGadBackPack? BackPackOf(SBasePawn? pawn)
    {
        for (SGadget? g = pawn?.MyGadget; g is not null; g = g.MyGadget)
        {
            if (g is SGadBackPack pack)
            {
                return pack;
            }
        }

        return null;
    }
}
