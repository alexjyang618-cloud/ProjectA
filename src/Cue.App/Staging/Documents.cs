// The shortcut reading is adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cue.Core;
using Cue.Core.Scenes;
using Microsoft.Win32;
using static Cue.App.Staging.StagingNative;

namespace Cue.App.Staging;

/// <summary>
/// Finds which file or folder an app window shows. Windows has no general way to ask, so several sources are joined, sure
/// ones first: Office's own objects, the app's command line, the list of open documents, then the names in the Recent folder.
/// Every answer must fit the window's title. Blocking: call it on a worker.
/// </summary>
internal static class Documents
{
    /// <summary>Code editors that keep folders the way VS Code does, with the name of their data folder.</summary>
    private static readonly Dictionary<string, string> Editors = new() { ["code.exe"] = "Code", ["code - insiders.exe"] = "Code - Insiders", ["cursor.exe"] = "Cursor", ["vscodium.exe"] = "VSCodium", ["windsurf.exe"] = "Windsurf" };

    public static bool IsEditor(string exe) => Editors.ContainsKey(exe);
    public static bool IsOffice(string exe) => exe is "winword.exe" or "excel.exe" or "powerpnt.exe";

    /// <summary>The path behind a window from everything that needs no other app to answer.</summary>
    public static string? PathOf(Win w)
    {
        if (Editors.TryGetValue(w.Exe, out var data)) return DocumentPaths.CodeFolder(w.Title, EditorFolders(data));
        var names = Titles.Documents(w.Title);
        if (names.Count == 0) return null;
        // Some editors show the whole path.
        if (names.FirstOrDefault(DocumentPaths.IsFull) is { } whole && Good(whole)) return whole;
        if (CommandLine(w.Pid) is { } line && DocumentPaths.OnCommandLine(line).FirstOrDefault(p => Titles.Shows(w.Title, p) && Good(p)) is { } started) return started;
        if (Running().Select(Local).OfType<string>().FirstOrDefault(p => Titles.Shows(w.Title, p) && Good(p)) is { } open) return open;
        // Only files: a chat called "Downloads" is not the Downloads folder.
        foreach (var name in names) if (Recent(name) is { } recent && File.Exists(recent)) return recent;
        return null;
    }

    /// <summary>Never a program: a scene opens what a window shows, and that must not start anything. Source code is fine, it goes back to its editor.</summary>
    private static bool Good(string path) => (!Titles.IsProgram(path) || Titles.IsSource(path)) && (File.Exists(path) || Directory.Exists(path));

    // ---- Office ------------------------------------------------------------------------------------------------------------

    /// <summary>Asks the Office window itself which document it holds. Needs the kind of thread Office expects.</summary>
    public static string? FromOffice(Win w)
    {
        if (IsHungAppWindow(w.Handle)) return null;
        var cls = w.Exe switch { "winword.exe" => "_WwG", "excel.exe" => "EXCEL7", _ => "paneClassDC" };
        nint pane = 0;
        EnumChildWindows(w.Handle, (h, _) => { if (ClassName(h) == cls) { pane = h; return false; } return true; }, 0);
        if (pane == 0) return null;
        var iid = IDispatchId;
        if (AccessibleObjectFromWindow(pane, OBJID_NATIVEOM, ref iid, out var found) != 0 || found is null) return null;
        object? holder = null;
        try
        {
            dynamic window = found;
            holder = w.Exe switch { "winword.exe" => window.Document, "excel.exe" => window.Parent, _ => window.Presentation };
            string name = ((dynamic)holder!).FullName;
            // A document that was never saved is only called "Document1".
            return Local(name) is { } path && Good(path) ? path : null;
        }
        // Office answers with many kinds of errors: busy, a dialog is open, protected view.
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Error("scenes office", e); return null; }
        finally
        {
            if (holder is not null && Marshal.IsComObject(holder)) Marshal.ReleaseComObject(holder);
            Marshal.ReleaseComObject(found);
        }
    }

    /// <summary>A path on this PC, also for a synced file that Office names by its cloud address.</summary>
    private static string? Local(string name) => DocumentPaths.IsFull(name) ? name : name.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? DocumentPaths.Synced(name, SyncFolders(), File.Exists) : null;

    private static List<string> SyncFolders()
    {
        var roots = new List<string>();
        foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }) if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } s) roots.Add(s);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\SyncEngines\Providers\OneDrive");
            foreach (var id in key?.GetSubKeyNames() ?? [])
            {
                using var sub = key!.OpenSubKey(id);
                if (sub?.GetValue("MountPoint") is string mount) roots.Add(mount);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return roots;
    }

    /// <summary>Documents that apps have put into Windows' table of open objects. Reading it asks Windows only, never the app.</summary>
    private static List<string> Running()
    {
        var found = new List<string>();
        if (GetRunningObjectTable(0, out var table) != 0) return found;
        try
        {
            if (CreateBindCtx(0, out var context) != 0) return found;
            table.EnumRunning(out var all);
            var one = new IMoniker[1];
            while (found.Count < 200 && all.Next(1, one, 0) == 0)
            {
                try { one[0].GetDisplayName(context, null, out var name); if (name is { Length: > 3 } && name[0] != '!') found.Add(name); }
                catch (Exception e) when (e is COMException or UnauthorizedAccessException or NotImplementedException or ArgumentException) { }
                finally { Marshal.ReleaseComObject(one[0]); }
            }
            Marshal.ReleaseComObject(all);
            Marshal.ReleaseComObject(context);
        }
        finally { Marshal.ReleaseComObject(table); }
        return found;
    }

    // ---- the Recent folder ---------------------------------------------------------------------------------------------------

    /// <summary>The newest file or folder with this name that the owner opened. Windows and Office each keep shortcuts named after the file.</summary>
    public static string? Recent(string name)
    {
        if (name.Length < 2 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var links = new List<FileInfo>();
        foreach (var folder in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Recent), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Office\Recent") })
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                // "Chapter 2.docx.lnk" or "Chapter 2.lnk", and the title may have the ending or not.
                links.AddRange(new DirectoryInfo(folder).EnumerateFiles("*.lnk").Where(f => f.Name[..^4] is var n && (n.Equals(name, StringComparison.OrdinalIgnoreCase) || Titles.Bare(n).Equals(name, StringComparison.OrdinalIgnoreCase) || n.Equals(Titles.Bare(name), StringComparison.OrdinalIgnoreCase))));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var link in links.DistinctBy(l => l.FullName).OrderByDescending(l => l.LastWriteTimeUtc).Take(10))
        {
            if (Target(link.FullName) is not { } path) continue;
            var leaf = Titles.Leaf(path);
            if ((leaf.Equals(name, StringComparison.OrdinalIgnoreCase) || Titles.Bare(leaf).Equals(name, StringComparison.OrdinalIgnoreCase)) && Good(path)) return path;
        }
        return null;
    }

    /// <summary>Every file or folder with exactly this name that was opened lately and is there now.</summary>
    public static IReadOnlyList<string> Lately(string name)
    {
        if (name.Length < 2 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return [];
        var links = new List<FileInfo>();
        foreach (var folder in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Recent), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Office\Recent") })
        {
            // Windows calls the shortcut of a second file with this name "Chapter 2.docx (2).lnk".
            try { if (Directory.Exists(folder)) links.AddRange(new DirectoryInfo(folder).EnumerateFiles("*.lnk").Where(f => f.Name.StartsWith(Titles.Bare(name), StringComparison.OrdinalIgnoreCase))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return [.. links.OrderByDescending(l => l.LastWriteTimeUtc).Take(40).Select(l => Target(l.FullName)).OfType<string>().Where(p => Titles.Leaf(p).Equals(name, StringComparison.OrdinalIgnoreCase) && Good(p)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string? Target(string shortcut)
    {
        object? link = null;
        try
        {
            link = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"))!);
            ((IPersistFile)link!).Load(shortcut, 0);
            var sb = new StringBuilder(1024);
            ((IShellLinkW)link).GetPath(sb, sb.Capacity, 0, 0);
            return sb.Length > 0 ? sb.ToString() : null;
        }
        catch (Exception e) when (e is COMException or IOException or InvalidCastException or UnauthorizedAccessException) { return null; }
        finally { if (link is not null) Marshal.ReleaseComObject(link); }
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW { void GetPath([MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint findData, uint flags); }

    // ---- editors and notes ---------------------------------------------------------------------------------------------------

    /// <summary>Folders and workspaces an editor has opened, last used first, from the small file it keeps for each.</summary>
    private static List<string> EditorFolders(string data)
    {
        var found = new List<string>();
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), data, @"User\workspaceStorage");
        try
        {
            if (!Directory.Exists(root)) return found;
            foreach (var dir in new DirectoryInfo(root).EnumerateDirectories().OrderByDescending(LastUsed).Take(150))
            {
                var file = Path.Combine(dir.FullName, "workspace.json");
                if (!File.Exists(file)) continue;
                try
                {
                    var o = JsonNode.Parse(File.ReadAllText(file));
                    if ((o?["folder"] ?? o?["workspace"])?.GetValue<string>() is { } uri && DocumentPaths.FromFileUri(uri) is { } path && (Directory.Exists(path) || File.Exists(path))) found.Add(path);
                }
                catch (Exception e) when (e is JsonException or IOException or InvalidOperationException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("scenes editor", e); }
        return found;
    }

    private static DateTime LastUsed(DirectoryInfo dir)
    {
        var state = new FileInfo(Path.Combine(dir.FullName, "state.vscdb"));
        return state.Exists ? state.LastWriteTimeUtc : dir.LastWriteTimeUtc;
    }

    public static (string Link, string Note)? Note(string title)
    {
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"obsidian\obsidian.json");
            return File.Exists(file) ? DocumentPaths.ObsidianNote(title, File.ReadAllText(file)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ---- File Explorer -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The folder of every Explorer window. A window with several tabs lists each; the title says which one is in front.
    /// Needs the kind of thread the shell expects.
    /// </summary>
    public static Dictionary<nint, List<string>> Folders()
    {
        var found = new Dictionary<nint, List<string>>();
        var type = Type.GetTypeFromProgID("Shell.Application");
        if (type is null) return found;
        object? shell = Activator.CreateInstance(type), windows = null;
        try
        {
            windows = ((dynamic)shell!).Windows();
            int count = ((dynamic)windows!).Count;
            for (int i = 0; i < count && i < 60; i++)
            {
                object? one = null;
                try
                {
                    one = ((dynamic)windows).Item(i);
                    if (one is null) continue;
                    dynamic w = one;
                    nint hwnd = (nint)Convert.ToInt64((object)w.HWND);
                    string path = w.Document.Folder.Self.Path;
                    if (path.Length == 0) continue;
                    if (!found.TryGetValue(hwnd, out var list)) found[hwnd] = list = [];
                    list.Add(path);
                }
                // A window that closes right now, or an old Internet Explorer part without a folder.
                catch (Exception e) when (e is not OutOfMemoryException) { }
                finally { if (one is not null && Marshal.IsComObject(one)) Marshal.ReleaseComObject(one); }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Error("scenes folders", e); }
        finally
        {
            if (windows is not null) Marshal.ReleaseComObject(windows);
            if (shell is not null) Marshal.ReleaseComObject(shell);
        }
        return found;
    }

    /// <summary>Of an Explorer window's tabs, the one in front.</summary>
    public static string FrontFolder(IReadOnlyList<string> tabs, string title) => tabs.FirstOrDefault(t => Titles.Shows(title, t)) ?? tabs[0];
}
