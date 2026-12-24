namespace Cue.Core.Tests.Session;

/// <summary>A window with a list and a window with a form that behave like real ones: Save empties the form, a drop-down has to be opened first.</summary>
internal sealed class FormPc
{
    public const string Ask = "take the people in the spreadsheet and add each one to the form";
    public const string Address = "https://crm.example-app.io/people/new";

    private readonly Rig rig;
    private readonly Dictionary<int, string> values = [];
    private bool open;

    public readonly List<string> Saved = [];
    public readonly string[] Names;
    public bool OnList;
    public string Button = "Save and add another";
    public Step Press => new Step.Click(5, Button);
    /// <summary>After Save the page says "Saving..." until somebody waited.</summary>
    public bool Slow, Saving;
    /// <summary>Changes what the window looks like, although nothing got on.</summary>
    public int Clock;
    /// <summary>What the form does not take: it says so in its text and keeps the values.</summary>
    public Func<IReadOnlyDictionary<int, string>, bool> Refuses = _ => false;
    /// <summary>The page empties the form so long after Save.</summary>
    public TimeSpan Late;
    private DateTime? empties;
    public Action<int>? OnSave;
    /// <summary>The page is loaded again: what was typed is gone.</summary>
    public void Clear() { values.Clear(); Draw(); }
    public readonly List<string> Full = [];

    public FormPc(Rig rig, int people, bool onList = false)
    {
        this.rig = rig;
        Names = [.. Enumerable.Range(1, people).Select(Name)];
        OnList = onList;
        rig.Pc.OnStep = Do;
        rig.Pc.OnRead = () => { if (empties <= rig.Time.Now) { empties = null; values.Clear(); Draw(); } };
        Draw();
    }

    public static string Name(int i) => $"Person Number{i} Of List";
    public string List => string.Join('\n', Names);

    public static Step Country => new Step.Click(3, "Country");
    public static Step Germany => new Step.Click(6, "Germany");
    public static Step Active => new Step.Click(4, "Active");
    public static Step Save => new Step.Click(5, "Save and add another");
    public static Step Look => new Step.Look();
    public Step[] Fill(int n) => [new Step.Type(1, Names[n]), new Step.Type(2, $"p{n}@x.org")];
    /// <summary>One whole item in one turn.</summary>
    public Step[] Enter(int n) => [.. Fill(n), Save, Look];

    private Control At(int n, string role, string label, bool? on = null) =>
        new(n, role, label, new Box(10, 20 * n, 80, 18), on, role == "field" ? values.GetValueOrDefault(n, "") : role == "popup" ? values.GetValueOrDefault(n, "Choose") : null);

    public void Draw()
    {
        OpenWindow list = new(OnList ? 1 : 2, 1, "Excel", "people.xlsx", default, Front: OnList), form = new(OnList ? 2 : 1, 2, "Google Chrome", "New person", default, Front: !OnList);
        if (OnList)
        {
            rig.Pc.Screen = new ScreenState { App = "Excel", Exe = "excel.exe", Title = "people.xlsx", Handle = 1, Text = List, Windows = [list, form], Controls = [new(1, "button", "Share", new Box(1, 1, 9, 9))] };
            return;
        }
        List<Control> all = Saving ? [At(1, "button", "Saving")] : [At(1, "field", "Name"), At(2, "field", "Email"), At(3, "popup", "Country"), At(4, "checkbox", "Active", values.ContainsKey(4)), At(5, "button", Button)];
        if (open) all.AddRange([At(6, "listitem", "Germany"), At(7, "listitem", "France")]);
        rig.Pc.Screen = new ScreenState { App = "Google Chrome", Exe = "chrome.exe", Title = "New person" + (Clock > 0 ? $" ({Clock})" : ""), Url = Address, Handle = 2, Text = "Name Email Country Active", Windows = [form, list], Controls = all };
    }

    private StepResult Do(Step step, ScreenState on)
    {
        var fact = "did " + step.GetType().Name.ToLowerInvariant();
        switch (step)
        {
            case Step.Focus: OnList = !OnList; break;
            case Step.Type { N: { } n } t: values[n] = t.Text; fact = $"typed {t.Text.Length} characters into \"{on.Find(n)?.Label}\""; break;
            case Step.Click { N: 3 }: open = true; break;
            case Step.Click { N: 4 }: if (!values.Remove(4)) values[4] = "on"; break;
            case Step.Click { N: 6 or 7 }: values[3] = "Germany"; open = false; break;
            case Step.Click { N: 5 } when Refuses(values): break;
            case Step.Click { N: 5 }:
                Saved.Add(values.GetValueOrDefault(1, "")); Full.Add(values.GetValueOrDefault(1, "") + "," + values.GetValueOrDefault(2, ""));
                if (Late > TimeSpan.Zero) empties = rig.Time.Now + Late; else values.Clear();
                Saving = Slow; OnSave?.Invoke(Saved.Count); break;
        }
        Draw();
        return StepResult.Did(fact);
    }
}
