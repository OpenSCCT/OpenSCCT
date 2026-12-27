using System;
using System.Linq;
using Godot;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScctGame.UI;
using OpenScctGame.Controls;
using OpenScctGame.Hud;
using OpenScctGame.Options;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=hud-prompts</c>: on TestRange a spy stands at a terminal and then may talk to a grabbed merc, each
/// with the interaction prompt on and then off (the switch of Options, HUD, "HUD areas"). On must draw
/// the prompt, off must draw none, and holding Use must still bring up the list to choose from.
/// </summary>
public sealed class HudPromptsSmoke : SmokeTest
{
    public const string TestName = "hud-prompts";
    private const string UseKey = ControlActions.VirtualPrefix + "use";
    private const string VisionKey = ControlActions.VirtualPrefix + "vision1";

    private PlayRoot? _root;
    private int _phase;
    private ulong _since;
    private int _teardown = -1;
    private SmokeResult _result;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        if (_teardown >= 0) return ++_teardown < 8 ? SmokeResult.Running : _result;
        if (_root is null)
        {
            if (!SettingsStore.Isolated) return SmokeResult.Fail("hud-prompts requires isolated smoke settings");
            _root = TestRange.Start(context, PlaySide.Spy, bots: 1);
            _since = Time.GetTicksMsec();
            return SmokeResult.Running;
        }

        if (_root.LoadError is { } error) return Finish(error);
        if (_root.Session is not { } session || session.LocalController is not { } pc || _root.Hud is not { } hud || _root.Controls is not { } input)
            return SmokeResult.Running;
        if (session.ServerFailure is { } failure) return Finish(failure.Message);
        if (Waited(60)) return Finish($"phase {_phase} in {pc.GetStateName()} timed out");
        try
        {
            Play(session, pc, hud, input);
        }
        catch (InvalidOperationException problem)
        {
            Shot("failed");
            return Finish($"phase {_phase}: {problem.Message}");
        }

        return SmokeResult.Running;
    }

    private void Play(PlaySession session, SPlayerController pc, HudLayer hud, PlayInput input)
    {
        // What the server tells a spy who holds a merc with a voice channel, for as long as the Speak line is under test.
        pc.bCanTalkToGuy = _phase is 5 or 6;
        switch (_phase)
        {
            case 0 when TestRange.Walking(pc):
                input.RequireCapture = false;
                input.CapturePointer = false;
                if (session.Bots is { } bots) bots.Stopped = true;
                TestRange.Station station = TestRange.Stations()["Terminal"];
                TestRange.Place(session, _ => session.ServerController, station.Spot, station.Yaw);
                TestRange.Face(pc, station.Yaw);
                Next();
                break;
            case 1 when Waited(1.5) && pc.IManager?.HasUsableInteractions() == true:
                Require(List(hud), "no list at the terminal while the prompt is on");
                Shot("terminal on");
                Switch("Speak", HudAreas.Off);
                Next();
                break;
            case 2 when Waited(0.5):
                Require(pc.IManager!.HasUsableInteractions() && !List(hud), "the list shows at the terminal while the prompt is off");
                Shot("terminal off");
                input.Key(UseKey, true);
                Next();
                break;
            case 3 when Waited(0.5):
                Require(List(hud), "holding Use does not bring up the list");
                Shot("terminal off, Use held");
                // Exit stands last in the list: choose it, so that Use does not start the hack.
                pc.IManager!.SelectedInteractions = pc.IManager.NbObjects - 1;
                input.Key(UseKey, false);
                Next();
                break;
            case 4 when Waited(0.7) && TestRange.Walking(pc):
                Require(!List(hud), "the list stays after Use was released");
                Switch("Speak", HudAreas.Both);
                Next();
                break;
            case 5 when Waited(0.5):
                Require(Drawn(hud, "Speak/"), "no Speak line for a spy who can talk to his victim while the prompt is on");
                Shot("speak on");
                Switch("Speak", HudAreas.Off);
                Next();
                break;
            case 6 when Waited(0.5):
                Require(hud.Snapshot.SpeakPrompt.Length > 0 && !Drawn(hud, "Speak/"), "the Speak line shows while the prompt is off");
                Shot("speak off");
                input.Key(VisionKey, true);
                input.Key(VisionKey, false);
                Next();
                break;
            case 7 when Waited(2) && hud.Snapshot.VisionName.Length > 0:
                Require(Drawn(hud, "Vision/"), "no vision mode name while it is on");
                Shot("vision on");
                Switch("Vision", HudAreas.MercOnly);
                Next();
                break;
            case 8 when Waited(0.5):
                Require(hud.Snapshot.VisionName.Length > 0 && !Drawn(hud, "Vision/"), "the vision mode name shows while it is off for spies");
                Require(Drawn(hud, "Gadget/"), "hiding the vision mode name took the gadget box with it");
                Shot("vision off");
                _ = Finish(null);
                break;
        }
    }

    /// <summary>Saves the choice as the options screen does.</summary>
    private static void Switch(string element, string role)
    {
        GameSettings settings = SettingsStore.Current;
        HudAreas.Show(settings, element, role);
        SettingsStore.Save(settings);
    }

    private static bool List(HudLayer hud) => hud.Interaction!.DrawList.Items.Count > 0;

    private static bool Drawn(HudLayer hud, string path) =>
        hud.ActivePage!.DrawList.Items.Any(i => i.Path.StartsWith(path, StringComparison.Ordinal));

    private static void Require(bool ok, string problem)
    {
        if (!ok) throw new InvalidOperationException(problem);
    }

    private bool Waited(double seconds) => Time.GetTicksMsec() - _since > seconds * 1000;

    private void Next()
    {
        _phase++;
        _since = Time.GetTicksMsec();
    }

    private void Shot(string label) => TestRange.Shot(_root, TestName, _phase, label);

    private SmokeResult Finish(string? failure)
    {
        _result = failure is null
            ? SmokeResult.Pass("the action list, the Speak line and the vision mode name show while on and hide while off; holding Use shows the list")
            : SmokeResult.Fail(failure);
        _teardown = 0;
        _root?.QueueFree();
        return SmokeResult.Running;
    }
}
