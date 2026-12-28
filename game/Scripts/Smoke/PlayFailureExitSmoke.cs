using System;
using Godot;
using OpenScctGame.Play;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=play-failure-exit</c>: Escape leaves for the main menu when a match fails before it has a session,
/// and when the map load fails later or the connection of a loaded match closes. A checkout without the native audio
/// library takes the late load failure, any other the closed connection.
/// </summary>
public sealed class PlayFailureExitSmoke : SmokeTest
{
    public const string TestName = "play-failure-exit";

    private const int Failures = 2;

    private PlayRoot? _root;
    private int _done;
    private bool _pressed;
    private double _pressedAt;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_root is null)
        {
            if (_done == Failures) return SmokeResult.Pass("failures=" + _done);
            PlayConfig launch = PlayConfig.FromOptions(context.App.Options);
            launch = launch with
            {
                Settings = launch.Settings with { Map = context.App.Options.PlayMap ?? "TestBox", Bots = 0 },
                Audio = true, TicksPerFrame = 0, Pilot = null,
            };
            if (_done == 0) launch = launch with { CreateSession = _ => throw new InvalidOperationException("Smoke load failure.") };
            _root = PlayRoot.Enter(context.Tree, launch);
            _pressed = false;
            return SmokeResult.Running;
        }

        if (_pressed)
        {
            if (!GodotObject.IsInstanceValid(_root) && context.Tree.CurrentScene is MainMenu)
            {
                _root = null;
                _done++;
                return SmokeResult.Running;
            }
            return context.ElapsedSeconds - _pressedAt > 10
                ? SmokeResult.Fail($"Escape did not leave failed match {_done + 1}") : SmokeResult.Running;
        }

        if (_root.LoadError is { } error)
        {
            if (OpenScctGame.Controls.Pointer.IsCaptured) return SmokeResult.Fail("the failed match kept the pointer");
            GD.Print("SVM_FAILURE_EXIT " + error);
            _pressed = true;
            _pressedAt = context.ElapsedSeconds;
            context.Tree.Root.PushInput(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true });
            return SmokeResult.Running;
        }

        if (_root.IsLoaded && _root.Session is { LocalPawn: not null } session)
            session.Client.Connection?.Close("Smoke connection closed");
        return SmokeResult.Running;
    }
}
