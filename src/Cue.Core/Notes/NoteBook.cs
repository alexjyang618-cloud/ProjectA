using System.Globalization;
using System.Text.RegularExpressions;
using Cue.Core.Session;

namespace Cue.Core.Notes;

/// <summary>A note that is not in its file yet.</summary>
public sealed record WaitingNote(string Id, string Text, DateTime At);

/// <summary>One of today's notes. Time is as it stands in the file.</summary>
public sealed record TodaysNote(string Time, string Text);

public enum NoteEnd { Written, Busy, Gone, Unsafe }
public enum NoteUndo { Done, Changed, Busy }

/// <summary>
/// The owner's quick notes: a line such as "- 14:05 Call the bank" at the end of today's daily note, in their Obsidian vault or in
/// any folder. A note that cannot be written now is kept in a file of Cue's own and goes in later, so none is lost. Its words are
/// never in the log.
/// </summary>
public sealed class NoteBook : IDisposable
{
    public const string Off = "off";
    /// <summary>How long "undo that note" is about a note of Cue's.</summary>
    public static readonly TimeSpan Undoable = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    /// <summary>Obsidian or a sync has the file for a moment.</summary>
    private static readonly int[] Again = [60, 120, 240, 400, 700];
    /// <summary>When a note that is waiting is tried again by itself. After that with the next note, or when Cue starts.</summary>
    private static readonly int[] LaterMinutes = [1, 5, 15, 60];

    private readonly Func<Settings> settings;
    private readonly Action<string> choose;
    private readonly NotePlaces places;
    private readonly IClock clock;
    private readonly TimeProvider time;
    private readonly string path;
    private readonly object gate = new();
    /// <summary>One at a time touches the files.</summary>
    private readonly SemaphoreSlim files = new(1, 1);
    private readonly List<WaitingNote> waiting;
    private readonly List<(WaitingNote Note, Added? In)> recent = [];
    private bool saved, asked;
    private string told;
    private int later;
    private ITimer? timer;
    private NoteEnd trouble;

    /// <param name="choose">Saves the owner's choice in the settings.</param>
    public NoteBook(Func<Settings> settings, Action<string> choose, NotePlaces places, DataFolders folders, IClock clock, TimeProvider? time = null)
    {
        (this.settings, this.choose, this.places, this.clock, this.time) = (settings, choose, places, clock, time ?? TimeProvider.System);
        path = Path.Combine(folders.Roaming, "notes-waiting.json");
        waiting = SmallFile.Read<WaitingNote>(path).Where(n => !string.IsNullOrWhiteSpace(n.Text) && !string.IsNullOrEmpty(n.Id)).ToList();
        saved = waiting.Count > 0 || SmallFile.Unread(path);
        told = settings().NotesFolder;
    }

    private string Folder => settings().NotesFolder.Trim();
    /// <summary>The owner has not switched notes off.</summary>
    public bool On => !Folder.Equals(Off, StringComparison.OrdinalIgnoreCase);
    /// <summary>The owner has said where notes go.</summary>
    public bool Chosen => On && Folder.Length > 0;
    /// <summary>A note was taken a moment ago.</summary>
    public bool CanUndo { get { lock (gate) return recent.Count > 0 && clock.Now - recent[^1].Note.At is var ago && ago < Undoable && ago > -Undoable; } }
    /// <summary>How many notes are not in a file yet.</summary>
    public int Waiting { get { lock (gate) return waiting.Count; } }

    // ---- where --------------------------------------------------------------------------------------------------------

    /// <summary>The vaults on this PC, or none when looking takes too long.</summary>
    public async Task<IReadOnlyList<Vault>> VaultsAsync(CancellationToken ct = default)
    {
        try { return await Task.Run(() => Vaults.Find(places), ct).WaitAsync(Patience, time, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { Log.Error("notes", e); return []; }
    }

    /// <summary>The folder for an owner without Obsidian. It is made when they say yes.</summary>
    public string Usual => Path.Combine(places.Documents, "Notes");

    /// <summary>True once: the question where notes go is asked one time and not with every note.</summary>
    internal bool AskNow() { lock (gate) { var now = !asked; asked = true; return now; } }

    public void Choose(string folder)
    {
        // Only this one is made. A vault that is gone must not come back as an empty folder.
        if (folder == Usual) try { Directory.CreateDirectory(folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("notes", e); }
        choose(folder);
    }

    /// <summary>What the owner can pick in the settings, the current choice first. The names are what is shown.</summary>
    public static IReadOnlyList<(string Id, string Name)> Choices(string current, IReadOnlyList<Vault> vaults)
    {
        List<(string Id, string Name)> all = [.. vaults.Select(v => (v.Path, "Obsidian: " + v.Name)), (Off, "Off")];
        if (current.Length == 0) return [("", "Not chosen yet"), .. all];
        var at = all.FindIndex(c => Vaults.Key(c.Id) == Vaults.Key(current));
        var now = at >= 0 ? (current, all[at].Name) : (current, "Folder: " + Vaults.NameOf(current));
        if (at >= 0) all.RemoveAt(at);
        return [now, .. all];
    }

    /// <summary>Which vault the owner means: its name, a part of it, or "the second one". Null: none for sure.</summary>
    internal static Vault? Meant(string said, IReadOnlyList<Vault> vaults)
    {
        var words = Spoken.Tokens(said).Where(w => w is not ("the" or "my" or "one" or "vault" or "in" or "into" or "to" or "called" or "please" or "it" or "use")).ToList();
        if (words.Count == 0) return null;
        string[] order = ["first", "second", "third", "fourth"];
        if (words is [var only] && (Array.IndexOf(order, only) is >= 0 and var n && n < Math.Min(vaults.Count, order.Length) ? n : only == "last" ? Math.Min(vaults.Count, order.Length) - 1 : -1) is >= 0 and var place) return vaults[place];
        var key = string.Concat(words);
        if (vaults.FirstOrDefault(v => Spoken.Compact(v.Name) == key) is { } same) return same;
        var like = vaults.Where(v => Spoken.Tokens(v.Name) is var name && words.All(w => name.Contains(w))).ToList();
        if (like.Count == 0) like = [.. vaults.Where(v => Spoken.Compact(v.Name) is { Length: >= 3 } name && key.Contains(name, StringComparison.Ordinal))];
        return like.Count == 1 ? like[0] : null;
    }

    // ---- taking a note -------------------------------------------------------------------------------------------------

    /// <summary>Keeps the note without trying to write it: nobody has said yet where notes go.</summary>
    /// <returns>False when it could not even be kept on the disk. It is still in memory.</returns>
    public bool Keep(string text) { Take(text); return Save(); }

    /// <summary>Writes the note, after those that are still waiting.</summary>
    /// <returns>How it went, and how many older notes went in with it.</returns>
    public async Task<(NoteEnd End, int Older)> AddAsync(string text, CancellationToken ct = default)
    {
        var note = Take(text);
        int before;
        lock (gate) before = waiting.Count - 1;
        // Not stopped with the request: what is half written would be lost.
        var pour = PourAsync();
        try { await pour.WaitAsync(Patience, time, ct).ConfigureAwait(false); }
        catch (TimeoutException e) { Log.Error("notes", e); lock (gate) trouble = NoteEnd.Busy; }
        lock (gate)
            if (!waiting.Contains(note)) return (NoteEnd.Written, Math.Max(0, before - waiting.Count));
        if (!Save()) return (NoteEnd.Unsafe, 0);
        lock (gate) return (waiting.Contains(note) ? trouble is NoteEnd.Written ? NoteEnd.Busy : trouble : NoteEnd.Written, 0);
    }

    /// <summary>Nothing is tried again by itself any more. What is waiting is on the disk.</summary>
    public void Dispose() { lock (gate) { timer?.Dispose(); timer = null; later = LaterMinutes.Length; } }

    private WaitingNote Take(string text)
    {
        var note = new WaitingNote(Guid.NewGuid().ToString("N"), text, clock.Now);
        lock (gate)
        {
            waiting.Add(note);
            recent.Add((note, null));
            if (recent.Count > 10) recent.RemoveAt(0);
        }
        return note;
    }

    /// <summary>Writes whatever is waiting: after a note, when the owner chose a folder, when Cue starts. It never throws.</summary>
    public Task PourAsync() => Task.Run(async () =>
    {
        await files.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Chosen) return;
            var folder = Folder;
            WaitingNote[] all;
            lock (gate) all = [.. waiting];
            // A file that is busy keeps its other notes waiting too, in their order. The file of another day may be free.
            var busy = new HashSet<string>();
            foreach (var note in all)
            {
                var (end, added, file) = await WriteAsync(folder, note, busy).ConfigureAwait(false);
                lock (gate)
                {
                    if (end == NoteEnd.Written)
                    {
                        waiting.Remove(note);
                        if (recent.FindIndex(r => r.Note == note) is >= 0 and var at) recent[at] = (note, added);
                    }
                    else { trouble = end; if (file is not null) busy.Add(file); }
                }
            }
            if (all.Length > 0) Log.Info("notes", $"{all.Length - Waiting} written, {Waiting} waiting");
        }
        catch (Exception e) { Log.Error("notes", e); lock (gate) trouble = NoteEnd.Busy; }
        finally { files.Release(); }
        Save();
        TryLater();
    });

    private async Task<(NoteEnd End, Added? In, string? File)> WriteAsync(string folder, WaitingNote note, HashSet<string> busy)
    {
        for (var n = 0; ; n++)
        {
            string? file = null;
            try
            {
                if (!Directory.Exists(folder)) return (NoteEnd.Gone, null, null);
                (file, var start) = Vaults.Daily(folder, note.At);
                if (busy.Contains(file)) return (NoteEnd.Busy, null, file);
                return (NoteEnd.Written, NoteFile.Append(file, Line(note), start), file);
            }
            catch (Exception e) when (Refused(e))
            {
                if (n >= Again.Length) { Log.Error("notes", e); return (NoteEnd.Busy, null, file); }
            }
            await Task.Delay(TimeSpan.FromMilliseconds(Again[n]), time).ConfigureAwait(false);
        }
    }

    private static bool Refused(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;

    private bool Save()
    {
        lock (gate)
        {
            if (waiting.Count == 0 && !saved) return true;
            var done = SmallFile.Write(path, waiting, out var whole);
            // The file could not be read at the start: what waits in it goes in later, too.
            if (whole is not null) { waiting.AddRange(whole.Except(waiting).Where(n => !string.IsNullOrWhiteSpace(n.Text) && !string.IsNullOrEmpty(n.Id)).ToList()); waiting.Sort((a, b) => a.At.CompareTo(b.At)); }
            if (done) saved = waiting.Count > 0;
            return done;
        }
    }

    private void TryLater()
    {
        lock (gate)
        {
            timer?.Dispose(); timer = null;
            if (waiting.Count == 0) { later = 0; return; }
            if (!Chosen || later >= LaterMinutes.Length) return;
            timer = time.CreateTimer(_ => PourAsync(), null, TimeSpan.FromMinutes(LaterMinutes[later++]), Timeout.InfiniteTimeSpan);
        }
    }

    // ---- taking it back, reading them ----------------------------------------------------------------------------------

    /// <summary>Takes away the newest note, and only when it is still the last line of its file.</summary>
    public async Task<NoteUndo> UndoAsync(CancellationToken ct = default)
    {
        // It is not stopped half way either: what was taken away has to be known.
        var undo = Task.Run(async () =>
        {
            await files.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                (WaitingNote Note, Added? In) last;
                lock (gate)
                {
                    if (recent.Count == 0) return NoteUndo.Changed;
                    last = recent[^1];
                    if (last.In is null) { waiting.Remove(last.Note); recent.RemoveAt(recent.Count - 1); }
                }
                if (last.In is not { } added) { Save(); return NoteUndo.Done; }
                for (var n = 0; ; n++)
                {
                    try
                    {
                        var gone = NoteFile.Remove(added);
                        lock (gate) recent.Remove(last);
                        return gone ? NoteUndo.Done : NoteUndo.Changed;
                    }
                    catch (Exception e) when (Refused(e)) { if (n >= Again.Length) { Log.Error("notes", e); return NoteUndo.Busy; } }
                    await Task.Delay(TimeSpan.FromMilliseconds(Again[n]), time, ct).ConfigureAwait(false);
                }
            }
            finally { files.Release(); }
        }, ct);
        try { return await undo.WaitAsync(Patience, time, ct).ConfigureAwait(false); }
        catch (TimeoutException e) { Log.Error("notes", e); return NoteUndo.Busy; }
    }

    /// <summary>Today's lines that look as Cue writes them, and those that are waiting. Null: the file could not be read.</summary>
    public async Task<IReadOnlyList<TodaysNote>?> TodayAsync(CancellationToken ct = default)
    {
        var now = clock.Now;
        List<TodaysNote> late;
        lock (gate) late = [.. waiting.Where(n => n.At.Date == now.Date).Select(n => new TodaysNote(Hour(n.At), n.Text))];
        if (!Chosen) return late;
        var folder = Folder;
        try
        {
            var lines = await Task.Run(() => Directory.Exists(folder) ? NoteFile.Lines(Vaults.Daily(folder, now).Path) : null, ct).WaitAsync(Patience, time, ct).ConfigureAwait(false);
            if (lines is null) return late.Count > 0 ? late : null;
            var ours = Shape(CultureInfo.CurrentCulture);
            return [.. lines.Select(l => ours.Match(l)).Where(m => m.Success).Select(m => new TodaysNote(m.Groups["t"].Value, m.Groups["b"].Value)), .. late];
        }
        catch (Exception e) when (e is TimeoutException || Refused(e)) { Log.Error("notes", e); return null; }
    }

    // ---- words ---------------------------------------------------------------------------------------------------------

    /// <summary>Where the last note went, to be said once per place. Null: the owner knows.</summary>
    public string? Where()
    {
        var folder = Folder;
        lock (gate) { if (Vaults.Key(told) == Vaults.Key(folder)) return null; told = folder; }
        return Vaults.Is(folder) ? $"today's daily note, in your Obsidian vault {Vaults.NameOf(folder)}" : $"today's file in your folder {Vaults.NameOf(folder)}";
    }

    internal static string Line(WaitingNote note) => $"- {Hour(note.At)} {note.Text}";

    /// <summary>As the PC shows the time. Windows puts a special space before "PM", which would look the same and be found by nobody.</summary>
    internal static string Hour(DateTime at) => at.ToString("t", CultureInfo.CurrentCulture).Replace('\u202F', ' ').Replace('\u00A0', ' ');

    internal static Regex Shape(CultureInfo c)
    {
        var half = c.DateTimeFormat.ShortTimePattern.Contains('t') && new[] { c.DateTimeFormat.AMDesignator, c.DateTimeFormat.PMDesignator }.Where(name => name.Length > 0).Select(name => Regex.Escape(name)).ToArray() is { Length: > 0 } both ? $"(?:{string.Join('|', both)})" : null;
        var digits = @"\d{1,2} ?[:.h] ?\d{2}";
        return new Regex($"^- (?<t>{(half is null ? digits : $"(?:{half} ?)?{digits}(?: ?{half})?")}) (?<b>.+)$", RegexOptions.CultureInvariant);
    }
}
