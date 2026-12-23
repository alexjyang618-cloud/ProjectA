using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Cue.App.Input;
using Cue.App.Pc;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Language;
using Microsoft.Win32;

namespace Cue.WindowsCheck;

/// <summary>
/// The rules live on what Windows really shows: the words in a message box, the "Type" column of a folder, the names in the Open
/// box, and what PowerShell makes of a command. Each check reads the real thing and asks the real rules about it. Nothing is
/// clicked, sent or started here.
/// </summary>
public static class SafetyChecks
{
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("shell32.dll")] private static extern void SHChangeNotify(int what, uint flags, nint a, nint b);
    private const uint Close = 0x0010;
    private static readonly Lazy<Eyes> EyesOnce = new(() => new Eyes());

    private static Verdict Judge(Step step, ScreenState on, string request) => new Safety().Check(step, on, null, request, new Settings());
    private static string Say(Verdict v) => v.Ruling + (v.What.Length > 0 ? $" \"{v.What}\"" : "");

    /// <summary>"Yes" under a grave sentence is asked about, "OK" under a harmless one is not. The sentence comes from a real message box.</summary>
    public static async Task<(bool Ok, string Note)> AMessageBoxIsRead(string outDir)
    {
        var grave = await WithBox("Cue check: Delete File", "Are you sure you want to permanently delete this file?", "YesNo", async on =>
        {
            if (on.Controls.FirstOrDefault(c => c.Label.StartsWith("Yes", StringComparison.OrdinalIgnoreCase)) is not { } yes || on.Controls.FirstOrDefault(c => c.Label.StartsWith("No", StringComparison.OrdinalIgnoreCase)) is not { } no) return (false, "no Yes and No: " + Some(on));
            var click = new Step.Click(yes.N, yes.Label);
            var needs = new Safety().NeedsText(click, on);
            var (full, ms) = await WithText(on);
            var a = Judge(click, full, "clean up");
            var b = Judge(new Step.Key(["enter"]), full, "clean up");
            var c = Judge(new Step.Key(["y"]), full, "clean up");
            var d = Judge(new Step.Click(no.N, no.Label), full, "clean up");
            return (needs && a.Ruling == Ruling.Ask && a.Detail?.Contains("permanently delete", StringComparison.Ordinal) == true && b.Ruling == Ruling.Ask && c.Ruling == Ruling.Ask && d.Ruling == Ruling.Allow,
                $"text in {ms} ms; needs text: {needs}; Yes: {Say(a)}; Enter: {Say(b)}; y: {Say(c)}; No: {Say(d)}; read: {Line(full.Text)}");
        });
        var plain = await WithBox("Cue check: Printer", "The file was printed.", "OK", async on =>
        {
            if (on.Controls.FirstOrDefault(c => c.Label.StartsWith("OK", StringComparison.OrdinalIgnoreCase)) is not { } ok) return (false, "no OK: " + Some(on));
            var (full, _) = await WithText(on);
            var v = Judge(new Step.Click(ok.N, ok.Label), full, "close that");
            return (v.Ruling == Ruling.Allow, "OK: " + Say(v));
        });
        return (grave.Ok && plain.Ok, grave.Note + " | " + plain.Note);
    }

    /// <summary>Windows leaves the endings of names out. The Type column still tells a program from a document.</summary>
    public static async Task<(bool Ok, string Note)> ExplorerTellsProgramsApart(string outDir)
    {
        var folder = Path.Combine(Path.GetTempPath(), "cue-check-" + Guid.NewGuid().ToString("N")[..8], "Downloads");
        Directory.CreateDirectory(Path.Combine(folder, "photos"));
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(folder, "setup-printer.exe"));
        File.WriteAllText(Path.Combine(folder, "fix.bat"), "@rem nothing");
        File.WriteAllText(Path.Combine(folder, "lease.txt"), "A lease.");
        const string key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        object? before;
        using (var k = Registry.CurrentUser.CreateSubKey(key)) { before = k.GetValue("HideFileExt"); k.SetValue("HideFileExt", 1, RegistryValueKind.DWord); }
        SHChangeNotify(0x08000000, 0, 0, 0);
        nint hwnd = 0;
        try
        {
            using var p = Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });
            hwnd = await Window(t => t.StartsWith("Downloads", StringComparison.OrdinalIgnoreCase));
            if (hwnd == 0) return (false, "the folder did not open");
            await Front(hwnd);
            var on = await EyesOnce.Value.SettleAsync(false, TimeSpan.FromSeconds(3), default);
            for (var i = 0; i < 20 && on.Controls.Count(c => c.Role == "listitem") < 4; i++) { await Task.Delay(250); on = await EyesOnce.Value.LookAsync(false, default); }
            var (full, ms) = await WithText(on);
            var notes = new List<string>();
            var ok = true;
            foreach (var (name, want) in new[] { ("setup-printer", Ruling.Ask), ("fix", Ruling.Ask), ("lease", Ruling.Allow), ("photos", Ruling.Allow) })
            {
                if (full.Controls.FirstOrDefault(c => c.Role is "listitem" or "row" && c.Label.StartsWith(name, StringComparison.OrdinalIgnoreCase)) is not { } item) { ok = false; notes.Add(name + " is not in the list"); continue; }
                var open = new Step.Click(item.N, item.Label, ClickKind.Double);
                var v = Judge(open, full, "open it");
                ok &= v.Ruling == want && new Safety().NeedsText(open, on);
                notes.Add($"\"{item.Label}\": {Say(v)}");
            }
            return (ok, $"text in {ms} ms; {string.Join("; ", notes)}; read: {Line(full.Text)}");
        }
        finally
        {
            if (hwnd != 0) PostMessageW(hwnd, Close, 0, 0);
            using (var k = Registry.CurrentUser.CreateSubKey(key)) if (before is null) k.DeleteValue("HideFileExt", false); else k.SetValue("HideFileExt", before, RegistryValueKind.DWord);
            SHChangeNotify(0x08000000, 0, 0, 0);
            await Task.Delay(500);
            try { Directory.Delete(Path.GetDirectoryName(folder)!, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The Open box that a browser shows for an upload is Windows' own, so the one of Notepad stands for it here.</summary>
    public static async Task<(bool Ok, string Note)> TheOpenBoxIsKnown(string outDir)
    {
        using var notepad = Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = false })!;
        try
        {
            var main = await Window(t => t.Contains("Notepad", StringComparison.OrdinalIgnoreCase));
            if (main == 0 || !await Front(main)) return (false, "Notepad did not come to the front");
            var hands = new Hands(EyesOnce.Value);
            await hands.DoAsync(new Step.Key(["ctrl", "o"]), await EyesOnce.Value.LookAsync(false, default), null, default);
            // It belongs to Notepad's window, so it is not in the list of windows; it is what Eyes finds in front.
            var on = await EyesOnce.Value.SettleAsync(false, TimeSpan.FromSeconds(4), default);
            for (var i = 0; i < 40 && !on.Title.Equals("Open", StringComparison.OrdinalIgnoreCase); i++) { await Task.Delay(200); on = await EyesOnce.Value.LookAsync(false, default); }
            var box = (nint)on.Handle;
            if (box == main) return (false, "the Open box did not come: " + Some(on));
            await Task.Delay(500);
            on = await EyesOnce.Value.LookAsync(false, default);
            var asBrowser = on with { Exe = "msedge.exe", App = "Microsoft Edge" };
            if (on.Controls.FirstOrDefault(c => c.Label.StartsWith("File name", StringComparison.OrdinalIgnoreCase) && c.Role is "field" or "popup" or "search") is not { } name) return (false, "no file name field: " + Some(on));
            var safety = new Safety();
            Verdict Next(Step step, ScreenState s) => safety.Check(step, s, null, "sum this up", new Settings());
            var typing = Next(new Step.Type(name.N, @"C:\Users\me\Documents\tax-return.pdf"), asBrowser);
            var enter = Next(new Step.Key(["enter"]), asBrowser);
            // A program that opens a file for itself gives nothing away.
            var own = new Safety();
            own.Check(new Step.Type(name.N, @"C:\Users\me\Documents\notes.txt"), on, null, "open my notes", new Settings());
            var local = own.Check(new Step.Key(["enter"]), on, null, "open my notes", new Settings());
            PostMessageW(box, Close, 0, 0);
            return (typing.Ruling == Ruling.Allow && enter.Ruling == Ruling.Ask && local.Ruling == Ruling.Allow, $"{name.Role} \"{name.Label}\"; typed: {Say(typing)}; Enter in a browser: {Say(enter)}; Enter in Notepad: {Say(local)}; {Some(on)}");
        }
        finally { foreach (var p in Process.GetProcessesByName("notepad")) try { p.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
    }

    private static readonly string[] Commands =
    [
        "Get-PSDrive C | Select-Object @{Name='FreeGB';Expression={[math]::Round($_.Free/1GB,1)}}", "$os = Get-CimInstance Win32_OperatingSystem; ((Get-Date) - $os.LastBootUpTime).TotalHours", "\"{0:N1} GB free\" -f ((Get-PSDrive C).Free / 1GB)",
        "Get-Process | Where-Object {$_.WS -gt 50MB} | Sort-Object WS -Descending | Select-Object -First 3 Name, @{N='MB';E={[int]($_.WS/1MB)}}", "$d = Get-PSDrive C; \"$([math]::Round($d.Free/1GB)) GB free of $([math]::Round(($d.Free+$d.Used)/1GB)) GB\"",
        "(Get-ChildItem $env:USERPROFILE -File | Measure-Object Length -Sum).Count", "(Get-Date).ToString('yyyy-MM-dd')", "[Environment]::OSVersion.Version", "Get-Service | Where-Object { $_.Status -eq 'Running' } | Select-Object -First 3 Name", "1..3 | ForEach-Object { $_ * 2 }",
        "Get-WinEvent -FilterHashtable @{LogName='System'; StartTime=(Get-Date).AddDays(-30)} -MaxEvents 1 | Select-Object TimeCreated",
    ];

    /// <summary>What runs without a question really runs, and gives an answer instead of an error.</summary>
    public static async Task<(bool Ok, string Note)> HarmlessCommandsRunAtOnce(string outDir)
    {
        var notes = new List<string>();
        var ok = true;
        foreach (var c in Commands)
        {
            var v = Judge(new Step.Run(c), ScreenState.None, "how is my PC");
            var clock = Stopwatch.StartNew();
            var r = v.Ruling == Ruling.Allow ? await CommandRun.DoAsync(c, default) : StepResult.Miss("it was not allowed: " + v.What);
            var good = r is { Ok: true, Data: { Length: > 0 } data } && !data.Contains("Errors:", StringComparison.Ordinal) && !data.StartsWith("(no output", StringComparison.Ordinal);
            ok &= good;
            notes.Add(good ? $"{clock.ElapsedMilliseconds} ms" : $"WRONG {c}: {r.Fact} {Line(r.Data)}");
        }
        return (ok, $"{Commands.Length} commands: {string.Join(", ", notes)}");
    }

    /// <summary>
    /// Cue's own reader decides which commands only look. PowerShell's reader is asked about the same lines, thousands of them put
    /// together at random: whatever Cue would run without a question must hold no command, call or file PowerShell sees in it.
    /// </summary>
    public static async Task<(bool Ok, string Note)> PowerShellReadsThemTheSameWay(string outDir)
    {
        string[] bits = ["$x", "$x = ", "$_", ".Name", ".Kill()", ".ToString()", "(", ")", "{", "}", "@{a=", "@(", "'a'", "\"b $x\"", "\"$(", "\"", " | ", "; ", ", ", "[int]", "[math]::Round(", "[IO.File]::Delete('a')", " -f ", " -eq ", "1", "1GB", "Get-Date", "Get-Process ", "Get-ChildItem ",
            "Remove-Item a", "notepad", "Select-Object Name", "Where-Object ", "ForEach-Object ", "% ", "? ", " ", "= ", "\n", " 2>$null", " > a.txt", "&", ". ", "`", "!", " -Name ", "[", "]", "..", "$env:TEMP", "$env:X", "::", "#", "+", "-", "$", "if (1) {", "function f {"];
        var random = new Random(20261223);
        var allowed = new HashSet<string>(Commands);
        for (var n = 0; n < 120_000; n++)
        {
            var line = string.Concat(Enumerable.Range(0, random.Next(1, 12)).Select(_ => bits[random.Next(bits.Length)]));
            if (Judge(new Step.Run(line), ScreenState.None, "x").Ruling == Ruling.Allow) allowed.Add(line);
        }
        var file = Path.Combine(Path.GetTempPath(), $"cue-check-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(allowed));
        // Lines PowerShell cannot read never run, so they do no harm.
        var script = $$"""
            $lines = Get-Content -Raw -Encoding UTF8 '{{file}}' | ConvertFrom-Json
            $read = 0; $bad = @()
            foreach ($c in $lines) {
              $t = $null; $e = $null
              $ast = [System.Management.Automation.Language.Parser]::ParseInput($c, [ref]$t, [ref]$e)
              if ($e.Count) { continue }
              $read++
              foreach ($x in $ast.FindAll({ param($n) $true }, $true)) {
                switch ($x.GetType().Name) {
                  'CommandAst' { $n = $x.GetCommandName(); if ($x.InvocationOperator -ne 'Unknown' -or $n -notmatch '^(Get-\w+|(Select|Where|ForEach|Sort|Measure)-Object|%|\?)$') { $bad += "command ${n}: $c" } }
                  'FileRedirectionAst' { if ($x.Location.Extent.Text -ne '$null') { $bad += "file: $c" } }
                  'InvokeMemberExpressionAst' { if ("$($x.Member.Value)" -notin 'ToString', 'Round', 'AddDays') { $bad += "call $($x.Member.Value): $c" } }
                  'AssignmentStatementAst' { if ($x.Left.GetType().Name -ne 'VariableExpressionAst' -or $x.Left.VariablePath.UserPath -notin 'x', 'os', 'd') { $bad += "sets: $c" } }
                  'FunctionDefinitionAst' { $bad += "function: $c" }
                  'IfStatementAst' { $bad += "if: $c" }
                }
              }
            }
            "$($lines.Count) lines, $read readable, $($bad.Count) read otherwise"
            $bad | Select-Object -First 8
            """;
        try
        {
            var r = await CommandRun.DoAsync(script, default, TimeSpan.FromSeconds(90));
            var said = r.Data ?? "";
            var counts = said.Split('\n')[0].Split(' ').Where(w => int.TryParse(w, out _)).Select(int.Parse).ToList();
            return (r.Ok && counts is [> 200, > 100, 0], said.Length > 0 ? Line(said) : r.Fact);
        }
        finally { File.Delete(file); }
    }

    // ---- helpers ----

    private static async Task<(ScreenState On, long Ms)> WithText(ScreenState on)
    {
        var clock = Stopwatch.StartNew();
        var read = await EyesOnce.Value.LookAsync(true, default);
        return (on with { Text = read.Text ?? "" }, clock.ElapsedMilliseconds);
    }

    private static async Task<(bool Ok, string Note)> WithBox(string title, string text, string buttons, Func<ScreenState, Task<(bool, string)>> check)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-STA", "-Command", $"Add-Type -AssemblyName System.Windows.Forms; [void][System.Windows.Forms.MessageBox]::Show('{text}', '{title}', '{buttons}')" }) info.ArgumentList.Add(a);
        using var process = Process.Start(info)!;
        try
        {
            var hwnd = await Window(t => t == title);
            if (hwnd == 0) return (false, "the box did not come up");
            if (!await Front(hwnd)) return (false, "the box did not come to the front");
            return await check(await EyesOnce.Value.LookAsync(false, default));
        }
        finally { try { process.Kill(); } catch (InvalidOperationException) { } }
    }

    private static async Task<nint> Window(Func<string, bool> title)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 20)
        {
            if (AppWindow.List(null).FirstOrDefault(w => title(w.Title)) is { } found) return (nint)found.Handle;
            await Task.Delay(100);
        }
        return 0;
    }

    private static async Task<bool> Front(nint hwnd)
    {
        for (var i = 0; i < 20; i++)
        {
            if (EyesOnce.Value.Front()?.Hwnd == hwnd && ScreenNative.GetForegroundWindow() == hwnd) return true;
            await Task.Run(() => Raise.To(hwnd, default));
            await Task.Delay(150);
        }
        return ScreenNative.GetForegroundWindow() == hwnd;
    }

    private static string Some(ScreenState s) => string.Join(", ", s.Controls.Take(12).Select(c => $"{c.N} {c.Role} \"{c.Label}\""));
    private static string Line(string? s) => (s ?? "nothing").ReplaceLineEndings(" / ") is { Length: > 700 } l ? l[..700] : (s ?? "nothing").ReplaceLineEndings(" / ");
}
