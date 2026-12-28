using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;
using Cue.Core;

namespace Cue.WindowsCheck;

/// <summary>
/// Runs every public static Task&lt;(bool Ok, string Note)&gt; Name(string outDir) of the *Checks classes on a real Windows
/// desktop, one after another, each with a time limit, and prints PASS or FAIL. Failures leave a screenshot.
/// Options: --out DIR, --only TEXT (class or method name; several with | between), --skip TEXT (likewise), --repeat N, --no-shot (no pictures of the whole screen: on a PC that somebody uses).
/// UiChecks run on an STA thread with a dispatcher; the others run on worker threads.
/// </summary>
internal static class Program
{
    private sealed record Row(string Name, bool Ok, string Note, double Seconds);

    /// <summary>--no-shot: no picture of the whole screen is taken, because it is somebody's.</summary>
    public static bool NoShot { get; private set; }

    private static int Main(string[] args)
    {
        NoShot = args.Contains("--no-shot");
        string Opt(string name, string or) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : or;
        var outDir = Path.GetFullPath(Opt("--out", "out/check"));
        var only = Opt("--only", ""); var skip = Opt("--skip", "");
        Directory.CreateDirectory(outDir);
        using var log = new StreamWriter(Path.Combine(outDir, "log.txt")) { AutoFlush = true };
        Log.Sink = line => { lock (log) log.WriteLine(line); };

        Fence.Raise();
        // The servers have Windows' animations switched off. The owner's PC has not, and its movement is a part of what is checked.
        Cue.App.Ui.Stage.Moves = true;
        Dispatcher? ui = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            ui = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
            ui.UnhandledException += (_, e) => { Console.WriteLine("  ui thread: " + e.Exception); e.Handled = true; };
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true, Name = "check ui" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); ready.Wait();

        var checks = typeof(Program).Assembly.GetTypes().Where(t => t.Name.EndsWith("Checks", StringComparison.Ordinal))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(m => m.ReturnType == typeof(Task<(bool, string)>) && m.GetParameters() is [{ ParameterType: var p }] && p == typeof(string))
            .OrderBy(m => m.DeclaringType!.Name, StringComparer.Ordinal).ThenBy(m => m.MetadataToken).ToList();
        var rows = new List<Row>();
        var left = new List<string>();
        var again = int.TryParse(Opt("--repeat", "1"), out var times) ? Math.Clamp(times, 1, 20) : 1;
        foreach (var m in checks.SelectMany(m => Enumerable.Repeat(m, again)))
        {
            var name = $"{m.DeclaringType!.Name}.{m.Name}";
            if ((only.Length > 0 && !only.Split('|').Any(o => name.Contains(o, StringComparison.OrdinalIgnoreCase))) || skip.Length > 0 && skip.Split('|').Any(o => name.Contains(o, StringComparison.OrdinalIgnoreCase))) { left.Add(m.DeclaringType.Name); continue; }
            var clock = Stopwatch.StartNew();
            bool ok; string note;
            try
            {
                Task<(bool, string)> Call() => (Task<(bool, string)>)m.Invoke(null, [outDir])!;
                var limit = TimeSpan.FromSeconds(m.GetCustomAttribute<LimitAttribute>()?.Seconds ?? (name.StartsWith("Voice", StringComparison.Ordinal) ? 600 : 120));
                var work = m.DeclaringType.Name == "UiChecks" ? ui!.InvokeAsync(Call).Task.Unwrap() : Task.Run(Call);
                (ok, note) = work.WaitAsync(limit).GetAwaiter().GetResult();
            }
            catch (TimeoutException) { (ok, note) = (false, "ran out of time"); }
            catch (Exception e) { (ok, note) = (false, (e is TargetInvocationException { InnerException: { } inner } ? inner : e).ToString()); }
            if (Fence.Broken is { } fence) (ok, note) = (false, fence + ". " + note);
            // Windows' screen reader takes over the keyboard on pages. Nothing Cue does may switch it on, and later checks must not suffer.
            if (NarratorCame()) (ok, note) = (false, "NARRATOR CAME UP during this check. " + note);
            var row = new Row(name, ok, note, Math.Round(clock.Elapsed.TotalSeconds, 2));
            rows.Add(row);
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name} ({row.Seconds:0.0} s) {note.ReplaceLineEndings("\n       ")}");
            if (!ok) Shoot(Path.Combine(outDir, $"FAIL-{name}.png"));
            if (Fence.Broken is { } why) { Console.WriteLine(why + ". The other checks were not begun"); break; }
        }
        File.WriteAllText(Path.Combine(outDir, "results.json"), JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        var bad = rows.Count(r => !r.Ok);
        Console.WriteLine($"{rows.Count - bad} of {rows.Count} checks passed");
        // A word in --only or --skip can fit the name of a check that was not meant. This shows it.
        if (left.Count > 0) Console.WriteLine($"{left.Count} left out: {string.Join(", ", left.GroupBy(x => x).Select(g => $"{g.Count()} of {g.Key}"))}");
        if (left.Any(l => rows.Any(r => r.Name.StartsWith(l + ".", StringComparison.Ordinal))) && Environment.GetEnvironmentVariable("CI") == "true") { Console.WriteLine("Some checks of a class ran and others were left out"); bad++; }
        // Hooks, audio and speech threads must not keep the run alive.
        Environment.Exit(bad == 0 && rows.Count > 0 ? 0 : 1);
        return 0;
    }

    /// <summary>True when Narrator runs. It is ended, with the window that welcomes to it.</summary>
    public static bool NarratorCame()
    {
        var came = false;
        foreach (var p in new[] { "Narrator", "NarratorQuickStart" }.SelectMany(Process.GetProcessesByName))
            using (p) { came = true; try { p.Kill(); p.WaitForExit(2000); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
        return came;
    }

    /// <summary>The whole primary screen as a PNG.</summary>
    public static void Shoot(string path)
    {
        if (NoShot) return;
        try
        {
            var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            using var bmp = new System.Drawing.Bitmap(b.Width, b.Height);
            using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, System.Drawing.Point.Empty, b.Size);
            bmp.Save(path, ImageFormat.Png);
        }
        catch (Exception e) { Console.WriteLine("  screenshot failed: " + e.Message); }
    }
}
