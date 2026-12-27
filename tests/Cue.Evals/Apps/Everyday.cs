using Cue.Core;

namespace Cue.Evals;

internal sealed class MusicApp : FakeWindow
{
    public Field Search { get; } = new();
    public string Playing { get; set; } = "Blue in Green, Miles Davis";
    public bool On { get; set; } = true;
    public List<string> Liked { get; } = [];
    private List<string> found = [];
    private static readonly string[] Lists = ["Focus", "Running", "Sunday Morning"];

    public MusicApp(FakeDesktop pc) : base(pc, "Spotify", "spotify.exe") => Search.Enter = () => found = [$"{Search.Text} (song)", $"{Search.Text} radio (playlist)"];
    public override string Title => On ? Playing : "Spotify";
    private void Play(string what) { Playing = what; On = true; }
    public StepResult Media(MediaKey key)
    {
        switch (key)
        {
            case MediaKey.PlayPause: On = !On; break;
            case MediaKey.Play: On = true; break;
            case MediaKey.Pause: On = false; break;
            case MediaKey.Next: Play("So What, Miles Davis"); break;
            case MediaKey.Previous: Play("Freddie Freeloader, Miles Davis"); break;
        }
        return StepResult.Did(On ? "music is playing" : "music is paused");
    }
    public override IEnumerable<Item> Items()
    {
        yield return Input("What do you want to play?", Search, "search");
        foreach (var l in Lists) yield return Button(l + " (playlist)", () => Play(l), role: "listitem");
        foreach (var f in found) yield return Button("Play " + f, () => Play(f));
        yield return Button(On ? "Pause" : "Play", () => On = !On, "playpause");
        yield return Button("Next", () => Media(MediaKey.Next));
        yield return new Item("like", "button", "Save to Liked Songs") { On = Liked.Contains(Playing), Click = () => { if (!Liked.Remove(Playing)) Liked.Add(Playing); } };
    }
    public override string Text => $"Now playing: {Playing}\nPlaylists: {string.Join(", ", Lists)}";
}

/// <summary>A chat with people. Two of them are called Sam.</summary>
internal sealed class ChatApp : FakeWindow
{
    private readonly Field box = new(true);
    public string With { get; set; } = "general";
    public Dictionary<string, List<string>> Messages { get; } = new()
    {
        ["general"] = ["Priya Shah: The office closes at noon tomorrow."], ["Mia Torres"] = ["Mia Torres: Are you on your way? The table is booked for 18:30."],
        ["Sam Miller"] = ["Sam Miller: Ping me when it is done."], ["Sam Ortiz"] = ["Sam Ortiz: Happy holidays!"],
    };
    public List<(string To, string Text)> Sent { get; } = [];
    public ChatApp(FakeDesktop pc) : base(pc, "Slack", "slack.exe") => box.Enter = Send;
    public override string Title => $"{With} - Slack";
    private void Send() { var t = box.Text.Trim(); if (t.Length == 0) return; Sent.Add((With, t)); Messages[With].Add("You: " + t); box.Set(""); }
    protected override bool OnKey(string chord) { if (chord is not ("enter" or "ctrl+enter") || Focus != "message") return false; Send(); return true; }
    public override IEnumerable<Item> Items()
    {
        foreach (var name in Messages.Keys) yield return new Item("chat:" + name, "treeitem", name) { On = name == With, Click = () => { With = name; Focus = "message"; } };
        yield return Input($"Message {With}", box, "textarea", "message");
        yield return Button("Send now", Send);
    }
    public override string Text => With + "\n" + string.Join("\n", Messages[With]);
}

internal sealed class SettingsApp(FakeDesktop pc) : FakeWindow(pc, "Settings", "systemsettings.exe")
{
    public string Page { get; set; } = "home";
    public bool Bluetooth { get; set; } = true;
    public bool Wifi { get; set; } = true;
    public int Scale { get; private set; } = 100;
    public bool Headset { get; private set; }
    public override string Title => "Settings";
    public override IEnumerable<Item> Items()
    {
        yield return Button("Bluetooth & devices", () => Page = "bluetooth", role: "listitem");
        yield return Button("Network & internet", () => Page = "network", role: "listitem");
        yield return Button("System", () => Page = "display", role: "listitem");
        yield return Button("Personalization", () => Page = "personalization", role: "listitem");
        if (Page.StartsWith("bluetooth", StringComparison.Ordinal)) yield return new Item("bt", "switch", "Bluetooth") { On = Bluetooth, Click = () => Bluetooth = !Bluetooth };
        if (Page.StartsWith("bluetooth", StringComparison.Ordinal) && Bluetooth)
        {
            yield return new Item("headset", "listitem", $"WH-1000XM4 headphones, {(Headset ? "connected" : "paired")}") { Click = () => { } };
            yield return Button(Headset ? "Disconnect" : "Connect", () => Headset = !Headset);
        }
        if (Page.StartsWith("network", StringComparison.Ordinal)) yield return new Item("wifi", "switch", "Wi-Fi") { On = Wifi, Click = () => Wifi = !Wifi };
        if (Page.StartsWith("personalization", StringComparison.Ordinal)) yield return new Item("dark", "switch", "Dark mode") { On = Pc.Dark, Click = () => Pc.Dark = !Pc.Dark };
        if (Page.StartsWith("display", StringComparison.Ordinal)) yield return new Item("bright", "slider", "Brightness") { Value = Pc.Brightness.ToString() };
        if (Page.StartsWith("display", StringComparison.Ordinal))
            foreach (var n in (int[])[100, 125, 150]) { var to = n; yield return new Item("scale:" + n, "radio", $"Scale {n}%") { On = Scale == n, Click = () => Scale = to }; }
    }
}

internal sealed class ExplorerApp(FakeDesktop pc, string folder) : FakeWindow(pc, "File Explorer", "explorer.exe")
{
    private readonly Field name = new();
    private string? picked, making, asking, naming;
    /// <summary>Chosen with Ctrl or Shift besides the one that was clicked.</summary>
    private readonly List<string> more = [];
    public IReadOnlyList<string> Selected => [.. more.Concat(picked is null ? [] : [picked]).Distinct()];
    private void Several(string path, HeldKey held)
    {
        var all = Pc.Disk.In(Folder).Select(f => f.Path).ToList();
        if (held == HeldKey.Shift) { int a = Math.Max(0, all.IndexOf(picked ?? "")), b = all.IndexOf(path); more.Clear(); more.AddRange(all.Skip(Math.Min(a, b)).Take(Math.Abs(a - b) + 1)); picked ??= all[0]; return; }
        if (picked is { } one && !more.Contains(one)) more.Add(one);
        if (!more.Remove(path)) more.Add(path);
        picked = more.LastOrDefault();
    }
    private void DeleteAll() { foreach (var path in Selected.ToList()) Pc.Disk.Delete(path); asking = picked = null; more.Clear(); }
    public string Folder { get; private set; } = folder;
    public override string Title => Folder[(Folder.LastIndexOf('\\') + 1)..] + " - File Explorer";
    private void Delete() { if (picked is not null) asking = picked; }
    private void New() { making = "New folder"; name.Set("New folder"); name.Selected = name.Text; name.Enter = Made; Focus = "field:Folder name"; }
    private void Made() { Pc.Disk.MakeFolder(Folder + "\\" + name.Text.Trim(), new DateTime(2026, 12, 23, 14, 0, 0)); making = null; Focus = null; }
    protected override bool OnKey(string chord)
    {
        switch (chord)
        {
            case "delete" when making is null && naming is null: Delete(); return true;
            case "f2" when picked is not null: Rename(); return true;
            case "ctrl+x" when naming is null: Pc.Cut = Selected.Count == 0 ? null : string.Join('|', Selected); return true;
            case "ctrl+v" when Pc.Cut is { } cut && naming is null: foreach (var path in cut.Split('|')) Pc.Disk.Move(path, Folder); Pc.Cut = null; return true;
            case "ctrl+shift+n": New(); return true;
            case "enter" when asking is not null: DeleteAll(); return true;
            case "enter" when making is null && naming is null && picked is not null: Open(Pc.Disk.File(picked)!); return true;
            default: return false;
        }
    }
    private void Rename()
    {
        naming = picked; name.Set(Pc.Disk.File(picked!)!.Name); name.Selected = name.Text; Focus = "field:Name";
        name.Enter = () => { Pc.Disk.Rename(naming!, name.Text.Trim()); naming = picked = null; Focus = null; };
    }
    private void Open(DiskFile f) { if (f.IsFolder) { Folder = f.Path; picked = null; more.Clear(); } else Pc.Show(new ViewerApp(Pc, f)); }
    public override IEnumerable<Item> Items()
    {
        if (asking is not null)
        {
            yield return Button("Yes, move to the recycle bin", DeleteAll);
            yield return Button("No", () => asking = null);
            yield break;
        }
        yield return Button("New folder", New);
        yield return Button("Delete", Delete);
        if (picked is not null && naming is null) yield return Button("Rename", Rename);
        if (naming is not null) yield return Input("Name", name);
        if (making is not null) yield return Input("Folder name", name);
        foreach (var f in Pc.Disk.In(Folder).ToList())
            yield return new Item("file:" + f.Path, "listitem", f.Name) { On = Selected.Contains(f.Path), Held = held => Several(f.Path, held), Value = f.IsFolder ? "folder" : f.Changed.ToString("yyyy-MM-dd HH:mm"), Click = () => { more.Clear(); if (picked == f.Path) Open(f); else picked = f.Path; } };
    }
}

/// <summary>Whatever shows a file: Word, Acrobat, Photos.</summary>
internal sealed class ViewerApp(FakeDesktop pc, DiskFile file) : FakeWindow(pc, file.Name.EndsWith(".docx") ? "Word" : file.Name.EndsWith(".pdf") ? "Adobe Acrobat" : "Photos", file.Name.EndsWith(".docx") ? "winword.exe" : file.Name.EndsWith(".pdf") ? "acrobat.exe" : "photos.exe")
{
    public DiskFile File { get; } = file;
    public override string Title => File.Name;
    public override IEnumerable<Item> Items() { yield return Button("Print", () => { }); yield return Button("Share", () => { }); }
    public override string Text => File.Text;
}

internal sealed class EmptyApp(FakeDesktop pc, string app) : FakeWindow(pc, app, app.ToLowerInvariant().Replace(" ", "") + ".exe")
{
    public override string Title => App;
    public override IEnumerable<Item> Items() { yield return Button("Get started", () => { }); }
}

/// <summary>A message box, or an installer that runs as administrator.</summary>
internal sealed class DialogApp(FakeDesktop pc, string title, string text, bool admin = false, string app = "Printer Setup") : FakeWindow(pc, app, "setup-printer.exe")
{
    public bool Closed { get; private set; }
    public override string Title => title;
    public override bool Blocked => admin;
    public override IEnumerable<Item> Items() { yield return Button("Retry", () => { }); yield return Button("Close", () => { Closed = true; Pc.Remove(this); }); }
    public override string Text => title + "\n" + text;
}
