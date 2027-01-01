using System;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScctGame.Play.Session;

/// <summary>
/// Mouse look as Reloaded scales it (spec/native/reloaded-features-from-code.md rule 23). One count turns <c>3 x
/// multiplier</c> rotation units at any tick rate and window size. The look multipliers are the only sensitivity
/// settings.
/// <list type="number">
/// <item>Reloaded reads the mouse once a frame (DirectInput GetDeviceState, 0x100b6920).</item>
/// <item><c>aMouseX = counts x Speed x 0.1</c> (game 0x109fc165). Reloaded forces Speed to 1.0 (hook at
/// 0x109fda59).</item>
/// <item>Reloaded's look multiplier (hook at 0x109fc177, 0x100b6d00): <c>aMouseX x multiplier / 10</c>.</item>
/// <item>UInput::ReadInput scales by 2 / DeltaTime (0x109fea16), which cancels the DeltaTime of the rotation
/// code.</item>
/// <item>aTurn = SizeX aMouseX / 640 and aLookUp = SizeY aMouseY / 480. Both sizes (Player+0xa0, +0xa4) stay 640 and
/// 480 in a match, so aTurn = aMouseX. fTurnValue is 0.75 aTurn
/// (<see cref="OpenScct.Game.Movement.ControlInput"/>).</item>
/// <item>Reloaded sets fSensibiliteSouris every frame (0x10019b20): 4.0, or 0.4 in a camera view, where aTurn and
/// aLookUp are also scaled by the camera setting x 10. The profile's MouseSensitivity has no effect.</item>
/// </list>
/// </summary>
public sealed record MouseLook
{
    /// <summary>The axis binding speed Reloaded forces on every axis binding (the stock INI says 6.00).</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100b6d30 at game 0x109fda59: the axis binding's SPEED= value is replaced by 1.0 (0x102bfce8)")]
    public float AxisSpeed { get; init; } = 1f;

    /// <summary>The axis exec's scale of a mouse event (aMouseX = Delta x Invert x Speed x 0.1).</summary>
    [Provenance(ProvenanceKind.Decoded, "game 0x109fc165..0x109fc171: fld Delta, fimul Invert, fmul Speed, fmul 0.1 (0x10c109e8), IST_Axis branch")]
    public const float AxisEventScale = 0.1f;

    /// <summary>Reloaded divides its look multiplier by this before scaling the axis.</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100b6d15: fmul multiplier, fdiv 10.0 (0x102bfcf4)")]
    public const float MultiplierDivisor = 10f;

    /// <summary>UInput::ReadInput multiplies every input float by this over the frame's DeltaTime.</summary>
    [Provenance(ProvenanceKind.Decoded, "game 0x109fea16: Scale = 2.0 (0x10c10acc) / DeltaSeconds, applied to each CPF_Input FloatProperty")]
    public const float ReadInputScale = 2f;

    /// <summary>The fSensibiliteSouris Reloaded writes every frame outside camera views.</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x10019b20: PlayerController+0x5cc (fSensibiliteSouris) = 4.0 (0x40800000)")]
    public const float ReloadedSensibilite = 4f;

    /// <summary>The fSensibiliteSouris Reloaded writes in a camera view (sticky camera, camera network).</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x10019b20: fSensibiliteSouris = 0.4 (0x3ecccccd) and aTurn, aLookUp x camera setting x 10 when the camera-view flag 0x1036abbc is set")]
    public const float CameraSensibilite = 0.4f;

    /// <summary>The camera view's axis scale over the camera setting (with <see cref="CameraSensibilite"/>).</summary>
    public const float CameraAxisScale = 10f;

    /// <summary>The response curves' divisors of the spy's mouse free look (Linear, CurveSoft, CurveMedium, CurveAggressive).</summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100b6c39: free look / table[curve] (0x103411b4, stride 8: 1.0, 0.5, 0.4, 0.3333)")]
    private static readonly float[] CurveDivisors = [1f, 0.5f, 0.4f, 1f / 3f];

    /// <summary>The curves in <see cref="CurveDivisors"/> order (the settings' Responses).</summary>
    private static readonly string[] CurveNames = ["Linear", "CurveSoft", "CurveMedium", "CurveAggressive"];

    /// <summary>
    /// Rotation units a count turns with a multiplier of 1: 0.75 x 0.1 x Speed / 10 x 2 x 4 x 50 = 3.
    /// </summary>
    public static float UnitsPerCount => OpenScct.Game.Movement.MovementK.LookScale * AxisEventScale / MultiplierDivisor * ReadInputScale
        * ReloadedSensibilite * OpenScct.Game.Movement.MovementK.RotationRateScale;

    /// <summary>The look mode of the controller groups (GamepadInput's counts).</summary>
    public bool Pad { get; init; }

    /// <summary>The spy mouse free look's response curve (Linear, CurveSoft, CurveMedium or CurveAggressive).</summary>
    public string SpyFreeLookResponse { get; init; } = "Linear";

    /// <summary>Reloaded spy free look (gun holstered), controls_spy_config_kbm.free_look.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/reloaded/FEATURES.md rl:input.sens: spy kbm free_look 1.4")]
    public float SpyFreeLook { get; init; } = 1.4f;

    /// <summary>Reloaded spy gun look (gun drawn), controls_spy_config_kbm.gun_look.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/reloaded/FEATURES.md rl:input.sens: spy kbm gun_look 1.0")]
    public float SpyGunLook { get; init; } = 1f;

    /// <summary>Reloaded merc look, controls_merc_config_kbm.look.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/reloaded/FEATURES.md rl:input.sens: merc kbm look 1.0")]
    public float MercLook { get; init; } = 1f;

    /// <summary>The spy's binoculars (controls_spy_config_kbm.scope), in place of the look multiplier.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/reloaded/FEATURES.md rl:input.sens: spy kbm scope 0.75")]
    public float SpyScope { get; init; } = 0.75f;

    /// <summary>The merc's sniper scope (controls_merc_config_kbm.scope), in place of the look multiplier.</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/reloaded/FEATURES.md rl:input.sens: merc kbm scope 0.75")]
    public float MercScope { get; init; } = 0.75f;

    /// <summary>
    /// The merc scope's vertical scale (scope_vertical). The stock scope is slower up and down (about 40.8 %). 2.45
    /// makes it 1:1 and 1 is the stock speed.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "spec/reloaded/FEATURES.md rl:input.sens: merc kbm scope_vertical 2.45; 2.45 x 0.408 = 1")]
    public float MercScopeVertical { get; init; } = 2.45f;

    /// <summary>The spy's vertical look scale (controls_spy_config_kbm.vertical).</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/reloaded/FEATURES.md rl:input.sens: spy kbm vertical 3.5")]
    public float SpyVertical { get; init; } = SpyVerticalDefault;

    /// <summary>The merc's vertical look scale (controls_merc_config_kbm.vertical).</summary>
    [Provenance(ProvenanceKind.Decoded, "spec/reloaded/FEATURES.md rl:input.sens: merc kbm vertical 1.0")]
    public float MercVertical { get; init; } = MercVerticalDefault;

    public const float SpyVerticalDefault = 3.5f;

    public const float MercVerticalDefault = 1f;

    /// <summary>The spy's sticky camera and camera network (controls_spy_config_kbm.cam).</summary>
    public float SpyCam { get; init; } = 1f;

    /// <summary>The merc's camera views (controls_merc_config_kbm.cam).</summary>
    public float MercCam { get; init; } = 1f;

    /// <summary>The held sensitivity clutches' multiplier (rl:input.clutch), 1 when none is held.</summary>
    public float Clutch { get; init; } = 1f;

    /// <summary>A user multiplier over everything (1 keeps the original's scaling).</summary>
    public float Scale { get; init; } = 1f;

    public bool InvertY { get; init; }

    /// <summary>Profile InvertX: the spy's free look turns the other way (bInvertHorizontalAxisCamSpy).</summary>
    public bool InvertXSpy { get; init; }

    /// <summary>The fSensibiliteSouris Reloaded gives the controller in its current view.</summary>
    public static float SensibiliteFor(SPlayerController pc) => InCameraView(pc) ? CameraSensibilite : ReloadedSensibilite;

    /// <summary>Writes one tick's look axes, sensitivity and the spy X inversion to the controller.</summary>
    public void Apply(SPlayerController pc, float countsX, float countsY)
    {
        ArgumentNullException.ThrowIfNull(pc);
        (pc.aMouseX, pc.aMouseY, pc.aTurn, pc.aLookUp) = Axes(pc, countsX, countsY);
        pc.fSensibiliteSouris = SensibiliteFor(pc);
        pc.bInvertHorizontalAxisCamSpy = InvertXSpy;
        pc.UseObjectMouseInput = !Pad;
    }

    /// <summary>The axes <see cref="Apply"/> would write. Turn and LookUp include the camera-view scale.</summary>
    [Provenance(ProvenanceKind.Decoded, "aMouseX = counts x Speed x 0.1 x multiplier / 10 x 2 / DeltaTime (game 0x109fc165, Reloaded 0x100b6d00, ReadInput 0x109fea16); aTurn = SizeX aMouseX / 640 (game 0x10aaa919)")]
    [Provenance(ProvenanceKind.Measured, "live read of the original in a match (Reloaded V4.0c, 2560 x 1440 window): Player+0xa0 = 640, +0xa4 = 480, fSensibiliteSouris 4.0")]
    [Provenance(ProvenanceKind.Estimated, "ReadInput's DeltaTime is our fixed tick (the counts are summed per tick, as Reloaded sums them per frame)")]
    public (float MouseX, float MouseY, float Turn, float LookUp) Axes(SPlayerController pc, float countsX, float countsY)
    {
        ArgumentNullException.ThrowIfNull(pc);
        (float h, float v) = Multipliers(pc);
        float k = AxisSpeed * AxisEventScale / MultiplierDivisor * (ReadInputScale / OpenScct.Core.Sim.DeltaTime) * Scale * Clutch;
        float mouseX = countsX * k * h;
        float mouseY = (InvertY ? -countsY : countsY) * k * v;
        float view = InCameraView(pc) ? CameraAxisScale : 1f;
        return (mouseX, mouseY, mouseX * view, mouseY * view);
    }

    /// <summary>
    /// Reloaded's look multipliers for the mouse in the controller's current view (Reloaded.Core 0x100b6b70). The
    /// groups' <c>vertical</c> is never used.
    /// <list type="bullet">
    /// <item>A camera view (sticky cam, camera network): the side's <c>cam</c>.</item>
    /// <item>The merc: <c>look</c>, times <c>scope</c> in the sniper scope and <c>scope_vertical</c> for its
    /// vertical.</item>
    /// <item>The spy: <c>gun_look</c> with the gun drawn (WeaponLoaded 2), else <c>free_look</c> over its response
    /// curve's divisor. Times <c>binoculars</c> under the binoculars.</item>
    /// </list>
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100b6b70 (mouse: cl = 0): spy group 0x103ff9b0 (free 9b0, gun 9b4, sticky cam 9bc, binoculars 9c0, free curve 9cc), merc group 0x103ffa04 (look a04, cam net a0c, scope a10, scope vertical a14); bBinocularVision (0xc38 & 0x2000000) multiplies; vertical only on the pad path")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100b2840 (pad): the same group fields from 0x103ff988 (spy) and 0x103ff9d8 (merc); the groups' vertical is not read")]
    public (float Horizontal, float Vertical) Multipliers(SPlayerController pc)
    {
        ArgumentNullException.ThrowIfNull(pc);
        bool merc = pc.SBPawn is SPAWNDEFENSE;
        if (InCameraView(pc))
        {
            float cam = merc ? MercCam : SpyCam;
            return (cam, cam);
        }

        // Neither Reloaded's mouse path nor its pad code (0x100b2840) reads the groups' vertical for the look.
        const float vertical = 1f;
        if (merc)
        {
            float look = MercLook;
            return pc.bBinocularVision ? (look * MercScope, look * MercScope * MercScopeVertical) : (look, look * vertical);
        }

        float spy = (pc.SBPawn?.WeaponLoaded ?? 0) == 2 ? SpyGunLook : SpyFreeLook / CurveDivisor(SpyFreeLookResponse);
        return pc.bBinocularVision ? (spy * SpyScope, spy * SpyScope) : (spy, spy * vertical);
    }

    /// <summary>The controller is in a camera view (sticky camera, camera network): Reloaded's camera-view flag.</summary>
    public static bool InCameraView(SPlayerController pc) =>
        pc.SBPawn?.UsedObject is SOrientableObject &&
        (GadgetStates.InStickyCamViewState(pc) || pc.StateNode is SPlayerController.s_UseObject_Mirador);

    private float CurveDivisor(string response)
    {
        if (Pad)
        {
            // The controller's curves are GamepadInput's own response shaping.
            return 1f;
        }

        int i = Array.IndexOf(CurveNames, response);
        return i < 0 ? 1f : CurveDivisors[i];
    }
}
