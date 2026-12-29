using System;
using Microsoft.Data.Sqlite;

namespace OpenScct.Master;

/// <summary>The demo of a player-hosted round, kept in S3 under the round's own id.</summary>
internal sealed record RoundDemoRow(
    string RoundId, long AccountId, string Key, long Size, string Sha256, int DurationSeconds, string GameVersion, string NetVersion,
    string ContentHash, string State, long Created, long Expires);

// Demos of player-hosted rounds (schema v14, docs/ONLINE.md "Demos"). The master stores no match for such a round, so
// the round's id, which only its players know, is what finds the demo.
internal sealed partial class AccountStore
{
    private const string RoundDemoColumns =
        "round_id, account_id, key, size, sha256, duration_s, game_version, net_version, content_hash, state, created, expires";

    private void MigrateRoundDemos() => Exec("""
        CREATE TABLE IF NOT EXISTS round_demos (
            round_id TEXT NOT NULL,
            account_id INTEGER NOT NULL REFERENCES accounts(id),
            key TEXT NOT NULL UNIQUE,
            size INTEGER NOT NULL,
            sha256 TEXT NOT NULL,
            duration_s INTEGER NOT NULL,
            game_version TEXT NOT NULL,
            net_version TEXT NOT NULL,
            content_hash TEXT NOT NULL,
            state TEXT NOT NULL,
            created INTEGER NOT NULL,
            expires INTEGER NOT NULL,
            PRIMARY KEY (round_id, account_id));
        """);

    private static RoundDemoRow ReadRoundDemo(SqliteDataReader r) => new(
        r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetInt32(5), r.GetString(6), r.GetString(7),
        r.GetString(8), r.GetString(9), r.GetInt64(10), r.GetInt64(11));

    /// <summary>Stores a pending upload, in place of an unfinished one of the same account. False when the round has its demo already.</summary>
    public bool AddRoundDemo(RoundDemoRow demo)
    {
        lock (_gate)
        {
            return InTransaction(() =>
            {
                if (RoundDemo(demo.RoundId) is not null) return false;
                Exec("DELETE FROM round_demos WHERE round_id = $r AND account_id = $a;", ("$r", demo.RoundId), ("$a", demo.AccountId));
                Exec($"INSERT INTO round_demos ({RoundDemoColumns}) VALUES ($r, $a, $k, $s, $h, $d, $gv, $nv, $c, $st, $now, $e);",
                    ("$r", demo.RoundId), ("$a", demo.AccountId), ("$k", demo.Key), ("$s", demo.Size), ("$h", demo.Sha256),
                    ("$d", demo.DurationSeconds), ("$gv", demo.GameVersion), ("$nv", demo.NetVersion), ("$c", demo.ContentHash),
                    ("$st", DemoState.Pending), ("$now", demo.Created), ("$e", demo.Expires));
                return true;
            });
        }
    }

    /// <summary>Marks the account's upload ready. False when it has none for the round, or another account was first.</summary>
    public bool MarkRoundDemoReady(string roundId, long accountId)
    {
        lock (_gate)
        {
            return RoundDemo(roundId) is { } ready ? ready.AccountId == accountId :
                Exec("UPDATE round_demos SET state = $ready WHERE round_id = $r AND account_id = $a AND expires > $now;",
                    ("$ready", DemoState.Ready), ("$r", roundId), ("$a", accountId), ("$now", Now)) > 0;
        }
    }

    /// <summary>The round's ready, unexpired demo, or null.</summary>
    public RoundDemoRow? RoundDemo(string roundId)
    {
        lock (_gate)
        {
            return One($"SELECT {RoundDemoColumns} FROM round_demos WHERE round_id = $r AND state = $ready AND expires > $now;", ReadRoundDemo,
                ("$r", roundId), ("$ready", DemoState.Ready), ("$now", Now));
        }
    }

    /// <summary>The ready demo a trusted server uploaded for the round, or null.</summary>
    public OpenScct.Net.Discovery.DemoEntry? OfficialRoundDemo(string roundId)
    {
        lock (_gate)
        {
            long? id = One("SELECT m.id FROM matches m JOIN demos d ON d.match_id = m.id WHERE m.round_id = $r AND d.state = $ready AND d.expires > $now LIMIT 1;",
                r => (long?)r.GetInt64(0), ("$r", roundId), ("$ready", DemoState.Ready), ("$now", Now));
            return id is { } match && Match(match) is { } found ? AvailableHistoryDemo(found.Match, found.Rows) : null;
        }
    }
}
