using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Core;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>Who can join a session that is being set up.</summary>
public enum SessionAccess { Everyone, Password, Offline }

/// <summary>
/// The words and small rules of the "In the light" Create a session page, without Godot so they are tested alone. The
/// session's own rules are <see cref="CreateSessionModel"/>.
/// </summary>
public static class SessionDraft
{
    /// <summary>The rules that sit under "Match Configuration". The page itself shows the others.</summary>
    public static IReadOnlyList<SessionRow> MoreRules { get; } =
    [
        SessionRow.SpyLives, SessionRow.MercLives, SessionRow.Respawn, SessionRow.ActiveDisks, SessionRow.DisksToTake,
        SessionRow.Revenge, SessionRow.GamesInARow, SessionRow.RandomMap, SessionRow.AutoBalance, SessionRow.VoiceChat,
        SessionRow.VoiceInLobby, SessionRow.Practice, SessionRow.Alternate,
    ];

    public static SessionAccess AccessOf(bool offline, string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        return offline ? SessionAccess.Offline : password.Length > 0 ? SessionAccess.Password : SessionAccess.Everyone;
    }

    /// <summary>
    /// The last session's setup as a new one starts from it. Practice and the alternate rules are chosen for one session
    /// and start off. What was set under the alternate rules is there when they are switched on again.
    /// </summary>
    public static LobbySetup StartFrom(LobbySetup last)
    {
        ArgumentNullException.ThrowIfNull(last);
        return last with { Practice = false, Alternate = last.Alternate with { On = false } };
    }

    /// <summary>The password the session gets: a typed one is not used while everyone may join.</summary>
    public static string PasswordFor(SessionAccess access, string typed) => access == SessionAccess.Everyone ? string.Empty : typed;

    /// <summary>Who finds the session, in one line.</summary>
    public static string AccessHint(SessionAccess access, bool server, bool listed) => (access, server, listed) switch
    {
        (SessionAccess.Offline, _, _) => "Not online. People on your network or with your address can join. Progress stays on this PC.",
        (_, false, _) => "No session server is set. People on your network or with your address can join.",
        (_, _, false) => "Not listed. People on your network or with your address can join.",
        (SessionAccess.Password, _, _) => "Listed for everyone. Only people with the password get in.",
        _ => "Listed for everyone under Find a session.",
    };

    /// <summary>How many of the rules under "Match Configuration" differ from the map's.</summary>
    public static string RulesNote(CreateSessionModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        int changed = MoreRules.Count(row => model.Visible(row) && !model.IsMapDefault(row));
        return changed == 0 ? "Map defaults" : string.Create(CultureInfo.InvariantCulture, $"{changed} changed");
    }

    /// <summary>What Create session starts.</summary>
    public static string Summary(CreateSessionModel model, string map)
    {
        ArgumentNullException.ThrowIfNull(model);
        LobbySetup s = model.Setup;
        string time = s.TimeLimit switch { 0 => "no time limit", 1 => "1 minute", _ => string.Create(CultureInfo.InvariantCulture, $"{s.TimeLimit} minutes") };
        return string.Create(CultureInfo.InvariantCulture, $"{LobbySetup.ModeName(s.Mode)} on {map}, up to {s.MaxPlayers} players, {time}. {Bots(s)}");
    }

    internal static string Bots(LobbySetup s)
    {
        bool mercsOnly = s.Mode == EGameMode.GM_MercDeathMatch;
        return s.Bots switch
        {
            BotFill.Fill => "Bots hold the empty player slots until people arrive.",
            BotFill.PerSide when mercsOnly => Count(s.BotsPerSide * 2, "mercenary bot") + ".",
            BotFill.PerSide => Count(s.BotsPerSide, "bot") + " on each side.",
            BotFill.Custom when mercsOnly => Count(s.MercBots, "mercenary bot") + ".",
            BotFill.Custom => Count(s.SpyBots, "spy bot") + " and " + Count(s.MercBots, "mercenary bot").Replace("No ", "no ", StringComparison.Ordinal) + ".",
            _ => "Empty player slots stay open.",
        };
    }

    private static string Count(int n, string one) => n == 0 ? "No " + one + "s" : string.Create(CultureInfo.InvariantCulture, $"{n} {one}{(n == 1 ? "" : "s")}");
}
