namespace OpenScctGame.Audio;

/// <summary>
/// Keeps test runs silent on the machine they run on: any <c>--svm-smoke</c> run and any run with
/// <c>SVM_AUDIO_MUTE=1</c> has its Master bus 80 dB down. The buses still mix, so audio checks can meter them.
/// <c>SVM_AUDIO_MUTE=0</c> lets a smoke run be heard.
/// </summary>
public static class TestMute
{
    private static bool? s_wanted;

    public static bool Wanted => s_wanted ??= Decide(System.Environment.GetEnvironmentVariable("SVM_AUDIO_MUTE"),
        System.Array.Exists(Godot.OS.GetCmdlineUserArgs(), arg => arg.StartsWith(LaunchOptions.SmokePrefix, System.StringComparison.Ordinal)));

    /// <summary>The variable decides when it is set. Without it a smoke run is quiet and a player's game is not.</summary>
    public static bool Decide(string? variable, bool smoke) => variable switch
    {
        "1" or "true" => true,
        "0" or "false" => false,
        _ => smoke,
    };

    /// <summary>Turns the output down before anything plays.</summary>
    public static void Apply()
    {
        if (Wanted) AudioPeaks.Quiet();
    }
}
