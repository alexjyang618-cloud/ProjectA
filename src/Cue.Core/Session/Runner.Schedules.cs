namespace Cue.Core.Session;

/// <summary>Setting, listing and ending what Cue does by itself. Doing it is the conductor's (Conductor.Schedules.cs).</summary>
internal sealed partial class Runner
{
    internal const string AtTheTime = "You hear a chime first, and “stop” calls it off.";
    internal const string NotSet = "Okay, I did not set it.";

    private sealed partial class Job
    {
        /// <summary>A plain command that began at a set time. It was set as one, so Claude has no part in it, also when it cannot be done now.</summary>
        private bool Alone => run is { Scheduled: true, Routine.Length: 0 };

        /// <summary>The words mean what they meant when they were set: nothing that presses something in the window that happens to be in front.</summary>
        private static bool Still(Instant instant) => instant.Act is InstantAct.None or InstantAct.Weather or InstantAct.ReadNotes
            && instant.Steps.All(s => s is not (Step.Click or Step.Check or Step.Key or Step.Type or Step.Write or Step.Point or Step.Drag or Step.Scroll or Step.PutBack or Step.Copy or Step.Run));

        private RunEnd NothingToDo() => Say($"There was nothing to do for “{Words.Cut(run.Request, 60)}”.");

        /// <summary>Whatever the owner allows without a question: what ends the session is not done while nobody may be there.</summary>
        private Verdict? NotByItself(Step step, ScreenState on)
        {
            if (!run.Scheduled) return null;
            var power = Router.EndsSession(step) || step switch
            {
                Step.Click c => Off(c.N), Step.Check c => Off(c.N), Step.Pick p => Off(p.N),
                Step.Point p => Language.RiskyWords.Of(p.Name, "button").Risk == Language.Risk.Power,
                _ => false,
            };
            return power ? Verdict.Refuse(Router.NoPower) : null;

            bool Off(int n) => on.Controls.FirstOrDefault(c => c.N == n) is { } c && Language.RiskyWords.Of(c.Label, c.Role).Risk == Language.Risk.Power;
        }

        private async Task<RunEnd?> ScheduleAsync(ScheduleAsk ask)
        {
            if (t.Router.Schedules is not { } set) return null;
            switch (ask.Op)
            {
                case ScheduleOp.Tell: return Say(ask.What);
                case ScheduleOp.List: return Say(Listed(set));
                case ScheduleOp.Cancel: return Say(Cancelled(set, ask.Ids ?? []));
                case ScheduleOp.Skip: return Say(Skipped(set, ask.Ids ?? [], ask.On));
                case ScheduleOp.Remind: return await RemindInsteadAsync(ask).ConfigureAwait(false);
                default: return await SetAsync(ask, set).ConfigureAwait(false);
            }
        }

        private async Task<RunEnd> SetAsync(ScheduleAsk ask, Timers set)
        {
            var when = ask.When!;
            // At most both questions: "every weekday", "at seven", "in the morning".
            for (var asked = 0; when.Kind != TimeKind.Sure; asked++)
            {
                if (when.Kind is not (TimeKind.Which or TimeKind.NoClock) || asked == 2) return Say(Router.NoSuchTime);
                var hour = Spoken.Time(when.At, false).Replace(" AM", "", StringComparison.Ordinal);
                var said = await WithOwnerAsync(when.Kind == TimeKind.Which ? $"Is that {hour} in the morning or in the evening?" : "At what time?", null, false).ConfigureAwait(false);
                if (said is null) return Nobody() ?? new(EndKind.Declined, NotSet);
                if ((when.Kind == TimeKind.Which ? ScheduleTimes.Chosen(when, said, t.Clock.Now) : ScheduleTimes.Added(when, said, t.Clock.Now)) is not { } clear) return Say(Router.NoSuchTime);
                when = clear;
            }
            var what = ScheduleWords.What(ask.What, ask.Routine);
            var at = ScheduleTimes.Say(when.At, when.Every, when.Day, t.Clock);
            if (set.All.Any(x => x.Routine == ask.Routine && RoutineWords.Key(x.Label) == RoutineWords.Key(ask.What) && ScheduleTimes.Say(x, t.Clock) == at)) return Say($"That is set already: {at} I {what}.");
            if (set.All.Count >= Timers.Most) return Say($"{Timers.Most} things are scheduled, and that is the most. Cancel one first.");
            var steps = ask.Routine ? t.Router.Routines?.Get(ask.What)?.Steps : null;
            if (await WithOwnerAsync($"{Spoken.Upper(at)} I will {what}. Okay?", steps is null ? null : RoutineWords.Listed(steps), true).ConfigureAwait(false) != "yes") return Nobody() ?? new(EndKind.Declined, NotSet);
            // The question can stay open for minutes.
            if (when.Every == Repeat.Once && when.At <= t.Clock.Now) return Say("That time is over by now, so I did not set it. Say it again with a later one.");
            var first = when.Every == Repeat.Once ? when.At : Timers.Next(when.At, when.Every, t.Clock.Now, when.Day);
            var item = set.Add(first, ask.What, true, every: when.Every, after: when.After is null ? null : when.At - t.Clock.Now, day: when.Day, routine: ask.Routine);
            if (item is null) return Say($"{Timers.Most} things are scheduled, and that is the most. Cancel one first.");
            Log.Info("schedule", $"set, {(ask.Routine ? "a routine" : "a command")}, {when.Every}");
            return Say(item.Every == Repeat.Once ? $"It is set. {AtTheTime}" : $"It is set, for the first time {Spoken.Say(item.At, t.Clock)}. {AtTheTime}");
        }

        /// <summary>Cue does not do it by itself, and says why. A reminder it can always set.</summary>
        private async Task<RunEnd> RemindInsteadAsync(ScheduleAsk ask)
        {
            if (ask.When is not { Kind: TimeKind.Sure } when) return Say($"{ask.Why} I can remind you instead: say “remind me”, and when.");
            var at = ScheduleTimes.Say(when.At, when.Every, when.Day, t.Clock);
            if (await WithOwnerAsync($"{ask.Why} Shall I remind you {at} instead?", null, true).ConfigureAwait(false) != "yes") return Nobody() ?? new(EndKind.Declined, "Okay, I did not set anything.");
            if (when.Every == Repeat.Once && when.At <= t.Clock.Now) return Say("That time is over by now, so I did not set it.");
            var item = t.Timers.Add(when.At, Spoken.Upper(ask.What), true, every: when.Every, after: when.After is null ? null : when.At - t.Clock.Now, day: when.Day);
            return Say(item is null ? $"{Timers.Most} timers are running, and that is the most. Cancel one first." : $"Okay, I remind you {at}.");
        }

        private string Listed(Timers set)
        {
            var all = set.All;
            if (all.Count == 0) return "Nothing is scheduled. Say, for example: every weekday at nine, run focus time.";
            if (all.Count > 3) run.Card = string.Join('\n', all.Select(x => $"- **{ScheduleWords.Title(x)}**, {ScheduleWords.When(x, t.Clock)}"));
            var few = all.Take(3).Select(x => $"{ScheduleWords.Title(x)}, {ScheduleWords.When(x, t.Clock)}");
            return $"{(all.Count == 1 ? "One thing is" : $"{all.Count} things are")} scheduled{(all.Count > 3 ? ". The next ones" : "")}: {string.Join(". ", few)}.";
        }

        private string Cancelled(Timers set, IReadOnlyList<int> ids)
        {
            var gone = set.All.Where(x => ids.Contains(x.Id)).ToList();
            foreach (var x in gone) set.Cancel(x.Id);
            Log.Info("schedule", $"{gone.Count} cancelled");
            return gone switch
            {
                [] => "Nothing is scheduled.",
                [var one] => one.Routine ? $"Okay, {ScheduleWords.Title(one)} does not run {ScheduleTimes.Say(one, t.Clock)} any more." : $"Okay, I do not do that {ScheduleTimes.Say(one, t.Clock)} any more: {one.Label}.",
                _ => $"Okay, all {gone.Count} are cancelled. Nothing runs by itself now.",
            };
        }

        private string Skipped(Timers set, IReadOnlyList<int> ids, DateTime? on)
        {
            var mine = set.All.Where(x => ids.Contains(x.Id)).ToList();
            var days = new List<DateTime>();
            foreach (var x in mine)
            {
                // Without a day it is the next one that is not left out already.
                var day = on ?? (x.Skip == x.At.Date ? Timers.Next(x.At, x.Every, x.At, x.Day) : x.At).Date;
                if (!ScheduleWords.On(x, day) || day == t.Clock.Now.Date && x.At.Date != day) continue;
                if (x.Every == Repeat.Once) set.Cancel(x.Id); else set.Change(x.Id, old => old with { Skip = day });
                days.Add(day);
            }
            if (mine.Count == 0) return "Nothing like that is scheduled.";
            if (days.Count == 0) return $"{ScheduleWords.Title(mine[0])} does not run {ScheduleWords.DayOf(on ?? t.Clock.Now, t.Clock.Now)} anyway.";
            var left = mine[0].Every == Repeat.Once ? "" : $" After that it goes on {string.Join(" and ", mine.Select(x => ScheduleTimes.Say(x, t.Clock)))}.";
            return $"Okay, I leave {ScheduleWords.Title(mine[0])} out {ScheduleWords.DayOf(days[0], t.Clock.Now)}.{left}";
        }

        /// <summary>What a routine that is to be deleted takes with it.</summary>
        private string AlsoScheduled(string routine) =>
            t.Router.Schedules?.All.Where(x => x.Routine && RoutineWords.Key(x.Label) == RoutineWords.Key(routine)).Select(x => ScheduleTimes.Say(x, t.Clock)).ToList() is { Count: > 0 } times
                ? $" It does not run {Router.List(times)} any more then." : "";
    }
}
