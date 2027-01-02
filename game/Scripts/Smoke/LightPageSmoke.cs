using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>A smoke test of the light menu pages: it goes through stages, drives the page by keys and mouse, and collects problems.</summary>
public abstract class LightPageSmoke : SmokeTest
{
    private protected readonly List<string> _problems = [];

    /// <summary>The stage being run and the frames spent in it.</summary>
    private protected int _stage, _frames;

    /// <summary>When the stage began, in ticks.</summary>
    private protected ulong _since;

    private protected SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        _since = Time.GetTicksMsec();
        return SmokeResult.Running;
    }

    private protected void Expect(bool holds, string problem)
    {
        if (!holds) _problems.Add(problem);
    }

    /// <summary>Passes when no problem was found, otherwise fails with the first ones.</summary>
    private protected SmokeResult Verdict(string passed) => _problems.Count == 0
        ? SmokeResult.Pass(passed)
        : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(24)));

    internal static void Resize(SceneTree tree, Vector2I size)
    {
        if (DisplayServer.GetName() != "headless")
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            DisplayServer.WindowSetSize(size);
        }

        tree.Root.Size = size;
    }

    // ---- what the page shows --------------------------------------------------------------------------------

    private protected static bool Shown(Node page, string name) =>
        page.FindChildren(name, string.Empty, true, false).OfType<Control>().Any(c => c.IsVisibleInTree());

    private protected static string[] Words(Node page) => [.. Visible<Label>(page, nameof(Label)).Select(l => l.Text)];

    private protected static string Focus(SceneTree tree) => tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing";

    /// <summary>How many items carry the paper fill that marks where the player is. A text field has it while it has the focus.</summary>
    private protected static int Lit(Node page) =>
        Visible<LightButton>(page, nameof(Button)).Count(b => b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper) +
        Visible<LineEdit>(page, nameof(LineEdit)).Count(f => f.HasFocus());

    /// <summary>The texts that do not fit. A long map name may end in an ellipsis on a small tile or a match row, its tooltip has all of it.</summary>
    private protected static IEnumerable<string> Cut(Node page)
    {
        foreach (Label label in Visible<Label>(page, nameof(Label)))
        {
            if (label.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming && Width(label, label.Text) > label.Size.X + 1f &&
                label.FindParent("Map_*") is not LightMapTile && (label.FindParent("Match*") as LightMatchRow)?.TooltipText != label.Text)
                yield return $"'{label.Text}' is cut";
            if (label.MaxLinesVisible > 0 && label.GetLineCount() > label.MaxLinesVisible) yield return $"'{label.Text}' needs {label.GetLineCount()} lines";
        }

        foreach (string cut in CutButtons(page)) yield return cut;
    }

    private protected static IEnumerable<string> CutButtons(Node page) =>
        Visible<LightButton>(page, nameof(Button)).Where(b => b.Text.Length > 0 && Width(b, b.Text) > b.Size.X + 1f).Select(b => $"'{b.Text}' is cut");

    /// <summary>The width <paramref name="text"/> needs in the font of <paramref name="control"/>.</summary>
    private protected static float Width(Control control, string text) =>
        control.GetThemeFont("font").GetStringSize(text, HorizontalAlignment.Left, -1f, control.GetThemeFontSize("font_size")).X;

    private static IEnumerable<T> Visible<T>(Node page, string type) where T : Control =>
        page.FindChildren("*", type, true, false).OfType<T>().Where(c => c.IsVisibleInTree());

    // ---- keys and mouse -------------------------------------------------------------------------------------

    /// <summary>Uses the shown button of that name.</summary>
    private protected static void Press(Node page, string name) =>
        page.FindChildren(name, nameof(Button), true, false).OfType<Button>().First(b => b.IsVisibleInTree()).EmitSignal(BaseButton.SignalName.Pressed);

    private protected static void Press(SceneTree tree, Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down };
            tree.Root.PushInput(e);
        }
    }

    private protected static void Click(SceneTree tree, Control on, bool twice = false) => Click(tree, Middle(on), twice);

    private protected static void Click(SceneTree tree, Vector2 at, bool twice = false)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, DoubleClick = twice && down, Position = at, GlobalPosition = at };
            tree.Root.PushInput(e);
        }
    }

    /// <summary>Moves the pointer onto <paramref name="over"/>.</summary>
    private protected static void Move(SceneTree tree, Control over)
    {
        Vector2 at = Middle(over);
        using var moved = new InputEventMouseMotion { Relative = Vector2.One, Position = at, GlobalPosition = at };
        tree.Root.PushInput(moved);
    }

    private protected static Vector2 Middle(Control of) => of.GetGlobalTransformWithCanvas() * (of.Size / 2f);
}
