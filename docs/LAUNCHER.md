# Launcher

[Documentation](README.md)

The launcher installs, updates and starts OpenSCCT. It is the same program with the same window on Windows and
Linux. It downloads releases from [OpenSCCT/OpenSCCT](https://github.com/OpenSCCT/OpenSCCT/releases/latest) and
updates itself. See the [Linux guide](LINUX.md) for its portable package, desktop installation and system
requirements, and [Launcher design](LAUNCHER-DESIGN.md) for how the window is built.

## Install and play

Download **OpenSCCT.Launcher.exe** on Windows or **OpenSCCT.Launcher-linux-x64**
on Linux from the [latest release](https://github.com/OpenSCCT/OpenSCCT/releases/latest).
Put it in a folder you can write to, open it and press **Install**. **Play** appears when the download is complete
and checked. No copy of the original game is needed.

The window has four pages:

| Page | What it is for |
|---|---|
| **Play** | One panel for each game and for the Editor. The open panel has the large button for the next step: Install, Update, Play. Choose a closed panel to open it. |
| **Maps** | Every map you can add, with its picture, size and state. |
| **What's new** | The release notes of each game and of the Editor. |
| **Settings** | Switches and buttons for the launcher, the game files, the Editor and the extra games. |

OpenSCCT and OpenSCCT Editor are always on the Play page. **Settings > Extra games** adds more:

| Extra game | What you need |
|---|---|
| **OpenSCCT Unreal** | Windows, and Chaos Theory from Steam to build its game files. |
| **Chaos Theory PC** | The original game. The launcher finds the Steam copy, or you choose its folder. On Windows a separate modded copy, such as Enhanced SCCT Versus or Reloaded, can take the place of Versus. |
| **Chaos Theory PS2** | A disc image of your own, PCSX2 and your PS2 BIOS. A patched copy of the same disc can be used instead. |

Switching a game off only hides it. Nothing is deleted, and a hidden game is not checked for updates.
See the [Enhanced releases](https://github.com/Joshhhuaaa/EnhancedSCCTVersus/releases),
the [Reloaded features](https://allypal.github.io/SCCT_Versus_Reloaded/features/), the
[PS2 setup guide](editions/ps2.md) and [Unreal map mods](UNREAL-MAP-MODS.md).

### Keyboard and screen readers

Every control can be reached with Tab and used with Enter or Space. The arrow keys move between map cards, and
Escape closes a question. Controls have names and states for screen readers. Messages and progress are announced.

### Game files

**Install** downloads the game, then the shared packs (characters, sounds and shared assets) and the stock maps
from [OpenSCCT-Content](https://github.com/OpenSCCT/OpenSCCT-Content) on GitHub. The first download holds
11 multiplayer maps, eight training maps and the two menu levels as one generation of game files
(see the [stock map list](../shared/SteamVersusMaps.txt)), then the other stock maps into the packs folder.
The launcher checks the free disk space first.

A download that is stopped or breaks off keeps what is complete, and **Resume** fetches the rest. The stock maps
outside the generation go through the map queue, so **Play** is available as soon as the generation is complete.

Newer shared packs or stock maps are offered as an update. Only the changed packs are downloaded, the rest is
taken from the current generation, and that one stays in use until the new one is complete. Game files built from
Steam are never replaced this way. **Settings > Download game files again** fetches the whole generation.

To build the files from your own Steam copy instead, use **Settings > Build game files from your Steam copy**.
Choosing another Steam folder alone changes nothing. Generations that nothing names are deleted at the next
start, unless a game, server, Editor or Unreal process runs.

### Map downloads

**Maps** queues the maps you choose, and more can join while it works. **Update
all** queues every map with a newer version. A map that fails stays in the list
with its reason while the others go on. When the connection is lost, the disk is
full or a game starts, the rest waits. **Resume** continues, also after a restart
of the launcher (`cache/map-queue.json`).

## OpenSCCT Editor

**Install** on the Editor's panel installs the Editor and, when they are missing, the game files. The Editor reads
the same stock maps and assets as the game. An installation with missing files is offered as a repair, and its old
folder is kept beside the new one. The Editor runs on Windows only.

Updates can be started in the launcher or in the Editor. The launcher hands Editor updates to the Editor's packaged
`ose` tool, which keeps its verified staging, startup probe and recovery. Save and close the Editor and its
command-line tools before updating from the launcher. **Cancel** is there while the update is being prepared. Once
the files are being replaced, the helper finishes or recovers before the launcher closes.

**Settings > Remove the Editor** removes the application the launcher installed. Projects, Editor settings,
autosaves, the game and shared assets are kept. Extra or changed files inside the installation are kept in a
separate folder, linked in the message. Editor installations from elsewhere are not adopted or removed.

Integration requires an Editor package advertising launcher protocol 1 with its
`OpenSCCT-Editor-<version>-win-x64.launcher.json` release asset and `version.json` metadata. Until a compatible
editor release is published, the launcher reports that no compatible download is available. Distribute
the compatible editor release before launcher 0.8.45; neither is published by building this change.

## OpenSCCT Unreal

**Settings > Extra games > OpenSCCT Unreal** adds the Unreal Engine build of the game to the Play page. It has its own
versions and release notes. A player who already has it installed starts with the switch on. It runs on Windows only.

**Where it installs.** The build goes in `%LOCALAPPDATA%\OpenSCCT\unreal\`, which is laid out like the launcher
folder: `install.json`, `versions\`, `downloads\` and `cache\`. The files of OpenSCCT itself are not touched.

**Where releases come from.** By default the releases come from the GitHub repository
`OpenSCCT/OpenSCCT-Unreal`, which must be public. `UnrealRepository` in `launcher.json` (`"owner/name"`)
replaces it; an invalid value is ignored. No GitHub account or token is used.
If the repository cannot be read (while it is still private, GitHub answers as if it did not exist) or has no
compatible release, the launcher says so. This is not an error.

OpenSCCT-Unreal's `Tools/Package-Release.ps1` makes the releases (see its `docs/RELEASING.md`). Each version
release, tagged `v<version>`, carries:

| Asset | Purpose |
| --- | --- |
| `OpenSCCT-Unreal-<version>-win-x64.zip` | The whole build, in one `OpenSCCT Unreal` folder |
| `OpenSCCT-Unreal-<version>-win-x64.zip.sha256`, `SHA256SUMS` | Checksums of the ZIP |
| `OpenSCCT-Unreal-<version>-win-x64.launcher.json` | `{"launcherProtocol":1,"product":"OpenSCCT Unreal",...}` |
| `OpenSCCT-Unreal-<version>-win-x64-files.json` and its `.sha256` | The file list, in the game's format 1 |

The file contents (`<sha256>.gz`), packs of small files (`OpenSCCT-Unreal-<version>-win-x64-pack-<hash>.zip`)
and binary patches (`<from>-<to>.osdiff`) are kept in the shared `unreal-files-1` prerelease.

The launcher offers a release only if it has a `launcher.json` and either the ZIP or the file list. It offers
prereleases (marked on GitHub or by a prerelease version) only when **Offer preview versions** is on. Before
installing, the launcher reads the release's `launcher.json`. It requires `launcherProtocol` 1 and `product`
`OpenSCCT Unreal`; for any other release it says "This OpenSCCT Unreal version needs a newer launcher."

**How it updates.** Updates use the same updater as the game (see
[Release assets and delta updates](#release-assets-and-delta-updates)). It reuses unchanged files from the
current and previous versions and applies binary patches where they are smaller. It downloads the other files,
checks every file against its SHA-256 and builds the new version in a staging folder. A first install also uses
the file list: with nothing to reuse, it downloads every file. The ZIP is used only for a release without a file
list, or when a file's asset can no longer be found. Before it writes anything, the launcher checks that the disk
has room for the downloads and the new version folder, and says how much space is needed if not. If the current
version's folder is damaged (its `version.json` is missing or unreadable), installing the same version again
moves that folder aside and rebuilds it. If the game is running, the new version becomes current when the game closes. The running game is a process
named `OpenSCCTUnreal` or `OpenSCCTUnreal-Win64-Shipping` started from `unreal\`. Cleanup keeps only the
current version. The launcher never updates itself from these releases.

**What it passes to the game.** The launcher starts `versions\current\OpenSCCTUnreal.exe` from its own folder,
with the completed local Steam build as its content root. If the required files are missing, select Chaos Theory's Steam folder and build again. The launcher asks for that
folder before it downloads the client. An installation with missing files is repaired by installing the same version again. With custom maps enabled, the
launcher also supplies the selected map root. Paths containing spaces are quoted
and paths containing a double quote are rejected. The launcher removes the
`SVM_CONTENT` and `SVM_GAME_ROOT` environment variables from the child process.
The build needs the Visual C++ x64 runtime, at least the version
of the installer it carries. When the runtime is missing or older (an old 2015-2019 runtime counts as older), the
launcher can run that installer (`Prerequisites\vc_redist.x64.exe /install /passive /norestart`). An
update that is ready while the game runs becomes current when the game closes.

The game handles its own account sign-in. Website Join links open OpenSCCT, and `openscct://edition/unreal` turns
this game on and opens its panel.

**Uninstall.** **Settings > Remove OpenSCCT Unreal** deletes `unreal\` and, if you choose, the downloaded maps in
`unreal\content\packs\` and `unreal-packs\`. It is
refused while the game runs. It keeps OpenSCCT, the content packs, the editor, `launcher.json` and the
game's own saved settings, which are outside the launcher folder. Force close ends only Unreal game processes
started from `unreal\`.

## Updates and troubleshooting

- **Update** installs a newer game build and any newer downloaded game files, including file-only updates.
  **Play without updating** starts the installed version at once. Looking for updates never blocks **Play**.
- An update that is ready while the game runs becomes current when the game closes.
- A launcher left open reads the release lists again every ten minutes. A game that is hidden is left out.
  **Settings > Check for updates when the launcher opens** turns this off. Without an account GitHub allows
  60 requests an hour from one address and counts unchanged answers too. During a limit or offline, the launcher
  shows the last known releases and says why.
- A download that breaks off or goes silent for 30 seconds is resumed by itself. It stops after four tries in a row
  without progress. An answer that is not the expected file, such as a Wi-Fi sign-in page, is never saved.
- Closing the launcher during a download asks first. What is downloaded is kept.
- A second start of the launcher brings the open window to the front.
- **Settings > Check and repair the game** replaces damaged program files. **Settings > Launcher folder** opens the
  folder with the settings and `launcher.log`, the file to attach to a report.
- If the launcher itself stops, it says so and writes the reason to `launcher-crash.txt` in the same folder.
- **Settings > Third-party notices** opens the licences of everything the launcher carries.
- Downloaded game files and menus are in English.
- The launcher is unsigned, so Windows may show a SmartScreen warning on first launch.

Settings are saved as soon as they are changed.
The launcher gets updates from the public `OpenSCCT/OpenSCCT` repository without a GitHub account or token.

### Monitor

On Windows, **Settings > Monitor** chooses the screen the game opens on. It is the
same setting as **Options > Display > Monitor** in the game: monitor 1 is the Windows primary screen and the
others follow from left to right. Use it when the game opens on a screen you cannot see. Close the game
before changing it.

### Enhanced SCCT Versus settings

**Settings > Import Enhanced SCCT Versus settings** takes the folder of an Enhanced installation and imports
sensitivities, key bindings, display, HUD, voice, volumes and gear. **Import without the Enhanced folder** takes just
the profile and key layouts the original keeps in ProgramData. The launcher writes `enhanced_import.request` (the folder,
or empty) into the game's user data (`EnhancedImportRequest`). The game carries it out once at its next start, saves the
result and removes the file (`EnhancedImportStartup`). Its Options note says what was imported. The same import is in
the game's Options as **Import from Enhanced** ([MENUS.md](MENUS.md)), staged there until Apply.

### Removing the game

**Settings > Remove the game** removes all installed game versions and downloaded assets and maps. Settings and saves
are kept. The Editor, its projects and OpenSCCT Unreal are separate installations. The Editor needs the game files, so
download them again before opening it.

### Graphics renderer

The game draws with Vulkan on Windows. Versions 0.8.99 to 0.8.125 also offered Direct3D 12 in the launcher and in
**Options > Performance**; that choice is gone. A profile or launcher that still names Direct3D 12 starts the game on
Vulkan (the game restarts itself once if an older launcher passes the old driver).

## Website Join links

The launcher registers `openscct://join/<server-id>` for the current Windows user when it starts.
Run it once after updating or moving it. Registration requires no administrator rights.
The handler requires launcher 0.8.26 and game 0.8.58 or later; Flatpak 0.8.58+ registers the same scheme.

Join links contain only a public server ID. The game uses its own account sign-in and asks for a password
when the server needs one. Browser sign-in does not sign in the game. A join waits for installation or
updates to finish, and for an active match to return to the main menu.

An already-running launcher or game receives the request through a same-user named pipe. The request
survives launcher self-update. A different configured master is not replaced automatically or sent
another site's credentials. See the [player hub guide](PLAYER-HUB.md) for the website flow.

## Folders

The launcher stores its files under `%LOCALAPPDATA%\OpenSCCT` on Windows and
`${XDG_DATA_HOME:-~/.local/share}/OpenSCCT` on Linux:

| Path | Contents |
| --- | --- |
| `install.json` | Current, previous and pending game versions |
| `launcher.json` | Startup update and preview-release preferences, and the Unreal release repository |
| `versions/current/` | The game build that Play starts (Windows) |
| `versions/<version>/` | A link to `versions/current` for programs that look for the version by number, such as the Editor. Otherwise a build that waits for the game to close, or on Linux every build |
| `editor/` | Optional managed Windows editor, including its CLI and update recovery state |
| `editor-cache/`, `editor-downloads/` | Independent editor release cache, bootstrap downloads and external helpers |
| `unreal/` | The Unreal build: its own `install.json`, `versions/`, `downloads/` and `cache/` (Windows) |
| `unreal-packs/` | Map packs the Unreal build downloads by itself |
| `downloads/` | Completed and partial release downloads: `blobs/` for the files of any version, `<version>/` for the rest. Emptied by a finished update |
| `cache/` | Cached release list and rate-limit state |
| `content/` | Generations of game files, downloaded or built from Steam, an unfinished one, and the marker selecting the completed one |
| `packs/` | Downloaded [content packs](CONTENT-PACKS.md) |
| `maps/` | Original-format maps downloaded by older launchers |

On Windows the current build always has the same path. Windows Firewall stores its permissions by the full path of a
program, so a new folder for each version made it ask again after every update. An update is still downloaded, checked and
built in its own folder first, and becomes `versions/current` by a rename once no game runs (`VersionStore.Settle`). If
Windows refuses the rename because a file is in use, the build starts from its own folder and the launcher tries again at
its next start. The first start of launcher 0.9.21 moves an existing installation, so Windows can ask one last time. The
`unreal/` folder works the same way.

Game settings, bindings and saves live separately in
`%APPDATA%\Godot\app_userdata\OpenSCCT` (Godot's `user://`). The launcher does not delete that folder.
On Linux the game uses `${XDG_DATA_HOME:-~/.local/share}/godot/app_userdata/OpenSCCT`.
Deleting the launcher data folder removes installed builds and content; use it only when you intend to reinstall.

## Game content

The game and the Editor read their base assets and stock maps from the game files the launcher downloaded from the
[content repository](https://github.com/OpenSCCT/OpenSCCT-Content), or built from Steam. Unreal builds its own from Steam.
Optional map packs come from the same repository.
See
[Content packs](CONTENT-PACKS.md) for their archive format and
[the content converter](../content/README.md) for build details.

## Build and publish

```powershell
dotnet build OpenSCCT.slnx
dotnet test --project tests/OpenScct.Launcher.Tests
dotnet run --project tools/launcher-ui-shots
dotnet publish src/OpenScct.Launcher -c Release -r win-x64
dotnet publish src/OpenScct.Launcher.Linux -c Release -r linux-x64
```

[launcher-ui-shots](../tools/launcher-ui-shots/README.md) draws every state of the window without opening it and
checks layout, keyboard and screen-reader names.

To try a real launcher without touching your own installation, set `OPENSCCT_LAUNCHER_ROOT` to an empty folder. It
then keeps everything there, registers no links and has a lock of its own, so it runs beside your usual launcher.

The publish command creates a self-contained `OpenSCCT.Launcher.exe` in
`src/OpenScct.Launcher/bin/Release/net11.0-windows/win-x64/publish/`. Players do not need .NET installed.
The Linux project publishes `OpenSCCT.Launcher-linux-x64` the same way. Its window uses X11 (or XWayland on a
Wayland desktop). Both carry their managed and native libraries inside the one file, which self-update replaces.

### Version and build number

[Directory.Build.props](../Directory.Build.props) defines `VersionPrefix` for the game and
`LauncherVersion` for the launcher. [Directory.Build.targets](../Directory.Build.targets) derives the
build number from the commit's UTC timestamp (`yyyyMMdd.HHmm`). Debug builds show build 0 and
no commit, so a new commit does not recompile every project. Pass `-p:OpenScctStampCommit=true` to stamp one.

Bump `LauncherVersion` when launcher code, its shared dependencies or branding change. Game releases
reuse the previously built launcher when its version is unchanged. Packaging refuses changed launcher
sources under an already-published launcher version.

### Making a release

Each push to main prepares the Windows export and VPS packages in `ci`, while `linux-export` prepares Linux
and Flatpak for the same commit. These jobs run alongside the validation suite. Use the artifacts from the
successful workflows for that exact commit. To prepare a branch candidate before merging, dispatch `ci`
with `release_candidate=true`; that run also includes Linux and Flatpak preparation.
Download `openscct-windows-export` into `local/build` for the packaging step below. Use the existing versioned
launcher cache so the launcher checksum stays stable across game releases. The Linux release and Flatpak
artifacts are already packaged. The `openscct-vps` artifact works with
`tools/deploy/Deploy-Vps.ps1 -FromPackage <directory>`.

Review the release scope and draft before publishing. Prepare Editor or shared content separately when
included, and verify the deployed services after promotion.

1. Export the game from a pushed commit using Godot's **Windows Desktop** preset to
   `local/build/OpenSCCT.exe`.
2. Run `tools/release/New-Release.ps1 -Version <version>`.
3. Review `local/release/<version>/notes.md`, then run the generated `publish.ps1`.
4. Review and publish the draft release on GitHub. The launcher ignores drafts.

[New-Release.ps1](../tools/release/New-Release.ps1) prepares assets and a publishing script; it does not
publish by itself. It checks for original game files and converted content, excludes local overrides/logs,
and adds build metadata. Launcher binaries and source fingerprints are kept in
`local/release/launchers/<version>/` for reuse.

For a launcher-only update, bump `LauncherVersion`, commit and push, then run:

```powershell
tools/release/Update-Launcher.ps1 -Notes "- Describe the launcher change"
```

This updates the launcher asset, checksum and notes on the latest release without changing the game
version. Changes to the content builder ship with a game release instead.

### Release assets and delta updates

The version release (`v<version>`) carries `OpenSCCT.Launcher.exe`, labelled with its launcher version.
The shared `game-files` prerelease stores the files downloaded by the launcher:

| Asset | Purpose |
| --- | --- |
| `OpenSCCT-<version>-win-x64-files.json` | File paths, sizes, SHA-256 hashes and download locations |
| `<sha256>.gz` | New file contents of 256 KB or more |
| `<from>-<to>.osdiff` | Optional binary patch from an older version of a big file |
| `OpenSCCT-<version>-win-x64-pack.zip` | Smaller new files, with entries named by hash |
| `<asset>.sha256` | Checksums for the file list and launcher |

The updater reuses unchanged files from the current and previous installations, then downloads and
verifies missing files. Downloads resume where supported. A file that does not match its hash is downloaded once more
before the update fails. It installs into a staging directory and
switches `install.json` atomically. A running game keeps its version; the switch waits until it exits.
Cleanup then deletes the older builds, except one that a running game still uses. That one goes at the next
launcher start. The Linux launcher also keeps the previous build, because it can switch back to it.

**Keep the `game-files` release and every asset referenced by a published file list, patches included.** Older game
versions can depend on those files. The publishing script stops before the release reaches 990 assets.
`-BaseTag` selects a different delta base; `-NoDelta` creates a complete set of new blobs.

When that store is nearly full, use `New-Release.ps1 -StoreTag game-files-2` (or another new tag).
New blobs go to the new storage prerelease; reused blobs keep their original release tags.
The launcher reads the first 30 releases only. It builds the public download link of a blob in an older storage
release from the tag and name in the file list, without asking GitHub's API.
The version release also carries the file list, its checksum and the launcher's checksum, which existing
launchers discover before looking in `game-files`. Delta lookup falls back to `game-files` for older bases.
Keep every earlier storage release and its referenced assets.

#### Binary patches

A file entry in the file list may also carry `patches`, binary patches to this file from older versions of it:

```json
"patches": [ { "from": "<sha256 of the old file>", "fromSize": 167849984, "tag": "<release>",
               "name": "<from>-<to>.osdiff", "size": 7746667 } ]
```

The list stays `format` 1, and older launchers ignore the field. The launcher also hashes installed files whose
size matches a patch's `fromSize`. When a file is missing but a patch's `from` file is installed, the plan
downloads the smallest such patch, provided it is smaller than the blob. Otherwise it downloads the full blob.
Patch bytes count in the download total. The launcher skips a patch that is missing from its release and uses
another patch or the blob, so this does not cause a full-zip install. If a patch does not apply (it is damaged,
or the base file is not the one it was made from), the launcher downloads that file's blob instead. It stops
only if the blob is also gone. Before writing anything, the install checks that the disk can hold the new
version folder and the downloads. Bytes that an earlier try downloaded are not counted again.

Patches are OSCTDIF1, bsdiff-style. They are written by OpenSCCT-Unreal's `Tools/ReleaseDelta`
(`diff <old> <new> <patch>`), the reference for the format. `BinaryPatch.cs` documents the layout and applies a
patch in-process. It checks the old file's size and SHA-256 first and the new file's SHA-256 at the end, and
deletes partial output on failure. Each patch applies to one older file; the launcher does not chain patches.

Older releases with a full game ZIP and `checksums.txt` remain supported. Drafts are ignored, and
prereleases require the corresponding launcher setting. Assets without published checksums are rejected.

### Self-update

A newer launcher is downloaded, verified and staged beside the running executable as `.new`.
**Restart to finish** swaps it into place and removes the old copy after restart. The launcher recovers
an interrupted swap. `.new.version` beside it holds the staged launcher's version: a newer release replaces a staged
launcher, and one that is not newer than the running launcher is deleted at start. A read-only folder prevents self-update; it does not trigger an elevation request.

Older launcher settings remain readable, but their GitHub source, original-install path and conversion
language fields are ignored and removed on the next settings save. Any old `token.dat` is left untouched
and is no longer read or used.
Fork maintainers can change the release source in their own launcher build.

## Code and checks

| Location | Responsibility |
| --- | --- |
| [OpenScct.Launcher](../src/OpenScct.Launcher/) | Windows UI, settings, website links and self-update |
| [OpenScct.Launcher.Linux](../src/OpenScct.Launcher.Linux/) | Native Linux desktop UI using the shared installer/updater |
| [OpenScct.Launcher.Core](../src/OpenScct.Launcher.Core/) | Release selection, downloads, checksums, installation and launch |
| [OpenScct.Maps](../src/OpenScct.Maps/) | Shared map catalogue, pack downloads and content-building support |
| [Launcher tests](../tests/OpenScct.Launcher.Tests/) | Update and content logic with fake HTTP responses and temporary folders |
| [Release tools](../tools/release/) | Build packaging and launcher publication |

Unit tests do not cover a complete fresh installation or Windows SmartScreen behavior. When changing
installation or updating, also exercise a fresh install, an existing install, cancellation, offline play
and launcher self-update against the intended release assets.
