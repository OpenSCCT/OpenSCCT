using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using OpenScct.Launcher.UI;
using OpenScct.Launcher.UI.Play;
using Label = OpenScct.Launcher.UI.Label;

namespace OpenScct.LauncherShots;

/// <summary>Finds cut texts, controls that reach out of their place and controls on top of each other.</summary>
internal static class Layout
{
    public static IEnumerable<string> Problems(LauncherWindow window, bool mayTrim)
    {
        Visual top = window.GetVisualDescendants().OfType<QuestionView>().First(v => true) is { IsVisible: true } question ? question : window;
        List<Control> shown = top.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Bounds.Height > 0).ToList();

        foreach (Label label in shown.OfType<Label>())
        {
            if (string.IsNullOrEmpty(label.Text)) continue;
            if (label.Cut && !mayTrim) yield return $"text is trimmed: {Say(label)}";
            if (label.Cut && ToolTip.GetTip(label) is null) yield return $"trimmed text has no tooltip: {Say(label)}";
            if (label.TextLayout.Height > label.Bounds.Height + 1.5) yield return $"text is higher than its place: {Say(label)}";
            if (label.TextLayout.Width > label.Bounds.Width + 1.5) yield return $"text is wider than its place: {Say(label)}";
            (Rect whole, Rect seen, bool scrolls) = Seen(label, window);
            if (scrolls && seen.Height <= 1) continue;
            if (whole.Width - seen.Width > 1.5) yield return $"text is cut at the side: {Say(label)} {whole}";
            if (!scrolls && whole.Height - seen.Height > 1.5) yield return $"text is cut above or below: {Say(label)} {whole}";
        }

        List<(Control Control, Rect Rect)> solid = shown.Where(c => c is PushButton and not PickButton or Switch or ComboBox or TextBox or WorkBar || c is Label && !Inside(c, top))
            .Where(c => c is not TextBox || !c.GetVisualAncestors().OfType<ComboBox>().Any())
            // An open list or menu lies over the page on purpose.
            .Where(c => !c.GetVisualAncestors().OfType<OverlayPopupHost>().Any())
            .Select(c => (c, Seen(c, window).Seen)).Where(p => p.Seen.Width > 1 && p.Seen.Height > 1).ToList();
        for (int i = 0; i < solid.Count; i++)
        {
            for (int j = i + 1; j < solid.Count; j++)
            {
                Rect both = solid[i].Rect.Intersect(solid[j].Rect);
                if (both.Width > 1.5 && both.Height > 1.5 && !solid[i].Control.IsVisualAncestorOf(solid[j].Control) && !solid[j].Control.IsVisualAncestorOf(solid[i].Control))
                    yield return $"overlap: {Say(solid[i].Control)} and {Say(solid[j].Control)}";
            }
        }

        foreach (Control control in shown.Where(c => c is PushButton or Switch or ComboBox or TextBox or WorkBar))
        {
            if (string.IsNullOrEmpty(AutomationProperties.GetName(control)) && control is not TextBox { TemplatedParent: not null }) yield return $"no name for screen readers: {control.GetType().Name}";
            (Rect whole, Rect seen, bool scrolls) = Seen(control, window);
            if (scrolls && seen.Height <= 1) continue;
            if (whole.Width - seen.Width > 1.5) yield return $"control is cut at the side: {Say(control)}";
            if (!scrolls && whole.Height - seen.Height > 1.5) yield return $"control is cut above or below: {Say(control)}";
        }
    }

    private static bool Inside(Control control, Visual top) =>
        control.GetVisualAncestors().TakeWhile(a => !ReferenceEquals(a, top)).Any(a => a is PushButton or ComboBox or TextBox);

    /// <summary>Where a control is, and what its parents let through.</summary>
    private static (Rect Whole, Rect Seen, bool Scrolls) Seen(Control control, Window window)
    {
        Rect whole = new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(window)!.Value);
        Rect seen = whole.Intersect(new Rect(window.ClientSize));
        bool scrolls = false;
        foreach (Visual parent in control.GetVisualAncestors())
        {
            if (ReferenceEquals(parent, window)) break;
            if (parent is ScrollContentPresenter) scrolls = true;
            if (parent.ClipToBounds) seen = seen.Intersect(new Rect(parent.Bounds.Size).TransformToAABB(parent.TransformToVisual(window)!.Value));
        }

        return (whole, seen, scrolls);
    }

    private static string Say(Control control) => control is Label label ? $"“{label.Text}”" : $"{control.GetType().Name} {AutomationProperties.GetName(control)}";
}
