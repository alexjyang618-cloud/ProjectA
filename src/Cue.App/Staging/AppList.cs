// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Cue.Core;
using Cue.App.Pc;
using Cue.Core.Scenes;
using Microsoft.Win32;

namespace Cue.App.Staging;

/// <summary>An app in the Start menu. Id opens it through shell:AppsFolder; Path is its program, when it has one of its own.</summary>
internal sealed record InstalledApp(string Name, string Id, string Path)
{
    public string Exe => System.IO.Path.GetFileName(Path).ToLowerInvariant();
}

/// <summary>
/// The installed apps, as Windows lists them for the Start menu: desktop programs, Store apps and installed web apps.
/// Joins a running window to the name people use for its app, and that name back to something that can be started.
/// </summary>
internal sealed class AppList
{
    private readonly Lock gate = new();
    private Task<IReadOnlyList<InstalledApp>>? loading;
    private long loadedAt;

    private static readonly Dictionary<string, string> Alias = new()
    {
        ["files"] = "file explorer", ["explorer"] = "file explorer", ["windows explorer"] = "file explorer", ["chrome"] = "google chrome", ["edge"] = "microsoft edge",
        ["code"] = "visual studio code", ["vs code"] = "visual studio code", ["vscode"] = "visual studio code", ["browser"] = "microsoft edge", ["teams"] = "microsoft teams", ["to do"] = "microsoft to do",
        ["store"] = "microsoft store", ["cmd"] = "command prompt", ["windows terminal"] = "terminal", ["windows clock"] = "clock", ["alarms"] = "clock", ["alarms & clock"] = "clock", ["timer"] = "clock",
    };

    /// <summary>Helpers that start another program and go away. Their name says nothing about the window that comes.</summary>
    private static readonly HashSet<string> Stubs = new(StringComparer.OrdinalIgnoreCase) { "update.exe", "chrome_proxy.exe", "msedge_proxy.exe", "brave_proxy.exe", "explorer.exe", "cmd.exe", "rundll32.exe", "launcher.exe", "steam.exe" };

    /// <summary>The list, read once in the background. Waits only as long as allowed and then gives what there is.</summary>
    public async Task<IReadOnlyList<InstalledApp>> GetAsync(TimeSpan most, CancellationToken ct, bool again = false)
    {
        Task<IReadOnlyList<InstalledApp>> task;
        lock (gate)
        {
            var old = Environment.TickCount64 - loadedAt > 30_000;
            if (loading is null || loading.IsCompletedSuccessfully && (loading.Result.Count == 0 || again) && old)
            {
                loadedAt = Environment.TickCount64;
                loading = Limited.Sta("apps", TimeSpan.FromSeconds(20), (IReadOnlyList<InstalledApp>)[], Load, CancellationToken.None);
            }
            task = loading;
        }
        try { return await task.WaitAsync(most, ct); }
        catch (TimeoutException) { return []; }
    }

    /// <summary>By a name as people say it: "Word", "vs code", "spotify".</summary>
    public static InstalledApp? Find(IReadOnlyList<InstalledApp> apps, string name)
    {
        var key = Key(name);
        if (key.Length == 0) return null;
        if (apps.FirstOrDefault(a => Key(a.Name) == key) is { } exact) return exact;
        if (Alias.TryGetValue(key, out var other) && apps.FirstOrDefault(a => Key(a.Name) == other) is { } alias) return alias;
        if (key.Length < 3) return null;
        // "Outlook" for "Outlook (new)", "Acrobat" for "Adobe Acrobat". The shortest name has the least that was not asked for.
        return apps.Where(a => Key(a.Name).StartsWith(key + " ", StringComparison.Ordinal)).MinBy(a => a.Name.Length)
            ?? apps.Where(a => (" " + Key(a.Name) + " ").Contains(" " + key + " ", StringComparison.Ordinal)).MinBy(a => a.Name.Length)
            ?? apps.FirstOrDefault(a => a.Exe == key.Replace(" ", "") + ".exe");
    }

    /// <summary>The app a window belongs to: by its taskbar id, else by its program.</summary>
    public static InstalledApp? Of(IReadOnlyList<InstalledApp> apps, string aumid, string path, string exe)
    {
        if (aumid.Length > 0 && apps.FirstOrDefault(a => a.Id.Equals(aumid, StringComparison.OrdinalIgnoreCase)) is { } byId) return byId;
        if (exe.Length == 0) return null;
        return apps.Where(a => a.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).MinBy(a => a.Name.Length)
            ?? (Stubs.Contains(exe) ? null : apps.Where(a => a.Exe == exe).MinBy(a => a.Name.Length));
    }

    /// <summary>What its window will look like. A stub's own name is left out, so it is not waited for.</summary>
    public static Expected Expect(InstalledApp app) => new(app.Exe == "explorer.exe" && Key(app.Name) == "file explorer" ? "explorer.exe" : Stubs.Contains(app.Exe) ? "" : app.Exe, app.Id, app.Name);

    private static string Key(string s) => string.Join(' ', s.ToLowerInvariant().Replace('-', ' ').Replace("®", "").Replace("™", "").Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Where a program is: next to a running copy, where its installer registered it, or from the Start menu.</summary>
    public static string? PathOf(IReadOnlyList<InstalledApp> apps, string exe)
    {
        if (exe.Length == 0 || exe.IndexOfAny(['\\', '/', ':', '"']) >= 0) return null;
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                if (key?.GetValue(null) is string s && s.Trim('"') is { Length: > 0 } p && File.Exists(p)) return p;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        if (apps.FirstOrDefault(a => a.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase) && File.Exists(a.Path)) is { } app) return app.Path;
        var windows = Path.Combine(Environment.SystemDirectory, exe);
        if (File.Exists(windows)) return windows;
        if (Titles.IsBrowser(exe) && PackagedAlias.Of(exe) is { } alias) return alias;
        try
        {
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            {
                using (p)
                {
                    if (StagingNative.ExePath(p.Id) is not { } path) continue;
                    // Store apps cannot be started from their own folder, only by the short name Windows keeps for them.
                    if (path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return exe;
                    if (File.Exists(path)) return path;
                }
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return null;
    }

    // ---- reading shell:AppsFolder ------------------------------------------------------------------------------------------

    private static IReadOnlyList<InstalledApp> Load()
    {
        var clock = Stopwatch.StartNew();
        var list = new List<InstalledApp>();
        var folder = AppsFolder;
        var iid = typeof(IShellItem2).GUID;
        SHGetKnownFolderItem(ref folder, 0, 0, ref iid, out var o);
        var root = (IShellItem2)o;
        var bhid = EnumItems;
        var enumId = typeof(IEnumShellItems).GUID;
        root.BindToHandler(0, ref bhid, ref enumId, out var e);
        var items = (IEnumShellItems)e;
        while (list.Count < 2000 && items.Next(1, out var item, out var got) == 0 && got == 1)
        {
            try
            {
                if (Name(item, SIGDN_NORMALDISPLAY) is not { Length: > 0 } name || Name(item, SIGDN_PARENTRELATIVEPARSING) is not { Length: > 0 } id) continue;
                if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new InstalledApp(name, id, Target(item)));
            }
            finally { Marshal.ReleaseComObject(item); }
        }
        Marshal.ReleaseComObject(items);
        Marshal.ReleaseComObject(root);
        Log.Info("scenes apps", $"{list.Count} in {clock.ElapsedMilliseconds} ms");
        return list;
    }

    private static string? Name(IShellItem2 item, uint kind)
    {
        if (item.GetDisplayName(kind, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }

    /// <summary>The program behind a Start menu entry. Store apps have none.</summary>
    private static string Target(IShellItem2 item)
    {
        var key = LinkTarget;
        if (item.GetString(ref key, out var p) != 0) return "";
        try { return Marshal.PtrToStringUni(p) ?? ""; } finally { Marshal.FreeCoTaskMem(p); }
    }

    private static readonly Guid AppsFolder = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58"), EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    private const uint SIGDN_NORMALDISPLAY = 0, SIGDN_PARENTRELATIVEPARSING = 0x80018001;
    // System.Link.TargetParsingPath
    private static readonly StagingNative.PROPERTYKEY LinkTarget = new() { fmtid = new("b9b4b3fc-2b51-4a42-b5d8-324146afcf25"), pid = 2 };

    [DllImport("shell32.dll", PreserveSig = false)]
    private static extern void SHGetKnownFolderItem(ref Guid folder, uint flags, nint token, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object item);

    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        // IShellItem
        void BindToHandler(nint context, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object found);
        void GetParent(nint parent);
        [PreserveSig] int GetDisplayName(uint kind, out nint name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(nint other, uint hint, out int order);
        // IShellItem2, up to the one that is used
        void GetPropertyStore(int flags, ref Guid iid, out nint store);
        void GetPropertyStoreWithCreateObject(int flags, nint create, ref Guid iid, out nint store);
        void GetPropertyStoreForKeys(nint keys, uint count, int flags, ref Guid iid, out nint store);
        void GetPropertyDescriptionList(nint type, ref Guid iid, out nint list);
        void Update(nint context);
        void GetProperty(nint key, nint value);
        void GetCLSID(nint key, nint clsid);
        void GetFileTime(nint key, nint time);
        void GetInt32(nint key, nint number);
        [PreserveSig] int GetString(ref StagingNative.PROPERTYKEY key, out nint text);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, out IShellItem2 item, out uint got);
        void Skip(uint count);
        void Reset();
        void Clone(out IEnumShellItems copy);
    }

    /// <summary>The program that opens web addresses, or files of one kind (".pdf").</summary>
    public static string? DefaultFor(string schemeOrEnding)
    {
        uint size = 1024;
        var sb = new StringBuilder((int)size);
        var flags = StagingNative.ASSOCF_VERIFY | (schemeOrEnding.StartsWith('.') ? 0 : StagingNative.ASSOCF_IS_PROTOCOL);
        var program = StagingNative.AssocQueryStringW(flags, StagingNative.ASSOCSTR_EXECUTABLE, schemeOrEnding, null, sb, ref size) == 0 && sb.Length > 0 ? sb.ToString() : null;
        return (schemeOrEnding.StartsWith('.') ? null : PackagedAlias.HandlerOf(schemeOrEnding, program)) ?? program;
    }
}
