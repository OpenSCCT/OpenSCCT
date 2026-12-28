using OpenScct.Core;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

public sealed partial class SpyAi
{
    private float _boardDrawAt;
    private float _boardShotAt;

    /// <summary>Boards across a window: the Shocker drawn with a tap, one shock at a time; <see cref="Holster"/> puts it away.</summary>
    protected override void FireAtBoard(FVector aim, bool started, ref AiPlan plan)
    {
        if (ShockerOff) return; // The way through is given up for another one.
        float now = World.Now;
        if (started)
        {
            _boardDrawAt = now;
            _boardShotAt = -10f;
        }

        if (!ReadyToFire())
        {
            if (Pawn.WeaponLoaded != 0 || Pc.IsInState(NAME_s_PlayerWalkingMario_T_0HTo2H)) return;
            if (now - _boardDrawAt < SpyAiK.TapSeconds) plan.Keys.bFireMode = 1;
            else if (now - _boardDrawAt > SpyAiK.DrawWaitSeconds) _boardDrawAt = now;
            return;
        }

        if (now - _boardShotAt < SpyAiK.HitWaitSeconds || Pawn is not SPawnAttaque { EnergyLevel: >= SpyAiK.ShotEnergy } ||
            AimErrorTo(aim) > 2f) return;
        plan.Keys.Press(AiCommand.Fire);
        plan.Keys.bFire = 1;
        _boardShotAt = now;
    }
}
