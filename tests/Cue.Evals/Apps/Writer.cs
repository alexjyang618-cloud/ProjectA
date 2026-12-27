using Cue.Core;

namespace Cue.Evals;

/// <summary>A word processor whose commands lie two and three clicks deep, so that finding one is worth showing.</summary>
internal sealed class WriterApp(FakeDesktop pc) : FakeWindow(pc, "Writer", "writer.exe")
{
    private readonly Field page = new(true) { Text = "Chapter 3. The tide tables of 1890 were made by hand." };
    /// <summary>Which tab is open: Home, Insert, Layout, View, File, Export. Margins: Layout with its list open.</summary>
    public string At { get; private set; } = "Home";
    public string Margins { get; private set; } = "Normal";
    public bool Exported { get; private set; }
    public override string Title => Exported ? "chapter3.pdf - Writer" : "chapter3 - Writer";
    public override IEnumerable<Item> Items()
    {
        foreach (var t in (string[])["File", "Home", "Insert", "Layout", "Review", "View"]) yield return new Item("tab:" + t, "tab", t) { On = At == t || t == "Layout" && At == "Margins" || t == "File" && At == "Export", Click = () => At = t };
        switch (At)
        {
            case "File":
                foreach (var b in (string[])["New", "Open", "Save as", "Print", "Share", "Close"]) yield return Button(b, () => { }, role: "menuitem");
                yield return Button("Export", () => At = "Export", role: "menuitem");
                yield break;
            case "Export":
                yield return Button("Create PDF document", () => { Exported = true; At = "Home"; });
                yield return Button("Change file type", () => { });
                yield return Button("Back", () => At = "File");
                yield break;
            case "Home": foreach (var b in (string[])["Bold", "Italic", "Underline", "Bullets"]) yield return Button(b, () => { }); break;
            case "Insert": foreach (var b in (string[])["Table", "Pictures", "Page number", "Header"]) yield return Button(b, () => { }); break;
            case "Layout" or "Margins":
                foreach (var b in (string[])["Orientation", "Size", "Columns"]) yield return Button(b, () => { });
                yield return Button("Margins", () => At = At == "Margins" ? "Layout" : "Margins");
                if (At == "Margins") foreach (var m in (string[])["Normal", "Narrow", "Wide"]) yield return new Item("margin:" + m, "menuitem", m) { On = Margins == m, Click = () => { Margins = m; At = "Layout"; } };
                break;
        }
        yield return Input("Page 1", page, "textarea");
    }
    public override string Text => page.Text;
}
