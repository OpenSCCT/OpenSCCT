using Godot;
using OpenScct.Server;
using OpenScctGame.UI;

namespace OpenScctGame.Hub;

/// <summary>
/// The page over the hub while it loads (an OpenSCCT addition, drawn like the match <see cref="LoadingScreen"/>):
/// "Entering" and the hub's name, the hub map's loading picture for the player's side, a tip and what is happening.
/// It sits on its own top layer under the tree's root rather than as the current scene, so it stays up while the
/// play scene replaces the hub page and until the player stands in the hub (<see cref="HubService"/> frees it).
/// </summary>
public partial class HubLoadingScreen : CanvasLayer
{
    /// <summary>Above every play and hub layer, under the console and pad notices (120).</summary>
    public const int CoverLayer = 110;

    private Label? _status;
    private Page? _page;
    private LightLoading? _view;
    private LightLoadingWords _words = new() { State = "Loading the hub..." };

    public string HubName { get; init; } = string.Empty;

    public string Map { get; init; } = string.Empty;

    public bool Merc { get; init; }

    public MapCatalog? Maps { get; init; }

    /// <summary>What the visit is doing: the line over the hub's name.</summary>
    public string Status
    {
        get => _status?.Text ?? _words.State;
        set
        {
            _words = _words with { State = value };
            _view?.Set(_words);
            if (_status is not null)
            {
                _status.Text = value;
            }
        }
    }

    public override void _Ready()
    {
        Name = "HubLoading";
        Layer = CoverLayer;
        _page = new Page { Cover = this };
        AddChild(_page);
    }

    /// <summary>Fades the page out, then frees it.</summary>
    public void FadeOut()
    {
        if (_page is null || !IsInsideTree())
        {
            QueueFree();
            return;
        }

        Tween tween = CreateTween();
        tween.TweenProperty(_page, "modulate:a", 0f, 0.35);
        tween.TweenCallback(Callable.From(QueueFree));
    }

    private sealed partial class Page : MenuPage
    {
        public HubLoadingScreen Cover { get; init; } = null!;

        protected override Vector2 ResponsiveReference => Cover._view is null ? base.ResponsiveReference : new(1600f, 900f);

        public override void _Ready()
        {
            Name = "Page";
            MouseFilter = MouseFilterEnum.Stop;
            if (UiStyle.IsLight && !System.OperatingSystem.IsBrowser())
            {
                BuildLight();
                return;
            }

            BuildFrame("Loading...", 760f);
            MapCatalog catalog = Cover.Maps ?? MapImages.Default;
            string title = Cover.HubName.Length > 0 ? Cover.HubName : MapTitles.Of(catalog, Cover.Map);
            Body.AddChild(new Label
            {
                Name = "Heading", Text = "Entering " + title, HorizontalAlignment = HorizontalAlignment.Center, Modulate = UiStyle.MenuFocus,
            });
            var picture = new MapThumb(new Vector2(360f, 360f), scaleWithViewport: true) { Name = "MapPicture", SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
            picture.SetMap(MapImages.Loading(catalog, Cover.Map, Cover.Merc), title);
            Body.AddChild(picture);
            Body.AddChild(LoadingTip.Label(LoadingTip.Pick(Cover.Merc)));
            Cover._status = new Label
            {
                Name = "Status", Text = "Loading the hub...", HorizontalAlignment = HorizontalAlignment.Center, Modulate = UiStyle.MenuTitle,
                AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(740f, 0f),
            };
            Body.AddChild(Cover._status);
        }

        private void BuildLight()
        {
            MapCatalog catalog = Cover.Maps ?? MapImages.Default;
            LightLoading view = Cover._view = new LightLoading();
            BuildCanvas(responsive: true);
            PageCanvas.AddChild(view);
            view.SetPicture(MapImages.Loading(catalog, Cover.Map, Cover.Merc));
            view.Set(Cover._words = Cover._words with
            {
                Title = Cover.HubName.Length > 0 ? Cover.HubName : LightLoading.MapName(catalog, Cover.Map),
                Tip = LoadingTip.Pick(Cover.Merc),
            });
            view.Fit(LayoutSize);
            Resized += () => view.Fit(LayoutSize);
        }
    }
}
