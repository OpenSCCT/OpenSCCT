using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScct.Server;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// A finished round over the whole window in the "In the light" look: what it was, its scoreboard and what can be done now.
/// The results screen and every View scoreboard use it (docs/MENUS.md). It lies over the page that opened it.
/// </summary>
public partial class LightRoundPage : MenuPage
{
    private readonly Action _back;
    private readonly VBoxContainer _main = new() { Name = "RoundMain", AnchorRight = 1f, AnchorBottom = 1f };
    private readonly HBoxContainer _head = new() { Name = "RoundHead" };
    private readonly Label _title, _outcome, _facts;
    private readonly List<LightButton> _buttons = [];
    private readonly List<(Control Behind, FocusBehaviorRecursiveEnum Before)> _behind = [];
    private Control? _before;
    private PlayRowSize? _size;
    private bool _pad;

    public LightRoundPage() : this(new RoundScoreboard(), -1, string.Empty, string.Empty, static () => { }) { }

    /// <param name="timeline">What happened when, for a page that <paramref name="withTimeline"/> offers it.</param>
    public LightRoundPage(RoundScoreboard board, int own, string title, string facts, Action back, IReadOnlyList<MatchTimelineEvent>? timeline = null, bool withTimeline = false)
    {
        ArgumentNullException.ThrowIfNull(board);
        _back = back;
        _title = UiLight.Trimmed(UiLight.Label("RoundTitle", title, 38, UiLight.Text, UiLight.Wide));
        (string text, Color colour) = board.Winner switch
        {
            _ when board.Partial => ("Unfinished", UiLight.Text),
            0 => ("Spies won", UiLight.Spy),
            1 => ("Mercenaries won", UiLight.Merc),
            _ => ("Nobody won", UiLight.Text),
        };
        _outcome = UiLight.Label("Outcome", text, 19, colour, UiLight.Bold);
        _facts = UiLight.Trimmed(UiLight.Label("Facts", facts, 19, UiLight.Note));
        _facts.TooltipText = facts;
        Board = new LightScoreboard(board, own, timeline, withTimeline);
        Keys = new LightKeys(() => _back(), ("Tab", string.Empty, "Next group"), ("Page Up / Down", "Right stick", "Scroll the counts"));
    }

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    public LightScoreboard Board { get; }

    public LightKeys Keys { get; }

    public Label Title => _title;

    public Label Outcome => _outcome;

    /// <summary>What belongs between the heading and the board, such as what the round earned.</summary>
    public VBoxContainer Extras { get; } = new() { Name = "Extras", Visible = false };

    /// <summary>Lines under the board.</summary>
    public HBoxContainer Notes { get; } = new() { Name = "Notes", Visible = false };

    /// <summary>The mode, length and server of a round, with the map for one that just ended and the day for an older one.</summary>
    public static string FactsOf(RoundScoreboard board, MapCatalog? maps, bool map)
    {
        ArgumentNullException.ThrowIfNull(board);
        var facts = new List<string>();
        if (map && board.Map.Length > 0) facts.Add(MapName(board.Map, maps));
        facts.Add(CreateSessionModel.ModeName(CareerModel.ModeOf(board.Mode)) + (board.Practice ? ", practice" : string.Empty));
        if (!map && board.StartedUtc > DateTimeOffset.UnixEpoch) facts.Add(board.StartedUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture));
        if (board.ElapsedSeconds > 0) facts.Add(RoundScoreboardModel.Clock(board.ElapsedSeconds) + " long");
        if (!string.IsNullOrWhiteSpace(board.Server)) facts.Add(board.Server);
        if (board.Partial) facts.Add(board.AsOfSeconds is { } at ? "counts up to " + RoundScoreboardModel.Clock(at) : "no counts were released");
        return string.Join(", ", facts);
    }

    public static string MapName(string map, MapCatalog? maps) => map.Length == 0 ? "Scoreboard" : MenuSessions.Spoken(MapTitles.Of(maps ?? MapImages.Default, map));

    /// <summary>Opens a kept round's scoreboard over <paramref name="owner"/>.</summary>
    public static LightRoundPage Open(Node owner, RoundScoreboard board, int own, Action? watch, string replay, IReadOnlyList<MatchTimelineEvent>? timeline, MapCatalog? maps)
    {
        ArgumentNullException.ThrowIfNull(owner);
        LightRoundPage? page = null;
        page = new LightRoundPage(board, own, MapName(board.Map, maps), FactsOf(board, maps, map: false), () => page!.Close(), timeline, withTimeline: true) { Name = "RoundScoreboardDialog" };
        if (watch is not null)
        {
            page.Button("Watch", "Watch demo", () =>
            {
                page.Close();
                watch();
            }).TooltipText = replay;
        }

        owner.AddChild(page);
        return page;
    }

    /// <summary>Adds a button at the right of the heading. Before the page opens.</summary>
    public LightButton Button(string name, string text, Action pressed)
    {
        var button = new LightButton(name, pressed, UiLight.Slate) { Text = text, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _buttons.Add(button);
        _head.AddChild(button);
        return button;
    }

    public override void _Ready()
    {
        BuildCanvas(responsive: true);
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base, MouseFilter = MouseFilterEnum.Stop };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(ground);
        PageCanvas.AddChild(_main);
        var words = new VBoxContainer { Name = "Words", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        words.AddThemeConstantOverride("separation", 0);
        words.AddChild(_title);
        var line = new HBoxContainer { Name = "Line" };
        line.AddThemeConstantOverride("separation", 14);
        line.AddChild(_outcome);
        line.AddChild(_facts);
        words.AddChild(line);
        _head.AddChild(words);
        _head.MoveChild(words, 0);
        _main.AddChild(_head);
        _main.AddChild(Extras);
        _main.AddChild(Board);
        _main.AddChild(Notes);
        PageCanvas.AddChild(Keys);
        // The arrow keys must not reach the page behind.
        _before = GetViewport().GuiGetFocusOwner();
        foreach (Control behind in GetParent().GetChildren().OfType<Control>().Where(c => c != this))
        {
            _behind.Add((behind, behind.FocusBehaviorRecursive));
            behind.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        }

        FitPage();
        if (Visible) Enter();
    }

    public override void _ExitTree() => Release();

    /// <summary>Gives the focus to the own row: a key pressed too early does no harm there.</summary>
    public void Enter() => (Board.Current ?? Keys.BackButton).GrabFocus();

    public void Close()
    {
        Release();
        QueueFree();
        if (_before is { } before && IsInstanceValid(before) && before.IsVisibleInTree()) before.GrabFocus();
    }

    private void Release()
    {
        foreach ((Control behind, FocusBehaviorRecursiveEnum before) in _behind)
            if (IsInstanceValid(behind)) behind.FocusBehaviorRecursive = before;
        _behind.Clear();
    }

    private bool Asking => GetParent().GetChildren().Any(c => c is ConfirmBox && !c.IsQueuedForDeletion());

    public override void _Process(double delta)
    {
        base._Process(delta);
        FitPage();
        Keys.Unused = Board.DetailScroll.GetVScrollBar().Visible ? string.Empty : "Page Up / Down";
        Keys.ShowKeys(_pad && SettingsStore.Current.Pad.Enabled);
        if (IsVisibleInTree() && !IsQueuedForDeletion() && !Asking && GetViewport().GuiGetFocusOwner() is not { } focus) Enter();
    }

    public override void _Input(InputEvent @event)
    {
        _pad = LightTopBar.FromPad(@event, _pad);
        if (!IsVisibleInTree() || IsQueuedForDeletion() || Asking || @event is not InputEventKey { Pressed: true } key) return;
        if (key is { Keycode: Key.Escape, Echo: false })
        {
            GetViewport().SetInputAsHandled();
            _back();
        }
        else if (key.Keycode == Key.Tab && !key.IsCommandOrControlPressed() && !key.AltPressed && GetViewport().GuiGetFocusOwner() is { } focus && IsAncestorOf(focus))
        {
            IEnumerable<(Control, Control[])> head = _buttons.FirstOrDefault(b => b.IsVisibleInTree() && !b.Disabled) is { } first ? [(first, [_head])] : [];
            UiLight.NextGroup([.. Board.Groups(), .. head, (Keys.BackButton, [Keys])], focus, key.ShiftPressed).GrabFocus();
            GetViewport().SetInputAsHandled();
        }
    }

    private void FitPage()
    {
        PlayRowSize size = LightSheet.SizeOf(LayoutSize);
        if (_size == size) return;
        _size = size;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        float edge = UiLight.Edge(compact, LayoutSize), foot = Keys.Fit(size), gap = compact ? 12f : medium ? 20f : 30f;
        _main.OffsetLeft = edge;
        _main.OffsetRight = -edge;
        _main.OffsetTop = gap;
        _main.OffsetBottom = -foot - gap;
        _main.AddThemeConstantOverride("separation", compact ? 8 : medium ? 14 : 20);
        _head.AddThemeConstantOverride("separation", compact ? 6 : 10);
        _title.AddThemeFontSizeOverride("font_size", compact ? 23 : medium ? 32 : 40);
        foreach (Label label in new[] { _outcome, _facts }) label.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 19);
        foreach (LightButton button in _buttons)
        {
            LightCareerFrame.FitButton(button, compact);
            button.Padding = compact ? 12f : 20f;
            button.Relight();
        }

        Board.Fit(size);
        Fitted?.Invoke(size);
    }

    /// <summary>Runs when the page has taken a new size, for what others put on it.</summary>
    public Action<PlayRowSize>? Fitted { get; set; }
}
