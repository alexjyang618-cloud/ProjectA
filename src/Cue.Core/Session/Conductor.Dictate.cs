using System.Diagnostics;
using Cue.Core.Voice;

namespace Cue.Core.Session;

/// <summary>
/// The dictation key: a take like any other, but its words are written where the cursor is. No Claude (but for Conductor.Tidy.cs, when the
/// owner has switched that on), no screen read, no answer, nothing in the history, and no open microphone afterwards.
/// </summary>
/// <remarks>
/// Held, it ends when the key comes up. Tapped, it ends with silence or with the next press, and is written in both cases. Words that
/// were dictated are only thrown away by Esc (and the typing box): the talk key ends a dictation and lets it be written.
/// While a request runs, dictating is like typing: a request that has the PC stops, one that only thinks or waits goes on.
/// While Cue asks something, or has its typing box open, it does not dictate.
/// </remarks>
public sealed partial class Conductor
{
    /// <summary>The request before was told to stop. It gets this long to let go of the keyboard.</summary>
    private static readonly TimeSpan LettingGo = TimeSpan.FromSeconds(1.5);

    // Only touched from inside the mailbox.
    private CancellationTokenSource writing = new();
    private Task written = Task.CompletedTask;
    private int writes;
    /// <summary>The number of the newest request when something was dictated last, or -1: one was still at work.</summary>
    private int wroteAfter = -1;
    /// <summary>As long as "undo" means the text that a request has replaced (<see cref="OldText"/>).</summary>
    private static readonly TimeSpan JustDictated = TimeSpan.FromSeconds(60);

    private void OnDictateDown() => box.Post(() =>
    {
        // Hands-free: whether tapped or held, letting go ends it. When silence was faster, it goes on with a new one.
        if (listen is { Dictates: true, Finishing: false } l) { l.Again = l.NextDictates = true; return; }
        // The words from before are nearly there. Those of a dictation are waited for, however long it takes.
        if (listen is { Finishing: true, Next: false } last)
        {
            last.Next = last.NextDictates = true;
            if (!last.Dictates) last.Cap = time.CreateTimer(_ => box.Post(() => { if (listen == last && last.Next) StartDictating(); }), null, NearlyThere, Timeout.InfiniteTimeSpan);
            return;
        }
        StartDictating();
    });

    private void OnDictateUp() => box.Post(() =>
    {
        if (listen is { Finishing: true } over) { over.Next = over.NextDictates = false; return; }
        if (listen is { Dictates: true } l) FinishListening(l);
    });

    private void OnDictateTapped() => box.Post(() =>
    {
        if (listen is { Finishing: true } over) { over.Next = over.NextDictates = false; return; }
        if (listen is not { Dictates: true } l) return;
        if (l.HandsFree) { l.Next = l.NextDictates = false; FinishListening(l); }
        // It was meant to end the one before, which had just ended by itself.
        else if (l.Again) { DropListening(); Back(false); }
        else HandsFree(l);
    });

    private void OnDictateAborted() => box.Post(() =>
    {
        if (listen is { Finishing: true } over) { over.Next = over.NextDictates = false; return; }
        if (listen is not { Dictates: true } l) return;
        if (l.HandsFree) { l.Again = l.NextDictates = false; return; }
        // Alt and Win were part of a shortcut.
        DropListening();
        Back(touched: true);
    });

    /// <summary>The talk key during a dictation: that is written, and once its words are there, Cue listens for the request.</summary>
    /// <returns>False: no dictation is going on.</returns>
    private bool TalkEndsDictation()
    {
        if (listen is not { Dictates: true } l) return false;
        if (!l.Finishing) FinishListening(l);
        (l.Next, l.NextDictates) = (true, false);
        return true;
    }

    private void StartDictating()
    {
        if (closed) return;
        if (active?.Question is not null || typing) { stage.Toast("Cue", typing ? Dictation.BoxFirst : Dictation.AnswerFirst); return; }
        StartListening(Dictation.Hint, dictates: true);
        if (settings().DictateTidy) _ = Task.Run(() => brain.Warm(Tier.Quick));
    }

    /// <summary>The words of a dictation are there.</summary>
    private void WriteDown(Listen l, string words)
    {
        listen = null;
        l.Cap?.Dispose(); l.Glance.Dispose();
        if (closed) return;
        if (LastDictated.Asked(words) && (!LastDictated.Unsure(words) || writes > 0 || dictation.Last.Any))
        {
            Write(words, (asked, stop) => asked ? Task.FromResult<Dictated?>(new(false, Dictation.AnswerFirst) { Calm = true }) : dictation.TakeBackAsync(stop));
            return;
        }
        var text = DictatedText.From(words);
        if (text.Length == 0)
        {
            if (active is null && ears.Problem is { } why) Rest(new Show { Mode = Mode.Error, Line = why }); else Back(l.Touched);
            return;
        }
        if (active?.Question is null && Tidies(text))
        {
            // It begins at once, also while the dictation before this one is still being written.
            var tidy = TidyAsync(text, writing.Token);
            Write(words, async (asked, stop) =>
            {
                var tidied = await tidy.ConfigureAwait(false);
                if (stop.IsCancellationRequested) return null;
                Tidied(words, stop);
                return await dictation.WriteAsync(tidied, stop).ConfigureAwait(false);
            }, TidyLine);
            return;
        }
        Write(words, (asked, stop) => asked ? dictation.KeepAsync(text, Dictation.Asking, stop) : dictation.WriteAsync(text, stop));
    }

    /// <summary>"Undo that" with the talk key means the newest thing, and that is what was dictated a moment ago: no request came after it.</summary>
    private bool TakesBack(string words) => active is null && going is null && wroteAfter == count && LastDictated.Undone(words) && dictation.Last.Within(JustDictated);

    /// <summary>Does this at the cursor, after everything that was dictated before.</summary>
    /// <param name="act">Its first argument: Cue asks something, so the place belongs to the answer.</param>
    /// <param name="line">What the owner waits for, when it is more than the writing.</param>
    private void Write(string words, Func<bool, CancellationToken, Task<Dictated?>> act, string line = "")
    {
        parked = null;
        var asked = active?.Question is not null;
        // Two cannot write in one place. The owner's own words go first, as they do when the owner types.
        Task? stopped = null, pressed = null;
        if (!asked && active is { Run.Press: not null }) pressed = work;
        else if (!asked && active is { } a && a.Run.Acting) { stopped = work; Close(a, "the owner dictated something in between, so it stopped there"); }
        if (active is { } goesOn) Render(Current(goesOn));
        else Render(new Show { Mode = Mode.Thinking, Heard = words, Line = line });

        writes++;
        Keyboard(true);
        var (before, stop) = (written, writing.Token);
        written = Task.Run(async () =>
        {
            var from = Stopwatch.GetTimestamp();
            Dictated? end = null;
            try
            {
                // One after the other, in the order in which they were said.
                await before.ConfigureAwait(false);
                if ((stopped ?? pressed) is { IsCompleted: false } first) await Task.WhenAny(first, Task.Delay(LettingGo, time, stop)).ConfigureAwait(false);
                if (!stop.IsCancellationRequested) end = await act(asked, stop).ConfigureAwait(false);
            }
            catch (Exception e) { Log.Error("dictate", e); }
            Log.Info("dictate", $"{(end is null ? "called off" : end.Ok ? "written" : "not written")} in {Stopwatch.GetElapsedTime(from).TotalMilliseconds:0} ms");
            box.Post(() => Wrote(end, stopped is not null));
        });
        // A request that begins now waits for the writing, as it does for a request that is still letting go.
        work = Task.WhenAll(work, written);
    }

    private void Wrote(Dictated? end, bool stopped)
    {
        if (--writes == 0) Keyboard(false);
        wroteAfter = active is null && going is null ? count : -1;
        // Called off: whoever did that has cleared the stage.
        if (end is null || closed) return;
        if (active is { } a && listen is null)
        {
            Render(Current(a));
            if (!typing && writes == 0) a.Run.Gate.Resume();
        }
        // The stage belongs to somebody else.
        if (active is not null || listen is not null || typing) { if (!end.Ok) stage.Toast("Cue", $"{end.Line} {Words.Cut(end.Text, 300)}".TrimEnd()); return; }
        // The next dictation is still being written, and says so itself.
        if (end.Ok && writes > 0) return;
        if (end.Text.Length > 0) Rest(new Show { Mode = Mode.Answer, Line = end.Line, Card = end.Text });
        else Rest(new Show { Mode = end.Ok || end.Calm ? Mode.Answer : Mode.Error, Line = end.Ok && stopped ? end.Line + Dictation.AndStopped : end.Line });
    }

    /// <summary>Esc: also what is still being written stops.</summary>
    private void StopWriting()
    {
        if (writes == 0) return;
        _ = writing.CancelAsync();
        writing = new();
    }

    /// <summary>While Cue writes, Esc is for Cue and not for the app. A request that runs says so for itself.</summary>
    private void Keyboard(bool on) { lock (acting) if (active is null) keys.Acting = on; }
}
