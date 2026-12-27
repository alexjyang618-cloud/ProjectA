// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Cue.Core;
using Cue.Core.Pc;
using Microsoft.Win32;
using static Cue.App.Pc.PcNative;

namespace Cue.App.Pc;

/// <summary>
/// Starts apps, files and pages the way a double click does, and comes back once the window is there and in front, because the next
/// step will want to use it. An app that is slow to appear is reported as still opening, not waited for.
/// </summary>
internal static class Launcher
{
    /// <summary>How long a new window may take before Cue goes on without it.</summary>
    private const int AppMs = 6000, FileMs = 4000, PageMs = 4000, FirstPageMs = 7500;

    // ---- apps ----

    public static async Task<StepResult> AppAsync(AppEntry app, bool fresh, bool isPrivate, CancellationToken ct)
    {
        var name = Words.Short(app.Name, 50);
        if (!fresh && WindowOf(app) is { } open)
        {
            if (IsHungAppWindow(open)) return StepResult.Miss($"{name} is open but not responding");
            if (await Desk.RaiseAsync(open, ct)) return StepResult.Did($"brought {name} to the front");
            // Starting it once more would only leave the owner with two of them.
            // An administrator's program is the exception: Task Manager comes forward by itself when it is started again.
            if (!Blocked(open)) return StepResult.Miss($"{name} is open, but Windows did not let Cue bring it to the front");
        }
        var args = fresh ? OpenTarget.WindowSwitch(app.Exe, isPrivate) : "";
        // Never a normal window when a private one was asked for: some ways to start an app take no switches.
        if (isPrivate && (args.Length == 0 || app.Kind == AppKind.Shell || SelfElevated)) return StepResult.Miss($"Cue does not know how to open a private window in {name}");

        var before = Desk.All().ToHashSet();
        // Asked for again because it is slow: one is enough.
        var again = !fresh && !IsUnknown(app) && Slow.TryGetValue(app.Target, out var since) && Environment.TickCount64 - since < 30_000;
        var start = again ? Task.FromResult(0) : Start(app, args);
        _ = start.ContinueWith(_ => Slow.TryRemove(app.Target, out var _), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < AppMs)
        {
            ct.ThrowIfCancellationRequested();
            if (start.IsFaulted) return Failed(start.Exception!.InnerException!, name);
            var pid = start.IsCompletedSuccessfully ? start.Result : 0;
            // Some apps start another program that shows the window. After a while any new window is taken to be the app's.
            var found = Desk.All().FirstOrDefault(w => !before.Contains(w) && !ClassName(w).Contains("Splash", StringComparison.OrdinalIgnoreCase) && (Belongs(app, w) || Opens(app, w) || (pid != 0 && IsFrom(w, pid)) || ((IsUnknown(app) || clock.ElapsedMilliseconds > 2500) && start.IsCompleted)));
            // A single-window app shows the window it had; that one is not new.
            if (found == 0 && !fresh && start.IsCompleted && GetForegroundWindow() is var front && before.Contains(front) && Belongs(app, front)) found = front;
            if (found != 0)
            {
                Slow.TryRemove(app.Target, out _);
                return await ThereAsync(found, isPrivate ? $"opened a private window in {name}" : fresh ? $"opened a new {name} window" : $"opened {name}", ct);
            }
            await Task.Delay(clock.ElapsedMilliseconds < 1000 ? 20 : 60, ct);
        }
        if (!again) Slow[app.Target] = Environment.TickCount64;
        return again ? StepResult.Did($"{name} is still starting; its window is not there yet") : Waiting(start.IsCompleted, name);
    }

    /// <summary>Apps that were started and showed no window in time, with the moment.</summary>
    private static readonly ConcurrentDictionary<string, long> Slow = new();

    /// <summary>A window that Cue asked for is there: to the front with it.</summary>
    private static async Task<StepResult> ThereAsync(nint w, string done, CancellationToken ct)
    {
        Desk.JustOpened(w);
        return StepResult.Did(await Desk.RaiseAsync(w, ct) ? done : done + "; it is behind another window");
    }

    /// <summary>The newest used window of an app that already runs, or null.</summary>
    internal static nint? WindowOf(AppEntry app)
    {
        var all = Desk.All().Where(w => Belongs(app, w)).ToList();
        return all.Count == 0 ? null : all.FirstOrDefault(w => !IsIconic(w)) is var shown && shown != 0 ? shown : all[0];
    }

    /// <summary>Nothing is known that its windows could be told by.</summary>
    private static bool IsUnknown(AppEntry app) => (app.Exe.Length == 0 || AppCatalog.IsStub(app.Exe)) && app.AppId.Length == 0;

    private static bool Belongs(AppEntry app, nint w)
    {
        if (app.Exe == "explorer.exe") return IsFolder(w) && !IsControlPanel(w);
        if (app.Exe == "control.exe") return IsControlPanel(w);
        var byExe = app.Exe.Length > 0 && !AppCatalog.IsStub(app.Exe) && Desk.ExeOf(w) == app.Exe;
        if (byExe && !app.AppId.Contains("_crx_"))
            // Installed web apps are windows of the browser too, but not the browser.
            return !Desk.AppIdOf(w).Contains("_crx_", StringComparison.Ordinal);
        if (app.AppId.Length == 0) return false;
        var id = Desk.AppIdOf(w);
        // Edge installs web apps as Store apps, and their windows may carry an id of the browser's own instead. Their title starts with the name.
        return id.Equals(app.AppId, StringComparison.OrdinalIgnoreCase) || (app.Kind == AppKind.Store && id.Contains("_crx_", StringComparison.Ordinal) && Title(w).StartsWith(app.Name, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsFolder(nint w) => ClassName(w) == "CabinetWClass" && Desk.ExeOf(w) == "explorer.exe";
    private static bool IsControlPanel(nint w) => IsFolder(w) && Title(w) is var title && (title.StartsWith("Control Panel", StringComparison.Ordinal) || title.StartsWith("All Control Panel Items", StringComparison.Ordinal));

    /// <summary>A new window that is the app's although it carries no sign of it: right after the start such a window can only be that.</summary>
    private static bool Opens(AppEntry app, nint w) =>
        Title(w).Equals(app.Name, StringComparison.OrdinalIgnoreCase)
        || (app.Exe == "control.exe" && IsFolder(w))
        // Windows 11 shows consoles inside Terminal.
        || (app.Exe is "cmd.exe" or "powershell.exe" or "pwsh.exe" or "wsl.exe" && ClassName(w) is "CASCADIA_HOSTING_WINDOW_CLASS" or "ConsoleWindowClass");

    /// <summary>The window belongs to the started process or to one that it started.</summary>
    private static bool IsFrom(nint w, int pid)
    {
        var at = Desk.AppPid(w);
        if (at == pid) return true;
        var parents = Parents();
        for (int i = 0; i < 6 && parents.TryGetValue(at, out at) && at > 4; i++) if (at == pid) return true;
        return false;
    }

    /// <summary>Starts it and gives the process id, or 0 when Windows does not tell.</summary>
    private static Task<int> Start(AppEntry app, string args) => Sta.Run("start", () => app.Kind switch
    {
        // "In a new window" is understood by the program itself, not by the way Windows starts a packaged app.
        AppKind.Store => args.Length > 0 && PackagedAlias.Of(app.Exe) is { } alias ? Execute(alias, args) : Activate(app.Target, args),
        AppKind.Shell => Execute(@"shell:AppsFolder\" + app.Target, ""),
        _ => Execute(app.Target, args),
    });

    /// <summary>
    /// The same as a double click. An app that needs administrator rights brings up Windows' own question. Should Cue itself run as
    /// administrator, Explorer starts it instead: what Cue opens never gets those rights silently.
    /// </summary>
    private static int Execute(string target, string args)
    {
        AllowSetForegroundWindow(ASFW_ANY);
        var info = SelfElevated
            ? new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{target}\"")
            : new ProcessStartInfo(target, args) { UseShellExecute = true, WorkingDirectory = StartIn(target) };
        using var p = Process.Start(info);
        try { return p?.Id ?? 0; } catch (InvalidOperationException) { return 0; }
    }

    /// <summary>A file starts in its own folder, as in Explorer. A shortcut brings its own.</summary>
    private static string StartIn(string target) =>
        target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? "" : target.Length > 3 && target[1] == ':' && Path.GetDirectoryName(target) is { Length: > 0 } dir ? dir : Folders.Home;

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string? arguments, int options, out uint pid);
    }

    private static int Activate(string id, string args)
    {
        AllowSetForegroundWindow(ASFW_ANY);
        try
        {
            var manager = Activator.CreateInstance(Type.GetTypeFromCLSID(new("45BA127D-10A8-46EA-8AB7-56EA9078943C"), true)!)!;
            try { if (((IApplicationActivationManager)manager).ActivateApplication(id, args.Length > 0 ? args : null, 0, out var pid) >= 0) return (int)pid; }
            finally { Marshal.ReleaseComObject(manager); }
        }
        catch (COMException e) { Log.Error("activate", e); }
        return Execute(@"shell:AppsFolder\" + id, "");
    }

    // ---- files, folders, settings ----

    /// <summary>Opens a file or folder that is known to exist, with its default app. A folder that is open already comes to the front.</summary>
    public static async Task<StepResult> PathAsync(string path, bool fresh, CancellationToken ct)
    {
        var name = Words.Short(path.TrimEnd('\\') is { Length: > 2 } p ? AppCatalog.FileName(p) : path);
        if (!fresh && await FolderWindowAsync(path, ct) is not 0 and var open && await Desk.RaiseAsync(open, ct)) return StepResult.Did($"brought the {name} folder to the front");
        return await OpenAsync(path, name, FileMs, New(fresh, w => Shows(w, path)), ct);
    }

    /// <summary>When a second window is wanted, the ones that are there already are not it.</summary>
    private static Func<nint, bool> New(bool fresh, Func<nint, bool> shows)
    {
        if (!fresh) return shows;
        var there = Desk.All().ToHashSet();
        return w => !there.Contains(w) && shows(w);
    }

    public static Task<StepResult> SettingsAsync(string address, string name, CancellationToken ct) => OpenAsync(address, name, FileMs, IsSettings, ct);

    /// <summary>The window belongs to a frame host at first, and the app moves in later. The id is there from the start.</summary>
    private static bool IsSettings(nint w) => Desk.AppIdOf(w).StartsWith("windows.immersivecontrolpanel", StringComparison.OrdinalIgnoreCase)
        || Desk.ExeOf(w) == "systemsettings.exe" || (ClassName(w) == "ApplicationFrameWindow" && Title(w) == "Settings");

    /// <summary>The window of Windows Settings, or 0 when there is none.</summary>
    public static nint SettingsWindow() => Desk.All().FirstOrDefault(IsSettings);

    /// <summary>Opens one of the shell's own folders, such as shell:RecycleBinFolder.</summary>
    /// <param name="title">What its window is called.</param>
    public static async Task<StepResult> ShellAsync(string address, string name, string title, bool fresh, CancellationToken ct)
    {
        bool Mine(nint w) => IsFolder(w) && Title(w).StartsWith(title, StringComparison.OrdinalIgnoreCase);
        if (!fresh && Desk.All().FirstOrDefault(Mine) is not 0 and var open && await Desk.RaiseAsync(open, ct)) return StepResult.Did($"brought {name} to the front");
        return await OpenAsync(address, name, FileMs, New(fresh, Mine), ct);
    }

    /// <summary>The Explorer window that shows this folder in front of its tabs, or 0. Asks Explorer only when a title fits.</summary>
    private static async Task<nint> FolderWindowAsync(string path, CancellationToken ct)
    {
        var maybe = Desk.All().Where(w => ClassName(w) == "CabinetWClass" && Shows(w, path)).ToList();
        if (maybe.Count == 0) return 0;
        try { return await Sta.Run("folders", () => Showing(path, maybe)).WaitAsync(TimeSpan.FromSeconds(1), ct); }
        // Then it opens once more, which is better than not at all.
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("folders", e); return 0; }
    }

    private static nint Showing(string path, List<nint> maybe)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
        try
        {
            dynamic windows = shell.Windows();
            int count = Math.Min(60, (int)windows.Count);
            for (int i = 0; i < count; i++)
                // One that closes at this moment has nothing to say any more.
                try
                {
                    dynamic? one = windows.Item(i);
                    if (one is null || !maybe.Contains((nint)Convert.ToInt64((object)one.HWND))) continue;
                    if ((string?)one.Document.Folder.Self.Path is { } shown && shown.TrimEnd('\\').Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return (nint)Convert.ToInt64((object)one.HWND);
                }
                catch (Exception e) when (e is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
            return 0;
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    /// <summary>The window's title names the file: apps that show several files in one window get no new window.</summary>
    private static bool Shows(nint w, string path)
    {
        var name = AppCatalog.FileName(path.TrimEnd('\\'));
        var stem = name.LastIndexOf('.') is > 0 and var dot ? name[..dot] : name;
        return stem.Length > 0 && Title(w).Contains(stem, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<StepResult> OpenAsync(string target, string name, int most, Func<nint, bool> shows, CancellationToken ct)
    {
        var before = Desk.All().ToHashSet();
        var start = Sta.Run("open", () => Execute(target, ""));
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < most)
        {
            ct.ThrowIfCancellationRequested();
            if (start.IsFaulted) return Failed(start.Exception!.InnerException!, name);
            if (start.IsCompleted)
            {
                var all = Desk.All();
                var fits = all.FirstOrDefault(w => shows(w) && (!before.Contains(w) || Desk.InFront(w) || clock.ElapsedMilliseconds > 700));
                if (fits == 0 && clock.ElapsedMilliseconds > 1200) fits = all.FirstOrDefault(w => !before.Contains(w));
                if (fits != 0) return await ThereAsync(fits, Desk.ExeOf(fits) == "openwith.exe" ? $"Windows is asking which app should open {name}" : $"opened {name}", ct);
            }
            await Task.Delay(clock.ElapsedMilliseconds < 1000 ? 20 : 60, ct);
        }
        return start.IsCompleted ? StepResult.Did($"opened {name}; its window is not there yet") : Waiting(false, name);
    }

    // ---- pages ----

    /// <summary>Opens an address in the default browser, or in the app its scheme belongs to, and brings that to the front.</summary>
    /// <param name="done">What the result says: "searched YouTube for ...".</param>
    public static async Task<StepResult> PageAsync(string url, string done, CancellationToken ct)
    {
        var scheme = url[..url.IndexOf(':')];
        var exe = HandlerOf(scheme);
        // Store apps have no program there; "spotify" belongs to spotify.exe all the same.
        if (exe.Length == 0 && scheme is not ("http" or "https")) exe = scheme + ".exe";
        bool Mine(nint w) => exe.Length > 0 && Desk.ExeOf(w) == exe && !Desk.AppIdOf(w).Contains("_crx_", StringComparison.Ordinal);
        var before = Desk.All();
        var top = before.FirstOrDefault(Mine);
        var title = top != 0 ? Title(top) : "";
        var ahead = top != 0 && Desk.InFront(top);
        // A browser that was not running takes some seconds, and nothing can go on without it.
        var most = top != 0 ? PageMs : FirstPageMs;
        var start = Sta.Run("page", () => Execute(url, ""));
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < most)
        {
            ct.ThrowIfCancellationRequested();
            if (start.IsFaulted) return Failed(start.Exception!.InnerException!, "that page");
            if (start.IsCompleted)
            {
                // Without a known browser there is nothing to look for.
                if (exe.Length == 0 && clock.ElapsedMilliseconds > 800) return StepResult.Did(done);
                var now = Desk.All().FirstOrDefault(Mine);
                // The page is there when the browser has another window or another title, or has come forward by itself. A page that
                // looks the same as the one before gets a moment.
                if (now != 0 && (now != top || Title(now) != title || (!ahead && Desk.InFront(now)) || clock.ElapsedMilliseconds > 900)) return await ThereAsync(now, done, ct);
                // Some handlers only pass the address on, so the window is another program's.
                if (now == 0 && clock.ElapsedMilliseconds > 1200 && Desk.All().FirstOrDefault(w => !before.Contains(w)) is var other && other != 0) return await ThereAsync(other, done, ct);
            }
            await Task.Delay(25, ct);
        }
        return start.IsCompleted ? StepResult.Did($"{done}; the browser is still starting") : Waiting(false, "the browser");
    }

    /// <summary>True when an installed app takes addresses of this scheme, such as "spotify".</summary>
    public static bool Handles(string scheme)
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey(scheme);
            return key?.GetValue("URL Protocol") is not null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    // ---- when it does not work ----

    private static StepResult Failed(Exception e, string name)
    {
        if (e is not Win32Exception w) { Log.Error("open", e); return StepResult.Miss($"Windows could not open {name}"); }
        return StepResult.Miss(w.NativeErrorCode switch
        {
            ERROR_CANCELLED => $"{name} was not opened: Windows asked for permission and the answer was no",
            ERROR_NO_ASSOCIATION => $"no app on this PC is set to open {name}",
            2 or 3 => $"{name} is not where it should be; it may have been moved or uninstalled",
            ERROR_ACCESS_DENIED => $"Windows does not allow opening {name}",
            1260 or 225 => $"Windows blocked {name} for security",
            _ => $"Windows could not open {name}",
        });
    }

    private static StepResult Waiting(bool started, string name)
    {
        if (started) return StepResult.Did($"started {name}; it is still loading");
        var asking = Process.GetProcessesByName("consent");
        foreach (var p in asking) p.Dispose();
        return StepResult.Did(asking.Length > 0 ? $"started {name}; Windows is asking for permission, which only the owner can give" : $"started {name}; Windows is still busy with it or is asking something");
    }

    // ---- the process tree ----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public nint th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(nint snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(nint snapshot, ref PROCESSENTRY32W entry);

    /// <summary>Process id to the id of the process that started it.</summary>
    private static Dictionary<int, int> Parents()
    {
        var map = new Dictionary<int, int>();
        var snap = CreateToolhelp32Snapshot(2, 0);
        if (snap is 0 or -1) return map;
        try
        {
            var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            for (var ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e)) map[(int)e.th32ProcessID] = (int)e.th32ParentProcessID;
        }
        finally { CloseHandle(snap); }
        return map;
    }
}
