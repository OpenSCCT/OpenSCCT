using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Armoury (OpenSCCT's own): the spy's and the merc's cosmetics per slot (suit or armour, light colour, pistol or
/// each merc gun) beside a kit panel with a turning 3D preview of the chosen look (the character in its suit and light
/// colour, or a gun in its camo). Pointing at any item, locked ones too, tries it on in the preview; picking an
/// unlocked one saves it to the settings, which follow the account. Servers check the choice against the account's
/// unlocks when the player joins. "Offline (this PC)" shows the kit of sessions without a master instead: it has its own
/// unlocks and look, and there the player may unlock anything without the challenge (docs/PLAYER-STATS.md).
/// </summary>
public partial class ArmouryScreen : MenuPage
{
    protected override Vector2 ResponsiveReference => new(1600f, 900f);
    private CosmeticSlot _slot = CosmeticSlot.Body;
    private CosmeticPreview? _preview;
    private AccountService? _service;
    private Task<AccountInfo>? _refresh;
    private CosmeticSide _side = CosmeticSide.Spy;
    private CosmeticSlot _view = CosmeticSlot.Body;

    /// <summary>
    /// Set when the page is opened over the hub or the lobby instead of as a menu screen: Back and Escape call it, and the
    /// Achievements button is left out. Saved choices reach the hub through the saved settings (HubService); the lobby sends them on Back.
    /// </summary>
    public Action? Closed { get; init; }
    public Func<InputEvent, bool>? CloseInput { get; init; }

    public override void _Ready()
    {
        Name = "Armoury";
        BuildLight();
    }

    public override void _ExitTree()
    {
        ReleaseLight();
        if (_service is not null) _service.AppearanceChanged -= OnAppearanceChanged;
    }

    private void OnAppearanceChanged()
    {
        ShowSide(_side);
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
        FitHeight();
        if (_refresh is { IsCompleted: true } refresh)
        {
            _refresh = null;
            if (refresh.IsCompletedSuccessfully)
            {
                _service!.Update(refresh.Result);
                ShowSide(_side);
            }
        }
    }

    /// <summary>Over the hub, Escape closes the page; no other key reaches the game behind it.</summary>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (Closed is not { } closed || @event is not InputEventKey { Pressed: true } key)
        {
            return;
        }

        if (CloseInput?.Invoke(@event) ?? (key.Keycode == Key.Escape && !key.Echo))
        {
            closed();
        }

        GetViewport().SetInputAsHandled();
    }

    /// <summary>The menu's button for this page.</summary>
    public static Button MenuButton(Node from) =>
        UiStyle.MenuButton("Armoury", () => FrontEnd.ShowArmoury(from.GetTree()), "Armoury");

    /// <summary>The list and the kit panel fill the window's height between the side switch and the page buttons.</summary>
    private void FitHeight()
    {
    }

    private void ShowSide(CosmeticSide side)
    {
        ShowLightSide(side);
    }

    private void Choose(CosmeticSide side, CosmeticSlot slot, CosmeticItem? item)
    {
        CosmeticLook look = Look(side).With(slot, item);
        if (ProgressSourceBar.Offline)
        {
            OfflineProgressStore.Current.Wear(side, look);
            OfflineProgressStore.Save();
            _view = slot;
            ShowAndRefocus(side);
            return;
        }

        string[] ids = CosmeticCatalog.SlotsOf(side).Select(s => look[s]?.Id).Where(id => id is not null).Select(id => id!).ToArray();
        GameSettings settings = SettingsStore.Current;
        if (side == CosmeticSide.Spy)
        {
            settings.CosmeticsSpy = ids;
        }
        else
        {
            settings.CosmeticsMerc = ids;
        }

        SettingsStore.Save(settings);
        _view = slot;
        ShowAndRefocus(side);
    }

    /// <summary>Rebuilds the list and gives the focus back to the item that had it, for keyboard and controller.</summary>
    private void ShowAndRefocus(CosmeticSide side)
    {
        ShowLightSide(side);
    }

    /// <summary>Offline only: opens one item without its challenge and puts it on.</summary>
    private void UnlockOffline(CosmeticSide side, CosmeticSlot slot, CosmeticItem item)
    {
        OfflineProgressStore.Current.Unlock(item.Id);
        Choose(side, slot, item);
    }

    private void AskUnlockAll() => ConfirmBox.Open(this, new ConfirmBox
    {
        Question = "Unlock every cosmetic for offline play on this PC?\nThey do not count as earned, offline or online, and your account is not changed.",
        YesCaption = "Unlock all", NoCaption = "Cancel",
        Yes = () =>
        {
            OfflineProgressStore.Current.UnlockAll();
            OfflineProgressStore.Save();
            ShowSide(_side);
        },
    });

    private static CosmeticLook Look(CosmeticSide side) =>
        ProgressSourceBar.Offline ? OfflineProgressStore.OwnLook(side) :
        CosmeticLook.FromIds(side, side == CosmeticSide.Spy ? SettingsStore.Current.CosmeticsSpy : SettingsStore.Current.CosmeticsMerc);

    private static Label Note(string text) => new()
    {
        Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
        Modulate = UiStyle.MenuFocus,
    };
}
