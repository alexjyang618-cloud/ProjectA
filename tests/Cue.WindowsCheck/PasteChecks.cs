using System.Diagnostics;
using System.Runtime.InteropServices;
using Cue.App.Input;
using Cue.App.Screen;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.WindowsCheck;

/// <summary>
/// The owner's clipboard and apps that are slow to take a paste. The pretend app is a window of its own process that stands still when
/// it is told to: at the very key that begins the paste or the copy, so that the rest is still on its way.
/// </summary>
public static class PasteChecks
{
    private const string Owners = "what the owner copied";
    private static readonly Lazy<Eyes> EyesOnce = new(() => new Eyes());
    private static readonly Lazy<Hands> HandsOnce = new(() => new Hands(EyesOnce.Value));

    /// <summary>
    /// A text field that sleeps once: at Ctrl (before it comes to V), or at the message to copy. PowerShell only makes the program and starts
    /// it: a window of PowerShell's own counts as a terminal, and into a terminal Cue types what it would paste elsewhere.
    /// </summary>
    private static string SlowField(string id, int ms, bool atCopy, string exe) => $$"""
        Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -OutputType WindowsApplication -OutputAssembly '{{exe}}' -TypeDefinition @'
        using System; using System.Threading; using System.Windows.Forms;
        public class SlowBox : TextBox
        {
            static readonly EventWaitHandle go = EventWaitHandle.OpenExisting("{{id}}");
            protected override void WndProc(ref Message m)
            {
                bool now = {{(atCopy ? "m.Msg == 0x301" : "m.Msg == 0x100 && (int)m.WParam == 0x11")}};
                if (now && go.WaitOne(0)) { go.Reset(); Thread.Sleep({{ms}}); }
                base.WndProc(ref m);
            }
            [STAThread] static void Main()
            {
                Form f = new Form(); f.Text = "Cue slow field"; f.Width = 700; f.Height = 400;
                SlowBox b = new SlowBox(); b.Multiline = true; b.MaxLength = 0; b.Dock = DockStyle.Fill; b.AccessibleName = "Letter";
                f.Controls.Add(b); f.Shown += delegate { f.Activate(); b.Focus(); }; Application.Run(f);
            }
        }
        '@
        Start-Process -FilePath '{{exe}}' -Wait
        """;

    private static async Task<(bool Ok, string Note)> Slow(string outDir, int ms, bool atCopy, Func<nint, EventWaitHandle, Task<(bool Ok, string Note)>> check)
    {
        var id = "cue-check-" + Guid.NewGuid().ToString("N");
        using var go = new EventWaitHandle(false, EventResetMode.ManualReset, id);
        await Put(Owners);
        var exe = Path.Combine(Path.GetTempPath(), id + ".exe");
        try { return await ScreenInputChecks.WithScript(outDir, "Cue slow field", SlowField(id, ms, atCopy, exe), hwnd => check(hwnd, go)); }
        finally { try { File.Delete(exe); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    private static async Task<(bool Ok, string Note)> PasteInto(string outDir, int ms) => await Slow(outDir, ms, atCopy: false, async (hwnd, go) =>
    {
        const string text = "The first line of a text that is long enough to go through the clipboard, and then some more.\nThe second line of it.";
        var state = await EyesOnce.Value.LookAsync(false, default);
        go.Set();
        var clock = Stopwatch.StartNew();
        var done = await HandsOnce.Value.DoAsync(new Step.Type(null, text), state, null, default);
        var after = clock.ElapsedMilliseconds;
        // What was typed comes when it wakes up. Then a little longer, for what must not come.
        await Settled(() => ScreenInputChecks.TextOf(hwnd) == text, 15_000);
        await Task.Delay(1000);
        var got = ScreenInputChecks.TextOf(hwnd);
        var slept = !go.WaitOne(0);
        var back = await Settled(() => Text().Result == Owners, 10_000);
        return (done.Ok && slept && got == text && back, $"{(slept ? "" : "IT DID NOT STAND STILL, so this says nothing; ")}{done.Fact} after {after} ms, arrived whole and once: {got == text} ({got.Length} of {text.Length} characters), the owner's text in it: {got.Contains(Owners, StringComparison.Ordinal)}, clipboard back: {back} after {clock.ElapsedMilliseconds} ms");
    });

    /// <summary>The app stands still for three seconds and then pastes: Cue waits for it.</summary>
    public static Task<(bool Ok, string Note)> AppThatTakesThePasteLate(string outDir) => PasteInto(outDir, 3000);

    /// <summary>It stands still for seven: Cue gives up and types. The late Ctrl+V brings neither the owner's old clipboard nor the text once more.</summary>
    public static Task<(bool Ok, string Note)> AppThatPastesAfterCueGaveUp(string outDir) => PasteInto(outDir, 7000);

    /// <summary>The app copies only after Cue stopped waiting for the selection: the owner's clipboard comes back all the same.</summary>
    public static Task<(bool Ok, string Note)> AppThatCopiesLate(string outDir) => Slow(outDir, 1200, atCopy: true, async (hwnd, go) =>
    {
        var state = await EyesOnce.Value.LookAsync(false, default);
        await HandsOnce.Value.DoAsync(new Step.Type(null, "some words"), state, null, default);
        await HandsOnce.Value.DoAsync(new Step.Key(["ctrl", "home"]), state, null, default);
        await HandsOnce.Value.DoAsync(new Step.Key(["ctrl", "shift", "end"]), state, null, default);
        if (AppWindow.Of(hwnd) is not { } app) return (false, "the window is gone");
        var quick = await Task.Run(() => Paster.Copy(app, 600));
        var between = await Text();
        await Task.Delay(300);
        go.Set();
        var changes = GetClipboardSequenceNumber();
        var late = await Task.Run(() => Paster.Copy(app, 300));
        // The late copy and the way back both show in the number.
        await Task.Delay(2500);
        var came = GetClipboardSequenceNumber() - changes;
        var after = await Text();
        return (quick == "some words" && between == Owners && late is null && !go.WaitOne(0) && came >= 2 && after == Owners,
            $"in time: \"{quick}\", clipboard then \"{between}\"; late: {(late is null ? "nothing" : $"\"{late}\"")}, {came} changes, clipboard then \"{after}\"");
    });

    /// <summary>
    /// The keys are not pressed when another window came up, and then the clipboard is back at once. Meanwhile it is marked for history and
    /// clipboard managers, and the owner's own mark comes back with the owner's text.
    /// </summary>
    public static Task<(bool Ok, string Note)> PasteThatIsNotPressed(string outDir) => ScreenInputChecks.WithNotepad(outDir, "", async (hwnd, _) =>
    {
        await Sta(() =>
        {
            var data = new System.Windows.DataObject();
            data.SetText(Owners);
            data.SetData("Clipboard Viewer Ignore", new MemoryStream([1, 0, 0, 0]));
            System.Windows.Clipboard.SetDataObject(data, true);
            return true;
        });
        if (AppWindow.Of(hwnd) is not { } app) return (false, "the window is gone");
        string[] marks = ["ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard"];
        var missing = new List<string>();
        var threw = false;
        try
        {
            await Task.Run(() =>
            {
                using var trip = Paster.Paste("never", app, () =>
                {
                    missing.AddRange(marks.Where(m => !IsClipboardFormatAvailable(RegisterClipboardFormatW(m))));
                    throw new InvalidOperationException("another window");
                }, default);
            });
        }
        catch (InvalidOperationException e) { threw = e.Message == "another window"; }
        var back = await Settled(() => Text().Result == Owners, 2000);
        var mark = IsClipboardFormatAvailable(RegisterClipboardFormatW("Clipboard Viewer Ignore"));
        var empty = ScreenInputChecks.TextOf(hwnd).Length == 0;
        await Put(Owners);
        return (threw && missing.Count == 0 && back && mark && empty, $"the reason came through: {threw}, marks missing: {string.Join(", ", missing)}, clipboard back: {back}, with its mark: {mark}, Notepad is empty: {empty}");
    });

    /// <summary>A picture without any text, as after a screenshot, is still there after a paste, and so is a vector drawing.</summary>
    public static Task<(bool Ok, string Note)> PicturesComeBack(string outDir) => ScreenInputChecks.WithNotepad(outDir, "", async (hwnd, _) =>
    {
        // As large as the screen of a 5K monitor.
        await Sta(() =>
        {
            using var picture = new System.Drawing.Bitmap(5120, 2880);
            using (var g = System.Drawing.Graphics.FromImage(picture)) g.Clear(System.Drawing.Color.SeaGreen);
            System.Windows.Forms.Clipboard.SetImage(picture);
            return true;
        });
        var state = await EyesOnce.Value.LookAsync(false, default);
        var text = string.Join(" ", Enumerable.Range(1, 40).Select(i => $"word{i}"));
        var clock = Stopwatch.StartNew();
        var done = await HandsOnce.Value.DoAsync(new Step.Type(null, text), state, null, default);
        var ms = clock.ElapsedMilliseconds;
        var size = await Sta(() => { using var back = System.Windows.Forms.Clipboard.GetImage(); return back is null ? "none" : $"{back.Width}x{back.Height}"; });
        var wrote = await Settled(() => ScreenInputChecks.TextOf(hwnd) == text, 3000);

        var drew = await Sta(() =>
        {
            var dc = CreateEnhMetaFileW(0, null, 0, null);
            Rectangle(dc, 10, 10, 200, 100);
            var drawing = CloseEnhMetaFile(dc);
            using var owner = new System.Windows.Forms.Form();
            if (!OpenClipboard(owner.Handle)) throw new COMException("the clipboard is not free");
            try { EmptyClipboard(); return SetClipboardData(14, drawing) != 0; } finally { CloseClipboard(); }
        });
        state = await EyesOnce.Value.LookAsync(false, default);
        await HandsOnce.Value.DoAsync(new Step.Type(null, " " + text), state, null, default);
        var drawn = IsClipboardFormatAvailable(14);
        await Put(Owners);
        return (done.Ok && wrote && size == "5120x2880" && drew && drawn, $"{done.Fact} in {ms} ms, the picture afterwards: {size}, the drawing: {(drew ? drawn ? "there" : "GONE" : "could not be made")}");
    });

    /// <summary>
    /// A notification of another program comes up over the spot while the pointer is on its way. It never gets to the front, so only a look
    /// under the point shows it. Cue must not click it.
    /// </summary>
    public static Task<(bool Ok, string Note)> NotificationOverTheSpot(string outDir) => ScreenInputChecks.WithNotepad(outDir, "some text", async (hwnd, _) =>
    {
        if (InputNative.SystemParametersInfoBool(InputNative.SPI_GETCLIENTAREAANIMATION, 0, out var on, 0) && on == 0) return (true, "not staged: animations are off here, so the pointer is there at once");
        var id = "cue-check-" + Guid.NewGuid().ToString("N");
        using var go = new EventWaitHandle(false, EventResetMode.ManualReset, id);
        var script = $$"""
            Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @'
            using System; using System.Drawing; using System.Runtime.InteropServices; using System.Threading; using System.Windows.Forms;
            public class Note : Form
            {
                [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
                [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
                protected override bool ShowWithoutActivation { get { return true; } }
                protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000088; return p; } }
                public Note()
                {
                    Text = "Cue note"; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Location = new Point(-4000, -4000); BackColor = Color.Orange;
                    MouseDown += delegate { Text = "Cue note clicked"; };
                    Shown += delegate { var h = Handle; var t = new Thread(delegate()
                    {
                        EventWaitHandle.OpenExisting("{{id}}").WaitOne(60000);
                        Point was, now; GetCursorPos(out was);
                        do { Thread.Sleep(1); GetCursorPos(out now); } while (Math.Abs(now.X - was.X) + Math.Abs(now.Y - was.Y) < 5);
                        SetWindowPos(h, new IntPtr(-1), 0, 0, 5000, 3000, 0x10);
                    }); t.IsBackground = true; t.Start(); };
                }
            }
            '@
            [System.Windows.Forms.Application]::Run((New-Object Note))
            """;
        using var process = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-STA", "-WindowStyle", "Hidden", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script.ReplaceLineEndings("\r\n"))) }, UseShellExecute = false })!;
        try
        {
            nint note = 0;
            if (!await Settled(() => (note = FindWindowW(null, "Cue note")) != 0, 40_000) || !await ScreenInputChecks.Front(hwnd)) return (false, "the test windows did not open");
            await Task.Delay(300);
            var state = await EyesOnce.Value.LookAsync(false, default);
            if (state.Controls.FirstOrDefault(c => c.Role == "textarea") is not { } area) return (false, "Notepad has no text area");
            System.Windows.Forms.Cursor.Position = new((int)area.Box.X + 5, (int)area.Box.Y + 5);
            await Task.Delay(100);
            go.Set();
            await Task.Delay(150);
            var result = await HandsOnce.Value.DoAsync(new Step.Click(area.N, area.Label), state, null, default);
            await Task.Delay(300);
            var title = ScreenInputChecks.TitleOf(note);
            return (!result.Ok && title == "Cue note", $"{result.Fact}; the notification was {(title == "Cue note" ? "not " : "")}clicked");
        }
        finally { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
    });

    // ---- small things ----------------------------------------------------------------------------------------------

    private static async Task<bool> Settled(Func<bool> yes, int ms)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms) { if (await Task.Run(yes)) return true; await Task.Delay(60); }
        return false;
    }

    private static Task Put(string text) => Sta(() => { System.Windows.Clipboard.SetDataObject(text, true); return true; });
    private static Task<string> Text() => Sta(System.Windows.Clipboard.GetText);

    private static Task<T> Sta<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            for (int i = 0; ; i++)
                try { done.SetResult(work()); return; }
                catch (COMException) when (i < 20) { Thread.Sleep(50); }
                catch (Exception e) { done.SetException(e); return; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string? cls, string title);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateEnhMetaFileW(nint dc, string? file, nint rect, string? about);
    [DllImport("gdi32.dll")] private static extern nint CloseEnhMetaFile(nint dc);
    [DllImport("gdi32.dll")] private static extern bool Rectangle(nint dc, int left, int top, int right, int bottom);
}
