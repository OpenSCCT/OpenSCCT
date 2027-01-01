using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScctGame.Hud;

/// <summary>
/// Updates the merc's aim point for the reticle once per HUD frame (spec/hud/merc-reticle.md rules 3a to 3d), like
/// SHud.PostRender before HudDef. Uses the last tick's view (vCamLocation, rCamRotation, FovAngle), because the aim
/// also belongs to that tick.
/// </summary>
public static class HudMercAim
{
    private static readonly Name NAME_s_MultiSpectating = new("s_MultiSpectating");
    private static readonly Name NAME_s_Spectating_Visitor = new("s_Spectating_Visitor");
    private static readonly Name NAME_s_MultiSpectating_WhenKilled = new("s_MultiSpectating_WhenKilled");

    /// <summary>True when HudDef's aim point ran. SpotReticule can still keep its old value (holstered gun).</summary>
    [PortOf("nat:SBase.SHud.HudDef", Spec = "spec/hud/merc-reticle.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "SHud.PostRender: P = SBasePawn(PlayerOwner.ViewTarget); spectators return early; HudDef for SPAWNDEFENSE while !bHideHUD")]
    public static bool Update(SPlayerController? pc, Vector2 screen)
    {
        if (pc?.myHUD is not SHud hud || screen.X <= 0f || screen.Y <= 0f)
        {
            return false;
        }

        if (pc.ViewTarget is SBasePawn viewed)
        {
            hud.P = viewed;
        }

        Name state = pc.GetStateName();
        // The cinematic camera hides the aim too: it is not the merc's view.
        if (hud.P is not { SPawnType: PawnType.SPAWNDEFENSE } || hud.bHideHUD || pc.bCinematicHideHud || pc.FreeCameraFlying != 0 ||
            state == NAME_s_MultiSpectating ||
            state == NAME_s_Spectating_Visitor || state == NAME_s_MultiSpectating_WhenKilled)
        {
            return false;
        }

        // PostRender's merc colour. HudDef writes enemy target names in it.
        (hud.Hud_R, hud.Hud_G, hud.Hud_B) = SHud.MercHudColour;
        FVector camera = pc.vCamLocation;
        FRotator view = pc.rCamRotation;
        float fov = pc.FovAngle;
        float aspect = screen.X / screen.Y;
        hud.UpdateSpotReticule(p => SHud.ProjectToCanvas(camera, view, fov, aspect, p));
        return true;
    }
}
