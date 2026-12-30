using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Armoury in the "In the light" look (docs/MENUS.md): what can be dressed at the left, its finishes in the middle and
/// the lit one tried on at the right. Choosing, saving and unlocking are the page's own.
/// </summary>
public partial class ArmouryScreen
{
    private readonly List<(CosmeticItem? Item, LightCosmeticTile Tile)> _tiles = [];
    private readonly List<LightButton> _slotRows = [];
    private readonly List<Label> _viewCaptions = [], _viewWords = [];
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);
    private bool _padInUse, _settingsOpen, _colourPicked;
    private PlayRowSize? _lightSize;
    private LightTopBar? _topBar;
    private MenuDashboardService? _data;
    private IDisposable? _watch;
    private HBoxContainer? _lightMain, _lightHead, _lightMiddle;
    private VBoxContainer? _lightLeft, _slotList, _nav, _finishes, _settingsView;
    private LightItemPanel? _panel;
    private LightKeys? _keys;
    private GridContainer? _tileGrid;
    private LightScroll? _tileScroll, _settingsScroll;
    private LightChoices? _sides, _source;
    private LightValueRow? _settingsRow, _showOthers, _showMine;
    private LightButton? _achievements, _unlockEverything, _reloadLook, _keepLook;
    private Label? _lightHeading, _finishNote, _sourceNote, _syncCaption, _syncStatus;
    private CosmeticItem? _tried;
    private Control? _lastFocus;
    private AccountInfo? _shownAccount;

    private void BuildLight()
    {
        BuildCanvas(responsive: true);
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(ground);
        ProgressSourceBar.FollowSession(GetTree());
        _service = AccountService.Get(GetTree());
        _service.AppearanceChanged += OnAppearanceChanged;
        // Over the lobby the page has nowhere else to go.
        if (Closed is null)
        {
            _topBar = new LightTopBar(LightTab.Armoury, FocusTile);
            PageCanvas.AddChild(_topBar);
            _data = MenuDashboardService.Get(GetTree());
            _data.Changed += OnLightData;
            _watch = _data.Watch();
            OnLightData();
        }

        _lightMain = new HBoxContainer { Name = "ArmouryMain", AnchorRight = 1f, AnchorBottom = 1f };
        PageCanvas.AddChild(_lightMain);
        _lightLeft = new VBoxContainer { Name = "ArmouryLeft", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightMain.AddChild(_lightLeft);
        _lightHead = new HBoxContainer { Name = "ArmouryHead" };
        _lightLeft.AddChild(_lightHead);
        _lightHeading = UiLight.Trimmed(UiLight.Label("ArmouryHeading", "Armoury", 38, UiLight.Text, UiLight.Wide));
        _lightHead.AddChild(_lightHeading);
        _sides = new LightChoices("Side", i => ShowLightSide(i == 0 ? CosmeticSide.Spy : CosmeticSide.Merc)) { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _lightHead.AddChild(_sides);
        _lightMiddle = new HBoxContainer { Name = "ArmouryMiddle", SizeFlagsVertical = SizeFlags.ExpandFill };
        _lightLeft.AddChild(_lightMiddle);
        BuildLightNav();
        BuildFinishes();
        BuildLightSettings();
        _panel = new LightItemPanel();
        _lightMain.AddChild(_panel);
        _preview = _panel.Preview;
        _panel.Colour.ColorChanged += TryColour;
        _panel.Colour.PopupClosed += KeepColour;
        _keys = new LightKeys(LeaveLight, ("Drag", string.Empty, "Turn the model"), ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group"));
        PageCanvas.AddChild(_keys);
        if (AccountService.HasMaster && AccountSettings.Current.SignedIn) _refresh = AccountService.Call(c => c.AccountAsync());
        ShowLightSide(_side);
        FocusTile();
    }

    private void BuildLightNav()
    {
        _nav = new VBoxContainer { Name = "ArmouryNav" };
        _lightMiddle!.AddChild(_nav);
        _slotList = new VBoxContainer { Name = "SlotList", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _nav.AddChild(new LightScroll("SlotScroll", _slotList));
        _settingsRow = new LightValueRow("ArmourySettings", () =>
        {
            OpenLightSettings(!_settingsOpen);
            if (_settingsOpen) _source!.Current!.GrabFocus();
        }) { TooltipText = "Whose progress is shown and who sees your cosmetics" };
        _nav.AddChild(_settingsRow);
        if (Closed is not null) return;
        _achievements = new LightButton("Achievements", () => FrontEnd.ShowAchievements(GetTree()), UiLight.Slate) { Text = "Achievements", Alignment = HorizontalAlignment.Left };
        _nav.AddChild(_achievements);
    }

    private void BuildFinishes()
    {
        _finishes = new VBoxContainer { Name = "Finishes", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightMiddle!.AddChild(_finishes);
        _tileGrid = new GridContainer { Name = "Items", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _tileScroll = new LightScroll("ItemsScroll", _tileGrid);
        _finishes.AddChild(_tileScroll);
        _finishNote = UiLight.Label("FinishNote", string.Empty, 16, UiLight.Note);
        _finishNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _finishes.AddChild(_finishNote);
    }

    private void BuildLightSettings()
    {
        _settingsView = new VBoxContainer { Name = "SettingsView", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _settingsScroll = new LightScroll("SettingsScroll", _settingsView) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightMiddle!.AddChild(_settingsScroll);
        Caption("Progress");
        _source = new LightChoices("Source", i =>
        {
            ProgressSourceBar.Offline = i == 1;
            ShowLightSide(_side);
        });
        _settingsView.AddChild(_source);
        _sourceNote = Words("SourceNote");
        _unlockEverything = new LightButton("UnlockAll", AskUnlockAll, UiLight.Line) { Text = "Unlock all cosmetics" };
        _settingsView.AddChild(_unlockEverything);
        Caption("Who sees cosmetics");
        _showOthers = Visibility("ShowOthers", s => s.CosmeticsHideOthers = !s.CosmeticsHideOthers);
        _showMine = Visibility("ShowMine", s => s.CosmeticsHideMine = !s.CosmeticsHideMine);
        _syncCaption = Caption("Look kept with your account");
        _syncStatus = Words("SyncStatus");
        _reloadLook = new LightButton("ReloadAppearance", () => _service!.ReloadAppearance(), UiLight.Line) { Text = "Take the account’s look" };
        _keepLook = new LightButton("ReapplyAppearance", () => _service!.ReapplyAppearance(), UiLight.Line) { Text = "Keep the look on this PC" };
        _settingsView.AddChild(_reloadLook);
        _settingsView.AddChild(_keepLook);

        Label Caption(string text)
        {
            Label label = UiLight.Label("Caption", text, 20, UiLight.Text, UiLight.Bold);
            label.VerticalAlignment = VerticalAlignment.Bottom;
            _viewCaptions.Add(label);
            _settingsView!.AddChild(label);
            return label;
        }

        Label Words(string name)
        {
            Label label = UiLight.Label(name, string.Empty, 17, UiLight.Note);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _viewWords.Add(label);
            _settingsView!.AddChild(label);
            return label;
        }

        LightValueRow Visibility(string name, Action<GameSettings> flip)
        {
            var row = new LightValueRow(name, () =>
            {
                GameSettings settings = SettingsStore.Current;
                flip(settings);
                SettingsStore.Save(settings);
                RefreshLight();
            });
            _settingsView!.AddChild(row);
            return row;
        }
    }

    // ---- values -----------------------------------------------------------------------------------------------------

    /// <summary>What can be dressed: the slots of guns that left the game are not listed.</summary>
    private static IEnumerable<CosmeticSlot> LightSlots(CosmeticSide side) => CosmeticCatalog.ShownSlotsOf(side);

    /// <summary>Whether something can still wear the item (<see cref="LightSlots"/>).</summary>
    internal static bool Wearable(CosmeticItem item) => LightSlots(item.Side).Contains(item.Slot);

    private void ShowLightSide(CosmeticSide side)
    {
        bool rebuild = side != _side || _slotRows.Count == 0;
        if (side != _side) _slot = CosmeticSlot.Body;
        _side = side;
        if (rebuild)
        {
            foreach (LightButton row in _slotRows)
            {
                _slotList!.RemoveChild(row);
                row.QueueFree();
            }

            _slotRows.Clear();
            foreach (CosmeticSlot slot in LightSlots(side))
            {
                var row = new LightButton("SlotTab" + slot, () => ShowLightSlot(slot)) { Text = CosmeticCatalog.SlotName(slot, side), Alignment = HorizontalAlignment.Left };
                _slotRows.Add(row);
                _slotList!.AddChild(row);
            }

            ShowTiles();
            _lightSize = null;
            FitLight();
        }

        RefreshLight();
    }

    private void ShowLightSlot(CosmeticSlot slot)
    {
        _slot = slot;
        OpenLightSettings(false);
        ShowTiles();
        RefreshLight();
        FocusTile();
    }

    private void OpenLightSettings(bool open)
    {
        _settingsOpen = open;
        RefreshLight();
    }

    private void ShowTiles()
    {
        foreach ((_, LightCosmeticTile tile) in _tiles)
        {
            _tileGrid!.RemoveChild(tile);
            tile.QueueFree();
        }

        _tiles.Clear();
        Add(null);
        foreach (CosmeticItem item in CosmeticCatalog.For(_side, _slot)) Add(item);
        if (OwnColour.ItemOf(_side, _slot) is { } own) Add(Picked(own));
        _tried = Look(_side)[_slot];

        void Add(CosmeticItem? item)
        {
            var tile = new LightCosmeticTile("Item" + (item?.BaseId ?? _slot + ".retail").Replace('.', '_'), item?.Name ?? CosmeticCatalog.UsualName(_slot, "Retail"), () => Press(Picked(item))) { Item = item, WholePicture = _slot == CosmeticSlot.Headwear };
            if (item is null && _slot == CosmeticSlot.Headwear) tile.Picture = CosmeticThumbs.Face(null, 128);
            tile.FocusEntered += () =>
            {
                _tried = Picked(item);
                RefreshLightItem();
            };
            _tiles.Add((item, tile));
            _tileGrid!.AddChild(tile);
            if (_lightSize is { } size) tile.Fit(size);
        }
    }

    /// <summary>A press wears an open finish. On this PC's own progress it opens a locked one first.</summary>
    private void Press(CosmeticItem? item)
    {
        if (IsOpen(item)) Choose(_side, _slot, item);
        else if (ProgressSourceBar.Offline) UnlockOffline(_side, _slot, item!);
    }

    private bool IsOpen(CosmeticItem? item) => item is null || item.Free || _open.Contains(item.BaseId);

    private static bool Same(CosmeticItem? a, CosmeticItem? b) => a?.BaseId == b?.BaseId;

    // ---- the player's own colour ------------------------------------------------------------------------------------

    /// <summary>An own-colour item in the colour last picked for it. Other items as they are.</summary>
    private static CosmeticItem? Picked(CosmeticItem? item)
    {
        if (item is not { Own: true }) return item;
        if (Look(item.Side)[item.Slot] is { Own: true } worn) return worn;
        return CosmeticCatalog.Find(item.BaseId + "#" + SettingsStore.Current.OwnColours.GetValueOrDefault(item.BaseId)) ?? OwnColour.In(item, FirstOwnColour);
    }

    /// <summary>What an own colour is until the player picks one.</summary>
    private const uint FirstOwnColour = 0x33CCFF;

    /// <summary>Tries a colour on while the player looks for one. Nothing is saved or worn yet.</summary>
    private void TryColour(Color colour)
    {
        if (_tried is not { Own: true } item) return;
        _tried = OwnColour.In(item, colour.ToRgba32() >> 8);
        if (_tiles.FirstOrDefault(t => Same(t.Item, item)).Tile is { } tile) tile.Picture = CosmeticThumbs.For(_tried, 128);
        _colourPicked = true;
        _preview!.ShowLook(_side, Look(_side).With(_slot, _tried), _slot);
    }

    /// <summary>Keeps the colour, and wears it when it is unlocked.</summary>
    private void KeepColour()
    {
        if (!_colourPicked || _tried is not { Own: true } item) return;
        _colourPicked = false;
        GameSettings settings = SettingsStore.Current;
        settings.OwnColours[item.BaseId] = item.Rgb.ToString("X6", CultureInfo.InvariantCulture);
        SettingsStore.Save(settings);
        if (IsOpen(item)) Choose(_side, _slot, item);
        else RefreshLightItem();
    }

    private void FocusTile()
    {
        if (_settingsOpen) _source!.Current!.GrabFocus();
        else CurrentTile().GrabFocus();
    }

    private LightCosmeticTile CurrentTile()
    {
        CosmeticItem? worn = Look(_side)[_slot];
        return _tiles.FirstOrDefault(t => Same(t.Item, worn)).Tile ?? _tiles[0].Tile;
    }

    private void RefreshLight()
    {
        bool offline = ProgressSourceBar.Offline;
        _shownAccount = offline ? OfflineProgressStore.Account : _service?.Account;
        _open.Clear();
        _open.UnionWith(_shownAccount?.Unlocked ?? []);
        _sides!.Set(["Spy", "Mercenary"], _side == CosmeticSide.Spy ? 0 : 1);
        for (int i = 0; i < _sides.Buttons.Count; i++)
        {
            LightButton button = _sides.Buttons[i];
            if (button.Relit is not null) continue;
            (Color rest, Color lit) = i == 0 ? (UiLight.Spy, UiLight.SpyLit) : (UiLight.Merc, UiLight.MercLit);
            button.Relit = on =>
            {
                foreach (string state in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" })
                    button.AddThemeColorOverride(state, on ? lit : rest);
            };
            button.Relight();
        }

        foreach (LightButton row in _slotRows) row.Mark(!_settingsOpen && row.Name == "SlotTab" + _slot ? LightEdge.Left : LightEdge.None);
        _finishes!.Visible = !_settingsOpen;
        _settingsScroll!.Visible = _settingsOpen;
        _settingsRow!.Set("Settings", offline ? "Offline" : "Online");
        _settingsRow.Mark(_settingsOpen ? LightEdge.Left : LightEdge.None);

        CosmeticItem? worn = Look(_side)[_slot];
        foreach ((CosmeticItem? item, LightCosmeticTile tile) in _tiles)
        {
            bool open = IsOpen(item), on = Same(item, worn);
            AchievementInfo? from = open ? null : From(item);
            tile.Set(on ? "Equipped" : open ? "Unlocked" : from is { Target: > 1 } ? Count(from) : "Locked", open);
            tile.Mark(on ? LightEdge.Bottom : LightEdge.None);
            tile.TooltipText = tile.Title;
        }

        bool conflict = !offline && AccountSettings.Current.SignedIn && _service is { AppearanceManaged: true, AppearanceConflict: true };
        string where = offline
            ? ProgressSourceBar.InOnlineSession(GetTree())
                ? "Not worn in this session, which uses your account. Choose Online in Settings to dress for it."
                : "Worn in offline sessions on this PC. A locked finish opens here without its challenge."
            : conflict ? "Your account has another look saved. Choose which one to keep in Settings."
            : _slot == CosmeticSlot.Headwear ? "Free for everyone, with or without an account."
            : _shownAccount is not null ? "Worn on servers that use your account."
            : AccountService.HasMaster ? "Sign in and earn achievements to unlock these. You can try everything on." : "No official server is set up to unlock these. You can try everything on.";
        _finishNote!.Text = $"{_tiles.Count(t => IsOpen(t.Item))} of {_tiles.Count} unlocked. " + where;

        _source!.Set(["Online (account)", "Offline (this PC)"], offline ? 1 : 0);
        _sourceNote!.Text = offline
            ? "What you unlock and wear on this PC only counts in offline sessions. It never unlocks anything online."
            : "What your account unlocked and wears on servers that use it.";
        _unlockEverything!.Visible = offline;
        _unlockEverything.Disabled = new[] { CosmeticSide.Spy, CosmeticSide.Merc }.All(side => LightSlots(side).All(slot => CosmeticCatalog.For(side, slot).All(IsOpen) && IsOpen(OwnColour.ItemOf(side, slot))));
        _showOthers!.Set("Show other players’ cosmetics", SettingsStore.Current.CosmeticsHideOthers ? "Off" : "On");
        _showMine!.Set("Show my cosmetics to others", SettingsStore.Current.CosmeticsHideMine ? "Off" : "On");
        bool synced = !offline && AccountSettings.Current.SignedIn && _service is { AppearanceManaged: true };
        _syncCaption!.Visible = _syncStatus!.Visible = synced;
        _syncStatus.Text = _service?.AppearanceStatus ?? string.Empty;
        _reloadLook!.Visible = _keepLook!.Visible = conflict;
        RefreshLightItem();
    }

    private AchievementInfo? From(CosmeticItem? item) => item is null ? null : _shownAccount?.Achievements.FirstOrDefault(a => a.Rewards.Contains(item.BaseId));

    private static string Count(AchievementInfo from) => string.Create(CultureInfo.InvariantCulture, $"{from.Current:N0} of {from.Target:N0}");

    /// <summary>The finish tried on: how it looks, and how it is unlocked.</summary>
    private void RefreshLightItem()
    {
        CosmeticItem? item = _tried;
        _preview!.ShowLook(_side, Look(_side).With(_slot, item), _slot);
        bool open = IsOpen(item), worn = Same(Look(_side)[_slot], item);
        AchievementInfo? from = From(item);
        // The list of a signed-out player, or of an older server, does not name every finish. The game's own does.
        string how = item is { Free: true } ? "Free for everyone."
            : item is { Own: true } ? (open ? "Any colour you like." : Progression.RankRewardWords) + (_slot == CosmeticSlot.Body ? string.Empty : " It is as bright as the original in every colour.")
            : from is not null ? from.Title + ": " + from.Description
            : item is not null && Achievements.All.FirstOrDefault(a => a.Rewards.Contains(item.Id)) is { } known ? known.Title + ": " + known.Description
            : "Unlocked as your account advances.";
        bool count = !open && from is { Target: > 1 };
        _panel!.Set(item?.Name ?? CosmeticCatalog.UsualName(_slot, "Retail"), item is null ? "The original look." : how,
            worn ? "Equipped" : open ? "Select to equip" : ProgressSourceBar.Offline ? "Select to unlock here" : "Locked",
            count ? Count(from!) : string.Empty, count ? (float)from!.Current / from.Target : 0f);
        _colourPicked = false;
        _panel.Colour.Visible = item is { Own: true };
        if (item is { Own: true }) _panel.Colour.Color = Color.Color8((byte)(item.Rgb >> 16), (byte)(item.Rgb >> 8), (byte)item.Rgb);
    }

    private void OnLightData()
    {
        if (_data is not null) _topBar?.Show(_data);
    }

    private void ReleaseLight()
    {
        if (_data is not null) _data.Changed -= OnLightData;
        _watch?.Dispose();
        _watch = null;
    }

    // ---- layout and keys --------------------------------------------------------------------------------------------

    private void FitLight()
    {
        PlayRowSize size = LightSheet.SizeOf(LayoutSize);
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        float edge = UiLight.Edge(compact, LayoutSize);
        _topBar?.Fit(compact, edge, LayoutSize.X);
        if (_lightSize == size) return;
        _lightSize = size;
        float foot = _keys!.Fit(size), gap = compact ? 12f : medium ? 18f : 28f;
        _lightMain!.OffsetLeft = edge;
        _lightMain.OffsetRight = -edge;
        _lightMain.OffsetTop = (_topBar is null ? 0f : compact ? 56f : 72f) + gap;
        _lightMain.OffsetBottom = -foot - gap;
        _lightMain.AddThemeConstantOverride("separation", compact ? 12 : 28);
        _lightLeft!.AddThemeConstantOverride("separation", compact ? 8 : medium ? 12 : 20);
        _lightMiddle!.AddThemeConstantOverride("separation", compact ? 10 : 28);
        _lightHeading!.AddThemeFontSizeOverride("font_size", compact ? 23 : medium ? 32 : 40);
        _sides!.CustomMinimumSize = new Vector2(compact ? 220f : medium ? 300f : 360f, 0f);
        _sides.Fit(compact);
        _source!.Fit(compact);
        _nav!.CustomMinimumSize = new Vector2(compact ? 148f : medium ? 184f : 220f, 0f);
        _nav.AddThemeConstantOverride("separation", compact ? 4 : 8);
        _slotList!.AddThemeConstantOverride("separation", 0);
        foreach (LightButton row in _slotRows) Size(row, compact ? 34f : medium ? 38f : 44f, compact ? 10f : 16f, compact ? 14 : medium ? 16 : 18);
        _settingsRow!.Fit(compact);
        if (_achievements is not null) Size(_achievements, compact ? 36f : 46f, compact ? 10f : 14f, compact ? 15 : 18);
        _finishes!.AddThemeConstantOverride("separation", compact ? 6 : 12);
        _tileGrid!.AddThemeConstantOverride("h_separation", compact ? 6 : 10);
        _tileGrid.AddThemeConstantOverride("v_separation", compact ? 6 : 10);
        foreach ((_, LightCosmeticTile tile) in _tiles) tile.Fit(size);
        _finishNote!.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
        _finishNote.AddThemeConstantOverride("line_spacing", -3);
        _settingsView!.AddThemeConstantOverride("separation", compact ? 6 : 10);
        foreach (Label caption in _viewCaptions)
        {
            caption.AddThemeFontSizeOverride("font_size", compact ? 16 : 20);
            caption.CustomMinimumSize = new Vector2(0f, ReferenceEquals(caption, _viewCaptions[0]) ? 0f : compact ? 32f : 52f);
        }

        foreach (Label words in _viewWords) words.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        _showOthers!.Fit(compact);
        _showMine!.Fit(compact);
        foreach (LightButton button in new[] { _unlockEverything!, _reloadLook!, _keepLook! }) Size(button, compact ? 38f : 48f, 10f, compact ? 15 : 18);
        _panel!.Fit(size);

        static void Size(LightButton button, float tall, float padding, int font)
        {
            button.CustomMinimumSize = new Vector2(0f, tall);
            button.Padding = padding;
            button.AddThemeFontSizeOverride("font_size", font);
            button.Relight();
        }
    }

    private void ProcessLight()
    {
        FitLight();
        // As many finishes side by side as have room.
        int columns = Math.Max(2, (int)(_tileScroll!.Size.X / (_lightSize == PlayRowSize.Compact ? 145f : 172f)));
        if (_finishes!.Visible && _tileGrid!.Columns != columns) _tileGrid.Columns = columns;
        LightCosmeticTile.LoadSome(_tiles.Select(t => t.Tile));
        _keys!.ShowKeys(_padInUse && SettingsStore.Current.Pad.Enabled);
        if (!IsVisibleInTree() || GetChildren().Concat(PageCanvas.GetChildren()).Any(c => c is ConfirmBox && !c.IsQueuedForDeletion())) return;
        if (GetViewport().GuiGetFocusOwner() is { } focus && focus.IsVisibleInTree())
        {
            if (PageCanvas.IsAncestorOf(focus)) _lastFocus = focus;
        }
        else if (_lastFocus is { } last && IsInstanceValid(last) && last.IsVisibleInTree()) last.GrabFocus();
        else FocusTile();
    }

    private void LeaveLight()
    {
        if (Closed is { } closed) closed();
        else FrontEnd.ShowMainMenu(GetTree());
    }

    public override void _Input(InputEvent @event)
    {
        _padInUse = LightTopBar.FromPad(@event, _padInUse);
        if (!IsVisibleInTree() || @event is not InputEventKey { Pressed: true, Keycode: Key.Tab } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        if (GetViewport().GuiGetFocusOwner() is not { } focus || !_lightMain!.IsAncestorOf(focus) && !_keys!.IsAncestorOf(focus) && _topBar?.IsAncestorOf(focus) != true) return;
        UiLight.NextGroup(LightGroups(), focus, key.ShiftPressed).GrabFocus();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>Escape leaves the settings before it leaves the page.</summary>
    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!IsVisibleInTree() || IsQueuedForDeletion() || @event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        if (!_settingsOpen)
        {
            LeaveLight();
            return;
        }

        OpenLightSettings(false);
        _settingsRow!.GrabFocus();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        if (_settingsOpen) yield return (_source!.Current!, [_settingsScroll!]);
        else yield return (CurrentTile(), [_finishes!]);
        if (_panel!.Colour.IsVisibleInTree()) yield return (_panel.Colour, [_panel.Colour]);
        yield return (_sides!.Current!, [_sides]);
        yield return (_slotRows.FirstOrDefault(r => r.Name == "SlotTab" + _slot) ?? _slotRows[0], [_slotList!]);
        yield return (_settingsRow!, _achievements is null ? [_settingsRow!] : [_settingsRow!, _achievements]);
        yield return (_keys!.BackButton, [_keys]);
        if (_topBar is not null) yield return ((Control)_topBar.FindChild("Armoury", true, false), [_topBar]);
    }
}
