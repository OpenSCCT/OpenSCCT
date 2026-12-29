using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScctGame.Online;
using OnlineDemo = OpenScct.Net.Discovery.DemoEntry;

namespace OpenScctGame.UI;

// The chosen match's demo on the master, whoever hosted it (docs/DEMOS.md, "Saving your own matches").
public partial class DemosScreen
{
    /// <summary>The master keeps demos 7 days; a little more allows for a match's length and an upload sent late.</summary>
    private static readonly TimeSpan OnlineDemoAge = TimeSpan.FromDays(9);

    /// <summary>A match this fresh may still be uploading: its missing demo is asked for again.</summary>
    private static readonly TimeSpan UploadTime = TimeSpan.FromMinutes(20);
    private const ulong AskAgainMs = 15_000;

    private readonly Dictionary<string, (OnlineDemo? Demo, string? Error, ulong At)> _roundDemos = [];
    private Task<OnlineDemo?>? _roundDemoRequest;
    private string _roundDemoAsked = string.Empty;
    private (string Master, long Account, string Token) _roundDemoIdentity;

    /// <summary>Isolated runs: the demo the master has of a round.</summary>
    internal Func<string, OnlineDemo?>? PreviewRoundDemo { get; init; }

    private OnlineDemo? RoundDemo(string roundId) => _roundDemos.TryGetValue(roundId, out var found) &&
        found.Demo is { } demo && demo.Expires > DateTimeOffset.UtcNow ? demo : null;

    /// <summary>The master may have this match's demo: the player is signed in and the match is recent.</summary>
    private bool MayBeOnline(RoundScoreboard board) => !board.Practice && Guid.TryParse(board.RoundId, out _) &&
        DateTimeOffset.UtcNow - board.StartedUtc < OnlineDemoAge &&
        (PreviewRoundDemo is not null || (_historyIdentity.Account > 0 && !Previewing && !AccountSettings.Isolated && AccountService.HasMaster));

    private bool Playable(OnlineDemo demo) => string.Equals(demo.NetVersion, MasterApi.Hex(_protocol), StringComparison.OrdinalIgnoreCase);

    /// <summary>Asks for the chosen match's demo, one match at a time, so running down the list asks for few.</summary>
    private void ProcessRoundDemo()
    {
        if (_roundDemoRequest is { IsCompleted: true } done)
        {
            _roundDemoRequest = null;
            if (_roundDemoIdentity == HistoryIdentity)
            {
                _roundDemos[_roundDemoAsked] = done.IsCompletedSuccessfully ? (done.Result, null, Time.GetTicksMsec())
                    : (null, AccountService.ErrorOf(done), Time.GetTicksMsec());
                ShowChosen();
            }
            else _ = done.Exception;
        }

        if (_matchPanel is null || _roundDemoRequest is not null || Chosen() is not { } item) return;
        RoundScoreboard board = item.Record.Scoreboard;
        if (!MayBeOnline(board) || FindHistoryDemo(board.RoundId) is not null) return;
        if (_roundDemos.TryGetValue(board.RoundId, out var known) && (known.Demo is not null || Time.GetTicksMsec() - known.At < AskAgainMs ||
            (known.Error is null && DateTimeOffset.UtcNow - (board.EndedUtc ?? board.StartedUtc) > UploadTime))) return;
        string round = _roundDemoAsked = board.RoundId;
        _roundDemoIdentity = HistoryIdentity;
        _roundDemoRequest = PreviewRoundDemo is { } preview ? Task.FromResult(preview(round))
            : AccountService.Call(c => c.RoundDemoAsync(round, _lifetime.Token));
    }

    /// <summary>What the panel says about a match whose demo is not on this PC.</summary>
    private string OnlineDemoNote(RoundScoreboard board)
    {
        if (!MayBeOnline(board)) return _historyIdentity.Account == 0 ? "No demo of this match on this PC. Sign in to look for it online." : "No demo of this match on this PC.";
        if (RoundDemo(board.RoundId) is { } demo)
            return Playable(demo) ? "Its demo is online until " + demo.Expires.ToLocalTime().ToString("d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture) + "."
                : "Its demo needs the game version it was recorded with.";
        if (!_roundDemos.TryGetValue(board.RoundId, out var known)) return "Looking for its demo online…";
        return known.Error is not null ? "Could not look for its demo online." : "No demo of this match, here or online.";
    }

    private void DownloadChosen(RoundScoreboard board)
    {
        if (RoundDemo(board.RoundId) is { } demo && Playable(demo)) StartDownload(demo with { RoundId = board.RoundId, Map = board.Map }, keep: true);
    }
}
