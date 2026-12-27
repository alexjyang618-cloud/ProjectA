using Cue.Core;
using Cue.Core.Look;

namespace Cue.App.Ui;

/// <summary>Which act and which look of the orb belong to a state.</summary>
internal static class StageActs
{
    /// <param name="hands">What the act can do. Null in pictures.</param>
    /// <param name="hint">Shown under "Listening".</param>
    public static Act For(Show show, StageView view, IActHands? hands, string hint = "") => show.Mode switch
    {
        Mode.Asking when show.YesNo => new ConfirmAct(show, yes => hands?.Answer(yes)),
        Mode.Error => new ErrorAct(show, () => hands?.Close()),
        Mode.Answer when !AnswerAct.Fits(show) => new AnswerAct(show, view.Fits(480), () => hands?.Close(), s => hands?.Copy(s)),
        _ => new PillAct(show, hint, () => hands?.Stop(), () => hands?.Close(), s => hands?.Copy(s)),
    };

    public static OrbLook Look(Show show) => show.Mode switch
    {
        Mode.Listening => OrbLook.Listening,
        Mode.Answer when show.Open => OrbLook.Open,
        Mode.Asking => OrbLook.Waiting,
        Mode.Thinking or Mode.Acting => show.Doing switch
        {
            Doing.Reading => OrbLook.Reading,
            Doing.Searching => OrbLook.Searching,
            Doing.Clicking => OrbLook.Clicking,
            Doing.Typing => OrbLook.Typing,
            Doing.Working => OrbLook.Working,
            Doing.Command => OrbLook.Command,
            Doing.Scene => OrbLook.Scene,
            Doing.Slow => OrbLook.Slow,
            // As when it speaks an answer.
            Doing.ReadingAloud => OrbLook.Rest,
            // It waits for the owner, as it does at a question.
            Doing.Showing => OrbLook.Waiting,
            _ => show.Mode is Mode.Thinking ? OrbLook.Thinking : OrbLook.Working,
        },
        _ => OrbLook.Rest,
    };
}

/// <summary>What the buttons on the stage do.</summary>
internal interface IActHands
{
    void Answer(bool yes);
    void Close();
    void Copy(Show show);
    void Stop();
}
