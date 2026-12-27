using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>Shared lobby layout primitives for online and offline screens.</summary>
public static class LobbyPanels
{
    public static Label Text(string text = "") => new()
    {
        Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
    };

    public static VBoxContainer Card(Container parent, string name, string title)
    {
        var panel = new PanelContainer { Name = name, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", UiStyle.MenuPanelBox());
        parent.AddChild(panel);
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 8);
        panel.AddChild(body);
        body.AddChild(new Label { Name = "Heading", Text = title, Modulate = UiStyle.MenuFocus });
        return body;
    }

    public static Button Button(string text, Action action, string name)
    {
        var button = new Button { Name = name, Text = text, CustomMinimumSize = new Vector2(0, 36) };
        button.Pressed += action;
        return button;
    }
}
