using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Hud;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;
using LobbyPlayer = OpenScctGame.UI.LobbyPlayer;

namespace OpenScctGame.Smoke;

internal sealed class FixtureLobby : IOnlineLobbySession
{
    public OpenScct.Net.Scoreboards.RoundScoreboard? LastScoreboard { get; set; }
    public int LastScoreboardLocalParticipantId { get; set; } = -1;
    public bool CanControl { get; set; } = true;
    public bool SidearmsUnrestricted { get; set; }
    public bool Dedicated { get; set; }
    public BotLineup? BotLineup { get; set; } = OpenScct.Server.Online.BotLineup.Empty;
    public void SetBotLineup(BotLineup lineup) => BotLineup = lineup;
    public SessionPlan? Plan { get; set; } = SessionPlan.Default;
    public PlaylistEntry? NextInPlaylist { get; set; }
    public void SetPlan(SessionPlan plan) => Plan = plan;
    public bool IsHost => CanControl && !Dedicated;
    public bool CanLaunch => CanControl || (Dedicated && _members[0].Side is not null);
    public LobbySetup Setup { get; set; } = new() { Map = "TestBox", TimeLimit = 10, SpyLives = 3, MercLives = 3,
        Bots = BotFill.Custom, SpyBots = 1, MercBots = 0,
        Alternate = AlternateRules.Default with { On = true } };
    public string Map => Setup.Map;
    public string Status => "Offline practice";
    public string ServerName => "Lobby layout test";
    public bool CanStart => !Dedicated || _members.All(p => p.Side is null || p.Ready);
    public bool Launching { get; set; }
    public float Countdown { get; set; }
    public bool TeamVoiceOnly { get; private set; }
    public bool RecordDemos { get; private set; }
    public string DemoRecordingStatus => RecordDemos ? "Your matches will be saved to Demos." : "Recording is off.";
    public string MicrophoneLine => "Microphone ready";
    public LobbyMapFetch? Fetch { get; set; }
    public LobbyMapFetch? MapFetch => Fetch;
    public int Kicks { get; private set; }
    private float _volume = 1;
    public bool LastTeamChat { get; private set; }
    public string LastChat { get; private set; } = "";
    private readonly List<OnlineLobbyPlayer> _members = new()
    {
        new(1, "You", HudSide.Spy, false, true, true, 0, ""),
        new(2, "A player with a deliberately long display name", HudSide.Merc, true, false, false, 42, ""),
        new(3, "Bot", HudSide.Spy, true, false, false, 0, "", IsBot: true),
        new(4, "Spectator", null, false, false, false, 65, ""),
    };
    public IReadOnlyList<OnlineLobbyPlayer> Members => _members;
    internal string? Talking { get; set; }
    internal USMapSettings? Settings { get; set; }
    /// <summary>Another roster. The local player is the first.</summary>
    internal void Load(params OnlineLobbyPlayer[] members) { _members.Clear(); _members.AddRange(members); Notify(); }
    internal void AddRemotePlayer()
    {
        _members.Add(new(9, "New remote player", HudSide.Merc, false, false, false, 42, ""));
        Notify();
    }
    public void FillCapacityRoster()
    {
        Setup = Setup with { MaxPlayers = 24, Bots = BotFill.Off };
        _members.Clear();
        for (int id = 1; id <= 26; id++)
            _members.Add(new(id, "Player " + id, id <= 12 ? HudSide.Spy : id <= 24 ? HudSide.Merc : null,
                true, id == 1, id == 1, 42, ""));
    }
    public IReadOnlyList<LobbyPlayer> Players => _members.Where(p => p.Side is not null).Select(p => new LobbyPlayer(p.Name, p.Side!.Value, p.Ready, p.IsLocal, p.IsBot)).ToArray();
    public IReadOnlyList<LobbyMessage> Messages { get; set; } = Array.Empty<LobbyMessage>();
    public IReadOnlyList<(string Id, string Title)> Maps { get; init; } = new[] { ("TestBox", "Test Box") };
    public event Action? Changed;
    public void Notify() => Changed?.Invoke();
    public void SetSide(HudSide side) { _members[0] = _members[0] with { Side = side, Ready = false }; Notify(); }
    public void SetReady(bool ready) { _members[0] = _members[0] with { Ready = ready }; Notify(); }
    public void Spectate() { _members[0] = _members[0] with { Side = null }; Notify(); }
    public void ApplySetup(LobbySetup setup) { Setup = setup; Notify(); }
    public LobbySetup DefaultsFor(string map, EGameMode mode) => new() { Map = map, Mode = mode };
    public USMapSettings? MapSettings(string map) => Settings;
    public void Start(SceneTree tree) { Launching = !Launching; Notify(); }
    public int Leaves { get; private set; }
    public void Leave() { Leaves++; }
    public void Chat(string text, bool teamOnly) { LastChat = text; LastTeamChat = teamOnly; }
    public void Kick(int id) { Kicks++; }
    public void Ban(int id) { }
    public void SetVoiceBanned(int id, bool banned) { }
    public void SendLook() { }
    public void SetTeamVoiceOnly(bool only) { TeamVoiceOnly = only; Notify(); }
    public void SetRecordDemos(bool record) { RecordDemos = record; Notify(); }
    public float VoiceVolume(string name) => _volume;
    public void SetVoiceVolume(string name, float volume) { _volume = volume; }
    private bool _muted;
    public bool VoiceMuted(string name) => _muted;
    public void SetVoiceMuted(string name, bool muted) { _muted = muted; }
    public bool Speaking(string name) => name == Talking;
    public void StartMapFetch() { }
    public void CancelMapFetch() { }
    public void UpdateMapFetch() { }
}
