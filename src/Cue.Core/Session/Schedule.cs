namespace Cue.Core.Session;

/// <summary>Why something that should have been done by itself was not. The numbers are in rings.json.</summary>
public enum WhyNot { None, Late, Locked, Busy, Call, Paused, NoAnswer, Power, Gone }

/// <summary>What was said about when. Only <see cref="Sure"/> can be set as it is.</summary>
internal enum TimeKind
{
    Sure,
    /// <summary>"At seven": the morning or the evening?</summary>
    Which,
    /// <summary>"Every weekday", and no time.</summary>
    NoClock,
    /// <summary>"Every other day", "every hour": nothing Cue keeps.</summary>
    Never,
    /// <summary>A time that is over, or a day that is not clear.</summary>
    Unclear,
}

/// <summary>When something is to be done.</summary>
/// <param name="Said">The owner's words for it, to put an answer to a question behind them.</param>
/// <param name="At">The first time. <see cref="TimeKind.Which"/>: the one in the morning.</param>
/// <param name="After">"In twenty minutes", which counts from the moment it was said.</param>
/// <param name="Day">Every month: the day that was asked for.</param>
internal sealed record ScheduleTime(TimeKind Kind, string Said, DateTime At = default, Repeat Every = Repeat.Once, TimeSpan? After = null, int? Day = null);

internal enum ScheduleOp { Set, List, Cancel, Skip, Remind, Tell }

/// <summary>What the owner wants to have done by itself, or with what is set already.</summary>
/// <param name="What">Set: the name of the routine or the command. Remind: what cannot be done by itself. Tell: the answer.</param>
/// <param name="Routine">Set: it is a routine.</param>
/// <param name="Ids">Cancel, Skip: which.</param>
/// <param name="On">Skip: the day.</param>
/// <param name="Why">Remind: why Cue does not do it.</param>
internal sealed record ScheduleAsk(ScheduleOp Op, string What = "", bool Routine = false, ScheduleTime? When = null, IReadOnlyList<int>? Ids = null, DateTime? On = null, string Why = "");
