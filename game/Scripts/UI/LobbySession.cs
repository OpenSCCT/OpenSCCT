using System;
using System.Collections.Generic;
using System.Globalization;
using OpenScct.Server.Online;
using OpenScctGame.Hud;

namespace OpenScctGame.UI;

public sealed record LobbyPlayer(string Name, HudSide Side, bool Ready, bool IsLocal, bool IsBot);

/// <summary>The lobby of a match before it starts. Offline it is a <see cref="LocalLobby"/>.</summary>
public interface ILobbySession
{
    bool IsHost { get; }

    string Map { get; }

    IReadOnlyList<LobbyPlayer> Players { get; }

    /// <summary>A line about the session (address, waiting for the host...).</summary>
    string Status { get; }

    /// <summary>Whether the host may start: every human player is ready and both sides are filled.</summary>
    bool CanStart { get; }

    /// <summary>Raised when the list or the status changes.</summary>
    event Action? Changed;

    void SetSide(HudSide side);

    void SetReady(bool ready);

    /// <summary>Starts the match (host only).</summary>
    void Start(Godot.SceneTree tree);

    /// <summary>Leaves the lobby (closes the session).</summary>
    void Leave();
}

/// <summary>A line of the lobby's message box: chat with its sender, or a system line.</summary>
public sealed record LobbyMessage(string Text, string? Sender, HudSide? Side, bool TeamOnly, bool Hacked = false);

public sealed record OnlineLobbyPlayer(int Id, string Name, HudSide? Side, bool Ready, bool IsLocal, bool IsHost, int PingMs, string MapNote,
    bool TeamVoiceOnly = false, bool IsBot = false, bool IsVerified = false, int Rank = 0, bool VoiceBanned = false);

/// <summary>An online lobby (docs/ONLINE.md). The host or an admin may change the setup.</summary>
public interface IOnlineLobbySession : ILobbySession
{
    OpenScct.Net.Scoreboards.RoundScoreboard? LastScoreboard => null;
    int LastScoreboardLocalParticipantId => -1;
    bool RecordDemos => false;
    string DemoRecordingStatus => string.Empty;
    void SetRecordDemos(bool enabled) { }

    /// <summary>The host's customized bots, or null when the server is too old to send them.</summary>
    OpenScct.Server.Online.BotLineup? BotLineup => null;

    /// <summary>Sets the customized bots for everyone at once. Host or admin only, in the lobby.</summary>
    void SetBotLineup(OpenScct.Server.Online.BotLineup lineup) { }

    /// <summary>The host's "Keep my rules" and map playlist. Null on a dedicated or older server.</summary>
    OpenScct.Server.Online.SessionPlan? Plan => null;

    /// <summary>The playlist's entry after this match, or null.</summary>
    OpenScct.Server.Online.PlaylistEntry? NextInPlaylist => null;

    void SetPlan(OpenScct.Server.Online.SessionPlan plan) { }

    bool SidearmsUnrestricted => false;
    string ServerName { get; }

    /// <summary>The match the lobby sets up.</summary>
    OpenScct.Server.Online.LobbySetup Setup { get; }

    /// <summary>Whether the local player may change the setup.</summary>
    bool CanControl { get; }

    /// <summary>Whether the local player may launch once all are ready. Needs no right to change the setup.</summary>
    bool CanLaunch => CanControl;

    /// <summary>Whether the local player may moderate others: the host or a logged-in admin.</summary>
    bool CanModerate => IsHost;

    /// <summary>Whether the local map was checked and matches, which is required to be ready.</summary>
    bool HasReadyMap => true;

    /// <summary>Seconds left of the launch countdown, or 0.</summary>
    float Countdown { get; }

    IReadOnlyList<OnlineLobbyPlayer> Members { get; }

    IReadOnlyList<LobbyMessage> Messages { get; }

    /// <summary>The installed maps the host can pick (id and title).</summary>
    IReadOnlyList<(string Id, string Title)> Maps { get; }

    void Spectate();

    void ApplySetup(OpenScct.Server.Online.LobbySetup setup);

    /// <summary>A map's values for a mode, which the setup resets to when either changes.</summary>
    OpenScct.Server.Online.LobbySetup DefaultsFor(string map, OpenScct.Core.EGameMode mode);

    void Chat(string text, bool teamOnly);

    void Kick(int playerId);

    /// <summary>Kicks a player and bans the account, install id and address.</summary>
    void Ban(int playerId);

    /// <summary>Bans a player from voice chat for the visit, or lifts it.</summary>
    void SetVoiceBanned(int playerId, bool banned);

    /// <summary>A map's settings (its modes and their values), for the Session Parameters rows.</summary>
    OpenScct.Game.SBase.USMapSettings? MapSettings(string map);

    /// <summary>Whether the server is preparing bots for this map.</summary>
    bool PreparingBots => false;

    /// <summary>Whether the launch is preparing bots or counting down. The host can cancel it.</summary>
    bool Launching { get; }

    // ---- voice (spec/game/lobby-and-match-creation.md rules 16, 21 and 22) ----

    /// <summary>The local player's "Restrict Mic to Team".</summary>
    bool TeamVoiceOnly { get; }

    void SetTeamVoiceOnly(bool only);

    /// <summary>Sends the saved Armoury looks to the server. They are worn from the next round.</summary>
    void SendLook();

    /// <summary>The local player's volume for another player's voice, 0 to 2.</summary>
    float VoiceVolume(string playerName);

    void SetVoiceVolume(string playerName, float volume);

    bool VoiceMuted(string playerName);

    void SetVoiceMuted(string playerName, bool muted);

    /// <summary>Whether a player's voice is heard now. For the local player, whether it is transmitted.</summary>
    bool Speaking(string playerName);

    /// <summary>A line about the local microphone.</summary>
    string MicrophoneLine { get; }

    // ---- the setup's map, when the local player lacks it (docs/ONLINE.md "Missing maps") ----

    /// <summary>What to show about fetching the setup's map, or null when there is nothing to show.</summary>
    LobbyMapFetch? MapFetch { get; }

    /// <summary>Downloads and prepares the setup's map from the host's source.</summary>
    void StartMapFetch();

    void CancelMapFetch();

    /// <summary>Reloads the map list and checks the map once a download is done. Call every frame.</summary>
    void UpdateMapFetch();
}

/// <summary>The lobby's line about a map the local player lacks.</summary>
/// <param name="CanStart">Whether Download can be pressed.</param>
/// <param name="Running">Whether a download runs. The button is then Stop.</param>
public sealed record LobbyMapFetch(string Text, bool CanStart, bool Running, double Fraction, bool Problem);

/// <summary>The lobby of an offline or locally hosted match: the player and bots in a 2v2.</summary>
public sealed class LocalLobby : ILobbySession
{
    public const int PerSide = 2;

    private readonly List<LobbyPlayer> _players = new();
    private readonly PlayRequest _request;
    private readonly bool _hostedOnline;

    public LocalLobby(PlayRequest request, bool hostedOnline = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        _request = request;
        _hostedOnline = hostedOnline;
        _players.Add(new LobbyPlayer(request.PlayerName, request.Side, false, true, false));
        FillBots();
    }

    public bool IsHost => true;

    public string Map => _request.Map;

    public IReadOnlyList<LobbyPlayer> Players => _players;

    public string Status => _hostedOnline
        ? string.Create(CultureInfo.InvariantCulture, $"Hosting on port {_request.Port}")
        : "Offline match";

    public bool CanStart => _players.TrueForAll(p => p.IsBot || p.Ready) && Count(HudSide.Spy) > 0 && Count(HudSide.Merc) > 0;

    public event Action? Changed;

    public LobbyPlayer Local => _players.Find(p => p.IsLocal)!;

    public void SetSide(HudSide side)
    {
        int i = _players.FindIndex(p => p.IsLocal);
        _players[i] = _players[i] with { Side = side, Ready = false };
        FillBots();
        Changed?.Invoke();
    }

    public void SetReady(bool ready)
    {
        int i = _players.FindIndex(p => p.IsLocal);
        _players[i] = _players[i] with { Ready = ready };
        Changed?.Invoke();
    }

    public void Start(Godot.SceneTree tree)
    {
        if (!CanStart)
        {
            return;
        }

        PlayRequest request = _request with { Side = Local.Side, Bots = _players.Count - 1 };
        if (_hostedOnline)
        {
            PlayEntry.Current.Host(tree, request);
        }
        else
        {
            PlayEntry.Current.PlayOffline(tree, request);
        }
    }

    public void Leave()
    {
    }

    private int Count(HudSide side) => _players.FindAll(p => p.Side == side).Count;

    /// <summary>Bots fill each side up to <see cref="PerSide"/> players.</summary>
    private void FillBots()
    {
        _players.RemoveAll(p => p.IsBot);
        BotLineup lineup = BotLineup.FromText(OpenScctGame.Online.OnlineSettings.Current.HostBots);
        foreach (HudSide side in new[] { HudSide.Spy, HudSide.Merc })
        {
            byte team = (byte)(side == HudSide.Spy ? 0 : 1);
            int n = 1;
            while (Count(side) < PerSide && _players.Count < _request.Bots + 1)
            {
                _players.Add(new LobbyPlayer(BotLineupModel.NameOf(lineup[team, n]), side, true, false, true));
                n++;
            }
        }
    }
}
