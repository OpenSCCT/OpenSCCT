using System.Collections.Generic;
using System.Linq;
using Godot;

namespace OpenScctGame.Smoke;

/// <summary>Whether the arrow keys, which are also how a controller moves, reach all of an open page and stay in it.</summary>
public static class MenuReach
{
    public static List<string> Problems(Control page)
    {
        var seen = new HashSet<Control>();
        var open = new Queue<Control>();
        if (page.GetViewport().GuiGetFocusOwner() is { } start) open.Enqueue(start);
        while (open.TryDequeue(out Control? at))
        {
            if (!seen.Add(at)) continue;
            foreach (Side side in new[] { Side.Bottom, Side.Right, Side.Top, Side.Left })
                if (at.FindValidFocusNeighbor(side) is { } next) open.Enqueue(next);
        }

        return
        [
            .. page.FindChildren("*", nameof(Control), true, false).OfType<Control>()
                .Where(c => c is BaseButton or LineEdit && c.FocusMode == Control.FocusModeEnum.All && c.IsVisibleInTree() &&
                    c is not BaseButton { Disabled: true } && !seen.Contains(c))
                .Select(c => "the arrow keys do not reach " + c.Name),
            .. seen.Where(c => !page.IsAncestorOf(c)).Select(c => "the arrow keys leave the page for " + c.Name),
        ];
    }
}
