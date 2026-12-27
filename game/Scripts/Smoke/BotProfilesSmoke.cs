using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Game.AI;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// Bot profiles at three window sizes: from the main menu a profile is made, shared as a code and a file, others are
/// imported, one is deleted and the library is saved. Then Customize bots uses a profile whose gun the session leaves
/// out, saves a bot as a profile and takes one from the library page, and the Lobby Room's list follows the people who
/// join while it is open. Every page is checked for its bounds and for the arrow keys. The clipboard is the smoke's own.
/// </summary>
public sealed class BotProfilesSmoke : SmokeTest
{
    public const string TestName = "bot-profiles";
    public override string Name => TestName;

    private const string AddedGun = "Svm.AK47";
    private static readonly Vector2I[] Sizes = [new(800, 600), new(1280, 720), new(1920, 1080)];

    private static readonly string[] Steps =
    [
        "menu", "open", "edit", "share", "shared", "import", "refused", "imported", "delete", "saved", "lineup", "applied", "saveas", "kept", "library",
        "used", "room", "joined",
    ];

    private readonly List<string> _problems = new();
    private readonly string _file = Path.Combine(Path.GetTempPath(), "svm-bot-profiles-" + Guid.NewGuid().ToString("N") + "." + BotProfileCode.FileExtension);
    private Action<string>? _copy;
    private Func<string>? _paste;
    private LobbyLayoutSmoke.FixtureLobby _lobby = new();
    private Control? _screen;
    private string _clipboard = string.Empty;
    private int _size, _step, _frames;

    private BotDialog? Page => _screen!.FindChildren("*", nameof(Control), true, false).OfType<BotDialog>().LastOrDefault(d => !d.IsQueuedForDeletion());

    public override SmokeResult Step(SmokeContext context)
    {
        if (_copy is null)
        {
            if (!SettingsStore.Isolated) return SmokeResult.Fail(TestName + " requires isolated smoke settings");
            (_copy, _paste) = (BotShareDialog.Copy, BotShareDialog.Paste);
            BotShareDialog.Copy = text => _clipboard = text;
            BotShareDialog.Paste = () => _clipboard;
        }

        if (_frames == 0)
        {
            if (_step == 0) Resize(context.Tree, Sizes[_size]);
            Enter(context.Tree, Steps[_step]);
        }

        if (++_frames < (Steps[_step] is "menu" or "lineup" or "room" ? 24 : 14)) return SmokeResult.Running;
        _frames = 0;
        Vector2I size = Sizes[_size];
        string where = $"{Steps[_step]} {size.X}x{size.Y}";
        Node seen = Page is { } page ? page : _screen!;
        _problems.AddRange(LayoutCheck.BoundsProblems(seen, size).Concat(LayoutCheck.Problems(seen, size.X)).Select(p => where + ": " + p));
        Control? top = Page?.GetChildren().OfType<ConfirmBox>().FirstOrDefault() ?? (Control?)Page;
        if (top is not null) _problems.AddRange(MenuReach.Problems(top).Select(p => where + ": " + p));
        MenuPage.Shot(_screen!, $"profiles-{_step + 1:00}-{Steps[_step]}-{size.X}x{size.Y}");
        Check(where);
        if (++_step < Steps.Length) return SmokeResult.Running;
        _step = 0;
        if (++_size < Sizes.Length) return SmokeResult.Running;
        (BotShareDialog.Copy, BotShareDialog.Paste) = (_copy, _paste!);
        File.Delete(_file);
        return _problems.Count == 0 ? SmokeResult.Pass($"{Steps.Length} Bot profiles steps at {Sizes.Length} resolutions")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(20)));
    }

    private void Enter(SceneTree tree, string step)
    {
        switch (step)
        {
            case "menu":
                BotProfileStore.Save(BotProfileLibrary.Examples);
                _clipboard = string.Empty;
                _screen = FrontEnd.ShowMainMenu(tree);
                break;
            case "open":
                Find("BotProfiles").GrabFocus();
                Press("BotProfiles");
                break;
            case "edit":
                Press("NewMerc");
                Type("ProfileName", "Rifleman?");
                Type("BotName", "Slate");
                Choose("BotSkill", 3);
                var gun = (OptionButton)Find("BotWeapon");
                Choose("BotWeapon", Enumerable.Range(0, gun.ItemCount).First(i => gun.GetItemText(i) == GearMenuModel.NameOf(AddedGun)));
                break;
            case "share":
                Press("ShareProfiles");
                break;
            case "shared":
                Press("ShareCopy");
                Press("ShareAll");
                ((BotShareDialog)Page!).WriteFile(_file);
                break;
            case "import":
                Press("ShareClose");
                // A friend's: one that is here already, one that takes a name, one that is new.
                _clipboard = "my bots " + BotProfileCode.Encode([BotProfileLibrary.Examples.Find("Shadow")!,
                    new("Runner", new BotProfile(0, 1) { Name = "Quill" }), new("Watchman", new BotProfile(1, 1) { Style = AiStyle.Support })]);
                Press("ImportProfiles");
                break;
            case "refused":
                Type("ImportCode", _clipboard[..^1]);
                break;
            case "imported":
                ((BotImportDialog)Page!).ReadFile(_file);
                Press("ImportPaste");
                Press("ImportAdd");
                break;
            case "delete":
                Press("DeleteProfile");
                break;
            case "saved":
                Press("Yes");
                Press("ProfilesSave");
                break;
            case "lineup":
                OnlineSettings.Current.HostBots = BotLineup.Empty.With(new BotProfile(1, 1) { Name = "First" }).With(new BotProfile(1, 2) { Name = "Second" }).ToText();
                HostScreen host = FrontEnd.ShowHost(tree);
                _screen = host;
                host.Model!.Load(host.Model.Setup with { Bots = BotFill.Custom, SpyBots = 0, MercBots = 1, MaxPlayers = 4, Rifles = false });
                Press("CustomizeBots");
                Press("Bot1_1");
                break;
            case "applied":
                ChooseText("BotProfile", "Rifleman");
                break;
            case "saveas":
                Type("BotName", "Marlin");
                Find("BotSkill").GrabFocus();
                Press("SaveAsProfile");
                break;
            case "kept":
                Press("SaveProfileOk");
                break;
            case "library":
                Press("BotProfiles");
                break;
            case "used":
                _screen!.FindChildren("Profile*", nameof(Button), true, false).OfType<Button>()
                    .First(b => b.Text.StartsWith("Breacher", StringComparison.Ordinal)).EmitSignal(BaseButton.SignalName.Pressed);
                Press("UseProfile");
                break;
            case "room":
                Press("BotsSave");
                _lobby = new() { BotLineup = BotLineup.FromText(OnlineSettings.Current.HostBots) };
                _lobby.Setup = _lobby.Setup with { Bots = BotFill.Fill, MaxPlayers = 6 };
                LobbyRoomScreen room = new() { Session = _lobby };
                FrontEnd.Show(tree, room);
                _screen = room;
                Press("MatchSettings");
                Press("CustomizeBots");
                Press("Bot1_2");
                break;
            case "joined":
                _lobby.AddRemotePlayer();
                break;
        }
    }

    private void Check(string where)
    {
        void Expect(bool ok, string what)
        {
            if (!ok) _problems.Add(where + ": " + what);
        }

        BotProfileLibrary saved = BotProfileStore.Current;
        BotLibraryModel? library = (_screen!.FindChild("BotLibrary", true, false) as BotLibraryPanel)?.Model;
        BotLineupModel? lineup = (_screen.FindChild("BotLineup", true, false) as BotLineupPanel)?.Model;
        string? focus = _screen.GetViewport().GuiGetFocusOwner()?.Name;
        switch (Steps[_step])
        {
            case "open":
                Expect(library!.Library.Profiles.Count == 4 && focus == "Profile0", "the examples should be listed with the first in focus, not " + focus);
                Expect(!((Control)Find("UseProfile")).Visible, "there is no bot to use a profile for");
                break;
            case "edit":
                Expect(library!.Selected is { Title: "Rifleman", Bot: { Team: 1, Name: "Slate", Skill: AiSkill.Hard, Weapon: AddedGun } }, "the profile is not as edited");
                Expect(((Control)Find("KitReplaced")).Visible, "nothing says that the gun depends on the host");
                Expect(saved.Profiles.Count == 4, "nothing may be kept before Save profiles");
                break;
            case "shared":
                Expect(BotProfileCode.Decode(_clipboard).Profiles.SequenceEqual([library!.Selected!]), "the copied code is not the selected profile");
                Expect(BotProfileCode.Decode(File.ReadAllText(_file)).Profiles.SequenceEqual(library.Library.Profiles), "the file does not have every profile");
                break;
            case "import":
                Expect(((LineEdit)Find("ImportCode")).Text == _clipboard && focus == "ImportAdd", "the code on the clipboard should be ready to add");
                break;
            case "refused":
                Expect(((Button)Find("ImportAdd")).Disabled, "a cut code can be added");
                break;
            case "imported":
                Expect(library!.Library.Profiles.Count == 7 && library.Selected?.Title == "Runner 2", "the import went wrong: " +
                    string.Join(", ", library.Library.Profiles.Select(p => p.Title)));
                break;
            case "delete":
                Expect(library!.Library.Profiles.Count == 7, "deleting should ask first");
                break;
            case "saved":
                Expect(library is null, "the page stayed open");
                Expect(saved.Profiles.Count == 6 && saved.Find("Runner 2") is null && saved.Find("Rifleman") is not null, "the library was not saved");
                Expect(focus == "BotProfiles", "the focus did not come back to the menu's button");
                break;
            case "lineup":
                Expect(lineup!.Slots.Count == 2 && lineup.Bot.Name == "First", "a session with one merc bot should list one");
                break;
            case "applied":
                Expect(lineup!.Bot is { Number: 1, Name: "Slate", Weapon: AddedGun }, "the profile was not applied");
                Expect(((Label)Find("KitReplaced")).Text.Contains("off in this session", StringComparison.Ordinal), "nothing says that the gun is off");
                Expect(lineup.Lineup[1, 2].Name == "Second", "another bot changed");
                break;
            case "kept":
                Expect(saved.Find("Marlin")?.Bot is { Name: "Marlin", Weapon: AddedGun }, "the bot was not saved as a profile");
                Expect(((OptionButton)Find("BotProfile")).Text == "Marlin", "the row does not show the bot's profile");
                break;
            case "library":
                Expect(((Button)Find("UseProfile")).Text == "Use for Marlin", "the page does not offer the profile to the bot");
                break;
            case "used":
                Expect(library is null && lineup!.Bot == saved.Find("Breacher")!.For(1), "the profile was not used");
                break;
            case "room":
                Expect(lineup!.Count(0) == 2 && lineup.Count(1) == 2 && lineup.Bot.Name == "Second", "the lobby should have two bots a side");
                break;
            case "joined":
                Expect(lineup!.Count(1) == 1 && lineup.Selected == (1, 1) && _screen.FindChild("Bot1_2", true, false) is null, "the list did not follow the player who joined");
                Expect(lineup.Lineup[1, 2].Name == "Second", "the bot that left lost its settings");
                Expect(focus is not null, "the focus was lost");
                break;
        }
    }

    /// <summary>In the page on top: a page under it may have a control of the same name.</summary>
    private Control Find(string name) => (Page?.FindChild(name, true, false) ?? _screen!.FindChild(name, true, false)) as Control
        ?? throw new InvalidOperationException("Missing control " + name);

    private void Press(string name) => Find(name).EmitSignal(BaseButton.SignalName.Pressed);

    private void Choose(string name, int index)
    {
        var choice = (OptionButton)Find(name);
        choice.Select(index);
        choice.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }

    private void ChooseText(string name, string text)
    {
        var choice = (OptionButton)Find(name);
        Choose(name, Enumerable.Range(0, choice.ItemCount).First(i => choice.GetItemText(i) == text));
    }

    private void Type(string name, string text)
    {
        var edit = (LineEdit)Find(name);
        edit.GrabFocus();
        edit.Text = text;
        edit.EmitSignal(LineEdit.SignalName.TextChanged, text);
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
}
