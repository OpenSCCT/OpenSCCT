# Player stats

[Documentation](README.md)

Open **Stats** from the main menu or Account page. It shows career results, spy actions, mercenary combat,
gadgets, weapons, map wins and rank/XP progression. **Online (account)** shows your account's totals, which the
master server keeps: sign in to load them. **Refresh** retrieves the latest. **Offline (this PC)** shows the progress
kept on this PC. The Armoury and Achievements pages have the same switch.

## Offline progress

Each completed round counts in one place only.

| Round | Counts |
| --- | --- |
| Signed in, in a session on your master server (a hosted bot game too) | online, for your account |
| In a session without a master server: **Create Session → Hosting → Offline session**, or an empty master address | offline, on this PC |
| Signed out, or signed in on another master than the session's | offline, on this PC |

Offline rounds follow the same rules as online ones: stats, achievements, XP, levels, prestige and unlocks. They are
never sent to a server. Practice rounds and rounds you leave early count nowhere.

- **Unlock anything.** In the Armoury's offline view, select a locked item to unlock it and put it on, or use **Unlock
  all cosmetics**. No challenge is needed. Such items never count as earned and never open online.
- **Where offline cosmetics show.** They are worn in sessions without a master server, where other players see them
  too. A server on a master ignores them: it accepts only what the master signed for your account.
- **All equipment.** A session without a master server opens all equipment at any level, for everyone in it
  ([which sessions](../spec/additions/equipment-unlocks.md#which-sessions-apply-the-levels)). A bot game on your master
  server applies the levels.
- **Reset.** Stats has **Reset offline progress**. It clears the level, XP, stats, achievements, unlocked cosmetics
  and offline looks. Your account, settings, match history, demos and tutorials stay.

The record is `offline-progress.json` beside `settings.json` in the game's user folder. A reset first copies it to
`offline-progress.before-reset-<time>.json`. To go back, close the game and rename that copy. A file the game cannot
read is kept as `offline-progress.unreadable-<time>.json`.

**The first start with this record** fills it from this PC: the completed rounds in match history that belong to no
account, and the cosmetics worn until then. The history and the settings are only read. A record from before the
Pacifist achievement takes its streak from the counted rounds still in match history. Before this change a signed-in
player's offline rounds were also sent to the account. The master keeps what it already counted.

## Read the numbers

- Achievement thresholds do not cap career totals.
- Categories overlap: a headshot kill may also count as a weapon kill. Do not add categories together.
- Map wins combine variants of the same base map. Custom-map wins are not stored separately.
- An em dash means a value is unavailable or a ratio has no denominator.
- A failed refresh keeps the last loaded data and displays the error.

Use **Demos → Match history** to inspect individual rounds, including games without a replay or sign-in.
The [scoreboard guide](SCOREBOARD.md) explains the role-specific counters, live delay and permanent history.
Website profiles and privacy controls are
covered in the [player hub guide](PLAYER-HUB.md).

## Implementation and checks

`OfflineProgress` and `OfflineProgressFile` (`src/OpenScct.Net/Cosmetics`) hold the record and its rules;
`OfflineProgressStore` is the game's copy. `ScoreboardCapture` sends a round to the master only when the scoreboard
names the player's own master, else it counts it offline. The master refuses a personal round without a master name,
so games from before this change cannot add offline rounds either. That check needs a master deployment.
`OfflineProgressTests` plays the same rounds through the master's store and the offline record and compares the results.
`OfflineLookTests` covers which servers take offline looks. The `offline-progress` smoke walks the pages.

The master returns career feat totals and base-map wins in `AccountInfo.Career`. Older masters omit it,
so detailed values remain unavailable while summary stats still work. Adding this field does not reset
tracking or require a database migration. Deploy compatible master and client versions to show details.

`StatsModelTests` covers ratios, legacy responses and tracked feat keys. `CareerStatsTests` checks stored
totals through the account API and JSON serialization. The `stats` Godot smoke checks category layouts at
1280 and 960 pixels; see [Testing](TESTING-PLAY.md) for running smokes.
