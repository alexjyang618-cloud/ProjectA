using Cue.App.Input;
using Cue.Core;

namespace Cue.WindowsCheck;

/// <summary>Clicks with Ctrl and Shift, the pointer resting on something, and an old text put back, on a page of the check's own.</summary>
public static partial class ScreenInputChecks
{
    public static Task<(bool Ok, string Note)> HeldHoverAndBack(string outDir) => WithEdge(outDir, async (hwnd, _) =>
    {
        var notes = new List<string>();
        var ok = true;
        async Task<StepResult> Do(string want, Func<ScreenState, Step> plan)
        {
            var state = await LookAwake(hwnd);
            var result = await Hands.DoAsync(plan(state), state, null, default);
            var title = want.Length == 0 ? "" : await TitleUntil(hwnd, want);
            var good = result.Ok && title.Contains(want, StringComparison.Ordinal);
            // Ctrl and Shift must never stay down.
            var stuck = new[] { 0x10, 0x11 }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);
            ok &= good && !stuck;
            notes.Add($"{(good ? "" : "WRONG ")}{result.Fact}{(good ? "" : $", title \"{title}\"")}{(stuck ? ", A KEY IS STILL DOWN" : "")}");
            return result;
        }
        static int At(ScreenState s, string label) => s.Controls.FirstOrDefault(c => c.Label.StartsWith(label, StringComparison.Ordinal))?.N ?? 999;

        await Do("row 1 plain.", s => new Step.Click(At(s, "Row one"), "Row one"));
        await Do("row 2 ctrl.", s => new Step.Click(At(s, "Row two"), "Row two", Held: HeldKey.Ctrl));
        await Do("row 3 shift.", s => new Step.Click(At(s, "Row three"), "Row three", Held: HeldKey.Shift));
        await Do("row 1 plain.", s => new Step.Click(At(s, "Row one"), "Row one"));

        // Asked for its tip it says it, and nobody's pointer goes there. The second time it rests there, and gives the pointer back once the menu was read.
        var home = Sender.Pointer;
        var tip = await Do("row 1 plain.", s => new Step.Hover(At(s, "Arrange"), "Arrange"));
        var stayed = Sender.Pointer == home;
        await Do("over the menu.", s => new Step.Hover(At(s, "Arrange"), "Arrange"));
        var open = await LookAwake(hwnd);
        var menu = open.Controls.FirstOrDefault(c => c.Label == "Send to back");
        await Task.Delay(200);
        var back = Sender.Pointer;
        var helps = tip.Data?.Contains("Moves things", StringComparison.Ordinal) == true;
        ok &= menu is not null && helps && stayed && back == home;
        notes.Add($"the menu {(menu is not null ? "is open" : "DID NOT OPEN")}, the tip {(helps ? "came along" : $"is \"{tip.Data}\"")}, the pointer {(stayed ? "" : "WAS TAKEN FOR THE TIP and ")}{(back == home ? "is back" : $"IS AT {back}")}");
        // The menu has closed since. A click in it opens it again on the way.
        if (menu is not null)
        {
            var sent = await Hands.DoAsync(new Step.Click(menu.N, menu.Label), open, null, default);
            var title = await TitleUntil(hwnd, "sent to back.");
            var good = sent.Ok && title.Contains("sent to back.", StringComparison.Ordinal) && Sender.Pointer == home;
            ok &= good;
            notes.Add($"{(good ? "" : "WRONG ")}{sent.Fact} in the menu{(good ? "" : $", title \"{title}\", pointer {Sender.Pointer} and not {home}")}");
        }

        var typed = await Do("city=New town.", s => new Step.Type(At(s, "City"), "New town"));
        if (typed.Was is { } was) await Do("city=Old town.", _ => new Step.PutBack(was)); else { ok = false; notes.Add("the old text was not noted"); }
        typed = await Do("city=New town.", s => new Step.Type(At(s, "City"), "New town"));
        await Do("city=New town!.", _ => new Step.Write("!"));
        var now = await LookAwake(hwnd);
        var left = typed.Was is null ? null : await Hands.DoAsync(new Step.PutBack(typed.Was), now, null, default);
        ok &= left is { Ok: false } && TitleOf(hwnd).Contains("city=New town!.", StringComparison.Ordinal);
        notes.Add($"after a change: {left?.Fact}");
        return (ok, string.Join("; ", notes));
    }, HandsPage, "Row one");

    private const string HandsPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page</title><style>body{font:18px "Segoe UI",sans-serif;margin:16px} button{display:block;margin:8px;padding:8px} #menu{display:none} #bar:hover #menu{display:block}</style></head><body>
        <button onclick="row(1,event)">Row one</button><button onclick="row(2,event)">Row two</button><button onclick="row(3,event)">Row three</button>
        <p><label>City <input value="Old town" oninput="log('city='+this.value+'.')"></label></p>
        <div id="bar" onmouseenter="log('over the menu.')"><button title="Moves things to the front or back">Arrange</button><div id="menu"><button onclick="log('sent to back.')">Send to back</button></div></div>
        <script>const log=s=>document.title='Cue: '+s;const row=(n,e)=>log('row '+n+(e.ctrlKey?' ctrl.':e.shiftKey?' shift.':' plain.'));</script></body></html>
        """;
}
