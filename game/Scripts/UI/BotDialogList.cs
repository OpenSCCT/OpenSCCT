using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>The list rows of the Customize bots and Bot profiles pages.</summary>
internal static class BotDialogList
{
    /// <summary>A two-line row that stays pressed while it is the selected one.</summary>
    public static Button Row(Container list, string name, Action pressed)
    {
        var row = new Button
        {
            Name = name, ToggleMode = true, Alignment = HorizontalAlignment.Left, ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, CustomMinimumSize = new Vector2(0, 52),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        row.Pressed += pressed;
        list.AddChild(row);
        return row;
    }

    /// <summary>Under the list on a narrow window: go to the bot. Not to its name, which would start typing.</summary>
    public static void GoTo(BoxContainer columns, BotEditorView view)
    {
        view.FocusFirst();
        var editor = columns.GetNode<Control>("Editor");
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(columns)) columns.GetParent<ScrollContainer>().ScrollVertical = (int)editor.Position.Y;
        }).CallDeferred();
    }
}
