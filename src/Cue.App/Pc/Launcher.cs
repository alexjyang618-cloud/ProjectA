// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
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
    private const int AppMs = 6000, FileMs = 4000, PageMs = 4000;

    // ---- apps ----

    public static async Task<StepResult> AppAsync(AppEntry app, bool fresh, bool isPrivate, CancellationToken ct)
    {
        var name = Words.Short(app.Name, 50);
        if (!fresh && WindowOf(app) is { } open)
        {
            if (IsHungAppWindow(open)) return StepResult.Miss($"{name} is open but not responding");
            if (await Desk.RaiseAsync(open, ct)) return StepResult.Did($"brought {name} to the front");
        }
        var args = fresh ? OpenTarget.WindowSwitch(app.Exe, isPrivate) : "";
        // Never a normal window when a private one was asked for: some ways to start an app take no switches.
        if (isPrivate && (args.Length == 0 || app.Kind == AppKind.Shell || SelfElevated)) return StepResult.Miss($"Cue does not know how to open a private window in {name}");

        var before = Desk.All().ToHashSet();
        var start = Start(app, args);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < AppMs)
        {
            ct.ThrowIfCancellationRequested();
            if (start.IsFaulted) return Failed(start.Exception!.InnerException!, name);
            var pid = start.IsCompletedSuccessfully ? start.Result : 0;
            // Some apps start another program that shows the window. After a while any new window is taken to be the app's.
            var found = Desk.All().FirstOrDefault(w => !before.Contains(w) && !ClassName(w).Contains("Splash", StringComparison.OrdinalIgnoreCase) && (Belongs(app, w) || (pid != 0 && IsFrom(w, pid)) || ((IsUnknown(app) || clock.ElapsedMilliseconds > 2500) && start.IsCompleted)));
            // A single-window app shows the window it had; that one is not new.
            if (found == 0 && !fresh && start.IsCompleted && GetForegroundWindow() is var front && before.Contains(front) && Belongs(app, front)) found = front;
            if (found != 0)
            {
                await Desk.RaiseAsync(found, ct);
                return StepResult.Did(isPrivate ? $"opened a private window in {name}" : fresh ? $"opened a new {name} window" : $"opened {name}");
            }
            await Task.Delay(clock.ElapsedMilliseconds < 1000 ? 20 : 60, ct);
        }
        return Waiting(start.IsCompleted, name);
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
        if (app.Exe == "explorer.exe") return ClassName(w) == "CabinetWClass" && Desk.ExeOf(w) == "explorer.exe";
        var byExe = app.Exe.Length > 0 && !AppCatalog.IsStub(app.Exe) && Desk.ExeOf(w) == app.Exe;
        if (byExe && !app.AppId.Contains("_crx_"))
            // Installed web apps are windows of the browser too, but not the browser.
            return !Desk.AppIdOf(w).Contains("_crx_", StringComparison.Ordinal);
        return app.AppId.Length > 0 && Desk.AppIdOf(w).Equals(app.AppId, StringComparison.OrdinalIgnoreCase);
    }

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
        AppKind.Store => Activate(app.Target, args),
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

    /// <summary>Opens a file or folder that is known to exist, with its default app.</summary>
    public static async Task<StepResult> PathAsync(string path, CancellationToken ct)
    {
        var name = Words.Short(path.TrimEnd('\\') is { Length: > 2 } p ? AppCatalog.FileName(p) : path);
        return await OpenAsync(path, name, FileMs, w => Shows(w, path), ct);
    }

    /// <summary>Opens a shell address (shell:RecycleBinFolder) or a settings page.</summary>
    public static Task<StepResult> ShellAsync(string address, string name, CancellationToken ct) => OpenAsync(address, name, FileMs,
        address.StartsWith("ms-settings:", StringComparison.Ordinal) ? w => Desk.ExeOf(w) == "systemsettings.exe" : w => ClassName(w) == "CabinetWClass", ct);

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
                if (fits != 0)
                {
                    await Desk.RaiseAsync(fits, ct);
                    return StepResult.Did($"opened {name}");
                }
            }
            await Task.Delay(clock.ElapsedMilliseconds < 1000 ? 20 : 60, ct);
        }
        return start.IsCompleted ? StepResult.Did($"asked Windows to open {name}; no window for it has appeared yet") : Waiting(false, name);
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
        var start = Sta.Run("page", () => Execute(url, ""));
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < PageMs)
        {
            ct.ThrowIfCancellationRequested();
            if (start.IsFaulted) return Failed(start.Exception!.InnerException!, "that page");
            if (start.IsCompleted)
            {
                // Without a known browser there is nothing to look for.
                if (exe.Length == 0 && clock.ElapsedMilliseconds > 800) return StepResult.Did(done);
                var now = Desk.All().FirstOrDefault(Mine);
                // The page is there when the browser has another window or another title; a page that looks the same gets a moment.
                if (now != 0 && (now != top || Title(now) != title || clock.ElapsedMilliseconds > 900))
                {
                    await Desk.RaiseAsync(now, ct);
                    return StepResult.Did(done);
                }
                // Some handlers only pass the address on, so the window is another program's.
                if (now == 0 && clock.ElapsedMilliseconds > 1200 && Desk.All().FirstOrDefault(w => !before.Contains(w)) is var other && other != 0)
                {
                    await Desk.RaiseAsync(other, ct);
                    return StepResult.Did(done);
                }
            }
            await Task.Delay(25, ct);
        }
        return start.IsCompleted ? StepResult.Did($"{done}, but no window for it has appeared yet") : Waiting(false, "the browser");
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
        if (started) return StepResult.Did($"started {name}; its window is not there yet");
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
