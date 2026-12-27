using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScctGame.Hud;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The offline lobby in the "In the light" look (docs/MENUS.md): the Lobby Room with what an offline match has. Both sides,
/// the map with the player's job on it, and one line that says what is left to do beside the large button.
/// </summary>
public partial class LobbyScreen
{
    private bool _light, _pad;
    private PlayRowSize? _lightSize;
    private VBoxContainer? _lightMain, _jobText;
    private HBoxContainer? _sideLine, _job, _bottom;
    private Label? _heading, _subtitle, _statusLine, _jobTitle, _jobWords;
    private TextureRect? _mapImage;
    private MarginContainer? _jobMargin;
    private LightButton? _go, _unready;
    private LightKeys? _keys;
    private Control? _last;
    private string? _jobOf;
    private readonly List<LightSideColumn> _columns = [];

    /// <summary>A side's column: its name, who is on it, and the way in.</summary>
    private sealed record LightSideColumn(HudSide Side, VBoxContainer Column, Label Title, Label Count, Label Nobody, LightScroll Scroll, VBoxContainer Rows, LightButton Join);

    protected override Vector2 ResponsiveReference => _light ? new Vector2(1600f, 900f) : base.ResponsiveReference;

    private void BuildLightLobby()
    {
        _light = true;
        BuildCanvas(responsive: true);
        string map = Session?.Map ?? string.Empty;
        PageCanvas.AddChild(new LightBackdrop(MapImages.Loading(null, map, merc: false, seed: 0)));
        // The panels need an even ground from edge to edge.
        var shade = new ColorRect { Name = "Shade", Color = UiLight.Ink with { A = 0.6f }, MouseFilter = MouseFilterEnum.Ignore };
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(shade);
        _lightMain = new VBoxContainer { Name = "Main", AnchorRight = 1f, AnchorBottom = 1f };
        PageCanvas.AddChild(_lightMain);
        var titles = new VBoxContainer { Name = "Titles" };
        titles.AddThemeConstantOverride("separation", -2);
        _lightMain.AddChild(titles);
        _heading = UiLight.Trimmed(UiLight.Label("Heading", LightRoundPage.MapName(map, null), 50, UiLight.Text, UiLight.Wide));
        _heading.TooltipText = _heading.Text;
        _subtitle = UiLight.Trimmed(UiLight.Label("Subtitle", string.Empty, 19, UiLight.Note));
        titles.AddChild(_heading);
        titles.AddChild(_subtitle);

        _sideLine = new HBoxContainer { Name = "Sides", SizeFlagsVertical = SizeFlags.ExpandFill };
        _lightMain.AddChild(_sideLine);
        AddSide(HudSide.Spy, "Spies", "Spies", UiLight.Spy, "JoinSpies", "Join the spies");
        AddSide(HudSide.Merc, "Mercs", "Mercenaries", UiLight.Merc, "JoinMercs", "Join the mercenaries");
        SpyButton = _columns[0].Join;
        MercButton = _columns[1].Join;

        var job = new PanelContainer { Name = "Job" };
        job.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Panel));
        _lightMain.AddChild(job);
        _job = new HBoxContainer { Name = "JobLine" };
        _job.AddThemeConstantOverride("separation", 0);
        job.AddChild(_job);
        _mapImage = new TextureRect
        {
            Name = "Picture", Texture = MapImages.Wide(null, map), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps, MouseFilter = MouseFilterEnum.Ignore,
        };
        _job.AddChild(_mapImage);
        _jobMargin = new MarginContainer { Name = "Margin", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _job.AddChild(_jobMargin);
        _jobText = new VBoxContainer { Name = "Text", Alignment = BoxContainer.AlignmentMode.Center };
        _jobText.AddThemeConstantOverride("separation", 4);
        _jobMargin.AddChild(_jobText);
        _jobTitle = UiLight.Trimmed(UiLight.Label("JobTitle", string.Empty, 24, UiLight.Text, UiLight.Bold));
        _jobWords = UiLight.Label("Objective", string.Empty, 19, UiLight.Note);
        _jobWords.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _jobWords.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _jobText.AddChild(_jobTitle);
        _jobText.AddChild(_jobWords);

        _bottom = new HBoxContainer { Name = "Bottom" };
        _bottom.AddThemeConstantOverride("separation", 10);
        _lightMain.AddChild(_bottom);
        _statusLine = UiLight.Label("PreparationStatus", string.Empty, 20, UiLight.Text);
        _statusLine.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _statusLine.VerticalAlignment = VerticalAlignment.Center;
        _statusLine.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _bottom.AddChild(_statusLine);
        BackButton = Bottom("Leave", "Leave", AskToLeave);
        _unready = Bottom("CancelReady", "Cancel ready", () =>
        {
            Session?.SetReady(false);
            _go!.GrabFocus();
        });
        _go = Bottom("Main", "Ready", PressGo);
        if (UiLight.Bold is { } bold) _go.AddThemeFontOverride("font", bold);
        StartButton = _go;
        _keys = new LightKeys(AskToLeave, ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group"));
        _keys.BackButton.Text = "Leave";
        PageCanvas.AddChild(_keys);
        if (Session is not null) Session.Changed += Refresh;
        FitLightLobby();
        RefreshLight();
        _go.GrabFocus();

        LightButton Bottom(string name, string text, Action pressed)
        {
            var button = new LightButton(name, pressed, UiLight.Line) { Text = text };
            _bottom!.AddChild(button);
            return button;
        }
    }

    private void AddSide(HudSide side, string name, string title, Color colour, string joinName, string join)
    {
        var column = new VBoxContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 6);
        _sideLine!.AddChild(column);
        var top = new HBoxContainer { Name = "Top" };
        column.AddChild(top);
        Label heading = UiLight.Trimmed(UiLight.Label("Heading", title, 38, colour, UiLight.Bold)), count = UiLight.Label("Count", string.Empty, 17, UiLight.Note);
        count.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        top.AddChild(heading);
        top.AddChild(count);
        Label nobody = UiLight.Trimmed(UiLight.Label("Waiting", "Nobody yet.", 17, UiLight.Dim));
        column.AddChild(nobody);
        var rows = new VBoxContainer { Name = "Players", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 6);
        var scroll = new LightScroll(name + "Scroll", rows) { SizeFlagsVertical = SizeFlags.Fill };
        column.AddChild(scroll);
        var button = new LightButton(joinName, () =>
        {
            Session?.SetSide(side);
            // The button is gone now: the other side has it.
            _go!.GrabFocus();
        }, UiLight.Ink with { A = 0.7f }) { Text = join };
        column.AddChild(button);
        _columns.Add(new LightSideColumn(side, column, heading, count, nobody, scroll, rows, button));
    }

    private LobbyPlayer? LocalPlayer => Session?.Players.FirstOrDefault(p => p.IsLocal);

    /// <summary>Ready first, then the start. Somebody who does not host takes the ready back with it.</summary>
    private void PressGo()
    {
        if (Session is not { } s || LocalPlayer is not { } me) return;
        if (me.Ready && s.IsHost) s.Start(GetTree());
        else s.SetReady(!me.Ready);
    }

    private void AskToLeave() => ConfirmLeave(Back);

    // ---- values -----------------------------------------------------------------------------------------------------

    private void RefreshLight()
    {
        if (Session is not { } s || _go is null) return;
        LobbyPlayer? me = LocalPlayer;
        _subtitle!.Text = s.Status.EndsWith('.') || s.Status.Length == 0 ? s.Status : s.Status + ".";
        foreach (LightSideColumn column in _columns)
        {
            LobbyPlayer[] players = [.. s.Players.Where(p => p.Side == column.Side).OrderBy(p => p.IsBot)];
            foreach (Node old in column.Rows.GetChildren())
            {
                column.Rows.RemoveChild(old);
                old.QueueFree();
            }

            foreach (LobbyPlayer p in players)
            {
                // There is nothing to open behind a player here.
                var row = new LightLobbyRow("Player" + column.Rows.GetChildCount(), static () => { }, p.IsLocal) { FocusMode = FocusModeEnum.None, MouseFilter = MouseFilterEnum.Ignore };
                row.HideRank();
                row.Wear(p.Side == HudSide.Merc);
                row.Set(new LobbyRowText(string.Empty, p.Name + (p.IsLocal ? " (you)" : string.Empty), p.IsBot ? "Bot" : string.Empty,
                    p.IsBot ? string.Empty : p.Ready ? "Ready" : "Not ready", p.Ready, Talking: false));
                column.Rows.AddChild(row);
            }

            int bots = players.Count(p => p.IsBot);
            column.Count.Text = LobbyWords.Count(players.Length - bots, bots);
            column.Nobody.Visible = players.Length == 0;
            column.Scroll.Visible = players.Length > 0;
            column.Join.Visible = me is not null && me.Side != column.Side;
        }

        bool ready = me?.Ready == true;
        string go = ready ? s.IsHost ? "Start match" : "Cancel ready" : "Ready";
        _go.Text = go;
        _go.Target(go);
        _go.Disabled = me is null || (ready && s.IsHost && !s.CanStart);
        _unready!.Visible = ready && s.IsHost;
        _statusLine!.Text = LobbyWords.Status(new LobbyStanding
        {
            Present = me is not null, Ready = ready, CanLaunch = s.IsHost, AnyoneOnASide = s.Players.Count > 0,
            Waiting = [.. s.Players.Where(p => !p.IsBot && !p.IsLocal && !p.Ready).Select(p => p.Name)],
        });
        if (ready && s.IsHost && !s.CanStart && s.Players.All(p => p.IsBot || p.Ready)) _statusLine.Text = "Each side needs a player or a bot before the match can start.";
        ShowJob(s.Map, me?.Side ?? HudSide.Spy);
        FitPlayers();
    }

    /// <summary>The map's words for the player's side.</summary>
    private void ShowJob(string map, HudSide side)
    {
        string of = map + side;
        if (_jobOf == of) return;
        _jobOf = of;
        string words = BriefingPages.For(MapImages.Default?.GetMapSettings(map), EGameMode.GM_Multi, side == HudSide.Spy).Objective;
        _jobTitle!.Text = "Your job on this map";
        _jobWords!.Text = words.Length > 0 ? words.Replace('\n', ' ') : "The spies go for the map's objectives. The mercenaries keep them away.";
    }

    // ---- layout and keys --------------------------------------------------------------------------------------------

    private void FitPlayers()
    {
        bool dense = _columns.Max(c => c.Rows.GetChildCount()) > 2;
        foreach (LightLobbyRow row in _columns.SelectMany(c => c.Rows.GetChildren().OfType<LightLobbyRow>())) row.Fit(_lightSize ?? PlayRowSize.Wide, dense);
    }

    private void FitLightLobby()
    {
        PlayRowSize size = LightSheet.SizeOf(LayoutSize);
        if (_lightSize != size)
        {
            _lightSize = size;
            bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
            float foot = _keys!.Fit(size);
            _lightMain!.OffsetTop = compact ? 10f : medium ? 18f : 30f;
            _lightMain.OffsetBottom = -foot - (compact ? 8f : medium ? 12f : 20f);
            _lightMain.AddThemeConstantOverride("separation", compact ? 10 : medium ? 16 : 26);
            _sideLine!.AddThemeConstantOverride("separation", compact ? 12 : medium ? 20 : 32);
            _heading!.AddThemeFontSizeOverride("font_size", compact ? 25 : medium ? 38 : 50);
            _subtitle!.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 19);
            foreach (LightSideColumn column in _columns)
            {
                column.Title.AddThemeFontSizeOverride("font_size", compact ? 21 : medium ? 28 : 38);
                column.Count.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
                column.Nobody.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
                LightWindow.Sized(column.Join, compact ? 36f : medium ? 42f : 56f, 6f, compact ? 14 : medium ? 17 : 19);
            }

            _mapImage!.CustomMinimumSize = new Vector2(compact ? 170f : medium ? 232f : 340f, compact ? 100f : medium ? 132f : 200f);
            foreach (string side in new[] { "margin_left", "margin_right" }) _jobMargin!.AddThemeConstantOverride(side, compact ? 14 : medium ? 20 : 28);
            _jobTitle!.AddThemeFontSizeOverride("font_size", compact ? 17 : medium ? 20 : 25);
            _jobWords!.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 19);
            _statusLine!.AddThemeFontSizeOverride("font_size", compact ? 15 : medium ? 18 : 21);
            float tall = compact ? 44f : medium ? 54f : 68f;
            foreach (LightButton button in new[] { (LightButton)BackButton!, _unready! }) LightWindow.Sized(button, tall, compact ? 14f : 26f, compact ? 15 : 19);
            LightWindow.Sized(_go!, tall, 10f, compact ? 19 : medium ? 23 : 27);
            _go!.CustomMinimumSize = new Vector2(compact ? 170f : medium ? 240f : 316f, tall);
            FitPlayers();
        }

        // The widest screens keep it all in the middle.
        float margin = Math.Max(size == PlayRowSize.Compact ? 20f : 48f, (LayoutSize.X - 1700f) * 0.5f);
        if (_lightMain!.OffsetLeft != margin)
        {
            _lightMain.OffsetLeft = margin;
            _lightMain.OffsetRight = -margin;
        }

        // Lines stay short enough to read.
        float words = Math.Min(860f, _lightMain.Size.X - _mapImage!.CustomMinimumSize.X - (size == PlayRowSize.Compact ? 28f : 56f));
        if (_jobWords!.CustomMinimumSize.X != words) _jobWords.CustomMinimumSize = new Vector2(words, 0f);

        // As tall as the rows while there is room, so the button stands right under the last one.
        foreach (LightSideColumn column in _columns)
        {
            float others = column.Column.GetChildren().OfType<Control>().Where(c => c.Visible && c != column.Scroll).Sum(c => c.GetCombinedMinimumSize().Y + 6f);
            float need = Math.Max(0f, Math.Min(column.Rows.GetCombinedMinimumSize().Y, _sideLine!.Size.Y - others));
            if (!Mathf.IsEqualApprox(column.Scroll.CustomMinimumSize.Y, need)) column.Scroll.CustomMinimumSize = new Vector2(0f, need);
        }
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (!_light) return;
        FitLightLobby();
        _keys!.ShowKeys(_pad && SettingsStore.Current.Pad.Enabled);
        if (!IsVisibleInTree() || GetChildren().Any(c => c is ConfirmBox && !c.IsQueuedForDeletion())) return;
        if (GetViewport().GuiGetFocusOwner() is { } focus && focus.IsVisibleInTree())
        {
            if (PageCanvas.IsAncestorOf(focus)) _last = focus;
        }
        else if (_last is { } last && IsInstanceValid(last) && last.IsVisibleInTree() && last.FocusMode == FocusModeEnum.All) last.GrabFocus();
        else _go!.GrabFocus();
    }

    /// <summary>Tab goes from group to group.</summary>
    public override void _Input(InputEvent @event)
    {
        if (!_light) return;
        _pad = LightTopBar.FromPad(@event, _pad);
        if (@event is not InputEventKey { Pressed: true, Keycode: Key.Tab } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        if (GetViewport().GuiGetFocusOwner() is not { } focus || !PageCanvas.IsAncestorOf(focus)) return;
        IEnumerable<(Control, Control[])> joins = _columns.Where(c => c.Join.Visible).Select(c => ((Control)c.Join, new Control[] { c.Column }));
        UiLight.NextGroup([(_go!, [_bottom!]), .. joins, (_keys!.BackButton, [_keys])], focus, key.ShiftPressed).GrabFocus();
        GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!_light)
        {
            base._UnhandledKeyInput(@event);
            return;
        }

        if (!IsVisibleInTree() || IsQueuedForDeletion() || @event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        AskToLeave();
    }
}
