using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>The question in the "In the light" look (docs/MENUS.md): the same two answers on a plain panel.</summary>
public partial class ConfirmBox
{
    private void BuildLight()
    {
        var dim = new ColorRect { Name = "Dim", Color = UiLight.Ink with { A = 0.78f }, MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var centre = new CenterContainer { Name = "Centre", OversamplingWithScale = OversamplingWithScaleEnum.Enabled };
        AddChild(centre);
        var panel = new PanelContainer { Name = "Box" };
        panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate, 32f, 28f));
        centre.AddChild(panel);
        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", 26);
        panel.AddChild(column);
        _text = UiLight.Label("Text", Question, 23, UiLight.Text, UiLight.Semi);
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.CustomMinimumSize = new Vector2(480f, 0f);
        column.AddChild(_text);
        var buttons = new HBoxContainer { Name = "Buttons" };
        buttons.AddThemeConstantOverride("separation", 10);
        column.AddChild(buttons);
        NoButton = Answering("No", NoCaption, yes: false);
        YesButton = Answering("Yes", YesCaption, yes: true);
        // The arrow keys and a controller stay on the two answers, whatever lies behind the box.
        foreach (Button button in new[] { NoButton, YesButton })
        {
            button.FocusNeighborTop = button.FocusNeighborBottom = button.GetPathTo(button);
            button.FocusNeighborLeft = button.GetPathTo(NoButton);
            button.FocusNeighborRight = button.GetPathTo(YesButton);
            button.FocusNext = button.FocusPrevious = button.GetPathTo(button == NoButton ? YesButton : NoButton);
        }

        Resized += Fit;
        Fit();
        NoButton.GrabFocus();

        LightButton Answering(string name, string caption, bool yes)
        {
            var button = new LightButton(name, () => Answer(yes), UiLight.Line) { Text = caption, Padding = 16f, CustomMinimumSize = new Vector2(0f, 54f), SizeFlagsHorizontal = SizeFlags.ExpandFill };
            button.AddThemeFontSizeOverride("font_size", 20);
            button.Relight();
            buttons.AddChild(button);
            return button;
        }

        // As large as the pages under it on a big screen.
        void Fit()
        {
            float scale = Render.WindowPicture.PageScale(this, new Vector2(1280f, 720f));
            centre.Scale = new Vector2(scale, scale);
            centre.Size = Size / scale;
        }
    }
}
