using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Merc gear that a host's rules can leave a bot: the taser and the backpack's refill.</summary>
public sealed partial class MercAi
{
    /// <summary>The taser is drawn with a visible spy this close (uu). It reaches about 200 from the muzzle.</summary>
    private const float TaserDrawRange = 650f;

    /// <summary>Within this distance the merc steps in to use it instead of backing off (uu).</summary>
    private const float TaserStepRange = 330f;

    private const float TaserStepSeconds = 1.5f;

    private float _taserRollAt = -100f, _taserSelectAt = -100f, _taserAt = -100f, _taserStepAt = -100f, _refillAt = -100f;
    private bool _taserWanted;

    /// <summary>Taser shots and backpack refills (diagnostics).</summary>
    public int TaserShots { get; private set; }

    public int Refills { get; private set; }

    private bool LaserAllowed => Pc.GameReplicationInfo is not { bAvlb_MERC_Laser: false };

    private bool TorchAllowed => Pc.GameReplicationInfo is not { bAvlb_MERC_Torche: false };

    private bool MotionAllowed => Pc.GameReplicationInfo is not { bAvlb_MERC_MotiontrackingVision: false };

    /// <summary>Draws the taser on a close spy, steps in and fires. It only stuns.</summary>
    private bool Taser(float now, SBasePawn spy, float range, ref AiPlan plan)
    {
        if (range > TaserDrawRange || Pawn.bGasMask || spy.bStickyShocking || spy.bLyingOnGround || spy.m_AttackedBy is not null) return false;
        int slot = GadgetSlot<SGadTazerLauncher>(out SGadTazerLauncher? taser);
        if (slot < 0 || taser is null) return false;
        bool empty = Pawn.MyWeapon is SWeaponDefense { ClipAmmo: <= 0, Ammo: <= 0 };
        if (now >= _taserRollAt)
        {
            _taserRollAt = now + 1f;
            _taserWanted = empty || Bot.Random.FRand() < MathF.Max(Difficulty.GadgetUse, Difficulty.MeleeUse);
        }

        if (!_taserWanted) return false;
        if (!ReferenceEquals(Pawn.SelectedGadget, taser))
        {
            if (now - _taserSelectAt > 0.5f && plan.Keys.Command2 == AiCommand.None)
            {
                _taserSelectAt = now;
                plan.Keys.Press(AiCommand.SelectGadget, slot);
            }

            return false;
        }

        if (now - _taserAt < taser.RefireRate + 0.05f) return false;
        if (range > TaserStepRange) return false;
        plan.Keys.BT_Down = 0;
        if (!taser.Reaches(spy))
        {
            if (now - _taserStepAt > 6f) _taserStepAt = now;
            // A rail or a ledge is between them: go back to the rifle.
            if (now - _taserStepAt is > 0.5f and < TaserStepSeconds && NavFollower.Horizontal(Pawn.Velocity) < 30f) _taserStepAt = now - TaserStepSeconds;
            if (now - _taserStepAt >= TaserStepSeconds) return false;
            plan.Keys.BT_Left = plan.Keys.BT_Right = 0;
            plan.Keys.BT_Up = 1;
            return true;
        }

        foreach (SPAWNDEFENSE mate in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (!World.FreeForAll && !ReferenceEquals(mate, Pawn) && !mate.bDeleteMe && taser.Reaches(mate)) return false;
        }

        _taserAt = now;
        TaserShots++;
        plan.Keys.bFire = 0;
        plan.Keys.Press(AiCommand.AltFire);
        plan.Keys.bAltFire = 1;
        return true;
    }

    /// <summary>Refills an empty gadget from the backpack in a quiet moment (Alt-fire with it selected).</summary>
    private bool Refill(float now, ref AiPlan plan)
    {
        if (now - _refillAt < 0.6f || Pawn.bGasMask || Goal is GEngage or GFrag or GFinish || _trapApproach ||
            plan.Keys.Command1 != AiCommand.None || !Difficulty.UsesGadgets) return false;
        int slot = GadgetSlot<SGadBackPack>(out SGadBackPack? pack);
        if (slot < 0 || pack is null) return false;
        bool empty = false;
        int i = 0;
        for (SGadget? g = Pawn.MyGadget; g is not null; g = g.MyGadget)
        {
            if (!SBackPackInteraction.Refillable(g)) continue;
            if (g.Charge == 0 && i < pack.aNbChargesGad_Self.Length && pack.aNbChargesGad_Self[i] > 0) empty = true;
            i++;
        }

        if (!empty) return false;
        _refillAt = now;
        if (!ReferenceEquals(Pawn.SelectedGadget, pack))
        {
            plan.Keys.Press(AiCommand.SelectGadget, slot);
            return true;
        }

        plan.Keys.Press(AiCommand.AltFire);
        Refills++;
        return true;
    }
}
