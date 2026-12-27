using System;
using Godot;
using OpenScct.Server.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>Save as profile: asks for the profile's name and keeps the bot in the library at once.</summary>
public partial class BotProfileNameDialog : BotDialog
{
    private readonly BotProfile _bot;
    private readonly Action _saved;
    private LineEdit? _name;
    private Label? _status;

    public BotProfileNameDialog(BotProfile bot, Action saved)
        : base("SaveProfile", "Save as profile", new Vector2(600, 280))
    {
        _bot = bot;
        _saved = saved;
    }

    private void Save()
    {
        if (Covered) return;
        var profile = new SavedBotProfile(_name!.Text, _bot);
        BotProfileLibrary library = BotProfileStore.Reload();
        if (library.Find(profile.Title) is { } taken)
            ConfirmBox.Open(this, new ConfirmBox
            {
                Question = $"Replace your profile \"{taken.Title}\"?", YesCaption = "Replace", NoCaption = "Change the name",
                Yes = () => Keep(library.Replace(taken.Title, profile)), No = () => _name.GrabFocus(),
            });
        else if (library.IsFull) Tell(_status, $"You have {BotProfileLibrary.MaxProfiles} profiles, which is the most. Delete one first.");
        else Keep(library.Add(profile, out _));
    }

    private void Keep(BotProfileLibrary library)
    {
        if (!BotProfileStore.Save(library))
        {
            Tell(_status, BotProfileStore.Problem);
            return;
        }

        Close();
        _saved();
    }
}
