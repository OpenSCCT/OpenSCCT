using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Godot;
using OpenScct.Bots;
using OpenScct.Maps;
using OpenScct.Server;
using OpenScctGame.Online;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

/// <summary>The General page's "Disk space": what maps and bot navigation take, and the buttons that clear them.</summary>
public partial class OptionsMenu
{
    private Label? _mapSize, _navSize, _ownMapSize, _totalSize;
    private Button? _clearMaps, _clearNav;
    private bool _storageBusy;

    private void StorageRows(GridContainer g)
    {
        Section(g, "Disk space", "What maps and bot navigation take on this PC. Clearing happens at once, not on Apply.");
        _totalSize = Info("All maps and bot navigation", "StorageTotal", "Downloaded maps, the maps made from your game and bot navigation together.");
        _ownMapSize = Info("Maps from your game", "StorageOwnMaps", "The maps the launcher made from your Chaos Theory install. The game needs these, so they cannot be cleared here.");
        (_clearMaps, _mapSize) = Clear("Downloaded maps", "ClearMaps", "Removes every map you downloaded. Maps from your game and maps you added by hand stay. You can download them again.", ConfirmClearMaps);
        (_clearNav, _navSize) = Clear("Bot navigation", "ClearBotNav", "Removes the bots' route files. They are made or downloaded again when needed, so the next start with bots on each map takes longer.", ConfirmClearNav);
        if (Overlay) _clearMaps.TooltipText = "Leave the match or lobby to clear downloaded maps.";
        _mapSize.VisibilityChanged += () =>
        {
            if (_mapSize is { } shown && IsInstanceValid(shown) && shown.IsVisibleInTree() && !_storageBusy) MeasureStorage();
        };
        EnableStorage();

        Label Info(string label, string name, string help)
        {
            var size = new Label { Name = name, Text = "Checking", TooltipText = help, MouseFilter = MouseFilterEnum.Pass };
            g.AddChild(new Label { Text = label });
            g.AddChild(size);
            g.AddChild(new Control());
            return size;
        }

        (Button, Label) Clear(string label, string name, string help, Action pressed)
        {
            Button button = UiStyle.MenuButton("Clear", pressed, name);
            button.TooltipText = help;
            var size = new Label { Name = name + "Size", Text = "Checking" };
            g.AddChild(new Label { Text = label });
            g.AddChild(button);
            g.AddChild(size);
            return (button, size);
        }
    }

    private void ConfirmClearMaps() => Confirm("Clear downloaded maps", $"Delete the maps you downloaded ({_mapSize!.Text}) from this PC? You can download them again.",
        () => ClearStorage(() =>
        {
            (int removed, int inUse) = ContentPacks.ClearMaps();
            return $"Removed {removed} downloaded {(removed == 1 ? "map" : "maps")}." + (inUse > 0 ? $" {inUse} could not be removed because they are in use." : "");
        }), "Clear");

    private void ConfirmClearNav() => Confirm("Clear bot navigation", $"Delete the bots' route files ({_navSize!.Text}) from this PC? The next start with bots on each map takes longer.",
        () => ClearStorage(() =>
        {
            int inUse = BotNavStorage.Clear(AiNavCache.DefaultDirectory(), ContentPaths.PacksFolder);
            return "Bot navigation is cleared." + (inUse > 0 ? $" {inUse} files stayed because they are in use." : "");
        }), "Clear");

    private async void ClearStorage(Func<string> clear)
    {
        if (_storageBusy) return;
        _storageBusy = true;
        EnableStorage();
        _note!.Text = "Clearing.";
        string told = await Task.Run(() =>
        {
            try { return clear(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return "Could not clear: " + e.Message; }
        });
        if (!IsInstanceValid(this)) return;
        _note.Text = told;
        MeasureStorage();
    }

    private async void MeasureStorage()
    {
        _storageBusy = true;
        EnableStorage();
        // Thousands of files: counted off the main thread.
        (long maps, long own, long nav) = await Task.Run(() =>
        {
            try { return (ContentPacks.MapBytes(), ContentStore.FolderBytes(ContentPaths.SvMap), BotNavStorage.Bytes(AiNavCache.DefaultDirectory(), ContentPaths.PacksFolder)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (-1L, -1L, -1L); }
        });
        if (!IsInstanceValid(this)) return;
        _storageBusy = false;
        _mapSize!.Text = SizeText(maps);
        _ownMapSize!.Text = SizeText(own);
        _navSize!.Text = SizeText(nav);
        _totalSize!.Text = SizeText(maps < 0 ? -1 : maps + own + nav);
        _clearMaps!.SetMeta("empty", maps <= 0);
        _clearNav!.SetMeta("empty", nav <= 0);
        EnableStorage();
    }

    private void EnableStorage()
    {
        _clearMaps!.Disabled = Overlay || _storageBusy || _clearMaps.GetMeta("empty", true).AsBool();
        _clearNav!.Disabled = _storageBusy || _clearNav.GetMeta("empty", true).AsBool();
    }

    /// <summary>"2.3 GB", "7.7 MB"; "Unknown" when it could not be read.</summary>
    private static string SizeText(long bytes) => bytes < 0 ? "Unknown"
        : bytes >= 1L << 30 ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 30):0.0} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 20):0.0} MB");
}
