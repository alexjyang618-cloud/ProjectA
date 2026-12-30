using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Cue.App.Ui;
using Cue.App.Staging;
using Cue.App.Voice;
using Cue.Core;
using Cue.Core.Scenes;
using Cue.Core.Session;
using Cue.Core.Voice;

namespace Cue.WindowsCheck;

/// <summary>
/// What the README promises, from the owner's finger to the finished thing on the desktop, with the whole of Cue (see
/// <see cref="Rig"/>). They run last: the voice checks have downloaded the speech model by then. Every wait has a limit, and each
/// check leaves the desktop as it found it.
/// </summary>
public static class WholeChecks
{
    private static double Ms(long from, long to) => from == 0 || to == 0 ? -1 : Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;
    private static long Now => Stopwatch.GetTimestamp();
    private static void Shoot(string outDir, string name) => Program.Shoot(Path.Combine(outDir, name + ".png"));

    /// <summary>False when it did not end in time: then the check goes on and says so.</summary>
    private static async Task<bool> Over(Task work, int seconds)
    {
        try { await work.WaitAsync(TimeSpan.FromSeconds(seconds)); return true; }
        catch (TimeoutException) { return false; }
    }

    private static async Task<bool> NoSpeech() => !await VoiceChecks.Models.Value.InstallAsync(ModelKind.Hearing).WaitAsync(TimeSpan.FromMinutes(9));

    // ---- 1 and 2: the talk key and the voice -----------------------------------------------------------------------

    /// <summary>The key goes down, a voice speaks into the microphone, the key comes up, Claude thinks for half a second, and the line stands in Notepad.</summary>
    [Limit(660)]
    public static async Task<(bool Ok, string Note)> ASpokenRequestEndsUpInNotepad(string outDir)
    {
        const string line = "The garden is watered.";
        if (await NoSpeech()) return (false, "the speech model is not there");
        await using var rig = await Rig.StartAsync((_, _) => ["write", line, "end write", "done"], hears: true);
        return await ScreenInputChecks.WithNotepad(outDir, "Things to do", async (hwnd, _) =>
        {
            var lit = rig.LitAsync();
            var (down, up) = await rig.SayAsync("Add a line about the garden to my note.", () => Shoot(outDir, "whole-1-listening"));
            var there = await Rig.UntilAsync(() => ScreenInputChecks.TextOf(hwnd).Contains(line), 15);
            var done = Now;
            var shown = await lit;
            await Rig.UntilAsync(() => !rig.Conductor.Busy, 5);
            Shoot(outDir, "whole-1-written");
            var (words, heard) = rig.Began(down).FirstOrDefault();
            var step = rig.Seen<Show>(heard).FirstOrDefault(s => s.What.Mode == Mode.Acting).At;
            var ok = there && words is not null && words.Contains("garden", StringComparison.OrdinalIgnoreCase) && Ms(down, shown) is >= 0 and < 500;
            return (ok, $"heard [{words}]; key down to overlay {Ms(down, shown):0} ms, key up to words {Ms(up, heard):0} ms, words to first step {Ms(heard, step):0} ms (of which Claude thinks 500), first step to text {Ms(step, done):0} ms, "
                + $"key up to text {Ms(up, done):0} ms, key down to text {Ms(down, done):0} ms with {Ms(down, up):0} ms of talking; {rig.Turns} turns; {(there ? "the line is there" : "Notepad has: " + ScreenInputChecks.TextOf(hwnd).ReplaceLineEndings(" / "))}{rig.Errors}");
        });
    }

    /// <summary>A tap, a sentence, silence: Cue stops listening by itself. A plain question needs no Claude.</summary>
    [Limit(660)]
    public static async Task<(bool Ok, string Note)> ATapListensUntilTheOwnerIsDone(string outDir)
    {
        if (await NoSpeech()) return (false, "the speech model is not there");
        await using var rig = await Rig.StartAsync((_, _) => ["say \"Claude was asked.\"", "done"], hears: true);
        var tapped = Now;
        var silent = await rig.TapAndSayAsync("What time is it?");
        var began = await Rig.UntilAsync(() => rig.Began(tapped).Count > 0, 15);
        await Rig.UntilAsync(() => !rig.Conductor.Busy, 5);
        await Task.Delay(300);
        Shoot(outDir, "whole-1-tapped");
        var (words, heard) = rig.Began(tapped).FirstOrDefault();
        return (began && heard > silent && rig.Turns == 0 && rig.Said.Any(s => s.StartsWith("It is ", StringComparison.Ordinal)),
            $"heard [{words}] {Ms(silent, heard):0} ms after the last word, of which {new Settings().SilenceMs} ms make sure that it was the last; {rig.Turns} turns; said: {string.Join(" / ", rig.Said)}{rig.Errors}");
    }

    /// <summary>
    /// A tap, a sentence that needs Claude, silence. With a head start Claude is asked in the pause, so its answer is there when the take ends;
    /// without one it is asked only then. Both are measured here, with the real ears and a Claude that thinks for half a second. The silence that
    /// ends a take is two seconds here, so that a slow PC has decoded the pause by then as well.
    /// </summary>
    [Limit(660)]
    public static async Task<(bool Ok, string Note)> AHeadStartBeginsInThePause(string outDir)
    {
        if (await NoSpeech()) return (false, "the speech model is not there");
        const string said = "Mondays have the best coffee.";
        var close = await Rig.OwnWindowAsync("Cue check: a head start");
        try
        {
            var after = new Dictionary<bool, List<double>> { [true] = [], [false] = [] };
            var notes = new List<string>();
            var ok = true;
            foreach (var ahead in (bool[])[true, false, true, false])
            {
                await using var rig = await Rig.StartAsync((_, _) => [$"say \"{said}\"", "done"], hears: true, first: s => s with { HeadStart = ahead, SilenceMs = 2000, Speak = "never", Sounds = false });
                var tapped = Now;
                var silent = await rig.TapAndSayAsync("Tell me something nice about Mondays.");
                var answered = await Rig.UntilAsync(() => rig.Said.Contains(said), 20);
                var at = rig.Seen<Show>(tapped).FirstOrDefault(s => s.What is { Mode: Mode.Answer } && s.What.Line == said).At;
                var (words, heard) = rig.Began(tapped).FirstOrDefault();
                await Rig.UntilAsync(() => !rig.Conductor.Busy, 5);
                ok &= answered && rig.Turns == 1 && words is not null && words.Contains("Monday", StringComparison.OrdinalIgnoreCase);
                if (answered) after[ahead].Add(Ms(heard, at));
                notes.Add($"{(ahead ? "ahead" : "plain")}: heard [{words}], the take ended {Ms(silent, heard):0} ms after the last word and the answer stood {Ms(heard, at):0} ms after that, {rig.Turns} turns{rig.Errors}");
            }
            // Claude thinks for 500 ms. With a head start that is over when the take ends; without one it begins there.
            var (with, without) = (after[true].DefaultIfEmpty(-1).Max(), after[false].DefaultIfEmpty(-1).Min());
            return (ok && after[true].Count == 2 && after[false].Count == 2 && with < 250 && without > 400,
                $"the answer stands {with:0} ms after the take with a head start and {without:0} ms without (Claude thinks 500); " + string.Join(" | ", notes));
        }
        finally { close(); }
    }

    [Limit(660)]
    public static Task<(bool Ok, string Note)> ASpokenYesLetsACommandRunOnce(string outDir) => Risky(outDir, "Yes.", true);

    [Limit(660)]
    public static Task<(bool Ok, string Note)> ASpokenNoLeavesItAlone(string outDir) => Risky(outDir, "No.", false);

    /// <summary>The question shows the exact command and waits. The owner answers with the talk key.</summary>
    private static async Task<(bool Ok, string Note)> Risky(string outDir, string answer, bool runs)
    {
        if (await NoSpeech()) return (false, "the speech model is not there");
        var file = Path.Combine(Path.GetTempPath(), $"cue-list-{Guid.NewGuid().ToString("N")[..8]}.txt");
        await File.WriteAllTextAsync(file, "");
        var command = $"Add-Content -LiteralPath '{file}' -Value 'once'";
        try
        {
            await using var rig = await Rig.StartAsync((turn, _) => turn == 1 ? [$"run \"{command}\""] : ["say \"It is on the list.\"", "done"], hears: true);
            var work = rig.Conductor.SubmitAsync("put once into the test list");
            var asked = await Rig.UntilAsync(() => rig.Stage.Asking, 15);
            await Task.Delay(900);
            Shoot(outDir, runs ? "whole-2-question" : "whole-2-question-no");
            var question = rig.Seen<Show>().LastOrDefault(s => s.What.Mode == Mode.Asking).What;
            var waited = !work.IsCompleted && new FileInfo(file).Length == 0;
            var tries = 0;
            long up = 0, closed = 0;
            // A single short word is the hardest thing to recognise. If nothing was heard the question stays, and the owner says it again.
            for (; tries < 3 && rig.Stage.Asking; tries++)
            {
                (_, up) = await rig.SayAsync(answer);
                if (await Rig.UntilAsync(() => !rig.Stage.Asking, 6)) closed = Now;
            }
            var over = await Over(work, 30);
            await Task.Delay(1200);
            Shoot(outDir, runs ? "whole-2-yes" : "whole-2-no");
            var ran = (await File.ReadAllLinesAsync(file)).Count(l => l == "once");
            var ok = asked && waited && question is { YesNo: true } && question.Detail == command && over && ran == (runs ? 1 : 0) && rig.Turns == (runs ? 2 : 1);
            return (ok, $"{(asked ? $"it asked \"{question?.Line}\"" : "IT DID NOT ASK")}{(question?.Detail == command ? " with the exact command" : $", and showed [{question?.Detail}] instead of [{command}]")}; {(waited ? "nothing ran before the answer" : "SOMETHING HAPPENED BEFORE THE ANSWER")}; "
                + $"\"{answer}\" said {tries} time(s), words shown while talking [{rig.Heard}], question gone {Ms(up, closed):0} ms after the key came up; {(over ? "" : "THE REQUEST DID NOT END; ")}the command ran {ran} time(s); {rig.Turns} turns; said: {string.Join(" / ", rig.Said)}{rig.Errors}");
        }
        finally { File.Delete(file); }
    }

    // ---- 3 and 4: scenes -------------------------------------------------------------------------------------------

    /// <summary>"Save this as check", "that's a wrap", "open my check scene": nothing but words, no question to Claude, and everything stands where it stood.</summary>
    public static async Task<(bool Ok, string Note)> ASceneIsSavedWrappedAndOpenedByWords(string outDir)
    {
        await using var rig = await Rig.StartAsync((_, _) => ["say \"Claude was asked.\"", "done"]);
        await using var set = await SceneChecks.Props.OpenAsync(outDir);
        if (set.Problem is { } why) return (false, why);
        // With Notepad in front "save this" could also mean the note.
        if (!await ScreenInputChecks.Front(set.Windows[0])) return (false, "Notepad did not come to the front");
        var before = set.Windows.Select(SceneChecks.Place).ToList();
        var times = new List<string>();
        var problems = new List<string>();
        async Task Do(string words)
        {
            var clock = Stopwatch.StartNew();
            if (!await Over(rig.Conductor.SubmitAsync(words), 60)) problems.Add($"\"{words}\" did not end");
            times.Add($"\"{words}\" {clock.ElapsedMilliseconds} ms");
        }

        await Do("save this as check");
        if (rig.Scenes.Get("Check") is not { } saved) return (false, $"no scene was saved; said: {string.Join(" / ", rig.Said)}; {rig.Turns} turns");
        if (set.Parts.Where(p => !saved.Items.Any(i => SceneItems.Same(i, p))).ToList() is { Count: > 0 } lost) problems.Add($"not saved: {string.Join(", ", lost.Select(SceneItems.Name))}");
        await Do("that's a wrap");
        await Task.Delay(700);
        Shoot(outDir, "whole-3-wrapped");
        if (set.Windows.Count(w => !StagingNative.IsIconic(w)) is > 0 and var up) problems.Add($"{up} windows are still up after the wrap");
        // Claude writes the note on where the owner stopped, after the wrap is done.
        await Rig.UntilAsync(() => rig.Scenes.Get("Check")?.LeftOff.StartsWith("You were checking", StringComparison.Ordinal) == true, 8);

        var asked = Now;
        var opening = Do("open my check scene");
        await Rig.UntilAsync(() => rig.Seen<TitleCard>(asked).Count > 0, 5);
        var card = rig.Seen<TitleCard>(asked).FirstOrDefault();
        await Task.Delay(600);
        Shoot(outDir, "whole-3-title-card");
        await opening;
        await Task.Delay(2500);
        Shoot(outDir, "whole-3-opened");
        if (card.What is null) problems.Add("no title card");
        else if (card.What.Name != "Check" || !card.What.LeftOff.Contains("checking the notes", StringComparison.Ordinal)) problems.Add($"the title card says \"{card.What.Name}\": \"{card.What.LeftOff}\"");
        for (var i = 0; i < set.Windows.Count; i++)
        {
            if (StagingNative.IsIconic(set.Windows[i])) problems.Add($"window {i + 1} did not come back");
            else if (SceneChecks.Off(SceneChecks.Place(set.Windows[i]), before[i]) is > 0.02 and var off) problems.Add($"window {i + 1} is {off:P1} off its place");
        }
        if (rig.Turns > 0) problems.Add($"Claude was asked {rig.Turns} times");
        return (problems.Count == 0, $"{string.Join("; ", problems.DefaultIfEmpty("all windows are back in their places"))}; {saved.Items.Count} windows saved; {string.Join(", ", times)}; card after {Ms(asked, card.At):0} ms: \"{card.What?.LeftOff}\"{rig.Errors}");
    }

    /// <summary>"Set me up for ...": Claude puts a note, a folder and a page on the stage line by line, and raises the curtain.</summary>
    public static async Task<(bool Ok, string Note)> SetMeUpBuildsANewScene(string outDir)
    {
        using var site = new SceneChecks.Site();
        string[] lines = [];
        await using var rig = await Rig.StartAsync((turn, _) => turn == 1 ? lines : ["done"]);
        await using var set = await SceneChecks.Props.OpenAsync(outDir, open: false);
        string file = set.Parts[0].What, folder = set.Parts[1].What;
        lines = ["stage \"Lisbon trip\"", $"place left file \"{file}\"", $"place topright file \"{folder}\"", $"place bottomright url \"{site.Url("lisbon")}\"", "curtain \"Your Lisbon trip is up.\"", "done"];
        var asked = Now;
        var work = rig.Conductor.SubmitAsync("set me up to plan the lisbon trip");
        await Rig.UntilAsync(() => rig.Seen<TitleCard>(asked).Count > 0, 15);
        var card = rig.Seen<TitleCard>(asked).FirstOrDefault();
        await Task.Delay(500);
        Shoot(outDir, "whole-4-title-card");
        var over = await Over(work, 60);
        var took = Ms(asked, Now);
        Box? Where(string title) => Desk.Windows().FirstOrDefault(w => !set.Before.Contains(w.Handle) && !w.Minimized && w.Title.Contains(title, StringComparison.Ordinal)) is { } w ? SceneChecks.Place(w.Handle) : null;
        // A browser that starts cold here can be later than the scene waits. Cue says so, and still puts it in its place.
        await Rig.UntilAsync(() => Where("Cue page lisbon") is not null, 12);
        await Task.Delay(2500);
        Shoot(outDir, "whole-4-set-up");

        var problems = new List<string>();
        if (!over) problems.Add("it did not end");
        if (card.What?.Name != "Lisbon trip") problems.Add($"title card: {card.What?.Name ?? "none"}");
        foreach (var (title, want) in new[] { ("Cue check notes", new Box(0, 0, 0.5, 1)), ("Cue figures, final", new Box(0.5, 0, 0.5, 0.5)), ("Cue page lisbon", new Box(0.5, 0.5, 0.5, 0.5)) })
        {
            // Windows of a scene stand a little apart, so a few percent are right.
            if (Where(title) is not { } at) problems.Add($"{title} is not there");
            else if (SceneChecks.Off(at, want) is > 0.05 and var off) problems.Add($"{title} is {off:P1} off its slot, at {at.X:0.00} {at.Y:0.00} {at.W:0.00} {at.H:0.00}");
        }
        if (rig.Scenes.Get("Lisbon trip") is not { Items.Count: 3 }) problems.Add($"saved: {rig.Scenes.Get("Lisbon trip")?.Items.Count.ToString() ?? "nothing"}");
        if (!rig.Said.Any(s => s.StartsWith("Your Lisbon trip is up", StringComparison.Ordinal))) problems.Add("said: " + string.Join(" / ", rig.Said));
        return (problems.Count == 0, $"{string.Join("; ", problems.DefaultIfEmpty("three windows in their slots, saved, and said so"))}; \"{rig.Said.LastOrDefault()}\"; {took:0} ms in all, card after {Ms(asked, card.At):0} ms; {rig.Turns} turns{rig.Errors}");
    }

    // ---- 5: a form -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A form on a page from a web server on this PC: the fields, the tick box and the drop-down list in the first turn, its entry and the
    /// button in the second. The server and the page it answers with say what arrived.
    /// </summary>
    public static async Task<(bool Ok, string Note)> AFormIsFilledInAndSent(string outDir)
    {
        using var site = new FormSite();
        Rig? it = null;
        await using var rig = await Rig.StartAsync((turn, prompt) =>
        {
            int N(string label) => it!.Number(label);
            if (turn == 1) return [$"type {N("Full name")} \"Ada Lovelace\"", $"type {N("City")} \"Lisbon\"", $"click {N("Keep me posted")} \"Keep me posted\"", $"click {N("Size")} \"Size\"", "look"];
            // The list of a drop-down is there only while it is open.
            if (prompt.Contains(" Large", StringComparison.Ordinal) && site.Got is null && turn < 6) return [$"click {N("Large")} \"Large\"", $"click {N("Register")} \"Register\"", "done"];
            return site.Got is null && turn < 6 ? [$"click {N("Register")} \"Register\"", "done"] : ["done"];
        });
        it = rig;
        var start = $"<!doctype html><title>Cue test page</title><meta http-equiv=\"refresh\" content=\"0;url={site.Address}\">";
        return await ScreenInputChecks.WithEdge(outDir, async (hwnd, _) =>
        {
            var clock = Stopwatch.StartNew();
            var over = await Over(rig.Conductor.SubmitAsync("fill in this form: Ada Lovelace from Lisbon, size large, keep me posted, and register me"), 60);
            var took = clock.ElapsedMilliseconds;
            await Rig.UntilAsync(() => ScreenInputChecks.TitleOf(hwnd).Contains("Registered", StringComparison.Ordinal), 5);
            await Task.Delay(300);
            Shoot(outDir, "whole-5-form-sent");
            var page = (await rig.Eyes.LookAsync(true, default)).Text ?? "";
            const string want = "name=Ada Lovelace; city=Lisbon; posted=yes; size=Large";
            var good = over && site.Got == want && page.Contains(want, StringComparison.Ordinal);
            return (good, $"the server got [{site.Got ?? "nothing"}], the page says {(page.Contains(want, StringComparison.Ordinal) ? "the same" : $"[{page.ReplaceLineEndings(" / ")}]")}; {took} ms, {rig.Turns} turns; trail: {string.Join(", ", rig.Seen<Show>().LastOrDefault(s => s.What.Trail.Count > 0).What?.Trail ?? [])}; said: {string.Join(" / ", rig.Said)}{rig.Errors}");
        }, start, "Register");
    }

    /// <summary>One form, and a page that repeats what was sent. Its title is the one <see cref="ScreenInputChecks.WithEdge"/> waits for.</summary>
    private sealed class FormSite : IDisposable
    {
        private const string Form = """
            <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Cue test page, all of it</title><style>body{font:20px "Segoe UI",sans-serif;margin:24px} p{margin:14px 0} input,select,button{font:inherit}</style></head><body><h1>Reading group</h1>
            <form action="/sent" method="get"><p><label>Full name <input name="name" autocomplete="off"></label></p><p><label>City <input name="city" value="Old town" autocomplete="off"></label></p>
            <p><label><input type="checkbox" name="posted" value="yes"> Keep me posted</label></p>
            <p><select name="size" aria-label="Size"><option>Small</option><option>Medium</option><option>Large</option></select></p><p><button>Register</button></p></form></body></html>
            """;
        private readonly HttpListener listener = new();
        private volatile string? got;

        public FormSite()
        {
            int port;
            using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
            Address = $"http://localhost:{port}/form";
            listener.Prefixes.Add($"http://localhost:{port}/");
            listener.Start();
            _ = Task.Run(ServeAsync);
        }

        public string Address { get; }
        public string? Got => got;

        private async Task ServeAsync()
        {
            while (listener.IsListening)
            {
                try
                {
                    var c = await listener.GetContextAsync();
                    var path = c.Request.Url!.AbsolutePath;
                    var html = Form;
                    if (path == "/sent")
                    {
                        var q = c.Request.QueryString;
                        got = $"name={q["name"]}; city={q["city"]}; posted={q["posted"] ?? "no"}; size={q["size"]}";
                        html = $"<!doctype html><meta charset=\"utf-8\"><title>Registered</title><body style=\"font:24px Segoe UI;margin:24px\"><p>{WebUtility.HtmlEncode(got)}</p>";
                    }
                    c.Response.StatusCode = path is "/form" or "/sent" ? 200 : 404;
                    c.Response.ContentType = "text/html; charset=utf-8";
                    await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(html));
                    c.Response.Close();
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
            }
        }

        public void Dispose() => listener.Close();
    }

    /// <summary>A short answer first, and then ten seconds until its long half is written: the answer stays on the stage until then, and the request goes on.</summary>
    public static async Task<(bool Ok, string Note)> ALongCardIsWaitedFor(string outDir)
    {
        await using var rig = await Rig.StartAsync((_, _) => ["say \"It moves heat instead of making it.\"", "card", "**How it works**", .. Enumerable.Range(1, 12).Select(i => $"{i}. The pump takes a little warmth from the air outside and gives it to the house."), "end card", "done"]);
        rig.PieceMs = 100;
        var asked = Now;
        var work = rig.Conductor.SubmitAsync("explain how a heat pump works");
        var said = await Rig.UntilAsync(() => rig.Seen<Show>(asked).Any(s => s.What.Mode == Mode.Answer), 10) ? Now : 0;
        var dark = 0;
        for (var clock = Stopwatch.StartNew(); !work.IsCompleted && clock.Elapsed.TotalSeconds < 40; await Task.Delay(100)) if (!rig.Stage.Visible && Ms(said, Now) > 300) dark++;
        var took = Ms(said, Now);
        await Task.Delay(600);
        Shoot(outDir, "whole-5-long-card");
        var last = rig.Seen<Show>(asked).LastOrDefault().What;
        return (said != 0 && work.IsCompleted && dark == 0 && last is { Mode: Mode.Answer, Card.Length: > 500 } && took > 5000,
            $"the card came {took:0} ms after the first line, the stage was {(dark == 0 ? "lit all the time" : $"DARK {dark} times")}; at the end: {last?.Mode} \"{last?.Line}\" with {last?.Card.Length} letters more{rig.Errors}");
    }

    // ---- 6 and 7: the keyboard and the mouse of the owner ----------------------------------------------------------

    /// <summary>Ctrl+Alt+Space, words, Enter: the request runs in the app that was in front before the box.</summary>
    public static async Task<(bool Ok, string Note)> TheTypedBoxWorksInTheAppBelow(string outDir)
    {
        const string line = "The lamps are on.", words = "add a line about the lamps";
        await using var rig = await Rig.StartAsync((_, _) => ["write", line, "end write", "say \"It is in your note.\"", "done"]);
        return await ScreenInputChecks.WithNotepad(outDir, "Things to do", async (hwnd, _) =>
        {
            var pressed = Now;
            await Rig.PressAsync(30, Rig.Ctrl, Rig.Alt, Rig.Space);
            var opened = await Rig.UntilAsync(() => GetForegroundWindow() == rig.Stage.Handle, 5);
            var open = Now;
            await Task.Delay(200);
            await Rig.TypeAsync(words);
            await Task.Delay(300);
            Shoot(outDir, "whole-6-typed-box");
            var enter = Now;
            await Rig.PressAsync(30, Rig.Enter);
            var there = await Rig.UntilAsync(() => ScreenInputChecks.TextOf(hwnd).Contains(line), 15);
            var done = Now;
            await Rig.UntilAsync(() => !rig.Conductor.Busy, 5);
            await Task.Delay(300);
            Shoot(outDir, "whole-6-done");
            var said = rig.Began(pressed).FirstOrDefault().Words;
            var text = ScreenInputChecks.TextOf(hwnd);
            var front = GetForegroundWindow() == hwnd;
            var told = rig.LastPrompt.Contains("app: Notepad", StringComparison.Ordinal);
            // Nothing of what was typed into the box may land in the app below.
            var clean = !text.Contains("lamps", StringComparison.Ordinal) || text.Replace(line, "", StringComparison.Ordinal).Trim() == "Things to do";
            return (opened && there && said == words && front && told && clean, $"the box {(opened ? $"had the cursor after {Ms(pressed, open):0} ms" : "DID NOT OPEN")}; the request was [{said}]; Enter to text {Ms(enter, done):0} ms; Claude was told {(told ? "of Notepad" : "of another app")}; "
                + $"{(there ? "the line is there" : "THE LINE IS MISSING")}, Notepad {(front ? "is" : "IS NOT")} in front again{(clean ? "" : ", AND HAS TEXT THAT WAS MEANT FOR THE BOX")}: {text.ReplaceLineEndings(" / ")}{rig.Errors}");
        });
    }

    /// <summary>Cue types a hundred lines. The owner clicks into the text after a moment: Cue says that it stopped, and not one more letter comes.</summary>
    public static async Task<(bool Ok, string Note)> AClickOfTheOwnerStopsTheTyping(string outDir)
    {
        const int rows = 100;
        await using var rig = await Rig.StartAsync((_, _) => [.. Enumerable.Range(1, rows).Select(i => $"type \"Row {i} of the list.\\n\""), "say \"All rows are in.\"", "done"]);
        return await ScreenInputChecks.WithNotepad(outDir, "", async (hwnd, _) =>
        {
            var work = rig.Conductor.SubmitAsync("make the list of rows");
            var typing = await Rig.UntilAsync(() => ScreenInputChecks.TextOf(hwnd).Contains("Row 3 ", StringComparison.Ordinal), 15);
            GetWindowRect(hwnd, out var r);
            int x = r.Left + (r.Right - r.Left) / 2, y = r.Top + 130;
            var mine = GetAncestor(WindowFromPoint(new() { X = x, Y = y }), 2) == hwnd;
            var click = Now;
            Rig.Click(x, y);
            var over = await Over(work, 10);
            var stopped = Now;
            await Task.Delay(250);
            Shoot(outDir, "whole-7-took-over");
            var first = ScreenInputChecks.TextOf(hwnd);
            await Task.Delay(2500);
            var later = ScreenInputChecks.TextOf(hwnd);
            var count = later.Split('\n').Count(l => l.StartsWith("Row ", StringComparison.Ordinal));
            var said = rig.Seen<Show>(click).Any(s => s.What.Line == Conductor.TookOverLine);
            return (typing && mine && over && said && first == later && count is >= 3 and < rows, $"{(typing ? "it was typing" : "IT DID NOT TYPE")}; {(mine ? "" : "THE CLICK WAS NOT IN NOTEPAD; ")}{(over ? $"stopped {Ms(click, stopped):0} ms after the click" : "IT DID NOT STOP")}, {count} of {rows} rows, "
                + $"{(first == later ? "nothing came after that" : $"{later.Length - first.Length} MORE CHARACTERS CAME AFTER THAT")}; it said: {rig.Said.LastOrDefault()}{rig.Errors}");
        });
    }

    /// <summary>
    /// The stop button on the overlay, while Cue thinks. The overlay lets clicks through, so the hook has to see this one: Cue stops,
    /// and the app below never hears of the click, nor of the second half of a double click. A moment later the place is the app's again.
    /// </summary>
    public static async Task<(bool Ok, string Note)> TheStopButtonStopsAndNothingElse(string outDir)
    {
        await using var rig = await Rig.StartAsync((_, _) => ["card", .. Enumerable.Range(1, 40).Select(i => $"{i}. A line that nobody waits for."), "end card", "done"]);
        rig.PieceMs = 200;
        var ui = rig.Stage.View.Dispatcher;
        var clicks = 0;
        var below = await ui.InvokeAsync(() =>
        {
            var w = new System.Windows.Window { WindowStyle = System.Windows.WindowStyle.None, Left = 0, Top = 0, Width = 1200, Height = 500, Title = "The app below", Background = System.Windows.Media.Brushes.White };
            w.PreviewMouseDown += (_, _) => clicks++;
            w.Show(); w.Activate();
            return w;
        });
        try
        {
            await Task.Delay(400);
            var asked = Now;
            var work = rig.Conductor.SubmitAsync("write a long list");
            UiNative.RECT at = default;
            var there = await Rig.UntilAsync(() => { at = rig.Stage.StopNow; return at.Width > 0 && Ms(asked, Now) > 700; }, 10);
            // The owner aims at what stands still.
            for (int i = 0, still = 0; i < 60 && still < 6; i++) { var last = at; await Task.Delay(50); at = rig.Stage.StopNow; still = at.Equals(last) ? still + 1 : 0; }
            Shoot(outDir, "whole-7-stop-button");
            int x = (at.Left + at.Right) / 2, y = (at.Top + at.Bottom) / 2;
            // A click of Cue's own at the same place belongs to the app below.
            await Task.Run(() => Cue.App.Input.Sender.Click(x, y, 1, false));
            await Task.Delay(300);
            var own = clicks;
            var goesOn = !work.IsCompleted;
            // The owner's hand comes to the button, and stays there.
            System.Windows.Forms.Cursor.Position = new(x, y + 40);
            await Task.Delay(60);
            System.Windows.Forms.Cursor.Position = new(x, y);
            await Task.Delay(60);
            var click = Now;
            Rig.Click(x, y);
            await Task.Delay(120);
            Rig.Click(x, y);
            var over = await Over(work, 10);
            var stopped = Now;
            await Task.Delay(500);
            var leaked = clicks - own;
            var said = rig.Seen<Show>(click).Any(s => s.What.Line == "Stopped.");
            // The hand is still on the mouse. "Stopped." does not wait for it, and is no wall in front of the app either.
            await Task.Delay(1200);
            var wall = GetAncestor(WindowFromPoint(new() { X = x, Y = y }), 2) == rig.Stage.Handle;
            UiNative.GetCursorPos(out var hand);
            var after = $"pointer {hand.X}, {hand.Y}, {await ui.InvokeAsync(() => $"{rig.Stage.View.Act?.GetType().Name} {rig.Stage.View.Panel}")}, {rig.Seen<Show>().Last().What.Mode}";
            Rig.Click(x, y);
            await Task.Delay(400);
            var later = clicks - own - leaked;
            return (there && own == 1 && goesOn && over && said && leaked == 0 && !wall && later == 1,
                $"{(there ? $"the button is at {x}, {y}" : "NO STOP BUTTON")}; Cue's own click there {(own == 1 && goesOn ? "went to the app below" : $"WAS LOST ({own}, {goesOn})")}; the owner's {(over ? $"stopped it after {Ms(click, stopped):0} ms" : "DID NOT STOP IT")}{(said ? "" : ", WITHOUT A WORD")}, the app below got {leaked} of it and {later} of 1 a moment later{(wall ? $", BECAUSE THE OVERLAY STOOD THERE ({after})" : "")}{rig.Errors}");
        }
        finally { await ui.InvokeAsync(below.Close); }
    }

    /// <summary>"Pause" in the menu: the talk key is an ordinary key until the owner goes on. Without a speech model the key brings up a sentence that says so.</summary>
    public static async Task<(bool Ok, string Note)> PausedMeansTheKeyDoesNothing(string outDir)
    {
        await using var rig = await Rig.StartAsync((_, _) => ["done"]);
        async Task<int> Press()
        {
            var from = Now;
            await Rig.PressAsync(500, Rig.RightCtrl);
            await Task.Delay(500);
            return rig.Seen<Show>(from).Count(s => s.What.Mode != Mode.Hidden);
        }
        var before = await Press();
        await rig.PauseAsync(true);
        await Task.Delay(300);
        var paused = await Press();
        await rig.PauseAsync(false);
        await Task.Delay(300);
        var after = await Press();
        return (before > 0 && paused == 0 && after > 0, $"the key brought up {before} thing(s) before, {paused} while paused, {after} afterwards");
    }

    // ---- words that need no Claude, on a real page ------------------------------------------------------------------

    /// <summary>Remembers what the numbers were told to show, and passes everything on.</summary>
    private sealed class SeenNumbers(INumbers real) : INumbers
    {
        public IReadOnlyList<NumberMark> Marks { get; private set; } = [];
        public int Shows, Hides;
        public IReadOnlyList<Display> Displays => real.Displays;
        public IReadOnlyList<Box> Over(ScreenState seen) => real.Over(seen);
        public void Show(IReadOnlyList<NumberMark> marks, ScreenState seen) { Marks = marks; Interlocked.Increment(ref Shows); real.Show(marks, seen); }
        public void Hide() { Interlocked.Increment(ref Hides); real.Hide(); }
        public event Action? Lost { add => real.Lost += value; remove => real.Lost -= value; }
    }

    /// <summary>
    /// A real page in Edge, the whole of Cue, and a Claude that must never be asked: "click Press me" and "check Send news" are done by their names,
    /// "show numbers" puts a number on every control, the number of the box unticks it, the numbers come back, and "hide numbers" puts them away.
    /// </summary>
    [Limit(240)]
    public static Task<(bool Ok, string Note)> NamesAndNumbersNeedNoClaude(string outDir) => ScreenInputChecks.WithEdge(outDir, async (hwnd, _) =>
    {
        await using var rig = await Rig.StartAsync((_, _) => ["say \"Claude was asked.\"", "done"]);
        var numbers = new SeenNumbers(rig.Conductor.Numbers!);
        rig.Conductor.Numbers = numbers;
        var problems = new List<string>();
        async Task<double> Say(string words) { var from = Now; if (!await Over(rig.Conductor.SubmitAsync(words), 15)) problems.Add($"\"{words}\" did not end"); return Ms(from, Now); }
        async Task<bool?> Ticked() => (await ScreenInputChecks.Eyes.LookAsync(false, default)).Controls.FirstOrDefault(c => c.Role == "checkbox" && c.Label.StartsWith("Send news", StringComparison.Ordinal))?.On;

        var click = await Say("click Press me");
        if (!await Rig.UntilAsync(() => ScreenInputChecks.TitleOf(hwnd).Contains("clicked", StringComparison.Ordinal), 5)) problems.Add("the button was not pressed: " + ScreenInputChecks.TitleOf(hwnd));
        var check = await Say("check Send news");
        if (!await Rig.UntilAsync(() => Ticked().GetAwaiter().GetResult() == true, 5)) problems.Add("the box was not ticked");

        var show = await Say("show numbers");
        if (!await Rig.UntilAsync(() => numbers.Marks.Count > 0, 5)) problems.Add("no numbers came up");
        await Task.Delay(600);
        Shoot(outDir, "whole-numbers-up");
        var box = numbers.Marks.FirstOrDefault(m => m.Control.Role == "checkbox" && m.Control.Label.StartsWith("Send news", StringComparison.Ordinal));
        var shows = numbers.Shows;
        var press = -1.0;
        if (box is null) problems.Add($"the box has no number among {numbers.Marks.Count}");
        else
        {
            press = await Say(box.N.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!await Rig.UntilAsync(() => Ticked().GetAwaiter().GetResult() == false, 5)) problems.Add($"number {box.N} did not untick the box");
            if (!await Rig.UntilAsync(() => numbers.Shows > shows, 6)) problems.Add("the numbers did not come back after the press");
            await Task.Delay(600);
            Shoot(outDir, "whole-numbers-back");
        }
        var hides = numbers.Hides;
        await Say("hide numbers");
        if (!await Rig.UntilAsync(() => numbers.Hides > hides, 3)) problems.Add("the numbers did not go away");
        if (rig.Turns != 0) problems.Add($"Claude was asked {rig.Turns} times");
        return (problems.Count == 0, $"{string.Join("; ", problems.DefaultIfEmpty("pressed, ticked, numbered, unticked by its number, numbered again and put away"))}; "
            + $"\"click Press me\" {click:0} ms, \"check Send news\" {check:0} ms, \"show numbers\" {show:0} ms for {numbers.Marks.Count} numbers, the number {press:0} ms; {rig.Turns} turns{rig.Errors}");
    });

    // ---- 8: a timer ------------------------------------------------------------------------------------------------

    /// <summary>"Set a timer for three seconds": set without Claude, and three seconds later a toast.</summary>
    public static async Task<(bool Ok, string Note)> ATimerRings(string outDir)
    {
        await using var rig = await Rig.StartAsync((_, _) => ["say \"Claude was asked.\"", "done"]);
        var asked = Now;
        var over = await Over(rig.Conductor.SubmitAsync("set a timer for three seconds"), 10);
        var set = Now;
        var running = rig.Conductor.Timers.All.Count;
        var rang = await Rig.UntilAsync(() => rig.Seen<(string Title, string Text)>(asked).Count > 0, 10);
        await Task.Delay(500);
        Shoot(outDir, "whole-8-timer");
        var up = await rig.Stage.View.Dispatcher.InvokeAsync(() => rig.Stage.View.NoteUp).Task.WaitAsync(TimeSpan.FromSeconds(5));
        var toast = rig.Seen<(string Title, string Text)>(asked).FirstOrDefault();
        var after = Ms(set, toast.At);
        return (over && running == 1 && rang && up && after is > 2500 and < 4500 && rig.Turns == 0 && rig.Conductor.Timers.All.Count == 0,
            $"set in {Ms(asked, set):0} ms, {(rang ? $"rang {after:0} ms later: \"{toast.What.Title}: {toast.What.Text}\"" : "IT DID NOT RING")}, {(up ? "the toast is up" : "NO TOAST IS SEEN")}; {rig.Turns} turns; said: {string.Join(" / ", rig.Said)}{rig.Errors}");
    }

    // ---- 9: a long day ---------------------------------------------------------------------------------------------

    /// <summary>Forty requests one after another: spoken ones, plain commands, writing, and reading what is on the screen. Nothing may grow.</summary>
    [Limit(660)]
    public static async Task<(bool Ok, string Note)> FortyRequestsInARow(string outDir)
    {
        if (await NoSpeech()) return (false, "the speech model is not there");
        await using var rig = await Rig.StartAsync((_, prompt) => (prompt.Contains("REQUEST: add", StringComparison.Ordinal), prompt.Contains("Go on with the REQUEST", StringComparison.Ordinal)) switch
        {
            (true, false) => ["write", "One more line.", "end write", "done"], (true, true) => ["done"], (false, false) => ["read"], _ => ["say \"It is a list.\"", "done"],
        }, hears: true);
        return await ScreenInputChecks.WithNotepad(outDir, "Things to do", async (hwnd, _) =>
        {
            const int most = 40, warm = 8;
            var times = new List<(int Kind, double Ms)>();
            var late = 0;
            var why = "";
            async Task<(double Mb, double Heap, int Handles, int Threads)> Weigh()
            {
                await Task.Delay(1500);
                for (var i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
                using var me = Process.GetCurrentProcess();
                return (me.PrivateMemorySize64 / 1e6, GC.GetTotalMemory(false) / 1e6, me.HandleCount, me.Threads.Count);
            }
            async Task One(int i)
            {
                var kind = i % 4;
                var from = Now;
                if (kind == 3)
                {
                    // From the key coming up: how long somebody talks is not Cue's time.
                    from = (await rig.SayAsync("What time is it?")).Up;
                    if (!await Rig.UntilAsync(() => rig.Began(from).Count > 0 && !rig.Conductor.Busy, 15)) { late++; why += $"; request {i}: {(rig.Began(from).Count > 0 ? "began" : "never began")}, {(rig.Conductor.Busy ? "still busy" : "not busy")}"; }
                }
                else if (!await Over(rig.Conductor.SubmitAsync(kind switch { 0 => "add one more line to it", 1 => "what is twelve times nine", _ => "tell me what is written here" }), 20)) late++;
                times.Add((kind, Ms(from, Now)));
            }
            for (var i = 0; i < warm; i++) await One(i);
            times.Clear();
            var start = await Weigh();
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < most / 2; i++) await One(i);
            var half = await Weigh();
            for (var i = most / 2; i < most; i++) await One(i);
            var all = clock.Elapsed.TotalSeconds;
            var end = await Weigh();
            Shoot(outDir, "whole-9-forty");
            static double Middle(IEnumerable<double> x) => x.Order().ToList() is { Count: > 0 } l ? l[l.Count / 2] : 0;
            string[] kinds = ["write", "plain", "read and say", "spoken"];
            var slower = new List<string>();
            var per = kinds.Select((name, k) =>
            {
                var mine = times.Where(t => t.Kind == k).Select(t => t.Ms).ToList();
                double first = Middle(mine.Take(mine.Count / 2)), last = Middle(mine.Skip(mine.Count / 2));
                if (last > first * 1.5 + 250) slower.Add(name);
                return $"{name} {first:0} then {last:0} ms (most {mine.Max():0})";
            }).ToList();
            var lines = ScreenInputChecks.TextOf(hwnd).Split("One more line.").Length - 1;
            // The recogniser and the pool of threads still settle in the first half; what counts is that the second half adds next to nothing.
            var grew = end.Mb - start.Mb > 80 || end.Mb - half.Mb > 40 || end.Handles - half.Handles > 60 || end.Threads - half.Threads > 12;
            return (!grew && slower.Count == 0 && late == 0 && lines == (warm + most) / 4,
                $"{all:0} s; memory {start.Mb:0}, {half.Mb:0}, {end.Mb:0} MB; .NET heap {start.Heap:0.0}, {half.Heap:0.0}, {end.Heap:0.0} MB; handles {start.Handles}, {half.Handles}, {end.Handles}; threads {start.Threads}, {half.Threads}, {end.Threads}; {string.Join(", ", per)}; "
                + $"{late} did not end in time{why}; {lines} of {(warm + most) / 4} lines written{(grew ? "; IT GREW" : "")}{(slower.Count > 0 ? "; SLOWER: " + string.Join(", ", slower) : "")}{rig.Errors}");
        });
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point at);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
}

/// <summary>Seconds a check may take, when that is not the usual two minutes.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class LimitAttribute(int seconds) : Attribute { public int Seconds => seconds; }
