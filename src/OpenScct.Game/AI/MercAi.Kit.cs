using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// The merc gear a host's rules can leave a bot instead of its usual kit: the taser at close quarters and the back
/// pack's refill. What is switched off in the match's rules is not tried (the ability switches of the replicated game
/// information, which every player's menu shows too).
/// </summary>
public sealed partial class MercAi
{
    /// <summary>The taser comes up when a spy in view is this near (uu); it reaches about 200 from the muzzle.</summary>
    private const float TaserDrawRange = 650f;

    /// <summary>Within this he steps in to use it instead of backing off (uu).</summary>
    private const float TaserStepRange = 330f;

    private const float TaserStepSeconds = 1.5f;

    private float _taserRollAt = -100f, _taserSelectAt = -100f, _taserAt = -100f, _taserStepAt = -100f, _refillAt = -100f;
    private bool _taserWanted;

    /// <summary>Taser shots and back pack refills (diagnostics).</summary>
    public int TaserShots { get; private set; }

    public int Refills { get; private set; }

    private bool LaserAllowed => Pc.GameReplicationInfo is not { bAvlb_MERC_Laser: false };

    private bool TorchAllowed => Pc.GameReplicationInfo is not { bAvlb_MERC_Torche: false };

    private bool MotionAllowed => Pc.GameReplicationInfo is not { bAvlb_MERC_MotiontrackingVision: false };

    /// <summary>
    /// The taser on a spy close by: drawn as he comes near, a step in, then Alt-fire when the shot would reach him and no
    /// team mate. It stuns; the rifle (or the finishing move) does the rest. True when it takes this tick's keys: the
    /// shot, or the last steps up to it, for a second and a half at most, with the rifle and the charge held back.
    /// </summary>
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
            // A rail or a ledge between them: the rifle after all.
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

    /// <summary>A quiet moment with a back pack on: a gadget that ran out is filled from it (Alt-fire with it selected).</summary>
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
