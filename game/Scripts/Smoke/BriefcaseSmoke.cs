using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// A spy delivers the Story hard drive with the real Use key: the disk must be put in the open case, and the lid must
/// not close through his hand. SVM_PLAY_SHOTS keeps a picture every few frames.
/// </summary>
public sealed class BriefcaseSmoke : SmokeTest
{
    public const string TestName = "briefcase";
    public override string Name => TestName;

    private const int ShotEvery = 6;
    private readonly HashSet<string> _states = [];
    private PlayRoot? _root;
    private KeyPilot? _keys;
    private SFlag? _flag;
    private SFlagDropZone? _case;
    private int _phase;
    private int _frame;
    private int _sinceFrame;
    private int _dropFrame = -1;
    private int _takenFrame = -1;
    private int _lidOpenAtDrop;
    private int _shots;
    private int _teardown;

    public override SmokeResult Step(SmokeContext context)
    {
        if (_teardown > 0) return ++_teardown > 8 ? SmokeResult.Pass($"states={string.Join(",", _states)}") : SmokeResult.Running;
        if (_root is null)
        {
            var config = PlayConfig.FromOptions(context.App.Options);
            _root = PlayRoot.Create(config with
            {
                Settings = config.Settings with
                {
                    Map = System.Environment.GetEnvironmentVariable("SVM_BRIEFCASE_MAP") ?? "AquaE",
                    Mode = "Story", Side = PlaySide.Spy, Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Inline, Bots = 0,
                },
                TicksPerFrame = 1,
                Audio = false,
            });
            _root.ProcessPriority = -10;
            context.Tree.Root.AddChild(_root);
            return SmokeResult.Running;
        }

        if (_root.LoadError is { } error) return SmokeResult.Fail(error);
        if (_root.Session?.ServerFailure is { } failure) return SmokeResult.Fail(failure.Message);
        if (!_root.IsLoaded || _root.Session?.LocalController is not { SBPawn: { } pawn } pc ||
            _root.Session.ServerController is not { SBPawn: { } serverPawn } authority) return SmokeResult.Running;
        ++_frame;
        _keys ??= KeyPilot.Attach(_root);
        _keys.Update();
        if (!_keys.Ready) return SmokeResult.Running;
        _states.Add(pc.GetStateName().ToString());
        int waited = _frame - _sinceFrame;
        if (_case is not null) Watch();
        switch (_phase)
        {
            case 0:
                _flag = _root.Session.Host.World.Level.Actors.OfType<SFlag>()
                    .FirstOrDefault(f => !f.bPS2Objective && f.Objective is { ObjectiveTaken: false } && f.DropZone.Any(z => z is SFlagDropZone));
                if (_flag is null) return SmokeResult.Fail("no Story hard drive with a case on this map");
                _case = _flag.DropZone.OfType<SFlagDropZone>().First();
                FVector stand = _case.Location + _case.Rotation.Vector() * 85f;
                stand.Z = _case.InteractionObj?.Location.Z ?? stand.Z;
                OpenScct.Game.Objectives.DiskCarryRules.PickupFlag(authority, _flag);
                Place(authority, stand); Place(pc, stand);
                _root.Session.Host.Movement.EndpointOf(authority)?.Server?.ReinitPawn();
                Next();
                break;
            case 1 when waited > 120:
                _keys.Press("bUsing");
                Next();
                break;
            case 2:
                if (pc.IsInState("s_MenuInteraction") && pc.IManager?.GetCurrentInteraction() is SFlagDropZoneInteraction)
                {
                    _keys.Release("bUsing");
                    Next();
                }
                else if (waited % 15 == 0 && pc.IsInState("s_MenuInteraction")) _keys.Tap("BT_Down");
                else if (waited > 400) return SmokeResult.Fail("the menu never offered Drop: " + Detail(pc, authority));
                break;
            case 3:
                if (_dropFrame < 0 && authority.IsInState("s_PutFlagInDropZone"))
                {
                    _dropFrame = _frame;
                    _lidOpenAtDrop = LidPitch();
                }

                if (_takenFrame < 0 && _flag!.Objective is { ObjectiveTaken: true }) _takenFrame = _frame;
                if (waited % ShotEvery == 0)
                {
                    SFlag? shown = pawn.CarriedFlag;
                    GD.Print($"BRIEFCASE f={waited} client={pc.GetStateName()} server={authority.GetStateName()} lid={LidPitch()} " +
                        $"anim={pawn.PawnAnim.GetAnimFrame(0):F3} at={pawn.Location} case={_case!.Location} flag={_flag!.Location} bone={_flag.AttachmentBone} " +
                        $"hidden={_flag.bHidden} phys={_flag.Physics} shown={shown?.AttachmentBone} hand={Hand(pawn)}");
                    Save(context, $"briefcase-{_shots++:D2}.png");
                }

                if (_takenFrame >= 0 && _frame - _takenFrame > 90)
                {
                    if (_dropFrame < 0) return SmokeResult.Fail("the drop state was skipped");
                    GD.Print($"BRIEFCASE lid at drop={_lidOpenAtDrop} drop={_dropFrame - _sinceFrame} taken={_takenFrame - _sinceFrame}");
                    _keys.ReleaseAll(); _root.QueueFree(); _teardown = 1;
                }
                else if (waited > 900) return SmokeResult.Fail("never delivered: " + Detail(pc, authority));
                break;
        }

        return SmokeResult.Running;
    }

    private void Next()
    {
        ++_phase;
        _sinceFrame = _frame;
    }

    private int LidPitch() => _case?.Cover is { } lid ? FRotator.NormalizeAxis(lid.Rotation.Pitch - _case.Rotation.Pitch) : 0;

    private string Hand(SBasePawn pawn) => _root!.Pawns is { } pawns && pawns.TryGetBone(pawn, new Name("B L Hand"), out Transform3D t)
        ? UeSpace.ToUe(t.Origin).ToString() : "none";

    /// <summary>The camera beside and above the case, looking into it.</summary>
    private void Watch()
    {
        FVector at = _case!.Location + new FVector(0, 0, 15);
        _case.Rotation.GetAxes(out FVector x, out FVector y, out _);
        FVector camera = at + x * 20f + y * 85f + new FVector(0, 0, 55);
        _root!.View!.SetUeCamera(camera, (at + x * 20f - camera).Rotation(), 75f, cut: true);
    }

    private static string Detail(SPlayerController pc, SPlayerController authority) =>
        $"client={pc.GetStateName()} at={pc.SBPawn?.Location} server={authority.GetStateName()} at={authority.SBPawn?.Location} " +
        $"entry={pc.IManager?.GetCurrentInteraction()?.GetType().Name} carry={pc.SBPawn?.CarriedFlag?.ActorId}/{authority.SBPawn?.CarriedFlag?.ActorId}";

    private void Place(SPlayerController controller, FVector at)
    {
        SBasePawn pawn = controller.SBPawn!;
        pawn.Velocity = pawn.Acceleration = default;
        if (MovementNatives.Driver(pawn) is { } driver) { driver.FarMoveActor(pawn, at); driver.GetState(pawn).TraversalBase = null; }
        else pawn.SetLocation(at);
        pawn.SetBase(null); pawn.bJustTeleported = true;
        pawn.Rotation = new FRotator(0, (_case!.Rotation.Yaw + 32768) & 0xFFFF, 0);
        controller.Rotation = pawn.Rotation; controller.Location = pawn.Location;
    }

    private static void Save(SmokeContext context, string name)
    {
        string? folder = System.Environment.GetEnvironmentVariable("SVM_PLAY_SHOTS");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        using Image image = context.Tree.Root.GetTexture().GetImage();
        image.Resize(image.GetWidth() / 2, image.GetHeight() / 2);
        image.SavePng(Path.Combine(folder, name));
    }
}
