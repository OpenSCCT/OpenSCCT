using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Launch;

namespace OpenScct.Launcher.Shell;

/// <summary>What a launcher was started with.</summary>
/// <param name="Request">A website link, or null.</param>
/// <param name="AfterUpdate">The launcher before this one has just replaced itself and may still be closing.</param>
/// <param name="Invalid">An argument this launcher does not know.</param>
public sealed record LauncherArguments(LauncherRequest? Request, bool AfterUpdate, bool Invalid)
{
    public const string AfterUpdateFlag = "--after-update";
    private const string UnrealLink = "openscct://edition/unreal";

    public static LauncherArguments Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        LauncherRequest? request = null;
        bool after = false, invalid = false;
        foreach (string argument in arguments)
        {
            LauncherRequest? link = string.Equals(argument, UnrealLink, StringComparison.OrdinalIgnoreCase) ? new(LauncherRequestKind.UnrealEdition)
                : WebJoinRequest.TryParse(argument, out string? server) ? new(LauncherRequestKind.Join, server)
                : WebMapRequest.TryParse(argument, out string? map) ? new(LauncherRequestKind.Map, map) : null;
            if (argument == AfterUpdateFlag) after = true;
            else if (link is not null && request is null) request = link;
            else invalid = true;
        }

        return new LauncherArguments(request, after, invalid);
    }

    /// <summary>The arguments that hand a link to a launcher that takes over.</summary>
    internal static IReadOnlyList<string> ForRestart(LauncherRequest? open) => open?.Kind switch
    {
        LauncherRequestKind.Join => [AfterUpdateFlag, WebJoinRequest.UriPrefix + open.Value],
        LauncherRequestKind.Map => [AfterUpdateFlag, WebMapRequest.UriPrefix + open.Value],
        LauncherRequestKind.UnrealEdition => [AfterUpdateFlag, UnrealLink],
        _ => [AfterUpdateFlag],
    };
}

/// <summary>Links between two starts of the launcher. The second one sends its link, or "come to the front", to the first and ends.</summary>
public static class LauncherLinks
{
    private const string Show = "Show", Unreal = "Unreal";

    /// <summary>False when the running launcher did not answer.</summary>
    /// <param name="scope">Empty for the player's launcher. A test run adds its own ending to the names, so the two never talk.</param>
    public static Task<bool> SendAsync(LauncherRequest request, string scope = "")
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Kind switch
        {
            LauncherRequestKind.Join => WebJoinPipe.SendAsync(WebJoinPipe.LauncherName + scope, request.Value!),
            LauncherRequestKind.Map => WebJoinPipe.SendAsync(WebJoinPipe.MapsName + scope, request.Value!),
            LauncherRequestKind.UnrealEdition => WebJoinPipe.SendAsync(WebJoinPipe.EditionName + scope, Unreal),
            _ => WebJoinPipe.SendAsync(WebJoinPipe.EditionName + scope, Show),
        };
    }

    /// <param name="receive">Called on any thread: pass the request on with <see cref="ILauncherPlatform.Post"/>.</param>
    public static Task ListenAsync(Action<LauncherRequest> receive, CancellationToken cancel, string scope = "") => Task.WhenAll(
        WebJoinPipe.ListenAsync(id => receive(new LauncherRequest(LauncherRequestKind.Join, id)), cancel, WebJoinPipe.LauncherName + scope),
        WebJoinPipe.ListenAsync(code => receive(new LauncherRequest(LauncherRequestKind.Map, code)), cancel, WebJoinPipe.MapsName + scope),
        WebJoinPipe.ListenAsync(name => receive(new LauncherRequest(name == Unreal ? LauncherRequestKind.UnrealEdition : LauncherRequestKind.Show)), cancel, WebJoinPipe.EditionName + scope));
}
