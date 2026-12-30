using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>
/// A head start (<see cref="Settings.HeadStart"/>). In a pause the words are known before it is known that they were the last ones. The request
/// is begun then: the screen, the choice of the model and Claude's first turn. Its first step waits at its gate, and nothing of it is seen,
/// heard or felt. When the take ends with exactly these words, the run becomes the request, and what waits is done at once. In every other case
/// it is dropped, and the request is begun as if there had been no other.
/// </summary>
/// <remarks>
/// There is one only while a take runs that is no dictation, and never beside a request. It is not <see cref="active"/>, so whatever the runner
/// tells the conductor about it goes nowhere; the rest waits in <see cref="Run.Later"/>. No words that still change, and no words that mean
/// something other than a new request.
/// </remarks>
public sealed partial class Conductor
{
    /// <summary>Older than this, it knows too little of what is on the screen now, and its Claude process is wanted back.</summary>
    internal static readonly TimeSpan AheadFor = TimeSpan.FromSeconds(5);
    /// <summary>A read this old says nothing about what is in front now. The glance reads about every second.</summary>
    private static readonly TimeSpan Seen = TimeSpan.FromSeconds(2.5);
    /// <summary>In one take. Whoever pauses after every few words would pay for each of them.</summary>
    internal const int MostStarts = 2;

    /// <summary>Only while <see cref="listen"/> is there.</summary>
    private Ahead? ahead;

    private sealed class Ahead(Run run, string words, Glance glance, long began)
    {
        public Run Run { get; } = run;
        public string Words { get; } = words;
        public Glance Glance { get; } = glance;
        public long Began { get; } = began;
        public CancellationTokenSource Stop { get; } = new();
        public Task<RunEnd> Work = null!;
        public ITimer? Limit;
    }

    /// <summary>The owner is silent. If nothing more comes, these are the words.</summary>
    private void OnSettled(string heard) => box.Post(() =>
    {
        var words = heard.Trim();
        if (closed || typing || active is not null || going is not null || listen is not { Finishing: false, Dictates: false } l || l is { Open: true, Voiced: false }) return;
        if (ahead?.Words == words) return;
        DropAhead();
        if (!settings().HeadStart || !words.Any(char.IsLetterOrDigit) || l.Open && IsNothing(words)) return;
        // "What's the weather in" is a breath in the middle of a sentence. It would use up one of the two tries for nothing.
        if (Voice.HeardText.Unfinished(words)) return;
        if (Router.IsStop(words) || Router.IsNod(words) || FollowUp.GoOn(words, out _) || RoutineWords.Find(words, Routines, w => router.Match(w, null, ahead: true) is not null) is not null) return;
        // "Faster" is for the text that is being read, "snooze" for what rings, and "undo that" for what was just dictated or set.
        if (reading is { } r && Voice.ReadWords.Order(string.Join(' ', Spoken.Tokens(words))) is { } order && r.Takes(order) || Timers.Rings.Up.Count > 0 && TimerWords.ToRing(words) is not null || TakesBack(words) || runner.Undo(words) is not null) return;
        // "Twelve", while there is a twelve on the screen, needs nobody's help.
        if (numbered is not null && NumberWords.Known(words)) return;
        // A turn of the stronger model costs thirteen times as much, so one of them is thrown away at the most.
        if (l.Starts >= MostStarts || l.Tried?.Tier > Tier.Quick) return;

        // As Begin does it, with the number that the next request gets.
        var run = l.Tried = new Run(count + 1, words, Speaks(l.HandsFree), l.HandsFree) { Era = Recent.Era, Way = ShowMe.Of(words, Recent.Way) };
        l.Starts++;
        run.BeginAhead();
        var (mine, last) = (new Ahead(run, words, l.Glance, time.GetTimestamp()), work);
        ahead = mine;
        mine.Work = Task.Run(() => DoAsync(run, l.Glance, last, mine.Stop.Token));
        mine.Limit = time.CreateTimer(_ => box.Post(() => { if (ahead == mine) DropAhead(); }), null, AheadFor, Timeout.InfiniteTimeSpan);
    });

    /// <summary>The words so far have changed. When they are not those of the pause any more, the owner went on talking.</summary>
    private void GoesOn(string words)
    {
        // The words so far come without their full stop.
        if (ahead is { } mine && mine.Words.TrimEnd('.') != words.TrimEnd('.', ' ')) DropAhead();
    }

    /// <summary>The take is over with these words. The run that was begun for them, when it is just what would be begun now, or null.</summary>
    private Active? Adopt(string words, bool handsFree, Glance? glance)
    {
        if (ahead is not { } mine || mine.Glance != glance || mine.Words != words) return null;
        var (run, by) = (mine.Run, time.GetElapsedTime(mine.Began));
        if (by >= AheadFor || run.HandsFree != handsFree || run.Aloud != Speaks(handsFree) || run.Id != count + 1 || run.Era != Recent.Era || run.Way != ShowMe.Of(words, Recent.Way)) return null;
        if (!StillThere(run, mine.Glance)) { DropAhead(": the screen has changed"); return null; }
        ahead = null;
        mine.Limit?.Dispose();
        mine.Glance.Enough();
        count++;
        var a = active = new Active(run, mine.Stop) { At = clock.Now };
        run.Confirm(by.TotalMilliseconds);
        Shown(a, words);
        work = Task.Run(() => WorkAsync(a, mine.Glance, mine.Work));
        // After what else is done with these words: when the key is down again, the first step waits for what the owner says now.
        box.Post(() => { if (active == a && listen is null && !typing) run.Gate.Resume(); });
        return a;
    }

    /// <summary>What it has planned on is still what is in front. When it has not looked yet, it will look now.</summary>
    private static bool StillThere(Run run, Glance glance)
    {
        var then = run.Screen;
        if (ReferenceEquals(then, ScreenState.None)) return true;
        if (glance.Age > Seen || glance.Latest is not { } now) return false;
        return Aim.Same(then, now) && (!Pointing.Asked(run.Request) || (then.Pointer?.N, then.Pointer?.Kind, then.Pointer?.Name) == (now.Pointer?.N, now.Pointer?.Kind, now.Pointer?.Name));
    }

    /// <summary>It was not the request after all: it stops, and nobody ever hears of it.</summary>
    private void DropAhead(string why = "")
    {
        if (ahead is not { } mine) return;
        ahead = null;
        mine.Limit?.Dispose();
        _ = mine.Stop.CancelAsync();
        // Its gate stays closed. The next one waits until it has let go of the rules and of its Claude process, which takes a moment only.
        work = Task.WhenAll(work, mine.Work);
        Log.Info("run", $"head start dropped after {time.GetElapsedTime(mine.Began).TotalMilliseconds:0} ms{why}");
    }
}
