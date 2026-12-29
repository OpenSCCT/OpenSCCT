using System;
using OpenScct.Game.AI;

namespace OpenScct.Server.Online;

/// <summary>The host's customized bots in the session (docs/ONLINE.md, "Customized bots").</summary>
public sealed partial class OnlineServer
{
    /// <summary>Kept across maps, modes, setups and rounds. Everything in it has been checked.</summary>
    public BotLineup BotLineup { get; private set; }

    /// <summary>A new row for the side's lowest free bot number.</summary>
    private SessionPlayer NewBot(int id, byte team)
    {
        int number = FreeBotNumber(team);
        return new SessionPlayer(id, BotName(team, number, null), 0)
        {
            IsBot = true, Team = team, BotNumber = number, Ready = true, Map = MapState.Ok,
        };
    }

    private int FreeBotNumber(byte team)
    {
        int number = 1;
        while (_players.Exists(p => p.IsBot && p.Team == team && p.BotNumber == number))
        {
            number++;
        }

        return number;
    }

    /// <summary>The host's name for the bot, else its usual one; made unique among everyone else in the session.</summary>
    private string BotName(byte team, int number, SessionPlayer? self) =>
        BotLineup[team, number].Name is { Length: > 0 } chosen
            ? UniqueName(chosen, self)
            : UniqueName(OnlineBotRoster.NameOf(team, number), self);

    /// <summary>
    /// The bot as this round's map logs it in. In a revenge pair's second game it plays the other side: it keeps its
    /// name, skill, style and traits, and takes the look and kit of the bot with its number on that side.
    /// </summary>
    private OnlineBot BotFor(SessionPlayer p, ServerHost host)
    {
        BotProfile own = BotLineup[p.Team, p.BotNumber];
        BotProfile worn = SidesSwapped(host) ? BotLineup[(byte)(1 - p.Team), p.BotNumber] : own;
        string options = SeriesOptions(host.Game) + (worn.Look.IsDefault ? string.Empty : "?SvmLook=" + worn.Look.ToHex());
        return new OnlineBot(p.Id, p.Name, p.Team, own.Skill ?? Setup.BotSkill, options) { Style = own.Style, Traits = own.Traits, Gear = worn.Gear };
    }

    /// <summary>The round on <paramref name="host"/> is a revenge pair's second game (SGameInfo.Login swaps the sides).</summary>
    private static bool SidesSwapped(ServerHost host) => host.Game?.MatchInfo is { Revenge: true, GamesInARow: < 2 };

    /// <summary>Someone who may change the setup sent one bot (<c>botcfg</c>). An unusable line changes nothing.</summary>
    private void ChangeBot(string text)
    {
        if (BotProfile.Parse(text) is not { } bot || bot == BotLineup[bot.Team, bot.Number])
        {
            return;
        }

        BotLineup = BotLineup.With(bot);
        Send(null, SessionProtocol.Line("botcfg", bot.ToText()));
        RenameBots();
    }

    /// <summary>In the lobby only: a running round knows its bots by name.</summary>
    private void RenameBots()
    {
        if (Phase != Net.Discovery.SessionPhase.Lobby || _travel is not null)
        {
            return;
        }

        bool changed = false;
        foreach (SessionPlayer p in _players)
        {
            if (p.IsBot && BotName(p.Team, p.BotNumber, p) is var name && name != p.Name)
            {
                p.Name = name;
                BroadcastPlayer(p);
                changed = true;
            }
        }

        if (changed)
        {
            Master?.HeartbeatSoon();
        }
    }

    /// <summary>For a player entering a map: that this server takes customized bots (older ones say nothing), then the bots.</summary>
    private void SendBotLineup(SessionPlayer to)
    {
        Send(to, SessionProtocol.Line("botcfg"));
        foreach (BotProfile bot in BotLineup.Customized)
        {
            Send(to, SessionProtocol.Line("botcfg", bot.ToText()));
        }
    }
}
