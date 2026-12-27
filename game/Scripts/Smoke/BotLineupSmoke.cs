using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// Customize bots at each window size: opened from Create Session, a bot edited, all of them randomized, the question on
/// closing, saved and found again in the host's settings, then opened from the Lobby Room's settings. Checks that every
/// control can be reached with the arrow keys, which is how a controller moves.
/// </summary>
public sealed class BotLineupSmoke : SmokeTest
{
    public const string TestName = "bot-lineup";
    public override string Name => TestName;

    private static readonly Vector2I[] Sizes =
    [
        new(800, 600), new(1024, 768), new(1280, 720), new(1280, 800), new(1920, 1080), new(2560, 1440), new(3440, 1440), new(3840, 1080), new(3840, 2160),
    ];

    private static readonly string[] Steps = ["button", "open", "edited", "merc", "look", "random", "ask", "saved", "room"];

    private readonly List<string> _problems = new();
    private readonly LobbyLayoutSmoke.FixtureLobby _lobby = new() { BotLineup = BotLineup.Empty };
    private Control? _screen;
    private string _hostBots = string.Empty;
    private int _size, _step, _frames;

    private BotLineupPanel? Panel => _screen!.FindChild("BotLineup", true, false) as BotLineupPanel;

    public override SmokeResult Step(SmokeContext context)
    {
        if (_frames == 0)
        {
            if (_step == 0)
            {
                if (_size == 0) _hostBots = OnlineSettings.Current.HostBots;
                Resize(context.Tree, Sizes[_size]);
            }

            Enter(context.Tree, Steps[_step]);
        }

        if (++_frames < (Steps[_step] is "button" or "room" ? 24 : 14)) return SmokeResult.Running;
        _frames = 0;
        Vector2I size = Sizes[_size];
        string where = $"{Steps[_step]} {size.X}x{size.Y}";
        Node checkedNode = Panel is { } panel ? panel : _screen!;
        _problems.AddRange(LayoutCheck.BoundsProblems(checkedNode, size).Concat(LayoutCheck.Problems(checkedNode, size.X)).Select(p => where + ": " + p));
        Check(where);
        MenuPage.Shot(_screen!, $"bots-{Steps[_step]}-{size.X}x{size.Y}");
        if (++_step < Steps.Length) return SmokeResult.Running;
        _step = 0;
        if (++_size < Sizes.Length) return SmokeResult.Running;
        OnlineSettings.Current.HostBots = _hostBots;
        OnlineSettings.Current.Save();
        return _problems.Count == 0 ? SmokeResult.Pass($"{Steps.Length} Customize bots steps at {Sizes.Length} resolutions")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(20)));
    }

    private void Enter(SceneTree tree, string step)
    {
        switch (step)
        {
            case "button":
                OnlineSettings.Current.HostBots = string.Empty;
                HostScreen host = FrontEnd.ShowHost(tree);
                _screen = host;
                host.Model!.Load(host.Model.Setup with { Bots = BotFill.Custom, SpyBots = 3, MercBots = 4, MaxPlayers = 12 });
                host.BotsButton!.GrabFocus();
                break;
            case "open":
                Press("CustomizeBots");
                break;
            case "edited":
                Type("BotName", "Shadow?");
                Choose("BotSkill", 4);
                Choose("BotStyle", 2);
                ((CheckBox)Find("UsualGadgets")).ButtonPressed = false;
                break;
            case "merc":
                Press("Bot1_2");
                Choose("BotWeapon", 1);
                break;
            case "look":
                Find("BotLookBody").GrabFocus();
                Choose("BotLookBody", 3);
                break;
            case "random":
                Press("RandomizeAll");
                Press("Bot0_1");
                break;
            case "ask":
                Find("BotsSave").GrabFocus(); // In a text field the first Escape ends the typing.
                Panel!.GetViewport().PushInput(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true });
                break;
            case "saved":
                Press("No");
                Press("BotsSave");
                break;
            case "room":
                _lobby.BotLineup = BotLineup.FromText(OnlineSettings.Current.HostBots);
                LobbyRoomScreen room = new() { Session = _lobby };
                FrontEnd.Show(tree, room);
                _screen = room;
                Press("MatchSettings");
                Press("CustomizeBots");
                break;
        }
    }

    private void Check(string where)
    {
        void Expect(bool ok, string what)
        {
            if (!ok) _problems.Add(where + ": " + what);
        }

        BotLineup saved = BotLineup.FromText(OnlineSettings.Current.HostBots);
        switch (Steps[_step])
        {
            case "open":
                Expect(Panel!.Model.Slots.Count == 7, "the list should have the session's seven bots");
                Expect(_screen!.GetViewport().GuiGetFocusOwner()?.Name == "Bot0_1", "the first bot should have the focus");
                CheckReach(where);
                break;
            case "edited":
                Expect(Panel!.Model.Bot is { Name: "Shadow", Skill: OpenScct.Game.AI.AiSkill.Expert, Style: OpenScct.Game.AI.AiStyle.Aggressive, Gadgets.Count: 4 },
                    "the bot is not as edited: " + Panel.Model.Bot.ToText());
                Expect(!saved.Customized.Any(), "nothing may be kept before Save bots");
                CheckReach(where);
                break;
            case "merc":
                Expect(Panel!.Model.Bot is { Team: 1, Number: 2, Weapon.Length: > 0 }, "the merc has no weapon of its own");
                Expect(((LineEdit)Find("BotName")).Text.Length == 0, "the name field still shows the bot before");
                CheckReach(where);
                break;
            case "look":
                Expect(Panel!.Model.Bot.Look[CosmeticSlot.Body] is not null, "the armour is not worn");
                Expect(_screen!.GetViewport().GuiGetFocusOwner()?.Name == "BotLookBody", "the focus left the row");
                break;
            case "random":
                Expect(Panel!.Model.Lineup.Customized.Count == 7, "every bot should be random");
                break;
            case "ask":
                Expect(Panel is not null && Panel.FindChild("Yes", true, false) is Button, "Escape should ask before discarding");
                break;
            case "saved":
                Expect(Panel is null, "the page stayed open");
                Expect(saved.Customized.Count == 7, "the bots were not kept with the host's settings");
                Expect(_screen!.GetViewport().GuiGetFocusOwner()?.Name == "CustomizeBots", "the focus did not come back to the button");
                break;
            case "room":
                Expect(Panel is { } room && room.Model.Lineup.Equals(saved), "the Lobby Room shows other bots");
                Press("ResetAll");
                Press("BotsSave");
                Expect(!_lobby.BotLineup!.Customized.Any(), "the Lobby Room did not send the reset bots");
                break;
        }
    }

    /// <summary>Every control that takes the focus is reached from the first by the arrow keys.</summary>
    private void CheckReach(string where)
    {
        var seen = new HashSet<Control>();
        var open = new Queue<Control>();
        if (_screen!.GetViewport().GuiGetFocusOwner() is { } start) open.Enqueue(start);
        while (open.TryDequeue(out Control? at))
        {
            if (!seen.Add(at)) continue;
            foreach (Side side in new[] { Side.Bottom, Side.Right, Side.Top, Side.Left })
                if (at.FindValidFocusNeighbor(side) is { } next) open.Enqueue(next);
        }

        foreach (Control c in Panel!.FindChildren("*", nameof(Control), true, false).OfType<Control>())
            if (c is BaseButton or LineEdit && c.FocusMode == Control.FocusModeEnum.All && c.IsVisibleInTree() && c is not BaseButton { Disabled: true } && !seen.Contains(c))
                _problems.Add(where + ": the arrow keys do not reach " + c.Name);
        foreach (Control c in seen)
            if (!Panel.IsAncestorOf(c)) _problems.Add(where + ": the arrow keys leave the page for " + c.Name);
    }

    private Control Find(string name) => _screen!.FindChild(name, true, false) as Control
        ?? throw new InvalidOperationException("Missing control " + name);

    private void Press(string name) => Find(name).EmitSignal(BaseButton.SignalName.Pressed);

    private void Choose(string name, int index)
    {
        var choice = (OptionButton)Find(name);
        choice.Select(index);
        choice.EmitSignal(OptionButton.SignalName.ItemSelected, index);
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
