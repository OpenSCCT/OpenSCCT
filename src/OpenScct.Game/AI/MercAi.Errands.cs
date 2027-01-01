using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>A merc's errands: ammo, health, switches and moving a mine (docs/AI.md, "Errands").</summary>
public sealed partial class MercAi
{
    public const int GErrand = 7;

    /// <summary>Mines the merc may still move in this life.</summary>
    internal int LiftsLeft { get => _liftsLeft; set => _liftsLeft = value; }

    private int _liftsLeft;
    private int _staleLiftsLeft;
    private FVector _liftedFrom;

    /// <summary>Radius left out of the mine search around a bad wall (uu).</summary>
    private float _trapBadReach = 120f;

    /// <summary>Mines placed again after being picked up elsewhere.</summary>
    public int MinesMoved { get; private set; }

    private int _placedAtLift = -1;

    /// <summary>True at a switch, crate or mine with nothing in sight, so the press is finished.</summary>
    private bool ErrandHolds(float now)
    {
        if (Goal != GErrand || !ErrandAtWork || now - Bot.HurtAt < 1f) return false;
        foreach (AiContact c in Bot.Memory.Contacts)
            if (c.Visible && c.Confirmed) return false;
        return true;
    }

    /// <summary>Score of an errand, or 0. Only in a quiet moment, with no spy to look for and no alarm.</summary>
    private float ErrandOption(float now, bool contact)
    {
        if (NewErrandLife(now))
        {
            _liftsLeft = ErrandRandom.FRand() < AiErrandK.LiftChance * Bot.Utility ? 1 : 0;
            _staleLiftsLeft = ErrandRandom.FRand() < AiErrandK.LiftStaleChance * Bot.Utility ? 1 : 0;
            _placedAtLift = -1;
        }

        if (_placedAtLift >= 0 && TrapsPlaced > _placedAtLift)
        {
            _placedAtLift = -1;
            MinesMoved++;
        }

        NoteQuiet(now);
        if (contact || _alert is not null || !_quiet && now - Bot.HurtAt < AiErrandK.AfterHurtSeconds || _quiet && LooseDisk() is not null || _trapApproach || _trapVerifyUntil > 0f ||
            Pawn.Physics != EPhysics.PHYS_Walking || Pawn.bGasMask) return 0f;
        // Mines come before errands, except ammo and health.
        if (SettingUp(now)) PutOffErrands(now + 2f);
        return ErrandChoice(now);
    }

    private protected override float? LookForMore(float now)
    {
        // Place the mines in hand before moving one.
        if (_liftsLeft + _staleLiftsLeft <= 0 || CanTrap() || !RoomForMine()) return 0f;
        if (WholeGraphCosts() is not { } costs) return null;
        SMines? best = null;
        FVector bestFloor = default;
        float bestScore = 0f;
        bool bestStale = false;
        foreach (SMines mine in World.Level.AllActors<SMines>())
        {
            // Picking up a tracker loses it. The game only returns the charge for mines.
            if (mine is not (SMineLaser or SMineProx or SMinePoison) || mine.bDeleteMe || mine.bExploding || !ReferenceEquals(mine.PcOwner, Pc) ||
                now - mine.fSpawnedTime < AiErrandK.MineRestSeconds || mine.InteractionObj is not { } entry || !ErrandOpen(entry, now)) continue;
            bool stale = !GuardsSomething(mine.Location);
            if (stale ? _staleLiftsLeft <= 0 : _liftsLeft <= 0) continue;
            if (!Approach(entry, costs, AiErrandK.MineCost, out FVector floor, out float cost)) continue;
            float score = (stale ? 2f : 1f) * (1f - (0.7f * cost / AiErrandK.MineCost));
            if (score <= bestScore) continue;
            (best, bestFloor, bestScore, bestStale) = (mine, floor, score, stale);
        }

        if (best is null) return 0f;
        if (bestStale) _staleLiftsLeft--; else _liftsLeft--;
        _liftedFrom = best.Location;
        return Begin(AiErrand.LiftMine, best.InteractionObj!, null, bestFloor, 0.85f, now);
    }

    /// <summary>True when a launcher is short of its full load. Otherwise picking up a mine returns nothing.</summary>
    private bool RoomForMine()
    {
        for (SGadget? g = Pawn.MyGadget; g is not null; g = g.MyGadget)
            if (g is SGadMultiMinesLauncher and not SGadMultiPresDetectorLauncher) return g.Charge < g.ClassDefaults.Charge;
        return false;
    }

    private bool GuardsSomething(FVector at)
    {
        foreach (SObjectiveTrigger objective in World.Level.AllActors<SObjectiveTrigger>())
            if (Defensible(objective) && (objective.Location - at).SizeSquared() < TrapCoverRange * 1.5f * (TrapCoverRange * 1.5f)) return true;
        foreach (SInfirmary station in World.Devices.HealthStations)
            if (!station.bDeleteMe && (station.Location - at).SizeSquared() < TrapCoverRange * TrapCoverRange) return true;
        foreach (SInterrupteur button in World.Devices.Switches)
            if ((button.Location - at).SizeSquared() < SwitchTrapRange * SwitchTrapRange && World.Devices.OpensForSpies(button)) return true;
        // A trap at a way in guards what that way leads to.
        if (!World.WayInNear(at, WayInTrapRange)) return false;
        foreach (SObjectiveTrigger objective in World.Level.AllActors<SObjectiveTrigger>())
            if (Defensible(objective) && (objective.Location - at).SizeSquared() < (WayInReach + WayInTrapRange) * (WayInReach + WayInTrapRange)) return true;
        return false;
    }

    private protected override void OnErrandDone(AiErrand errand, float now)
    {
        if (errand != AiErrand.LiftMine) return;
        // Do not put it back near its old place.
        _trapBadWall = _liftedFrom;
        _trapBadReach = AiErrandK.ReplaceKeepOut;
        _trapBadUntil = now + AiErrandK.ReplaceSeconds;
        _trapNext = now;
        _placedAtLift = TrapsPlaced;
    }
}
