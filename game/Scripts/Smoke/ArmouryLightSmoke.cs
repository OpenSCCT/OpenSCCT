using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" Armoury from 800×600 to 4K: both sides, every slot, locked finishes, its settings and the page over
/// another one. Then the keys, wearing, the unlock on this PC and what the other progress keeps.
/// </summary>
public sealed class ArmouryLightSmoke : SmokeTest
{
    public const string TestName = "armoury-light";

    private const int SettleFrames = 8;

    private static readonly Vector2I[] Sizes =
    LightSizes.All;

    private static readonly string[] States = ["spy", "merc", "locked", "weapon", "settings", "offline", "over"];

    private readonly List<string> _problems = [];
    private int _state, _size, _frames, _stage;
    private Node? _over;
    private bool _closed;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SceneTree tree = context.Tree;
        _frames++;
        switch (_stage)
        {
            case 0:
                if (!AccountSettings.Isolated) return SmokeResult.Fail("this check needs isolated settings");
                AccountService.Get(tree).Update(Account());
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                if (_frames < SettleFrames) return SmokeResult.Running;
                CheckPage(tree, Page(tree), $"{Sizes[_size].X}x{Sizes[_size].Y} {States[_state]}: ", Sizes[_size]);
                MenuPage.Shot(tree.Root, $"armoury-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                // The open page follows the window from the largest size to the smallest.
                if (_frames == 1) Open(tree, "merc", Sizes[^1]);
                if (_frames == SettleFrames) Resize(tree, Sizes[0]);
                if (_frames < SettleFrames * 2) return SmokeResult.Running;
                CheckPage(tree, Page(tree), "made smaller: ", Sizes[0]);
                return Go(3);
            case 3:
                return Slots(tree);
            case 4:
                return Online(tree);
            default:
                return Offline(tree);
        }
    }

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        return SmokeResult.Running;
    }

    private SmokeResult Finish(SceneTree tree)
    {
        AccountService.Get(tree).SignOutLocally();
        ProgressSourceBar.Offline = true;
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, every slot, the keys, wearing and unlocking")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(14)));
    }

    private ArmouryScreen Page(SceneTree tree) => _over as ArmouryScreen ?? (ArmouryScreen)tree.CurrentScene!;

    private void Open(SceneTree tree, string state, Vector2I size)
    {
        Resize(tree, size);
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
        _over?.QueueFree();
        _over = null;
        _closed = false;
        ProgressSourceBar.Offline = state == "offline";
        ArmouryScreen page;
        if (state == "over")
        {
            MainMenu under = FrontEnd.ShowMainMenu(tree);
            page = new ArmouryScreen { Closed = () => _closed = true };
            under.AddChild(page);
            _over = page;
        }
        else page = FrontEnd.ShowArmoury(tree);

        if (state is "merc" or "weapon") Press(page, "Side_1");
        if (state == "weapon") Press(page, "SlotTabGunAr");
        if (state == "settings") Press(page, "ArmourySettings");
        if (state is "locked" or "offline") Tile(page, Progressing(state == "offline").Id).GrabFocus();
    }

    private void CheckPage(SceneTree tree, ArmouryScreen page, string where, Vector2I size)
    {
        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        Expect(tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus), where + "nothing on the page has the focus");
        foreach (string name in new[] { "Side_0", "Side_1", "SlotTabBody", "SlotTabLight", "ArmourySettings", "ItemName", "Back" }) Expect(Shown(page, name), where + "missing " + name);
        Expect(Shown(page, "TopBar") == (_over is null) && Shown(page, "Achievements") == (_over is null), where + "the ways to other pages show at the wrong time");
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Concat(LayoutCheck.Problems(page, size.X)).Select(p => where + p));
        var main = (Control)page.FindChild("ArmouryMain", true, false);
        Expect(main.GetCombinedMinimumSize().X <= main.Size.X + 1f && main.GetCombinedMinimumSize().Y <= main.Size.Y + 1f,
            where + $"the page needs {main.GetCombinedMinimumSize()} and has {main.Size}");
        Expect(((Control)page.FindChild("Preview", true, false)).Size.Y >= 180f, where + "the model has no room");
        _problems.AddRange(Cut(page).Select(p => where + p));
    }

    /// <summary>Words that are cut although the page has names it knows.</summary>
    private static IEnumerable<string> Cut(Node page)
    {
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree() && l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming))
        {
            float needs = label.GetThemeFont("font").GetStringSize(label.Text, HorizontalAlignment.Left, -1f, label.GetThemeFontSize("font_size")).X;
            if (needs > label.Size.X + 1f) yield return $"'{label.Text}' is cut";
        }

        foreach (LightButton button in page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>().Where(b => b.IsVisibleInTree() && b.Text.Length > 0))
        {
            float needs = button.GetThemeFont("font").GetStringSize(button.Text, HorizontalAlignment.Left, -1f, button.GetThemeFontSize("font_size")).X;
            if (needs > button.Size.X + 1f) yield return $"'{button.Text}' is cut";
        }
    }

    /// <summary>Every slot of both sides at three sizes: each finish has a picture, a name that fits and words that fit.</summary>
    private SmokeResult Slots(SceneTree tree)
    {
        Vector2I[] sizes = [Sizes[0], Sizes[2], Sizes[4]];
        if (_state >= sizes.Length)
        {
            _state = 0;
            return Go(4);
        }

        Vector2I size = sizes[_state];
        if (_frames == 1) Open(tree, "spy", size);
        if (_frames < SettleFrames) return SmokeResult.Running;
        ArmouryScreen page = Page(tree);
        int turn = _frames - SettleFrames;
        Button[] rows = [.. page.FindChildren("SlotTab*", nameof(Button), true, false).OfType<Button>().Where(b => !b.IsQueuedForDeletion())];
        bool merc = turn >= 1000;
        int at = (merc ? turn - 1000 : turn) / 30;
        if (at >= rows.Length)
        {
            if (merc)
            {
                _state++;
                return Go(3);
            }

            Press(page, "Side_1");
            _frames = SettleFrames + 999;
            return SmokeResult.Running;
        }

        int step = turn % 1000 % 30;
        if (step == 0) rows[at].EmitSignal(BaseButton.SignalName.Pressed);
        if (step != 29) return SmokeResult.Running;
        string where = $"{size.X}x{size.Y} {rows[at].Text}: ";
        LightCosmeticTile[] tiles = Tiles(page);
        bool free = CosmeticCatalog.For(CosmeticSide.Merc, CosmeticSlot.Headwear).Any(i => i.Name == tiles[^1].Title);
        Expect(tiles.Length > (free ? 1 : 5), where + "has no finishes");
        if (free) MenuPage.Shot(tree.Root, $"armoury-light-balaclava-{size.X}x{size.Y}");
        if (free) Expect(tiles.All(t => t.Picture is not null && t.Note is "Equipped" or "Unlocked"), where + "is not open to everyone");
        foreach (LightCosmeticTile tile in tiles)
        {
            Expect(tile.Picture is not null || tile.Name.ToString().EndsWith("_retail", StringComparison.Ordinal), where + tile.Title + " has no picture");
            tile.GrabFocus();
            var how = (Label)page.FindChild("ItemHow", true, false);
            Expect(((Label)page.FindChild("ItemName", true, false)).Text == tile.Title, where + tile.Title + " is not tried on");
            Expect(how.Text.Length > 0, where + tile.Title + " does not say how it is unlocked");
            _problems.AddRange(Cut(page).Select(p => where + p));
        }

        return SmokeResult.Running;
    }

    /// <summary>The account's look: keys, a locked finish that stays locked, an open one that is worn, visibility.</summary>
    private SmokeResult Online(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "spy", Sizes[4]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        ArmouryScreen page = Page(tree);
        string open = CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Body).First().Id, locked = Progressing(false).Id;
        Expect(tree.Root.GuiGetFocusOwner()?.Name == "ItemBody_retail", "the page did not open on what is worn");
        Press(tree, Key.Right);
        Expect(tree.Root.GuiGetFocusOwner() == Tile(page, open), "Right did not reach the next finish");
        Expect(SettingsStore.Current.CosmeticsSpy.Length == 0, "looking at a finish put it on");
        Press(tree, Key.Enter);
        Expect(SettingsStore.Current.CosmeticsSpy.SequenceEqual([open]), "Enter did not put the finish on");
        Expect(Tile(page, open).Note == "Equipped" && Tile(page, open).HasFocus() && Lit(page) == 1, "the finish does not say it is worn");
        Tile(page, locked).GrabFocus();
        Expect(Tile(page, locked).Note == "12 of 50" && Shown(page, "ItemCount"), "a locked finish does not show its progress: " + Tile(page, locked).Note);
        Press(tree, Key.Enter);
        Expect(SettingsStore.Current.CosmeticsSpy.SequenceEqual([open]), "a locked finish was put on");

        // Tab goes round the groups and comes back.
        Tile(page, open).GrabFocus();
        var visited = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            Press(tree, Key.Tab);
            visited.Add(tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing");
        }

        Expect(visited.SequenceEqual(["Side_0", "SlotTabBody", "ArmourySettings", "Back", "Armoury", "Item" + open.Replace('.', '_')]), "Tab went " + string.Join(", ", visited));

        Press(page, "ArmourySettings");
        Expect(tree.Root.GuiGetFocusOwner()?.Name == "Source_0", "the settings did not take the focus");
        Expect(!Shown(page, "UnlockAll"), "the account’s finishes can all be unlocked");
        Press(page, "ShowMine");
        Expect(SettingsStore.Current.CosmeticsHideMine, "hiding the own cosmetics was not saved");
        Press(page, "ShowMine");
        Expect(!SettingsStore.Current.CosmeticsHideMine, "showing the own cosmetics was not saved");
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene == page && !Shown(page, "Source") && tree.Root.GuiGetFocusOwner()?.Name == "ArmourySettings", "Escape did not go back to the finishes");
        MenuPage.Shot(tree.Root, "armoury-light-worn");
        return Go(5);
    }

    /// <summary>This PC's own look: a press unlocks, the question unlocks the rest, and the account's look stays.</summary>
    private SmokeResult Offline(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "offline", Sizes[4]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        if (_frames == SettleFrames)
        {
            string[] account = [.. SettingsStore.Current.CosmeticsSpy];
            ArmouryScreen page = Page(tree);
            CosmeticItem locked = Progressing(true);
            Tile(page, locked.Id).GrabFocus();
            Press(tree, Key.Enter);
            Expect(OfflineProgressStore.Current.FreeUnlocks.Count == 1 && ReferenceEquals(OfflineProgressStore.OwnLook(CosmeticSide.Spy)[CosmeticSlot.Body], locked), "a press did not unlock and wear the finish");
            Expect(Tile(page, locked.Id).HasFocus(), "the unlocked finish lost the focus");
            Press(page, "ArmourySettings");
            Press(page, "UnlockAll");
            Expect(page.FindChild("Yes", true, false) is Button, "nothing asks before everything is unlocked");
            Expect(SettingsStore.Current.CosmeticsSpy.SequenceEqual(account), "the account’s look changed");
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 2)
        {
            Expect(Lit(Page(tree)) == 1, "the question does not have the only lit item");
            MenuPage.Shot(tree.Root, "armoury-light-question");
            Press(Page(tree), "Yes");
        }

        if (_frames == SettleFrames * 3)
        {
            ArmouryScreen page = Page(tree);
            Expect(OfflineProgressStore.Current.Unlocked().Count >= CosmeticCatalog.All.Count - 100, "not everything was unlocked");
            Expect(page.FindChild("UnlockAll", true, false) is Button { Disabled: true }, "Unlock all is still offered");
            OwnColours(page);
            Press(page, "Side_0");
            Press(page, "SlotTab" + CosmeticSlot.Body);
            Tile(page, "spy.body.own").GrabFocus();
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 4 && _over is null)
        {
            Press(tree, Key.Tab);
            Expect(tree.Root.GuiGetFocusOwner() == Picker(Page(tree)), "Tab does not reach the colour button");
            MenuPage.Shot(tree.Root, "armoury-light-own-colour");
            Picker(Page(tree)).GetPopup().PopupCentered();
        }

        if (_frames == SettleFrames * 5 && _over is null)
        {
            ArmouryScreen page = Page(tree);
            MenuPage.Shot(tree.Root, "armoury-light-own-colour-picker");
            Picker(page).GetPopup().Hide();
            Press(page, "ArmourySettings");
            Expect(tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus) && focus.IsVisibleInTree(), "the question took the focus with it");
            Press(tree, Key.Escape);
            Press(tree, Key.Escape);
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 6) return SmokeResult.Running;
        if (_over is null)
        {
            Expect(tree.CurrentScene is MainMenu, "Escape did not go back to the main menu");
            Open(tree, "over", Sizes[4]);
            _frames = SettleFrames * 5;
            return SmokeResult.Running;
        }

        // Over another page, Escape closes the Armoury and Q stays on it.
        Press(tree, Key.Q);
        Expect(tree.CurrentScene is MainMenu && !_closed, "Q left the page below");
        Press(tree, Key.Escape);
        Expect(_closed && tree.CurrentScene is MainMenu, "Escape did not close the page over another one");
        return Finish(tree);
    }

    /// <summary>A picked colour is tried on, worn once the picker closes and still there after another finish.</summary>
    private void OwnColours(ArmouryScreen page)
    {
        foreach ((int side, CosmeticSlot slot, uint picked, uint worn) in new[]
        {
            (0, CosmeticSlot.Body, 0x33CC66u, 0x33CC66u), (0, CosmeticSlot.Light, 0x800040u, 0xFF0080u), (0, CosmeticSlot.Laser, 0u, 0xFFFFFFu),
            (1, CosmeticSlot.Body, 0xD040E0u, 0xD040E0u), (1, CosmeticSlot.Light, 0x40E0D0u, 0x49FFEDu),
        })
        {
            Press(page, "Side_" + side);
            Press(page, "SlotTab" + slot);
            var of = (CosmeticSide)side;
            CosmeticItem own = OwnColour.ItemOf(of, slot)!;
            Tile(page, own.Id).GrabFocus();
            ColorPickerButton picker = Picker(page);
            Expect(picker.IsVisibleInTree(), own.Id + " has no colour to pick");
            CosmeticItem? before = OfflineProgressStore.OwnLook(of)[slot];
            picker.EmitSignal(ColorPickerButton.SignalName.ColorChanged, Color.Color8((byte)(picked >> 16), (byte)(picked >> 8), (byte)picked));
            Expect(OfflineProgressStore.OwnLook(of)[slot] == before, own.Id + " was worn before the picker closed");
            picker.EmitSignal(ColorPickerButton.SignalName.PopupClosed);
            Expect(OfflineProgressStore.OwnLook(of)[slot] is { Own: true } now && now.Rgb == worn, $"{own.Id} is {OfflineProgressStore.OwnLook(of)[slot]?.Id}");
            Press(page, "Item" + slot + "_retail");
            Expect(OfflineProgressStore.OwnLook(of)[slot] is null, own.Id + " did not come off");
            Press(page, "Item" + own.Id.Replace('.', '_'));
            Expect(OfflineProgressStore.OwnLook(of)[slot]?.Rgb == worn, own.Id + " forgot its colour");
        }

        CosmeticLook spy = OfflineProgressStore.OwnLook(CosmeticSide.Spy);
        Expect(spy[CosmeticSlot.Body]?.Rgb == 0x33CC66 && spy[CosmeticSlot.Light]?.Rgb == 0xFF0080, "one own colour changed another");
    }

    private static ColorPickerButton Picker(ArmouryScreen page) => (ColorPickerButton)page.FindChild("OwnColour", true, false);

    /// <summary>An account with a few suits and one achievement part of the way.</summary>
    private static AccountInfo Account() => new()
    {
        Id = 1,
        Name = "Kestrel",
        Unlocked = [.. CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Body).Take(4).Select(i => i.Id), .. CosmeticCatalog.For(CosmeticSide.Merc, CosmeticSlot.GunAr).Take(2).Select(i => i.Id)],
        Achievements =
        [
            new AchievementInfo { Id = "smoke", Title = "Long night", Description = "Finish 50 rounds as a spy.", Current = 12, Target = 50, Rewards = [Progressing(false).Id] },
        ],
    };

    private static CosmeticItem Progressing(bool offline) => CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Body).ElementAt(offline ? 0 : 5);

    private static LightCosmeticTile[] Tiles(ArmouryScreen page) =>
        [.. page.FindChildren("Item*", nameof(Button), true, false).OfType<LightCosmeticTile>().Where(t => !t.IsQueuedForDeletion())];

    private static LightCosmeticTile Tile(ArmouryScreen page, string id) => Tiles(page).First(t => t.Name == "Item" + id.Replace('.', '_'));

    private static void Press(Node page, string name) => ((Button)page.FindChild(name, true, false)).EmitSignal(BaseButton.SignalName.Pressed);

    private static bool Shown(Node page, string name) => page.FindChild(name, true, false) is Control c && c.IsVisibleInTree();

    private static int Lit(Node page) => page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>()
        .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper);

    private static void Press(SceneTree tree, Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down };
            tree.Root.PushInput(e);
        }
    }

    private static void Resize(SceneTree tree, Vector2I size)
    {
        if (DisplayServer.GetName() != "headless")
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            DisplayServer.WindowSetSize(size);
        }

        tree.Root.Size = size;
    }

    private void Expect(bool holds, string problem)
    {
        if (!holds) _problems.Add(problem);
    }
}
