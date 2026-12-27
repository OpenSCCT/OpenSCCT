using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Net.Cosmetics;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

public partial class StatsScreen : MenuPage
{
    private AccountService _service = null!;
    private Label _status = null!;
    private readonly Dictionary<string, Button> _filters = new();
    private Task<AccountInfo>? _refresh;
    private string _category = "Overview";
    private string? _error;

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    public override void _Ready()
    {
        Name = "Stats";
        BuildLight();
    }

    public override void _ExitTree()
    {
        _service.Changed -= Rebuild;
        OfflineProgressStore.Changed -= Rebuild;
        _frame?.Release();
    }

    private void Refresh()
    {
        if (ProgressSourceBar.Offline)
        {
            Rebuild();
        }

        if (_refresh is not null || !AccountSettings.Current.SignedIn || !AccountService.HasMaster) return;
        _error = null;
        _refresh = AccountService.Call(c => c.AccountAsync());
        Rebuild();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
        if (_refresh is not { IsCompleted: true } task) return;
        _refresh = null;
        if (task.IsCompletedSuccessfully && AccountSettings.Current.SignedIn && task.Result.Id == AccountSettings.Current.AccountId)
            _service.Update(task.Result);
        else if (AccountService.IsSignedOutError(task))
            _service.SignOutLocally();
        else if (!task.IsCompletedSuccessfully)
            _error = "Could not refresh stats: " + AccountService.ErrorOf(task);
        Rebuild();
    }

    /// <summary>What a reset clears, in the player's own numbers, and what it leaves alone.</summary>
    private void AskReset()
    {
        OfflineProgress p = OfflineProgressStore.Current;
        ConfirmBox.Open(this, new ConfirmBox
        {
            Question = string.Create(CultureInfo.InvariantCulture,
                $"Reset your offline progress on this PC?\n\nThis clears level {p.Rank.Level} and {p.TotalXp:N0} XP, the stats of {p.Stats.Matches:N0} round(s), " +
                $"{p.Earned.Count} achievement(s), {p.Unlocked().Count} unlocked cosmetic(s) and your offline looks.\n\n" +
                $"Your account and online progress are not touched. Settings, match history and demos stay. A backup is kept beside your settings."),
            YesCaption = "Reset offline", NoCaption = "Keep it",
            Yes = () =>
            {
                if (!OfflineProgressStore.Reset())
                {
                    _status.Text = OfflineProgressStore.LastError ?? "Offline progress was not reset.";
                }
            },
        });
    }

    private void AskPrestige() => ConfirmBox.Open(this, new ConfirmBox
    {
        Question = $"Enter offline prestige {OfflineProgressStore.Current.Prestige + 1}?\nYou go back to level 1 and keep your stats, achievements and titles.",
        YesCaption = "Enter prestige", NoCaption = "Not now",
        Yes = () =>
        {
            if (OfflineProgressStore.Current.EnterPrestige())
            {
                OfflineProgressStore.Save();
            }
        },
    });

    private void Rebuild()
    {
        bool offline = ProgressSourceBar.Offline;
        ShowCareer(offline ? OfflineProgressStore.Account : AccountSettings.Current.SignedIn || AccountSettings.Isolated ? _service.Account : null);
    }
}
