using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Godot;
using OpenScct.Core;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The server browser (rl:net.master, rl:net.serverlist; docs/MENUS.md): the master's list, the LAN search and saved
/// addresses in one table. Greys out servers this install cannot join, with the reason.
/// </summary>
public partial class ServerBrowserScreen : MenuPage
{
    private sealed class Row
    {
        public required string Key { get; init; }

        public required string Source { get; init; }

        public string Name { get; set; } = string.Empty;

        public string Map { get; set; } = string.Empty;

        public int Mode { get; set; }

        public SessionPhase Phase { get; set; }

        public int Players { get; set; }

        public int MaxPlayers { get; set; }

        public int PingMs { get; set; } = -1;

        public bool Password { get; set; }

        public bool Dedicated { get; set; }

        public string Reach { get; set; } = string.Empty;

        public ulong Protocol { get; set; }

        public ulong Content { get; set; }

        public ServerEntry? Entry { get; set; }

        /// <summary>Whether only signed-in players may join.</summary>
        public bool RequireAccounts { get; set; }

        /// <summary>Whether it is a practice server (rl:net.practice).</summary>
        public bool Practice { get; set; }

        public bool ResponsiveSmoke { get; set; }

        /// <summary>The server's id on its master, needed for a ticket. Empty when not listed.</summary>
        public string MasterId { get; set; } = string.Empty;

        public IPEndPoint? Endpoint { get; set; }

        /// <summary>The last answer applied to the row. Every new answer is a new object.</summary>
        public ServerQueryResult? Seen { get; set; }

        /// <summary>The players and their sides, from the server's own answer or else the master's list.</summary>
        public IReadOnlyList<ServerInfoPlayer> PlayerList { get; set; } = [];

        /// <summary>When the server last answered, in milliseconds of the engine's clock. 0 for never.</summary>
        public ulong SeenAt { get; set; }
    }

    /// <summary>A join waiting for the master. <see cref="Direct"/> is a LAN or saved server's address.</summary>
    private sealed record PendingJoin(Task<JoinResponse> Answer, string ServerId, string ServerName, bool RequireAccounts, JoinTarget? Direct,
        bool SignedIn);

    /// <summary>Shown to a guest who selects a server for signed-in players.</summary>
    private const string SignInToJoin = "Sign in to join this server (Account page).";

    private readonly List<Row> _rows = new();
    private OnlineService? _service;
    private ServerQuery? _query;
    private readonly List<(Task<IPEndPoint?> Lookup, ServerQuery Query, string Tag)> _lookups = new();
    private double _requery;
    private MasterClient? _master;
    private Task<ServerListResponse>? _list;
    private PendingJoin? _join;
    private string? _joinPassword;
    private LineEdit? _password;
    private Label? _status;

    /// <summary>The master id of a server to join when the page opens: a Discord Join or a rejoin.</summary>
    public string? DiscordJoinId { get; init; }

    /// <summary>The name of the server of <see cref="DiscordJoinId"/> in the status line.</summary>
    public string JoinIdName { get; init; } = "your Discord friend's game";

    /// <summary>The password for <see cref="DiscordJoinId"/>, or null. A rejoin reuses the old one.</summary>
    public string? JoinIdPassword { get; init; }

    /// <summary>Set for a join from the website, which must never continue as a guest.</summary>
    public bool RequireSignedInJoin { get; init; }

    public Button? JoinButton { get; private set; }

    public Button? RefreshButton { get; private set; }

    public Button? BackButton { get; private set; }

    public int Count => _rows.Count;

    public override void _Ready()
    {
        Name = "ServerBrowser";
        BuildLightPage();
    }

    /// <summary>Asks for a password before a Discord Join (docs/DISCORD.md).</summary>
    public bool AskJoinPassword { get; init; }

    /// <summary>The master id of the Discord Join waiting for its password, or null.</summary>
    private string? _passwordJoinId;

    /// <summary>Joins a listed server without a password by its master id.</summary>
    private void JoinByMasterId(string serverId, string name)
    {
        if (_master is null)
        {
            ShowStatus($"Cannot join {name}: no session server is set.");
            return;
        }

        _joinPassword = null;
        bool signedIn = AccountSettings.Current.SignedIn && _master.SessionToken is not null;
        if (RequireSignedInJoin && (!WebsiteJoinService.UsesOfficialMaster || !signedIn))
        {
            ShowStatus("Website joins need the official master and a game sign-in. Open Account, then try Join on the website again.");
            return;
        }
        ShowStatus(Asking(name));
        _join = new PendingJoin(_master.JoinAsync(serverId), serverId, name, RequireSignedInJoin, null, signedIn);
    }

    private string Asking(string name) => $"Finding the way to {name}…";

    public override void _ExitTree()
    {
        LeaveLight();
        _query?.Dispose();
        _query = null;
        _master?.Dispose();
        _master = null;
    }

    /// <summary>Starts a new search: the master's list (when set), the LAN and the saved addresses.</summary>
    public void Refresh()
    {
        SaveSettings();
        // The "In the light" look keeps its rows. Those that do not answer again time out.
        _query?.Dispose();
        _master?.Dispose();
        _master = null;
        _list = null;
        try
        {
            _query = new ServerQuery(_service!.Clock);
        }
        catch (InvalidOperationException e)
        {
            ShowStatus(e.Message);
            return;
        }

        _requery = 0;
        QueryAll(_query, listed: false);
        OnlineSettings s = OnlineSettings.Current;
        if (s.MasterUrl.Length > 0)
        {
            try
            {
                _master = new MasterClient(s.MasterUrl, s.InviteKey.Length > 0 ? s.InviteKey : null);
                if (AccountSettings.Current.SignedIn)
                {
                    // When signed in, the master's join answers include the player's ticket.
                    _master.SessionToken = AccountSettings.Current.Token;
                }
            }
            catch (ArgumentException e)
            {
                ShowStatus(e.Message);
            }
        }
        

        ShowStatus(string.Empty);
        if (_data is not null && s.MasterUrl.Length > 0) _data.Retry();
        TakeOnlineList();

        Redraw();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight(delta);
        bool changed = false;
        AskLookedUp();
        if (_query is { } query)
        {
            // Keep the pings current. A first answer is often slow.
            _requery += delta;
            if (_requery >= ServerQuery.RequerySeconds)
            {
                _requery = 0;
                QueryAll(query, listed: true);
            }

            int before = query.Results.Count;
            query.Poll();
            changed |= MergeAnswers(query);
            changed |= query.Results.Count != before;
        }

        if (_list is { IsCompleted: true } list)
        {
            _list = null;
            if (list.IsCompletedSuccessfully)
            {
                MergeList(list.Result);
                changed = true;
            }
            else
            {
                ShowStatus(list.Exception?.InnerException?.Message ?? "The master server did not answer.");
            }
        }

        if (_join is { Answer.IsCompleted: true } join)
        {
            _join = null;
            if (Answered(join))
            {
                return;
            }
        }

        if (changed)
        {
            Redraw();
        }
    }

    /// <summary>Applies the master's join answer. True when the join started.</summary>
    private bool Answered(PendingJoin join)
    {
        Task<JoinResponse> answer = join.Answer;
        if (!answer.IsCompletedSuccessfully)
        {
            if (join.SignedIn && answer.Exception?.InnerException is MasterException { StatusCode: 401 } && _master is not null)
            {
                // The master no longer knows the sign-in. Sign out here and ask again as a guest.
                AccountService.Get(GetTree()).SignOutLocally();
                _master.SessionToken = null;
                if (join.RequireAccounts)
                {
                    ShowStatus("Your sign-in ended. " + SignInToJoin);
                    Redraw();
                    return false;
                }

                _join = join with { Answer = _master.JoinAsync(join.ServerId), SignedIn = false };
                return false;
            }

            string error = answer.Exception?.InnerException?.Message ?? "The master server did not answer.";
            if (join.Direct is { } direct && !join.RequireAccounts)
            {
                // Only the ticket was asked for. Join without it.
                GD.Print("SVM_BROWSER no ticket for " + join.ServerName + ": " + error);
                _service!.Join(direct, _joinPassword, team: _joinTeam);
                return true;
            }

            ShowStatus(error);
            return false;
        }

        JoinResponse result = answer.Result;
        if ((result.RequireAccounts || join.RequireAccounts) && result.Ticket is null)
        {
            ShowStatus(result.TicketProblem ?? SignInToJoin);
            return false;
        }

        if (result.Ticket is null && result.TicketProblem is { } problem)
        {
            GD.Print("SVM_BROWSER no ticket for " + join.ServerName + ": " + problem);
        }

        _service!.Join(join.Direct ?? JoinTarget.FromJoin(result, OnlineSettings.Current.Path), _joinPassword, result.Ticket, join.ServerId, _joinTeam);
        return true;
    }

    /// <summary>Queries the LAN, saved addresses and, if <paramref name="listed"/>, direct servers.</summary>
    private void QueryAll(ServerQuery query, bool listed)
    {
        query.SearchLan(OnlineSettings.Current.LanPort);
        foreach (string saved in OnlineSettings.Current.ServerList)
        {
            _lookups.Add((LookUp(saved), query, "saved:" + saved));
        }

        if (!listed)
        {
            return;
        }

        foreach (Row row in _rows)
        {
            if (row.Entry is { Reachability: Reachability.Direct } e && IPAddress.TryParse(e.Address, out IPAddress? ip))
            {
                query.QueryServer(new IPEndPoint(ip, e.Port), row.Key);
            }
        }
    }

    /// <summary>Queries the saved servers whose names were looked up since the last frame.</summary>
    private void AskLookedUp()
    {
        for (int i = _lookups.Count - 1; i >= 0; i--)
        {
            (Task<IPEndPoint?> lookup, ServerQuery query, string tag) = _lookups[i];
            if (!lookup.IsCompleted)
            {
                continue;
            }

            _lookups.RemoveAt(i);
            if (ReferenceEquals(query, _query) && lookup.Result is { } endpoint)
            {
                query.QueryServer(endpoint, tag);
            }
        }
    }

    private void MergeList(ServerListResponse list)
    {
        foreach (ServerEntry e in list.Servers)
        {
            Row row = Find("master:" + e.Id) ?? Add("master:" + e.Id, "Internet");
            row.Entry = e;
            row.Name = e.Name;
            row.Map = e.Map;
            row.Mode = e.Mode;
            row.Phase = e.Phase;
            row.Players = e.Players;
            row.MaxPlayers = e.MaxPlayers;
            row.Password = e.Password;
            row.Dedicated = e.Dedicated;
            row.RequireAccounts = e.RequireAccounts;
            row.Practice = e.Practice;
            row.ResponsiveSmoke = e.ResponsiveSmoke;
            if (row.Endpoint is null || row.PlayerList.Count == 0)
            {
                row.PlayerList = PlayersOf(e);
            }

            row.Reach = e.Reachability switch
            {
                Reachability.Direct => "direct",
                Reachability.NeedsIntro => "NAT punch",
                Reachability.RelayOnly => "relay",
                _ => "checking",
            };
            MasterApi.TryParseHex(e.Protocol, out ulong protocol);
            MasterApi.TryParseHex(e.Content, out ulong content);
            row.Protocol = protocol;
            row.Content = content;
            if (e.Reachability == Reachability.Direct && IPAddress.TryParse(e.Address, out IPAddress? ip))
            {
                _query?.QueryServer(new IPEndPoint(ip, e.Port), "master:" + e.Id);
            }
        }
    }

    private bool MergeAnswers(ServerQuery query)
    {
        bool changed = false;
        foreach (ServerQueryResult r in query.Results)
        {
            if (r.Info.IsHub)
            {
                // A saved address of an older version's hub. This game cannot join it.
                continue;
            }

            string key = r.Tag is { } tag ? tag : "lan:" + LiteNetLibTransport.FormatEndPoint(r.GameEndPoint);
            Row row = Find(key) ?? Add(key, r.FromLan ? "LAN" : "Saved");
            if (ReferenceEquals(row.Seen, r))
            {
                continue;
            }

            row.Seen = r;
            row.SeenAt = Time.GetTicksMsec();
            row.PingMs = r.PingMs;
            row.Endpoint = r.GameEndPoint;
            row.Name = r.Info.Name;
            row.Map = r.Info.Map;
            row.Mode = r.Info.Mode;
            row.Phase = r.Info.Phase;
            row.Players = r.Info.Players;
            row.MaxPlayers = r.Info.MaxPlayers;
            row.Password = r.Info.HasPassword;
            row.Dedicated = r.Info.Dedicated;
            row.Protocol = r.Info.ProtocolHash;
            row.Content = r.Info.ContentHash;
            row.RequireAccounts = r.Info.RequireAccounts || (row.Entry?.RequireAccounts ?? false);
            row.Practice = r.Info.Practice;
            row.ResponsiveSmoke = r.Info.ResponsiveSmoke;
            row.MasterId = r.Info.MasterId;
            row.PlayerList = r.Info.PlayerList;
            if (row.Reach.Length == 0 && !r.FromLan)
            {
                row.Reach = "direct";
            }

            changed = true;
        }

        return changed;
    }

    private Row? Find(string key) => _rows.Find(r => r.Key == key);

    /// <summary>Marks a player whose side the master did not send.</summary>
    private const byte NoSide = 254;

    /// <summary>The master's player names with their sides, or without when the host sends none.</summary>
    private static List<ServerInfoPlayer> PlayersOf(ServerEntry e)
    {
        var list = new List<ServerInfoPlayer>();
        for (int i = 0; i < e.PlayerNames.Count; i++)
        {
            list.Add(new ServerInfoPlayer(e.PlayerNames[i], i < e.PlayerTeams.Count ? e.PlayerTeams[i] : NoSide));
        }

        return list;
    }

    private Row Add(string key, string source)
    {
        var row = new Row { Key = key, Source = source };
        _rows.Add(row);
        return row;
    }

    /// <summary>Why this install cannot join a row, or null.</summary>
    private string? Problem(Row row)
    {
        return JoinProblem(_service!, row.Protocol, row.Map, row.Content, row.RequireAccounts, row.Players, row.MaxPlayers);
    }

    /// <summary>Why this install cannot join a session with these facts, or null. The main menu uses it too.</summary>
    internal static string? JoinProblem(OnlineService service, ulong protocol, string mapId, ulong content, bool requireAccounts,
        int players, int maxPlayers) => BlockOf(service, protocol, mapId, content, requireAccounts, players, maxPlayers) switch
        {
            JoinBlock.OtherBuild => "another build",
            JoinBlock.MissingMap => "missing map " + mapId,
            JoinBlock.OtherMapVersion => "different version of " + mapId,
            JoinBlock.SignIn => "sign in to join",
            JoinBlock.Full => "full",
            _ => null,
        };

    private static JoinBlock BlockOf(OnlineService service, ulong protocol, string mapId, ulong content, bool requireAccounts, int players, int maxPlayers)
    {
        if (protocol != 0 && protocol != service.ProtocolHash)
        {
            return JoinBlock.OtherBuild;
        }

        if (mapId.Length > 0 && service.Catalog.Maps.FindMap(mapId) is null)
        {
            return JoinBlock.MissingMap;
        }

        if (mapId.Length > 0 && content != 0 && service.Catalog.Maps.FindMap(mapId) is { } local && local.ContentHash != content)
        {
            return JoinBlock.OtherMapVersion;
        }

        if (requireAccounts && !AccountSettings.Current.SignedIn)
        {
            return JoinBlock.SignIn;
        }

        return maxPlayers > 0 && players >= maxPlayers ? JoinBlock.Full : JoinBlock.None;
    }

    private void Redraw()
    {
        ShowLightList();
    }

    private void Join()
    {
        SaveSettings();
        if (_passwordJoinId is { } waiting && _join is null)
        {
            // A Discord Join is waiting for its password: join with what was typed.
            _passwordJoinId = null;
            JoinByMasterId(waiting, JoinIdName);
            _joinPassword = _password?.Text.Length > 0 ? _password.Text : null;
            return;
        }

        string? key = _chosenKey;
        if (key is null || Find(key) is not { } row)
        {
            ShowStatus("Pick a server, or type an address and use Join address.");
            return;
        }

        if (Problem(row) is { } problem && problem != "full")
        {
            ShowStatus(problem == "sign in to join" ? SignInToJoin : $"Cannot join {row.Name}: {problem}.");
            return;
        }

        if (_join is not null)
        {
            return;
        }

        _joinPassword = _password?.Text.Length > 0 ? _password.Text : null;
        bool signedIn = AccountSettings.Current.SignedIn && _master?.SessionToken is not null;
        if (row.Entry is { } entry && _master is not null)
        {
            ShowStatus(Asking(entry.Name));
            _join = new PendingJoin(_master.JoinAsync(entry.Id), entry.Id, entry.Name, row.RequireAccounts, null, signedIn);
            return;
        }

        if (row.Endpoint is { } endpoint)
        {
            JoinTarget direct = JoinTarget.FromAddress(LiteNetLibTransport.FormatEndPoint(endpoint));
            if (row.MasterId.Length > 0 && signedIn && _master is not null)
            {
                // Listed on the master. Get its ticket before connecting directly.
                ShowStatus(Asking(row.Name));
                _join = new PendingJoin(_master.JoinAsync(row.MasterId), row.MasterId, row.Name, row.RequireAccounts, direct, signedIn);
                return;
            }

            if (row.RequireAccounts)
            {
                ShowStatus("This server is for signed-in players, and your master server cannot give a ticket for it.");
                return;
            }

            _service!.Join(direct, _joinPassword, team: _joinTeam);
        }
    }

    private void SaveSettings()
    {
        OnlineSettings s = OnlineSettings.Current;
        s.MasterUrl = s.MasterUrl;
        s.InviteKey = s.InviteKey;
        s.LastAddress = s.LastAddress;
        // The "In the light" look has no such fields. It saves the connection choice at once.
        s.Save();
    }

    /// <summary>The address of a saved server, or null. The name lookup does not block the frame.</summary>
    private static async Task<IPEndPoint?> LookUp(string address)
    {
        try
        {
            return await LiteNetLibTransport.ResolveAsync(JoinTarget.FromAddress(address).Attempts[0].Address).ConfigureAwait(false);
        }
        catch (Exception e) when (e is FormatException or System.Net.Sockets.SocketException or ArgumentException)
        {
            return null;
        }
    }

    private void ShowStatus(string text)
    {
        if (_status is not null)
        {
            _status.Text = text;
            _status.Visible = text.Length > 0;
        }
    }
}
