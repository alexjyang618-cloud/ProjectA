namespace Cue.Core.Session;

/// <summary>What was heard wrong is put right in the typing box: the corrected words take the place of the misheard ones.</summary>
public sealed partial class Conductor
{
    /// <summary>What the typing box starts with, and the requests behind its up arrow.</summary>
    public RequestLines Lines { get; }

    /// <summary>A line from the typing box. The new request, when it starts one.</summary>
    private Active? Submitted(string words, Glance? glance)
    {
        var line = Lines.Sent(words);
        // After the request has begun: that must not wait for it.
        if (line is { Fixes: true, Offered: { } heard }) box.Post(() => Learn(heard.Words, words));
        if (closed || line.Offered is not { } was || active is not { } a || !words.Any(char.IsLetterOrDigit)) return Heard(words, handsFree: false, glance, touched: false);
        // The box lay over the question. A yes is only one to what can be seen, so the question comes back.
        if (a.Question is { YesNo: true } q && AnswerTo(q, words) == "yes") { glance?.Dispose(); Back(false); return null; }
        // What runs now is something else, or the owner typed something else, or "stop".
        if (!line.Fixes || a.Run.Id != was.Run || Router.IsStop(words, busy: true)) return Heard(words, handsFree: false, glance, touched: false);
        // Nothing was wrong after all. To begin anew could do things twice.
        if (words == was.Words) { glance?.Dispose(); Back(false); return null; }
        if (was.Before.Length == 0)
        {
            Close(a, "Cue had misheard this, so it stopped there; the owner's next request is what they really said", taken: true);
            return Heard(words, handsFree: false, glance, touched: false);
        }
        // Only what was added was misheard. The request before it goes on.
        Close(a, null);
        a.Run.Hint($"Cue had misheard the owner's last words as \"{Words.Cut(was.Words, 200)}\". They never said that; the request now has the right words");
        Lines.Began(words, spoken: false, count + 1);
        var both = Begin(Run.Joined(was.Before, words), handsFree: false, glance, a.Run, words, routine: a.Run.Routine);
        // Still the same step of a routine: the next one waits for it.
        if (going is { } g && g.Now == a) g.Now = both;
        return both;
    }
}
