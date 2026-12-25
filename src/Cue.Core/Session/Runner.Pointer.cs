using Cue.Core.Language;

namespace Cue.Core.Session;

/// <summary>"This" as the mouse pointer: kept as it was when the owner spoke, and told once to each conversation, and again with a picture.</summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>For so long after a request "that" is about what Cue did or said.</summary>
        private static readonly TimeSpan JustTalked = TimeSpan.FromMinutes(2);
        private (Pointed At, ScreenState On)? rests;

        private void Point()
        {
            // The words of a job that goes on are old, and so is what they pointed at.
            if (now.Pointer is not { } at || now.Blocked || run.From is not null) return;
            if (!Pointing.Asked(run.Request, t.Recent.All.LastOrDefault() is { } last && t.Clock.Now - last.At < JustTalked)) return;
            if (now.Selection is { Length: > 0 } && !Pointing.Thing(run.Request)) return;
            rests = (at, now);
        }

        /// <summary>Null in every turn that has nothing new to hear. Once Cue has touched the PC, what lies under the pointer is something else, such as the Delete of a question.</summary>
        private Pointed? PointerFor(bool first, Picture? show)
        {
            if (acted || rests is not var (at, on) || !first && show is null || !Aim.SamePage(on, planned) || t.Safety.Showing(planned) is not null) return null;
            if (at.N is { } n) at = at with { N = on.Find(n) is { } was ? Aim.Again(was, on, planned)?.N : null };
            // Words of a page that no read may have brought: whoever sends them on is asked like for any others.
            if (at.Name.Length > 0) t.Safety.Told(at.Name, line: false, owners: false);
            Log.Info("run", $"told where the pointer is: {(at.N is not null ? "a control" : at.Kind.Length > 0 ? at.Kind : "a place")}");
            return at;
        }
    }
}
