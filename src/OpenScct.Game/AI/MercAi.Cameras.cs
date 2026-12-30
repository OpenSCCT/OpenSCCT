using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// The camera network: in a quiet moment at his post a merc looks through the map's cameras, one after another. What a
/// camera shows him he knows as if he had seen it himself (<see cref="CameraView"/>), so his team hears of a spy far
/// from anybody. His body stands blind meanwhile and can be grabbed, so he does it only with nothing going on, and
/// leaves at the first sign of trouble.
/// </summary>
public sealed partial class MercAi
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds on one camera, and on one that shows a shape he cannot make out yet")]
    private const float CamDwellSeconds = 2.6f, CamStareSeconds = 6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: once he knows who it is he goes after him")]
    private const float CamFoundSeconds = 0.8f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the most cameras of one look, and the pause to the next look")]
    private const int CamMost = 6;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: seconds between looks, and after a look he passed up")]
    private const float CamPauseSeconds = 35f, CamPassSeconds = 10f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how far each way the camera is swept, in rotation units (35 degrees)")]
    private const float CamSweep = 6400f;

    private SCamNetwork? _cam, _camFirst;
    private float _camAt, _camNext = -1f, _camFoundAt = -1f, _camKeyAt = -100f, _camAskedAt = -100f;
    private int _camSeen;

    /// <summary>Cameras looked through (diagnostics).</summary>
    public int CamerasWatched { get; private set; }

    private bool InCameraNetwork => Pc.IsInState(GadgetStates.s_UseObject_CamNetwork) ||
        Pc.IsInState(GadgetStates.s_UseObject_CamNetworkStWaitForServer) || Pc.IsInState(GadgetStates.s_UseObject_CamNetworkCrWaitForServer);

    /// <summary>The picture on his screen while he looks through a camera; <paramref name="dark"/> while a shot has put it out.</summary>
    internal bool CameraView(out FVector eye, out FRotator view, out bool dark)
    {
        eye = default;
        view = default;
        dark = false;
        if (!Pc.IsInState(GadgetStates.s_UseObject_CamNetwork) || Pawn.UsedObject is not SCamNetwork cam) return false;
        eye = cam.Location;
        view = new FRotator(cam.iPitch, cam.iYaw, 0);
        dark = cam.IsShotDisabled;
        return true;
    }

    /// <summary>At the post, nothing going on: the look round the cameras begins. True when it takes this tick's keys.</summary>
    private bool OpenCameras(float now, ref AiPlan plan)
    {
        if (_camNext < 0f) _camNext = now + (4f + 6f * Bot.Random.FRand()) * Bot.Personality.Tempo;
        if (now < _camNext || !Difficulty.UsesGadgets || SettingUp(now) || _watchYaw >= 0 && now < _scopeTo || Pc.bBinocularVision ||
            _flarePhase != 0 || now - Bot.HurtAt < 8f || _alert is not null || Pc.IsHudPerturbed || !GrenadeWeaponReady()) return false;
        int slot = GadgetSlot<SGadCamNetwork>(out SGadCamNetwork? network);
        if (slot < 0 || network is not { HasNetwork: true })
        {
            _camNext = now + CamPauseSeconds;
            return false;
        }

        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Visible || c.Confidence > 0.3f) return false;
        }

        if (!ReferenceEquals(Pawn.SelectedGadget, network))
        {
            if (Bot.Random.FRand() >= Bot.Utility)
            {
                _camNext = now + CamPassSeconds;
                return false;
            }

            if (plan.Keys.Command2 != AiCommand.None) return false;
            plan.Keys.Press(AiCommand.SelectGadget, slot);
            _camNext = now + 0.35f;
            return false;
        }

        if (!CameraPlace(now)) return false;
        if (NavFollower.Horizontal(Pawn.Velocity) > 5f || now - _camAskedAt < 1f) return false;
        _camAskedAt = now;
        _cam = _camFirst = null;
        _camSeen = 0;
        _camFoundAt = -1f;
        // The stop lasts at least as long as the look.
        _postUntil = System.MathF.Max(_postUntil, now + 12f);
        plan.Keys = default;
        plan.Keys.Press(AiCommand.AltFire);
        plan.Keys.bAltFire = 1;
        return true;
    }

    /// <summary>In the camera view: sweep, stare at a shape, step round the ring, leave. True while the view is on.</summary>
    private bool WatchCameras(float now, ref AiPlan plan)
    {
        if (!InCameraNetwork) return false;
        plan.Keys = default;
        plan.MoveYaw = null;
        plan.Crouched = null;
        plan.Yaw = null;
        plan.Pitch = null;
        DropCameraSpot();
        _camNext = now + CamPauseSeconds * Bot.Personality.Tempo;
        if (Pawn.UsedObject is not SCamNetwork cam) return true;
        if (!ReferenceEquals(cam, _cam))
        {
            _cam = cam;
            _camFirst ??= cam;
            _camAt = now;
            _camSeen++;
            CamerasWatched++;
        }

        AiContact? shape = null;
        bool near = false;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Visible && (shape is null || c.Confirmed && !shape.Confirmed)) shape = c;
            // A step or a voice by his own body: up from the screen.
            else if (!c.Visible && c.Confidence > 0.3f && now - c.Time < 1.5f && (c.Position - Pawn.Location).Size() < 900f) near = true;
        }

        if (shape is { Confirmed: true } && _camFoundAt < 0f) _camFoundAt = now;
        bool leave = near || now - Bot.HurtAt < 1f || _alert is not null || _bomb is not null || _camFoundAt >= 0f && now - _camFoundAt > CamFoundSeconds ||
            shape is null && Goal is not (GGuard or GInvestigate);
        float dwell = now - _camAt;
        bool done = cam.IsShotDisabled ? dwell > 0.5f : dwell > (shape is not null ? CamStareSeconds : CamDwellSeconds * Bot.Personality.Tempo);
        if (done && (_camSeen >= CamMost || cam.NextCam is null || ReferenceEquals(cam.NextCam, _camFirst))) leave = true;
        if ((leave || done) && now - _camKeyAt > 0.4f)
        {
            _camKeyAt = now;
            if (leave) plan.Keys.Press(AiCommand.AltFire);
            else plan.Keys.bUsing = 1;
            return true;
        }

        if (shape is not null)
        {
            FRotator to = (shape.Position - cam.Location).Rotation();
            plan.Yaw = to.Yaw & 0xFFFF;
            plan.Pitch = to.Pitch;
        }
        else
        {
            plan.Yaw = ((int)cam.YawConstraint.X + (int)(SvmMath.Sin(dwell * 2.4f) * CamSweep)) & 0xFFFF;
            plan.Pitch = (int)cam.PitchConstraint.X;
        }

        return true;
    }
}
