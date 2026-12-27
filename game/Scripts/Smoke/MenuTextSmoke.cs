using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>menu-text</c>: text stays readable when the window changes size. Letters are drawn from a cache for each scale, and a
/// page that keeps an old one shows solid boxes. Every round compares the page with the same page drawn afresh.
/// </summary>
internal sealed class MenuTextSmoke : SmokeTest
{
    public const string TestName = "menu-text";

    private const int Rounds = 42, Settle = 8;

    private static readonly Vector2I[] Sizes =
        [new(3840, 2160), new(5120, 1440), new(1920, 1080), new(2560, 1440), new(1366, 768), new(3440, 1440), new(3840, 1600)];

    private static readonly int[] TextSizes = [100, 100, 150, 125];

    private readonly List<string> _bad = [];
    private UiLook _before;
    private Image? _seen;
    private int _round = -1, _frames;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        SceneTree tree = context.Tree;
        if (DisplayServer.GetName() == "headless") return SmokeResult.Pass("needs a window");
        if (_round < 0)
        {
            _before = UiStyle.Look;
            UiStyle.Look = UiLook.Light;
            _round = 0;
        }

        _frames++;
        if (_frames == 1)
        {
            DisplayServer.WindowSetSize(Sizes[_round % Sizes.Length]);
            tree.Root.Size = Sizes[_round % Sizes.Length];
            // The text size of the Accessibility page scales the whole window. It changes with the window and on its own.
            AccessibilityView.Apply(new AccessibilitySettings { TextSize = TextSizes[_round % TextSizes.Length] });
            // Every third round only resizes the page that is open.
            if (_round % 3 != 2) FrontEnd.ShowMainMenu(tree);
        }

        if (_frames == Settle)
        {
            _seen = tree.Root.GetTexture().GetImage();
            Redraw(tree.CurrentScene);
        }

        if (_frames < Settle + 3) return SmokeResult.Running;
        Image fresh = tree.Root.GetTexture().GetImage();
        foreach (Label label in tree.CurrentScene.FindChildren("*", "Label", true, false).Cast<Label>().Where(l => l.IsVisibleInTree() && l.Text.Length > 0))
        {
            Transform2D place = tree.Root.GetFinalTransform() * label.GetGlobalTransformWithCanvas();
            var area = new Rect2I((Vector2I)place.Origin, (Vector2I)(label.Size * place.Scale));
            float off = Difference(_seen!, fresh, area);
            if (off > 0.04f) _bad.Add($"round {_round}, {tree.Root.Size.X}x{tree.Root.Size.Y}, text {TextSizes[_round % TextSizes.Length]}%: '{label.Text}' ({off:P0})");
        }

        _frames = 0;
        if (++_round < Rounds) return SmokeResult.Running;
        UiStyle.Look = _before;
        AccessibilityView.Apply(new AccessibilitySettings());
        return _bad.Count == 0 ? SmokeResult.Pass($"{Rounds} window and text size changes, every text drawn right")
            : SmokeResult.Fail($"{_bad.Count} texts were drawn wrong: {string.Join("; ", _bad.Take(12))}");
    }

    private static void Redraw(Node node)
    {
        if (node is CanvasItem item) item.QueueRedraw();
        foreach (Node child in node.GetChildren(true)) Redraw(child);
    }

    /// <summary>The share of sampled pixels that changed clearly.</summary>
    private static float Difference(Image a, Image b, Rect2I area)
    {
        area = area.Intersection(new Rect2I(Vector2I.Zero, a.GetSize())).Intersection(new Rect2I(Vector2I.Zero, b.GetSize()));
        int all = 0, off = 0;
        for (int y = area.Position.Y; y < area.End.Y; y += 2)
        for (int x = area.Position.X; x < area.End.X; x += 2)
        {
            all++;
            if (Mathf.Abs(a.GetPixel(x, y).Luminance - b.GetPixel(x, y).Luminance) > 0.25f) off++;
        }

        return all == 0 ? 0f : (float)off / all;
    }
}
