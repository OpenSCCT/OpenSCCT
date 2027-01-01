using System;
using System.Threading.Tasks;
using Godot;

namespace OpenScctGame.Online;

/// <summary>
/// Closes a hosted game in the background, because telling the players, the master and the router can take seconds. The
/// next host and the program's end wait for it: the port must be free. Main thread only.
/// </summary>
internal static class ClosingHosts
{
    private static readonly TimeSpan s_longest = TimeSpan.FromSeconds(8);

    private static Task s_closing = Task.CompletedTask;

    public static void Close(IDisposable host)
    {
        ArgumentNullException.ThrowIfNull(host);
        s_closing = s_closing.ContinueWith(_ =>
        {
            try
            {
                host.Dispose();
            }
#pragma warning disable CA1031 // The host is gone either way; the player is back in the menu.
            catch (Exception e)
#pragma warning restore CA1031
            {
                GD.PushError("Closing the hosted game: " + e);
            }
        }, TaskScheduler.Default);
    }

    public static void Wait() => s_closing.Wait(s_longest);
}
