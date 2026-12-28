using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

// Sharing gadget charges through the Use menu ("Refill" from a mate's back pack, "Give" one to a mate), and standing
// still for a mate who comes to help (docs/AI.md, "Helping team mates").
public sealed partial class TeamAi
{
    private bool _gave;
    private float _giftSelectAt = -10f;
    private float _holdSince = -100f;
    private float _holdRestUntil = -100f;

    private float _heldAgainAt = -100f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a helper this near is waited for once more")]
    private const float HoldAgainRange = 220f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: within 20 degrees of a mate's front, inside what the mate search takes")]
    private const float FacedSlope = 0.36f;

    /// <summary>Ticks stood still for a mate on his way to help (diagnostics).</summary>
    public int HeldTicks { get; private set; }

    /// <summary>
    /// A quiet moment, some time after the last hand-over: no enemy believed about, not hit lately, no alarm for a merc.
    /// </summary>
    private bool SupplyTime(float now)
    {
        if (_bot.Teamwork < TeamAiK.SupplyTeamwork || now - _bot.HurtAt < TeamAiK.SupplyQuietSeconds) return false;
        if (Goal is not (TeamGoal.Refill or TeamGoal.Give) &&
            _doneGoal is TeamGoal.Refill or TeamGoal.Give && now - _doneAt < TeamAiK.SupplyRestSeconds) return false;
        foreach (AiContact c in _bot.Memory.Contacts)
            if (c.Confidence > 0.35f) return false;
        if (_bot.Pawn is SPAWNDEFENSE)
        {
            foreach (SComputerObjectiveTrigger t in _bot.World.Terminals)
                if (t.bTriggering && !_bot.World.IsTaken(t)) return false;
        }

        return _bot.Brain is MercAi { Goal: MercAi.GGuard } or SpyAi { AtTerminal: false, InMelee: false, Goal: SpyAi.GIdle or SpyAi.GHack or SpyAi.GObjective };
    }

    /// <summary>The mate's back pack holds a charge for one of the bot's gadgets that has run out.</summary>
    private static bool PackHoldsMine(SBasePawn pawn, SBasePawn mate)
    {
        bool a = ReferenceEquals(mate.aBackPackOwner_A, pawn);
        if (!a && !ReferenceEquals(mate.aBackPackOwner_B, pawn)) return false;
        int slot = 0;
        for (SGadget? g = pawn.MyGadget; g is not null && slot < 4; g = g.MyGadget)
        {
            if (!SBackPackInteraction.Refillable(g)) continue;
            int held = (a, slot) switch
            {
                (true, 0) => mate.aNbChargesGad_Mate_A0,
                (true, 1) => mate.aNbChargesGad_Mate_A1,
                (true, 2) => mate.aNbChargesGad_Mate_A2,
                (true, _) => mate.aNbChargesGad_Mate_A3,
                (false, 0) => mate.aNbChargesGad_Mate_B0,
                (false, 1) => mate.aNbChargesGad_Mate_B1,
                (false, 2) => mate.aNbChargesGad_Mate_B2,
                _ => mate.aNbChargesGad_Mate_B3,
            };
            if (g.Charge == 0 && held > 0) return true;
            slot++;
        }

        return false;
    }

    /// <summary>A gadget the bot has two or more of and the mate carries but has used up.</summary>
    private static SGadget? GadgetToGive(SBasePawn pawn, SBasePawn mate)
    {
        for (SGadget? mine = pawn.MyGadget; mine is not null; mine = mine.MyGadget)
        {
            if (mine is not (SGadGrenLauncher or SGadMultiMinesLauncher) || mine.Charge < 2 || !PawnInventory.IsSelectable(mine)) continue;
            int id = SGadget.GetUniqueIDByClass(new ClassRef(mine.GetUcClass().Path));
            if (id == SGadget.aNoGadget) continue;
            for (int slot = 0; slot < mate.aGadgetType.Length; slot++)
            {
                if (mate.aGadgetType[slot] == id && Charges(mate, slot) == 0) return mine;
            }
        }

        return null;
    }

    private static int Charges(SBasePawn pawn, int slot) => slot switch
    {
        0 => pawn.aNbChargesGad0,
        1 => pawn.aNbChargesGad1,
        2 => pawn.aNbChargesGad2,
        _ => pawn.aNbChargesGad3,
    };

    /// <summary>"Give" hands over the selected gadget: selects the one the mate is out of. True while it does.</summary>
    private bool SelectGift(SBasePawn pawn, SBasePawn mate, float now, ref AiPlan plan)
    {
        if (GadgetToGive(pawn, mate) is not { } gift || ReferenceEquals(pawn.SelectedGadget, gift)) return false;
        if (now - _giftSelectAt < 0.4f) return true;
        int slot = 0;
        for (SGadget? g = pawn.MyGadget; g is not null && !ReferenceEquals(g, gift); g = g.MyGadget)
            if (PawnInventory.IsSelectable(g)) slot++;
        _giftSelectAt = now;
        plan.Keys.Press(AiCommand.SelectGadget, slot);
        return true;
    }

    /// <summary>
    /// A mate comes to heal the bot, take a mark off it or share a charge: the bot stops for him, as a player would.
    /// The Use menu's mate entries want both of them face to face and nearly still; a bot that walked on was followed
    /// until the helper gave up.
    /// </summary>
    private bool HoldForHelper(SBasePawn pawn, float now, ref AiPlan plan)
    {
        if (pawn.Physics != EPhysics.PHYS_Walking || now - _bot.HurtAt < TeamAiK.HoldQuietSeconds || EnemyClose(pawn) ||
            _bot.Brain is null or MercAi { Goal: not (MercAi.GGuard or MercAi.GErrand or MercAi.GInvestigate) } or MercAi { ErrandAtWork: true } or
                SpyAi { AtTerminal: true } or SpyAi { InMelee: true } or SpyAi { Goal: SpyAi.GShock or SpyAi.GEvade or SpyAi.GHide } or RouteAi ||
            _bot.Gadgets.Active != SpyGadgetAct.None ||
            !Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal) || Helper(pawn) is not { } helper) return false;
        if (now < _holdRestUntil)
        {
            if (now - _heldAgainAt < TeamAiK.HoldRestSeconds || NavFollower.Horizontal(helper.Location - pawn.Location) > HoldAgainRange) return false;
            // He came late but is here now: worth stopping once more.
            _heldAgainAt = _holdSince = _holdRestUntil = now;
        }

        if (now - _holdSince > TeamAiK.HoldSeconds + 1f || now < _holdSince) _holdSince = now;
        if (now - _holdSince > TeamAiK.HoldSeconds)
        {
            // He does not get here: on with the round for a while.
            _holdRestUntil = now + TeamAiK.HoldRestSeconds;
            _holdSince = -100f;
            return false;
        }

        HeldTicks++;
        plan.Keys = default;
        plan.Crouched = false;
        // Turned to him, he is in front already and walks straight up. A spy's body follows his steps, not his view: one
        // slow step the helper's way turns it.
        LookAt(pawn, helper.Location, ref plan);
        int yaw = NavFollower.YawTo(pawn.Location, helper.Location);
        if (pawn is SPawnAttaque && NavFollower.YawError(pawn.Rotation.Yaw & 0xFFFF, yaw) > TeamAiK.BodyFacingTolerance)
        {
            plan.Tolerance = 2500;
            plan.Keys.BT_Up = 1;
            plan.Keys.FastSpeed = false;
        }

        return true;
    }

    private SBasePawn? Helper(SBasePawn pawn)
    {
        foreach (AiController mate in _bot.World.Bots)
        {
            if (mate.Team == _bot.Team && mate.TeamPlay.Goal is TeamGoal.Heal or TeamGoal.Unspy or TeamGoal.Refill or TeamGoal.Give &&
                ReferenceEquals(mate.TeamPlay.Target, pawn) && mate.Pawn is { } coming && Near(coming, TeamAiK.HoldRange)) return coming;
        }

        if (pawn.Health >= SHealMateInteraction.DefaultHealth(pawn) * TeamAiK.HealBelow && !pawn.bSpyBulletOn) return null;
        foreach (SBasePawn human in _bot.World.Level.DynamicActors<SBasePawn>())
        {
            if (human.bDeleteMe || human.Health <= 0 || human.SPawnType != pawn.SPawnType || ReferenceEquals(human, pawn) ||
                human.Controller is not SPlayerController { Player: not AiViewport } pc || !Near(human, TeamAiK.HumanHoldRange)) continue;
            FVector to = (pawn.Location - human.Location).SafeNormal();
            if ((pc.Rotation.Vector() | to) > 0.9f) return human;
        }

        return null;

        bool Near(SBasePawn other, float range) =>
            (other.Location - pawn.Location).SizeSquared() < range * range && MathF.Abs(other.Location.Z - pawn.Location.Z) < 100f &&
            _bot.World.LineOpen(other.Location, pawn.Location);
    }
}
