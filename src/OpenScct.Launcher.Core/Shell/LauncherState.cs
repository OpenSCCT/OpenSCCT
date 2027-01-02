using System;
using System.Collections.Generic;

namespace OpenScct.Launcher.Shell;

public enum LauncherPage { Play, Maps, News, Settings }

public enum LauncherProduct { Game, Editor, Unreal, RetailPc, Ps2 }

public enum ActionIcon { None, Open, Play, Cancel, Link }

public enum ActionStyle { Plain, Primary, Danger }

public enum Severity { Info, Warning, Error }

/// <summary>One thing the player can click. The label and the click come from the same decision, so they cannot disagree.</summary>
public sealed record UiAction(string Text, Action Run, string? Detail = null, ActionIcon Icon = ActionIcon.None,
    ActionStyle Style = ActionStyle.Plain, bool Enabled = true);

/// <summary>Running work. <paramref name="Fraction"/> is null while its size is unknown, and starts again at each phase.</summary>
/// <param name="Cancel">Null when the work cannot be stopped now.</param>
/// <param name="Stopping">The player pressed Cancel and the work is winding down.</param>
public sealed record WorkState(string Title, string Detail, double? Fraction, UiAction? Cancel, bool Stopping = false);

/// <summary>One blade of the Play page.</summary>
/// <param name="ShortStatus">The line on the closed blade.</param>
/// <param name="Main">The yellow button. Replaced by the progress while <paramref name="Work"/> is set.</param>
/// <param name="Links">The buttons beside it, the larger ones first.</param>
/// <param name="Running">The game runs: the video stands still.</param>
public sealed record BladeState(LauncherProduct Product, string Name, string ShortStatus, string Heading, string Detail,
    Severity Severity, UiAction Main, IReadOnlyList<UiAction> Links, WorkState? Work = null, bool Running = false);

public enum MapFilter { All, Installed, Updates }

public enum MapCardState { Available, Installed, UpdateAvailable, Waiting, Working, Failed }

/// <param name="Code">The map code, which also names its picture.</param>
/// <param name="Progress">0 to 1 while <paramref name="State"/> is Working.</param>
/// <param name="More">Further actions for the context menu.</param>
public sealed record MapCard(string Code, string Title, string Status, MapCardState State, double Progress, UiAction Main, IReadOnlyList<UiAction> More)
{
    /// <summary>Everything else about the map, in lines: for a tooltip and a screen reader.</summary>
    public string? Detail { get; init; }
}

/// <summary>A list the player picks one entry from.</summary>
public sealed record UiChoice(string Name, IReadOnlyList<string> Options, int Selected, Action<int> Select);

/// <param name="Cards">The maps that pass the filter and the search.</param>
/// <param name="Choices">Collection, mode and order.</param>
/// <param name="Actions">Actions on the whole list, such as Update all.</param>
/// <param name="Message">Why the list is empty, old or locked, or null.</param>
public sealed record MapsState(MapFilter Filter, string Search, int Total, int Installed, int Updates, IReadOnlyList<MapCard> Cards,
    IReadOnlyList<UiChoice> Choices, IReadOnlyList<UiAction> Actions, WorkState? Work = null, UiMessage? Message = null, bool Loading = false)
{
    /// <summary>The code of the map a link asked for. The window scrolls to it and marks it.</summary>
    public string? Highlight { get; init; }
}

public sealed record UiMessage(Severity Severity, string Text, UiAction? Action = null, UiAction? Dismiss = null);

public sealed record NewsTab(LauncherProduct Product, string Name, bool Selected, Action Select);

public sealed record NewsEntry(string Version, string? Date, bool Installed, IReadOnlyList<NewsItem> Items);

/// <param name="Text">Plain text. An item is a paragraph unless it is a heading or a bullet.</param>
/// <param name="Marked">The text with ** around its bold words, or null when it has none.</param>
public sealed record NewsItem(string Text, bool Heading = false, bool Bullet = false, string? Marked = null);

public sealed record NewsState(IReadOnlyList<NewsTab> Tabs, IReadOnlyList<NewsEntry> Entries, UiAction? AllReleases, UiMessage? Message = null, bool Loading = false);

public abstract record SettingRow(string Name, string? About);

public sealed record ToggleRow(string Name, string? About, bool On, Action<bool> Set, bool Enabled = true) : SettingRow(Name, About);

public sealed record ChoiceRow(string Name, string? About, UiChoice Choice) : SettingRow(Name, About);

public sealed record ActionRow(string Name, string? About, UiAction Action) : SettingRow(Name, About);

/// <param name="Column">0 left, 1 right. A narrow window shows one column, left first.</param>
public sealed record SettingsSection(string Title, int Column, IReadOnlyList<SettingRow> Rows, string? Note = null);

/// <summary>A question that waits for an answer. The last action is the safe one, and Escape chooses it.</summary>
/// <param name="Option">A check box, such as keeping the map packs.</param>
public sealed record QuestionState(string Title, string Text, IReadOnlyList<UiAction> Answers, ToggleRow? Option = null);

/// <summary>The launcher's own update, apart from every product.</summary>
public sealed record LauncherOwnState(string Version, string? Text = null, UiAction? Action = null);

/// <summary>Everything the window shows. A new value replaces the old one at each change.</summary>
/// <param name="Notice">A result or problem, visible on every page.</param>
public sealed record LauncherState(LauncherPage Page, LauncherProduct Selected, IReadOnlyList<BladeState> Blades, MapsState Maps, NewsState News,
    IReadOnlyList<SettingsSection> Settings, LauncherOwnState Launcher, bool FilmPlaying, UiMessage? Notice = null, QuestionState? Question = null);
