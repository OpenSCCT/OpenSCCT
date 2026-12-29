using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScctGame.Audio;
using OpenScctGame.Hud;
using OpenScctGame.Options;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=accessibility-play</c>: in a match, the HUD with the original look and with high contrast, large text,
/// tritanopia team colours and a black flash, and captions with arrows for sounds that play around the player. <c>--svm-play=NAME</c> picks another map.
/// With a window and <c>SVM_PLAY_SHOTS</c> it saves each view.
/// </summary>
public sealed class AccessibilityPlaySmoke : SmokeTest
{
    public const string TestName = "accessibility-play";

    private static readonly PlaySide[] s_sides = [PlaySide.Merc, PlaySide.Spy];
    private readonly List<string> _failures = [];
    private PlayRoot? _root;
    private int _side, _step;
    private double _next;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        double now = context.ElapsedSeconds;
        if (_root is null)
        {
            if (now < _next) return SmokeResult.Running;
            AccessibilityView.Apply(new AccessibilitySettings());
            _root = Start(context, s_sides[_side]);
            _step = 0;
            _next = 0;
            return SmokeResult.Running;
        }

        if (_root.LoadError is { } error) return SmokeResult.Fail(error);
        if (!_root.IsLoaded || _root.Session?.LocalPawn is null || _root.Hud?.Assets is null || _root.Session.LocalController is not { } pc)
            return SmokeResult.Running;
        if (_next == 0) _next = now + 4;
        if (now < _next) return SmokeResult.Running;

        HudLayer hud = _root.Hud;
        string side = s_sides[_side].ToString().ToLowerInvariant();
        void Flash()
        {
            hud.Effects.Reset();
            hud.Effects.ClientDamageHudEffect(pc, (int)SDamageType.SDTFlash, hud.EffectsTime);
        }

        _next = now + 0.7;
        switch (_step++)
        {
            case 0:
                MenuPage.Shot(hud, side + "-original");
                Flash();
                break;
            case 1:
                MenuPage.Shot(hud, side + "-flash-white");
                hud.Effects.Reset();
                AccessibilityView.Apply(new AccessibilitySettings
                {
                    HighContrastHud = true, TextSize = 150, TeamColours = AccessibilitySettings.Tritanopia,
                    FlashbangColour = AccessibilitySettings.FlashBlack, Captions = AccessibilitySettings.CaptionsAll, ReduceMotion = true,
                });
                _root.Audio?.Sound?.PlaySound(0, "Interface.Objectifs.Alarme", 0, false, _root.Session.LocalPawn.Location, 1f, 5000f, 1f, false);
                // One to the right, one behind and above.
                if (_root.Audio?.Sound is { } sound)
                {
                    FVector ear = sound.ListenerLocation;
                    new FRotator(0, sound.ListenerRotation.Yaw, 0).GetAxes(out FVector ahead, out FVector right, out _);
                    sound.PlaySound(0, "Armes_impacts.Armes.RA_GunDef_1shot", 0, true, ear + right * 400f, 1f, 5000f, 1f);
                    sound.PlaySound(0, "Armes_impacts.Impacts.RA_Break_Window", 0, true, ear - ahead * 300f + new FVector(0, 0, 500), 1f, 5000f, 1f);
                }

                break;
            case 2:
                Expect(hud.Accessibility.Changed > 0, side + ": the HUD filter has work");
                if (_root.Audio?.Sound is not null) Expect(hud.Captions.Feed.Count > 0, side + ": the alarm that played has a caption");
                if (_root.Audio?.Sound is not null)
                {
                    // The spy starts beside walls, so these reach them through an opening on the same level.
                    Expect(hud.Items.Count(i => i.Path == "Captions/Arrow") >= 4, side + ": the shot and the glass have an arrow");
                    if (s_sides[_side] == PlaySide.Merc) Expect(hud.Items.Any(i => i.Path == "Captions/Level"), side + ": the glass above has a mark");
                }

                MenuPage.Shot(hud, side + "-changed");
                Flash();
                break;
            case 3:
                MenuPage.Shot(hud, side + "-flash-black");
                AccessibilityView.Apply(new AccessibilitySettings());
                _root.QueueFree();
                _root = null;
                _next = now + 0.5;
                if (++_side < s_sides.Length) break;
                AccessibilityView.Apply(SettingsStore.Current.Accessibility);
                return _failures.Count == 0 ? SmokeResult.Pass("both sides") : SmokeResult.Fail(string.Join("; ", _failures));
        }

        return SmokeResult.Running;
    }

    private static PlayRoot Start(SmokeContext context, PlaySide side)
    {
        PlayConfig launcher = PlayConfig.FromOptions(context.App.Options);
        PlayRoot root = PlayRoot.Create(launcher with
        {
            Settings = launcher.Settings with
            {
                Map = context.App.Options.PlayMap ?? "SteeE", Side = side, Mode = "Story", Rules = PlayRules.PlayLevel,
                HostMode = PlayHostMode.Thread, Bots = 0,
            },
            Render = true, Hud = true, TicksPerFrame = 0, Pilot = null,
        });
        context.Tree.Root.AddChild(root);
        return root;
    }

    private void Expect(bool condition, string what)
    {
        if (!condition) _failures.Add(what);
    }
}
