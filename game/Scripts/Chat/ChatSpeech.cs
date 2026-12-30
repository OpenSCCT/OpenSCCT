using System;
using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.Chat;

/// <summary>Reads received chat aloud with the system's own voice, when the Accessibility page asks for it.</summary>
public static class ChatSpeech
{
    private static string? s_voice;

    /// <summary>What was last handed to the voice, for checks.</summary>
    public static string LastSpoken { get; private set; } = "";

    public static void Speak(ChatEntry entry, int localId)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Channel == ChatChannel.System || localId != 0 && entry.SenderId == localId) return;
        Speak(entry.Channel == ChatChannel.Hacked ? ChatWords.OfHacked(entry.SenderName, entry.Text)
            : ChatWords.Of(entry.SenderName, entry.Text, entry.Channel == ChatChannel.Team));
    }

    public static void Speak(string words)
    {
        AccessibilitySettings settings = AccessibilityView.Current;
        if (!settings.SpeakChat || words.Length == 0) return;
        LastSpoken = words;
        Say(words, settings, interrupt: false);
    }

    /// <summary>A sample with settings that are not in force yet. False when the system has no voice.</summary>
    public static bool Test(AccessibilitySettings settings) => Say("Raven says: ready when you are", settings, interrupt: true);

    public static void Stop()
    {
        if (s_voice is not null) DisplayServer.TtsStop();
    }

    private static bool Say(string words, AccessibilitySettings settings, bool interrupt)
    {
        if (!DisplayServer.HasFeature(DisplayServer.Feature.TextToSpeech)) return false;
        s_voice ??= Voice();
        if (s_voice is null) return false;
        DisplayServer.TtsSpeak(words, s_voice, settings.SpeakChatVolume, 1f, settings.SpeakChatSpeed / 100f, 0, interrupt);
        return true;
    }

    private static string? Voice()
    {
        string[] voices = DisplayServer.TtsGetVoicesForLanguage(OS.GetLocaleLanguage());
        if (voices.Length == 0) voices = DisplayServer.TtsGetVoicesForLanguage("en");
        return voices.Length > 0 ? voices[0] : null;
    }
}
