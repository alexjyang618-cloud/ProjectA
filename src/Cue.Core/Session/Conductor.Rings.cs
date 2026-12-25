namespace Cue.Core.Session;

/// <summary>
/// What rings goes on until somebody answers it: with "stop", "okay" or "thanks", with Esc, or with a click. A locked screen and sleep
/// are no answer, because then nobody is there. See <see cref="Rings"/> for how often it sounds.
/// </summary>
public sealed partial class Conductor
{
    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(2);
    private volatile bool inCall;
    /// <summary>What is being said about something that rang. Two at the same moment are said in one go: a new line interrupts the old one.</summary>
    private string ringLine = "";

    /// <summary>The owner is in a call, so nothing rings aloud. May take a moment; called on a worker thread.</summary>
    public Func<bool>? InCall { get; set; }

    private bool Calling()
    {
        if (InCall is not { } ask) return false;
        // A sound device that does not answer must not hold a timer up. Then it is as it was the last time.
        try { var calling = Task.Run(ask); if (calling.Wait(CallLimit)) inCall = calling.Result; return inCall; }
        catch (AggregateException e) { Log.Error("call", e.InnerException ?? e); return false; }
    }

    private void OnRang(TimerItem item, bool late)
    {
        var calling = Calling();
        box.Post(() =>
        {
            if (closed) return;
            var rung = Timers.Rings.Add(item, late);
            if (stage is not IRingStage) stage.Toast(Timers.Desk.Card([rung], loud: true)!.Title, Timers.Desk.Card([rung], loud: true)!.Text);
            reply = false; follow = null;
            if (listen is { } talking) talking.Rang = true;
            if (listen is { Open: true, Voiced: false } l) Shut(l);
            if (calling || listen is not null) return;
            (stage as IRingStage)?.Chime();
            if (settings().Speak != "never") SayRing(Timers.Desk.Aloud(rung));
        });
    }

    private void SayRing(string line)
    {
        ringLine = saying && ringLine.Length > 0 ? $"{ringLine.TrimEnd('.')}. {line}" : line;
        var text = ringLine;
        reading?.Hold(); heard = false; saying = true;
        Later();
        mouth.Run(() => voice.Say(text));
    }

    private void OnRings() => box.Post(() => { if (!closed && stage is IRingStage ring) ring.Ringing(Timers.Desk.Card(Timers.Rings.Up, Timers.Rings.Loud)); });

    private void OnChime()
    {
        var calling = Calling();
        box.Post(() =>
        {
            if (closed || !Timers.Rings.Loud) return;
            // Never into the owner's words, nor into Cue's own. A call can take an hour: there the next time is soon enough.
            if (calling) return;
            if (listen is not null || saying && heard) { Timers.Rings.Again(); return; }
            (stage as IRingStage)?.Chime();
        });
    }

    /// <summary>
    /// Esc is pressed in every app all day. While it rings, that is an answer. Once it only stands there it goes too, but whoever pressed
    /// Esc for something else can still ask what they missed.
    /// </summary>
    private void OnRingEscape() => box.Post(() => EndRings(Timers.Rings.Up, Timers.Rings.Loud));

    /// <summary>The buttons on the stage. From any thread.</summary>
    /// <param name="snooze">Ring again in a few minutes. Otherwise it is over.</param>
    public void AnswerRing(bool snooze) => box.Post(() =>
    {
        if (closed || Timers.Rings.Up.Count == 0) return;
        if (snooze) { Hush(); Timers.Desk.Snooze(new("", "", false), null); }
        else EndRings(Timers.Rings.Up);
    });

    private void EndRings(IReadOnlyList<Rung> which, bool heard = true)
    {
        if (which.Count == 0) return;
        if (saying && ringLine.Length > 0) Hush();
        ringLine = "";
        Timers.Rings.End(which, heard);
    }

    /// <summary>The words are an answer to what rings, and to nothing else.</summary>
    private bool ToRing(string words)
    {
        var rings = Timers.Rings;
        if (rings.Up is not { Count: > 0 } up || TimerWords.ToRing(words) is not { } said) return false;
        // Long silent, it only stands there. "Stop" and "thanks" still take it away, and mean what they always mean as well. "Turn it off" and
        // "later" are about whatever was talked of since.
        if (!rings.Loud && said.Pick is null && active?.Question is null && !Recent.JustAsked)
        {
            if (Router.IsStop(words) || Router.IsNod(words)) { EndRings(up); return false; }
            var ago = clock.UtcNow - up.Max(r => r.Utc);
            if (active is not null || Recent.All.Any(e => clock.Now - e.At < ago)) return false;
        }
        // "Okay" to a question that waits, when the timer fell silent long ago, is for the question. While it rings it is for the timer:
        // a yes to something risky must never be a mistake.
        if (!rings.Loud && said.Pick is null && (active?.Question is not null || Recent.JustAsked)) return false;
        var mine = said.Pick is { } pick ? TimerDesk.Ringing(pick, up) : up;
        // "Turn off the alarm" is said to a timer too, unless there is an alarm.
        if (mine.Count == 0 && said.Pick is { Label.Length: 0, Length: null, All: false } loose && rings.Loud && Timers.Desk.Find(loose).Count == 0) mine = up;
        if (mine.Count == 0) return false;
        if (said.Say == TimerWords.Reply.Snooze)
        {
            Hush();
            var line = Timers.Desk.Snooze(said.Pick is null ? new("", "", false) : said.Pick, said.By);
            if (active is not null) { Back(false); stage.Toast("Cue", line); return true; }
            parked = null;
            Rest(new Show { Mode = Mode.Answer, Heard = words, Line = line }, answer: true);
            if (settings().Speak == "always") { heard = false; saying = true; mouth.Run(() => voice.Say(line)); }
            return true;
        }
        EndRings(mine);
        // "Cancel all timers" means those that still run as well, and "stop" always stops what Cue is doing.
        if (said.Pick is { All: true } all && Timers.Desk.Find(all).Count > 0) return false;
        if ((active is not null || going is not null) && Router.IsStop(words)) return false;
        // After "stop" an old answer does not come back.
        if (Router.IsStop(words)) parked = null;
        Back(false);
        return true;
    }
}
