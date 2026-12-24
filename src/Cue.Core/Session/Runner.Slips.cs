using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>
/// What the quick model gets almost right. It answers in half a second because it hardly thinks, so it stops halfway now and then, or
/// writes a step that can only mean something else. Code puts that right for nothing; a stronger model would cost ten times as much.
/// </summary>
internal sealed partial class Runner
{
    private sealed partial class Job
    {
        /// <summary>The last thing done was a click on a row of a list, or on a button that only opens something to fill in.</summary>
        private bool lastPick, halfDone;
        /// <summary>The last thing done to a window was a search or opening an app.</summary>
        private bool lastOpen;
        /// <summary>The newest text typed for somebody, and whether Claude was told that it is not sent.</summary>
        private string message = "";
        /// <summary>Boxes that Claude was told belong to somebody else. Told once; if it still wants to write there, it has a reason.</summary>
        private readonly HashSet<string> warned = [];
        private bool reminded;
        private static readonly string[] Picking = ["open", "go to", "go back", "show", "select", "click", "pick", "play", "choose", "switch", "listen", "watch", "start", "look at", "read"];

        private void Remember(Step aimed, Control? target, bool hands)
        {
            lastDone = aimed;
            if (hands) lastOpen = aimed is Step.Web or Step.Open;
            if (hands) lastPick = aimed is Step.Click { Kind: ClickKind.Single } && target is not null && (target.Role is "row" or "listitem" or "treeitem" || Starting().IsMatch(target.Label));
            if (aimed is Step.Type { Text.Length: > 3 } or Step.Write) message = aimed switch { Step.Type x => x.Text, Step.Write x => x.Text, _ => "" };
            if (hands) lastField = aimed is Step.Type { N: not null } ? target : null;
        }

        // ---- after the last step ------------------------------------------------------------------------------------

        /// <summary>
        /// "click Delete, done": Claude could not know that the click brings up "Move this file to the bin?". Then the request is
        /// not finished, and Claude gets to see the question.
        /// </summary>
        private async Task<bool> QuestionLeftAsync(Feed last)
        {
            if (!changed || arrival is not { Step: Step.Click or Step.Key or Step.Point } was) return false;
            await SettleAsync(false).ConfigureAwait(false);
            // Back in a window Claude has seen before: its buttons are not a new question.
            if ((now.Handle != was.Before.Handle && visited.Contains(now.Handle)) || !Aim.Asks(was.Before, now)) return false;
            run.Hint("the last step brought up a window that waits for an answer: answer it when the REQUEST already says how, otherwise tell the owner in a say");
            planned = run.Screen = now;
            arrival = null;
            if (!await last.FinishAsync(TimeSpan.FromSeconds(4)).WaitAsync(Token).ConfigureAwait(false)) Retire();
            return true;
        }

        /// <summary>
        /// "Reply that I'll be there", the text is typed, done, and nothing is sent. The owner would believe that it is. So when the
        /// text is still in its field beside a Send button, Claude is told.
        /// </summary>
        private async Task<bool> UnsentAsync(Feed last)
        {
            static bool Sends(Control c) => c.Role == "button" && Spoken.Tokens(c.Label) is ["send"] or ["send", "now"];
            if (reminded || message.Length == 0 || !finished || !ToSomeone().IsMatch(run.Request) || OnlyDraft().IsMatch(run.Request)) return false;
            if (!await last.FinishAsync(TimeSpan.FromSeconds(4)).WaitAsync(Token).ConfigureAwait(false)) Retire();
            await LookAgainAsync().ConfigureAwait(false);
            var start = Spoken.Compact(message[..Math.Min(40, message.Length)]);
            if (!now.Controls.Any(Sends) || !now.Controls.Any(c => c.IsField && Spoken.Compact(c.Value ?? "").Contains(start, StringComparison.Ordinal))) return false;
            reminded = true;
            run.Hint("the message is still in its field and was not sent: click Send");
            return true;
        }

        /// <summary>
        /// "open "lease.pdf"" and nothing more: the quick model now and then stops at the step it wanted to see the result of, or writes
        /// a line that is no step. Then it gets one more turn. That takes half a second, after everything visible has happened.
        /// </summary>
        private async Task<bool> HalfwayAsync(Feed last)
        {
            // "Delete the old draft": a click on its row, and done. The click only selected it.
            // And "play that song": a search, and done.
            if (DidNothing() || OnlyRemembered())
            {
                if (!await last.FinishAsync(TimeSpan.FromSeconds(4)).WaitAsync(Token).ConfigureAwait(false)) Retire();
                await LookAgainAsync().ConfigureAwait(false);
                return true;
            }
            var searched = lastOpen && Playing().IsMatch(run.Request);
            var picked = finished && turnSteps.Count <= 3 && !halfDone && (searched || lastPick && !Picking.Any(w => run.Request.Contains(w, StringComparison.OrdinalIgnoreCase)));
            if (picked) { halfDone = true; run.Hint(searched ? "nothing plays yet: click what should play, or look for it" : "that click only selected or opened something: go on with what is still missing, or write only done"); }
            // "Five are in, 55 to go" is no end of a job with many items.
            var open = !finished && !staging && run.Card.Length == 0 && (spoke ? run.Rounds.Count >= Limits.Job && !remarked : lastStep is Step.Note || opened);
            if (halfway >= 3 || !open && !picked && last.Broken is null) return false;
            halfway++;
            remarked |= spoke;
            // Most likely all is done. The owner may go on with their work without being told that they took over.
            host.Acting(run, false, false);
            run.Settled = open && !lastPick && lastDone is Step.Key or Step.Click;
            if (open && last.Broken is null) run.Hint("your last answer did not end with done: go on with what is still missing, or write only done");
            if (!await last.FinishAsync(TimeSpan.FromSeconds(4)).WaitAsync(Token).ConfigureAwait(false)) Retire();
            await LookAgainAsync().ConfigureAwait(false);
            return true;
        }

        // ---- one step, as it was meant -----------------------------------------------------------------------------

        /// <summary>The step itself, or the only thing it can mean on this screen.</summary>
        private Step Meant(Step step)
        {
            switch (step)
            {
                // "Close everything but the browser", and minimize for the third of three windows.
                case Step.Minimize { Window: { } n } when Spoken.Tokens(run.Request) is var words && words.Any(w => w is "close" or "quit" or "exit") && !words.Any(w => w is "hide" or "away" || w.StartsWith("minimi", StringComparison.Ordinal)):
                    return new Step.Close(n);
                // Nine notches are more than what a small window shows, and what lies between is never seen. Where the owner asks for scrolling, "three lines down" is three lines.
                case Step.Scroll { ToEnd: false, Page: false } s when !instantly && !(Scrolls().IsMatch(run.OwnersWords) && Spoken.Tokens(run.OwnersWords).Count() <= 8) && (s.Notches < 0 ? planned.MoreAbove : planned.MoreBelow) == true: return new Step.Scroll(Math.Sign(s.Notches), Page: true);
                case Step.Focus when TabMeant(step) is { } tab: return tab;
                // "Put my notes on the left" is about a window that is open, not about a new scene.
                case Step.Put { Kind: PutKind.App } put when !staging && AppMatch.Window(put.What, planned.Windows, true) is { } window: return new Step.Snap(window.N, put.Slot);
                // A drop-down takes no text. The list it would open is what the name is for.
                case Step.Type { N: { } n } type when planned.Find(n) is { Role: "popup" } && type.Text.Trim() is { Length: > 0 } wanted: return new Step.Pick(n, wanted);
                // The number of the entry itself, in a list that is open or among radio buttons.
                case Step.Pick p when planned.Find(p.N) is not { Role: "popup" or "field" or "search" } && Aim.Named(p.N, p.Option, planned).Control is { Role: "listitem" or "menuitem" or "radio" } entry && Spoken.Compact(entry.Label) == Spoken.Compact(p.Option):
                    return new Step.Click(entry.N, entry.Label);
                // Suggestions of these run something or open a page, so there it is only typed.
                case Step.Pick p when planned.Find(p.N) is { IsField: true } bar && Language.Surface.Of(planned, bar) is Language.Place.Shell or Language.Place.Starter or Language.Place.AddressBar: return new Step.Type(p.N, p.Option);
                case Step.Click { Label: { Length: > 0 } label } c when Aim.Named(c.N, label, planned).Control is null && Aim.Rival(c.N, label, planned) is null:
                    // click 15 "=SUM(B2:B5)" on an empty cell called B6: that is what should stand in it.
                    if (planned.Find(c.N) is { IsField: true } cell && Cell().IsMatch(cell.Label)) return new Step.Type(c.N, label);
                    // click 2 "Notepad" where 2 is the window and not the control.
                    var name = Spoken.Compact(label);
                    return name.Length > 2 && planned.Windows.FirstOrDefault(w => w.N == c.N) is { } other
                        && (Spoken.Compact(other.App + other.Title).Contains(name, StringComparison.Ordinal) || name.StartsWith(Spoken.Compact(other.App), StringComparison.Ordinal)) ? new Step.Focus(other.N) : step;
                default: return step;
            }
        }

        /// <summary>
        /// "Close all other tabs" and then close 2: the number is that of a tab in the browser, not of a window. Closing window 2 for it
        /// would be bad, so the owner's word "tab" decides when there is one of each.
        /// </summary>
        private Step.Click? TabMeant(Step step)
        {
            var n = step switch { Step.Close c => c.Window, Step.Focus f => f.Window, _ => 0 };
            if (planned.Find(n) is not { Role: "tab" } tab || !Router.IsBrowser(planned)) return null;
            var said = Spoken.Tokens(run.OwnersWords);
            return planned.Windows.All(w => w.N != n) || said.Any(w => w is "tab" or "tabs") && !said.Any(w => w is "window" or "windows") ? new Step.Click(tab.N, tab.Label) : null;
        }

        /// <summary>
        /// The text area whose text this step writes once more. A text that starts like the one that is there, and is about as long, is
        /// never meant to stand below it. Nothing may be selected, and what is much shorter could lose the rest.
        /// </summary>
        private Control? Rewritten(Step step)
        {
            if (planned.Selection is { Length: > 0 }) return null;
            var (text, area) = step switch
            {
                Step.Type { N: { } n } x => (x.Text, planned.Find(n)), Step.Write x => (x.Text, planned.Controls.FirstOrDefault(c => c.Focused)), _ => ("", null),
            };
            if (area is not { Role: "textarea", Value: { Length: > 12 } old } || text.Length < (old.Length >= 78 && planned.Text is { } all && !Router.IsBrowser(planned) ? all.Length : old.Length) * 0.6) return null;
            var start = Spoken.Compact(old[..Math.Min(40, old.Length)]);
            return start.Length >= 10 && Spoken.Compact(text).StartsWith(start[..10], StringComparison.Ordinal) ? area : null;
        }

        /// <summary>
        /// A whole letter for a field of one line, or a second text right after the first: the address and then the message of a new mail
        /// whose fields Claude has not seen yet.
        /// </summary>
        private Aimed? Crowded(Step step)
        {
            if (step is not Step.Type { N: null } type || now.Controls.FirstOrDefault(c => c.Focused) is not { Role: "field" or "search" }) return null;
            if (lastDone is not Step.Type { N: null } && !type.Text.TrimEnd().Contains('\n')) return null;
            return new(null, now, "that text would have gone into a field of one line, so it was left out. Use the numbers of the fields", true);
        }

        [GeneratedRegex(@"^(usually|typically)\b|\b(check|see|look at|look in|read|consult)\b.{0,20}\b(recipe|page|e-?mail|document|article|screen|site|website|listing|file|message|menu|label)\b|\bI['’]d (need|have) to (read|open|look|check|see)\b|\b(is|are)(n['’]t| not) (shown|visible|listed)\b|\b(cut off|partly see|only (see )?(a )?part|can['’]t see)\b", RegexOptions.IgnoreCase)] private static partial Regex Lazy();
        [GeneratedRegex(@"\b(reply|respond|answer|tell|write|send|forward|e-?mail|message|text|let|invite|thank|wish)\b", RegexOptions.IgnoreCase)] private static partial Regex ToSomeone();
        [GeneratedRegex(@"\b(draft|prepare|(do ?n['’]?t|not|without|before) (send|sending|you send|yet)|but wait)\b", RegexOptions.IgnoreCase)] private static partial Regex OnlyDraft();
        [GeneratedRegex(@"^[A-Z]{1,3}\d{1,7}$")] private static partial Regex Cell();
        [GeneratedRegex(@"\bscroll|\bpages? (?:up|down)\b", RegexOptions.IgnoreCase)] private static partial Regex Scrolls();
        [GeneratedRegex(@"\b(timer|reminder|alarm)s?\b", RegexOptions.IgnoreCase)] private static partial Regex AboutTimers();
        /// <summary>Buttons that open something to fill in.</summary>
        [GeneratedRegex(@"^(reply( all)?|forward|compose|new|new (mail|message|event|chat|note|contact|post)|edit)\b.{0,12}$", RegexOptions.IgnoreCase)] private static partial Regex Starting();
        [GeneratedRegex(@"n['’]t\b|\b(cannot|not|unable|no)\b", RegexOptions.IgnoreCase)] private static partial Regex Refusal();
        [GeneratedRegex(@"^(please |can you |could you )*(play|watch|listen to|put on|start (my|the|some|a)\b.*\b(playlist|music|album|radio|mix|songs?|podcast))\b", RegexOptions.IgnoreCase)] private static partial Regex Playing();
    }
}
