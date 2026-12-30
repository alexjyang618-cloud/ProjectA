using System.Windows;
using Cue.Core;
using Cue.Core.Look;
using Cue.Core.Session;

namespace Cue.App.Ui;

/// <summary>
/// Cue asks something about a request that it misheard, and the owner wants to put the words right. The typing box then lies over the
/// question, which waits: nothing in the box answers it, and its Enter key is off. Unless the words are sent, it comes back.
/// </summary>
public sealed partial class Stage
{
    /// <summary>What the box starts with. The conductor's, or one of its own for the checks.</summary>
    internal RequestLines Lines { get; set; } = new(TimeProvider.System);

    private bool over;                      // the question is set aside for the box
    private string answered = "";           // what the owner had typed as its answer so far. It never gets among the requests

    /// <summary>The box over a question. Without words to put right there is no use for it: the question has a box itself, or buttons.</summary>
    private void OpenOver()
    {
        if (over) { if (typing is not null) { window.TakeFocus(out _); Focus(); } return; }
        if (!Lines.Any) return;
        // While its own box has the focus, the app below is known already.
        var app = typing is null ? 0 : before;
        answered = typing?.Box.Text ?? "";
        typing = null;
        keys?.Dispose();
        keys = null;
        over = true;
        TypeRequest();
        if (app != 0) (before, hadFocus) = (app, true);
    }

    /// <summary>The question again, as it was.</summary>
    /// <param name="focus">False: the owner has just clicked somewhere else, and keeps the focus there.</param>
    private void Again(Question q, bool focus)
    {
        over = false;
        if (q.Answer.IsCompleted) return;
        var view = window.View;
        var fresh = !view.Up;
        (left, total, early) = (0, 0, 0);
        kept = false;
        onText.Rest();
        shown = q.Show with { Heard = latest.Heard };
        if (q.Show.YesNo)
        {
            Unpoint();
            view.Enter(StageActs.For(shown, view, hands), OrbLook.Waiting);
            Ring();
            Reveal(fresh);
            keys?.Dispose();
            keys = new(yes => q.End(yes ? Yes : null), enter: !q.Show.Alone);
        }
        else
        {
            var app = before;
            StartTyping(text => AnswerBox(q, text), answered, focus);
            // Windows may not have handed the focus on yet, and the overlay must not give it back to itself.
            if (before == window.Handle) before = app;
        }
    }

    private static TypeAct AnswerBox(Question q, string text)
    {
        var act = new TypeAct(q.Show.Line, text, new([]), q.End, () => q.End(null));
        act.Box.TextChanged += (_, _) => q.Left = q.Limit;       // whoever is typing has time
        return act;
    }

    /// <summary>The conductor shows something while the question is set aside.</summary>
    private void TakeOver(Question q, Show show)
    {
        var voice = show.Mode is Mode.Listening;
        if (typing is not null)
        {
            if (!voice) return;
            CloseBox(true, "the talk key");
        }
        // The line was sent. Either it ends the request with its question, or it was nothing and the question is asked again.
        else if (voice || show.Mode is Mode.Asking) Again(q, true);
        else { Put(show); return; }
        if (!over && question == q) Hear(q, show);
    }
}
