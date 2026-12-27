using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Game.GameFlow;
using OpenScct.Server;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// The Training part of Learn in the "In the light" look (docs/MENUS.md): both sides' lessons and the practice drills as
/// pictures, with the lit one large beside them. The Tutorials page and the two lists of training maps all show it.
/// </summary>
internal sealed class LightTraining
{
    /// <param name="Text">What happens on a press.</param>
    /// <param name="State">"Done", "Not done yet", or empty for what is not counted.</param>
    private sealed record Lesson(int Team, string Kicker, string Text, string State, bool Ready);

    private readonly MenuPage _page;
    private readonly LightCareerFrame _frame;
    private readonly HBoxContainer _body = new() { Name = "Training" };
    private readonly VBoxContainer _list = new() { Name = "Lessons", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly LightScroll _scroll;
    private readonly LightFigure _figure = new("Picture", "No picture");
    private readonly LightLearnPanel _panel;
    private readonly List<(Lesson Of, LightLearnTile Tile, Texture2D? Picture)> _tiles = [];
    private readonly List<GridContainer> _grids = [];
    private readonly List<VBoxContainer> _sections = [];
    private readonly BoxContainer _second = new() { Name = "SecondRow" };
    private readonly List<Label> _headings = [], _notes = [];
    private readonly LightLearnTile _first;
    private LightLearnTile _shown;

    /// <param name="team">The side whose lessons open first, or null for the first lesson that is not done.</param>
    public LightTraining(MenuPage page, Control canvas, int? team)
    {
        _page = page;
        _frame = LightLearn.Frame(page, canvas, LearnPart.Training, () => _shown!.GrabFocus(), ("Enter", "A", "Start"), ("Tab", string.Empty, "Next group"));
        _frame.Groups = () => [(_shown!, [_scroll!])];
        _frame.Add(_body);
        _second.MouseFilter = Control.MouseFilterEnum.Pass;
        _scroll = new LightScroll("LessonScroll", _list) { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _list.MouseFilter = Control.MouseFilterEnum.Pass;
        _body.AddChild(_scroll);
        _panel = new LightLearnPanel("LessonPanel", _figure);
        _body.AddChild(_panel);
        TutorialProgress progress = TutorialProfile.Current;
        int spy = Enumerable.Range(0, TutorialMaps.ExamIndex).Count(i => progress.GetMapTutorialDone(i, 0));
        int merc = Enumerable.Range(0, TutorialMaps.Merc.Count).Count(i => progress.GetMapTutorialDone(i, 1));
        Maps(0, "Spy training", $"{spy} of {TutorialMaps.ExamIndex} done, exam {(progress.ExamDone ? "passed" : "not passed")}");
        Maps(1, "Mercenary training", $"{merc} of {TutorialMaps.Merc.Count} done");
        Drills();
        // Three lessons and two drills make one row of five where the first section has one.
        foreach (GridContainer grid in _grids)
            for (int i = 0; i < 4; i++) grid.AddChild(new Control { Name = "Blank" + i, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });

        _list.AddChild(_second);
        foreach (VBoxContainer section in _sections.Skip(1)) section.Reparent(_second, keepGlobalTransform: false);
        _first = _shown = (team is { } side ? _tiles.First(t => t.Of.Team == side) : _tiles.FirstOrDefault(t => t.Of is { Ready: true, State: "Not done yet" or "Not passed yet" }) is { Tile: not null } next ? next : _tiles[0]).Tile;
        Show(_first);
        Fit(page, canvas.Size);
        _first.GrabFocus();
    }

    private void Maps(int team, string heading, string note)
    {
        Section(heading, note);
        IReadOnlyList<string> maps = TutorialMaps.Of(team);
        MapCatalog catalog = MapImages.Default;
        for (int i = 0; i < maps.Count; i++)
        {
            bool exam = team == 0 && i == TutorialMaps.ExamIndex;
            bool done = TutorialMapsScreen.IsDone(team, i);
            Map(team, maps[i], LightLearn.Sentence(TutorialMapsScreen.TitleOf(team, i)),
                exam ? $"{LightLearn.SideName(team)} exam" : $"{LightLearn.SideName(team)} lesson {i + 1} of {(team == 0 ? TutorialMaps.ExamIndex : maps.Count)}",
                exam ? "The last test for a spy. You play alone, with no time limit and as many lives as you need."
                    : "You play alone, with no time limit and as many lives as you need. The next lesson starts when you finish this one.",
                exam ? done ? "Passed" : "Not passed yet" : done ? "Done" : "Not done yet");
        }

        foreach (MapCatalogEntry entry in TutorialMapsScreen.Added(team))
            Map(team, entry.Id, MenuSessions.Spoken(MapTitles.Of(catalog, entry.Id)), $"Added {(team == 0 ? "spy" : "mercenary")} map",
                "A training map that did not come with the game. It does not count towards your progress.", string.Empty);

        void Map(int side, string map, string title, string kicker, string text, string state)
        {
            bool ready = TutorialPlay.CanPlay(_page.GetTree(), map);
            Add(new Lesson(side, kicker, ready ? text : "This map is not installed yet. Select it to open Maps and content.", ready ? state : "Not installed", ready),
                "Map_" + map, title, MapImages.Loading(catalog, map, side == 1, seed: 0), () => TutorialPlay.PlayTutorial(_page.GetTree(), map, side));
        }
    }

    private void Drills()
    {
        Section("Practice", "Short drills with your own keys");
        bool ready = TutorialPlay.CanPlay(_page.GetTree(), "TestRange");
        Drill("vision-cancelling", "Vision cancelling", "SPY_Tuto07",
            "Drop from a ledge and switch vision as your feet touch the floor. The drill measures how soon you can move again.");
        Drill("spy-grab", "Mercenary grabbing", "SPY_Tuto09",
            "Come up behind a mercenary and grab him. The drill shows from where a grab works. The target can stand still or walk.");

        void Drill(string kind, string title, string picture, string text) =>
            Add(new Lesson(0, "Spy drill", ready ? text : text + " It needs the map TestRange. Select it to open Maps and content.", ready ? string.Empty : "Not installed", ready),
                "Lesson_" + kind, title, UiStyle.Assets?.Texture("Tutorials_PC", picture), () => InteractiveLessonPlay.Start(_page.GetTree(), kind));
    }

    private void Section(string heading, string note)
    {
        var line = new HBoxContainer { Name = "Heading" + _grids.Count, MouseFilter = Control.MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 14);
        Label name = UiLight.Label("SectionHeading", heading, 21, UiLight.Text, UiLight.Semi), about = UiLight.Label("SectionNote", note, 17, UiLight.Note);
        about.VerticalAlignment = VerticalAlignment.Center;
        about.SizeFlagsVertical = Control.SizeFlags.Fill;
        line.AddChild(name);
        line.AddChild(about);
        _headings.Add(name);
        _notes.Add(about);
        var section = new VBoxContainer { Name = "Part" + _grids.Count, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        _sections.Add(section);
        _list.AddChild(section);
        section.AddChild(line);
        var grid = new GridContainer { Name = "Section" + _grids.Count, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        _grids.Add(grid);
        section.AddChild(grid);
    }

    private void Add(Lesson lesson, string name, string title, Texture2D? picture, Action start)
    {
        var tile = new LightLearnTile(name, title, new LightFigure("Picture", string.Empty) { Fills = true, Picture = picture },
            lesson.Ready ? start : () => FrontEnd.ShowContent(_page.GetTree())) { Note = lesson.State.Length > 0 ? lesson.State : "Not counted" };
        tile.FocusEntered += () => Show(tile);
        _tiles.Add((lesson, tile, picture));
        _grids[^1].AddChild(tile);
    }

    private void Show(LightLearnTile tile)
    {
        _shown = tile;
        (Lesson lesson, _, Texture2D? picture) = _tiles.First(t => t.Tile == tile);
        LightLearn.Team = lesson.Team;
        _figure.Picture = picture;
        _panel.Set(lesson.Kicker, LightLearn.SideColour(lesson.Team), tile.Title, lesson.Text, lesson.State.Length > 0 ? [("State", lesson.State)] : []);
        foreach ((_, LightLearnTile other, _) in _tiles) other.Mark(other == tile ? LightEdge.Bottom : LightEdge.None);
    }

    private void Fit(MenuPage page, Vector2 layout)
    {
        if (_frame.Fit(layout))
        {
            PlayRowSize size = _frame.Size!.Value;
            bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
            _body.AddThemeConstantOverride("separation", compact ? 12 : 28);
            _panel.Fit(size, under: true, compact ? 0.56f : 0.46f);
            _list.AddThemeConstantOverride("separation", compact ? 8 : 14);
            foreach (VBoxContainer section in _sections) section.AddThemeConstantOverride("separation", compact ? 6 : 8);
            foreach (Label label in _headings) label.AddThemeFontSizeOverride("font_size", compact ? 16 : medium ? 18 : 21);
            foreach (Label label in _notes) label.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
        }

        PlayRowSize now = _frame.Size!.Value;
        float panel = now == PlayRowSize.Compact ? 262f : now == PlayRowSize.Medium ? 370f : Math.Clamp(layout.X * 0.32f, 480f, 660f);
        if (_panel.CustomMinimumSize.X != panel) _panel.CustomMinimumSize = new Vector2(panel, 0f);
        Vector2 room = _scroll.Size;
        if (_fitted == (now, room)) return;
        _fitted = (now, room);
        bool row = room.X >= 700f;
        int gap = now == PlayRowSize.Compact ? 6 : 10, columns = row ? 5 : 3;
        float wide = (room.X - 12f - ((columns - 1) * gap)) / columns;
        _second.Vertical = !row;
        _second.AddThemeConstantOverride("separation", row ? gap : 8);
        for (int i = 0; i < _grids.Count; i++)
        {
            int across = !row ? 3 : i == 0 ? 5 : i == 1 ? 3 : 2;
            _grids[i].Columns = across;
            _grids[i].AddThemeConstantOverride("h_separation", gap);
            _grids[i].AddThemeConstantOverride("v_separation", gap);
            if (i > 0) _sections[i].SizeFlagsStretchRatio = row ? (across * wide) + ((across - 1) * gap) : 1f;
            // Empty places keep the tiles of a short row as wide as the others.
            int have = _tiles.Count(t => t.Tile.GetParent() == _grids[i]);
            foreach (Control blank in _grids[i].GetChildren().OfType<Control>().Where(c => c is not LightLearnTile)) blank.Visible = have++ < across;
        }

        int lines = row && wide < 170f ? 3 : 2;
        foreach ((_, LightLearnTile tile, _) in _tiles) tile.Fit(now, 0f, lines);
        // The pictures are 4:3. They give up an edge where that shows both rows at once or fills the height.
        float fits = ((room.Y - 14f) / 2f) - _tiles[0].Tile.WordsHeight - _headings[0].GetCombinedMinimumSize().Y - 12f;
        float picture = MathF.Floor(Math.Clamp(row ? fits : 0f, wide * 0.5625f, wide * 0.9f));
        foreach ((_, LightLearnTile tile, _) in _tiles) tile.Fit(now, picture, lines);
    }

    private (PlayRowSize Size, Vector2 Room) _fitted;

    public void Process(Vector2 layout)
    {
        Fit(_page, layout);
        _frame.Process();
    }

    public void Input(InputEvent input) => _frame.Input(input);

    public void Escape(InputEvent input) => _frame.Escape(input);

    public void Release() => _frame.Release();
}
