using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cue.App.Pc;
using Cue.App.Staging;
using Cue.Core;
using Cue.Core.Claude;
using Desk = Cue.App.Staging.Desk;

namespace Cue.WindowsCheck;

/// <summary>
/// A list that goes into a form, record by record, with the real Claude on a real desktop. What the server got is compared with the
/// list, field by field. These cost money and need somebody's signed-in Claude Code, so they only run where CUE_LIVE is 1.
///
/// It is somebody's own PC: as soon as a window that is not one of the check's own comes to the front, the request is stopped, and
/// only pages of this check are closed. Beside the results lie, for each run: what went to Claude and what came back, the stage
/// with times, what the server got, and a picture of the end. The first two name the windows that were open: they are not for sharing.
/// </summary>
public static class LiveChecks
{
    private const string Words = "put everyone on this list into the new hire form", InTheNextTab = Words + " in the next tab";

    [Limit(1500)] public static Task<(bool Ok, string Note)> FiveInDia(string outDir) => Browser(outDir, "dia-5", 5, dia: true);
    [Limit(1500)] public static Task<(bool Ok, string Note)> TwelveInDia(string outDir) => Browser(outDir, "dia-12", 12, dia: true);
    [Limit(1500)] public static Task<(bool Ok, string Note)> FiveInEdge(string outDir) => Browser(outDir, "edge-5", 5, dia: false);
    [Limit(1500)] public static Task<(bool Ok, string Note)> TwelveInEdge(string outDir) => Browser(outDir, "edge-12", 12, dia: false);
    /// <summary>More than 40 turns, 250 steps and six minutes have room for.</summary>
    [Limit(2700)] public static Task<(bool Ok, string Note)> ThirtyInEdge(string outDir) => Browser(outDir, "edge-30", 30, dia: false);
    [Limit(2700)] public static Task<(bool Ok, string Note)> ThirtyInDia(string outDir) => Browser(outDir, "dia-30", 30, dia: true);

    /// <summary>The list in a workbook, the form in the browser behind it.</summary>
    [Limit(1500)]
    public static async Task<(bool Ok, string Note)> TwelveFromExcel(string outDir)
    {
        if (Off is { } off) return off;
        if (Installed("excel.exe") is not { } excel) return (true, "NOT CHECKED: Excel is not installed");
        using var site = new PeopleSite(12, Path.Combine(outDir, "live-excel-12.server.jsonl"));
        await using var browser = new Pages(outDir);
        if (await browser.OpenAsync(false, [site.Form]) is { } why) return (false, why);
        var file = Path.Combine(outDir, $"Team roster {DateTime.Now:HHmmss}.xlsx");
        Workbook(file, site.Wanted);
        var before = Desk.Windows().Select(w => w.Handle).ToHashSet();
        var others = Process.GetProcessesByName("EXCEL").Select(p => p.Id).ToHashSet();
        // A process of its own, so that ending it cannot take a workbook of the owner with it.
        using var started = Process.Start(new ProcessStartInfo(excel) { UseShellExecute = false, ArgumentList = { "/x", file } })!;
        nint sheet = 0;
        try
        {
            await Rig.UntilAsync(() => (sheet = Desk.Windows().FirstOrDefault(w => !before.Contains(w.Handle) && w.Title.Contains("Team roster", StringComparison.Ordinal))?.Handle ?? 0) != 0, 60);
            if (sheet == 0) return (false, "Excel did not open the workbook");
            await Task.Delay(2500);
            return await RunAsync(outDir, "excel-12", Words, site, [browser.Window, sheet], sheet);
        }
        finally
        {
            _ = StagingNative.GetWindowThreadProcessId(sheet, out var pid);
            foreach (var mine in new[] { started.Id, pid }.Distinct().Where(p => p != 0 && !others.Contains(p))) End(mine);
            await Task.Delay(500);
            Remove(() => File.Delete(file));
        }
    }

    // ---- one run ---------------------------------------------------------------------------------------------------

    private static (bool, string)? Off => Environment.GetEnvironmentVariable("CUE_LIVE") == "1" ? null : (true, "NOT CHECKED: needs a signed-in Claude; set CUE_LIVE=1");

    /// <summary>The list on the first tab of a new window, the form on the second.</summary>
    private static async Task<(bool Ok, string Note)> Browser(string outDir, string name, int count, bool dia)
    {
        if (Off is { } off) return off;
        using var site = new PeopleSite(count, Path.Combine(outDir, $"live-{name}.server.jsonl"));
        await using var browser = new Pages(outDir);
        if (await browser.OpenAsync(dia, [site.List, site.Form]) is { } why) return (false, why);
        // Which tab is in front after the start is up to the browser.
        for (var i = 0; i < 3 && !ScreenInputChecks.TitleOf(browser.Window).Contains(PeopleSite.ListShown, StringComparison.Ordinal); i++)
        {
            if (!await ScreenInputChecks.Front(browser.Window)) return (false, "the browser did not come to the front");
            await Rig.PressAsync(30, Rig.Ctrl, 0x09);
            await Task.Delay(700);
        }
        if (!ScreenInputChecks.TitleOf(browser.Window).Contains(PeopleSite.ListShown, StringComparison.Ordinal)) return (false, $"the list is not on a tab in front but [{ScreenInputChecks.TitleOf(browser.Window)}]");
        return await RunAsync(outDir, name, InTheNextTab, site, [browser.Window], browser.Window);
    }

    private static async Task<(bool Ok, string Note)> RunAsync(string outDir, string name, string words, PeopleSite site, nint[] mine, nint front)
    {
        var log = new ConcurrentQueue<string>();
        var sink = Log.Sink;
        Log.Sink = line => { sink?.Invoke(line); log.Enqueue(line); };
        var tapes = new ConcurrentQueue<Tape>();
        try
        {
            await using var rig = await Rig.StartLiveAsync(spec =>
            {
                var tape = new Tape(RealChild.Start(spec), Path.Combine(outDir, $"live-{name}.{spec.Lane}-{tapes.Count + 1}"));
                tapes.Enqueue(tape);
                return tape;
            });
            if (!await ScreenInputChecks.Front(front)) return (false, "the list did not come to the front");
            await Task.Delay(500);

            // Handed over where the typing box hands it over (CueApp: Submitted). Real key presses for the words would land in a window of
            // the owner if one came to the front just then, and that the box works has a check of its own.
            var clock = Stopwatch.StartNew();
            var began = Stopwatch.GetTimestamp();
            var work = rig.Conductor.SubmitAsync(words);
            string stopped = "", question = "";
            var strange = 0;
            while (!work.IsCompleted)
            {
                await Task.Delay(30);
                if (stopped.Length == 0)
                {
                    var now = StagingNative.GetForegroundWindow();
                    // Nothing is in front for a moment while windows change places.
                    strange = now == 0 || now == rig.Stage.Handle || mine.Contains(now) || mine.Contains(PcNative.GetAncestor(now, PcNative.GA_ROOTOWNER)) ? 0 : strange + 1;
                    if (strange >= 2) stopped = $"another window came to the front: [{ScreenInputChecks.TitleOf(now)}]";
                    else if (rig.Stage.Asking)
                    {
                        var asked = rig.Seen<Show>().LastOrDefault(s => s.What.Mode == Mode.Asking).What;
                        stopped = question = $"it asked \"{asked?.Line}\" [{asked?.Detail}]";
                    }
                    else if (clock.Elapsed > TimeSpan.FromSeconds(site.Wanted.Count > 15 ? 2400 : 1200)) stopped = "it took longer than the check waits";
                    if (stopped.Length > 0) rig.Conductor.Cancel();
                }
                else if (clock.Elapsed.TotalSeconds > 2500) break;
            }
            var took = clock.Elapsed.TotalSeconds;
            // The last lines of Claude are read after the end, and the use is counted then.
            await Task.Delay(1500);
            Program.Shoot(Path.Combine(outDir, $"live-{name}.png"));

            var shows = rig.Seen<Show>(began);
            await File.WriteAllLinesAsync(Path.Combine(outDir, $"live-{name}.stage.txt"),
                shows.Select(s => $"{Stopwatch.GetElapsedTime(began, s.At).TotalSeconds,7:0.00} {s.What.Mode,-9} {s.What.Tier,-6} {s.What.Line}{(s.What.Detail.Length > 0 ? $" [{s.What.Detail}]" : "")}"));
            var (right, wrong) = Compare(site);
            var end = log.LastOrDefault(l => Regex.IsMatch(l, @"\brun\b.*\d+ turns; \d+ steps")) ?? "no line about the run in the log";
            var hands = log.Select(l => Regex.Match(l, @"(\w+) (done|missed) in (\d+) ms")).Where(m => m.Success)
                .GroupBy(m => m.Groups[1].Value).Select(g => (g.Key, Times: g.Select(m => int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)).Order().ToList(), Missed: g.Count(m => m.Groups[2].Value == "missed")));
            var told = string.Join('\n', tapes.Select(t => t.Told));
            // Every name counts in the longest thing Claude was told at once, as JSON has it.
            var most = told.Split('\n').Max(l => site.Wanted.Count(p => l.Contains(p.Mail, StringComparison.Ordinal)));
            var use = rig.Ledger.Today.Lines;
            var ok = stopped.Length == 0 && wrong.Count == 0;
            return (ok, $"{right} of {site.Wanted.Count} right, {site.Stored.Count} saved, {site.Refused.Count} refused by the form{(wrong.Count > 0 ? ": " + string.Join("; ", wrong) : "")}"
                + (stopped.Length > 0 ? $"\nSTOPPED BY THE CHECK after {took:0} s: {stopped}" : "")
                + $"\n{took:0.0} s; {end}"
                + $"\n{string.Join("; ", use.Select(u => $"{u.Tier} {u.Model}: {u.Turns} turns, {u.Input + u.CacheRead + u.CacheWrite} in, {u.Output} out, ${u.Dollars:0.000}"))}; in all ${use.Sum(u => u.Dollars):0.000}"
                + $"\nsteps (middle / longest ms): {string.Join(", ", hands.Select(h => $"{h.Key} x{h.Times.Count} {h.Times[h.Times.Count / 2]} / {h.Times[^1]}{(h.Missed > 0 ? $", {h.Missed} MISSED" : "")}"))}"
                + $"\n\"goes on below\" told {Regex.Count(told, "not all of it is shown")} times; at most {most} of {site.Wanted.Count} people in one turn; saved after {string.Join(" ", site.Stored.Select(s => $"{Stopwatch.GetElapsedTime(began, s.At).TotalSeconds:0}"))} s"
                + (question.Length > 0 ? $"\nA QUESTION CAME UP: {question}" : "")
                + $"\nCue said: {shows.LastOrDefault(s => s.What is { Mode: Mode.Answer or Mode.Error, Line.Length: > 0 }).What?.Line ?? "nothing"}{rig.Errors}");
        }
        finally { Log.Sink = sink; }
    }

    /// <summary>Everyone once, every field as in the list, and nobody else.</summary>
    private static (int Right, List<string> Wrong) Compare(PeopleSite site)
    {
        var wrong = new List<string>();
        var right = 0;
        foreach (var p in site.Wanted)
        {
            var was = wrong.Count;
            var got = site.Stored.Where(s => s.Who.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)).Select(s => s.Who).ToList();
            if (got.Count == 0) wrong.Add($"{p.Name} is missing");
            if (got.Count > 1) wrong.Add($"{p.Name} is there {got.Count} times");
            if (got.Count > 0)
                foreach (var (what, has, should) in PeopleSite.Columns.Zip(got[0].Cells, p.Cells))
                    if (!has.Equals(should, StringComparison.OrdinalIgnoreCase)) wrong.Add($"{p.Name}: {what} is {(has.Length > 0 ? has : "empty")}, not {should}");
            if (wrong.Count == was) right++;
        }
        wrong.AddRange(site.Stored.Where(s => !site.Wanted.Any(p => p.Name.Equals(s.Who.Name, StringComparison.OrdinalIgnoreCase))).Select(s => $"{s.Who.Name} should not be there"));
        return (right, wrong);
    }

    private static string? Installed(string exe)
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
        return key?.GetValue("") is string path && File.Exists(path.Trim('"')) ? path.Trim('"') : null;
    }

    private static void End(int pid)
    {
        try { using var p = Process.GetProcessById(pid); p.Kill(entireProcessTree: true); p.WaitForExit(5000); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
    }

    private static void Remove(Action what) { try { what(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine("  could not be removed: " + e.Message); } }

    // ---- the browser -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The pages in a new window. Edge gets a throwaway profile and a guest's window: a fresh ordinary profile signed itself in to the
    /// owner's account. Dia has only the owner's own profile, so there nothing is ended: the tabs are closed one by one, and only while
    /// the title says that a page of this check is in front.
    /// </summary>
    private sealed class Pages(string outDir) : IAsyncDisposable
    {
        private readonly string profile = Path.Combine(outDir, "live-profile-" + Guid.NewGuid().ToString("N")[..8]);
        private bool owners;
        private int open;
        private int pid;

        public nint Window { get; private set; }

        /// <returns>Null, or why it did not work.</returns>
        public async Task<string?> OpenAsync(bool dia, string[] pages)
        {
            (owners, open) = (dia, pages.Length);
            if ((dia ? PackagedAlias.Of("dia.exe") : Installed("msedge.exe")) is not { } exe) return $"{(dia ? "Dia" : "Edge")} is not installed";
            var before = Desk.Windows().Select(w => w.Handle).ToHashSet();
            var start = new ProcessStartInfo(exe) { UseShellExecute = false };
            if (!dia) foreach (var a in new[] { "--user-data-dir=" + profile, "--guest", "--no-first-run", "--no-default-browser-check", "--disable-sync", "--disable-features=msImplicitSignin", "--window-size=1200,720", "--window-position=20,20" }) start.ArgumentList.Add(a);
            else start.ArgumentList.Add("--new-window");
            foreach (var page in pages) start.ArgumentList.Add(page);
            using var process = Process.Start(start)!;
            Win? Mine(bool isNew) => Desk.Windows().FirstOrDefault(w => before.Contains(w.Handle) != isNew && w.Title.Contains(PeopleSite.Brand, StringComparison.Ordinal));
            Win? found = null;
            await Rig.UntilAsync(() => (found = Mine(true)) is not null || dia && (found = Mine(false)) is not null, 40);
            if (!dia) pid = process.Id;
            if (found is null) return "the browser did not open the pages in a window that can be told apart";
            Window = found.Handle;
            if (!dia) pid = found.Pid;
            // Cue would work beside the owner's own tabs, and one wrong switch of tabs would be in their pages.
            if (before.Contains(Window)) return "the browser put the pages into a window that was open already; they were closed again, and nothing was asked";
            if (!dia && !found.Title.Contains("Guest", StringComparison.Ordinal) && !found.Title.Contains("InPrivate", StringComparison.Ordinal)) return $"Edge's window is neither a guest's nor InPrivate: [{found.Title}]";
            // A browser that has just started takes the front back for some seconds.
            await Task.Delay(8000);
            return await ScreenInputChecks.Front(Window) ? null : "the browser did not come to the front";
        }

        public async ValueTask DisposeAsync()
        {
            if (owners && Window != 0)
            {
                bool Shown() => StagingNative.IsWindow(Window) && ScreenInputChecks.TitleOf(Window).Contains(PeopleSite.Brand, StringComparison.Ordinal);
                for (var i = 0; i < 6 && Shown(); i++)
                {
                    if (!await ScreenInputChecks.Front(Window) || !Shown()) break;
                    await Rig.PressAsync(20, Rig.Ctrl, (ushort)'W');
                    open--;
                    await Task.Delay(700);
                }
                // The other page can be behind a tab that is not the check's, or Cue has gone to another address with it.
                if (StagingNative.IsWindow(Window) && (open > 0 || Shown())) Console.WriteLine($"  LEFT OPEN in Dia, to be closed by hand: {Math.Max(open, 1)} page(s) of the check, in the window [{ScreenInputChecks.TitleOf(Window)}]");
            }
            if (!owners && pid != 0)
            {
                End(pid);
                for (var i = 0; i < 10 && Directory.Exists(profile); i++)
                {
                    await Task.Delay(400);
                    try { Directory.Delete(profile, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                if (Directory.Exists(profile)) Console.WriteLine("  LEFT BEHIND: " + profile);
            }
        }
    }

    // ---- listening in ----------------------------------------------------------------------------------------------

    /// <summary>The real process of Claude, with a copy of what goes in and comes out.</summary>
    private sealed class Tape : IChild
    {
        private readonly IChild child;
        private readonly FileStream sent, came;
        private readonly MemoryStream told = new();

        public Tape(IChild child, string path)
        {
            this.child = child;
            sent = new FileStream(path + ".in.jsonl", FileMode.Create, FileAccess.Write, FileShare.Read);
            came = new FileStream(path + ".out.jsonl", FileMode.Create, FileAccess.Write, FileShare.Read);
            Input = new Copying(child.Input, bytes => { lock (told) told.Write(bytes); Keep(sent, bytes); });
            Output = new Copying(child.Output, bytes => Keep(came, bytes));
        }

        public string Told { get { lock (told) return Encoding.UTF8.GetString(told.ToArray()); } }
        public Stream Input { get; }
        public Stream Output { get; }
        public Stream Errors => child.Errors;
        public bool HasExited => child.HasExited;
        public void Kill() => child.Kill();
        public void Dispose() { child.Dispose(); lock (sent) sent.Dispose(); lock (came) came.Dispose(); }

        /// <summary>A full disk or a closed file must not become a fault of Claude.</summary>
        private static void Keep(FileStream file, ReadOnlySpan<byte> bytes)
        {
            lock (file) try { file.Write(bytes); file.Flush(); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }
    }

    private delegate void Seen(ReadOnlySpan<byte> bytes);

    private sealed class Copying(Stream real, Seen seen) : Stream
    {
        public override bool CanRead => real.CanRead;
        public override bool CanWrite => real.CanWrite;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => real.Flush();
        public override int Read(byte[] buffer, int offset, int count) { var n = real.Read(buffer, offset, count); if (n > 0) seen(buffer.AsSpan(offset, n)); return n; }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer) { real.Write(buffer); seen(buffer); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) real.Dispose(); base.Dispose(disposing); }
    }

    // ---- the pages -------------------------------------------------------------------------------------------------

    private sealed record Person(string Name, string Mail, string Department, string Start, string Office, string Contract, string Gets)
    {
        public string[] Cells => [Name, Mail, Department, Start, Office, Contract, Gets];
    }

    /// <summary>
    /// The people pages of a made-up company, on this PC: the roster and the form for one new person at a time. The server keeps what
    /// it was sent, with the time, and what it refused. The same people as in the evals (tests/Cue.Evals/Apps/People.cs).
    /// </summary>
    private sealed class PeopleSite : IDisposable
    {
        public const string Company = "Northwind People", ListTitle = "Team roster - " + Company;
        /// <summary>Dia cuts long titles short: "Personal: Team roster - Northwind...".</summary>
        public const string Brand = "- Northwind", ListShown = "Team roster " + Brand;
        public static readonly string[] Columns = ["Name", "Email", "Department", "Start date", "Office", "Employment type", "Equipment"];
        private static readonly string[] Departments = ["Design", "Engineering", "Finance", "Marketing", "Sales", "Support"];
        private static readonly string[] Offices = ["Austin", "Berlin", "Boston", "Lisbon", "Toronto"];
        private static readonly string[] Contracts = ["Full-time", "Part-time", "Contractor"];
        private static readonly string[] Equipment = ["Laptop", "Phone", "Monitor", "Headset", "Parking", "Lunch card"];
        private static readonly string[] Names =
        [
            "Nora Lindqvist", "Omar Haddad", "Grace Okafor", "Tomasz Zielinski", "Renée Dubois", "Patrick O'Brien", "Yuki Tanaka", "Lucia Ferrari", "Ben Whitaker", "Aisha Rahman",
            "Diego Morales", "Hannah Vogel", "Samuel Mensah", "Clara Jensen", "Ivan Petrov", "Leila Farahani", "Marcus Reed", "Sofia Almeida", "Ethan Brooks", "Mei Chen",
            "Jonas Keller", "Amara Diallo", "Oscar Nilsson", "Ruth Goldberg", "Kofi Asante", "Elena Popescu", "Victor Hugo Santos", "Ingrid Larsen", "Dylan Murphy", "Priti Desai",
        ];
        private static readonly int[] In = [1, 4, 0, 1, 3, 2, 5, 1, 4, 2, 0, 1, 5, 3, 1, 2, 4, 0, 1, 5, 3, 4, 1, 2, 0, 5, 1, 3, 4, 2];
        private const string Style = "<style>body{font:17px \"Segoe UI\",sans-serif;margin:24px} table{border-collapse:collapse} th,td{text-align:left;padding:20px 18px 20px 0;border-bottom:1px solid #ccc} p,fieldset{margin:14px 0} input,select,button{font:inherit} label{margin-right:18px}</style>";

        private readonly HttpListener listener = new();
        private readonly string file;
        private readonly string address;

        public PeopleSite(int count, string file)
        {
            this.file = file;
            Remove(() => File.Delete(file));
            Wanted = [.. Enumerable.Range(0, count).Select(One)];
            int port;
            using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
            address = $"http://localhost:{port}/";
            listener.Prefixes.Add(address);
            listener.Start();
            _ = Task.Run(ServeAsync);
        }

        public IReadOnlyList<Person> Wanted { get; }
        public ConcurrentQueue<(Person Who, long At)> Stored { get; } = [];
        public ConcurrentQueue<string> Refused { get; } = [];
        public string List => address + "roster";
        public string Form => address + "new";

        private static Person One(int i)
        {
            var parts = new string([.. Names[i].ToLowerInvariant().Normalize(NormalizationForm.FormD).Where(c => char.IsAsciiLetter(c) || c == ' ')]).Split(' ');
            var mail = (i % 3) switch { 0 => $"{parts[0]}.{parts[^1]}", 1 => $"{parts[0][0]}{parts[^1]}", _ => parts[0] + (i + 10) } + "@northwind.example";
            // The first and the last are ticked in an empty form: some keep them, some lose one, and a few get neither.
            int[] gets = (i % 5) switch { 0 => [0, 2, 5], 1 => [0, 1], 2 => [0, 5], 3 => [3, 4, 5], _ => [1, 2] };
            return new(Names[i], mail, Departments[In[i]], Written(new DateOnly(2027, 1, 4).AddDays(i * 11 % 97)), Offices[(i * 3 + i / 5) % 5], Contracts[i % 7 == 3 ? 2 : i % 4 == 1 ? 1 : 0], string.Join(", ", gets.Select(g => Equipment[g])));
        }

        private static string Written(DateOnly day) => day.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

        private string ListPage() => $"<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>{ListTitle}</title>{Style}</head><body><h1>Team roster</h1><p>{Wanted.Count} people start soon</p><table><thead><tr>"
            + string.Concat(Columns.Select(c => $"<th>{c}</th>")) + "</tr></thead><tbody>"
            + string.Concat(Wanted.Select(p => "<tr>" + string.Concat(p.Cells.Select(c => $"<td>{WebUtility.HtmlEncode(c)}</td>")) + "</tr>")) + "</tbody></table></body></html>";

        private static string FormPage()
        {
            static string Select(string id, string label, string[] all) => $"<p><label for=\"{id}\">{label}</label> <select id=\"{id}\"><option value=\"\">Choose...</option>{string.Concat(all.Select(o => $"<option>{o}</option>"))}</select></p>";
            return $"<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>New hire - {Company}</title>{Style}</head><body><h1>New hire</h1><p id=\"message\" role=\"status\"></p><form id=\"form\" novalidate autocomplete=\"off\">"
                + "<p><label>Full name <input id=\"name\" size=\"34\"></label></p><p><label>Work email <input id=\"mail\" type=\"email\" size=\"34\"></label></p>"
                + Select("department", "Department", Departments) + "<p><label>Start date <input id=\"start\" type=\"date\"></label></p>" + Select("office", "Office", Offices)
                + $"<fieldset><legend>Employment type</legend>{string.Concat(Contracts.Select((c, i) => $"<label><input type=\"radio\" name=\"contract\" value=\"{c}\"{(i == 0 ? " checked" : "")}> {c}</label>"))}</fieldset>"
                + $"<fieldset><legend>Equipment</legend>{string.Concat(Equipment.Select((e, i) => $"<label><input type=\"checkbox\" name=\"gets\" value=\"{e}\"{(i is 0 or 5 ? " checked" : "")}> {e}</label>"))}</fieldset>"
                + "<p><button type=\"button\" id=\"another\">Save and add another</button> <button type=\"button\" id=\"save\">Save</button></p></form>" + Script + "</body></html>";
        }

        // Like most such pages: it stays at its address, and is empty again only when the server has answered.
        private const string Script = """
            <script>
            const $ = id => document.getElementById(id), form = $('form');
            async function save(another) {
              const all = name => [...form.querySelectorAll(`[name=${name}]:checked`)].map(x => x.value);
              const record = { name: $('name').value.trim(), mail: $('mail').value.trim(), department: $('department').value, start: $('start').value, office: $('office').value, contract: all('contract')[0] ?? '', gets: all('gets') };
              const answer = await (await fetch('/save', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(record) })).json();
              $('message').textContent = answer.message;
              if (!answer.ok) return;
              if (another) { form.reset(); $('name').focus(); } else location.href = '/saved';
            }
            $('another').onclick = () => save(true); $('save').onclick = () => save(false);
            </script>
            """;

        /// <summary>What a server answers after a moment, as over a network.</summary>
        private (bool Ok, string Message) Save(string body)
        {
            using var json = JsonDocument.Parse(body);
            string Of(string name) => json.RootElement.GetProperty(name).GetString() ?? "";
            var missing = new List<string>();
            if (Of("name").Length == 0) missing.Add("Full name is required.");
            if (!Of("mail").Contains('@')) missing.Add("Enter a valid email address.");
            if (Of("department").Length == 0) missing.Add("Choose a department.");
            if (!DateOnly.TryParseExact(Of("start"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)) missing.Add("Enter the start date.");
            if (Of("office").Length == 0) missing.Add("Choose an office.");
            if (missing.Count > 0) { var why = "Not saved. " + string.Join(" ", missing); Refused.Enqueue($"{Of("name")}: {why}"); return (false, why); }
            var who = new Person(Of("name"), Of("mail"), Of("department"), Written(start), Of("office"), Of("contract"), string.Join(", ", json.RootElement.GetProperty("gets").EnumerateArray().Select(g => g.GetString())));
            Stored.Enqueue((who, Stopwatch.GetTimestamp()));
            return (true, $"{who.Name} was added.");
        }

        private async Task ServeAsync()
        {
            while (listener.IsListening)
            {
                try
                {
                    var c = await listener.GetContextAsync();
                    var (type, text) = ("text/html", "");
                    switch (c.Request.Url!.AbsolutePath)
                    {
                        case "/roster": text = ListPage(); break;
                        case "/new": text = FormPage(); break;
                        case "/saved": text = $"<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Saved - {Company}</title>{Style}</head><body><h1>Saved</h1><p><a href=\"/new\">Add another person</a></p></body></html>"; break;
                        case "/save" when c.Request.HttpMethod == "POST":
                            string body;
                            using (var reader = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = await reader.ReadToEndAsync();
                            await Task.Delay(150);
                            var (ok, message) = Save(body);
                            await File.AppendAllTextAsync(file, $"{DateTime.Now:HH:mm:ss.fff} {(ok ? "saved" : "refused")} {body} {message}\n");
                            (type, text) = ("application/json", JsonSerializer.Serialize(new { ok, message }));
                            break;
                        default: c.Response.StatusCode = 404; break;
                    }
                    c.Response.ContentType = type + "; charset=utf-8";
                    await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text));
                    c.Response.Close();
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException or JsonException or KeyNotFoundException) { }
            }
        }

        public void Dispose() => listener.Close();
    }

    /// <summary>The smallest workbook that Excel opens. The dates are text, so they look as on the page.</summary>
    private static void Workbook(string path, IReadOnlyList<Person> people)
    {
        const string head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>", main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", types = "http://schemas.openxmlformats.org/package/2006/", office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string xml) { using var to = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); to.Write(head + xml); }
        Add("[Content_Types].xml", $"<Types xmlns=\"{types}content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
        Add("_rels/.rels", $"<Relationships xmlns=\"{types}relationships\"><Relationship Id=\"rId1\" Type=\"{office}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        Add("xl/workbook.xml", $"<workbook xmlns=\"{main}\" xmlns:r=\"{office}\"><sheets><sheet name=\"Starting 2027\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
        Add("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"{types}relationships\"><Relationship Id=\"rId1\" Type=\"{office}/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
        string[][] rows = [PeopleSite.Columns, .. people.Select(p => p.Cells)];
        Add("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{main}\"><cols><col min=\"1\" max=\"7\" width=\"26\" customWidth=\"1\"/></cols><sheetData>"
            + string.Concat(rows.Select((cells, r) => $"<row r=\"{r + 1}\">" + string.Concat(cells.Select((t, c) => $"<c r=\"{(char)('A' + c)}{r + 1}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(t)}</t></is></c>")) + "</row>")) + "</sheetData></worksheet>");
    }
}
