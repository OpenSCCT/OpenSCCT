using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>React to visible gas/cameras or an audible camera, using the carried mask's normal input.</summary>
public sealed class MercGasProtection
{
    private SBasePawn? _pawn;
    private float _noticed = -1f, _reaction;
    private float _safeAt;
    private float _retryAt;

    public void Apply(AiController bot, float now, ref AiPlan plan)
    {
        if (bot.Pawn is not SPAWNDEFENSE pawn) return;
        if (!ReferenceEquals(_pawn, pawn))
        {
            _pawn = pawn;
            _noticed = -1f;
            _safeAt = _retryAt = 0f;
        }
        if (pawn.bSleeping || pawn.bLyingOnGround || pawn.bStickyShocking || pawn.Health <= 0 ||
            !bot.Controller.GetStateName().ToString().StartsWith("s_PlayerWalking", System.StringComparison.Ordinal)) return;
        FVector eye = AiSight.Eye(pawn);
        bool Visible(FVector at) => AiSight.InView(at - eye, bot.Controller.Rotation, bot.Controller.FovAngle) &&
            bot.World.LineOpen(eye, at);
        bool threat = bot.World.InSmoke(pawn.Location, pawn.CollisionRadius);
        foreach (SSmokeEmitter smoke in bot.World.Smokes)
            if (!smoke.bDeleteMe && (smoke.Location - pawn.Location).Size() < smoke.RadiusEffect + 200f && Visible(smoke.Location) &&
                (!ResponsiveSmokeWorld.IsEnabled(bot.World.Level) || bot.World.InSmoke(eye, 200f))) threat = true;
        bool camera = false;
        foreach (SStickyCam cam in bot.World.Level.DynamicActors<SStickyCam>())
            if (cam is not SCamNetwork && !cam.bDeleteMe && (cam.Location - pawn.Location).SizeSquared() < 550f * 550f &&
                Visible(cam.Location) && !bot.World.SmokeBetween(eye, cam.Location)) camera = true;
        foreach (SStickyCamEmitter gas in bot.World.Level.DynamicActors<SStickyCamEmitter>())
            if (!gas.bDeleteMe && (gas.RefLocation - pawn.Location).SizeSquared() < 250f * 250f &&
                bot.World.LineOpen(eye, gas.RefLocation) && (Visible(gas.RefLocation) || (gas.RefLocation - pawn.Location).Size() < 128f)) camera = true;
        foreach (AiNoise noise in bot.World.Noise.Noises)
            if (noise.Source is SStickyCam and not SCamNetwork && (noise.Location - pawn.Location).SizeSquared() < 550f * 550f &&
                AiNoiseBoard.Heard(bot.World, noise, eye, bot.Difficulty) > 0f) camera = true;
        if ((threat || camera) && bot.Difficulty.GadgetUse > 0f)
        {
            float usual = bot.Difficulty.ReactionTime * 1.5f;
            if (_noticed < 0f) (_noticed, _reaction) = (now, usual);
            // A laser on his screen just now: he half expected a camera.
            if (camera) _reaction = System.MathF.Min(_reaction, usual * bot.LaserAlert(now));
            _safeAt = now + 2f;
        }
        else if (now >= _safeAt) _noticed = -1f;
        bool want = _noticed >= 0f && now - _noticed >= _reaction;
        if (!want && !pawn.bGasMask) return;
        SGadGasMask? mask = null;
        int slot = 0;
        for (SGadget? g = pawn.MyGadget; g is not null; g = g.MyGadget)
        {
            if (!PawnInventory.IsSelectable(g)) continue;
            if (g is SGadGasMask m) { mask = m; break; }
            slot++;
        }
        if (mask is null || want && mask.MaskDuration <= 0f) return;
        // Do not let a frag or trap selection unload a mask while gas is nearby.
        // The goggles, the torch and the laser do not touch it: their keys go through, after the mask's own.
        (AiCommand first, int firstArg) = (plan.Keys.Command1, plan.Keys.Arg1);
        (AiCommand second, int secondArg) = (plan.Keys.Command2, plan.Keys.Arg2);
        plan.Keys.Command1 = plan.Keys.Command2 = AiCommand.None;
        plan.Keys.bAltFire = 0;
        if (plan.Keys.bFire != 0) plan.Keys.Press(AiCommand.Fire);
        if (want && !ReferenceEquals(pawn.SelectedGadget, mask)) plan.Keys.Press(AiCommand.SelectGadget, slot);
        else if (want != pawn.bGasMask && now >= _retryAt)
        {
            plan.Keys.Press(AiCommand.AltFire);
            _retryAt = now + .5f;
        }

        if (KeepsMask(first)) plan.Keys.Press(first, firstArg);
        if (KeepsMask(second)) plan.Keys.Press(second, secondArg);
    }

    private static bool KeepsMask(AiCommand key) => key is AiCommand.SwitchHeadset or AiCommand.GadTorcheSwitch or AiCommand.GadLaserSwitch;
}
