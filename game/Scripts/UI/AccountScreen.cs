using System;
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
/// The Account page: signing in with Discord through our master (the master gives a short code and a page; the game
/// opens the page in the browser and asks every 2 s until the sign-in is done, expired or refused), picking the
/// account's name, and the signed-in account: name, rank (level, XP, prestige, title; spec/additions/progression.md),
/// stats and Sign out (achievements have their own page). A signed-in player's settings
/// and key layouts follow the account (<see cref="AccountService"/>). Without a master there are no accounts.
/// </summary>
public partial class AccountScreen : MenuPage
{
    /// <summary>Optional context for an account sign-in requested from elsewhere in the game.</summary>
    public string? Notice { get; init; }

    private const ulong PollIntervalMs = 2000;

    internal enum View
    {
        NoMaster,
        SignedOut,
        Waiting,
        PickName,
        SignedIn,
    }

    // Isolated visual fixtures use the same builders without starting sign-in or changing saved settings.
    internal sealed record PreviewState(View View, AccountInfo? Account = null, LinkStartResponse? Link = null,
        bool ChangingName = false, bool PrestigeArmed = false, string? Status = null);

    internal PreviewState? Preview { get; init; }

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    private AccountService? _service;
    private Label? _status;
    private View _view;

    private Task<LinkStartResponse>? _start;
    private Task<LinkPollResponse>? _poll;
    private LinkStartResponse? _link;
    private ulong _nextPoll;
    private ulong _expires;

    private Task<AccountInfo>? _claim;
    private Task<AccountInfo>? _refresh;
    private Task? _signOut;
    private Task<AccountInfo>? _prestige;
    private LineEdit? _nameEdit;
    private Label? _titleSummary;

    /// <summary>The Prestige button was pressed once: the next press confirms.</summary>
    private bool _prestigeArmed;

    /// <summary>True while the name picker is a change of an already claimed name (Cancel goes back).</summary>
    private bool _changingName;

    public override void _Ready()
    {
        Name = "Account";
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
        if (Preview is not null) return;
        if (_start is { IsCompleted: true } start)
        {
            _start = null;
            if (start.IsCompletedSuccessfully)
            {
                Started(start.Result);
            }
            else
            {
                ShowView(View.SignedOut);
                ShowStatus(AccountService.ErrorOf(start));
            }
        }

        if (_view == View.Waiting && _link is { } link && _poll is null && _start is null)
        {
            ulong now = Time.GetTicksMsec();
            if (_expires != 0 && now >= _expires)
            {
                _link = null;
                ShowView(View.SignedOut);
                ShowStatus("The sign-in code expired. Try again.");
            }
            else if (now >= _nextPoll)
            {
                _poll = AccountService.Call(c => c.PollLinkAsync(link.Code, link.PollSecret), withToken: false);
            }
        }

        if (_poll is { IsCompleted: true } poll)
        {
            _poll = null;
            _nextPoll = Time.GetTicksMsec() + PollIntervalMs;
            if (_view == View.Waiting)
            {
                Polled(poll);
            }
        }

        if (_claim is { IsCompleted: true } claim)
        {
            _claim = null;
            if (claim.IsCompletedSuccessfully)
            {
                _service!.Update(claim.Result);
                _changingName = false;
                ShowView(View.SignedIn);
                ShowStatus("Name claimed: " + claim.Result.Name);
            }
            else if (AccountService.IsSignedOutError(claim))
            {
                SignedOutByMaster();
            }
            else
            {
                ShowStatus(AccountService.ErrorOf(claim));
            }
        }

        if (_refresh is { IsCompleted: true } refresh)
        {
            _refresh = null;
            if (refresh.IsCompletedSuccessfully)
            {
                _service!.Update(refresh.Result);
                if (_view is (View.SignedIn or View.PickName) && !_changingName)
                {
                    ShowView(refresh.Result.Name is null ? View.PickName : View.SignedIn);
                }
            }
            else if (AccountService.IsSignedOutError(refresh))
            {
                SignedOutByMaster();
            }
            else
            {
                ShowStatus(AccountService.ErrorOf(refresh));
            }
        }

        if (_prestige is { IsCompleted: true } prestige)
        {
            _prestige = null;
            _prestigeArmed = false;
            if (prestige.IsCompletedSuccessfully)
            {
                _service!.Update(prestige.Result);
                ShowView(View.SignedIn);
                int p = prestige.Result.Progress?.Prestige ?? 0;
                ShowStatus($"Prestige {p}: back to level 1 with a new emblem" +
                    (TitleCatalog.Find("prestige_" + p.ToString(CultureInfo.InvariantCulture)) is { } t ? $" and the title {t.Text}." : "."));
            }
            else if (AccountService.IsSignedOutError(prestige))
            {
                SignedOutByMaster();
            }
            else
            {
                ShowStatus(AccountService.ErrorOf(prestige));
                ShowView(View.SignedIn);
            }
        }

        if (_signOut is { IsCompleted: true })
        {
            // Best effort: whatever the master said, this PC forgets the sign-in.
            _signOut = null;
            _service!.SignOutLocally();
            ShowView(View.SignedOut);
            ShowStatus("Signed out.");
        }
    }

    public override void _ExitTree()
    {
        if (_service is not null) _service.Changed -= OnAccountUpdated;
    }

    private void OnAccountUpdated()
    {
        if (_view == View.SignedIn && !_changingName && _service?.Account is not null) ShowView(View.SignedIn);
    }

    private void SignedOutByMaster()
    {
        _service!.SignOutLocally();
        ShowView(View.SignedOut);
        ShowStatus("Your sign-in ended. Sign in again.");
    }

    // ---- signing in ----------------------------------------------------------------------------------------

    private void SignIn()
    {
        if (Preview is not null || _start is not null)
        {
            return;
        }

        ShowStatus("Asking the master server...");
        _start = AccountService.Call(c => c.StartLinkAsync(), withToken: false);
    }

    private void Started(LinkStartResponse link)
    {
        _link = link;
        _expires = link.ExpiresSeconds > 0 ? Time.GetTicksMsec() + (ulong)link.ExpiresSeconds * 1000UL : 0;
        _nextPoll = Time.GetTicksMsec() + PollIntervalMs;
        ShowView(View.Waiting);
        ShowStatus(string.Empty);
        if (link.Url.Length > 0 && OS.ShellOpen(link.Url) != Error.Ok)
        {
            ShowStatus("The browser did not open. Copy the address and open it yourself.");
        }
    }

    private void Polled(Task<LinkPollResponse> poll)
    {
        if (!poll.IsCompletedSuccessfully)
        {
            // A missed answer is not the end: ask again in 2 s, and say so.
            ShowStatus(AccountService.ErrorOf(poll));
            return;
        }

        LinkPollResponse answer = poll.Result;
        switch (answer.Status)
        {
            case LinkStatus.Pending:
                return;
            case LinkStatus.Done when answer.SessionToken is { Length: > 0 } token && answer.Account is { } account:
                _link = null;
                _service!.SignedIn(token, account);
                ShowView(account.Name is null ? View.PickName : View.SignedIn);
                ShowStatus(account.Name is null ? "Signed in. Pick the name other players will see." : "Signed in as " + account.Name + ".");
                return;
            case LinkStatus.Expired:
                _link = null;
                ShowView(View.SignedOut);
                ShowStatus("The sign-in code expired. Try again.");
                return;
            default:
                _link = null;
                ShowView(View.SignedOut);
                ShowStatus(answer.Error ?? "The sign-in was refused.");
                return;
        }
    }

    private void CancelSignIn()
    {
        _link = null;
        _start = null;
        _poll = null;
        ShowView(View.SignedOut);
        ShowStatus("Sign-in cancelled.");
    }

    // ---- the name ------------------------------------------------------------------------------------------

    private void Claim()
    {
        if (Preview is not null) return;
        string name = _nameEdit?.Text.Trim() ?? string.Empty;
        if (PlayerNames.ClaimProblem(name) is { } problem)
        {
            ShowStatus(problem);
            return;
        }

        if (_claim is null)
        {
            ShowStatus("Claiming " + name + "...");
            _claim = AccountService.Call(c => c.ClaimNameAsync(name));
        }
    }

    private void SignOut()
    {
        if (Preview is not null || _signOut is not null)
        {
            return;
        }

        ShowStatus("Signing out...");
        _signOut = AccountService.Call(async c =>
        {
            await c.SignOutAsync().ConfigureAwait(false);
            return true;
        });
    }

    // ---- views ---------------------------------------------------------------------------------------------

    private void ShowView(View view)
    {
        bool sameView = _view == view;
        _view = view;
        ShowLightView(sameView);
    }

    private void Equip(string? id, string text)
    {
        if (Preview is null)
        {
            GameSettings settings = SettingsStore.Current;
            settings.Title = id;
            SettingsStore.Save(settings);
        }
        if (_titleSummary is not null) _titleSummary.Text = id is null ? "No title equipped" : text;
        ShowStatus(id is null ? "No title shown." : $"Title set: {text}. Players see it from your next join.");
    }

    private void Prestige()
    {
        if (_prestige is not null)
        {
            return;
        }

        if (!_prestigeArmed)
        {
            _prestigeArmed = true;
            ShowView(View.SignedIn);
            return;
        }

        SendPrestige();
    }

    /// <summary>Asks the master for the prestige. Both looks only come here after the player confirmed it.</summary>
    private void SendPrestige()
    {
        if (Preview is not null || _prestige is not null) return;
        _prestige = AccountService.Call(c => c.PrestigeAsync());
        ShowStatus("Asking the master server...");
    }

    private static HFlowContainer Actions(Container parent, string name)
    {
        var actions = new HFlowContainer { Name = name };
        actions.AddThemeConstantOverride("h_separation", 8);
        actions.AddThemeConstantOverride("v_separation", 8);
        parent.AddChild(actions);
        return actions;
    }

    private void ShowStatus(string text)
    {
        if (_status is not null)
        {
            _status.Text = text;
            _status.Visible = !string.IsNullOrWhiteSpace(text);
        }
    }
}
