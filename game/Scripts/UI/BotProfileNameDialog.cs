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

    protected override void Build(VBoxContainer column)
    {
        column.AddChild(LobbyPanels.Text("Keeps this bot in your profiles. You can use it for any bot of its side."));
        _name = new LineEdit
        {
            Name = "ProfileName", MaxLength = SavedBotProfile.MaxTitleLength, CustomMinimumSize = new Vector2(0, 38),
            Text = _bot.Name, PlaceholderText = SavedBotProfile.DefaultTitle(_bot.Team),
        };
        _name.TextSubmitted += _ => Save();
        BotEditorView.Row(column, "Profile", _name);
        _status = StatusLine(column);
        HFlowContainer buttons = Buttons(column);
        Action(buttons, "Cancel", RequestClose, "SaveProfileCancel");
        Action(buttons, "Save profile", Save, "SaveProfileOk", primary: true);
        _name.GrabFocus();
        _name.SelectAll();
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
