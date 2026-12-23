using Cue.Core;

namespace Cue.App.Ui;

/// <summary>Which act and which light belong to a state.</summary>
internal static class StageActs
{
    /// <param name="hands">What the act can do. Null in pictures.</param>
    /// <param name="hint">Shown under "Listening".</param>
    public static Act For(Show show, StageView view, IActHands? hands, string hint = "") => show.Mode switch
    {
        Mode.Listening => new WordsAct(show, hint),
        Mode.Thinking when show.Line.Length == 0 && show.Trail.Count == 0 => new WordsAct(show),
        Mode.Thinking or Mode.Acting => new DoingAct(show),
        Mode.Asking when show.YesNo => new ConfirmAct(show, yes => hands?.Answer(yes)),
        // Without someone waiting for a typed answer (Stage.AskAsync brings the box) the question is only shown.
        Mode.Asking => new DoingAct(show),
        Mode.Error => new ErrorAct(show, () => hands?.Close()),
        _ => new AnswerAct(show, view.Fits(show.Card.Trim().Length > 0 || show.Line.Length > AnswerAct.LongLine), () => hands?.Close(), s => hands?.Copy(s)),
    };

    public static Lamps Light(Show show) => show.Mode switch
    {
        Mode.Listening => Lamps.Voice,
        Mode.Thinking => Lamps.Search,
        Mode.Acting => show.Progress is null ? Lamps.Chase : Lamps.Fill,
        Mode.Answer => Lamps.Steady,
        Mode.Asking => Lamps.Waiting,
        Mode.Error => Lamps.Trouble,
        _ => Lamps.Off,
    };
}

/// <summary>What the buttons on the stage do.</summary>
internal interface IActHands
{
    void Answer(bool yes);
    void Close();
    void Copy(Show show);
}
