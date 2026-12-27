using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Server;
using OpenScctGame.Fx;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=muzzle-flash</c>: every merc gun fired in first person from the keys, then in the hands of a merc bot
/// that stands across the spy's view, whose shots reach this machine only as the replicated muzzle count. With a window
/// it compares the picture of the flash with the one just before the shot, so a flash that is spawned but not drawn
/// fails: an unsilenced gun must brighten the picture around its muzzle, a silenced one must show no flash mesh.
/// SVM_PLAY_SHOTS names the folder the pictures go to. docs/EFFECTS.md, spec/equipment/merc-rifle.md rules 22 and 24.
/// </summary>
public sealed class MuzzleFlashSmoke : SmokeTest
{
    public const string TestName = "muzzle-flash";

    /// <summary>Pixels a visible flash must brighten by at least <see cref="BrightStep"/> (of 1280 x 720).</summary>
    private const int MinBrightPixels = 40;

    private const float BrightStep = 0.25f;

    private static readonly string[] Guns = BuildGuns();
    private readonly List<string> _done = [];
    private readonly List<string> _failed = [];
    private readonly ServerSide _server = new();
    private PlayRoot? _root;
    private bool _spyView;
    private bool _hooked;
    private int _gun;
    private int _phase;
    private long _at;
    private int _meshes;
    private int _flashes;
    private int _best;
    private Image? _before;
    private Image? _bestImage;
    private int _teardown = -1;
    private SmokeResult _final;

    public override string Name => TestName;

    private static string[] BuildGuns()
    {
        var list = new List<string> { "SBase.SWeaponDefense", "SBase.SWeaponDefense_Uzi", "SBase.SWeaponDefense_Shotgun" };
        foreach (MercRifleDefinition rifle in MercRifles.All)
        {
            list.Add(rifle.ClassPath);
        }

        for (int i = 0; i < Sidearms.All.Count; i++)
        {
            list.Add("sidearm:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return list.ToArray();
    }

    private static bool Silenced(string gun) => gun is "sidearm:0";

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_teardown >= 0)
        {
            return ++_teardown < 8 ? SmokeResult.Running : _final;
        }

        if (_root is null)
        {
            PlayConfig launcher = PlayConfig.FromOptions(context.App.Options);
            _root = PlayRoot.Create(launcher with
            {
                Settings = launcher.Settings with
                {
                    Map = context.App.Options.PlayMap ?? "SteeE", Side = _spyView ? PlaySide.Spy : PlaySide.Merc, Mode = "Story",
                    Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Inline, Bots = _spyView ? 1 : 0, Sidearms = true, Rifles = true,
                },
                Render = true, Hud = true, Audio = false, TicksPerFrame = 1, Pilot = null,
            });
            context.Tree.Root.AddChild(_root);
            return SmokeResult.Running;
        }

        if (_root.LoadError is { } error)
        {
            return Finish(SmokeResult.Fail(error));
        }

        if (_root.Session is not { LocalPawn: { } pawn, LocalController: { } pc, Host: { } host } session || pc.IsInState("WaitingForPawn"))
        {
            return SmokeResult.Running;
        }

        if (session.ServerFailure is { } failure)
        {
            return Finish(SmokeResult.Fail("server failed: " + failure.Message));
        }

        if (_root.Controls is { } controls)
        {
            if (controls.IsCaptured)
            {
                controls.ReleasePointer();
            }

            controls.RequireCapture = false;
            controls.Enabled = true;
        }

        if (!_hooked)
        {
            _hooked = true;
            if (_spyView)
            {
                host.BeforeWorldTick += _server.Tick;
            }
        }

        if (session.TicksRun < 120 || _root.Fx is not { } fx)
        {
            return SmokeResult.Running;
        }

        _server.ViewYaw = pc.Rotation.Yaw;
        string gun = Guns[_gun];
        long elapsed = session.TicksRun - _at;
        switch (_phase)
        {
            case 0:
                if (_spyView)
                {
                    _server.Gun = gun;
                }
                else if (session.ServerController?.Pawn is SBasePawn server)
                {
                    Give(server, gun);
                    session.ServerController.GotoState("s_PlayerWalkingSt2H");
                }

                _at = session.TicksRun;
                _phase = 1;
                break;
            case 1:
                if (elapsed < 90)
                {
                    break;
                }

                if (!_spyView && pawn.MyWeapon is SWeaponDefense own)
                {
                    own.GiveTo(pawn);
                    pawn.MyWeapon = own;
                    own.bDrawWeapon = true;
                }

                _at = session.TicksRun;
                _phase = 2;
                break;
            case 2:
                if (elapsed < 20)
                {
                    break;
                }

                _before = Picture();
                _meshes = fx.MuzzleMeshes;
                _flashes = fx.MuzzleFlashes;
                _best = 0;
                _bestImage = null;
                if (_spyView)
                {
                    _server.Shots = 4;
                }
                else
                {
                    session.Input.Set("bFire", true);
                    session.Input.Commands.Add(new InputCommand("Fire"));
                }

                _at = session.TicksRun;
                _phase = 3;
                break;
            case 3:
                if (elapsed >= 2 && !_spyView)
                {
                    session.Input.Set("bFire", false);
                }

                if (fx.LiveFlashes > 0 && _before is not null && Picture() is { } now)
                {
                    int bright = Brightened(_before, now);
                    if (bright > _best || _bestImage is null)
                    {
                        _best = bright;
                        _bestImage = now;
                    }
                }

                if (elapsed < 40)
                {
                    break;
                }

                Judge(gun, fx);
                _phase = 0;
                if (++_gun < Guns.Length)
                {
                    break;
                }

                if (!_spyView)
                {
                    _spyView = true;
                    _gun = 0;
                    _hooked = false;
                    _root.QueueFree();
                    _root = null;
                    break;
                }

                host.BeforeWorldTick -= _server.Tick;
                string text = string.Join("; ", _done);
                return Finish(_failed.Count == 0 ? SmokeResult.Pass(text) : SmokeResult.Fail(string.Join("; ", _failed) + " | " + text));
        }

        return SmokeResult.Running;
    }

    private void Judge(string gun, CombatFxView fx)
    {
        string view = _spyView ? "third" : "first";
        int flashes = fx.MuzzleFlashes - _flashes;
        int meshes = fx.MuzzleMeshes - _meshes;
        string line = $"{view} {gun}: flashes {flashes}, meshes {meshes}, brightened {_best}, at {Where(fx)}";
        _done.Add(line);
        GD.Print("SVM_MUZZLE " + line);
        if (System.Environment.GetEnvironmentVariable("SVM_PLAY_SHOTS") is { Length: > 0 } folder && _bestImage is not null)
        {
            Directory.CreateDirectory(folder);
            _bestImage.SavePng(Path.Combine(folder, view + "-" + gun.Replace(':', '-') + ".png"));
        }

        if (flashes == 0)
        {
            _failed.Add(line + " (no flash)");
        }
        else if (Silenced(gun) ? meshes != 0 : meshes == 0 || (_before is not null && _best < MinBrightPixels))
        {
            _failed.Add(line + (Silenced(gun) ? " (a silenced gun drew a flash)" : " (not visible)"));
        }
    }

    private string Where(CombatFxView fx)
    {
        if (_root!.GetViewport().GetCamera3D() is not { } camera)
        {
            return "no camera";
        }

        Vector3 at = fx.LastFlashAt;
        return $"{at} {(camera.IsPositionBehind(at) ? "behind the camera" : camera.UnprojectPosition(at).ToString())}";
    }

    private Image? Picture() => DisplayServer.GetName() == "headless" ? null : _root!.GetViewport().GetTexture().GetImage();

    private static int Brightened(Image before, Image now)
    {
        int count = 0;
        Vector2I size = now.GetSize();
        // The HUD's own changes (the ammunition, the reticle) lie outside or are thin; the flash is a filled patch.
        for (int y = size.Y / 6; y < size.Y * 5 / 6; y += 2)
        {
            for (int x = size.X / 4; x < size.X * 7 / 8; x += 2)
            {
                if (now.GetPixel(x, y).Luminance - before.GetPixel(x, y).Luminance > BrightStep)
                {
                    count += 4;
                }
            }
        }

        return count;
    }

    private static void Give(SBasePawn pawn, string gun)
    {
        pawn.MyWeapon?.Destroy();
        SWeaponDefense weapon = gun.StartsWith("sidearm:", StringComparison.Ordinal)
            ? new MercSidearm { Kind = int.Parse(gun[8..], System.Globalization.CultureInfo.InvariantCulture) }
            : OpenScct.Game.Devices.DeviceClasses.Index.Find(gun)?.Create() as SWeaponDefense
                ?? throw new InvalidOperationException("no weapon class " + gun);
        pawn.XLevel.SpawnActor(weapon, pawn.Location, default);
        weapon.GiveTo(pawn);
        weapon.bDrawWeapon = true;
        weapon.GotoState("s_Selected");
        pawn.MyWeapon = weapon;
        if (weapon is MercSidearm)
        {
            pawn.ActiveWeaponSlot = 1;
        }

        pawn.WeaponLoaded = 2;
        pawn.bWeaponTransit = false;
    }

    private SmokeResult Finish(SmokeResult result)
    {
        _final = result;
        _teardown = 0;
        _root?.QueueFree();
        return SmokeResult.Running;
    }

    /// <summary>The server's side of the third-person leg: holds the merc bot across the spy's view and fires his gun when asked.</summary>
    private sealed class ServerSide
    {
        private string? _given;
        private int _ticks;

        public string? Gun { get; set; }

        /// <summary>The direction the spy's camera looks in, from the client.</summary>
        public int ViewYaw { get; set; }

        public int Shots { get; set; }

        public void Tick(ServerHost host)
        {
            SPawnAttaque? spy = null;
            SPAWNDEFENSE? bot = null;
            foreach (SBasePawn p in host.World.Level.AllActors<SBasePawn>())
            {
                if (p.bDeleteMe || p.Health <= 0)
                {
                    continue;
                }

                spy ??= p as SPawnAttaque;
                bot ??= p as SPAWNDEFENSE;
            }

            if (spy is null || bot is null)
            {
                return;
            }

            spy.Health = 100;
            bot.Health = 100;
            int yaw = ViewYaw;
            FVector spot = spy.Location + (new FRotator(0, yaw, 0).Vector() * 200f) + (new FRotator(0, yaw + 16384, 0).Vector() * -70f);
            spot.Z = spy.Location.Z - spy.CollisionHeight + bot.CollisionHeight + 1f;
            if (FVector.Dist(bot.Location, spot) > 30f)
            {
                bot.SetLocation(spot);
            }

            bot.Velocity = new FVector(0f, 0f, bot.Velocity.Z);
            bot.Acceleration = default;
            bot.Rotation = new FRotator(0, yaw + 16384, 0);
            if (bot.Controller is SPlayerController pc)
            {
                pc.Rotation = bot.Rotation;
                pc.MyDesiredRotation = bot.Rotation;
            }

            if (Gun is { } gun && gun != _given)
            {
                _given = gun;
                Give(bot, gun);
            }

            if (Shots > 0 && ++_ticks % 8 == 0 && bot.MyWeapon is SWeaponDefense weapon)
            {
                Shots--;
                weapon.ServerFireWeapon(1);
            }
        }
    }
}
