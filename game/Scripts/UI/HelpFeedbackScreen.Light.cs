using System.Collections.Generic;
using Godot;
using OpenScct.Project;
using OpenScctGame.Play;

namespace OpenScctGame.UI;

/// <summary>
/// Help and feedback in the "In the light" look (docs/MENUS.md): the links at the left, what a report needs at the right.
/// It lies over the page or the match that opened it.
/// </summary>
public partial class HelpFeedbackScreen
{
    private bool _light;

    protected override Vector2 ResponsiveReference => _light ? new(1600f, 900f) : base.ResponsiveReference;

    private void BuildLight()
    {
        _light = true;
        BuildCanvas(responsive: true);
        MouseFilter = MouseFilterEnum.Stop;
        _actions = Actions ?? new ProjectLinkActions(url => OS.ShellOpen(url) == Error.Ok, DisplayServer.ClipboardSet);
        DisableBackgroundFocus(GetParent());
        var frame = new LightPageFrame(this, PageCanvas, "Help and feedback", null, Close, ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group"));
        if (MatchContinues)
        {
            frame.Beside.Name = "MatchContinues";
            frame.Beside.Text = "The match goes on while this page is open.";
        }

        var body = new HBoxContainer { Name = "Help" };
        frame.Gap(body, 12, 28, 32);
        frame.Add(body);
        var links = new VBoxContainer { Name = "Links", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        frame.Gap(links, 5, 7, 8);
        var scroll = new LightScroll("LinksScroll", links) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddChild(scroll);
        frame.Note(links, "Introduction", "These pages open in your browser. Suggestions and pull requests need a GitHub account.");
        GridContainer feedback = Section("Feedback", "Tell us about it");
        _firstAction = Link(feedback, "Suggest a feature", ProjectDestination.FeatureRequest, "SuggestFeature");
        Link(feedback, "Browse existing issues", ProjectDestination.Issues, "ExistingIssues");
        GridContainer? shots = null;
        if (GetTree().CurrentScene is PlayRoot && DisplayServer.GetName() != "headless")
        {
            shots = Section("Screenshot", "A picture of the game");
            Left(frame.Button(shots, "CaptureScreenshot", "Save game screenshot", CaptureScreenshot));
            _showScreenshot = Left(frame.Button(shots, "ShowScreenshot", "Show saved screenshot", () =>
            {
                if (ScreenshotFile is { } file) OS.ShellShowInFileManager(file);
            }));
            _showScreenshot.Visible = false;
            _screenshotStatus = frame.Note(links, "ScreenshotStatus", string.Empty);
        }

        GridContainer guides = Section("Project", "Read and contribute");
        Link(guides, "Documentation", ProjectDestination.Documentation, "Documentation");
        Link(guides, "Contribution guide", ProjectDestination.Contributing, "Contribute");
        Link(guides, "Developer guide", ProjectDestination.Development, "Development");
        Link(guides, "View pull requests", ProjectDestination.PullRequests, "PullRequests");
        Link(guides, "Open a pull request", ProjectDestination.NewPullRequest, "NewPullRequest");
        frame.Note(links, "ContributionHint", "Work on a branch or a fork of the code. Then open a pull request on GitHub.");

        VBoxContainer side = frame.Panel(body, "ReportSide");
        var panel = (Control)side.GetParent();
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.SizeFlagsStretchRatio = 0.8f;
        frame.Fit(s => panel.CustomMinimumSize = new Vector2(LightPageFrame.Pick(s, 330f, 480f, 620f), 0f));
        if (shots is not null)
        {
            _screenshotPreview = new TextureRect
            {
                Name = "ScreenshotPreview",
                Visible = false,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            };
            side.AddChild(_screenshotPreview);
            frame.Fit(s => _screenshotPreview.CustomMinimumSize = new Vector2(0f, LightPageFrame.Pick(s, 130f, 200f, 280f)));
        }

        frame.Caption(side, "Game and session details").Name = "DetailsHint";
        frame.Note(side, "DetailsHelp", "Add these to a report. They hold no account or address.");
        TextEdit details = Details();
        side.AddChild(details);
        frame.Fit(s => details.AddThemeFontSizeOverride("font_size", LightPageFrame.Pick(s, 14, 16, 18)));
        LightButton copy = frame.Button(side, "CopyDetails", "Copy details", () =>
        {
            _actions.CopyDetails(Context);
            RefreshMessage();
        }, UiLight.Line);
        _message = frame.Text(side, "ActionStatus", string.Empty, (14, 16, 18), UiLight.Text, UiLight.Semi);
        _url = new LineEdit { Name = "TargetUrl", AccessibilityName = "Link to open yourself", Editable = false, Visible = false, SelectAllOnFocus = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        UiLight.StyleReadOnly(_url);
        side.AddChild(_url);
        frame.Fit(s => _url.CustomMinimumSize = new Vector2(0f, LightPageFrame.Pick(s, 36f, 42f, 46f)));

        frame.Groups = Groups;
        frame.Enter = () => _firstAction.GrabFocus();
        AddChild(frame);
        frame.FitPage();
        _tree = GetTree();
        _viewport = GetViewport();
        _tree.NodeAdded += OnBackgroundNodeAdded;
        _viewport.GuiFocusChanged += KeepFocusInside;
        _firstAction.CallDeferred(Control.MethodName.GrabFocus);

        GridContainer Section(string name, string caption)
        {
            frame.Caption(links, caption);
            var grid = new GridContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            links.AddChild(grid);
            frame.Gap(grid, 4, 5, 6);
            frame.Fit(s => grid.Columns = s == PlayRowSize.Wide ? 1 : 2);
            return grid;
        }

        LightButton Link(Container parent, string text, ProjectDestination destination, string name)
        {
            LightButton button = Left(frame.Button(parent, name, text, () => OpenLink(destination)));
            button.TooltipText = "Opens your browser";
            return button;
        }

        static LightButton Left(LightButton button)
        {
            button.Alignment = HorizontalAlignment.Left;
            return button;
        }

        IEnumerable<(Control Entry, Control[] Parts)> Groups()
        {
            yield return (_firstAction, [feedback]);
            if (shots is not null) yield return ((Control)shots.GetChild(0), [shots]);
            yield return ((Control)guides.GetChild(0), [guides]);
            yield return (details, [details]);
            yield return (copy, [copy]);
            if (_url.Visible) yield return (_url, [_url]);
        }
    }

    /// <summary>
    /// The details can be selected with the mouse, or with the keys after Tab. The arrow keys and a controller pass them by:
    /// inside the field they would only move its caret.
    /// </summary>
    private TextEdit Details()
    {
        var details = new TextEdit
        {
            Name = "SessionDetails",
            AccessibilityName = "Game and session details",
            Text = ProjectLinks.EnvironmentDetails(Context),
            Editable = false,
            FocusMode = FocusModeEnum.Click,
            CustomMinimumSize = new Vector2(0f, 90f),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            WrapMode = TextEdit.LineWrappingMode.Boundary,
        };
        if (UiLight.Regular is { } font) details.AddThemeFontOverride("font", font);
        details.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        UiLight.StyleBar(details.GetVScrollBar());
        details.FocusEntered += () => Colour(lit: true);
        details.FocusExited += () => Colour(lit: false);
        Colour(lit: false);
        return details;

        void Colour(bool lit)
        {
            foreach (string box in new[] { "normal", "read_only" }) details.AddThemeStyleboxOverride(box, UiLight.Fill(lit ? UiLight.Paper : UiLight.Ink, 14f, 10f));
            details.AddThemeColorOverride("font_readonly_color", lit ? UiLight.Ink : UiLight.Text);
        }
    }
}
