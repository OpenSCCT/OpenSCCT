using System;
using System.IO;
using Godot;
using OpenScctGame.Controls;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=screenshot-key</c> (needs a window): Print Screen saves one picture of the window, both as Windows
/// reports it (a release alone) and as a full press; another key saves none, and the saved line is not in the next picture.
/// </summary>
public sealed class ScreenshotKeySmoke : SmokeTest
{
    public const string TestName = "screenshot-key";
    private string _folder = "";
    private ScreenshotTaker? _taker;
    private ColorRect? _back;
    private int _phase, _frames;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        if (DisplayServer.GetName() == "headless") return SmokeResult.Fail("screenshot-key needs a window");
        if (_taker is null)
        {
            _taker = context.App.GetNode<ScreenshotTaker>("ScreenshotTaker");
            _folder = Path.Combine(RenderSmokeArgs.RepoRoot, "local", "screenshot-key-smoke", Guid.NewGuid().ToString("N"));
            _taker.Folder = _folder;
            _back = new ColorRect { Color = new Color(0f, 0f, 1f) };
            var layer = new CanvasLayer { Layer = 127 };
            layer.AddChild(_back);
            context.App.AddChild(layer);
            _back.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        if (++_frames < 45) return SmokeResult.Running;
        _frames = 0;
        switch (_phase++)
        {
            case 0:
                Send(Key.F11, true);
                Send(Key.F11, false);
                return SmokeResult.Running;
            case 1:
                if (Count() != 0) return SmokeResult.Fail("another key took a screenshot");
                Send(Key.Print, false);
                return SmokeResult.Running;
            case 2:
                if (Count() != 1) return SmokeResult.Fail($"a Print Screen release saved {Count()} pictures");
                if (!_taker.GetNode<Label>("Notice").Visible) return SmokeResult.Fail("nothing says that the picture was saved");
                Send(Key.Print, true);
                Send(Key.Print, false);
                return SmokeResult.Running;
            default:
                if (Count() != 2) return SmokeResult.Fail($"a full press left {Count()} pictures instead of 2");
                using (Image image = Image.LoadFromFile(_taker.LastFile))
                {
                    Vector2I size = context.Tree.Root.Size;
                    if (image.GetSize() != size) return SmokeResult.Fail($"picture {image.GetSize()}, window {size}");
                    for (int y = 0; y < Math.Min(80, size.Y); y++)
                        for (int x = 0; x < size.X; x++)
                        {
                            Color c = image.GetPixel(x, y);
                            if (c.R > .02f || c.G > .02f || c.B < .98f)
                                return SmokeResult.Fail($"the picture shows {c} at {x},{y}: the saved line is in it");
                        }
                }
                return SmokeResult.Pass("release and press each saved one clean picture");
        }
    }

    private int Count() => Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*.png").Length : 0;

    private static void Send(Key key, bool pressed) =>
        BindingInput.Inject(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
}
