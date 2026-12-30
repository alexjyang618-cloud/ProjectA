// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Cue.Core;
using Cue.Core.Pc;
using Microsoft.Win32;

namespace Cue.App.Pc;

/// <summary>One look at everything that can be started: the Start menu of all users and of this one, and the apps folder of the shell.</summary>
internal static class AppScan
{
    public static string[] MenuFolders =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
        Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
    ];

    /// <summary>Call on an STA thread. A part that fails is left out; the rest still counts.</summary>
    public static AppCatalog Run()
    {
        var found = new List<AppEntry>();
        foreach (var root in MenuFolders.Where(Directory.Exists)) Part("menu", () => Menu(root, found));
        Part("apps folder", () => AppsFolder(found));
        Part("built in", () => BuiltIn(found));
        var uses = new Dictionary<string, double>();
        Part("uses", () => Uses(uses));
        return AppCatalog.Build(found, uses);
    }

    private static void Part(string name, Action work) { try { work(); } catch (Exception e) { Log.Error("apps." + name, e); } }

    private static void Menu(string root, List<AppEntry> found)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 };
        foreach (var file in Directory.EnumerateFiles(root, "*.*", options))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var (target, args) = Shortcut(file);
                // An advertised shortcut names an icon in the installer's folder, not a program.
                var exe = target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !target.Contains(@"\Installer\{", StringComparison.OrdinalIgnoreCase) ? AppCatalog.RealExe(target, args) : "";
                // Shortcuts to text files, pages and folders are manuals and the like.
                var shown = exe.Length > 0 || target.Length == 0 || Path.GetExtension(target).ToLowerInvariant() is ".exe" or ".msc" or ".cpl" or ".bat" or ".cmd" or "";
                found.Add(new(ShownName(file) ?? name, AppKind.Shortcut, file) { Exe = exe, Args = args, Shown = shown, Extra = file.Contains(@"\Windows Kits\", StringComparison.OrdinalIgnoreCase) });
            }
            else if (file.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && Page(file) is { } url)
                found.Add(new(name, AppKind.Link, file) { Shown = !url.IsFile && url.Scheme is not ("http" or "https") });
        }
    }

    /// <summary>Null: it is none, or it cannot be read. One that is locked or belongs to somebody else must not cost the owner the rest of the menu.</summary>
    private static Uri? Page(string file)
    {
        try { return new FileInfo(file).Length < 64_000 ? UrlShortcut.Parse(File.ReadAllText(file)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFOW
    {
        public nint hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint SHGetFileInfoW(string path, uint attributes, ref SHFILEINFOW info, uint size, uint flags);

    /// <summary>The name that Windows shows. Its own shortcuts have others on the disk: "dfrgui" is "Defragment and Optimize Drives".</summary>
    private static string? ShownName(string file)
    {
        var info = new SHFILEINFOW();
        return SHGetFileInfoW(file, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFOW>(), 0x200) != 0 && info.szDisplayName is { Length: > 0 } name
            ? name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name : null;
    }

    private static void BuiltIn(List<AppEntry> found)
    {
        found.Add(new("File Explorer", AppKind.Program, "explorer.exe") { Exe = "explorer.exe" });
        foreach (var (name, exe) in new[]
        {
            ("Notepad", "notepad.exe"), ("Calculator", "calc.exe"), ("Paint", "mspaint.exe"), ("Task Manager", "taskmgr.exe"), ("Command Prompt", "cmd.exe"), ("Control Panel", "control.exe"),
            ("Windows PowerShell", @"WindowsPowerShell\v1.0\powershell.exe"), ("Snipping Tool", "SnippingTool.exe"), ("Character Map", "charmap.exe"), ("Magnifier", "magnify.exe"), ("On-Screen Keyboard", "osk.exe"),
            // On every PC, but not always in the Start menu. A whole path stays as it is.
            ("Microsoft Edge", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe")),
        })
        {
            var path = Path.Combine(Environment.SystemDirectory, exe);
            if (File.Exists(path)) found.Add(new(name, AppKind.Program, path) { Exe = Path.GetFileName(exe).ToLowerInvariant() });
        }
    }

    /// <summary>Starts and time in front, from Explorer's own count.</summary>
    private static void Uses(Dictionary<string, double> uses)
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist");
        if (root is null) return;
        var now = DateTime.UtcNow;
        foreach (var id in root.GetSubKeyNames())
        {
            using var count = root.OpenSubKey(id + @"\Count");
            if (count is null) continue;
            foreach (var name in count.GetValueNames())
                if (count.GetValue(name) is byte[] data && UserAssist.Score(data, now) is > 0 and var score)
                {
                    var key = UserAssist.Key(name);
                    uses[key] = Math.Max(uses.GetValueOrDefault(key), score);
                }
        }
    }

    // ---- COM by hand ----

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(nint pbc, ref Guid bhid, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        void GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint kind, out nint name);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, out IShellItem item, out uint fetched);
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint findData, uint flags);
        void GetIDList(out nint pidl);
        void SetIDList(nint pidl);
        void GetDescription([MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetArguments([MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
    }

    [DllImport("shell32.dll", PreserveSig = false)]
    private static extern void SHGetKnownFolderItem(ref Guid folder, uint flags, nint token, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object item);

    private static readonly Guid AppsFolderId = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58"), EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039"), ShellLinkClass = new("00021401-0000-0000-C000-000000000046");

    /// <summary>The program and arguments behind a shortcut; empty when it names none.</summary>
    private static (string Target, string Args) Shortcut(string file)
    {
        object? link = null;
        try
        {
            link = Activator.CreateInstance(Type.GetTypeFromCLSID(ShellLinkClass, true)!)!;
            ((IPersistFile)link).Load(file, 0);
            var path = new StringBuilder(1024); var args = new StringBuilder(2048);
            ((IShellLinkW)link).GetPath(path, path.Capacity, 0, 0);
            ((IShellLinkW)link).GetArguments(args, args.Capacity);
            return (path.ToString(), args.ToString().Trim());
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { return ("", ""); }
        finally { if (link is not null) Marshal.ReleaseComObject(link); }
    }

    private static void AppsFolder(List<AppEntry> found)
    {
        Guid folder = AppsFolderId, item = typeof(IShellItem).GUID, bhid = EnumItems, iid = typeof(IEnumShellItems).GUID;
        SHGetKnownFolderItem(ref folder, 0, 0, ref item, out var o);
        var root = (IShellItem)o;
        root.BindToHandler(0, ref bhid, ref iid, out var e);
        var items = (IEnumShellItems)e;
        try
        {
            for (int n = 0; n < 3000 && items.Next(1, out var app, out var got) == 0 && got == 1; n++)
            {
                // The shown name, and the name the shell opens it by: the AUMID for packaged apps, else an id or a path.
                string name = Name(app, 0), id = Name(app, 0x80018001);
                Marshal.ReleaseComObject(app);
                if (name.Length == 0 || id.Length == 0) continue;
                if (id.Contains('!')) { found.Add(new(name, AppKind.Store, id) { AppId = id, Exe = PackagedBrowsers.ExeOf(id) ?? "" }); continue; }
                var isPath = id.Contains('\\');
                var web = Uri.TryCreate(id, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";
                var manual = isPath && !id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !id.EndsWith(".msc", StringComparison.OrdinalIgnoreCase);
                // An id that Windows made up for a shortcut is on no window.
                var madeUp = isPath || id.StartsWith("Microsoft.AutoGenerated.", StringComparison.OrdinalIgnoreCase);
                found.Add(new(name, AppKind.Shell, id) { Exe = isPath && id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? AppCatalog.FileName(id) : "", AppId = madeUp ? "" : id, Shown = !web && !manual });
            }
        }
        finally { Marshal.ReleaseComObject(items); Marshal.ReleaseComObject(root); }
    }

    private static string Name(IShellItem item, uint kind)
    {
        if (item.GetDisplayName(kind, out var p) != 0 || p == 0) return "";
        try { return Marshal.PtrToStringUni(p) ?? ""; } finally { Marshal.FreeCoTaskMem(p); }
    }
}
