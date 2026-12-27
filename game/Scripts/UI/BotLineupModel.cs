using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The Customize bots page's draft (docs/MENUS.md): the bots the session will have on each side. A side without bots
/// has one that can be prepared. Settings of any other bot stay in <see cref="Lineup"/> and show again when the session
/// has that bot. Godot-free: <see cref="BotLineupPanel"/> draws it.
/// </summary>
public sealed class BotLineupModel : BotEditModel
{
    private LobbySetup _setup;
    private (int Spies, int Mercs) _wanted;

    public BotLineupModel(BotLineup lineup, LobbySetup setup, int spies, int mercs)
    {
        ArgumentNullException.ThrowIfNull(lineup);
        ArgumentNullException.ThrowIfNull(setup);
        Original = Lineup = lineup;
        _setup = setup;
        _wanted = OnlineBotRoster.Wanted(setup, spies, mercs, setup.MaxPlayers);
        Slots = ListSlots();
        Selected = Slots[0];
    }

    public BotLineup Original { get; }

    public BotLineup Lineup { get; private set; }

    public bool IsChanged => !Lineup.Equals(Original);

    public IReadOnlyList<(byte Team, int Number)> Slots { get; private set; }

    public (byte Team, int Number) Selected { get; private set; }

    public override LobbySetup Rules => _setup;

    public override BotProfile Bot => Lineup[Selected.Team, Selected.Number];

    public override string OffMark => "off in this session";

    public override object? EditKey => Selected;

    /// <summary>The people on each side of a session on the Create Session page: the host, whom the lobby puts on the first side.</summary>
    public static (int Spies, int Mercs) HostAlone(LobbySetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return setup.Mode == EGameMode.GM_MercDeathMatch ? (0, 1) : (1, 0);
    }

    /// <summary>How many bots a side will have.</summary>
    public int Count(byte team) => team == 0 ? _wanted.Spies : _wanted.Mercs;

    /// <summary>False for the one bot of a side without bots, which can only be prepared.</summary>
    public bool InSession((byte Team, int Number) slot) => slot.Number <= Count(slot.Team);

    /// <summary>The setup or the people changed while the page is open. A selected bot that leaves gives way to the last one of its side.</summary>
    public void Update(LobbySetup setup, int spies, int mercs)
    {
        ArgumentNullException.ThrowIfNull(setup);
        (int, int) wanted = OnlineBotRoster.Wanted(setup, spies, mercs, setup.MaxPlayers);
        if (wanted == _wanted && setup == _setup) return;
        _setup = setup;
        _wanted = wanted;
        Slots = ListSlots();
        if (!Slots.Contains(Selected)) Selected = Slots.Last(s => s.Team == Selected.Team);
        Notify();
    }

    private (byte Team, int Number)[] ListSlots() =>
        [.. new byte[] { 0, 1 }.SelectMany(team => Enumerable.Range(1, Math.Max(1, Count(team))).Select(n => (team, n)))];

    public void Select((byte Team, int Number) slot)
    {
        if (Slots.Contains(slot) && slot != Selected)
        {
            Selected = slot;
            Notify();
        }
    }

    public override void Set(BotProfile bot)
    {
        Lineup = Lineup.With(bot);
        Notify();
    }

    /// <summary>Gives the selected bot everything in a profile of its side.</summary>
    public void Apply(SavedBotProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Bot.Team == Selected.Team) Set(profile.For(Selected.Number));
    }

    public void Reset() => Set(new BotProfile(Selected.Team, Selected.Number));

    /// <summary>Every bot back to the default, those the session does not have included: nothing may come back later.</summary>
    public void ResetAll()
    {
        Lineup = BotLineup.Empty;
        Notify();
    }

    public void Randomize(Random random)
    {
        Lineup = Lineup.With(RandomBot(Bot, Names, random));
        Notify();
    }

    public void RandomizeAll(Random random)
    {
        foreach ((byte team, int number) in Slots) Lineup = Lineup.With(RandomBot(Lineup[team, number], Names, random));
        Notify();
    }

    private IEnumerable<string> Names => Lineup.Customized.Select(b => b.Name);
}
