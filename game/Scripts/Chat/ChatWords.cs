using System;
using System.Text;

namespace OpenScctGame.Chat;

/// <summary>A chat line as it is read aloud.</summary>
public static class ChatWords
{
    /// <summary>A longer message is cut, so one player cannot keep the voice busy.</summary>
    public const int Longest = 160;

    public static string Of(string sender, string text, bool team) => Of(sender, text, team ? " to team: " : " says: ");

    /// <summary>A line the player read by tapping the enemy.</summary>
    public static string OfHacked(string sender, string text) => Of(sender, text, " on hacked comms: ");

    private static string Of(string sender, string text, string how)
    {
        ArgumentNullException.ThrowIfNull(sender);
        string words = Plain(text);
        if (words.Length == 0) return "";
        string name = Plain(sender);
        return name.Length == 0 ? words : name + how + words;
    }

    /// <summary>Without control characters, and with long runs of one character shortened.</summary>
    private static string Plain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var plain = new StringBuilder();
        int run = 0;
        char last = '\0';
        foreach (char c in text)
        {
            char shown = char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c;
            run = shown == last ? run + 1 : 1;
            last = shown;
            if (run > (shown == ' ' ? 1 : 3)) continue;
            plain.Append(shown);
            if (plain.Length == Longest) break;
        }

        return plain.ToString().Trim();
    }
}
