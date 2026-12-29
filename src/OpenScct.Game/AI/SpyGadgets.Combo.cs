using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// The stun combo players use: a merc frozen by the Shocker gets grenades while he cannot move, with the gun still out.
/// Smoke goes first, a flash-bang or chaff follows, so he comes round coughing, blinded or jammed (docs/AI.md, "Spy
/// gadgets").
/// </summary>
public sealed partial class SpyGadgets
{
    private readonly List<SpyGadgetAct> _combo = new();
    private SBasePawn? _comboTarget;
    private float _comboThrowAt;

    /// <summary>The grenades of the latest combo, in the order thrown.</summary>
    public IReadOnlyList<SpyGadgetAct> Combo => _combo;

    /// <summary>
    /// The Shocker has just frozen <paramref name="merc"/>: decides once whether grenades follow. True when they do, and
    /// the drawn gun is this class's from then on.
    /// </summary>
    internal bool StartCombo(SBasePawn merc, float now)
    {
        if (_act != SpyGadgetAct.None || _bot.Difficulty.GadgetUse < SpyGadgetK.MinGadgetUse || _bot.TeamPlay.Goal != TeamGoal.None ||
            _bot.Pawn is not SPawnAttaque { Health: > 0, Physics: EPhysics.PHYS_Walking } spy || _bot.Brain is not SpyAi brain ||
            PickComboGrenade(spy, brain, merc, first: true, out _, out _) == SpyGadgetAct.None || brain.CaughtByAnother(merc) ||
            brain.ObjectiveOpen(now) || !Roll(SpyGadgetK.ComboBaseChance + (SpyGadgetK.ComboSkillChance * _bot.Utility)))
        {
            return false;
        }

        _combo.Clear();
        return NextComboGrenade(spy, brain, merc, now);
    }

    /// <summary>A grenade of the combo has left the gun: the next one, while the merc is still frozen.</summary>
    private void ComboThrown(SBasePawn spy, SpyAi brain, SBasePawn merc, float now)
    {
        _combo.Add(_act);
        Finish(now, Pause());
        if (_combo.Count < SpyGadgetK.ComboGrenades && !brain.CaughtByAnother(merc)) NextComboGrenade(spy, brain, merc, now);
    }

    private bool NextComboGrenade(SBasePawn spy, SpyAi brain, SBasePawn merc, float now)
    {
        float throwAt = now + (_bot.ReactionTime * SpyGadgetK.ComboReaction);
        if (brain.ConfirmedShockTimeLeft(merc, throwAt) <= 0f || _bot.Memory.Find(merc) is not { } contact ||
            !_bot.World.LineOpen(AiSight.Eye(spy), contact.Position)) return false;
        SpyGadgetAct act = PickComboGrenade(spy, brain, merc, _combo.Count == 0, out int slot, out SGadget? grenade);
        if (act == SpyGadgetAct.None) return false;

        // Chaff bounces: a little short of his feet. The others pop on his body.
        FVector at = contact.Position;
        if (act == SpyGadgetAct.Chaff)
            at += ((spy.Location - at).SafeNormal() * 60f) - new FVector(0f, 0f, contact.Pose?.CollisionHeight ?? AiK.StandingHeight);
        StartAimed(act, slot, grenade!, merc, at, now);
        _comboTarget = merc;
        _comboThrowAt = throwAt;
        _stepAt = throwAt;
        return true;
    }

    /// <summary>
    /// Smoke first, but not where the spy wants to go himself. After it a flash-bang for a merc who looks this way, or chaff: with both at hand either one. Each
    /// kind goes once.
    /// </summary>
    private SpyGadgetAct PickComboGrenade(SBasePawn spy, SpyAi brain, SBasePawn merc, bool first, out int slot, out SGadget? grenade)
    {
        float now = _bot.World.Now;
        slot = -1;
        grenade = null;
        if (_bot.Memory.Find(merc) is not { Pose: { } pose } contact) return SpyGadgetAct.None;
        if ((first || !_combo.Contains(SpyGadgetAct.Smoke)) && !_bot.World.InSmoke(contact.Position) &&
            !brain.ObjectiveWithin(contact.Position, SpyGadgetK.ComboSmokeClear) &&
            Slot(spy, out SGadSmokeGrenade? smoke) is >= 0 and var smokeSlot && Ready(smoke!, now))
        {
            slot = smokeSlot;
            grenade = smoke;
            return SpyGadgetAct.Smoke;
        }

        int flashSlot = Slot(spy, out SGadFlashBang? flash);
        int chaffSlot = Slot(spy, out SGadChaffeGrenade? chaff);
        bool looks = (pose.Rotation.Vector() | (AiSight.Eye(spy) - contact.Position).SafeNormal()) > SpyGadgetK.FacingCos;
        bool canFlash = flashSlot >= 0 && looks && Ready(flash!, now) && (first || !_combo.Contains(SpyGadgetAct.Flash));
        bool canJam = chaffSlot >= 0 && Ready(chaff!, now) && (first || !_combo.Contains(SpyGadgetAct.Chaff));
        if (canFlash && (!canJam || first || Roll(0.5f)))
        {
            slot = flashSlot;
            grenade = flash;
            return SpyGadgetAct.Flash;
        }

        if (!canJam) return SpyGadgetAct.None;
        slot = chaffSlot;
        grenade = chaff;
        return SpyGadgetAct.Chaff;
    }

    /// <summary>The moment between the hit, or the last grenade, and the next press. True while it lasts.</summary>
    private bool ComboWaits(float now, ref AiPlan plan)
    {
        if (_comboTarget is null || now >= _comboThrowAt) return false;
        StandStill(ref plan);
        LookAt(_aimPoint, ref plan);
        return true;
    }
}
