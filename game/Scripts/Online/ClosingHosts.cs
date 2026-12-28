using System;
using System.Threading.Tasks;
using Godot;

namespace OpenScctGame.Online;

/// <summary>
/// Closes a game or hub this PC hosted without holding the game's frame: telling the players, taking it off the master
/// and off the router takes from half a second to several. The next host waits for it, since it wants the same port,
/// and so does the end of the program. Main thread only.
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
