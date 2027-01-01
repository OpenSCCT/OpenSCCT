using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Server;
using OpenScct.Server.Online;

namespace OpenScct.Bots;

/// <summary>
/// The bots of an online round (docs/ONLINE.md, "Bots"). They log in before the first world tick and report ready like
/// loaded clients. They have no connection, so the voice relay never routes them.
/// </summary>
public sealed class OnlineServerBots : IOnlineBotRunner
{
    private readonly ServerBots _bots;
    private readonly List<OnlineBot> _roster;

    private OnlineServerBots(ServerHost host, MapCatalog maps, IReadOnlyList<OnlineBot> roster, AiNavCache nav)
    {
        _roster = new List<OnlineBot>(roster);
        var specs = new List<ServerBotSpec>(roster.Count);
        foreach (OnlineBot b in roster)
        {
            specs.Add(SpecOf(b));
        }

        _bots = new ServerBots(host, new ServerBotSettings
        {
            Bots = specs,
            Nav = nav,
            Maps = maps,
        });
        try
        {
            // Building navigation for a new map can take tens of seconds. Do it here, before the server accepts clients
            // and starts their loading timeout.
            _bots.LoginAll();
        }
        catch
        {
            _bots.Dispose();
            throw;
        }
    }

    private static ServerBotSpec SpecOf(OnlineBot bot) => new(bot.Name, bot.Team, AiDifficulty.For(bot.Skill).With(bot.Traits))
    {
        ExtraOptions = bot.LoginOptions, Style = bot.Style, Gear = bot.Gear,
    };

    /// <summary>The bots' log (login failures).</summary>
    public IReadOnlyList<string> Log => _bots.Log;

    /// <summary>The bots in play.</summary>
    public IReadOnlyList<AiController> Bots => _bots.Bots;

    public bool Stopped { get => _bots.Stopped; set => _bots.Stopped = value; }

    public PlayerController? Add(OnlineBot bot)
    {
        var pc = _bots.Add(SpecOf(bot));
        if (pc is not null) _roster.Add(bot);
        return pc;
    }

    public void Remove(int id)
    {
        if (ControllerOf(id) is { } pc) _bots.Remove(pc);
        _roster.RemoveAll(b => b.Id == id);
    }

    public bool ChangeTeam(OnlineBot bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        if (ControllerOf(bot.Id) is not { } pc || !_bots.ChangeTeam(pc, bot.Team, SpecOf(bot))) return false;
        _roster[_roster.FindIndex(b => b.Id == bot.Id)] = bot;
        return true;
    }

    /// <summary>A factory for <see cref="OnlineServerSettings.Bots"/> that keeps each map's navigation.</summary>
    public static OnlineBotFactory Factory(AiNavCache? nav = null)
    {
        AiNavCache cache = nav ?? new AiNavCache();
        return (host, maps, bots) =>
        {
            ArgumentNullException.ThrowIfNull(host);
            ArgumentNullException.ThrowIfNull(bots);
            return new OnlineServerBots(host, maps, bots, cache);
        };
    }

    /// <summary>Prepares navigation on a worker. Pass the same cache to <see cref="Factory"/>.</summary>
    public static OnlineBotPreparation Preparation(AiNavCache nav)
    {
        ArgumentNullException.ThrowIfNull(nav);
        return (maps, map, activationMask) => Task.Run(() => nav.Prepare(maps, map, activationMask: activationMask));
    }

    public PlayerController? ControllerOf(int id)
    {
        foreach (OnlineBot b in _roster)
        {
            if (b.Id == id)
            {
                return FindByName(b.Name);
            }
        }

        return null;
    }

    private PlayerController? FindByName(string name)
    {
        foreach (AiController bot in _bots.Bots)
        {
            if (bot.Controller.PlayerReplicationInfo is { } pri && string.Equals(pri.PlayerName, name, StringComparison.Ordinal))
            {
                return bot.Controller;
            }
        }

        return null;
    }

    public void Dispose() => _bots.Dispose();
}
