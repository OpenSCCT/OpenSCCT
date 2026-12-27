using System;
using System.Collections.Generic;
using Godot;
using OpenScctGame.Hud;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Lobby Room's Briefing in the "In the light" look (docs/MENUS.md). Both pages of <see cref="BriefingPages"/> are on
/// one: what to do and the words about the map, beside its plan with the names of the numbered places.
/// </summary>
public partial class LightBriefing : MenuPage
{
    private readonly BriefingPages _pages;
    private readonly HudSide? _side;
    private readonly string _about;
    private readonly Texture2D? _backdrop, _plan;
    private readonly IReadOnlyList<BriefingMark> _marks;
    private readonly List<Label> _captions = [], _words = [];
    private LightSheet _sheet = null!;
    private LightPlan _planView = null!;
    private LightLegend _legend = null!;
    private LightScroll _scroll = null!;
    private VBoxContainer _text = null!;
    private Label _sideName = null!, _objective = null!;
    private PlayRowSize? _size;
    private bool _padInUse;

    public LightBriefing() : this(new BriefingPages(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty), null, string.Empty, null, null, []) { }

    /// <param name="side">The player's side, or null for somebody watching, who reads the mercenaries' words.</param>
    /// <param name="about">The map and the mode.</param>
    /// <param name="backdrop">A picture of the map, behind the words.</param>
    public LightBriefing(BriefingPages pages, HudSide? side, string about, Texture2D? backdrop, Texture2D? plan, IReadOnlyList<BriefingMark> marks)
    {
        Name = "Briefing";
        (_pages, _side, _about, _backdrop, _plan, _marks) = (pages, side, about, backdrop, plan, marks);
    }

    /// <summary>The words need more height than the window has, so the arrow keys scroll them.</summary>
    public bool Scrolls => _text.Size.Y > _scroll.Size.Y + 1f;

    public override void _Ready()
    {
        BuildCanvas(responsive: true);
        PageCanvas.AddChild(new LightBackdrop(_backdrop));
        // The words run past the backdrop's own shade.
        var shade = new ColorRect { Name = "Shade", Color = UiLight.Base with { A = 0.72f }, MouseFilter = MouseFilterEnum.Stop };
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(shade);
        _sheet = new LightSheet(PageCanvas, "Briefing", QueueFree, ("↑ ↓", "D-pad", "Scroll"), ("Enter", "A", "Close"), ("Esc", "B", "Back"));
        _sideName = UiLight.Label("SideName", _side switch { HudSide.Spy => "Spy", HudSide.Merc => "Mercenary", _ => string.Empty }, 24,
            _side == HudSide.Spy ? UiLight.Spy : UiLight.Merc, UiLight.Bold);
        _sideName.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _sideName.Visible = _sideName.Text.Length > 0;
        _sheet.Head.AddChild(_sideName);
        _sheet.About.Text = _about;
        _sheet.Head.AddChild(_sheet.About);

        _text = new VBoxContainer { Name = "Words", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _scroll = new LightScroll("WordsScroll", _text);
        _sheet.Left.AddChild(_scroll);
        _objective = Wrapped("Objective", _pages.Objective.Length > 0 ? _pages.Objective : "This map has no briefing for this mode.", UiLight.Text, UiLight.Semi);
        if (_pages.ObjectiveName.Length > 0) Words("ObjectiveName", _pages.ObjectiveName);
        Section("Mission", "MapBrief", _pages.MapBrief);
        Section("The site", "ModeBrief", _pages.ModeBrief);

        _planView = new LightPlan("Plan", "This map has no plan.", new PlanNumbers(_marks)) { Picture = _plan };
        _sheet.Side.AddChild(_planView);
        _legend = new LightLegend(_pages.Legend);
        _sheet.Side.AddChild(_legend);
        FitPage();
        _sheet.Close.GrabFocus();

        void Section(string caption, string name, string words)
        {
            if (words.Length == 0) return;
            Label head = UiLight.Label(name + "Caption", caption, 18, UiLight.Text, UiLight.Bold);
            head.VerticalAlignment = VerticalAlignment.Bottom;
            _captions.Add(head);
            _text.AddChild(head);
            Words(name, words);
        }

        void Words(string name, string words) => _words.Add(Wrapped(name, words, UiLight.Note, null));

        Label Wrapped(string name, string words, Color colour, Font? font)
        {
            Label label = UiLight.Label(name, words, 19, colour, font);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _text.AddChild(label);
            return label;
        }
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        FitPage();
        _sheet.ShowKeys(_padInUse && SettingsStore.Current.Pad.Enabled, key => key != "↑ ↓" || Scrolls);
        if (IsVisibleInTree() && GetViewport().GuiGetFocusOwner() is null) _sheet.Close.GrabFocus();
    }

    private void FitPage()
    {
        PlayRowSize size = LightSheet.SizeOf(LayoutSize);
        if (_size == size) return;
        _size = size;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        _sheet.Fit(size);
        _sideName.AddThemeFontSizeOverride("font_size", compact ? 17 : medium ? 22 : 26);
        _text.AddThemeConstantOverride("separation", compact ? 3 : 6);
        _objective.AddThemeFontSizeOverride("font_size", compact ? 18 : medium ? 24 : 29);
        _objective.AddThemeConstantOverride("line_spacing", compact ? -4 : -6);
        foreach (Label caption in _captions)
        {
            caption.AddThemeFontSizeOverride("font_size", compact ? 15 : medium ? 18 : 21);
            caption.CustomMinimumSize = new Vector2(0f, compact ? 28f : medium ? 40f : 52f);
        }

        foreach (Label words in _words)
        {
            words.AddThemeFontSizeOverride("font_size", compact ? 15 : medium ? 17 : 20);
            words.AddThemeConstantOverride("line_spacing", compact ? -2 : 1);
        }

        float plan = LightSheet.SideWidth(size);
        _planView.CustomMinimumSize = new Vector2(plan, plan);
        _legend.Fit(compact ? 14 : medium ? 15 : 18, compact ? 0 : 2);
    }

    public override void _Input(InputEvent @event)
    {
        _padInUse = LightTopBar.FromPad(@event, _padInUse);
        if (!IsVisibleInTree() || IsQueuedForDeletion()) return;
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) QueueFree();
        else if (@event.IsActionPressed("ui_down", allowEcho: true)) Scroll(1);
        else if (@event.IsActionPressed("ui_up", allowEcho: true)) Scroll(-1);
        else if (@event is not InputEventKey { Pressed: true, Keycode: Key.Tab }) return;
        GetViewport().SetInputAsHandled();

        void Scroll(int way) => _scroll.ScrollVertical += way * 60;
    }

    /// <summary>The numbers of the places, over a plan that does not have them drawn in.</summary>
    private sealed partial class PlanNumbers : Control
    {
        private readonly IReadOnlyList<BriefingMark> _marks;

        public PlanNumbers(IReadOnlyList<BriefingMark> marks)
        {
            Name = "Marks";
            _marks = marks;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            foreach (BriefingMark mark in _marks) LightPlan.DrawNumber(this, new Vector2(mark.U, mark.V) * Size, mark.Number, Math.Max(13, (int)(Size.X / 22f)));
        }
    }
}
