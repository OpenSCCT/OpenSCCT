using System;

namespace OpenScctGame.Hud.Gadgets;

/// <summary>
/// The gadget views (spec/equipment/gadget-hud.md, docs/GADGETS.md): sticky cam and camera network pages, gadget menus,
/// gas mask and heart sensor. Binoculars are in HudBinocularPages. Add them with <see cref="Attach"/>.
/// </summary>
public sealed class GadgetHudViews
{
    private GadgetHudViews()
    {
    }

    public StickyCamPage? StickyCam { get; private init; }

    public CamNetworkPage? CamNetwork { get; private init; }

    public StickyCamMenuDriver StickyCamMenu { get; } = new();

    public MineMenuDriver MineMenu { get; } = new();

    public GasMaskDriver GasMask { get; } = new();

    public BackpackDriver Backpack { get; } = new();

    public HeartSensorDriver Heart { get; } = new();

    /// <summary>Adds the views to <paramref name="hud"/>, except pages the UI content lacks.</summary>
    public static GadgetHudViews Attach(HudLayer hud)
    {
        ArgumentNullException.ThrowIfNull(hud);
        HudAssets? assets = hud.Assets;
        var views = new GadgetHudViews
        {
            StickyCam = assets is not null && assets.Hud.Pages.ContainsKey(StickyCamPage.PageName) ? new StickyCamPage(assets, hud.Options) : null,
            CamNetwork = assets is not null && assets.Hud.Pages.ContainsKey(CamNetworkPage.PageName) ? new CamNetworkPage(assets, hud.Options) : null,
        };

        if (views.StickyCam is { } sticky)
        {
            hud.AddPageOverride(sticky);
        }

        if (views.CamNetwork is { } cams)
        {
            hud.AddPageOverride(cams);
        }

        hud.AddDriver(views.StickyCamMenu);
        hud.AddDriver(views.MineMenu);
        hud.AddDriver(views.GasMask);
        hud.AddDriver(views.Backpack);
        hud.AddDriver(views.Heart);
        return views;
    }
}
