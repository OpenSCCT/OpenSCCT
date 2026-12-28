using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Loadout page of the "In the light" look (docs/MENUS.md): what is carried in a row, everything that fits the chosen
/// slot under it, and what the lit item does at the side. The draft and its rules are <see cref="GearMenuModel"/>.
/// </summary>
public partial class GearMenu
{
    private bool _padInUse;
    private PlayRowSize? _lightSize;
    private VBoxContainer? _lightMain, _lightLeft, _panelColumn, _facts;
    private HBoxContainer? _lightHead, _cards, _lightMiddle, _panelButtons;
    private PanelContainer? _lightFooter, _panel;
    private MarginContainer? _panelMargin;
    private GridContainer? _grid;
    private LightScroll? _gridScroll;
    private Label? _lightHeading, _sideName, _choose, _nobody, _itemName, _itemWords, _itemLock, _ruleLine;
    private TextureRect? _itemPicture;
    private BoxContainer? _itemTop;
    private LightButton? _swap, _reset, _save;
    private LightGearCard? _weaponCard;
    private readonly LightGearCard[] _slotCards = new LightGearCard[LoadoutSettings.Slots];
    private readonly List<(string Path, LightGearCard Tile)> _tiles = [];
    private readonly List<(Label Cap, string Keyboard, string Pad, Label? Text)> _keys = [];
    private Control? _lastFocus;
    private string _start = string.Empty;

    private void BuildLight()
    {
        BuildCanvas(responsive: true);
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(ground);
        _lightMain = new VBoxContainer { Name = "LoadoutMain", AnchorRight = 1f, AnchorBottom = 1f };
        PageCanvas.AddChild(_lightMain);
        _lightHead = new HBoxContainer { Name = "LoadoutHead" };
        _lightHead.AddThemeConstantOverride("separation", 16);
        _lightMain.AddChild(_lightHead);
        _lightHeading = UiLight.Label("LoadoutHeading", "Loadout", 38, UiLight.Text, UiLight.Wide);
        _sideName = UiLight.Trimmed(UiLight.Label("SideName", string.Empty, 24, UiLight.Text, UiLight.Bold));
        _sideName.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _lightHead.AddChild(_lightHeading);
        _lightHead.AddChild(_sideName);
        _swap = new LightButton("SwitchTeam", () =>
        {
            _waitingForTeam = true;
            TeamSwapRequested?.Invoke();
        }, UiLight.Line) { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _lightHead.AddChild(_swap);
        _nobody = UiLight.Label("NoSide", "Join a side to choose your loadout.", 20, UiLight.Note);
        _nobody.SizeFlagsVertical = SizeFlags.ExpandFill;
        _lightMain.AddChild(_nobody);
        _cards = new HBoxContainer { Name = "Carried" };
        _lightMain.AddChild(_cards);
        _lightMiddle = new HBoxContainer { Name = "LoadoutMiddle", SizeFlagsVertical = SizeFlags.ExpandFill };
        _lightMain.AddChild(_lightMiddle);
        _lightLeft = new VBoxContainer { Name = "Catalogue", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightMiddle.AddChild(_lightLeft);
        _choose = UiLight.Trimmed(UiLight.Label("Choose", string.Empty, 19, UiLight.Note, UiLight.Semi));
        _lightLeft.AddChild(_choose);
        _grid = new GridContainer { Name = "EquipmentGrid", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _gridScroll = new LightScroll("EquipmentScroll", _grid);
        _lightLeft.AddChild(_gridScroll);
        _ruleLine = UiLight.Label("LoadoutRule", string.Empty, 15, UiLight.Dim);
        _ruleLine.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _lightLeft.AddChild(_ruleLine);
        BuildLightPanel();
        BuildLightKeys();
        StartSide();
    }

    private void BuildLightPanel()
    {
        _panel = new PanelContainer { Name = "ItemPanel" };
        _panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        _lightMiddle!.AddChild(_panel);
        _panelMargin = new MarginContainer { Name = "Margin" };
        _panel.AddChild(_panelMargin);
        _panelColumn = new VBoxContainer { Name = "Column" };
        _panelMargin.AddChild(_panelColumn);
        var item = new VBoxContainer { Name = "Item", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        item.AddThemeConstantOverride("separation", 5);
        _panelColumn.AddChild(new LightScroll("ItemScroll", item));
        _itemPicture = new TextureRect
        {
            Name = "ItemPicture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _itemTop = new BoxContainer { Name = "ItemTop" };
        item.AddChild(_itemTop);
        _itemTop.AddChild(_itemPicture);
        _itemName = Wrapped("ItemName", 27, UiLight.Text, UiLight.Bold);
        item.RemoveChild(_itemName);
        _itemName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _itemName.VerticalAlignment = VerticalAlignment.Center;
        _itemTop.AddChild(_itemName);
        _itemLock = Wrapped("ItemLock", 17, UiLight.Text, UiLight.Semi);
        _itemWords = Wrapped("ItemWords", 18, UiLight.Note, null);
        _facts = new VBoxContainer { Name = "Facts" };
        _facts.AddThemeConstantOverride("separation", 2);
        item.AddChild(_facts);
        _panelButtons = new HBoxContainer { Name = "PanelButtons" };
        _panelButtons.AddThemeConstantOverride("separation", 8);
        _panelColumn.AddChild(_panelButtons);
        _reset = new LightButton("Reset", () =>
        {
            _model?.Reset();
            RefreshLoadout();
        }, UiLight.Line) { Text = "Reset", TooltipText = "Takes the usual loadout of this side" };
        _save = new LightButton("OK", () =>
        {
            if (_model is { } m) Applied?.Invoke(m);
        }, UiLight.Line) { Text = "Save loadout", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        if (UiLight.Bold is { } bold) _save.AddThemeFontOverride("font", bold);
        _panelButtons.AddChild(_reset);
        _panelButtons.AddChild(_save);

        Label Wrapped(string name, int size, Color colour, Font? font)
        {
            Label label = UiLight.Label(name, string.Empty, size, colour, font);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            item.AddChild(label);
            return label;
        }
    }

    private void BuildLightKeys()
    {
        _lightFooter = new PanelContainer { Name = "LoadoutFooter", AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f, GrowVertical = GrowDirection.Begin };
        PageCanvas.AddChild(_lightFooter);
        var line = new HBoxContainer { Name = "Line", Alignment = BoxContainer.AlignmentMode.End };
        line.AddThemeConstantOverride("separation", 9);
        _lightFooter.AddChild(line);
        Hint("1 to 4", string.Empty, "Pick a slot");
        Hint("Enter", "A", "Equip");
        Hint("Tab", string.Empty, "Next group");
        Hint("Esc", "B", null);
        var back = new LightButton("Cancel", LeaveLight) { Text = "Back", Padding = 9f };
        back.AddThemeFontSizeOverride("font_size", 16);
        back.Relight();
        line.AddChild(back);

        void Hint(string keyboard, string pad, string? text)
        {
            Label cap = UiLight.KeyCap(keyboard);
            line.AddChild(cap);
            Label? label = text is null ? null : UiLight.Label("Text", text + "  ", 16, UiLight.Note);
            if (label is not null) line.AddChild(label);
            _keys.Add((cap, keyboard, pad, label));
        }
    }

    // ---- values -----------------------------------------------------------------------------------------------------

    /// <summary>The page for the side the player is on now, also after changing sides.</summary>
    private void StartSide()
    {
        _slot = 0;
        _category = Category.Gadget;
        _start = Held();
        _lastFocus = null;
        foreach (Node child in _cards!.GetChildren())
        {
            _cards.RemoveChild(child);
            child.QueueFree();
        }

        bool side = _model is not null;
        _nobody!.Visible = !side;
        _cards.Visible = _lightMiddle!.Visible = _sideName!.Visible = side;
        _swap!.Visible = side && CanSwitchTeam;
        if (_model is { } m)
        {
            _sideName.Text = m.Spy ? "Spy" : "Mercenary";
            _sideName.AddThemeColorOverride("font_color", SideRest);
            _swap.Text = m.Spy ? "Join the mercenaries" : "Join the spies";
            _swap.TooltipText = m.Spy ? "Moves you to the mercenaries and shows their loadout" : "Moves you to the spies and shows their loadout";
            _weaponCard = new LightGearCard("Weapon", () => Open(Category.Primary, 0), tile: false);
            if (m.Spy) _weaponCard.Still();
            _cards.AddChild(_weaponCard);
            if (m.Spy)
            {
                var cloak = new LightGearCard("Cloak", static () => { }, tile: false);
                cloak.Set("Also carried", "Cloak", m.CloakOff ? "Off in this match" : "Uses no slot", null, SideRest, SideLit);
                cloak.Still();
                _cards.AddChild(cloak);
            }

            for (int i = 0; i < _slotCards.Length; i++)
            {
                int slot = i;
                _slotCards[i] = new LightGearCard("Slot" + (i + 1), () => Open(Category.Gadget, slot), tile: false);
                if (i >= m.Slots) _slotCards[i].Still();
                _cards.AddChild(_slotCards[i]);
            }

            if (m.Slots == 0 && !m.Spy) _category = Category.Primary;
            _ruleLine!.Text = m.RuleText ?? GearMenuModel.MatchRule;
        }

        _lightSize = null;
        FitLight();
        ShowTiles();
        FocusCurrent();
    }

    private Color SideRest => _model?.Spy == true ? UiLight.Spy : UiLight.Merc;

    private Color SideLit => _model?.Spy == true ? UiLight.SpyLit : UiLight.MercLit;

    /// <summary>The draft in one line, to know whether something would be lost.</summary>
    private string Held() => _model is { } m ? m.ChosenWeapon + "|" + string.Join('|', m.Gadgets.Take(m.Slots)) : string.Empty;

    /// <summary>Chooses what the list is for and goes to what is carried there now.</summary>
    private void Open(Category category, int slot)
    {
        if (_model is not { } m || (category == Category.Gadget && slot >= m.Slots) || (category == Category.Primary && m.Spy)) return;
        bool list = category != _category;
        (_category, _slot) = (category, slot);
        if (list) ShowTiles();
        else RefreshLoadout();
        FocusCurrent();
    }

    private void FocusCurrent()
    {
        string current = CurrentSelection();
        Control? to = _tiles.FirstOrDefault(t => Same(t.Path, current)).Tile ?? _tiles.FirstOrDefault().Tile;
        (to ?? (_model is null ? (Control)FindChild("Cancel", true, false) : _save!)).GrabFocus();
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void ShowTiles()
    {
        foreach ((_, LightGearCard tile) in _tiles)
        {
            _grid!.RemoveChild(tile);
            tile.QueueFree();
        }

        _tiles.Clear();
        if (_model is not { } m) return;
        foreach (string path in _category == Category.Primary ? m.Weapons : m.Options)
        {
            var tile = new LightGearCard("Option" + (_tiles.Count + 1), () => Equip(path), tile: true);
            tile.FocusEntered += () => ShowItem(path);
            _tiles.Add((path, tile));
            _grid!.AddChild(tile);
            if (_lightSize is { } size) tile.Fit(size);
        }

        RefreshLoadout();
        ShowItem(CurrentSelection());
    }

    /// <summary>A press equips. A press on what is equipped already goes on to Save loadout.</summary>
    private void Equip(string path)
    {
        if (_model is not { } m || !m.IsAllowed(path)) return;
        if (Same(path, CurrentSelection()))
        {
            _save!.GrabFocus();
            return;
        }

        if (_category == Category.Primary) m.ChooseWeapon(path);
        else m.Choose(_slot, path);
        RefreshLoadout();
    }

    private void RefreshLoadout()
    {
        if (_model is not { } m) return;
        string weapon = m.Spy ? Loadouts.SpyWeapon.Path ?? string.Empty : m.ChosenWeapon;
        _weaponCard!.Set("Weapon", GearMenuModel.NameOf(weapon), WeaponInfo(weapon) is { } gun ? Rounds(gun) : string.Empty, Icon(weapon), SideRest, SideLit);
        _weaponCard.Mark(_category == Category.Primary ? LightEdge.Bottom : LightEdge.None);
        for (int i = 0; i < _slotCards.Length; i++)
        {
            string gadget = m.Gadgets[i];
            bool used = i < m.Slots;
            string note = used && m.Spy && i < 2 && Item(gadget) is { CanQuickLaunch: true } ? "Quick use " + (i + 1) : string.Empty;
            _slotCards[i].Set("Slot " + (i + 1), used ? GearMenuModel.NameOf(gadget) : "Not in this match", note, used ? Icon(gadget) : null, SideRest, SideLit, used);
            _slotCards[i].Mark(_category == Category.Gadget && i == _slot ? LightEdge.Bottom : LightEdge.None);
        }

        _choose!.Text = _tiles.Count == 0 ? "No equipment is available here." : _category == Category.Primary ? "Choose a weapon" : "Choose a gadget for Slot " + (_slot + 1);
        string current = CurrentSelection();
        foreach ((string path, LightGearCard tile) in _tiles)
        {
            bool allowed = m.IsAllowed(path);
            int slot = _category == Category.Gadget ? Array.FindIndex(m.Gadgets, 0, m.Slots, g => Same(g, path)) : -1;
            string note = !allowed ? Lock(m, path) : slot >= 0 ? "In slot " + (slot + 1) : _category == Category.Primary && WeaponInfo(path) is { } info ? Rounds(info) : string.Empty;
            tile.Set(string.Empty, GearMenuModel.NameOf(path), note, Icon(path), SideRest, SideLit, allowed);
            tile.Mark(Same(path, current) ? LightEdge.Bottom : LightEdge.None);
        }
    }

    private static string Lock(GearMenuModel m, string path) =>
        !m.Unrestricted && Math.Max(1, m.CurrentLevel) < m.RequiredLevel(path) ? "Level " + m.RequiredLevel(path) : "Off in this match";

    private static string Rounds(SWeaponDefense gun) => string.Create(CultureInfo.InvariantCulture, $"{gun.ClipMaxAmmo} rounds, {gun.MaxAmmo - gun.ClipMaxAmmo} in reserve");

    /// <summary>What the lit item is and does.</summary>
    private void ShowItem(string path)
    {
        if (_model is not { } m) return;
        _itemPicture!.Texture = Icon(path);
        _itemPicture.SelfModulate = SideRest;
        _itemName!.Text = GearMenuModel.NameOf(path);
        _itemWords!.Text = StockDescription(path) ?? Item(path)?.ItemDescription ?? string.Empty;
        bool allowed = path.Length == 0 || m.IsAllowed(path);
        _itemLock!.Visible = !allowed;
        _itemLock.Text = allowed ? string.Empty : Restriction(path);
        foreach (Node child in _facts!.GetChildren())
        {
            _facts.RemoveChild(child);
            child.QueueFree();
        }

        if (WeaponInfo(path) is { } weapon)
        {
            Fact("Rounds a minute", MathF.Round(60f / weapon.RateOfFire).ToString(CultureInfo.InvariantCulture));
            Fact("Sights", weapon.bCanSnipe ? "Scope" : "None");
            Damage(weapon);
            if (weapon is SWeaponDefense_Shotgun) Fact("Damage when all nine pellets hit", string.Empty);
        }
        else if (Item(path) is SGadget gadget) Fact("Uses", UsesOf(gadget, path));
        FitFacts();

        // What a standing spy loses, by distance.
        void Damage(SWeaponDefense gun)
        {
            int[] distances = [0, 10, 25, 50];
            string[][] hits = [.. distances.Select(d => DamageAt(gun, d).Split(" / "))];
            var table = new GridContainer { Name = "Damage", Columns = distances.Length + 1 };
            table.AddThemeConstantOverride("h_separation", 4);
            table.AddThemeConstantOverride("v_separation", 0);
            _facts!.AddChild(table);
            Line("Damage", distances.Select(d => d == 0 ? "Close" : d + " m"), UiLight.Dim, UiLight.Regular);
            Line("Head", hits.Select(h => h.Length == 2 ? h[0] : "–"), UiLight.Text, UiLight.Semi);
            Line("Body", hits.Select(h => h.Length == 2 ? h[1] : "–"), UiLight.Text, UiLight.Semi);

            void Line(string caption, IEnumerable<string> values, Color colour, Font? font)
            {
                Label name = UiLight.Label("Caption", caption, 17, UiLight.Dim);
                name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                table.AddChild(name);
                foreach (string value in values)
                {
                    Label cell = UiLight.Label("Value", value, 17, colour, font);
                    cell.HorizontalAlignment = HorizontalAlignment.Right;
                    cell.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    table.AddChild(cell);
                }
            }
        }

        void Fact(string caption, string value)
        {
            var row = new HBoxContainer { Name = "Fact" };
            row.AddThemeConstantOverride("separation", 10);
            row.AddChild(UiLight.Trimmed(UiLight.Label("Caption", caption, 17, UiLight.Dim)));
            row.AddChild(UiLight.Label("Value", value, 17, UiLight.Text, UiLight.Semi));
            _facts!.AddChild(row);
        }
    }

    // ---- layout and keys --------------------------------------------------------------------------------------------

    private void FitLight()
    {
        float width = LayoutSize.X, height = LayoutSize.Y;
        PlayRowSize size = width < 1240f || height < 700f ? PlayRowSize.Compact : width < 1500f || height < 840f ? PlayRowSize.Medium : PlayRowSize.Wide;
        if (_lightSize == size) return;
        _lightSize = size;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        float edge = UiLight.Edge(compact, LayoutSize), foot = compact ? 40f : 56f, gap = compact ? 12f : medium ? 20f : 34f;
        _lightMain!.OffsetLeft = edge;
        _lightMain.OffsetRight = -edge;
        _lightMain.OffsetTop = gap;
        _lightMain.OffsetBottom = -foot - gap;
        _lightMain.AddThemeConstantOverride("separation", compact ? 8 : medium ? 14 : 22);
        _lightFooter!.OffsetTop = -foot;
        _lightFooter.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, edge - 9f));
        _lightHead!.CustomMinimumSize = new Vector2(0f, compact ? 36f : 48f);
        _lightHeading!.AddThemeFontSizeOverride("font_size", compact ? 23 : medium ? 32 : 40);
        _sideName!.AddThemeFontSizeOverride("font_size", compact ? 17 : medium ? 22 : 26);
        _nobody!.AddThemeFontSizeOverride("font_size", compact ? 17 : 21);
        Size(_swap!, compact ? 36f : 48f, compact ? 10f : 20f, compact ? 15 : 17);
        _cards!.AddThemeConstantOverride("separation", compact ? 6 : 10);
        foreach (LightGearCard card in _cards.GetChildren().OfType<LightGearCard>().Concat(_tiles.Select(t => t.Tile))) card.Fit(size);
        _lightMiddle!.AddThemeConstantOverride("separation", compact ? 12 : 24);
        _lightLeft!.AddThemeConstantOverride("separation", compact ? 6 : 10);
        _choose!.AddThemeFontSizeOverride("font_size", compact ? 15 : 19);
        _grid!.Columns = compact ? 3 : 4;
        _grid.AddThemeConstantOverride("h_separation", compact ? 6 : 10);
        _grid.AddThemeConstantOverride("v_separation", compact ? 6 : 10);
        _panel!.CustomMinimumSize = new Vector2(compact ? 262f : medium ? 340f : 420f, 0f);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
            _panelMargin!.AddThemeConstantOverride(side, compact ? 12 : medium ? side is "margin_top" or "margin_bottom" ? 12 : 18 : 28);
        _panelColumn!.AddThemeConstantOverride("separation", compact ? 8 : 14);
        float picture = compact ? 48f : medium ? 58f : 104f;
        _itemPicture!.CustomMinimumSize = new Vector2(picture, picture);
        // Beside its name where the height is short: the figures of a weapon must fit without scrolling.
        _itemTop!.Vertical = size == PlayRowSize.Wide;
        _itemTop.AddThemeConstantOverride("separation", compact ? 8 : 14);
        _itemName!.AddThemeFontSizeOverride("font_size", compact ? 19 : medium ? 24 : 28);
        _itemWords!.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 15 : 18);
        _itemLock!.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 15 : 17);
        _ruleLine!.AddThemeFontSizeOverride("font_size", compact ? 13 : 15);
        foreach (Label words in new[] { _itemWords, _ruleLine }) words.AddThemeConstantOverride("line_spacing", -3);
        Size(_reset!, compact ? 42f : 58f, compact ? 12f : 22f, compact ? 15 : 18);
        Size(_save!, compact ? 42f : 58f, 8f, compact ? 17 : 21);
        FitFacts();

        static void Size(LightButton button, float tall, float padding, int font)
        {
            button.CustomMinimumSize = new Vector2(0f, tall);
            button.Padding = padding;
            button.AddThemeFontSizeOverride("font_size", font);
            button.Relight();
        }
    }

    private void FitFacts()
    {
        int font = _lightSize == PlayRowSize.Compact ? 14 : _lightSize == PlayRowSize.Medium ? 15 : 17;
        // On a small page the figures of a gun that is off leave no room for its description.
        _itemWords!.Visible = _itemWords.Text.Length > 0 && !(_lightSize == PlayRowSize.Compact && _itemLock!.Visible && _facts!.HasNode("Damage"));
        foreach (Label label in _facts!.FindChildren("*", nameof(Label), true, false).OfType<Label>()) label.AddThemeFontSizeOverride("font_size", font);
    }

    private void ProcessLight()
    {
        if (_waitingForTeam && TeamModelSource?.Invoke() is { } next && next.Spy != _model?.Spy)
        {
            _waitingForTeam = false;
            _model = next;
            StartSide();
        }

        FitLight();
        bool pad = _padInUse && SettingsStore.Current.Pad.Enabled;
        foreach ((Label cap, string keyboard, string padKey, Label? text) in _keys)
        {
            string key = pad ? padKey : keyboard;
            if (cap.Text != key && key.Length > 0) cap.Text = key;
            cap.Visible = key.Length > 0;
            if (text is not null) text.Visible = cap.Visible;
        }

        // A question that closes leaves nothing in use.
        if (GetViewport().GuiGetFocusOwner() is { } focus)
        {
            if (PageCanvas.IsAncestorOf(focus)) _lastFocus = focus;
        }
        else if (IsVisibleInTree() && !Asking)
        {
            if (_lastFocus is { } last && IsInstanceValid(last) && last.IsVisibleInTree()) last.GrabFocus();
            else FocusCurrent();
        }
    }

    private bool Asking => GetNodeOrNull("LeaveLoadout") is { } box && !box.IsQueuedForDeletion();

    private void LeaveLight()
    {
        if (Held() == _start)
        {
            Closed?.Invoke();
            return;
        }

        if (GetViewport().GuiGetFocusOwner() is { } focus && PageCanvas.IsAncestorOf(focus)) _lastFocus = focus;
        ConfirmBox.Open(this, new ConfirmBox
        {
            Name = "LeaveLoadout", Question = "Leave without saving your loadout?", YesCaption = "Leave", NoCaption = "Keep editing", Yes = () => Closed?.Invoke(),
        });
    }

    private void LightInput(InputEvent e)
    {
        _padInUse = LightTopBar.FromPad(e, _padInUse);
        if (!IsVisibleInTree() || IsQueuedForDeletion() || Asking || e is not InputEventKey { Pressed: true } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        // In a round leaving takes this page out of the tree at once. The key must not reach the In-Game Menu as well.
        Viewport view = GetViewport();
        switch (key.Keycode)
        {
            // Also in a round: the In-Game Menu would close the page without asking about changes.
            case Key.Escape when !key.Echo:
                LeaveLight();
                break;
            case Key.Tab when GetViewport().GuiGetFocusOwner() is { } focus && PageCanvas.IsAncestorOf(focus):
                UiLight.NextGroup(LightGroups(), focus, key.ShiftPressed).GrabFocus();
                break;
            case >= Key.Key1 and <= Key.Key4 when !key.Echo:
                Open(Category.Gadget, (int)(key.Keycode - Key.Key1));
                break;
            default:
                return;
        }

        view.SetInputAsHandled();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        string current = CurrentSelection();
        if ((_tiles.FirstOrDefault(t => Same(t.Path, current)).Tile ?? _tiles.FirstOrDefault().Tile) is { } tile) yield return (tile, [_grid!]);
        if (_model is not null) yield return (_save!, [_panelButtons!]);
        if (_swap!.Visible) yield return (_swap, [_lightHead!]);
        if (_model is { } m && _category == Category.Primary) yield return (_weaponCard!, [_cards!]);
        else if (_model is { Slots: > 0 }) yield return (_slotCards[_slot], [_cards!]);
        yield return ((Control)FindChild("Cancel", true, false), [_lightFooter!]);
    }
}
