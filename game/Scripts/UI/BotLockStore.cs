using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>The bot editor's locks on this PC (<c>user://bot-editor.cfg</c>). Smoke runs keep them in memory.</summary>
public static class BotLockStore
{
    private const string FilePath = "user://bot-editor.cfg", Section = "randomize", Key = "locks";

    private static BotLocks? _current;

    public static BotLocks Current => _current ??= Load();

    private static BotLocks Load()
    {
        string? saved = null;
        using var file = new ConfigFile();
        if (!SettingsStore.Isolated && file.Load(FilePath) == Error.Ok && file.HasSectionKey(Section, Key)) saved = file.GetValue(Section, Key).AsString();
        BotLocks locks = BotLocks.Parse(saved);
        locks.Changed += () => Save(locks);
        return locks;
    }

    private static void Save(BotLocks locks)
    {
        if (SettingsStore.Isolated) return;
        using var file = new ConfigFile();
        file.SetValue(Section, Key, locks.ToText());
        if (file.Save(FilePath) is var error && error != Error.Ok) GD.PushWarning($"The bot editor's locks were not saved ({error}).");
    }
}
