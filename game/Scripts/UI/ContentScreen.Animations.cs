using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScct.Content;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

public partial class ContentScreen
{
    public const string AnimationSelectionFile = "user://animation-pack.txt";

    private static string AnimationLibrary => ProjectSettings.GlobalizePath("user://animation-packs");

    /// <summary>The folder of the pack in use, or empty for the stock animations.</summary>
    private static string SelectedAnimations => System.Environment.GetEnvironmentVariable("SVM_ANIMATION_PACK") ?? "";

    private static List<(string Name, string Folder)> InstalledAnimations()
    {
        var packs = new List<(string Name, string Folder)>();
        if (Directory.Exists(AnimationLibrary))
            foreach (string folder in Directory.EnumerateDirectories(AnimationLibrary).Where(p => !Path.GetFileName(p).StartsWith('.')).Order(StringComparer.Ordinal))
                try
                {
                    if (AnimationBundle.Load(folder) is { } bundle) packs.Add((bundle.Project.Name, folder));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException) { GD.PushWarning("Animation pack: " + ex.Message); }
        return packs;
    }

    /// <summary>Uses a pack for new sessions. Returns what to tell the player.</summary>
    private string SelectAnimations(string folder)
    {
        OnlineService service = OnlineService.Get(GetTree());
        if (service.Client is not null || service.Hosting is not null) return "Leave the current session before changing animation packs.";
        System.Environment.SetEnvironmentVariable("SVM_ANIMATION_PACK", folder.Length == 0 ? null : folder);
        service.Catalog.Maps.AnimationPackFolder = folder.Length == 0 ? null : folder;
        File.WriteAllText(ProjectSettings.GlobalizePath(AnimationSelectionFile), folder);
        return "Selected for new sessions.";
    }

    /// <param name="tell">What to tell the player while it runs or when it fails.</param>
    /// <param name="done">The installed pack's name.</param>
    private void ImportAnimations(Action<string> tell, Action<string> done)
    {
        var dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true, Filters = ["*.osanimpack;OpenSCCT Animation Pack"] };
        AddChild(dialog);
        string library = AnimationLibrary;
        dialog.FileSelected += async path =>
        {
            tell("Importing animation pack…");
            try { string installed = await Task.Run(() => AnimationPackStore.Install(path, library)); done(AnimationBundle.Load(installed)?.Project.Name ?? "animation pack"); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException) { tell(ex.Message); }
            dialog.QueueFree();
        };
        dialog.Canceled += () => dialog.QueueFree(); dialog.PopupCentered(new(800, 600));
    }
}
