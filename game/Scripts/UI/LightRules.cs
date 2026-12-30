using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The rows that change a session's rules, for the "In the light" Create a session page and the lobby's Match rules. The
/// page places them, <see cref="Refresh"/> writes the values. The rules themselves are <see cref="CreateSessionModel"/>.
/// </summary>
internal sealed class LightRules(CreateSessionModel model)
{
    private readonly Dictionary<SessionRow, LightStepper> _steppers = [];
    private readonly Dictionary<SessionRow, LightValueRow> _switches = [];
    private readonly List<Label> _captions = [], _sections = [], _notes = [];
    private LightChoices? _modes, _places;
    private Label? _voiceNote, _playlistNote;
    private LightValueRow? _keepRules, _playlist;

    /// <summary>The rows most sessions need, under the choices.</summary>
    public static IReadOnlyList<SessionRow> Numbers { get; } =
        [SessionRow.MaxPlayers, SessionRow.BotsPerSide, SessionRow.SpyBots, SessionRow.MercBots, SessionRow.TimeLimit];

    public LightChoices Modes => _modes!;

    public LightChoices Places => _places!;

    public LightValueRow? Alternate { get; private set; }

    /// <summary>The session can keep the host's rules and play a playlist. A dedicated server has its own way from map to map.</summary>
    public bool HasPlan { get; set; } = true;

    public LightStepper this[SessionRow row] => _steppers[row];

    public LightValueRow Row(SessionRow row) => _switches[row];

    // ---- the parts --------------------------------------------------------------------------------------------------

    public LightChoices Choices(Container to, string name, string caption, Action<int> chosen)
    {
        Label label = UiLight.Label(name + "Caption", caption, 16, UiLight.Dim);
        _captions.Add(label);
        to.AddChild(label);
        var choices = new LightChoices(name, chosen);
        to.AddChild(choices);
        return choices;
    }

    public void AddModes(Container to) => _modes = Choices(to, "Mode", "Mode", at => model.SelectMode(ModeList()[at]));

    public void AddPlaces(Container to)
    {
        _places = Choices(to, "Places", "Empty player slots", ChoosePlaces);
        foreach (SessionRow row in Numbers) to.AddChild(Stepper(row));
    }

    public LightStepper Stepper(SessionRow row)
    {
        var stepper = new LightStepper(row.ToString(), by => model.Step(row, by));
        _steppers[row] = stepper;
        return stepper;
    }

    public LightValueRow Switch(SessionRow row)
    {
        var button = new LightValueRow(row.ToString(), () => model.Step(row, 1));
        _switches[row] = button;
        return button;
    }

    public static LightValueRow Open(string name, string caption, Action pressed)
    {
        var row = new LightValueRow(name, pressed);
        row.Set(caption, "Open");
        return row;
    }

    public static VBoxContainer Column(string name)
    {
        var column = new VBoxContainer { Name = name, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 6);
        return column;
    }

    public void Section(Container column, string text)
    {
        Label label = UiLight.Label("Section", text, 20, UiLight.Text, UiLight.Bold);
        _sections.Add(label);
        column.AddChild(label);
    }

    public Label Note(string name)
    {
        Label note = UiLight.Label(name, string.Empty, 15, UiLight.Dim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _notes.Add(note);
        return note;
    }

    /// <summary>The rounds, what comes between matches and the voice chat.</summary>
    public VBoxContainer RoundColumn(Action openAlternate, Action openPlaylist)
    {
        VBoxContainer rules = Column("RulesColumn");
        Section(rules, "Round");
        foreach (SessionRow row in new[] { SessionRow.SpyLives, SessionRow.MercLives, SessionRow.Respawn, SessionRow.ActiveDisks, SessionRow.DisksToTake })
            rules.AddChild(Stepper(row));
        rules.AddChild(Switch(SessionRow.Practice));
        rules.AddChild(Switch(SessionRow.Alternate));
        Alternate = Open("AlternateMode", "Set alternate rules", openAlternate);
        rules.AddChild(Alternate);
        Section(rules, "Between matches");
        _keepRules = new LightValueRow("KeepRules", () => model.SetKeepRules(!model.Plan.KeepRules))
        {
            TooltipText = "On: another map or mode keeps the rules you set.\nOff: every map brings its own rules.",
        };
        rules.AddChild(_keepRules);
        rules.AddChild(Switch(SessionRow.Revenge));
        rules.AddChild(Stepper(SessionRow.GamesInARow));
        rules.AddChild(Switch(SessionRow.RandomMap));
        _playlist = new LightValueRow("MapPlaylist", openPlaylist);
        rules.AddChild(_playlist);
        _playlistNote = Note("PlaylistNote");
        _playlistNote.Text = "The playlist chooses the next map. Random map next turns it off.";
        rules.AddChild(_playlistNote);
        rules.AddChild(Switch(SessionRow.AutoBalance));
        Section(rules, "Voice");
        rules.AddChild(Switch(SessionRow.VoiceChat));
        _voiceNote = Note("VoiceHint");
        rules.AddChild(_voiceNote);
        rules.AddChild(Switch(SessionRow.VoiceInLobby));
        return rules;
    }

    // ---- values -----------------------------------------------------------------------------------------------------

    /// <summary>The map's modes in the order every map shows them, Story first.</summary>
    public EGameMode[] ModeList() => [.. model.Modes.OrderBy(m => MapCatalog.MenuModes.Contains(m) ? MapCatalog.MenuModes.ToList().IndexOf(m) : int.MaxValue)];

    private void ChoosePlaces(int at)
    {
        LobbySetup s = model.Setup;
        BotFill bots = at switch
        {
            0 => BotFill.Fill,
            1 => BotFill.Off,
            _ => s.Bots is BotFill.PerSide or BotFill.Custom ? s.Bots : BotFill.Custom,
        };
        // Exact teams start with somebody in them.
        bool nobody = bots == BotFill.Custom && s is { SpyBots: 0, MercBots: 0 };
        model.Load(s with { Bots = bots, SpyBots = nobody ? 1 : s.SpyBots, MercBots = nobody ? 1 : s.MercBots });
    }

    public static string Caption(CreateSessionModel model, SessionRow row) => row switch
    {
        SessionRow.MaxPlayers => "Player slots",
        SessionRow.TimeLimit => "Minutes",
        SessionRow.BotsPerSide => model.Setup.Mode == EGameMode.GM_MercDeathMatch ? "Bot pairs" : "Bots on each side",
        SessionRow.SpyLives => model.Setup.Mode == EGameMode.GM_MercDeathMatch ? "Kills to win" : "Spy lives",
        SessionRow.MercLives => "Mercenary lives",
        SessionRow.Respawn => "Seconds to respawn",
        SessionRow.ActiveDisks => "Disks on the map",
        SessionRow.DisksToTake => "Disks to take",
        SessionRow.GamesInARow => "Matches in a row",
        SessionRow.Revenge => "Return match, sides swapped",
        SessionRow.RandomMap => "Random map next",
        SessionRow.AutoBalance => "Balance the sides",
        SessionRow.VoiceChat => "Voice chat",
        SessionRow.VoiceInLobby => "Voice in the lobby",
        SessionRow.Practice => "Practice: endless lives, no stats",
        SessionRow.Alternate => "Alternate rules",
        SessionRow.BotSkill => "Bot skill",
        _ => model.Caption(row),
    };

    public static string Value(CreateSessionModel model, SessionRow row) => CreateSessionModel.IsCheck(row) ? OnOff(model.Checked(row))
        : model.Text(row) is var text && text == CreateSessionModel.InfiniteText ? "No limit" : text;

    public static string OnOff(bool on) => on ? "On" : "Off";

    public void Refresh()
    {
        EGameMode[] modes = ModeList();
        _modes?.Set([.. modes.Select(LobbySetup.ModeName)], Array.IndexOf(modes, model.Setup.Mode));
        _places?.Set(["Fill with bots", "Leave open", "Set teams"], model.Setup.Bots switch { BotFill.Fill => 0, BotFill.Off => 1, _ => 2 });
        foreach ((SessionRow row, LightStepper stepper) in _steppers)
        {
            stepper.Visible = model.Visible(row);
            stepper.Set(Caption(model, row), Value(model, row));
        }

        foreach ((SessionRow row, LightValueRow button) in _switches)
        {
            button.Visible = model.Visible(row);
            button.Set(Caption(model, row), Value(model, row));
        }

        if (Alternate is not null) Alternate.Visible = model.Setup.Alternate.On;
        if (_voiceNote is not null) _voiceNote.Text = model.VoiceHint;
        if (_keepRules is null) return;
        _keepRules.Visible = _playlist!.Visible = HasPlan;
        _keepRules.Set("Keep my rules on a new map", OnOff(model.Plan.KeepRules));
        _playlist.Set("Map playlist", SessionPresetWords.PlaylistValue(model.Plan.Playlist));
        _playlistNote!.Visible = HasPlan && model.Plan.Playlist.On;
    }

    /// <summary>Sizes for the window. The rows in <paramref name="settings"/>, beside the maps, are lower than the others.</summary>
    public void Fit(PlayRowSize size, Container settings)
    {
        bool compact = size == PlayRowSize.Compact, low = size != PlayRowSize.Wide;
        foreach (Label caption in _captions) caption.AddThemeFontSizeOverride("font_size", low ? 14 : 16);
        foreach (Label section in _sections) section.AddThemeFontSizeOverride("font_size", compact ? 17 : 20);
        foreach (Label note in _notes)
        {
            note.AddThemeFontSizeOverride("font_size", low ? 13 : 15);
            note.AddThemeConstantOverride("line_spacing", -3);
        }

        _modes?.Fit(low);
        _places?.Fit(low);
        foreach (LightStepper stepper in _steppers.Values) stepper.Fit(compact || (low && stepper.GetParent() == settings));
        foreach (LightValueRow row in _switches.Values) row.Fit(compact);
        foreach (LightValueRow? row in new[] { Alternate, _keepRules, _playlist }) row?.Fit(compact);
    }
}
