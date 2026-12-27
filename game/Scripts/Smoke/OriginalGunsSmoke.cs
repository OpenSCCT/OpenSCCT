using System;
using System.IO;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScctGame.Options;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// The three original merc guns in a round with the default rules, granted the way a player gets them. The saved loadout
/// asks for added guns and a pistol, which the default rules turn into the original gun and no pistol. Each gun is drawn
/// from the eye, with its laser, through its scope where it has one, firing and reloading.
/// </summary>
public sealed class OriginalGunsSmoke : SmokeTest
{
    public const string TestName = "original-guns";

    private static readonly (string Saved, string Gun, string Shot, int Clip, int Reserve, bool Scope)[] Guns =
    [
        ("Svm.M4A1S", MercPrimarySelection.Rifle, "rifle", 25, 125, true),
        ("Svm.CompactSMG", MercPrimarySelection.Uzi, "uzi", 60, 360, false),
        ("Svm.PumpShotgun", MercPrimarySelection.OriginalShotgun, "shotgun", 6, 50, false),
    ];

    private PlayRoot? _root;
    private int _gun, _phase, _settle, _clip;
    private long _at;
    private string? _savedGun, _savedPistol;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        var want = Guns[_gun];
        LoadoutSettings loadout = SettingsStore.Current.Loadout;
        if (_root is null)
        {
            // The last round's scene leaves the tree first.
            if (_settle > 0 && _settle-- > 0) return SmokeResult.Running;
            _savedGun ??= loadout.MercWeapon;
            _savedPistol ??= loadout.MercSidearm;
            loadout.MercWeapon = want.Saved;
            loadout.MercSidearm = Sidearms.Get(SidearmKind.Unsuppressed).CarryId;
            PlayConfig launch = PlayConfig.FromOptions(context.App.Options);
            _root = PlayRoot.Create(launch with
            {
                Settings = new PlaySettings { Map = "AquaE", Side = PlaySide.Merc, Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Inline, Bots = 0 },
                Render = true, Hud = true, Audio = false, TicksPerFrame = 1, Pilot = null,
            });
            context.Tree.Root.AddChild(_root);
            _phase = 0;
            return SmokeResult.Running;
        }

        if (_root.LoadError is { } error) return Done(SmokeResult.Fail(error));
        if (_root.Session is not { LocalPawn: SPAWNDEFENSE pawn, LocalController: { } pc, ServerController.Pawn: SBasePawn server } session ||
            pc.IsInState("WaitingForPawn")) return SmokeResult.Running;
        if (_root.Controls is { } controls)
        {
            if (controls.IsCaptured) controls.ReleasePointer();
            controls.RequireCapture = false;
            controls.Enabled = true;
        }

        if (session.TicksRun < 150) return SmokeResult.Running;
        long elapsed = session.TicksRun - _at;
        switch (_phase)
        {
            case 0:
                if (pawn.MyWeapon is not SWeaponDefense gun || server.MyWeapon is not SWeaponDefense authority)
                    return Done(SmokeResult.Fail(want.Shot + ": the merc has no gun"));
                string got = $"{WeaponAttachments.Key(gun)} {gun.ClipAmmo}/{gun.ClipMaxAmmo} of {gun.Ammo}/{gun.MaxAmmo}";
                if (WeaponAttachments.Key(gun) != want.Gun || WeaponAttachments.Key(authority) != want.Gun)
                    return Done(SmokeResult.Fail($"{want.Saved} gave {got}, expected {want.Gun}"));
                if ((gun.ClipAmmo, gun.ClipMaxAmmo, gun.Ammo) != (want.Clip, want.Clip, want.Reserve))
                    return Done(SmokeResult.Fail($"{want.Shot}: {got}, expected {want.Clip} of {want.Reserve}"));
                if (pawn.SidearmWeapon is not null || server.SidearmWeapon is not null)
                    return Done(SmokeResult.Fail(want.Shot + ": the merc carries a pistol"));
                if (gun.bCanSnipe != want.Scope) return Done(SmokeResult.Fail(want.Shot + ": wrong scope"));
                Shot("hip");
                session.Input.Commands.Add(new InputCommand("SwitchLaser"));
                Next(session);
                break;
            case 1:
                if (elapsed < 40) break;
                if (!pawn.TorcheLaser!.bInUse) return Done(SmokeResult.Fail(want.Shot + ": the built-in laser does not turn on"));
                Shot("laser");
                session.Input.Commands.Add(new InputCommand("SetScope", 1));
                Next(session);
                break;
            case 2:
                if (elapsed < 60) break;
                if (pc.bBinocularVision != want.Scope) return Done(SmokeResult.Fail($"{want.Shot}: scope raised {pc.bBinocularVision}"));
                Shot(want.Scope ? "scope" : "no-scope");
                session.Input.Commands.Add(new InputCommand("SetScope", 0));
                Next(session);
                break;
            case 3:
                if (elapsed < 60) break;
                _clip = ((SWeaponDefense)pawn.MyWeapon!).ClipAmmo;
                session.Input.Set("bFire", true);
                session.Input.Commands.Add(new InputCommand("Fire"));
                Next(session);
                break;
            case 4:
                if (elapsed == 2) Shot("fire");
                if (elapsed < 4) break;
                session.Input.Set("bFire", false);
                if (((SWeaponDefense)pawn.MyWeapon!).ClipAmmo >= _clip) return Done(SmokeResult.Fail(want.Shot + ": did not fire"));
                Next(session);
                break;
            case 5:
                if (elapsed < 90) break;
                session.Input.Commands.Add(new InputCommand("Reload"));
                pawn.MyWeapon!.Reload();
                Next(session);
                break;
            case 6:
                if (elapsed < 50) break;
                Shot("reload");
                if (pawn.TorcheLaser!.bInUse) return Done(SmokeResult.Fail(want.Shot + ": the laser stays on during the reload"));
                Next(session);
                break;
            default:
                if (((SWeaponDefense)pawn.MyWeapon!).ClipAmmo != want.Clip || !pawn.TorcheLaser!.bInUse)
                {
                    if (elapsed < 500) break;
                    return Done(SmokeResult.Fail($"{want.Shot}: after the reload clip {((SWeaponDefense)pawn.MyWeapon).ClipAmmo}, laser {pawn.TorcheLaser!.bInUse}"));
                }

                _root.QueueFree();
                _root = null;
                _settle = 10;
                if (++_gun == Guns.Length)
                    return Done(SmokeResult.Pass("rifle 25/125 with its scope, Uzi 60/360 and shotgun 6/50, each with its laser and no pistol, from saved added guns"));
                break;
        }

        return SmokeResult.Running;
    }

    private void Next(PlaySession session)
    {
        _phase++;
        _at = session.TicksRun;
    }

    private void Shot(string what)
    {
        if (DisplayServer.GetName() == "headless" || System.Environment.GetEnvironmentVariable("SVM_PLAY_SHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        _root!.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, Guns[_gun].Shot + "-" + what + ".png"));
    }

    private SmokeResult Done(SmokeResult result)
    {
        LoadoutSettings loadout = SettingsStore.Current.Loadout;
        if (_savedGun is not null) loadout.MercWeapon = _savedGun;
        if (_savedPistol is not null) loadout.MercSidearm = _savedPistol;
        _root?.QueueFree();
        return result;
    }
}
