using System;
using Godot;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.Hud;

/// <summary>
/// P_InterATT and P_InterDEF, the interaction lists of the spy and the merc in their team's colour and place: created when
/// two or more menu entries are usable, so its opening animation starts again each time; the rows are the usable
/// entries' descriptions; while Use is held the selected row gets the arrow and the highlight.
/// </summary>
public sealed class InteractionPage
{
    public const string SpyPageName = "P_InterATT";
    public const string MercPageName = "P_InterDEF";
    public const string ListWidget = "ListChoix";

    private readonly HudAssets _assets;
    private MagmaNode? _root;
    private HudSide _side;

    public InteractionPage(HudAssets assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        _assets = assets;
    }

    public MagmaRenderer Renderer { get; private set; } = new();

    public MagmaDrawList DrawList { get; } = new();

    public bool IsOpen => _root is not null;

    public MagmaNode? Root => _root;

    /// <param name="prompt">
    /// False when the player hid the interaction prompt (an OpenSCCT option): the list then shows only while Use is
    /// held, when he chooses from it.
    /// </param>
    public void Update(HudSnapshot s, float dt, bool prompt = true)
    {
        ArgumentNullException.ThrowIfNull(s);
        bool show = s.Valid && !s.HideHud && s.ShowInteractions && (prompt || s.InteractionFocus);
        if (!show)
        {
            _root = null;
            return;
        }

        if (_root is null || _side != s.Side)
        {
            _root = null;
            _side = s.Side;
            MagmaPackage package = _assets.Hud;
            if (!package.Pages.TryGetValue(_side == HudSide.Merc ? MercPageName : SpyPageName, out int area))
            {
                return;
            }

            // A new page each time the list appears (the native page is created fresh), with its own row state.
            _root = new MagmaNode(package, area);
            Renderer = new MagmaRenderer { TextureSize = _assets.TextureSize };
        }

        MagmaListRows rows = Renderer.ListRows(_root, ListWidget);
        rows.Rows.Clear();
        rows.Rows.AddRange(s.Interactions);
        rows.Selected = s.SelectedInteraction;
        rows.Focus = s.InteractionFocus;
        if (rows.HiddenWidgets.Count == 0)
        {
            rows.HiddenWidgets.Add("IconStickyCamA");
        }

        _root.Tick(dt);
    }

    public void Draw(Vector2 screen)
    {
        DrawList.Clear();
        if (_root is not null)
        {
            Renderer.DrawPage(_root, screen, DrawList);
        }
    }
}
