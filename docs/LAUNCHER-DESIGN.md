# Launcher design

The launcher is one Avalonia app for Windows and Linux. This page records how it is built and the rules its screens follow. [LAUNCHER.md](LAUNCHER.md) describes what it does for players.

## Parts

| Part | Job |
| --- | --- |
| `OpenScct.Launcher.Core` | Downloads, installs, settings. Its `Shell` folder decides everything the window shows. No UI types. |
| `OpenScct.Launcher.UI` | The window, its pages, the theme and the background video. It draws a `LauncherState` and calls its actions. |
| `OpenScct.Launcher` | Windows starter: message boxes, link registration, publish settings. |
| `OpenScct.Launcher.Linux` | Linux starter, with `--version`, `--smoke` and `--smoke-ui`. |

Both starters run `LauncherStarter` in the UI project. It reads the arguments, holds the lock that allows one launcher, hands the links and the wish to be seen of a second start to the first one, and restarts after a self-update. A single-file exe reads its assemblies from the path it was started from, so `LauncherSwap` loads all of them before it renames the exe. Native libraries are unpacked to a temporary folder and do not depend on that path.

`tools/launcher-ui-shots` draws every state of the window without opening it. It saves the pictures under `local/launcher-ui` and fails on cut text, overlapping controls and lost keyboard focus. With `--show` it opens the window on made-up data.

`LauncherState` is a value. The model replaces it at each change and the window redraws what differs. A button carries its own action, so a label and its click cannot disagree.

Considered and not chosen: keeping WinForms on Windows beside Avalonia on Linux (two screens to keep equal, which is how they drifted apart), and a web view (needs a browser engine on Linux).

## Screens

- **Play.** One blade per product. OpenSCCT and OpenSCCT Editor are always there. OpenSCCT Unreal, Chaos Theory PC and Chaos Theory PS2 appear when their switch under Settings, Extra games is on. The open blade shows the name, the yellow main button, one status line with a detail, and buttons beside it. Unreal and Editor have their own What's new button.
- **Maps.** Cards with pictures. All, Installed, Updates, a search, and lists for collection, mode and order.
- **What's new.** One tab per visible product.
- **Settings.** Switches, lists and buttons.
- A notice appears above the footer on every page. A question covers the window and waits for an answer.

## Rules

- Everything that can be clicked looks like a button. Cancel is large and stands beside the progress.
- The product is called OpenSCCT. Players never read "Godot".
- Checks run in the background. They never lock Play and never turn it into Cancel.
- One piece of work changes files at a time. It has an owner, a progress and a Cancel. A phase change starts the bar again.
- A failure says what happened, keeps what was downloaded and offers its own retry.
- A cancelled timeout is a failure of the connection, never "you stopped it".
- A hidden product is not checked. Hiding deletes nothing. A player who has Unreal installed starts with its switch on.
- The launcher's own update stays in the footer, apart from every product.
- Update ready, and the installed version can run: both Update and Play without updating are offered. Play without updating starts at once.
- Sizes are in MB of 1,000,000 bytes.

## Look

| Name | Value | Use |
| --- | --- | --- |
| Ink | `#10181b` | window, header, footer, text on light |
| Panel | `#17222a` | cards and rows, 94 % |
| Button | `#344954`, edge `#7f98a2` | every plain button |
| Paper | `#eaf0e6` | hover, Cancel, focus |
| Yellow | `#ffd23f`, hover `#ffe07a`, pressed `#f0c22e`, text `#1c1a10` | main button, progress, switch on |
| Text | `#eef3ee`, quiet `#c3d0d2`, footer `#a9bcc0` | |
| Error | `#ff9b8a` with an icon and words | never colour alone |

Saira for everything, Saira Condensed 700 at 32 px for the large buttons. Both are bundled under the Open Font License.

The window opens at 1180x740, its smallest size is 720x480, and it draws its own title bar. Blades slide in 300 ms. With animations turned off in the system nothing slides and the video starts paused.

The focus is a thin line inside the button. It never reaches the next button, and it shows only while the player uses the keyboard.

Pointing at a closed blade brightens its picture, puts a thin Paper frame inside its edge and lights its arrow. It never covers the picture.

The OpenSCCT blade shows a looping flight through the maps. It keeps playing while another blade is open, and its button pauses it. The choice is remembered. It stands still while the game runs or the window is minimised.

## Film

`FilmView` shows the flight: its still picture at once, the film as soon as the first frame is decoded.

- The film is AV1, 1600x900, 30 frames a second, 10 bits, 25.5 seconds, without sound. Ten bits and a fine pattern in the last step to the screen keep dark walls free of steps and blocks.
- [dav1d](../src/OpenScct.Launcher.UI/Film/native/README.md) decodes it on a background thread, one frame ahead of the screen. `Film.targets` puts the library beside a program that shows the film.
- A computer that is late for about six seconds gets every second frame. If that is too much as well, the film stands still. It tries the better step again later, and waits longer each time. Nothing is decoded while nobody can see the window, behind a locked screen for example (`FilmPace`, `FilmPlayer`).
- A late frame is left out. The end fades into the start, so the loop does not show.
- While it is not playing or not in the window it does no work. The place in the film is kept.
- A missing library or a damaged film leaves the still.
- `make_film.py` in `tools/launcher-film` flies through the maps in the game and encodes the result. `OpenScct.LauncherFilm` there checks the control (`check`) and measures it in a real window (`play`).

Measured and not chosen: animated WebP in the Skia that Avalonia brings (36 MB at 1280x720 and 24 frames a second, and still not clean), and Windows' own H.264 decoder (16 MB for the same picture, 8 bits, nothing like it on Linux).
