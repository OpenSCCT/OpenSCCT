using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Armoury: cosmetics per slot, tried on in a 3D preview. Servers check a pick against the account's unlocks on
/// join. "Offline (this PC)" has its own look and unlocks, all free to unlock there (docs/PLAYER-STATS.md).
/// </summary>
public partial class ArmouryScreen : MenuPage
{
    protected override Vector2 ResponsiveReference => new(1600f, 900f);
    private CosmeticSlot _slot = CosmeticSlot.Body;
    private CosmeticPreview? _preview;
    private AccountService? _service;
    private Task<AccountInfo>? _refresh;
    private CosmeticSide _side = CosmeticSide.Spy;

    /// <summary>Set when the page opens over the lobby: Back and Escape call it. Hides Achievements.</summary>
    public Action? Closed { get; init; }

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

    /// <summary>Over the lobby, Escape closes the page; no other key reaches the page behind it.</summary>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (Closed is not { } closed || @event is not InputEventKey { Pressed: true } key)
        {
            return;
        }

        if (key.Keycode == Key.Escape && !key.Echo)
        {
            closed();
        }

        GetViewport().SetInputAsHandled();
    }

    /// <summary>Fits the list and the kit panel to the space between the side switch and the page buttons.</summary>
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
            ShowAndRefocus(side);
            return;
        }

        string[] ids = CosmeticCatalog.SlotsOf(side).Select(s => look[s]).OfType<CosmeticItem>().Where(i => !i.Free).Select(i => i.Id).ToArray();
        GameSettings settings = SettingsStore.Current;
        if (side == CosmeticSide.Spy)
        {
            settings.CosmeticsSpy = ids;
        }
        else
        {
            settings.CosmeticsMerc = ids;
            settings.CosmeticsBalaclava = look[CosmeticSlot.Headwear]?.Id;
        }

        SettingsStore.Save(settings);
        ShowAndRefocus(side);
    }

    /// <summary>Rebuilds the list and gives the focus back to the item that had it.</summary>
    private void ShowAndRefocus(CosmeticSide side)
    {
        ShowLightSide(side);
    }

    /// <summary>Offline only: unlocks an item without its challenge and wears it.</summary>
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
        ProgressSourceBar.Offline ? OfflineProgressStore.OwnLook(side) : SettingsStore.Current.OwnLook(side);
}
