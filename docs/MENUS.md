# Menus and controls

[Documentation](README.md)

This guide covers the main menu, session setup, lobby, tutorials, options and results.
For joining and hosting, start with [Online play](ONLINE.md); for microphone setup, use [Voice chat](VOICE.md).

| Task | Page or reference |
| --- | --- |
| Start a match | [Create Session](#create-session), [Lobby Room](#lobby-room) |
| Learn maps and gadgets | [Tutorials](#tutorials) |
| Change gameplay restrictions | [Alternate Mode](#alternate-mode) |
| Set up bots | [Customize bots](#customize-bots), [Bot profiles](#bot-profiles) |
| Review progress | [Player stats and match history](#player-stats-and-match-history) |
| Change bindings | [Role configuration and shared controls](#role-configuration-and-shared-controls) |
| Change video settings | [Display page](#display-page-the-originals-video-options) |
| Develop or test menu behavior | [Screen sizes](#screen-sizes-and-resizing), [Tests](#tests) |

Menu behavior follows the [lobby and match creation specification](../spec/game/lobby-and-match-creation.md).
OpenSCCT adds its own dashboard, accounts, progression, achievements and cosmetic selection.

## Code map

| Location | Responsibility |
| --- | --- |
| [game/Scripts/UI](../game/Scripts/UI/) | Menu pages, reusable controls and presentation models |
| [game/Scripts/Options](../game/Scripts/Options/) | Display, audio, voice and input settings |
| [game/Scripts/Online](../game/Scripts/Online/) | Session flow, dashboard feeds and lobby integration |
| [game/Scripts/Tutorials](../game/Scripts/Tutorials/) | Tutorial progress, text and offline sessions |
| [Logic tests](../tests/OpenScctGame.Logic.Tests/) | Menu behavior independent of Godot |

`MenuPilot` drives menus with input events for the smoke checks. `MenuPage` is the ground of every page, `UiLight` holds
its colours, fonts and controls, and `LightPageFrame` is the frame of the simpler pages. Every page has one look. The parts
that are not menu pages (the status pages of a match and the HUD editor) use `UiStyle` and `UiArt`.

## Look

The original's PC menus are UnrealScript GUI pages (GUI.u), not Magma pages, so there is no page data to play; they
are rebuilt with the original's textures and colours. The `ui` content step exports the textures the pages use:
GUIContent `fond` (the page background), `MN_cadre03` (the corner brackets), `loading`, the other frames, and Menu_PC
`buton_select` / `buton_validate` / `buton_push` (sSTY_PcButton: normal, focused, pressed), `TABS_NOselect`
(sSTY_PcList: edit boxes and lists), `Saquare_BOX` (panels) and `CommunicatorON` (the speaking icon). Text colours are
the styles' FontColors (58, 73, 58 normal; 93, 117, 92 focused) and the page title's (69, 85, 69), doubled: every
style draws its images at 128, which reads as neutral, so the colours are taken to be on the same scale. That doubling
is an estimate and needs visual comparison with the original menus.
Page titles type out at ten letters a second with a blinking cursor (GUIPage.MyDrawPage); page buttons sit along the
bottom, B first and A last. Without converted content the pages fall back to plain colours.

OpenSCCT does not use that look. Its own pages keep the behaviour and are drawn by the game at the window's size, so they
stay sharp at 1080p, 1440p and 4K. The `menu-art` smoke is a preview, not a check: with a window (`--svm-background`) and
`SVM_PLAY_SHOTS` it saves pictures of the pages at several sizes.

```
set SVM_AUDIO_MUTE=1 & set SVM_PLAY_SHOTS=C:\...\local\menu-art
tools\godot\4.7.2-stable\Godot_v4.7.2-stable_mono_win64_console.exe --path game -- --svm-smoke=menu-art --svm-background
```

### In the light

These pages have the look: the main menu (`MainMenu.Light.cs`), the Play page (`ServerBrowserScreen.Light.cs`),
Create a session (`HostScreen.Light.cs`), the Lobby Room (`LobbyRoomScreen.Light.cs`), its Match rules
(`LobbyRoomScreen.LightRules.cs`), the Loadout page (`GearMenu.Light.cs`), the Briefing (`LightBriefing.cs`), the
Strategic map (`StrategicMapScreen.Light.cs`), the Armoury (`ArmouryScreen.Light.cs`), Career (`StatsScreen.Light.cs`,
`AchievementsScreen.Light.cs` and `DemosScreen.Light.cs`), Learn (`LightTraining.cs` and the light parts in
`game/Scripts/UI/Tutorials/`), the results (`ResultsScreen.Light.cs`) with every scoreboard (`LightRoundPage.cs`), the Demos
library (`DemosScreen.LightLibrary.cs`), Maps and content (`ContentScreen.Light.cs`), the setup page
(`LinuxSetupScreen.Light.cs`), Account
(`AccountScreen.Light.cs`), What's new and the announcement (`DashboardDetailsScreen.Light.cs`), Options
(`OptionsMenu.Light.cs`), the In-Game Menu (`InGameMenu.Light.cs`), the loading and connecting pages (`LightLoading.cs`, `ConnectingScreen.Light.cs`), Join by address
(`JoinWithIpScreen.Light.cs`), the offline lobby (`LobbyScreen.Light.cs`), the Random
map window, Alternate rules, Customize bots, Bot profiles and the windows they open (`LightWindow.cs`) and every question
(`ConfirmBox.Light.cs`). It came with 0.8.174.

One rule carries it: the item with the focus is lit (paper fill, dark ink) and everything else stays in shadow. The
mouse moves the focus, so one item is lit whichever device is in use. Green and amber only mean spies and mercenaries.
`UiLight` holds the colours, fonts and controls. The font is Saira (SIL Open Font License,
`game/branding/fonts/saira/`), with Inter as the fallback. The page behind the menu is a loading picture from the player's own installed maps
(`StroD`, then `TermD`, then `ClubS`), slightly out of focus. Without one it is a plain dark wall. No picture from the
original game is in the repository.

The large action follows the session list:

| State | Large action | Beside it |
|---|---|---|
| a round to rejoin | Rejoin your round, with Not now under it | the waiting sessions |
| somebody waits for players | Quick join: the best session and what it needs | up to three waiting sessions |
| nobody waits, or the list is still loading | Play against bots | what to do next |
| the session server is out of reach or not set | Play against bots | the reason, and Try again |

`MenuSessions` decides which sessions wait: a game with somebody in it and a free place that this install can join
without a password (`ServerBrowserScreen.JoinProblem`, the rule the Sessions page uses). A ping under 150 ms goes first,
then a lobby, then the fewest free places. Only servers that answer directly show a ping. When the list changes what a
button does, the button ignores presses for 0.4 seconds, so nobody starts something they did not read.

Play against bots hosts on this PC only: not listed, no open port, no account. It uses the rules the player last hosted
with and fills the empty places with bots. It opens the Lobby Room and leaves the saved host settings alone.

### Map flythroughs

Slow camera flights through the eleven original maps play behind the main menu. The game draws them live: `MenuFlights.cs`
holds the camera moves, `MenuFlythroughMap.cs` builds and draws the map, `MenuFlythrough.cs` decides when.

- Nothing is opened until the menu has been on screen for 1.5 seconds. The map is then built in small steps under the still
  picture (`MapBuilder.BuildInSteps`), about 3 ms a frame, with files and geometry on worker threads. It fades in when every
  shader and pipeline of its flights is ready. That takes 2 to 4 seconds on a fast PC.
- One map a visit, in a random order. Its flights repeat with a short dip to dark between them. Coming back to the menu shows
  the next map. A round frees it before building its own (`MenuFlythrough.Release`), so a match never shares the graphics memory with it.
- The map is always drawn by Godot's renderer, whatever Renderer is set to. No match runs and nothing makes a sound.
- It is drawn at the window's size, at most 2560×1440 pixels. If frames take over 20 ms and 20% longer than before the map,
  for two windows of two seconds, the size drops to 75% and then 50%. After that they stop until the next start.
- Building and drawing pause while another window has the focus or another page covers the menu.
- "Flythroughs on" in the bottom bar, or Map flythroughs behind the main menu in Options, Display, switches them. Reduce
  motion turns them off too. Smoke runs never show them, except `menu-flythrough`, which measures them.
- `game/LoadShaders` has a shader list for each of the maps. Without one the first visit makes its shaders on the main thread
  and stutters for two seconds.
- `SVM_MENU_MAP=<map>` picks the map and `SVM_MENU_TRACE=1` prints the slow steps.

Windows under 1240×700 logical units get smaller type and no map pictures. The `menu-light` smoke checks every state
from 800×600 to 4K, the keys, a list change during a press and the bot match. With a window and `SVM_PLAY_SHOTS` it
saves each page.

These pages carry `LightTopBar`. Q and E, or LB and RB, step between the pages that have the bar. They do nothing while a
question is open or a text field has the focus.

The Play page searches for sessions and has every way to join, also for a Discord, website or rejoin join. `SessionBoard` holds its rules:

- A session that is listed online, answers on the local network and is saved is one line, by its most direct way.
- Sessions this install can enter come first, then full ones, then those it cannot enter. Inside these groups somebody
  playing goes before nobody, near before far, a lobby before a round, then the most players and the name.
- The spy and merc place filters only keep sessions whose sides are known. Bots are listed on a side but not counted as
  players, so a session with bots shows its total instead.
- The large button names a side when only that side has places in a lobby, and the join asks the server for it. A round in
  progress is watched until the next one. A full session can be watched. Missing maps lead to Maps and content.

Keys or a controller show a session's details as they reach it and Enter joins. With the mouse a click shows the details
and a double-click joins, because the way to the details crosses other rows. A typed password is cleared when another
session is chosen. The online list is asked for again every 30 seconds, a session that answers directly every 3 seconds.
F saves or forgets a session that has an address. Under 1240×700 logical units the mode and the state move under the name.

The `play-light` smoke checks this from 800×600 to 4K. It also hosts a session with a password on this PC, finds it
through the search and joins it as a mercenary.

Create a session keeps its rules in `CreateSessionModel`. The maps are pictures with groups, a search and a random pick. Maps that share a name show their code. Beside them
are the choices most sessions need. Match Configuration takes the place of the maps and holds the rest: lives, disks, alternate
rules, voice, bots, hosting and demos. `SessionDraft` holds the page's wording:

- Who can join is Everyone, With password or Offline. A typed password is only used with the last two. An empty one is
  refused for With password. Whether the session is listed is a switch under Match Configuration, and the line below the choice says so.
- Fill with bots and Leave open are the usual fills. Set teams gives exact numbers and starts with one bot on each side.
- The page opens with the last session's setup. Practice and Alternate rules always start off (`SessionDraft.StartFrom`).
- Match Configuration says how many of its rules differ from the map's. Map defaults takes them back and leaves the player slots, the
  minutes and the bots alone. Another map or mode brings its own rules.

Moving over a map only lights it. Enter or a click chooses it, and a second one goes on to Create session. Tab steps
between the groups. What was set stays while the game runs, so leaving the page asks nothing; it is saved when the session
is created.

The `create-light` smoke checks this from 800×600 to 4K, including that the arrow keys reach everything. It then creates
an offline session with a password.

In the Lobby Room the two sides stand next to each other, with the way to join a side under its players. Your own side has
Change loadout and Armoury there instead. `LobbyWords` holds the page's wording:

- The line beside the large button says who the match waits for, or why it cannot start.
- The large button is Ready, Cancel ready, Start match or Cancel start. After it changes, it ignores presses for 0.4 seconds.
- A player's row shows the level, the ping, what holds them up and whether they are ready. Only your own row names
  equipment, because the server does not send anybody else's.

Enter on another player's row puts their voice volume and, for the host, the ways to remove them in place of the chat.
G opens the loadout, T the chat. Escape goes back one step, then asks to leave. Windows under 1240×700
logical units leave out the map picture.

The `lobby-light` smoke checks this from 800×600 to 4K with made-up sessions: a guest, a host with bots, 24 players, a
player's actions and somebody watching. It then plays through the keys, the sides, the chat, the match rules and the start.

Match rules opens over the Lobby Room. The host also has Match Configuration there, which opens the same page on the rest of the
rules. Escape then goes straight back to the lobby. It uses the maps (`LightMapPicker`) and the rows (`LightRules`) of Create a session.
The host changes a draft and Apply changes sends it. Leaving with changes asks first. If the match changes under the
draft, both are kept and the page says so. A second press on a map goes on to Apply changes. Everyone else reads the map
and the rules and can only change their own demo recording, which holds at once without Apply.

Loadout opens in the lobby and in the In-Game Menu. The row on top is what the player carries,
with the spy's Cloak, which uses no slot. A slot, or 1 to 4, shows what fits it. Enter equips, and what another slot holds
changes places with it. A second Enter goes on to Save loadout. Locked equipment can be looked at and names its level.
The button for the other side moves the player there, so it only shows where that is allowed.
Leaving with changes asks first.

Briefing puts the original's two pages on one: the objective, the words about the mission and the site, and the plan with
the names of its numbered places. Somebody watching reads the mercenaries' words. Where the words
need more height than the window has, the up and down keys scroll them.

Strategic map has a button for each floor instead of Up and Down. 1 to 9 show a floor too. In a match each button says
whether you or how many teammates are on that floor, and teammates have their side's colour. `LightPlan` draws the
original's green plans in the page's own tones, because green only means spies here. Pictures in other colours stay as they
are. `LightLegend` writes the capitals of a legend in ordinary letters.

The `lobby-pages-light` smoke checks these four pages from 800×600 to 4K, that every item's text fits, the draft, a host who
loses the rights, and choosing, swapping, saving and leaving a loadout. It opens the briefing of every map for both sides at
three sizes and reads each to its end. It also shows the floors with players on them.

The Armoury has what can be dressed at the left, its finishes in the middle and the lit one tried on at the right. Only
looking at a finish changes nothing: Enter or a click wears it. A locked one says how it is unlocked and how far that is.
On Offline (this PC) the same press unlocks it. "Own colour" is the last finish of the suit, the light and the laser. The
button below its text opens a colour field, and the model wears the colour while the player looks for one. Closing the
field keeps it. A mercenary's balaclava is free for everyone
(docs/FITTED-SKINS.md, "Balaclavas"). Settings holds Online or Offline, Unlock all cosmetics, who sees cosmetics,
and which look to keep when the account has another one. Opened from the lobby it has no bar and Back returns there.

The `armoury-light` smoke checks it from 800×600 to 4K, every finish of every slot at three sizes, the keys, wearing and
unlocking, and that this PC's look and the account's stay apart.

Career has four parts beside its heading. Overview shows the level, both sides' records, the three unlocks nearest to their
goal and the last matches. Achievements shows each one as a picture of what it unlocks, with the lit one on the model. All
stats has every counter of `StatsModel` under headings.
`CareerModel` picks the unlocks and matches. A match that only the account's history has shows no side, because the server
does not say which one was played. An achievement is listed while a look it unlocks can be worn, by the same rule as the
Armoury's slots. One without looks that is named after a gun is listed while the stats list that gun. A round total appears beside a side's wins only when both were counted together.

Match history has the kinds of match that were played at the left, the matches in the middle and the chosen one at the
right with its players. The arrow keys and a click show a match. Enter and a double-click open its scoreboard, and so does
the button beside it. A match with a demo on this PC has Watch demo too. The search covers maps, players and servers. It
reads the same records as **Demos → Match history** (`DemosScreen.History.cs`), and that tab opens this page.
Its first two tabs open the Demos library.

The `history-light` smoke checks Match history from 800×600 to 4K: many matches, a saved demo, a demo online, an account's matches without
a side and none, then the kinds, search, order, more matches, keys, mouse and scoreboard.

Learn has five parts beside its heading: Training, Tips, Gadgets, HUD and keys, and Visit a map. They are the Tutorials
pages in one place, and the side the player reads about stays the same from part to part.

- Training shows both sides' lessons as pictures, with the lit one large beside them. The two drills (vision cancelling
  and grabbing) are off the page until they work again. It opens on the
  first lesson that is not done. A lesson whose map is missing says so and leads to Maps and content.
- Tips and Gadgets show what the focus is on. Enter goes on to the next one. Cloak stands among the spy's gadgets with the
  note that it uses no slot.
- The HUD picture is the original's without its frame. The part the focus is on stands out and says what it is for.
- The keys are the player's own for each side, on a drawn keyboard and mouse (`LightKeyboard`). They take the place of the
  original's two keyboard pictures, which name actions without their keys.
- Visit a map uses the maps of Create a session. A second press on a map goes on to Start visit.

The `learn-light` smoke checks these pages from 800×600 to 5120×1440 and with a live resize. It shows every lesson, tip,
gadget, HUD part and key at three sizes, then uses the keys, the mouse and the sides and starts a visit.

The results say who won, what the round earned and what is next, over the scoreboard. The same page opens from Match
history, the lobby's last game and the Demos page over whatever is behind it. Both teams show the counts that matter, the own
team first. The chosen player's every count is at the right, and a kept round can show its timeline there. The page opens on
the own row, because a key held at the end of a round must not start the next one.

Random map, Alternate rules, Customize bots and Bot profiles are windows over the page (`LightWindow`). The page behind
is dimmed and takes no key, click or focus until the window closes. The focus then goes back to where it was. Windows can
open over windows. Tab goes from group to group, Page Up and Page Down go through a long list, and Escape goes back one step.

- Random map has the playlists beside the reel. `StartReel` is the one place where the reel starts. Use map ignores
  presses for a moment after the draw, so a press meant for something else does not change the map.
- Alternate rules shows each ability and gadget as On or Off. Everyone but the host only reads them.
- Customize bots and Bot profiles share `LightBotEditor`. Enter on a row opens its choices in the bot's place. For a
  finish the bot stays above them and tries on the lit one. Nothing changes before Enter or a click. A choice that is not
  allowed can be read with its reason.

The offline lobby is the Lobby Room without what needs other people: both sides, the job on the map and one large button,
which is Ready and then Start match.

The `popups-light` smoke checks the random map, the alternate rules and the offline lobby in every window size.
`popups-light-bots` does so for the bot windows, and `popups-light-presets` for Session presets and Map playlist, which it then
uses on Create a session and in the lobby. `popups-light-use` works through all of them with keys and mouse: what they
change, their questions, the clipboard, and where the focus goes.

On a screen wider than 2:1 the content of every light page keeps to the middle (`UiLight.Edge`), so a row's name and its
values stay together. Bars and pictures still run from side to side. The light smokes use the 16 windows of `LightSizes.All`:
4:3, 5:4, 16:10, 16:9 and ultrawide up to 5120×1440. The `menu-text` smoke changes the window 36 times and checks that no
text is left as solid boxes (`MenuPage.RedrawSoon`).

The settings of the Accessibility page apply to every light page. `UiLight.Spy` and `UiLight.Merc` follow the team colours, so
read them when drawing. The `light-access` smoke opens the pages with blue and orange sides and the largest text and looks
for original side colours, cut text and controls without a name for a screen reader.

The `light-pad` smoke walks these pages with a controller alone. The D-pad has to reach everything that takes the focus. A new
page goes into the list in `LightAccessSmoke.Pages`, which both smokes use.

The `results-light` smoke checks both from 800×600 to 4K: small, full, earning, unfinished and old rounds, a deathmatch, a
timeline and the keys.

Options draws its pages in the look (`OptionsMenu.Light.cs`, `OptionsMenu.LightPages.cs`). The list
at the left holds whatever tabs there are. The chosen role opens its own pages under it. Every setting made with the row
builders becomes a `LightSetting`: one row with its name and its controls, lit while one of them has the focus. A new
setting or tab needs nothing more. What the lit setting does is at the right, or under the list in a small window.
`LightSkin` dresses the ordinary controls. Left and Right change a slider or a list. Enter on a slider goes to its number.
Left from any other row goes back to the pages, and Tab goes through the groups. General holds the player name, the import
from Enhanced and Reset all. The crosshair, the HUD editor's picture and the brightness pattern are the same drawings.
A key that is in use asks in the page (`LightQuestion`). Over a round or a lobby, the page under Options gets no keys.

The `options-light` smoke checks every page at the sizes in `LightSizes`. It then uses the keys, the mouse, a new key with its questions, the brightness test, Apply and leaving with unsaved
changes.

The `career-light` smoke checks it from 800×600 to 4K: a full, new, older and signed-out career, every counter, every
achievement's words and picture, the keys, a scoreboard and the question before an offline reset.

Account shows one thing to do over the menu's picture until somebody is signed in: find a server, sign in, finish in the
browser or choose a name. The server's answer stands under it. Signed in, the rank, the prestige and the account's own
actions are at the left. The career in six numbers and the titles are at the right. Entering a prestige asks first and the
answer that changes nothing has the focus. A locked title can be lit to read how it is unlocked. An account that did not
load offers Try again.

What's new lists the latest five releases with the chosen one's notes beside them. The arrow keys and a click show a
release. The announcement has the page to itself. Lines of both stay under about 90 letters on any window.

These pages share `LightPageFrame`: the ground, the heading, the bar, the keys, Tab from group to group and a focus that
never gets lost.

The `account-light` smoke checks these pages from 800×600 to 5120×1440 with made-up accounts and asks no server:
every state, the titles, a name change, the question before a prestige, the releases and the links.

The In-Game Menu is one dark column (`LightPauseMenu`) at the left, so the game stays in view. The middle of the screen,
where the pointer appears, has nothing to press. A question takes the list's place and opens on Keep playing. Coming back
from any page returns to the line it was opened from. Besides the half second in which the menu takes no keys, the column
ignores clicks in that time and a key that is still held from play. A question ignores presses for 0.4 seconds. The rules
and actions are those of `InGameMenuModel`.

The loading page shows the map's picture with its name, the mode, the side and a tip. The map loads in one go in which no
frame is drawn, so there is no progress bar. The connecting page names the server, each way it tried with how that went and
the seconds waited. Stop connecting or Escape ends a join. Between maps, and in a round this PC cannot show, Leave the
session asks first. Join by address is reached from the Play page or the main menu.
Escape goes back to the one it was opened from.

On windows wider than 2:1 these pages keep to the middle. The loading picture fades out at its sides.

The `ingame-light` smoke checks every state of these pages at 16 window sizes from 800×600 to 5120×1440. It then joins an
address on this PC where nobody answers and stops. Last it plays a round with a key held while the menu opens, every page the
menu opens and leaving.

The Demos library has the filters at the left (mode, storage, order, Save demos, the folder), the demos in the middle and the
chosen one with its actions at the right. On this PC, Recent online and Match history are its tabs. The arrow keys only show a
demo. Enter or a double-click watches it. A demo of another game version says which version plays it and offers no Watch.
Deleting asks first. An empty list says why it is empty and offers the next step.

Maps and content uses the same layout (`LightLibrary.cs`). Its parts are Maps and Animation packs. The
groups come from `ContentIndex.ListedCategory`: the eleven launch maps are under Chaos Theory, the enhanced maps and
their 3v3 versions under Chaos Theory - Enhanced, and the Double Agent maps under SCDA. The other maps of the PC game's
updates and map packs are under Community. `MapFamilies` holds the rule, which Create a session uses too. Enter downloads the map or its
update. A running download shows its progress in the list and beside it, where Stop replaces Download. Removing a map asks
first. Folders shows where maps are kept. The setup page shows its three steps and one Quit button.

The details beside a list have no picture box when there is no picture, as for a map that is not downloaded. They give
their picture up before their text, then the text scrolls. The buttons always stay in view.

The `library-light` smoke checks these three pages in 23 states at 16 window sizes from 800×600 to 5120×1440. It uses made-up demos and
maps, so it contacts no server and changes no map. It only deletes recordings that it wrote itself.

The loading page between maps is the original's (GUI.loading): "Loading...", the mode's picture (common `L_Story`,
`L_diskhunt`, `L_Death`) and name, and the map's explanation of the mode for the player's side
(SMapSettings.ModesStrings). Under them a tip for that side (enh:ui.tips, `LoadingTip`): one of the team class's
aTipStrings, which Enhanced rewrote (silent movement, proxy mine speed, EMF ghosting; converted from SBase.int into
`shared/classes.json`), with its key tokens named from the player's configured actions and preferred input order,
including custom aliases and split command groups. An action without a key shows `Unbound`. The original shows those tips only on the
death page. The results open with the HUD's `P_EndGame` banner (a Magma page), then the end menu; in Merc Deathmatch
its headline is Reloaded's line instead of a side: "*name* wins with *n* kills", "Draw at *n* kills" or "No kills
scored".

Online results show **Next round** while a series has rounds left; the host can separately **End series & return
to lobby**. After the final round the host sees one **Return to lobby** action, while guests can mark themselves
ready with **Continue to lobby**.

Once a network round's map is in, the original's Loading_Menu list (`game/Scripts/Online/RoundStartList.cs`,
spec/game/match-lifecycle.md "Waiting for players") stays over the round's view until the match begins: "Waiting for
players (ready / expected)" and a line per player of the session, "is ready" when his PRI reports waiting to play
(`bWaitingPlayer`, replicated), "is connecting" while he loads, "Loading..." when he has no PRI on the map yet, and
"Player timed out..." for one dropped (or gone) while the round loaded. The server already sent all of it (the PRIs
and the session's player list); nothing new travels.

The main menu's Quit asks first (GUI.ConfirmQuitPage, `ConfirmBox`): "Are you sure you want to quit?", Cancel or
Quit Game; Escape cancels.

## Screen sizes and resizing

Every page is drawn on a canvas of its own. `WindowPicture.PageScale` gives its scale, so text, controls and spacing grow
together on larger displays while small windows keep readable text and scroll. The canvas enables scale-based oversampling:
dynamic fonts and SVG icons rasterize at their displayed size, also after a live resize. Rank icons refresh inherited
sampling when revealed, since account data can arrive after the canvas was scaled.

Below 1240×700 logical units a page uses its compact sizes. On a screen wider than 2:1 its content keeps to the middle. The
smokes named with each page above check 16 window sizes (`LightSizes.All`): control bounds, cut text, focus and scrolling.
Windowed runs save images with `SVM_PLAY_SHOTS`. They use made-up accounts, sessions, demos and maps, so they touch neither
the player's files nor a server. The `demo-ui` smoke checks the playback controls with a temporary demo at 800×600,
1280×720, 1920×1080 and 3840×2160, then shrinks back to 800×600.

## Dashboard information

What's new shows the latest five stable releases in the game.
Release notes are plain text, never executable HTML or BBCode. Announcements use the existing admin website's
announcement field; an empty message hides the card, and long notices open in a scrolling detail page.

Community activity counts players and sessions in the master's public game list, refreshed every 30 seconds.
These are heartbeat snapshots, not the total number of signed-in users. Status/announcements and signed-in account
progress refresh at most once a minute; release notes use the shared master's ten-minute cache. Polling starts only
while the dashboard or a detail page is open. Failed refreshes retain received information with a stale label;
missing endpoints on older masters leave the rest of the menu usable. Changing the master discards old responses.

Career's Overview shows the three unlocks nearest to their goal (`CareerModel`). Unreported progress is not invented.

```powershell
tools/ci/godot-smoke.ps1 -Tests menu-light,account-light,career-light -ExpectedFailures @()
```

## Screenshots

**Take screenshot** (Print Screen by default, under Interface in the controls) saves a picture of the screen to
`user://screenshots` in matches and menus. Windows can be set to open its own capture tool with Print Screen;
choose another key then. Screenshots stay on your computer.

## Player stats and match history

Account and Career are described under [In the light](#in-the-light). Their counters come from `StatsModel`, including
uncapped totals and values that an older master does not report or that have no denominator.

Stats, Achievements and Armoury switch between **Online (account)** and **Offline (this PC)**
([offline progress](PLAYER-STATS.md#offline-progress)). They open on the account when signed in, else on this PC, and
over a lobby on whichever the session uses. The offline Armoury unlocks items on selection and has Unlock all cosmetics;
offline Stats has Reset offline progress. Both ask first.

## Menu music and sounds

The menus play the original's menu-level music (`game/Scripts/Audio/FrontEndAudio.cs`, docs/AUDIO.md "Front end"):
the Entry level's Song (Menu_music1) on the main menu and the pages under it, the Lobby level's (Menu_music2, the
longer track, enh:audio.lobby_music) in the lobby, nothing on the loading pages, the results or in a round. The
lobby plays a beep when a player joins (rl:qol.lobby, rl:audio.join). The songs come from the converted Entry and
Lobby maps (the maps step); without them the menus are silent.

Options > Audio > Menus has Your own menu music. It plays a file from this PC in place of both songs (docs/AUDIO.md "Your
own menu music"). Use game music brings the songs back. A file that cannot play is named under the row with the reason.

## Flow

```
Main menu ── Create a Session ──> Create Session ── Create ──> Lobby Room (host)
          ── Find a Session  ──> Sessions (LAN, saved, master; the selected one's players by side) ── Join ──> Loading ──> Lobby Room
          ── Join with IP    ──> Server Address, Server Port, Password ── Join ──┘
          ── Account         ──> Sign in with Discord ──> (browser) ──> pick a name ──> stats, achievements
          ── Tutorials       ──> View HUD, Tips, Gadget Details, Spy / Mercenary Tutorial Maps ── a map ──> Loading ──> tutorial
                             ──> Visit a Map ── Launch ──> Loading ──> the map alone, help paths shown ──> (end) Tutorials
          ── Bot profiles    ──> the player's saved bots, over the main menu (no session needed)
Lobby Room ── Start match (server validates readiness) ──> Loading ──> round ──> results ── Next ──> next game of the series, or the Lobby Room
```

## Create Session

How the page is laid out is under [In the light](#in-the-light). What the page's rows mean follows.
Create session immediately shows a busy state while preparing appearance and starting the host; repeated clicks
cannot start another request. A failed start restores the button and explains the error.

Rows, captions and ranges are the page's (spec rules 1 to 9):

| Row | Range | Notes |
|---|---|---|
| Choose Map | the installed maps of the map list's playlist | the host's rules stay, or the map's own load ([Keep my rules](#keep-my-rules-and-the-map-playlist)) |
| Game Mode | the map's modes, then Merc Deathmatch | as for a new map |
| Password | 16 of `a-z A-Z 0-9 . _ -` | |
| Voice Chat | Modern, Classic, Team, Open | the hint under it: "Team always - hackable coms", "Living team - hackable coms", "Team always - no com hacking", "Everyone hears everyone" |
| Player slots | 2 to 24 (24) | total human players and bots, supporting 12v12; spectators have their own places |
| Bots | Off, Per Side, Fill Slots, Custom teams | Custom teams offers separate exact bot counts; humans take priority when slots fill |
| Spy bots / Mercenary bots | 0 to 24 | Custom teams only; total player slots still apply; 0 means no bots on that team; Spy bots is hidden in Merc Deathmatch |
| Customize bots | | opens the page of the same name ([below](#customize-bots)) |
| Revenge | | two games, sides swapped for the second; hides Games in a Row. Hidden in Merc Deathmatch, which has no sides |
| Random Map | | after the series, the next map is drawn at random (never the same one twice in a row). It turns the map playlist off |
| Keep my rules on a new map | on | [below](#keep-my-rules-and-the-map-playlist) |
| Map playlist | off | [below](#keep-my-rules-and-the-map-playlist) |
| Voice in Lobby | on | players talk in the lobby |
| Auto balance | off | Game_Settings' row (hidden and always on in the original): a joiner asking for the bigger side goes to the smaller one, and nobody may switch to a side that would then be two people ahead. Hidden in Merc Deathmatch |
| Alternate | off | Alternate Mode; "Alternate rules" under Match Configuration opens its page (below) |
| Games in a Row | 1 to 10 | |
| Game Length (min) | 0 to 20, 0 is "Inf." | |
| Spy Lives ("Kills to Win" in Merc Deathmatch) | 0 to 10 ("Inf."), kills 1 to 100 | |
| Mercenary Lives | 0 to 10 ("Inf.") | |
| Respawn Length (sec) | 1 to 15 | the map's own value is at least 5 (1 in Merc Deathmatch) |
| Active Disks, Disks to Take | 1 to the map's most | Disk Hunt only; Disks to Take never above Active Disks |
| Practice | off | Reloaded's practice server: unlimited lives, 1 s respawn, `!heal` `!regen` `!tank` `!kill` `!ammo`, no stats (docs/ONLINE.md, "Practice servers") |

The maps (an OpenSCCT addition, `UI/LightMapPicker.cs`) show a landscape picture for each map of the selected mode. Searching and
filtering do not change the selected map.
The map group choice offers All installed maps, Chaos Theory (the eleven maps shipped with the original 2005 game),
Chaos Theory - Enhanced (excluding 3v3 variants), SCDA (Double Agent), Community maps (everything outside those families)
and 3v3 optimised maps. Enhanced 3v3 variants remain in All and 3v3 optimised; community 3v3 maps also appear in Community.
The search box matches the map's
name, its name without the variant word, or its short code (for example `AquaE`, ignoring case). The group choice is kept in the settings
(`active_map_playlist`, All on a first run); the groups work without the optional shared catalog data.

Added for hosting from the game (the original took them from Ubi.com or the LAN service): server name, UDP port
(28888), the master server, list on the master, map the port with UPnP. **Offline session** hosts without the master, the
listing and UPnP, whatever those fields say. It opens all equipment for everyone in it. **Unlock all equipment offline**
in Options (HUD tab) and in the equipment menu is the same saved choice; players on the LAN or a direct address can still join. The page keeps its last values
(`user://online.cfg`, `[host] setup`).

Every page names a map the same way: the catalog's name of the original's map list (ENHANCED STEEL SQUAT,
docs/MAPS.md), else its id (`UI/MapTitles.cs`): Create Session, the lobby, the server browser's Map column and the
loading page. The server's own chat line ("Next: ...") still names the id. The loading page of a round shows the
mode and the map's words only; the join steps (direct, NAT punch, relay) show while joining.

## Tutorials

The original's tutorial pages (GUI.Tutorials_Page and the pages it opens; spec/game/tutorials.md), from the main
menu's Tutorials button:

| Page | What it shows |
|---|---|
| Tutorials | View HUD, Tips, Gadget Details, Spy Tutorial Maps, Mercenary Tutorial Maps, Visit a Map, and a line of the player's progress (an OpenSCCT addition) |
| Spy / Mercenary Tutorial Maps | a tick and a name per map: spies `TSP20` to `TSP23` and the Exam `TSP29`, mercs `TME30`, `TME32`, `TME33`; a row plays the map (greyed when the map is not converted) |
| Tips | nine tips per side, Switch Team; a tip shows its picture, legend and explanation (keys named from the player's layout), Next wraps |
| Gadget Details | the side's eight gadgets, Switch Team; a gadget shows its HUD icon, explanation and legend, Next wraps |
| View HUD | the spy or merc HUD picture with its labels; A switches side; Keyboard shows the keyboard pictures (Configuration 1 and 2) |
| Visit a Map | the host maps that play Story, the side's picture, Switch Team, Launch |

A tutorial or a visit is played offline, alone (no bots), in Story with the original's offline rules: no time limit,
unlimited lives, 5 s respawn. When a tutorial round ends with the player's side winning, the map is marked done (the
spy exam also marks the exam passed); 10 s after the end the next spy or merc tutorial not done starts, or the
Tutorials page opens once the exam (spies) or all three (mercs) are done. A visit shows the map's help paths (the
in-game help is on for the visit only) and ends back on the Tutorials page. The progress and the maps already played
are kept in `user://tutorials.json`.

In the Lobby Room, Launch and Ready proceed immediately, including on maps the player has not played before.

Texts come from the converted GUI.int and pictures from `Tutorials_PC` (the ui content step; rebuild it with
`python -m svmbuild ui`, see content/README.md). Without them the pages open with their titles and
empty texts. Differences from the original: the TutoOrExam page (the online button's exam gate) is not shown; the
keyboard pictures, which no PC menu opened, are reachable from View HUD; leaving a tutorial through the In-Game Menu
returns to the main menu. Tutorial and Visit a Map zone hints are enabled for the offline local player through both
the map trigger and HUD handler, despite offline play using a local client/server session.
The information panel holds its open frame while a hint is active and hides queued game messages underneath it.
Unlit direction and information meshes retain their emissive symbols; existing packs recover these layers from
their base materials without reconversion. The `visit-map` smoke checks the real visit launch, marker materials,
authored node text, and both teams' hint panels remaining visible, updating and clearing.

## Alternate Mode

Create_Match's "Alternate" box and its page (GUI.AlternateModeSettings). With Alternate on, the host picks, per side:

| Spies | Mercenaries |
|---|---|
| Thermal Vision, Night Vision, Grab Player, Elbow Hit, Lethal Drop Tech | EMF Vision, Motion Tracking Vision, Elbow Hit, Lethal Drop Tech, Torch Light, Laser Sight, Berserk, Charge |
| the eight spy gadgets, each allowed or not | the eight merc gadgets, each allowed or not |
| Number of gadgets 0 to 4 (never more than the gadgets allowed) | Number of gadgets 0 to 4 |

and the Cinematic Camera, which lets living players fly a free camera and hide the HUD (docs/HUD.md). Untouched values are the stock ones (every ability but the lethal drops, every gadget,
four slots, no cinematic camera). With Alternate off a match uses the stock values, except Deathmatch, which gives
spies the lethal drop, takes the mercs' EMF and motion tracking vision, laser and berserk away and allows one gadget a
side (flash bang, flare launcher), as Create_Match's Apply does. The values travel in the setup line (`SvmAlt`, plus
`SvmHack` for extra hacking time), go
into the host's settings object (`AlternateRules.ApplyTo`) and from there into each round's replicated game info and
team infos, which gate the abilities (goggle modes, grab, elbows, lethal drop, torch, laser, berserk, charge) and the
gear menu's choices and slots.

Six more OpenSCCT additions, all at the original's behaviour until the host changes them:

- **Knock-out time** (1 to 30 seconds, default 7): how long a full knock-out keeps either side down. The short falls
  (a charge, a lost counter-grab) keep their own times.
- **Lethal grabs** (spies, on): off, a grab always ends in a knock-out. A neck break or a choke knocks out as well. The merc
  keeps at least 1 health. The pull over a ledge, which always kills, is not possible.
- **Shocker** (spies, on): off, the pistol can still be drawn and aimed, and its laser works. The trigger only clicks. The
  server refuses the shot too. Sticky cameras and the other launcher gadgets are not affected.
- **Cloak** (spies, on): off, the cloak does not come on. The server refuses it too. The energy gauge stays for the Shocker,
  and the Loadout page says that the cloak is off in this match.
- **Remote hacking** (spies, off): on, spies hack computers and panels from up to 12 metres, as in *Double Agent*. They aim,
  press Use and must keep the target in sight. Computers can no longer be used by hand. [REMOTE-HACKING.md](REMOTE-HACKING.md)
  has the rules. The spies' Loadout page says how to use it.
- **Guns** (mercenaries, all on): one switch for each of the three main guns. The Loadout page shows a gun that is off as
  "Off in this match" and does not take it. A merc whose saved gun is off carries the FN2000, or the first gun that is on
  when the FN2000 is off too. The saved choice stays for other matches. The server gives the same replacement whatever a
  client asks for. Bots, respawns and side changes follow the rule, as does the respawn gun of Merc Deathmatch. One gun must
  stay on: the page and the console refuse to switch off the last one. A setup with all of them off keeps the FN2000.

They travel as `SvmKo`, two bits of `SvmAlt`, `SvmCloak` (1 for the cloak plus 2 for remote hacking, left out when it is 1) and `SvmGunsOff` (1 FN2000, 2 submachine gun, 4 shotgun, added up).
Rules saved by an older version read as the defaults.

**Additional hacking time** adds 0 to 30 seconds (default 0) to every computer, switch panel and modem hack while
Alternate is on. The map's own time still counts, so a 10 second computer with 5 extra seconds takes 15. Bombs, disks
and held switches keep their times. The setting is an OpenSCCT addition: the game files on hand have no such value,
which makes the range an estimate. The server adds the time and clients show it in the hack percent.

In the lobby's match rules, "Alternate rules" opens the page while Alternate
is on: editable for the host (Save rules updates the match settings draft), read only for everyone else. The host
then uses Apply changes in match settings to send the draft to the server.

### Keep my rules and the map playlist

Two OpenSCCT additions under "Between matches", on Create a session and in the lobby's Match rules. A dedicated server has
its own rotation, so its lobby does not show them. Nor does the lobby of a host on 0.8.185 or older.

**Keep my rules on a new map** starts on. Another map or mode, a random map and the playlist then keep every rule the host
sees: game length, lives, respawn, games in a row, bots, voice and the rest (`KeptRules`). What the map cannot do is held to
its limits. The kill limit and the disks belong to their mode and come back with it. A disk count that a small map cuts
comes back on a larger one. Merc Deathmatch has no sides, so its lives and respawn are its own. Off, every map brings its own
game length, lives, respawn, disks and kill limit, as before. **Map defaults** takes the map's rules either way.

**Map playlist** (`PlaylistPanel`) is an ordered list of up to 100 maps, each with its mode. Maps are added one by one or
from the ready-made playlists and map groups (docs/MAPS.md), moved, shuffled and removed. Nothing changes before Save
playlist. Switching the list on sets up its first installed map. After a match or a series the session goes on to the next
entry (docs/ONLINE.md, "Rotation"). A map that is not installed is marked and passed over. At the end the list starts over
or turns off. The playlist and Random Map turn each other off. A guest's Match rules name the next map.

Both are kept in `user://online.cfg` (`[host] plan`, `[host] kept_rules`).

## Lobby Room

How the room and its Match rules are laid out is under [In the light](#in-the-light). The rules behind them:

- Unlimited lives and mode-specific disk/kill targets are named. The Briefing has the full map-specific instructions.
- Joining a side and watching honor the existing team/ready/mode rules.
- The loadout opens the gear picker with the live match's restrictions. It is not offered to spectators or during a countdown.
- The chat speaks to All or to the own side. Pending text survives session updates. Team chat from spectators is refused
  without clearing the draft or sending it publicly.
- A player's row opens the voice volume (0-200%), mute and permitted host moderation. Kick, Ban and Voice Ban/Unban retain
  confirmation; losing host control dismisses pending moderation.
- Player slots controls the combined capacity for humans and bots. Set teams gives Spy and Mercenary bot counts
  independently, including zero. Reducing slots makes bots leave first and never removes connected humans; requested bot
  counts are retained when capacity grows again.
- Apply changes sends the draft to the server. Leaving with an edited draft asks first. Map picking and Alternate rules update
  the draft rather than applying implicitly. Changes received while a host draft is edited are flagged for review.
- Save demos is a personal switch for hosts and guests alike. It is saved immediately and chooses whether upcoming rounds are
  saved under Demos on this computer; see [Demos](DEMOS.md) for delivery and playback.
- The room never previews unapplied settings. Applied changes appear as notices in the chat. Server changes still control
  readiness invalidation and launch behavior.
- Start match / Cancel start is the host's primary action; clients use Ready / Cancel ready. Countdown, named unready
  players, map mismatches, download progress/failure and waiting-for-host messages are shown beside it. The server checks
  launch requests again.

The two-process `net-lobby` smoke hosts from Create a session, finds the session in the list, joins with its password,
changes a rule before applying it, reads the rules as a guest and uses a player's actions. `net-bots` does the same with bots.

Per-player volume and mute (rl:voice.mix) are Reloaded's: its overlay sets a player's volume with the scroll wheel and
mutes with a click. The rewrite puts the same control in each lobby player menu and shows Reloaded's overlay in the round
("Guest - volume 40%", "Your microphone is muted"). Choices last for the visit, kept by player name.

## Customize bots

`BotLineupPanel`, on Create Session and in the Lobby Room's settings. It lists the bots the session will have, by side.
For each one it has a saved profile to start from, the name, skill, play style, a mercenary's weapon, four gadgets, the
cosmetics and a picture of the bot wearing them.

- The list follows the bot count, the player slots, the mode and the people on each side. In the lobby it changes while
  the page is open. On Create Session the host counts as a spy, because the lobby puts the first player there. In Merc
  Deathmatch he counts as a mercenary.
- A side without bots shows one bot, marked "Not in this session". It can be prepared for later.
- Settings of a bot that is not listed are kept and return when the session has that bot again. Reset all clears those
  as well, because it should leave nothing to come back.
- A weapon or gadget this session's rules leave out stays the bot's choice. The page names what the bot carries instead.
- **Varied gadgets** leaves the gadgets to the match, which gives each bot of a side a different mix (docs/AI.md, "Varied
  kits"). Untick it to choose them one by one. Randomize and Reset work on one bot or on all.
- Every setting has a padlock for Randomize ([Randomize and locks](#randomize-and-locks)).
- **Profile** sets the selected bot from a saved profile of its side. It shows a profile's name as long as the bot is
  exactly like it. **Save as profile** keeps the bot in the library. **Bot profiles** opens the library, where
  **Use for** gives the selected profile to the bot.
- Nothing is kept before Save bots. Cancel, Escape and the controller's B ask before discarding changes. Save as profile
  is the exception and saves the profile at once.
- Below a width that fits both columns the bot stands under the list, and choosing a bot goes to it.

### Randomize and locks

Randomize draws a name nobody has, a play style, traits, a weapon, gadgets and a look. A closed padlock beside a setting
keeps it as it is (`BotLocks`, `LightBotEditor.Locks.cs`). It works the same for Randomize all and in Bot profiles.

- The skill starts locked. The finish of the weapon has one padlock, whichever weapon the bot carries.
- The padlock of the Traits row locks all traits. Each trait has its own too. The one of the row is half closed while
  only some are locked. A locked trait that nobody moved stays on its preset.
- Right goes from a row to its padlock. L, or X on a controller, locks what is lit. The sliders need that, because Left
  and Right move them. In the traits the padlocks stand under the one beside Reset, and Left goes from each to its slider.
- **Unlock all** opens every padlock.
- The locks are the player's, not the bot's. They hold for every bot, in both windows, and are kept on this PC in
  `user://bot-editor.cfg`. A profile, its code and the server never have them.

Randomize draws each trait round its preset for the bot's skill and play style (`BotTraitDraw`), most within 15 points
and a skill trait closer. Only a preset reaches the ends of the scale. Aggression, hunting and blind fire rise together
while caution and patience fall. Curiosity rises while holding and mines fall. Two traits that contradict each other,
such as aggression and caution, are never both high or both low.

### Traits

The **Traits** row opens a slider for each trait in the bot's place (`LightBotEditor.Traits.cs`), in three groups: skill,
personality and play style. A side sees only the traits that do something for it: 17 for a mercenary and 15 for a spy. The
line over the sliders says what the lit one does. The names and lines are in `BotTraitRow`, the effects in docs/AI.md, "Traits".

- A slider nobody moved shows "Preset" and stands where the bot's skill and play style put it.
- Choosing a skill or a play style fills the sliders that belong to it again. The others stay as they were set.
- Left and Right move a slider by 5. Enter or A puts it back to its preset. **Reset** does that for all of them. Escape or B
  goes back to the bot.

The page uses the names, gadgets and weapons of the Equipment page and the cosmetics of the Armoury. The rules behind
it: docs/ONLINE.md, "Customized bots".

## Bot profiles

`BotLibraryPanel`, from **Bot profiles** on the main menu and in Customize bots. A profile is a named bot of one side:
its name in a match, skill, play style, traits, weapon, gadgets and cosmetics. It belongs to no slot and no session. A player
starts with four examples (Shadow, Runner, Trapper and Breacher), which are ordinary profiles to change or delete.

- New spy, New mercenary, Duplicate, Randomize and Delete work on the list, which holds up to 200 profiles. Delete asks
  first. Changing the side keeps the name, skill and style, since gadgets and cosmetics belong to a side. Two profiles
  cannot have the same name. Nothing is kept before Save profiles.
- A profile that names a gun that left the game gets the usual weapon.
- **Share** ticks one or more profiles and copies them as a code or saves them as a `.scctbots` file. The file holds the
  same text.
- **Import** takes a code or a file and lists what is in it before anything is added. A code already on the clipboard is
  filled in. An import never changes a profile the player has: an identical one is skipped, and one with a taken name
  gets a number.

A code is `SCCTBOT1-`, base64 and a full stop that shows it is whole (`BotProfileCode`). The bytes are the first four of
the text's SHA-256 and the deflated text, with one line for each profile: the escaped title, `|` and the bot as
`BotProfile.ToText` writes it for the lobby. Codes come from strangers. Text and files over 256 KB are refused, and so is
anything that inflates to more. Every value passes `BotProfile.Checked`, so an unknown weapon, gadget, cosmetic, skill or
style becomes the usual one, and the import says which. A higher number after `SCCTBOT` asks for an update of the game.
Later settings go at the end of the bot's line, where this version skips them and says so.

Profiles are saved in `user://bot-profiles.json` (`BotProfileStore`, `BotProfileFile`) on this PC only. They are not part
of the account and are never sent to a server. A bot set from one is sent like any other customized bot. A write
replaces the file whole. A damaged file is moved aside as `bot-profiles.unreadable-<time>.json`. One with things this
version lacks is copied there first. Smoke runs keep the profiles in memory.

## Session presets

`SessionPresetsPanel`, from **Session presets** on Create a session and in the lobby's Match rules. A preset is a named
setup: map and mode, every rule, the alternate rules, the bots with their customized lineup, Keep my rules and the map
playlist. It has no place for the password, the port, the addresses, the session's name or the account. A player starts
with Standard, Practice and Few gadgets. They are for any map and mode, and can be changed or deleted.

- **Load preset** changes to the preset's map unless "Change to its map" is off or the map is not installed. The present map
  then stays, with the preset's mode if the map has it. "Use its customized bots" can be turned off as well. In the lobby a
  loaded preset is a draft until Apply changes.
- **Save this setup** and **Rename** ask for a name. No two presets share one. Saving under a taken name asks before it
  replaces that preset. **Delete** and **Replace with this setup** ask too. All of them are kept at once. The most is 100.
- **Share** and **Import** work as for bot profiles, with codes that start with `SCCTRECIPE1-` and `.scctrecipe` files
  (`SessionPresetCode`). The limits are the same: 256 KB of code and 1 MB unpacked. Every value is brought into the range of
  its row, and a map's name is only looked up among the installed maps. Settings and lines from later versions are left out
  with a note. An import never changes a preset the player has.

Presets are saved in `user://session-presets.json` on this PC only (`SessionPresetStore`, `SessionPresetFile`), with the same
care for damaged files as the bot profiles.

## Strategic map

The original's `StrategicMap` page (spec/hud/strategic-map.md): the shown floor's picture, the map's legend
(`LegendMapInBrief`) on the right, Up and Down at the picture's lower left with a "Floor 1 / 3" caption (only for a
map with more than one floor), and Back. In a match it opens from the In-Game Menu's Strategic Map button (Back,
Escape or the right mouse button return to the menu) and from F7, `DisplayStrategicMap` (Escape, the right mouse
button or F7 again close it); it opens on the player's own floor, and every half second the "you are here" marker
(turned to where he faces) and all team mates within the 24-player lobby limit blink and move. The positions of the mates come from the
server: the page asks for them (`UpdateMinimapParams`) and reads the replicated PRI fields. The Lobby Room's Strategic
Map button (an OpenSCCT addition) shows the selected map's pictures and legend without markers.

The pictures are map content: the maps step writes them to `ui/strategicmap/floor<n>.png` of each map folder, and the
ui step exports the two marker textures. Until the content is rebuilt (the `maps` step for every map, and the `ui`
step) the page shows "No map picture". A map without a strategic
map (the Cine, Clar, Kraus, Moun, Pana, Sanc, Sche, Shad, Slau, Stro, Term and Vert maps, among others) shows the
page with "No map picture"; maps without a snapshot camera (the tutorials, PyroD, SkysP, Ziop) show their pictures
without markers.

## Voice page

Reloaded's voice page, with the rows the rewrite has: Device (the system's default or a named microphone), Enable voice
chat, Voice Chat Volume, Buffering (jitter frames 1 to 12), Mute microphone, Microphone Volume, the microphone level
bar with transmitting or silent, Activation threshold, Release time, Push to talk with the bound keys (Caps Lock, team
Y, mute M), and Test my microphone (three seconds through gain, gate, Opus, a relay and the jitter buffer, then played
back). Settings keys are Reloaded's (`voice_push_to_talk`, `voice_activation_threshold`, `voice_activation_hold_ms`,
`voice_input_gain`, `voice_output_volume`, `voice_jitter_frames`, `voice_muted`, `voice_input_device`,
`voice_auto_gain`, `voice_noise_suppression`, `voice_noise_suppression_level`, `voice_echo_cancellation`) plus
`allow_voice_chat`. Auto-Adjust Mic Volume, Noise suppression with its level (Low, Standard, High, Extreme) and Echo
cancellation (experimental) sit under Microphone Volume (docs/VOICE.md "Microphone clean-up").

## Accessibility page

`OptionsMenu.Accessibility.cs` builds the page: team colours, high contrast, text size (50 to 150%), flashing, motion, captions and their arrows, mono,
spoken chat, one-handed layouts and press-instead-of-hold. The rules are in
[Accessibility](../spec/additions/accessibility.md). `AccessibilityRuntime` fits the menus to the window and names controls
for a screen reader. A new control needs a label before it, a tooltip or an `AccessibilityName`.

## Role configuration and shared controls

Options has **Spy**, **Mercenary**, Display, Performance, Audio, Voice, Accessibility, HUD, HUD editor, **Controller (Shared)** and General tabs. Each role contains
Bindings, Mouse & Aim, Controller Bindings and Controller Movement & Aim tabs. Mercenary also contains the custom
Crosshair editor and preview. The spy retains its original contextual reticle. Performance sits beside Display and holds the shared frame cap,
separate Spy and Mercenary caps, vertical sync, and latency/power settings. The mercenary FOV cap and shared vertical mouse
inversion remain under Mouse & Aim. The Controller (Shared) tab holds shared controller setup, stick behavior and
vibration settings.
Mouse & Aim follows the binding editor's category navigation and search, with Sensitivity, Scope & cameras,
Modifiers and View categories. Each setting has its own aligned row and exact numeric fields;
focusing or hovering a control explains it below the list. The Spy's View category also has Free camera while rolling
and Keep your view after firing a sticky camera (`sticky_cam_stay_out`, off). With the second one on, a fired camera is
placed and the Previous sticky camera key enters it. Both work with a controller too. A category dropdown replaces
the sidebar on narrow windows. Reset is a compact menu and remains staged until Apply. Role resets preserve the global Performance frame cap.

Display, Performance, Audio, Voice, HUD and Controller (Shared) use the same category/search browser. Display separates
screen setup, widescreen layout and image quality (Render scale, and Automatic render scale, `auto_scale_fps`: off, or a
frame rate that `DynamicRenderScale` holds by lowering the 3D resolution in 5% steps down to 50%, never above Render scale). Performance groups Max FPS and Vertical sync under Frame pacing,
then the Renderer choice (`renderer`: Standard, Fast (beta), the game's own frame of
[PERFORMANCE-LOWEND-2026-11.md](PERFORMANCE-LOWEND-2026-11.md), or Automatic, the default: Fast on integrated graphics and
Standard on a graphics card; it applies from the next map and `SVM_RD_FRAME=1` or `0` overrides it),
separate from latency and power settings. Voice keeps playback,
microphone processing, transmission, shortcuts and microphone testing in distinct categories; the live meter
and test retain their existing behavior. Controller Movement & Aim uses the same settings browser for role-specific
sensitivity, movement and button layout.
Crosshair settings use the same rows with a live preview dock on wide windows and a Preview button on smaller
ones. These settings browsers and Mouse & Aim open with **All** selected, show category headings across the combined
list and search results, and use the binding editor's divider between the category sidebar and settings.
HUD starts with HUD colour (`hud_colour`, docs/HUD.md "HUD colour"). The HUD editor's preview shows the chosen one.
HUD editor has searchable element navigation, aligned properties, a persistent drag preview and a compact
More menu for presets, resets, copying and importing. Browsing and editing stay within the existing Apply,
Save & Close and discard workflow; category and search selections survive page rebuilds.

Bindings use one action per row, with category navigation and search across movement, combat, gadgets, vision,
communication and interface. The category sidebar becomes a dropdown on narrow windows. Two independently
editable input slots are visible; additional inputs remain available through the extra-bindings control. Selecting
an action shows its description and shared-input effects. Applicable Hold/Toggle selectors sit inline beside the
action and its bindings. Arrow navigation follows the next row and scrolls it into view before reaching the footer.
Right-click an assigned
input for Change binding or Clear binding, or hover it and press Delete to clear only that input. Delete still edits
text normally in search fields and remains bindable during capture. The capture panel also offers Clear binding and Cancel.
Adding an input keeps the existing primary and alternate in place; replacing one keeps its column, including after
saving and reopening Options. Controller Bindings uses the same editor for controller inputs. Teammate-name visibility
settings live on the HUD page. The binding editor's More menu includes role resets.

The internal `FireMode` is the spy's ready/holster input (tap draws with laser, hold
past 0.5 seconds draws without it); mercenary **Switch fire mode** uses `bROF`, switching burst/full auto.
`bHoldBreath` steadies the merc scope. Spies have a separate `bCloak` binding (K / controller LB + RB by default)
for their built-in cloak, with immediate Hold or Toggle activation. Cloak consumes no gadget slot and is absent
from loadout and gadget-restriction pickers. Roll is spy-only. Gadget quick-use, alternate action and cloak/breath can be rebound
independently without deleting the other commands from their original combined key.

The options are organized for this game rather than matching the original menu. Inactive original shortcuts
(controls reference, HUD help and the legacy Quit command) are not offered as normal actions. Existing custom
configuration data is retained without advertising nonfunctional features. Keyboard-only menu/chat handlers reject
mouse assignments with an explanation rather than accepting a shortcut that cannot work. Voice shortcuts are
resolved from the active role's layout using the same input selection as gameplay, with the existing defaults
represented in older key layouts.

Keyboard conflicts offer Replace, Share key, Swap for a selected source, or Cancel; controller conflicts offer
Replace, Swap and Cancel. Adding, replacing or removing an input preserves the action's other inputs and unrelated
commands on a shared input. Custom command chains and aliases remain supported. Shared layouts are explicitly labeled **Use the same
bindings for both roles** (`use_split_spy_merc_keyboard` is its inverse): both roles then edit the Spy layout;
the separate Mercenary layout is retained. Existing controller assignments preserve their old full-key
behavior and are shown as saved assignments; the normal choices offer independent actions (`Action:<stable-id>`) do not require a keyboard binding and do not run
other actions sharing a keyboard key. Existing controller values are retained. Contextual controller presets,
including fire with tap-to-quick-use, are named complete assignments rather than silently flattened into one action.
Supported controller gestures remain the existing buttons, triggers, LS/LB combinations and Hold B. Capture waits
for the opener to release, previews a supported gesture and commits on release; B and Start can be assigned.

Keyboard and mouse inputs support Ctrl/Shift/Alt combinations, saved as canonical INI keys such as
`IK_Ctrl+Shift+E`. Left and right modifiers are equivalent. An exact assigned combination wins over its plain base;
otherwise the plain input works normally. Selection is latched on base press: adding a modifier afterward does
not change it, and releasing a required modifier ends the combination without starting the plain input. Standalone
modifier actions remain independent (including Shift's default interaction). Wheel combinations are pulses.
Focus loss, capture and gameplay overlays release accepted inputs and block held inputs until release. Voice
shortcuts remain available in ordinary menus but are suppressed while rebinding and while unfocused.

General shows the disk space that maps and bot navigation take. **Downloaded maps** clears every map installed from the
content list (not those made from the player's game, nor maps put in the folder by hand). It is off during a match or
lobby. **Bot navigation** clears the graphs this PC built and the downloaded packs. Both ask first and act at once.

All other edits, including keyboard bindings, remain in memory until **Apply** or **Save & Close**. Back confirms
before discarding unapplied changes. Section and role resets are staged; reset-all requires confirmation. Display
changes retain the 15-second rollback question, and Save & Close waits for its answer. Settings remain in
`user://settings.json`; key files remain `user://svm_keys_spy.ini` and `user://svm_keys_merc.ini` in Engine.Input
format. New complete snapshots preserve aliases and intentionally cleared keys across reloads; older overlays
are still accepted. Merely opening Options does not create key files.

**Import from Enhanced** (the options' bottom row) opens the system folder picker; any folder inside an Enhanced
SCCT Versus install will do. `EnhancedImport` reads Reloaded's `System\SCCT_Versus.config` (mouse and controller
sensitivities, controller tuning, display, graphics, HUD and voice settings; controller support is switched on
when it is on there, never off), and from the folder `System\_Profiles_.lnk` points to, the most recently played
profile `<name>_prf.ini` (inverted axes, volumes, mouse wheel, gear; not the player name) with its key layouts `<name>_kbd_0.ini` (spy) and `<name>_kbd_1.ini` (merc; one
layout for both roles when Reloaded's split keyboards are off). Closing the picker without a folder offers the
profile and key layouts alone, straight from ProgramData (no install needed). The result is staged in the draft like any other
edit and the note lists what was taken. Not imported: the microphone device, the profile's `MouseSensitivity`
(without effect in Reloaded) and settings OpenSCCT has no counterpart for.

The redundant mouse **Spy free look response** selector is removed. Loading/clamping an old profile folds its
fixed gain (1, 2, 2.5 or 3) into `controls_spy_kbm.free_look`, then sets `look_response` to Linear. The free-look
range extends to 30 so every valid legacy sensitivity retains its turning speed; repeated loads do not multiply
again. Controller curves remain: the inner 75% is linear and the outer 25% ramps to 2x, 2.5x or 3x. **Hold to
modify sensitivity** replaces the clutch label. For mouse input its multiplier scales sensitivity directly;
controller input is scaled before its curve. The merc's two enabled held modifiers multiply together.

Both roles now default controller free look, gun/look and vertical sensitivity to **0.6**. Saved sensitivity
values remain intact; resetting the role's controller settings applies the new defaults. While gameplay owns
the controller, raw A/B presses cannot activate menu controls or text chat; their role bindings still apply,
with Start opening the game menu by default. In menus, the D-pad and left stick make one initial step, wait
0.4 seconds, then repeat at 0.16-second intervals. Stick press/release thresholds of 0.65/0.35 prevent noisy
axis updates from advancing several rows. A activates, and B/Back/Start return. The optional **Quick chat**
action starts unbound in Communication for keyboard/mouse and controller; see [text chat](HUD.md#text-chat).

Options pages scroll vertically and wrap setting labels. Long controller choices have full-text tooltips. The
Display mode list reads "Borderless fullscreen" for Reloaded's `BorderlessFullscreen` value. `--svm-smoke=options-light`
checks every page, role subsection and setting at 16 window sizes, new keys with their questions, Apply and leaving. `SVM_PLAY_SHOTS` saves rendered review images.

The HUD tab opens with **HUD areas**: the event log (Modern, Classic or Off) and a switch for each optional part of
the HUD, many of them per role. The FPS and network displays (Never, Always, or Only during issues) are there too. The
page and the HUD editor's Visible boxes edit the same values. The rows are listed in [HUD.md](HUD.md).

An open list or dialog is a window of its own, which receives the controller's events instead of the main window.
`PadMenus` watches the focused one, so A chooses the marked entry and B closes the list.

The HUD tab's **FPS & frame timing** and **Network information** sections have independent position, scale and opacity
controls. Metric toggles, line/bar graph settings,
history duration and warning thresholds follow. Position uses percentages of available screen travel, with
0 at the left/top and 100 at the right/bottom. The usual Apply/Discard/Defaults behavior includes these settings;
details of the measurements and issue detection are in [HUD.md](HUD.md).

## Walk, gadgets and scope input

Spies can switch between third and first person with **X** (rebind **First / third person** under
**Options → Spy → Bindings**). **Perspective** selects **Toggle** or **Hold**; the same choice applies to
controller assignments, while a wheel binding always toggles the view. Separate **First person** and **Third person**
actions select that view on press and start unbound for keyboard, mouse and controller. For example, bind
**First person** to scroll up and **Third person** to scroll down; repeated notches keep the chosen view.
Existing X bindings are preserved. First person uses a collision-checked eye position inside the current
standing or crouching body, with a final rendered-frame
check that includes the near plane. Perspective changes cut immediately. If solid geometry leaves no safe eye
position, the world is obscured until the view is clear. Binoculars, remote cameras and scripted views take
priority; focus loss and a new possession reset the perspective to third person.

Both roles now expose **Walk**, **Next gadget** and **Previous gadget** as independent bindable actions.
Running is the default. Role Bindings sections offer Hold or Toggle for Walk, and the Mercenary offers Hold or
Toggle for scope aiming. These behavior choices apply to keyboard, mouse and controller. A scroll notch cannot
be held, so wheel-bound scope always toggles. Walk on the wheel follows the direction, as in the original: up runs,
down walks, and another notch the same way changes nothing. The original has these two speeds only. Hold sources are tracked separately: releasing one source
does not release another held source. Focus/menu cleanup clears held actions, and new possession restores running.

The Mercenary's new walk mode uses 0.5 input scale, including crouched movement; existing movement curves and
stance limits still apply. It is intentionally additional behavior rather than original-game parity. Scope and
other contextual wheel handlers continue to control zoom, camera views, interaction menus and mine selection.

The old shared wheel dropdown is removed. On load, legacy gadget-wheel bindings become NextGadget / PreviousGadget;
legacy speed-wheel bindings become Run / Walk, and ChangeSpeed becomes Walk. Run is retained as a hidden
compatibility command for old shortcuts, rather than offered as a normal action. Migration preserves other commands
and aliases, is idempotent, and is written with the next binding edit. Existing controller identifiers migrate to
equivalent action identifiers. Behavior settings persist as walk_behavior / scope_behavior in the role's keyboard
control group; the default is Toggle to preserve existing tap-based controls.

## Display page (the original's Video Options)

Beside Reloaded's rows (mode, monitor, window size, frame caps, shadow quality and smoothing, filtering), the
original Video_Settings' own:

- Post-render quality, Normal or High (`post_quality`, default High as DefaultProfile.ini's GraphPostQual 1). What the
  original's native GRAPHICPOSTQUALITY changes is not decoded; in OpenSCCT, Normal leaves the glow out of the normal view.
- Brightness configuration (GUI.Mire, `Options/BrightnessTest.cs`): the test pattern on black, three dark squares with
  a check mark in the left one; it is drawn at the levels of the original's calibrage
  picture. Back or Escape closes it.
- Display mode (`display_mode`): Windowed, Borderless fullscreen (`BorderlessFullscreen`) and Exclusive fullscreen
  (`Fullscreen`; Reloaded's names in the file). Exclusive covers the screen exactly, so the graphics driver can show the game
  without the desktop's compositor; borderless prevents that, so overlays and other windows stay well behaved on top. On
  Wayland the two are the same. **Neither changes the monitor's video mode**: Godot 4.7.2 does not, and OpenSCCT
  does not do it behind Godot's back. The game is drawn at the Fullscreen resolution and scaled to the monitor's own mode at
  its desktop refresh rate. So stretching never depends on the graphics driver's scaling setting, alt-tab and a crash
  leave the desktop as it was, and no choice can lose the signal. A refresh rate cannot be chosen in the game.
- Fullscreen resolution (`fullscreen_resolution`) and Window size (`resolution`) list the sizes the monitor reports
  (`MonitorModes`, Windows only) and the common 4:3, 5:4, 16:10, 16:9, 21:9 and 32:9 ones that fit the chosen monitor
  (`ScreenSizes`). The box beside each takes any other size from 800x600 to the monitor's own. Fullscreen resolution is a
  new key: `resolution` never had an effect in fullscreen, so old values there must not start to have one. A size kept from a larger monitor is made smaller
  in proportion.
- Aspect ratio (`aspect_ratio`, Automatic): 4:3, 5:4, 16:10, 16:9, 21:9 or 32:9, in a window as in fullscreen, whatever the
  resolution is. The picture is the largest one of that shape that fits the resolution or window size. Automatic takes the
  shape of that size. 21:9 and 32:9 also open the view as Full ultrawide view does.
- Picture shape (`picture_fit`): a picture that is not the shape of the screen, such as 1280 x 1024 on an ultrawide monitor, fills the
  screen or keeps its shape between black bars. The menus and the mouse follow the same scaling.
- Full ultrawide view (`ultrawide`, off): docs/HUD.md, "Widescreen layout".
- Keep these settings (GUI.Validate_VideoSettings): after Save changes the display mode, monitor, either size, the
  aspect ratio, the picture shape or the window position, "Do you want to keep these settings? Original settings will be reset in: 15" counts down; Yes keeps them, No or
  the end of the count saves and applies the old ones back. The `display-options` smoke checks this, the display modes, the typed sizes, and
  clicks and mouse movement on a stretched picture.

## Tests

- `popups-light`, `popups-light-bots` and `popups-light-use` smokes: the windows over the menus, also Customize bots and Bot
  profiles. `BotProfileLibraryTests` and `BotLibraryModelTests` check the code, the file and the rules. The `net-bots` smoke
  names a bot and finds the name on the second PC.
- `popups-light-presets` smoke, `SessionPresetTests`, `SessionPlanModelTests` and `HostPlaylistSessionTests`: Session presets, Keep
  my rules and the map playlist, with a session that plays on to the next map.

Unexpected returns to the main menu can be traced through `SVM_MAIN_MENU` (previous scene and calling method).
`SVM_SESSION_FAILURE` records the online session state and connection-close reason before disposal;
`SVM_HOST_FAILURE` records the full server exception, including for standalone Visit Map sessions.
These are log diagnostics, not player-chat messages.

- `tests/OpenScctGame.Logic.Tests/MenuCreateSessionTests.cs`, `MenuLobbyRoomTests.cs`: the page rules.
- `tests/OpenScct.Integration.Tests/LobbyOptionsTests.cs`, `LobbyVoiceTests.cs`: the options and voice through the
  session (SimLink).
- `net-lobby` smoke: two game processes over UDP on localhost, driven only through the menus and keys
  (`game/Scripts/Online/NetLobbySmoke.cs`; steps in its summary). With a window and `SVM_PLAY_SHOTS`, each player saves
  its window at every step. Checks the voice volume of a player against received audio volume, and verifies public
  admin announcements and private command replies in the shared match transcript across both revenge rounds.
- `menu-pilot-popup` smoke: mouse events operate root, scrolled and popup sliders. Popup clicks stay within their
  own viewport without scrolling the owning player row; checks 40% volume and drag release. Runs embedded popups
  headlessly and also native popups with `-Windowed` when the display server supports them.

```
pwsh tools/ci/godot-smoke.ps1 -Tests net-lobby -TimeoutSeconds 900
set SVM_AUDIO_MUTE=1 & set SVM_PLAY_SHOTS=C:\...\local\net-lobby\shots
tools\godot\4.7.2-stable\Godot_v4.7.2-stable_mono_win64_console.exe --path game -- --svm-smoke=net-lobby --svm-smoke-timeout=880
```

## Differences from the original

- Host options the original had that the rewrite does not show: Tutor Mode, Game Type (Free or Ranking) and Level
  Gap (Ubi.com features), Lock / Unlock (Ubi.com matches), Friends.
- The server browser has no mode legend: the original's LegendModeServer page (mode shapes) is never opened by any
  page, and the browser names each server's mode in words.
- The video options ask "keep these settings?" after a change of display mode, monitor or window size (the original
  asked after its resolution and quality rows); the other display rows apply without asking. Alternate Mode is on the LAN page in
  the original too, and the rewrite has it (above).
- The original's random map pool is the stock maps numbered 01 to 12 without 07; the rewrite draws from the installed
  maps that have the mode.
- Launch: the original waits (launching) when not everyone is ready; the rewrite says who is not ready. Reloaded lets a
  host start with an empty side, and so does the rewrite.
