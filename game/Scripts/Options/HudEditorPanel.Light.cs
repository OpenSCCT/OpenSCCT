using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

/// <summary>The HUD editor in the "In the light" look (docs/MENUS.md): the same editor and picture with light controls around it.</summary>
public partial class HudEditorPanel
{
    private static bool Light => UiStyle.IsLight && !OperatingSystem.IsBrowser();

    private void DressLight()
    {
        if (!Light) return;
        UiLight.StyleField(_search);
        _search.AccessibilityName = "Find a HUD element";
        _preview.AccessibilityName = "HUD picture";
        _elements.AccessibilityName = "HUD element";
        UiLight.StyleScroll(_sidebar);
        // Room for the longest names.
        _sidebar.CustomMinimumSize = new Vector2(220f, 0f);
        _sidebarDivider.AddThemeStyleboxOverride("separator", new StyleBoxEmpty());
        foreach (Button button in GetChildren().Take(2).SelectMany(bar => bar.GetChildren()).OfType<Button>())
        {
            // The box to tick is drawn by the button itself.
            LightSkin.Item(button, UiLight.Slate);
            button.CustomMinimumSize = new Vector2(button.CustomMinimumSize.X, 36f);
            if (button is not OptionButton list) continue;
            LightSkin.Steps(list);
            if (list != _elements) list.AccessibilityName = list.Name == "HudEditorRole" ? "Role" : "Screen shape";
        }

        LightSkin.Words(_elementTitle, UiLight.Text, UiLight.Bold);
        LightSkin.Words(_note, UiLight.Note);
        _note.Text = "Drag an element or move it with the arrow keys. Ctrl-click selects several. Right-click resets. Apply keeps the changes.";
        foreach (PanelContainer row in FindChildren("*", nameof(PanelContainer), true, false).OfType<PanelContainer>().Where(p => p.HasMeta("hud_editor_property")).ToArray())
        {
            Label label = row.GetChild(0).GetChild<Label>(0);
            var setting = new LightSetting(row, label);
            setting.Fit(compact: true);
            if (setting.Main == _visible) _visible.Draw += setting.Sync;
        }

        // The picture is an item too: the arrow keys move what is selected on it.
        var edge = new Control { Name = "LightEdge", MouseFilter = MouseFilterEnum.Ignore };
        edge.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        edge.Draw += () =>
        {
            if (_preview.HasFocus()) edge.DrawRect(new Rect2(Vector2.Zero, edge.Size).Grow(-2f), UiLight.Paper, false, 4f);
        };
        _preview.FocusEntered += edge.QueueRedraw;
        _preview.FocusExited += edge.QueueRedraw;
        _preview.AddChild(edge);
        DressLightRows();
    }

    private void DressLightRows()
    {
        if (!Light) return;
        _elementRows.AddThemeConstantOverride("separation", 2);
        foreach (Button row in _elementButtons.Values)
        {
            row.TooltipText = "";
            row.ClipText = false;
            row.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            row.AddThemeConstantOverride("line_spacing", -4);
            LightSkin.Item(row, UiLight.Slate);
        }
    }

    /// <summary>Where Tab goes on this page.</summary>
    internal IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        yield return (_search, [GetChild<Control>(0)]);
        yield return (GetChild(1).GetChildren().OfType<Control>().First(c => c.FocusMode == FocusModeEnum.All), [GetChild<Control>(1)]);
        if (_sidebar.Visible && (_elementButtons.GetValueOrDefault(_selected) ?? _elementButtons.Values.FirstOrDefault()) is { } element) yield return (element, [_sidebar]);
        yield return (_preview, [_preview]);
        if (_x.Editable) yield return (_x.GetLineEdit(), [(Control)FindChild("HudEditorInspector", true, false)]);
    }
}
