using Godot;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

public partial class BrightnessTest
{
    /// <summary>The same pattern at the same levels, with the "In the light" words and button around it (docs/MENUS.md).</summary>
    private void BuildLight()
    {
        AddChild(new BrightnessPattern { Name = "Pattern", AnchorLeft = 0.1f, AnchorRight = 0.9f, AnchorTop = 0.35f, AnchorBottom = 0.8f, MouseFilter = MouseFilterEnum.Ignore });
        var words = new Control { Name = "Words", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(words);
        Label title = UiLight.Label("Title", "Brightness", 34, UiLight.Note, UiLight.Wide);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.AnchorRight = 1f;
        title.OffsetTop = 28f;
        words.AddChild(title);
        Label text = UiLight.Label("Text", OpenScctGame.Tutorials.TutorialText.Lines(OpenScctGame.Tutorials.TutorialText.Caption(Section, "TextVideo.Caption",
            "Adjust your screen brightness so that you can see|the left square checked.|The other two squares should stay black.")), 19, UiLight.Dim);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.AnchorLeft = 0.1f;
        text.AnchorRight = 0.9f;
        text.AnchorTop = 0.17f;
        words.AddChild(text);
        var back = new LightButton("Back", Close, UiLight.Line)
        {
            Text = "Back", AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f, OffsetLeft = -110f, OffsetRight = 110f, OffsetTop = -72f, OffsetBottom = -22f,
        };
        back.AddThemeFontSizeOverride("font_size", 19);
        words.AddChild(back);
        foreach (StringName side in new[] { Control.PropertyName.FocusNeighborTop, Control.PropertyName.FocusNeighborBottom, Control.PropertyName.FocusNeighborLeft, Control.PropertyName.FocusNeighborRight, Control.PropertyName.FocusNext, Control.PropertyName.FocusPrevious })
            back.Set(side, back.GetPathTo(back));
        LightQuestion.KeepSize(this, words);
        back.GrabFocus();
    }
}
