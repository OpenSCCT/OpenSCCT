using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace OpenScct.Launcher.Shell;

/// <summary>Results and problems for the line above the footer. The newest is shown, and dismissing it shows the one before.</summary>
internal sealed class Notices(Action changed)
{
    private sealed record Entry(string Key, UiMessage Message);

    private readonly List<Entry> _entries = [];

    public UiMessage? Current => _entries.Count == 0 ? null : _entries[^1].Message;

    /// <param name="key">A later notice with the same key takes its place.</param>
    public void Show(Severity severity, string text, UiAction? action = null, string? key = null, Action? dismissed = null)
    {
        key ??= "result";
        _entries.RemoveAll(e => e.Key == key || e.Message.Severity == Severity.Info && e.Key == "result");
        UiAction? own = action is null ? null : action with { Run = () => { Clear(key); action.Run(); } };
        _entries.Add(new Entry(key, new UiMessage(severity, text, own, new UiAction("Dismiss", () => { Clear(key); dismissed?.Invoke(); }, Icon: ActionIcon.Cancel))));
        changed();
    }

    /// <summary>Puts other words into a notice that is there, and leaves a newer one in front of it.</summary>
    public void Reword(string key, string text)
    {
        int at = _entries.FindIndex(e => e.Key == key);
        if (at < 0 || _entries[at].Message.Text == text) return;
        _entries[at] = _entries[at] with { Message = _entries[at].Message with { Text = text } };
        changed();
    }

    public void Clear(string key = "result")
    {
        if (_entries.RemoveAll(e => e.Key == key) > 0) changed();
    }

    public bool Has(string key) => _entries.Any(e => e.Key == key);
}

internal sealed record Answer(string Text, ActionStyle Style = ActionStyle.Plain);

/// <param name="Index">The place of the chosen answer.</param>
/// <param name="Option">The check box.</param>
internal readonly record struct Chosen(int Index, bool Option);

/// <summary>Questions, one at a time. The next one comes when the first is answered.</summary>
internal sealed class Questions(Action changed)
{
    private sealed class Asked(string title, string text, IReadOnlyList<Answer> answers, string? option, string? about, bool on)
    {
        public string Title { get; } = title;
        public string Text { get; } = text;
        public IReadOnlyList<Answer> Answers { get; } = answers;
        public string? Option { get; } = option;
        public string? About { get; } = about;
        public bool On { get; set; } = on;
        public TaskCompletionSource<Chosen> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly List<Asked> _asked = [];

    public bool Open => _asked.Count > 0;

    public QuestionState? Current
    {
        get
        {
            if (_asked.Count == 0) return null;
            Asked now = _asked[0];
            ToggleRow? option = now.Option is null ? null : new ToggleRow(now.Option, now.About, now.On, on => { now.On = on; changed(); });
            return new QuestionState(now.Title, now.Text, now.Answers.Select((a, i) => new UiAction(a.Text, () => Choose(now, i), Style: a.Style)).ToList(), option);
        }
    }

    /// <param name="answers">The last one is the safe one.</param>
    public Task<Chosen> AskAsync(string title, string text, IReadOnlyList<Answer> answers, string? option = null, string? about = null, bool on = false)
    {
        var asked = new Asked(title, text, answers, option, about, on);
        _asked.Add(asked);
        changed();
        return asked.Result.Task;
    }

    /// <summary>A yes or no question whose yes changes something.</summary>
    public async Task<bool> ConfirmAsync(string title, string text, string yes, ActionStyle style = ActionStyle.Danger) =>
        (await AskAsync(title, text, [new Answer(yes, style), new Answer(Wording.Cancel)])).Index == 0;

    private void Choose(Asked asked, int index)
    {
        if (!_asked.Remove(asked)) return;
        changed();
        asked.Result.SetResult(new Chosen(index, asked.On));
    }
}
