using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using OpenScct.Net.Discovery;

namespace OpenScct.Master;

// Demos of player-hosted rounds (docs/ONLINE.md, "Demos"): the host's game uploads the demo under the round's own id and
// the players of that round fetch it from their Match history. These demos are in no list: the id is the way in.
internal sealed partial class AccountApi
{
    /// <summary>Upload links one account may ask for per hour. A round lasts minutes; retries count too.</summary>
    public const int UploadsPerHour = 30;

    private readonly Dictionary<long, Queue<long>> _uploads = new();

    private void MapRoundDemos(WebApplication app)
    {
        const string round = MasterApi.RoundDemosPath + "/{roundId}";
        app.MapPost(MasterApi.RoundDemosPath, (HttpContext context, DemoUploadRequest request) => WithAccountMutation(context, a => RoundDemoUpload(a, request)));
        app.MapPost(round + "/done", (HttpContext context, string roundId) => WithAccountMutation(context, a => RoundDemoDone(a, roundId)));
        app.MapGet(round, (HttpContext context, string roundId) => WithAccount(context, _ => RoundDemo(roundId)));
        app.MapPost(round + "/download", (HttpContext context, string roundId) => WithAccount(context, a => RoundDemoDownload(a, roundId)));
    }

    private static string? RoundKey(string? roundId) => Guid.TryParse(roundId, out Guid id) && id != Guid.Empty ? id.ToString("N") : null;

    private IResult RoundDemoUpload(AccountRow account, DemoUploadRequest request)
    {
        if (_demos is null)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, DemosOff);
        }

        if (RoundKey(request.RoundId) is not { } round)
        {
            return Error(StatusCodes.Status400BadRequest, "Unknown round.");
        }

        if (RefuseFile(request, _demos, out string sha) is { } refused)
        {
            return refused;
        }

        if (!TakeLink(_uploads, account.Id, UploadsPerHour))
        {
            return Error(StatusCodes.Status429TooManyRequests, $"You can upload {UploadsPerHour} demos an hour; try again later.");
        }

        string key = _demos.NewKey(round);
        if (!_store.AddRoundDemo(new RoundDemoRow(round, account.Id, key, request.Size, sha, Math.Clamp(request.DurationSeconds, 0, 86400),
            request.GameVersion ?? string.Empty, request.NetVersion ?? string.Empty, request.ContentHash ?? string.Empty,
            DemoState.Pending, Now, Now + (_demos.Options.KeepDays * 86400L))))
        {
            return Error(StatusCodes.Status409Conflict, "That round already has a demo.");
        }

        (string url, DateTimeOffset expires) = _demos.UploadUrl(key, request.Size);
        return Results.Json(new DemoUploadResponse { UploadUrl = url, ContentType = DemoStorage.ContentType, UrlExpires = expires }, MasterApi.Json);
    }

    private IResult RoundDemoDone(AccountRow account, string roundId) =>
        RoundKey(roundId) is { } round && _store.MarkRoundDemoReady(round, account.Id) ? Results.Ok()
            : Error(StatusCodes.Status410Gone, "The demo's upload window has passed; ask for a new link.");

    private IResult RoundDemo(string roundId)
    {
        if (RoundKey(roundId) is not { } round)
        {
            return Error(StatusCodes.Status400BadRequest, "Unknown round.");
        }

        return Results.Json(new RoundDemoResponse(_store.RoundDemo(round) is { } demo
            ? new DemoEntry
            {
                RoundId = round, Time = DateTimeOffset.FromUnixTimeSeconds(demo.Created), DurationSeconds = demo.DurationSeconds, Size = demo.Size,
                Sha256 = demo.Sha256, GameVersion = demo.GameVersion, NetVersion = demo.NetVersion, ContentHash = demo.ContentHash,
                Expires = DateTimeOffset.FromUnixTimeSeconds(demo.Expires),
            }
            : _store.OfficialRoundDemo(round)), MasterApi.Json);
    }

    private IResult RoundDemoDownload(AccountRow account, string roundId)
    {
        if (_demos is null)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, DemosOff);
        }

        if (RoundKey(roundId) is not { } round || _store.RoundDemo(round) is not { } demo)
        {
            return Error(StatusCodes.Status404NotFound, "That demo is no longer kept.");
        }

        if (!TakeLink(_downloads, account.Id, DownloadsPerHour))
        {
            return Error(StatusCodes.Status429TooManyRequests, $"You can download {DownloadsPerHour} demos an hour; try again later.");
        }

        (string url, DateTimeOffset expires) = _demos.DownloadUrl(demo.Key);
        return Results.Json(new DemoDownloadResponse { Url = url, UrlExpires = expires, Size = demo.Size, Sha256 = demo.Sha256 }, MasterApi.Json);
    }
}
