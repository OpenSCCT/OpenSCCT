using System;
using Godot;
using OpenScct.Project;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// Draws the In-Game Menu of an <see cref="InGameMenuModel"/> over the game (spec/hud/in-game-menu.md): the "In-Game
/// Menu" page with its buttons stacked close together on a panel, centred where the original's column had its
/// middle (half the screen wide; the original spread them over the height), the quit and lobby confirmations in their dialog box, the leaving page, the options screen
/// (<see cref="OptionsMenu"/> as an overlay) for Options, and the strategic map (<see cref="StrategicMapScreen"/>).
/// The original's GUI pages are drawn in the front end's style. Clicks go to the model; what the play scene must do
/// is raised through <see cref="Acted"/>. While shown it is in the group <see cref="Group"/>.
/// </summary>
public partial class InGameMenu : Control
{
    /// <summary>The group a visible pause menu is in (docs/TESTING-PLAY.md).</summary>
    public const string Group = "svm_pause_menu";

    private InGameMenuPage _shown = (InGameMenuPage)(-1);
    private Vector2 _shownSize;
    private float _shownInset;
    private object? _shownEntries;
    private OptionsMenu? _options;
    private HelpFeedbackScreen? _help;
    internal ProjectLinkActions? HelpActions { get; set; }
    internal ReportContext? HelpContext { get; init; }
    public Button? HelpButton { get; private set; }

    public InGameMenu()
    {
        Name = "InGameMenu";
    }

    public InGameMenuModel Model { get; set; } = new();

    /// <summary>The clock the model's times are read on (seconds).</summary>
    public Func<double> Now { get; set; } = () => Time.GetTicksMsec() / 1000.0;

    /// <summary>The gear picker for the player's side now (null before he has one).</summary>
    public Func<GearMenuModel?>? GearSource { get; set; }

    /// <summary>The strategic map page for the map being played (spec/hud/strategic-map.md), made when the page opens.</summary>
    public Func<StrategicMapScreen>? StrategicMapSource { get; set; }

    /// <summary>Space reserved for an interactive lesson's coach beside the main action panel.</summary>
    public Func<float>? MainPageLeftInset { get; set; }

    /// <summary>Apply on the gear picker: save the choice and ask the server to put it on.</summary>
    public event Action<GearMenuModel>? GearApplied;

    /// <summary>Raised with what a click asks the play scene to do (never <see cref="InGameMenuAction.None"/>).</summary>
    public event Action<InGameMenuAction>? Acted;

    /// <summary>The options screen while Options is open, else null.</summary>
    public OptionsMenu? Options => _options;

    public override void _Ready()
    {
        Theme = UiStyle.Theme;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        AddToGroup(Group);
        Sync();
    }

    public override void _Process(double delta) => Sync();

    /// <summary>Rebuilds the page when the model's page or the screen size changed.</summary>
    public void Sync()
    {
        Vector2 size = GetViewportRect().Size;
        float inset = Math.Clamp(MainPageLeftInset?.Invoke() ?? 0, 0, size.X * 0.45f);
        InGameMenuPage page = Model.Page;
        Visible = page != InGameMenuPage.Closed;
        if (page == _shown && size == _shownSize && inset == _shownInset && ReferenceEquals(_shownEntries, Model.Entries))
        {
            return;
        }

        _shown = page;
        _shownSize = size;
        _shownInset = inset;
        _shownEntries = Model.Entries;
        Build(page, size);
    }

    private void Build(InGameMenuPage page, Vector2 size)
    {
        if (KeepLight(page)) return;
        LeaveLight();
        foreach (Node child in GetChildren())
        {
            if (ReferenceEquals(child, _options) || ReferenceEquals(child, _help))
            {
                continue;
            }

            RemoveChild(child);
            child.QueueFree();
        }

        if (page != InGameMenuPage.Options && _options is not null)
        {
            RemoveChild(_options);
            _options.QueueFree();
            _options = null;
        }

        if (page != InGameMenuPage.Help && _help is not null)
        {
            RemoveChild(_help);
            _help.QueueFree();
            _help = null;
        }

        if (BuildLight(page)) return;
        switch (page)
        {
            case InGameMenuPage.Gear:
                GearPage();
                break;
            case InGameMenuPage.StrategicMap:
                StrategicMapPage();
                break;
            case InGameMenuPage.Options when _options is null:
                _options = new OptionsMenu { Overlay = true };
                _options.Closed += OnOptionsClosed;
                AddChild(_options);
                FocusHosted(_options);
                break;
            case InGameMenuPage.Help when _help is null:
                _help = HelpFeedbackScreen.Open(this, context: HelpContext, actions: HelpActions, closed: () =>
                {
                    Model.HelpClosed();
                    Sync();
                    if (HelpButton is not null) FocusSoon(HelpButton);
                });
                break;
        }
    }

    private static void FocusSoon(Control control) => Callable.From(() =>
    {
        if (IsInstanceValid(control) && control.IsInsideTree()) control.GrabFocus();
    }).CallDeferred();

    private void GearPage()
    {
        var gear = new GearMenu(GearSource?.Invoke()) { CanSwitchTeam = Model.Context.CanSwitchTeam, TeamModelSource = GearSource };
        gear.TeamSwapRequested += () => Act(Model.GearSwitchTeam());
        gear.Applied += m =>
        {
            GearApplied?.Invoke(m);
            Act(Model.GearApplied());
        };
        gear.Closed += () => Act(Model.GearBack());
        AddChild(gear);
    }

    private void StrategicMapPage()
    {
        StrategicMapScreen map = StrategicMapSource?.Invoke() ?? new StrategicMapScreen(StrategicMapData.Empty);
        map.Closed += () => Act(Model.StrategicMapBack());
        AddChild(map);
    }

    private void Click(InGameMenuButton button) => Act(Model.Click(button));

    private void OnOptionsClosed()
    {
        Model.OptionsClosed();
        Sync();
    }

    private void Act(InGameMenuAction action)
    {
        Sync();
        if (action != InGameMenuAction.None)
        {
            Acted?.Invoke(action);
        }
    }
}
