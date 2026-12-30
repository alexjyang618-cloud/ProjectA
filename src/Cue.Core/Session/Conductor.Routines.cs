using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// Runs a routine: its steps are requests, begun one after another as if the owner had said each of them. So plain commands, Claude and
/// Safety see nothing new, a yes counts for the one step it was given in, and Esc, "stop" and the owner's hands end what they always end.
/// </summary>
/// <remarks>
/// Between two steps there is no request, only <see cref="going"/>. The next one waits while the owner talks or types and until an
/// answer was said to its end. Whatever ends a step before it is done ends the routine: see <see cref="Close"/>.
/// </remarks>
public sealed partial class Conductor
{
    private readonly Router router;
    /// <summary>The owner was talking, dictating or typing when the next step was due. Whatever ended that, it is tried again.</summary>
    private static readonly TimeSpan AskAgain = TimeSpan.FromSeconds(2);
    /// <summary>The routine that runs. Written only inside the mailbox.</summary>
    private Going? going;

    private sealed class Going(Routine routine, bool handsFree, bool spoken)
    {
        public Routine Routine { get; } = routine;
        public bool HandsFree { get; } = handsFree;
        public bool Spoken { get; } = spoken;
        /// <summary>How many steps have begun.</summary>
        public int Begun;
        /// <summary>The owner has said yes to the whole routine, where they want to be asked before anything is done.</summary>
        public bool GoAhead;
        /// <summary>It began by itself, at a set time.</summary>
        public bool Scheduled { get; init; }
        /// <summary>The step that runs, or null between two.</summary>
        public Active? Now;
        /// <summary>The first one, which a typing box may wait for.</summary>
        public Active? First;
        /// <summary>What the steps answered, for the end: the next step takes each of them off the stage.</summary>
        public readonly List<(string Step, string Line, string Card)> Answers = [];
        /// <summary>No later than this the next step begins, also when the voice never says that it is done.</summary>
        public ITimer? Patience;
        public string At => $"{Routine.Name}, {Begun} of {Routine.Steps.Count}";
    }

    /// <summary>The routine that these words are the name of.</summary>
    private Routine? Named(string words) => RoutineWords.Find(words, Routines, w => router.Match(w, null) is not null);

    private Active StartRoutine(Routine routine, string words, bool handsFree, Glance? glance, bool spoken)
    {
        EndRoutine();
        Log.Info("routine", $"begins, {routine.Steps.Count} steps");
        var g = going = new Going(routine, handsFree, spoken);
        return g.First = Step(g, glance);
    }

    private Active Step(Going g, Glance? glance)
    {
        g.Patience?.Dispose();
        g.Patience = null;
        var step = g.Routine.Steps[g.Begun++];
        var a = Begin(step, g.HandsFree, glance, routine: g.At, goAhead: g.GoAhead, scheduled: g.Scheduled);
        a.Spoken = g.Spoken;
        return g.Now = a;
    }

    /// <summary>A step has ended by itself. Its history is written already.</summary>
    private void StepOver(Going g, Active a, RunEnd end)
    {
        g.Now = null;
        g.GoAhead |= a.Run.GoAhead;
        if (Trouble(a.Run, end) is { } trouble) { Halt(g, a, end, trouble); return; }
        if (a.Run.Said.Length > 0 || a.Run.Card.Length > 0 || end.Line.Contains(", but ", StringComparison.Ordinal)) g.Answers.Add((g.Routine.Steps[g.Begun - 1], end.Line, a.Run.Card));
        if (g.Begun >= g.Routine.Steps.Count) { Finish(g, a, end); return; }
        if (NextStep()) return;
        // An answer is being said. It stays on the stage meanwhile, and without a time of its own.
        if (listen is null) Render(a.Run.Show() with { Mode = Mode.Answer, Line = end.Line, More = true });
        g.Patience = time.CreateTimer(_ => box.Post(() => { if (going == g && g.Now is null) { saying = false; NextStep(); } }), null, TimeSpan.FromSeconds(4) + TimeSpan.FromMilliseconds(90 * a.Run.Said.Length), AskAgain);
    }

    /// <summary>Begins the next step when nothing is in its way. True: the routine has begun one, so the stage is taken.</summary>
    private bool NextStep()
    {
        if (closed || going is not { Now: null } g || active is not null || listen is not null || typing || saying && voice is ISpeaks) return false;
        var step = g.Routine.Steps[g.Begun];
        // The file can be edited by hand, and a routine with that name can have come later.
        if (RoutineRules.Starts(step, Routines))
        {
            g.Begun++;
            EndRoutine();
            Rest(new Show { Mode = Mode.Error, Heard = g.Routine.Name, Line = $"{g.Routine.Name} stopped at step {g.Begun}, “{Words.Cut(step, 60)}”: a routine cannot start or change a routine." });
            return true;
        }
        Step(g, null);
        return true;
    }

    /// <summary>Why the next step must not begin, or null when this one went well.</summary>
    private static string? Trouble(Run run, RunEnd end) => end.Kind switch
    {
        EndKind.Failed or EndKind.Paused => end.Line,
        EndKind.Declined => "you said no.",
        EndKind.Stopped => "it was stopped.",
        EndKind.Quiet => null,
        // "Photoshop is not installed. Shall I open Paint?" The next step would wipe the question, and take away what an answer is about.
        _ when run.Said.TrimEnd().EndsWith('?') => end.Line,
        _ when CouldNot().IsMatch(run.Said) => end.Line,
        // "I heard ..., but found nothing to do."
        _ when run is { Said.Length: 0, Card.Length: 0, Trail.Count: 0 } => "I found nothing to do.",
        _ => null,
    };

    private void Halt(Going g, Active a, RunEnd end, string trouble)
    {
        EndRoutine();
        var asks = end.Kind == EndKind.Done && a.Run.Said.TrimEnd().EndsWith('?');
        var line = $"{g.Routine.Name} stopped at step {g.Begun}, “{Words.Cut(g.Routine.Steps[g.Begun - 1], 60)}”: {trouble}";
        var last = a.Run.Show() with { Mode = end.Kind == EndKind.Failed ? Mode.Error : Mode.Answer, Heard = g.Routine.Name, Line = line };
        if (listen is not null) { parked = last; return; }
        // What Claude said was heard already.
        if (end.Kind is EndKind.Failed or EndKind.Paused) Speak(a.Run, line);
        newest = last;
        reply = asks && a.Run is { HandsFree: true, Aloud: true };
        Rest(last, answer: true, waits: end.Kind == EndKind.Paused);
    }

    private void Finish(Going g, Active a, RunEnd end)
    {
        EndRoutine();
        var last = a.Run.Show() with { Mode = Mode.Answer, Heard = g.Routine.Name, Line = $"{g.Routine.Name} is done.", Card = "" };
        if (g.Answers is [var only]) last = last with { Line = only.Line, Card = only.Card };
        else if (g.Answers.Count > 1) last = last with { Card = string.Join("\n\n", g.Answers.Select(x => $"**{Spoken.Upper(x.Step)}**\n{string.Join("\n\n", new[] { x.Line, x.Card }.Where(t => t.Length > 0))}")) };
        if (listen is not null) { parked = last; return; }
        newest = last;
        Rest(last, answer: g.Answers.Count > 0);
        if (MayFollow(a, end)) { follow = last; if (!saying) OpenSoon(ChimeIsOver); }
    }

    /// <summary>Forgets the routine that runs, if one does. The step that runs is not touched.</summary>
    private Going? EndRoutine()
    {
        if (going is not { } g) return null;
        going = null;
        g.Patience?.Dispose();
        g.First?.Finished.TrySetResult();
        Log.Info("routine", $"over after step {g.Begun} of {g.Routine.Steps.Count}");
        return g;
    }

    /// <summary>
    /// Words about routines while a request runs. A name is not joined with that request, because Claude does not know what it means, and
    /// starting it at once would throw the work away. True: that was all.
    /// </summary>
    /// <param name="open">No question of Cue's waits for just these words.</param>
    private bool MeansRoutine(Active a, string words, bool open)
    {
        if (going is { } g && RoutineWords.Stops(words, g.Routine))
        {
            Close(a, "the owner stopped it");
            parked = new Show { Mode = Mode.Answer, Heard = g.Routine.Name, Line = "Stopped.", Trail = a.Run.Trail };
            return true;
        }
        if (!open || Router.Replaces(words) || a.Run.Settled && going is null || a.Guide is { Over: false }) return false;
        if (Named(words) is null && RoutineWords.Read(words, Routines) is null && router.Match(words, null, ahead: true)?.Act != InstantAct.Schedule) return false;
        stage.Toast("Cue", "I am still busy with something. Say that again when it is done.");
        return true;
    }

    /// <summary>The owner said something in the moment between two steps. True: that was all, and the routine goes on or is over.</summary>
    private bool BetweenSteps(string words)
    {
        if (going is not { } g) return false;
        if (Router.IsStop(words, busy: true) || RoutineWords.Stops(words, g.Routine))
        {
            EndRoutine();
            // One of its steps may have begun to read something aloud.
            if (Router.IsStop(words)) EndReading();
            Hush();
            Rest(new Show { Mode = Mode.Answer, Heard = g.Routine.Name, Line = "Stopped." });
            return true;
        }
        if (Router.IsNod(words) || FollowUp.GoOn(words)) { Back(false); return true; }
        if (!Router.Replaces(words) && runner.Beside(words) is { } beside) { Back(false); _ = Task.Run(() => BesideAsync(beside)); return true; }
        // Something new. The rest would run into it, so it is left, and the owner is told.
        EndRoutine();
        LeftOff(g);
        return false;
    }

    private void LeftOff(Going g) => stage.Toast(g.Routine.Name, $"It stopped at step {g.Begun} of {g.Routine.Steps.Count}, because you said something new.");

    /// <summary>An answer that only says that the step was not possible.</summary>
    [GeneratedRegex(@"^(?:sorry, )?i (?:can(?:not|['’]t)|could(?:n['’]t| not)|(?:didn['’]t|did not) find|(?:am|was) (?:not able|unable)|wasn['’]t able)\b(?! (?:find|see) any\b| any\b)|\b(?:is not|isn['’]t|are not|aren['’]t) (?:installed|on this pc)\b|^there(?: is|['’]s) no (?:app|scene|button|file|window|page|tab|field)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CouldNot();
}
