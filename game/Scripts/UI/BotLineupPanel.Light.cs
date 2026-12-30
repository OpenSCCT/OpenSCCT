using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Server.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// Customize bots in the "In the light" look (docs/MENUS.md): the session's bots at the left, the chosen one's settings in
/// the middle and the bot at the right. Enter on a bot shows it. A second Enter goes on to its settings.
/// </summary>
public partial class BotLineupPanel
{
    private readonly Dictionary<(byte, int), LightOptionRow> _lightRows = [];
    private (byte, int)[] _lightListed = [];
    private LightBotEditor? _light;
    private VBoxContainer? _lightList;
    private LightScroll? _lightScroll;
    private LightOptionRow? _profileRow;
    private LightButton? _keepProfile, _randomize, _reset;
    private readonly List<Label> _sideTitles = [];

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, "These bots are kept with your host settings and play on every map. Everyone sees their names and cosmetics." +
            (Note is null ? string.Empty : " " + Note));
        window.HeadButton("BotProfiles", "Bot profiles", OpenProfiles);
        window.HeadButton("RandomizeAll", "Randomize all", () => Model.RandomizeAll(_random));
        _light = new LightBotEditor(Model, "Name");
        _light.UnlockAction(window.HeadButton);
        window.HeadButton("ResetAll", "Reset all", Model.ResetAll).TooltipText = "Also resets the bots you set up for larger sessions.";
        window.FootButton("BotsCancel", "Cancel", RequestClose);
        window.FootButton("BotsSave", "Save bots", Save, main: true);

        var columns = new HBoxContainer { Name = "Columns", SizeFlagsVertical = SizeFlags.ExpandFill };
        window.Body.AddChild(columns);
        _lightList = new VBoxContainer { Name = "List", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightScroll = new LightScroll("ListScroll", _lightList);
        columns.AddChild(_lightScroll);
        columns.AddChild(_light);
        _profileRow = _light.Row("BotProfile", Profiles);
        _profileRow.TooltipText = "Sets this bot from one of your saved profiles.";
        _light.Top.AddChild(_profileRow);
        _keepProfile = _light.Action("SaveAsProfile", "Save as profile", OpenSaveProfile);
        _randomize = _light.Action("RandomizeBot", "Randomize", () => Model.Randomize(_random));
        _reset = _light.Action("ResetBot", "Reset", Model.Reset);

        window.Groups = () => [(_lightRows[Model.Selected], [_lightScroll]), .. _light.Groups()];
        window.Home = () => _lightRows[Model.Selected];
        window.Fitted = size =>
        {
            bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
            columns.AddThemeConstantOverride("separation", compact ? 10 : 20);
            _lightScroll.CustomMinimumSize = new Vector2(compact ? 182f : medium ? 300f : 340f, 0f);
            _lightList.AddThemeConstantOverride("separation", compact ? 3 : 5);
            _light.Fit(size);
            // The narrow window says "this bot" by where the buttons stand.
            _randomize.Text = compact ? "Randomize" : "Randomize this bot";
            _reset.Text = compact ? "Reset" : "Reset this bot";
            FitList();
        };
        Model.Changed += Refresh;
        Refresh();
        window.Refit();
        _lightRows[Model.Selected].GrabFocus();
    }

    protected override bool StepBack() => _light?.CloseChoices() ?? false;

    private void FitList()
    {
        bool compact = Window!.Compact;
        foreach (LightOptionRow row in _lightRows.Values) row.Fit(compact);
        foreach (Label title in _sideTitles) title.AddThemeFontSizeOverride("font_size", compact ? 17 : 22);
    }

    private LightOptions Profiles()
    {
        SavedBotProfile[] profiles = [.. BotProfileStore.Current.Of(Model.Selected.Team)];
        return new LightOptions("Your profiles", [.. profiles.Select(p => new LightOption(p.Title, About(p)))],
            Array.IndexOf(profiles, BotProfileStore.Current.Matching(Model.Bot)), i => Model.Apply(profiles[i]));
    }

    internal static string About(SavedBotProfile profile)
    {
        string about = BotEditModel.Describe(profile.Bot with { Name = string.Empty });
        return profile.Bot.Name.Length > 0 ? profile.Bot.Name + ", " + about.ToLowerInvariant() : about;
    }

    private void RefreshLight()
    {
        (byte, int)[] listed = [.. Model.Slots.Select(s => Model.InSession(s) ? s : (s.Team, 0))];
        if (!listed.SequenceEqual(_lightListed)) BuildLightList();
        _lightListed = listed;
        foreach (((byte Team, int Number) slot, LightOptionRow row) in _lightRows)
        {
            BotProfile bot = Model.Lineup[slot.Team, slot.Number];
            bool plays = Model.InSession(slot);
            row.Set(BotEditModel.NameOf(bot), string.Empty, plays ? BotEditModel.Describe(bot) : "Not in this session", quiet: !plays);
            if (!plays) row.TooltipText += "\nYou can prepare one bot for when the side has some.";
            row.Mark(slot == Model.Selected ? LightEdge.Left : LightEdge.None);
        }

        BotProfile chosen = Model.Bot;
        BotProfileLibrary library = BotProfileStore.Current;
        bool any = library.Of(chosen.Team).Any();
        _profileRow!.Set("Profile", library.Matching(chosen)?.Title ?? (!any ? "None saved for this side" : chosen.IsDefault ? "Choose a profile" : "Own settings"), quiet: !any);
        _profileRow.Disabled = !any;
        _profileRow.FocusMode = any ? FocusModeEnum.All : FocusModeEnum.None;
        _keepProfile!.Disabled = chosen.IsDefault;
        _keepProfile.TooltipText = chosen.IsDefault ? "Change something about this bot first." : "Keeps this bot under a name, for any session.";
        _light!.Standing = Model.InSession(Model.Selected) ? string.Empty : "Not in this session. You can prepare it for when the side has bots.";
        _light.Refresh();
    }

    private void BuildLightList()
    {
        bool focused = GetViewport().GuiGetFocusOwner() is { } owner && _lightList!.IsAncestorOf(owner);
        foreach (Node child in _lightList!.GetChildren())
        {
            _lightList.RemoveChild(child);
            child.QueueFree();
        }

        _lightRows.Clear();
        _sideTitles.Clear();
        foreach (var side in Model.Slots.GroupBy(s => s.Team))
        {
            int count = Model.Count(side.Key);
            var head = new HBoxContainer { Name = side.Key == 0 ? "SpyHeading" : "MercHeading" };
            Label title = UiLight.Trimmed(UiLight.Label("SideTitle", side.Key == 0 ? "Spies" : "Mercenaries", 22, side.Key == 0 ? UiLight.Spy : UiLight.Merc, UiLight.Bold));
            _sideTitles.Add(title);
            Label bots = UiLight.Label("SideCount", LobbyWords.Count(0, count) is { Length: > 0 } text ? text : "No bots", 15, UiLight.Note);
            bots.SizeFlagsVertical = SizeFlags.ShrinkEnd;
            head.AddChild(title);
            head.AddChild(bots);
            _lightList.AddChild(head);
            foreach ((byte Team, int Number) slot in side)
            {
                var row = new LightOptionRow($"Bot{slot.Team}_{slot.Number}", () =>
                {
                    if (slot == Model.Selected) _light!.FocusFirst();
                    else Model.Select(slot);
                });
                _lightRows[slot] = row;
                _lightList.AddChild(row);
            }
        }

        FitList();
        if (focused) _lightRows[Model.Selected].GrabFocus();
    }
}
