using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>A downed spy is shot from where the merc stands when the shot is clear, instead of being walked up to.</summary>
public sealed partial class MercAi
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: nearer than this the finishing move is as quick as bullets")]
    private const float GunFinishNear = 320f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how far off a lying spy is shot, and how much farther with each step of skill")]
    private const float GunFinishFar = 500f, GunFinishSkill = 200f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a spy on his feet nearer than this is fought first, whatever he looks at")]
    private const float StandingThreatRange = 900f;

    /// <summary>Ticks spent shooting a downed spy from a distance (diagnostics).</summary>
    public int GunFinishes { get; private set; }

    /// <summary>The body is in reach of the rifle, with bullets in it and nobody and nothing in the line.</summary>
    private bool FinishesByGun(AiObservedPose spy)
    {
        float d = (spy.Body - AiSight.Eye(Pawn)).Size();
        return d > GunFinishNear && d < GunFinishFar + (GunFinishSkill * (int)Difficulty.Skill) &&
            Pawn.MyWeapon is SWeaponDefense { ClipAmmo: > 0 } && !ShotBlocked(spy.Body) && !TeammateInTheWay(spy.Body);
    }

    /// <summary>
    /// Another spy is on his feet in sight. If he is far off and looks elsewhere, the lying one is a sure kill first.
    /// Otherwise the one who can hit back is.
    /// </summary>
    private bool ShootsDownedFirst(SBasePawn downed, AiContact standing, float now)
    {
        if (now - Bot.HurtAt < 2f || (standing.Position - Pawn.Location).Size() < StandingThreatRange || standing.Pose is not { } up ||
            ((Pawn.Location - up.Position).SafeNormal() | up.Rotation.Vector()) > 0.5f) return false;
        return Bot.Memory.Find(downed) is { BodyVisible: true, Pose: { Alive: true, Downed: true } pose } && FinishesByGun(pose);
    }
}
