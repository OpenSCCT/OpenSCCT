using System;

namespace OpenScct.Server.Online;

/// <summary>
/// A named bot of the player's own library (docs/MENUS.md, "Bot profiles"). It belongs to a side and to no slot:
/// <see cref="Bot"/> always has number 1, and <see cref="For"/> gives it the number of the bot it is used for.
/// </summary>
public sealed record SavedBotProfile
{
    public const int MaxTitleLength = 32;

    public SavedBotProfile(string? title, BotProfile bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        Bot = (bot with { Team = (byte)(bot.Team & 1), Number = 1 }).Checked();
        Title = CleanTitle(title);
        if (Title.Length == 0) Title = Bot.Name.Length > 0 ? Bot.Name : DefaultTitle(Bot.Team);
    }

    /// <summary>The profile's name in the library, unlike <see cref="BotProfile.Name"/>, which is the bot's name in a match.</summary>
    public string Title { get; }

    public BotProfile Bot { get; }

    public BotProfile For(int number) => Bot with { Number = number };

    /// <summary>The same characters as a bot's name, up to <see cref="MaxTitleLength"/> of them.</summary>
    public static string CleanTitle(string? title) => BotProfile.CleanName(title, MaxTitleLength);

    public static string DefaultTitle(byte team) => team == 0 ? "Spy profile" : "Mercenary profile";
}
