using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>What a loading or connecting page says. Empty words take no room.</summary>
public sealed record LightLoadingWords
{
    /// <summary>What happens now, in a line over the title.</summary>
    public string State { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    /// <summary>The mode, under the title.</summary>
    public string Mode { get; init; } = string.Empty;

    /// <summary>The player's side beside the mode: 0 spies, 1 mercenaries, null for neither.</summary>
    public int? Side { get; init; }

    /// <summary>What the mode asks of the player.</summary>
    public string Task { get; init; } = string.Empty;

    public string Tip { get; init; } = string.Empty;

    /// <summary>What was tried, with how it went.</summary>
    public IReadOnlyList<(string Step, string Outcome)> Steps { get; init; } = [];

    /// <summary>Something the player should know, such as a map that cannot be shown.</summary>
    public string Notice { get; init; } = string.Empty;
}

/// <summary>
/// The picture page of the "In the light" look (docs/MENUS.md): a map's loading picture over the whole window with a column
/// of words at the lower left. The loading page and the connecting page use it.
/// </summary>
public partial class LightLoading : Control
{
    private readonly VBoxContainer _column = new() { Name = "LoadingColumn", AnchorTop = 1f, AnchorBottom = 1f, GrowVertical = GrowDirection.Begin };
    private readonly HBoxContainer _facts = new() { Name = "Facts" };
    private readonly VBoxContainer _head = new() { Name = "Head" };
    private readonly VBoxContainer _steps = new() { Name = "Steps" };
    private readonly Label _state, _title, _mode, _side, _task, _tip, _notice;
    private readonly List<(Label Step, Label Outcome)> _stepLabels = [];
    private readonly Control _stage = new() { Name = "Stage", AnchorBottom = 1f, ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
    private LightBackdrop? _backdrop;
    private Vector2? _fitted;
    private bool _compact;

    public LightLoading()
    {
        Name = "LoadingView";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Ink, MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(ground);
        AddChild(_stage);
        var fade = new Control { Name = "Fade", MouseFilter = MouseFilterEnum.Ignore };
        fade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        fade.Draw += () => DrawFade(fade);
        _stage.AddChild(fade);
        AddChild(_column);
        _state = Line("State", UiLight.Note, UiLight.Semi);
        _title = Line("Heading", UiLight.Text, UiLight.Wide);
        _column.AddChild(_head);
        _state.Reparent(_head);
        _title.Reparent(_head);
        _facts.AddThemeConstantOverride("separation", 0);
        _mode = UiLight.Label("Mode", string.Empty, 20, UiLight.Text, UiLight.Semi);
        _side = UiLight.Label("Side", string.Empty, 20, UiLight.Text, UiLight.Semi);
        _facts.AddChild(_mode);
        _facts.AddChild(_side);
        _column.AddChild(_facts);
        _task = Line("Explanation", UiLight.Text);
        _tip = Line("Tip", UiLight.Note);
        _column.AddChild(_steps);
        _notice = Line("Notice", UiLight.Text);
        _notice.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Line with { A = 0.92f }, 16f, 10f));

        Label Line(string name, Color colour, Font? font = null)
        {
            Label label = UiLight.Label(name, string.Empty, 18, colour, font);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _column.AddChild(label);
            return label;
        }
    }

    /// <summary>Adds a button under the words. Before the page opens.</summary>
    public LightButton Button(string name, string text, Action pressed)
    {
        var button = new LightButton(name, pressed, UiLight.Slate) { Text = text, SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        _column.AddChild(button);
        return button;
    }

    public void SetPicture(Texture2D? picture)
    {
        _backdrop?.Free();
        _backdrop = new LightBackdrop(picture) { Compact = _compact, Depth = 0.62f };
        _stage.AddChild(_backdrop);
        _stage.MoveChild(_backdrop, 0);
    }

    /// <summary>The ground the words stand on, and the soft sides of a picture that does not reach the window's edges.</summary>
    private void DrawFade(Control on)
    {
        Color dark = UiLight.Ink with { A = 0.72f }, clear = UiLight.Ink with { A = 0f };
        Vector2 size = on.Size;
        float top = size.Y * 0.35f;
        on.DrawPolygon([new(0f, top), new(size.X, top), new(size.X, size.Y), new(0f, size.Y)], [clear, clear, dark, dark]);
        // Some pictures carry large lettering: the corner with the words is darker still.
        float side = size.X * 0.6f, corner = size.Y * 0.4f;
        on.DrawPolygon([new(0f, corner), new(side, corner), new(side, size.Y), new(0f, size.Y)], [clear, clear, clear, dark]);
        if (_stage.OffsetLeft <= 0f) return;
        const float soft = 260f;
        on.DrawPolygon([new(0f, 0f), new(soft, 0f), new(soft, size.Y), new(0f, size.Y)], [UiLight.Ink, clear, clear, UiLight.Ink]);
        on.DrawPolygon([new(size.X - soft, 0f), size with { Y = 0f }, size, new(size.X - soft, size.Y)], [clear, UiLight.Ink, UiLight.Ink, clear]);
    }

    public void Set(LightLoadingWords words)
    {
        ArgumentNullException.ThrowIfNull(words);
        Say(_state, words.State);
        Say(_title, words.Title);
        Say(_mode, words.Mode);
        Say(_side, words.Side switch { 0 => ", as a spy", 1 => ", as a mercenary", _ => string.Empty });
        _side.AddThemeColorOverride("font_color", words.Side == 1 ? UiLight.Merc : UiLight.Spy);
        _facts.Visible = words.Mode.Length > 0;
        Say(_task, words.Task);
        Say(_tip, words.Tip.Length > 0 ? "Tip: " + words.Tip : string.Empty);
        Say(_notice, words.Notice);
        while (_stepLabels.Count < words.Steps.Count)
        {
            Label step = UiLight.Label("Step", string.Empty, 18, UiLight.Text, UiLight.Semi), outcome = UiLight.Label("Outcome", string.Empty, 18, UiLight.Note);
            step.AutowrapMode = outcome.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _steps.AddChild(step);
            _steps.AddChild(outcome);
            _stepLabels.Add((step, outcome));
            _fitted = null;
        }

        for (int i = 0; i < _stepLabels.Count; i++)
        {
            Say(_stepLabels[i].Step, i < words.Steps.Count ? words.Steps[i].Step : string.Empty);
            Say(_stepLabels[i].Outcome, i < words.Steps.Count ? words.Steps[i].Outcome : string.Empty);
        }

        _steps.Visible = words.Steps.Count > 0;

        static void Say(Label label, string text)
        {
            if (label.Text != text) label.Text = text;
            label.Visible = text.Length > 0;
        }
    }

    public void Fit(Vector2 layout)
    {
        PlayRowSize size = LightSheet.SizeOf(layout);
        if (_fitted == layout) return;
        _fitted = layout;
        bool compact = _compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        // On a very wide window words and picture stay together in the middle and the picture keeps its top and bottom.
        float side = UiLight.Edge(compact, layout), room = side > UiLight.Edge(compact, Vector2.Zero) ? side : 0f;
        _stage.OffsetLeft = room;
        _stage.OffsetRight = layout.X - room;
        if (_backdrop is not null) _backdrop.Compact = compact;
        float edge = side + (compact ? 8f : 26f);
        _column.OffsetLeft = edge;
        _column.OffsetRight = edge + (compact ? 440f : medium ? 520f : 600f);
        _column.OffsetTop = _column.OffsetBottom = compact ? -28f : -64f;
        _column.AddThemeConstantOverride("separation", compact ? 8 : 14);
        _head.AddThemeConstantOverride("separation", compact ? -4 : -10);
        _steps.AddThemeConstantOverride("separation", 0);
        foreach ((_, Label outcome) in _stepLabels) outcome.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginBottom = compact ? 4f : 10f });
        int words = compact ? 16 : medium ? 18 : 20;
        foreach (Label label in new[] { _state, _mode, _side, _task, _tip, _notice }.Concat(_stepLabels.SelectMany(s => new[] { s.Step, s.Outcome }))) label.AddThemeFontSizeOverride("font_size", words);
        int title = compact ? 44 : medium ? 60 : 76;
        _title.AddThemeFontSizeOverride("font_size", title);
        _title.AddThemeConstantOverride("line_spacing", Mathf.RoundToInt((title * 1.05f) - _title.GetThemeFont("font").GetHeight(title)));
        foreach (LightButton button in _column.GetChildren().OfType<LightButton>())
        {
            button.CustomMinimumSize = new Vector2(0f, compact ? 44f : 54f);
            button.Padding = compact ? 18f : 26f;
            button.AddThemeFontSizeOverride("font_size", compact ? 17 : 20);
            button.Relight();
        }
    }

    public static string MapName(MapCatalog? maps, string map) => MenuSessions.Spoken(MapTitles.Of(maps ?? MapImages.Default, map));
}

/// <summary>The loading page of an offline match in the "In the light" look.</summary>
public partial class LoadingScreen
{
    private LightLoading? _view;

    protected override Vector2 ResponsiveReference => _view is null ? base.ResponsiveReference : new(1600f, 900f);

    private void BuildLight()
    {
        _view = new LightLoading();
        BuildCanvas(responsive: true);
        PageCanvas.AddChild(_view);
        MapCatalog catalog = Maps ?? MapImages.Default;
        _view.SetPicture(MapImages.Loading(catalog, Map, Merc));
        _view.Set(new LightLoadingWords
        {
            // The map loads in one go that no frame is drawn in, so there is no share of it to show.
            State = "Loading the map",
            Title = LightLoading.MapName(catalog, Map),
            Mode = LobbySetup.ModeName(Mode),
            Side = Merc ? 1 : 0,
            Tip = LoadingTip.Pick(Merc),
        });
        _view.Fit(LayoutSize);
        Resized += () => _view.Fit(LayoutSize);
    }
}
