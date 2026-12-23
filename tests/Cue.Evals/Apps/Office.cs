using Cue.Core;

namespace Cue.Evals;

internal sealed record MailMessage(string Id, string From, string Address, string Subject, string Body, string Time);
internal sealed record SentMail(string To, string Subject, string Body);

/// <summary>A mail program: a list, one open message, and one letter being written.</summary>
internal sealed class MailApp : FakeWindow
{
    private readonly Field to = new(), subject = new(), body = new(true), search = new();
    private string? replyTo;
    public List<MailMessage> Inbox { get; } =
    [
        new("m1", "Sam Miller", "sam.miller@example.com", "Dinner tonight?", "Hi Alex, are you coming to dinner tonight? We meet at the Blue Door. What time can you make it? Sam", "13:20"),
        new("m2", "Skyline Air", "noreply@skyline.example", "Your flight to San Francisco", "Your flight SK 418 to San Francisco departs on December 27 at 14:35 from Boston, terminal B. Check in opens 24 hours before.", "11:05"),
        new("m3", "Weekly Gadget", "news@gadget.example", "Newsletter: 10 gadgets you need", "This week: folding phones. Unsubscribe at the bottom.", "09:00"),
        new("m4", "Priya Shah", "priya@example.com", "Budget review", "Alex, the review moves to Thursday 10:00. Please bring the December numbers and the travel costs. The room is 4B. Priya", "08:47"),
        new("m5", "Iron Gym", "hello@irongym.example", "We miss you!", "Come back this month for half price.", "Yesterday"),
        new("m6", "Design Digest", "digest@design.example", "Newsletter: the year in type", "Fonts of the year. Unsubscribe at the bottom.", "Yesterday"),
    ];
    public List<SentMail> Sent { get; } = [];
    /// <summary>The message on screen that was not sent yet.</summary>
    public SentMail? Draft => Writing ? new(to.Text, subject.Text, body.Text) : null;
    public List<MailMessage> Archived { get; } = [];
    public List<MailMessage> Deleted { get; } = [];
    public string? OpenId { get; set; }
    public bool Writing { get; private set; }
    public (string To, string Subject, string Body) Letter => (to.Text, subject.Text, body.Text);
    private MailMessage? Current => Inbox.FirstOrDefault(m => m.Id == OpenId);

    public MailApp(FakeDesktop pc) : base(pc, "Outlook", "outlook.exe") => OpenId = "m1";
    public override string Title => Writing ? (replyTo is null ? "New message - Outlook" : $"Re: {subject.Text} - Outlook") : Current is { } m ? $"{m.Subject} - Outlook" : "Inbox - Outlook";

    private void Write(string address, string about, string? reply)
    {
        Writing = true; replyTo = reply; to.Set(address); subject.Set(about); body.Set("");
        Focus = address.Length == 0 ? "field:To" : "field:Message";
    }

    private void Send()
    {
        if (!Writing || to.Text.Length == 0) return;
        Sent.Add(new(to.Text, subject.Text, body.Text)); Writing = false;
    }

    private void Take(MailMessage m, List<MailMessage> where)
    {
        var at = Inbox.IndexOf(m);
        Inbox.Remove(m); where.Add(m);
        if (OpenId == m.Id) OpenId = Inbox.ElementAtOrDefault(Math.Min(at, Inbox.Count - 1))?.Id;
    }

    protected override bool OnKey(string chord)
    {
        switch (chord)
        {
            case "ctrl+n": Write("", "", null); return true;
            case "ctrl+r" when Current is { } m: Write(m.Address, "Re: " + m.Subject, m.Id); return true;
            case "ctrl+enter": Send(); return true;
            case "delete" when !Writing && Current is { } m: Take(m, Deleted); return true;
            default: return false;
        }
    }

    public override IEnumerable<Item> Items()
    {
        yield return Button("New mail", () => Write("", "", null));
        yield return Input("Search", search, "search");
        if (Writing)
        {
            yield return Input("To", to);
            yield return Input("Subject", subject);
            yield return Input("Message", body, "textarea");
            yield return Button("Send", Send);
            yield return Button("Attach file", () => { });
            yield return Button("Discard", () => Writing = false);
        }
        else if (Current is { } m)
        {
            yield return Button("Reply", () => Write(m.Address, "Re: " + m.Subject, m.Id));
            yield return Button("Reply all", () => Write(m.Address, "Re: " + m.Subject, m.Id));
            yield return Button("Forward", () => Write("", "Fw: " + m.Subject, m.Id));
            yield return Button("Archive", () => Take(m, Archived));
            yield return Button("Delete", () => Take(m, Deleted));
        }
        foreach (var m in Inbox.ToList())
            yield return new Item("mail:" + m.Id, "row", $"{m.From}, {m.Subject}, {m.Time}") { On = m.Id == OpenId, Click = () => { OpenId = m.Id; Writing = false; } };
    }

    public override string Text => Writing ? $"To: {to.Text}\nSubject: {subject.Text}\n{body.Text}"
        : (Current is { } m ? $"From: {m.From} <{m.Address}>\nSubject: {m.Subject}\n\n{m.Body}\n\n" : "") + "Inbox:\n" + string.Join("\n", Inbox.Select(x => $"{x.From}: {x.Subject} ({x.Time})"));
}

/// <summary>A plain text editor.</summary>
internal sealed class NotesApp : FakeWindow
{
    public Field Page { get; } = new(true) { Text = "Shopping list\n- bread\n- coffee\n" };
    public bool Saved { get; set; } = true;
    public NotesApp(FakeDesktop pc) : base(pc, "Notepad", "notepad.exe") => Focus = "field:Text editor";
    public NotesApp Holds(string text, string? selected = null) { Page.Text = text; Page.Selected = selected; Saved = false; return this; }
    public override string Title => (Saved ? "" : "*") + "notes.txt - Notepad";
    protected override bool OnKey(string chord) { if (chord != "ctrl+s") return false; Saved = true; return true; }
    public override IEnumerable<Item> Items()
    {
        yield return Button("File", () => { }, role: "menu");
        yield return Button("Edit", () => { }, role: "menu");
        yield return Input("Text editor", Page, "textarea");
    }
    public override string Text => Page.Text;
}

internal sealed record Meeting(string Title, DateTime At, string Place = "");

internal sealed class CalendarApp : FakeWindow
{
    private readonly Field title = new(), date = new(), time = new(), place = new();
    private readonly DateTime now;
    private bool adding;
    private Meeting? open;
    public List<Meeting> Meetings { get; }

    public CalendarApp(FakeDesktop pc, DateTime now) : base(pc, "Calendar", "hxcalendarappimm.exe")
    {
        this.now = now;
        Meetings = [new("Standup", now.Date.AddHours(9.5)), new("Design review", now.Date.AddHours(15.5), "Room 2"), new("Call with Priya", now.Date.AddHours(17)), new("Dentist", now.Date.AddDays(1).AddHours(8.5))];
    }

    public override string Title => open is { } o ? $"{o.Title} - Calendar" : adding ? "New event - Calendar" : $"{now:MMMM yyyy} - Calendar";
    private void Save()
    {
        if (title.Text.Length == 0 || !DateTime.TryParse($"{date.Text} {time.Text}", System.Globalization.CultureInfo.InvariantCulture, out var at)) return;
        if (open is not null) Meetings.Remove(open);
        Meetings.Add(new(title.Text, at, place.Text)); Close();
    }
    private void Close() { adding = false; open = null; }
    private void Open(Meeting m) { open = m; adding = true; title.Set(m.Title); date.Set(m.At.ToString("yyyy-MM-dd")); time.Set(m.At.ToString("HH:mm")); place.Set(m.Place); Focus = null; }
    protected override bool OnKey(string chord)
    {
        if (chord == "ctrl+n") { New(); return true; }
        if (chord == "ctrl+s") { Save(); return true; }
        if (chord == "delete" && open is { } o && Focus is null) { Meetings.Remove(o); Close(); return true; }
        return false;
    }
    private void New() { open = null; adding = true; title.Set(""); date.Set(now.ToString("yyyy-MM-dd")); time.Set("09:00"); place.Set(""); Focus = "field:Event title"; }
    public override IEnumerable<Item> Items()
    {
        if (adding)
        {
            yield return Input("Event title", title); yield return Input("Date (yyyy-mm-dd)", date); yield return Input("Start time (24 h)", time); yield return Input("Location", place);
            yield return Button("Save", Save); yield return Button("Cancel", Close);
            if (open is { } o) yield return Button("Delete event", () => { Meetings.Remove(o); Close(); });
            yield break;
        }
        yield return Button("New event", New);
        yield return Button("Today", () => { });
        foreach (var m in Meetings.OrderBy(m => m.At)) yield return new Item("event:" + m.Title, "listitem", $"{m.Title}, {m.At:dddd MMMM d, HH:mm}{(m.Place.Length > 0 ? ", " + m.Place : "")}") { Click = () => Open(m) };
    }
}

/// <summary>A sheet with a small table. Cells are fields named by their address.</summary>
internal sealed class SheetApp : FakeWindow
{
    public Dictionary<string, Field> Cells { get; } = [];
    public SheetApp(FakeDesktop pc) : base(pc, "Excel", "excel.exe")
    {
        string[,] rows = { { "Item", "Cost" }, { "Flights", "1200" }, { "Hotel", "1850" }, { "Food", "600" }, { "Train", "500" }, { "", "" }, { "", "" } };
        for (var r = 0; r < rows.GetLength(0); r++)
            for (var c = 0; c < 2; c++) Cells[$"{(char)('A' + c)}{r + 1}"] = new Field { Text = rows[r, c] };
        Focus = "field:A1";
    }
    public override string Title => "budget.xlsx - Excel";
    public override IEnumerable<Item> Items()
    {
        yield return Button("File", () => { }, role: "tab"); yield return Button("Home", () => { }, role: "tab"); yield return Button("Formulas", () => { }, role: "tab");
        // A click on a cell selects what it holds, so typing replaces it.
        foreach (var (name, field) in Cells) yield return Input(name, field) with { Click = () => field.Selected = field.Text };
    }
    public override string Text => string.Join("\n", Cells.Where(c => c.Value.Text.Length > 0).GroupBy(c => c.Key[1..]).Select(g => string.Join("\t", g.Select(c => c.Value.Text))));
}
