using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Update;
using OpenScct.Maps;

namespace OpenScct.Launcher.Shell;

/// <summary>A reason the work cannot go on, in words for the player.</summary>
internal sealed class ShellException(string message) : Exception(message);

/// <summary>Turns an exception into a sentence for the player. The technical text goes to the log.</summary>
internal static class Problems
{
    public const string Lost = "The connection was lost.";
    public const string NoAnswer = "The download server did not answer in time.";

    public static string Text(Exception problem) => problem switch
    {
        AggregateException { InnerException: { } inner } => Text(inner),
        ShellException or InUseException => problem.Message,
        OperationCanceledException or TimeoutException => NoAnswer,
        _ when ContentStore.IsDiskFull(problem) => "The disk is full. Free some space, then try again.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone } => "The download is not on the server any more. Check for updates, then try again.",
        HttpRequestException { StatusCode: { } status } => $"The download server answered with an error ({(int)status}).",
        HttpRequestException or HttpIOException or SocketException => Lost,
        UpdateRejectedException => Rejected(problem.Message),
        _ when IsOurs(problem) => Ours(problem),
        IOException when ContentStore.IsConnectionLost(problem) || problem.InnerException is SocketException => Lost,
        UnauthorizedAccessException => "Access to a file was denied. Close programs that may use it, then try again.",
        FileNotFoundException or DirectoryNotFoundException => "A file is missing.",
        IOException when (problem.HResult & 0xffff) is 32 or 33 => "Another program is using a file. Close it, then try again.",
        EndOfStreamException => "A file is not complete.",
        IOException => "A file could not be read or written.",
        InvalidDataException or JsonException => "A downloaded file could not be read.",
        Win32Exception { NativeErrorCode: 1223 } => "The Windows permission prompt was declined.",
        Win32Exception => "The program could not be started.",
        _ => "Something went wrong. Details are in the launcher's log.",
    };

    /// <summary>The same connection may well carry on where it stopped.</summary>
    public static bool IsConnection(Exception problem) => problem is OperationCanceledException or TimeoutException or HttpRequestException or HttpIOException
        || ContentStore.IsConnectionLost(problem) || problem.InnerException is { } inner && IsConnection(inner);

    /// <summary>Why a release list is old or missing, or null.</summary>
    public static string? Text(ReleaseFeed feed) => feed switch
    {
        { Problem: null } => null,
        { RateLimitReset: { } until } => $"GitHub allows no more checks until {until.ToLocalTime():t}.",
        { RepositoryNotFound: true } => "The releases could not be found on GitHub.",
        { Problem: var text } when text.StartsWith("GitHub answered", StringComparison.Ordinal) => "GitHub answered with an error. Try again later.",
        { Problem: var text } when text.StartsWith("GitHub did not", StringComparison.Ordinal) => "GitHub did not answer in time.",
        _ => "GitHub could not be reached. Check your internet connection.",
    };

    private static string Rejected(string text) =>
        text.Contains("could not be patched", StringComparison.Ordinal) ? "A file of the update could not be built. Try again."
        : text.Contains("does not match", StringComparison.Ordinal) ? "The download was damaged and has been deleted. Try again."
        : text.Contains("checksum", StringComparison.Ordinal) || text.Contains("SHA-256", StringComparison.Ordinal) ? "This release cannot be verified yet. Try again later."
        : text;

    /// <summary>A sentence this project wrote. It can carry the system's text at its end.</summary>
    private static string Ours(Exception problem)
    {
        string text = problem.Message;
        if (problem.InnerException is not { Message.Length: > 3 } inner) return text;
        int at = text.IndexOf(inner.Message, StringComparison.Ordinal);
        return at < 0 || text == inner.Message ? text : text[..at] + Text(inner);
    }

    /// <summary>The exception was made in this project's code, so its text is meant for the player.</summary>
    private static bool IsOurs(Exception problem) => problem is not (NullReferenceException or ObjectDisposedException or ArgumentException { ParamName: not null })
        && new StackTrace(problem, false).GetFrame(0)?.GetMethod()?.Module.Assembly.GetName().Name?.StartsWith("OpenScct", StringComparison.Ordinal) == true;
}
