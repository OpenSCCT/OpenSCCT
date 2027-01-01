using System;
using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// Draws an <see cref="InGameMenuModel"/> over the game (spec/hud/in-game-menu.md). The buttons are closer together
/// than the original's. <see cref="Acted"/> tells the play scene what to do.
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

    /// <summary>The match the menu names. Null reads the running one. Set by tests.</summary>
    internal CurrentMatch? Match { get; init; }

    public InGameMenu()
    {
        Name = "InGameMenu";
    }

    public InGameMenuModel Model { get; set; } = new();

    /// <summary>The clock for the model's times, in seconds.</summary>
    public Func<double> Now { get; set; } = () => Time.GetTicksMsec() / 1000.0;

    /// <summary>The gear picker for the player's current side. Returns null without a side.</summary>
    public Func<GearMenuModel?>? GearSource { get; set; }

    /// <summary>Makes the strategic map page for the current map (spec/hud/strategic-map.md).</summary>
    public Func<StrategicMapScreen>? StrategicMapSource { get; set; }

    /// <summary>The width reserved for a lesson's coach beside the main panel.</summary>
    public Func<float>? MainPageLeftInset { get; set; }

    /// <summary>Raised by Apply on the gear picker: save the choice and send it to the server.</summary>
    public event Action<GearMenuModel>? GearApplied;

    /// <summary>Raised with what the play scene must do. Never <see cref="InGameMenuAction.None"/>.</summary>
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
            if (ReferenceEquals(child, _options))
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
        }
    }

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
