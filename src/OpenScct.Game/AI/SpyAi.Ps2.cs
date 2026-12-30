using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// The PS2 objectives of a spy (docs/PS2-OBJECTIVES.md, "Bots"): a modem put on a wall with the alternate fire key, a
/// vial carried into the drop volume, and a dropped vial taken up by walking over it. None of them has a Use entry.
/// </summary>
public sealed partial class SpyAi
{
    private const float ModemSeconds = 6f, DeliverSeconds = 10f;

    private AiWorld.ModemPlace _modemPlace;
    private readonly HashSet<int> _modemRefused = new();
    private float _modemKeyAt = -100f;
    private bool _ps2Pending;

    /// <summary>Modems he put on a wall (diagnostics).</summary>
    public int ModemsPlaced { get; private set; }

    /// <summary>An objective worked without the Use menu.</summary>
    private static bool WithoutEntry(SObjectiveTrigger objective) => objective.bPS2Objective &&
        (objective is SBombTargetObjectiveTrigger or SFlagDropZone || objective is SFlag flag && AiWorld.VialLies(flag));

    private SGadBomb? Modem => PawnInventory.FindGadgetType(Pawn, new ClassRef("SBase.SGadBomb")) as SGadBomb;

    private bool ModemWanted(SBombTargetObjectiveTrigger target) =>
        target.Ps2Computer is { bDeleteMe: false } && World.ModemOn(target) is null && Modem is { Charge: > 0 };

    /// <summary>His modem is used up and a target is still to be had: a map whose crates serve spies has another for him.</summary>
    private protected override bool NeedsCharge
    {
        get
        {
            if (Modem is not { Charge: <= 0 } gadget || !PawnInventory.IsPs2Modem(gadget)) return false;
            foreach (SBombTargetObjectiveTrigger target in World.Level.AllActors<SBombTargetObjectiveTrigger>())
                if (target is { bPS2Objective: true, bDeleteMe: false, bActive: true, bTriggering: false } && MercDefence.Defensible(World, target)) return true;
            return false;
        }
    }

    /// <summary>The cheapest floor to work a PS2 objective from. False with none, or while the places are still looked for.</summary>
    private bool Ps2Spot(SObjectiveTrigger objective, float[] costs, out FVector floor, out float cost, out AiWorld.ModemPlace place)
    {
        floor = default;
        cost = float.MaxValue;
        place = default;
        NavGraph graph = Follower.Graph;
        if (objective is SBombTargetObjectiveTrigger target)
        {
            if (World.ModemPlaces(target, Pawn, costs) is not { } places)
            {
                _ps2Pending = true;
                return false;
            }

            foreach (AiWorld.ModemPlace p in places)
            {
                if (!(costs[p.Node] < cost) || _modemRefused.Contains(p.Node)) continue;
                (floor, cost, place) = (p.Floor, costs[p.Node], p);
            }

            // Every place refused him: from the start again, after the pause a failed objective gets.
            if (cost == float.MaxValue) _modemRefused.Clear();
            return cost < float.MaxValue;
        }

        // Touching the volume is all it takes: a floor where his body is well inside it, the middle rather than the edge.
        float reach = objective.CollisionRadius + Pawn.CollisionRadius - 14f;
        var nodes = new List<int>();
        for (float z = -objective.CollisionHeight - 100f; z <= objective.CollisionHeight; z += 200f)
        {
            graph.NodesNear(objective.Location + new FVector(0f, 0f, z), MathF.Max(reach, 90f), nodes);
            foreach (int node in nodes)
            {
                FVector at = graph.Node(node).Floor;
                float off = NavFollower.Horizontal(at - objective.Location);
                if (!float.IsFinite(costs[node]) || costs[node] + off >= cost ||
                    MathF.Abs(at.Z + AiK.SpyCrouchHeight - objective.Location.Z) > objective.CollisionHeight + AiK.SpyCrouchHeight - 6f) continue;
                // A vial is smaller than the graph's step: the walk ends on it.
                if (objective is SFlag)
                {
                    var on = new FVector(objective.Location.X, objective.Location.Y, at.Z);
                    if (!Follower.Clear(at, on, crouched: true)) continue;
                    at = on;
                }
                else if (off > reach) continue;

                floor = at;
                cost = costs[node] + off;
            }
        }

        return cost < float.MaxValue;
    }

    private void WorkPs2Objective(SObjectiveTrigger objective, float now, ref AiPlan plan)
    {
        plan.Keys = default;
        plan.MoveYaw = null;
        float t = now - _objectiveUseAt;
        if (objective is SBombTargetObjectiveTrigger)
        {
            PutModem(t, now, ref plan);
            return;
        }

        if (t > DeliverSeconds)
        {
            FailOtherObjective(now);
            return;
        }

        // In the volume and it did not take the vial: he stood in it before. Out of it backwards, and in again.
        plan.Crouched = null;
        if (NavFollower.Horizontal(objective.Location - Pawn.Location) > 20f) plan.Yaw = NavFollower.YawTo(Pawn.Location, objective.Location) & 0xFFFF;
        plan.Tolerance = 8192;
        if (t % 4f < 1.2f) plan.Keys.BT_Up = 1;
        else if (t % 4f < 2.8f) plan.Keys.BT_Down = 1;
        else plan.Keys.BT_Up = 1;
    }

    /// <summary>At the wall: the modem in hand, the view on the spot, then the alternate fire key.</summary>
    private void PutModem(float t, float now, ref AiPlan plan)
    {
        plan.Crouched = false;
        int slot = GadgetSlot<SGadBomb>(out SGadBomb? gadget);
        if (t > ModemSeconds || gadget is null)
        {
            Bot.Events.Add(now, $"modem refused ({gadget?.WhyCantUse}) at {Pawn.Location} for {_modemPlace.Wall}");
            _modemRefused.Add(_modemPlace.Node);
            FailOtherObjective(now);
            return;
        }

        FRotator view = (_modemPlace.Wall - Ps2ModemRules.TraceStart(Pawn.Location, Pawn.EyeHeight, Pc.Rotation)).Rotation();
        plan.Yaw = view.Yaw & 0xFFFF;
        plan.Pitch = view.Pitch;
        plan.Tolerance = 8192;
        if (!ReferenceEquals(Pawn.SelectedGadget, gadget))
        {
            if (now - _modemKeyAt < 0.2f) return;
            _modemKeyAt = now;
            // The number keys reach four gadgets, and the modem comes after the kit.
            if (slot < Equipment.K.GadgetSlots) plan.Keys.Press(AiCommand.SelectGadget, slot);
            else plan.Keys.Press(AiCommand.NextGadget);
            return;
        }

        if (Pawn.bIsCrouched || Pawn.WeaponLoaded != 0 || Pawn.bWeaponTransit || now - _modemKeyAt < 0.3f ||
            NavFollower.YawError(Pc.Rotation.Yaw & 0xFFFF, view.Yaw & 0xFFFF) > 700 ||
            NavFollower.YawError(Pc.Rotation.Pitch & 0xFFFF, view.Pitch & 0xFFFF) > 700) return;
        if (!gadget.CanUseGadget())
        {
            // The wall is a hand too far.
            if (gadget.WhyCantUse == 1 && t % 0.6f < 0.15f) plan.Keys.BT_Up = 1;
            return;
        }

        if (Pawn.Velocity.SizeSquared() > 25f) return;
        _modemKeyAt = now;
        ModemsPlaced++;
        _objectivesUsed++;
        _modemRefused.Clear();
        plan.Keys.Press(AiCommand.AltFire);
        plan.Keys.bAltFire = 1;
    }
}
