using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server.Online;

namespace OpenScctGame.Online;

/// <summary>
/// Puts the demos of matches hosted on this PC online, so their players can download them from Match history without the
/// host (docs/ONLINE.md, "Demos"). Each demo is copied first: the upload goes on after the host closes the session, and
/// what the game's end cut short is sent at the next start.
/// </summary>
public static class HostedDemoUploads
{
    /// <summary>After this the round's players have stopped looking, and the master would keep it only days longer.</summary>
    private static readonly TimeSpan KeepTrying = TimeSpan.FromDays(2);

    private const int Attempts = 3;

    private static string Folder => ProjectSettings.GlobalizePath("user://demo-uploads");

    /// <summary>The upload for a session hosted now (main thread), or null: no master, signed out, or a smoke run.</summary>
    public static Func<string, Task<bool>>? ForSession(HostRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (AccountSettings.Isolated || request.MasterUrl is not { Length: > 0 } || Connection() is not { } connect) return null;
        string folder = Folder;
        return path =>
        {
            string copy = Path.Combine(folder, Guid.NewGuid().ToString("N") + DemoFile.Extension);
            try
            {
                Directory.CreateDirectory(folder);
                File.Copy(path, copy);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                GD.PushWarning("SVM_DEMO the match demo could not be prepared for its upload: " + e.Message);
                return Task.FromResult(false);
            }

            return Task.Run(() => Send(connect, copy, Attempts));
        };
    }

    /// <summary>Sends what an earlier run left behind (main thread, at the start of the game).</summary>
    public static void Resume()
    {
        if (AccountSettings.Isolated || Connection() is not { } connect) return;
        string folder = Folder;
        _ = Task.Run(async () =>
        {
            try
            {
                if (!Directory.Exists(folder)) return;
                foreach (string file in Directory.GetFiles(folder, "*" + DemoFile.Extension))
                {
                    if (DateTime.UtcNow - File.GetCreationTimeUtc(file) > KeepTrying) File.Delete(file);
                    else await Send(connect, file, attempts: 1).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                GD.Print("SVM_DEMO unfinished uploads were not looked at: " + e.Message);
            }
        });
    }

    /// <summary>Makes clients for the account signed in now. Settings belong to the main thread, uploads do not.</summary>
    private static Func<MasterClient>? Connection()
    {
        OnlineSettings online = OnlineSettings.Current;
        AccountSettings account = AccountSettings.Current;
        if (!AccountService.HasMaster || !account.SignedIn) return null;
        string url = online.MasterUrl, token = account.Token;
        string? invite = online.InviteKey.Length > 0 ? online.InviteKey : null;
        return () => new MasterClient(url, invite) { SessionToken = token };
    }

    private static async Task<bool> Send(Func<MasterClient> connect, string file, int attempts)
    {
        for (int attempt = 1; ; attempt++)
        {
            DemoUploadResult result;
            string message;
            try
            {
                using MasterClient client = connect();
                (result, message) = await DemoUploads.SendRoundAsync(client, file).ConfigureAwait(false);
            }
            catch (ArgumentException e)
            {
                (result, message) = (DemoUploadResult.Refused, e.Message);
            }

            GD.Print($"SVM_DEMO hosted demo upload: {result} ({message})");
            if (result != DemoUploadResult.Failed)
            {
                try { File.Delete(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.Print("SVM_DEMO " + e.Message); }
                return result == DemoUploadResult.Done;
            }

            if (attempt >= attempts) return false;
            await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
    }
}
