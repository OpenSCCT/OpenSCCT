using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The rules of a hub's laptop drawn from a <see cref="CreateSessionModel"/> (docs/HUB.md): Map and Mode, the session's
/// rows (Voice Chat with its hint, Max Players) and three boxes with the other rules. A list or number row has arrows
/// either side of its value and a check box row toggles. Node names: <c>Row_&lt;row&gt;</c>, <c>&lt;row&gt;Prev</c>,
/// <c>&lt;row&gt;Next</c>, <c>&lt;row&gt;Check</c>, <c>&lt;row&gt;Value</c>, <c>VoiceHint</c>.
/// </summary>
public partial class SessionRowsView : VBoxContainer
{
    private readonly Dictionary<SessionRow, Control> _rows = new();
    private readonly Dictionary<SessionRow, Label> _values = new();
    private readonly Dictionary<SessionRow, Label> _captions = new();
    private readonly Dictionary<SessionRow, CheckBox> _checks = new();
    private Label? _hint;
    private BoxContainer? _columns;

    public SessionRowsView(CreateSessionModel model, IReadOnlyCollection<SessionRow> rows)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        Name = "SessionRows";
        Build(rows);
        model.Changed += Refresh;
    }

    public CreateSessionModel Model { get; }

    public override void _ExitTree() => Model.Changed -= Refresh;

    private void Build(IReadOnlyCollection<SessionRow> rows)
    {
        AddThemeConstantOverride("separation", 4);
        var top = new VBoxContainer { Name = "MapMode" };
        var session = new VBoxContainer { Name = "Session" };
        var boxes = new BoxContainer { Name = "RuleBoxes" };
        _columns = boxes;
        boxes.AddThemeConstantOverride("separation", 12);
        AddChild(top);
        AddChild(session);
        AddChild(boxes);
        VBoxContainer left = Box(boxes, "BoxLeft");
        VBoxContainer mid = Box(boxes, "BoxMid");
        VBoxContainer right = Box(boxes, "BoxRight");
        foreach (SessionRow row in CreateSessionModel.Rows)
        {
            if (!Contains(rows, row))
            {
                continue;
            }

            VBoxContainer parent = row switch
            {
                SessionRow.Map or SessionRow.Mode => top,
                SessionRow.VoiceChat or SessionRow.MaxPlayers => session,
                SessionRow.Revenge or SessionRow.RandomMap or SessionRow.VoiceInLobby or SessionRow.AutoBalance or SessionRow.Alternate or
                    SessionRow.GamesInARow or SessionRow.Practice => left,
                SessionRow.TimeLimit or SessionRow.SpyLives or SessionRow.MercLives => mid,
                _ => right,
            };
            parent.AddChild(MakeRow(row));
            if (row == SessionRow.VoiceChat)
            {
                _hint = new Label { Name = "VoiceHint", Modulate = UiStyle.MenuFocus, HorizontalAlignment = HorizontalAlignment.Right };
                parent.AddChild(_hint);
            }
        }

        Refresh();
    }

    private static bool Contains(IReadOnlyCollection<SessionRow> rows, SessionRow row)
    {
        foreach (SessionRow r in rows)
        {
            if (r == row)
            {
                return true;
            }
        }

        return false;
    }

    private static VBoxContainer Box(BoxContainer parent, string name)
    {
        var frame = new PanelContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        frame.AddThemeStyleboxOverride("panel", UiStyle.MenuPanelBox());
        parent.AddChild(frame);
        var column = new VBoxContainer { Name = "Column" };
        frame.AddChild(column);
        return column;
    }

    private Control MakeRow(SessionRow row)
    {
        var line = new HBoxContainer { Name = "Row_" + row };
        bool wide = row is SessionRow.Map or SessionRow.Mode;
        var caption = new Label
        {
            Name = row + "Caption", Text = Model.Caption(row), TooltipText = Model.Caption(row), MouseFilter = MouseFilterEnum.Pass,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(150f, 0f),
        };
        line.AddChild(caption);
        _captions[row] = caption;
        if (CreateSessionModel.IsCheck(row))
        {
            var check = new CheckBox { Name = row + "Check", SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = Description(row) };
            check.Toggled += on => Model.SetChecked(row, on);
            line.AddChild(check);
            _checks[row] = check;
            var state = new Label { Name = row + "Value", CustomMinimumSize = new Vector2(40f, 0f) };
            line.AddChild(state);
            _values[row] = state;
        }
        else
        {
            line.AddChild(Arrow(row, "Prev", "◄", -1));
            var value = new Label
            {
                Name = row + "Value", HorizontalAlignment = HorizontalAlignment.Center,
                SizeFlagsHorizontal = wide ? SizeFlags.ExpandFill : SizeFlags.Fill,
                // Long map names wrap on narrow windows instead of being ellipsized or widening the page.
                AutowrapMode = wide ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
                CustomMinimumSize = new Vector2(row is SessionRow.Map ? 300f : row is SessionRow.Mode or SessionRow.VoiceChat ? 170f : 44f, 0f),
            };
            line.AddChild(value);
            _values[row] = value;
            line.AddChild(Arrow(row, "Next", "►", 1));
        }

        _rows[row] = line;
        return line;
    }

    private Button Arrow(SessionRow row, string which, string glyph, int delta)
    {
        var b = new Button { Name = row + which, Text = glyph, CustomMinimumSize = new Vector2(40f, 28f), FocusMode = FocusModeEnum.All,
            TooltipText = (delta < 0 ? "Previous / decrease " : "Next / increase ") + Model.Caption(row) };
        b.Pressed += () => Model.Step(row, delta);
        return b;
    }

    /// <summary>Redraws the values, captions and which rows show.</summary>
    public void Refresh()
    {
        foreach ((SessionRow row, Control line) in _rows)
        {
            line.Visible = Model.Visible(row);
            _captions[row].Text = Model.Caption(row);
            if (_values.TryGetValue(row, out Label? value))
            {
                value.Text = Model.Text(row);
            }

            if (_checks.TryGetValue(row, out CheckBox? check))
            {
                check.SetPressedNoSignal(Model.Checked(row));
            }

        }

        if (_hint is not null)
        {
            _hint.Text = Model.VoiceHint;
        }
    }

    public override void _Process(double delta)
    {
        if (_columns is not null)
        {
            // Use the viewport, not our minimum-inflated width, so a row can recover after shrinking.
            float width = GetParent() is ScrollContainer scroll ? scroll.Size.X : GetViewportRect().Size.X;
            _columns.Vertical = width < 1200f;
        }
    }

    private static string Description(SessionRow row) => row switch
    {
        SessionRow.AutoBalance => "Keep the teams balanced when players join.",
        SessionRow.Alternate => "Customize the abilities and gadgets allowed for each team using Alternate rules.",
        SessionRow.Practice => "Unlimited lives, quick respawns and practice commands. Match stats are not recorded.",
        _ => string.Empty,
    };
}
