using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>While every spy is dead a merc uses the time (docs/AI.md, "Every spy is down").</summary>
public sealed partial class MercAi
{
    private bool _quiet;

    /// <summary>The share of his chances to throw that he takes: gadgets run out, and fewer spies than mercs need fewer.</summary>
    internal float GadgetShare => World.FreeForAll || World.SpiesUp >= World.MercsUp ? 1f
        : MathF.Max(DowntimeK.LeastGadgets, World.SpiesUp / (float)World.MercsUp);

    /// <summary>The start of a quiet time: he looks for something to do at once, a mine to move among it.</summary>
    private void NoteQuiet(float now)
    {
        bool quiet = World.QuietSeconds > 0f;
        if (quiet == _quiet) return;
        _quiet = quiet;
        if (!quiet) return;
        LookForErrandsNow(now);
        if (_staleLiftsLeft == 0 && ErrandRandom.FRand() < DowntimeK.LiftChance * Bot.Utility) _staleLiftsLeft = 1;
    }

    /// <summary>A disk a dead spy dropped, off its place (everyone was told). A merc's touch sends it back.</summary>
    private SObjectiveTrigger? LooseDisk()
    {
        if (World.FreeForAll) return null;
        foreach (SFlag flag in World.Level.AllActors<SFlag>())
        {
            if (!flag.bDeleteMe && flag.bActive && !flag.bHidden && !flag.bPickable && flag.FlagCarrier is null &&
                NavFollower.Horizontal(flag.Location - flag.InitialLocation) > 1f) return flag;
        }

        if (!World.DiskHunt) return null;
        SDisk? nearest = null;
        foreach (SDisk disk in World.Level.AllActors<SDisk>())
        {
            if (!disk.bDeleteMe && disk.bActive && !disk.bHidden && NavFollower.Horizontal(disk.Location - disk.InitialLocation) > 1f &&
                (nearest is null || (disk.Location - Pawn.Location).SizeSquared() < (nearest.Location - Pawn.Location).SizeSquared())) nearest = disk;
        }

        return nearest;
    }

    /// <summary>With every spy dead, the nearest merc walks over a disk that lies about.</summary>
    private bool ReturnDisk(float now, ref AiPlan plan)
    {
        if (World.QuietSeconds <= 0f || LooseDisk() is not { } disk || MateNearerTo(disk.Location)) return false;
        int node = Follower.Graph.NearestNode(disk.Location, 0f, 200f);
        if (node < 0) return false;
        FVector floor = Follower.Graph.Node(node).Floor;
        // The last steps go to the disk itself, off the nodes.
        if (NavFollower.Horizontal(disk.Location - Feet) < 90f && MathF.Abs(disk.Location.Z - Feet.Z) < 80f)
        {
            LookAt(disk.Location, ref plan);
            plan.Keys.BT_Up = 1;
            plan.MoveYaw = NavFollower.YawTo(Pawn.Location, disk.Location);
            return true;
        }

        return MoveTo(floor, now, ref plan, sneak: false);
    }

    /// <summary>He is at his post when they come back.</summary>
    private void HoldForReturn(float now)
    {
        float quiet = World.QuietSeconds;
        if (quiet > 0f && quiet < DowntimeK.HoldBefore && _post is not null && _postReached && !SettingUp(now))
            _postUntil = MathF.Max(_postUntil, now + quiet + DowntimeK.HoldAfter);
    }
}
