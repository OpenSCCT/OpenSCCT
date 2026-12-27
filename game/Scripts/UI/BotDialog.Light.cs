using System;

namespace OpenScctGame.UI;

/// <summary>The bot windows in the "In the light" look (docs/MENUS.md): the same pages in a <see cref="LightWindow"/>.</summary>
public abstract partial class BotDialog
{
    /// <summary>The frame in the "In the light" look, else null.</summary>
    protected LightWindow? Window { get; private set; }

    /// <summary>The panel's size in this look. No height makes it as tall as its content.</summary>
    protected virtual Godot.Vector2 LightSize => new(1420f, 830f);

    private void OpenLight()
    {
        Window = new LightWindow(_title, LightSize);
        AddChild(Window);
        BuildLight(Window);
    }

    /// <summary>Fills the window and gives something the focus.</summary>
    protected abstract void BuildLight(LightWindow window);

    /// <summary>Goes back a step inside the page. False when Escape closes it.</summary>
    protected virtual bool StepBack() => false;
}
