using System;
using System.Linq;
using System.Windows.Forms;
using OpenScct.Launcher.Launch;

namespace OpenScct.Launcher.App;

internal sealed partial class MainForm
{
    private string? _deferredMap;
    private Form? _mapWaitingFor;

    internal void OpenMapRequest(string code)
    {
        if (!WebMapRequest.IsValidCode(code) || IsDisposed || Disposing) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => OpenMapRequest(code)); } catch (InvalidOperationException) { }
            return;
        }
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (OwnedForms.FirstOrDefault(f => f.Modal && f.Visible) is { } modal)
        {
            _deferredMap = code;
            if (_mapWaitingFor != modal)
            {
                _mapWaitingFor = modal;
                modal.FormClosed += (_, _) =>
                {
                    _mapWaitingFor = null;
                    if (_deferredMap is not { } pending || IsDisposed || Disposing) return;
                    _deferredMap = null;
                    BeginInvoke(() => OpenMapRequest(pending));
                };
            }
            return;
        }
        _page = LibraryPage.Maps;
        SelectProduct(_selected is Product.Unreal or Product.Editor ? _selected : Product.Game);
        Activate();
        _maps.ReviewMap(code);
    }

    private MapBrowser _maps = null!;
    private Panel _libraryPane = null!;

    private const string MapsBusyMessage = "Maps are downloading. Wait for them to finish, or stop them on the Mods page.";

    /// <summary>Shows the map browser in place of the edition's page, or hides it again.</summary>
    private void RefreshMapsPage()
    {
        bool show = _page == LibraryPage.Maps;
        _maps.Heading = "Maps  /  " + EditionName(_selected);
        if (_maps.Visible != show || _libraryPane.Visible == show)
        {
            _maps.Visible = show;
            _libraryPane.Visible = !show;
            if (show) _maps.Open();
        }
        if (!_maps.Busy) return;
        // Installing a map and starting, updating or removing the game would use the same files.
        foreach (Button button in new[] { _main, _playCurrent, _retailSecondary, _check, _sourcePick, _launcherButton, _settingsButton }) button.Enabled = false;
        _launchDetail.Text = MapsBusyMessage;
    }

    /// <summary>A program reads or writes the map files. Walks the process list, so not on the window's thread in a loop.</summary>
    private bool MapFilesInUse() => EditorUsesSharedContent() || _unreal.IsRunning || _games.Running().Count > 0;

    private void OnMapsBusyChanged()
    {
        if (IsDisposed || Disposing) return;
        if (!_maps.Busy && _closeAfterWork) { Close(); return; }
        _retailSecondary.Enabled = true;
        RefreshLocal();
        if (!_maps.Busy && _webJoinReady && _pendingWebJoin is not null) _ = TryWebJoinAsync();
    }
}
