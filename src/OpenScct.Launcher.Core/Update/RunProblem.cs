using System;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;

namespace OpenScct.Launcher.Update;

/// <summary>What to tell the player when an operation ended early.</summary>
/// <param name="Message">What went wrong.</param>
/// <param name="CanRetry">Whether the same button may well work the next time. False for a release that must not be installed.</param>
public sealed record RunProblem(string Message, bool CanRetry)
{
    /// <summary>Whether the player stopped the operation. A timeout ends with the same exception, and nobody pressed anything then.</summary>
    public static bool IsStop(Exception exception, CancellationToken player) => exception is OperationCanceledException && player.IsCancellationRequested;

    /// <summary>The message for an expected failure, or null for a bug that should not be hidden.</summary>
    public static RunProblem? From(Exception exception) => exception switch
    {
        OperationCanceledException or TimeoutException => new("The download server did not answer in time. Check your internet connection.", true),
        UpdateRejectedException => new(exception.Message, false),
        HttpRequestException { StatusCode: { } status } => new($"The download server answered with an error ({(int)status} {status}).", true),
        HttpRequestException => new($"The download server could not be reached ({exception.Message}).", true),
        IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or Win32Exception or JsonException
            => new(exception.Message, true),
        _ => null,
    };
}
