using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>Some: something is there that was not. Grave: and it speaks of money, deleting, sending, rights or consent.</summary>
internal enum News { None, Some, Grave }

/// <summary>What Cue typed, chose and ticked itself in this job. A page that shows it again tells nothing new.</summary>
internal sealed class OwnValues
{
    private readonly HashSet<string> raw = [], whole = [], words = [], ticked = [];

    public void Clear() { raw.Clear(); whole.Clear(); words.Clear(); ticked.Clear(); }
    public void Tick(string label) => ticked.Add(RiskyWords.Fold(label));
    public bool Ticked(string label) => ticked.Contains(RiskyWords.Fold(label));

    /// <param name="typed">It came from the owner's list. What was chosen is a name that the page made up.</param>
    public void Add(string value, bool typed = false)
    {
        raw.Add(value);
        foreach (var line in value.Split('\n'))
        {
            var fold = FormSeen.Plain(line);
            if (fold.Contains(' ') && (typed || !FormSeen.IsStrong(fold))) whole.Add(fold);
            words.UnionWith(FormSeen.Words(RiskyWords.Fold(line)));
        }
    }

    public bool Has(string word) => words.Contains(word);
    /// <summary>A line without the amounts Cue typed.</summary>
    public string WithoutRaw(string line) { foreach (var v in raw) if (v.Length > 2) line = line.Replace(v, " ", StringComparison.OrdinalIgnoreCase); return line; }
    /// <summary>A folded text without the values that stand in it whole: "Grant Miller was added" says no more than "was added".</summary>
    public string Without(string fold)
    {
        var text = $" {fold} ";
        foreach (var v in whole.OrderByDescending(v => v.Length)) text = text.Replace($" {v} ", " ", StringComparison.Ordinal);
        return text.Trim();
    }
}

/// <summary>
/// A form as it was when the owner was asked about its button. A yes is for that, so a later one has to be the same: no list of bad
/// words is ever complete, and a page can turn into another one under the same address. Not news are only digits, what Cue entered
/// itself, and the few words with which a form says that it has saved something.
/// </summary>
internal sealed partial class FormSeen
{
    internal static readonly Risk[] Strong = [Risk.Send, Risk.Post, Risk.Buy, Risk.Delete, Risk.Uninstall, Risk.Install, Risk.SignOut, Risk.Security, Risk.Grant, Risk.Power, Risk.Submit];
    private static readonly Risk[] Any = Enum.GetValues<Risk>().Where(r => r != Risk.None).ToArray();

    private string title = "";
    private readonly HashSet<string> fields = [], buttons = [], buttonWords = [], popupWords = [], states = [], lines = [], words = [];
    private readonly List<(string Name, string Value)> query = [];
    private List<Control> controls = [];
    private string[] text = [];

    /// <param name="before">What drop-downs and boxes showed before the form was filled in.</param>
    public static FormSeen Of(ScreenState s, IEnumerable<string>? before = null)
    {
        var f = new FormSeen { title = Plain(s.Title), controls = [.. s.Controls.Where(c => IsInput(c) || c.Role == "button")], text = (s.Text ?? "").Split('\n') };
        foreach (var c in f.controls)
        {
            var name = Plain(c.Label);
            f.words.UnionWith(Words(name));
            if (c.Role == "button") { f.buttons.Add(name); f.buttonWords.UnionWith(Words(name)); }
            else f.fields.Add(Name(c));
            if (c.Role == "popup") f.popupWords.UnionWith(Words(name));
        }
        foreach (var line in f.text) { var fold = RiskyWords.Fold(line); f.lines.Add(fold); f.words.UnionWith(Words(Plain(line))); }
        f.states.UnionWith(StatesOf(s));
        f.states.UnionWith(before ?? []);
        f.query.AddRange(Query(s.Url));
        return f;
    }

    /// <summary>What is here that was not in the form of the yes.</summary>
    public News NewsSince(FormSeen yes, OwnValues own)
    {
        var news = News.None;
        if (title != yes.title) Add(title);
        foreach (var c in controls)
        {
            var name = Plain(c.Label);
            if (c.Role == "button")
            {
                // What stands beside each saved person: "Edit Ana Ruiz".
                if (!yes.buttons.Contains(name) && !Words(own.Without(name)).All(w => yes.buttonWords.Contains(w) || own.Has(w) || w is "edit" or "view" or "select")) Add("");
                continue;
            }
            if (!yes.fields.Contains(Name(c)))
            {
                var rest = Words(own.Without(name));
                if (name.Length == 0 || !rest.All(w => w is "select" or "row" || c.Role == "popup" && (yes.popupWords.Contains(w) || own.Has(w))) || IsStrong(name)) Add(name);
            }
            if (State(c) is not { } state || yes.states.Contains(state)) continue;
            if (c.Role == "popup" ? !Words(RiskyWords.Fold(c.Value ?? "")).All(w => own.Has(w)) : !own.Ticked(c.Label)) Add(c.Role == "popup" ? c.Value ?? "" : name);
        }
        foreach (var line in text)
        {
            if (yes.lines.Contains(RiskyWords.Fold(line)) || Marks.Contains(RiskyWords.Fold(line))) continue;
            var bare = own.WithoutRaw(line);
            var rest = own.Without(Plain(line));
            if (Currency().IsMatch(bare) || IsGrave(rest)) return News.Grave;
            if (!Words(rest).All(w => yes.words.Contains(w) || own.Has(w) || Saved.Contains(w))) news = News.Some;
        }
        // Every part of the address has to be there still. One more may say "saved=1", but not what is to be done, or to which record.
        if (yes.query.Any(q => !query.Contains(q))) Add("");
        foreach (var q in query.Where(q => !yes.query.Contains(q)))
            if (yes.query.Any(o => o.Name == q.Name) || Doing().IsMatch(q.Name) || IsGrave(q.Name + " " + q.Value)) Add(q.Name + " " + q.Value);
        return news;

        void Add(string what) => news = IsGrave(what) ? News.Grave : news == News.Grave ? news : News.Some;
    }

    /// <summary>The title, a box or what a drop-down shows names something that is asked about each time, whether it is new or not.</summary>
    public static bool SaysRisk(ScreenState s) => IsStrong(s.Title) || Paying().IsMatch(RiskyWords.Fold(s.Title))
        || s.Controls.Any(c => c.Role is "checkbox" or "radio" or "switch" && IsStrong(c.Label) || c.Role == "popup" && IsStrong(c.Value ?? ""));

    public static IEnumerable<string> StatesOf(ScreenState s) => s.Controls.Select(State).OfType<string>();
    public static bool IsStrong(string name) => Strong.Contains(RiskyWords.Of(name, "button").Risk);
    /// <summary>Folded and without numbers: "3 people" and "4 people" say the same.</summary>
    public static string Plain(string s) => string.Join(' ', Words(RiskyWords.Fold(s)).Where(w => w.Any(char.IsLetter)));
    public static string[] Words(string fold) => fold.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static bool IsInput(Control c) => c.IsField || c.Role is "password" or "popup" or "checkbox" or "radio" or "switch" or "slider";
    private static string Name(Control c) => c.Role + " " + Plain(c.Label);
    private static string? State(Control c) => c.Role switch
    {
        "popup" => $"popup {Plain(c.Label)}={RiskyWords.Fold(c.Value ?? "")}",
        "checkbox" or "radio" or "switch" when c.On == true => Name(c) + "=on",
        _ => null,
    };
    public static bool IsGrave(string s) => Currency().IsMatch(s) || RiskyWords.Fold(s) is var fold && (Grave().IsMatch(fold) || RiskyWords.Names(fold, Any));

    private static IEnumerable<(string, string)> Query(string? url)
    {
        if (url?.IndexOf('?', StringComparison.Ordinal) is not (>= 0 and var at)) yield break;
        foreach (var part in url[(at + 1)..].Split('#')[0].Split('&', ';'))
            if (part.Split('=', 2) is var pair && part.Length > 0) yield return (Uri.UnescapeDataString(pair[0]).ToLowerInvariant(), pair.Length > 1 ? Uri.UnescapeDataString(pair[1]) : "");
    }

    /// <summary>The lines that Cue itself puts between the parts of a long page.</summary>
    private static readonly HashSet<string> Marks = ["", "further down not on screen now", "further up not on screen now"];

    /// <summary>How a form says that it took something, and when.</summary>
    private static readonly HashSet<string> Saved =
    [
        .. Words("""
            saved added created stored recorded submitted received entered was were has have been is successfully success successful thank thanks you your the a new and of for it so far done ok okay
            record records entry entries item items person people response responses row rows last recent latest showing at on am pm utc just now today yesterday ago second seconds minute minutes
            january february march april may june july august september october november december jan feb mar apr jun jul aug sep sept oct nov dec monday tuesday wednesday thursday friday saturday sunday mon tue wed thu fri sat sun
            gespeichert hinzugefugt eingereicht angelegt wurde wurden erfolgreich danke eintrag eintrage enregistre enregistree ajoute ajoutee ete succes avec merci guardado guardada anadido anadida agregado agregada correctamente exito gracias registro registros
            salvato salvata aggiunto aggiunta successo grazie salvo adicionado sucesso obrigado opgeslagen toegevoegd bedankt
            """.Replace('\n', ' ')),
    ];

    [GeneratedRegex(@"[$€£¥₹₽₩]")] private static partial Regex Currency();
    [GeneratedRegex(@"^(?:checkout|payments?|billing|kasse|paiement|pago|pagamento)\b")] private static partial Regex Paying();
    [GeneratedRegex(@"^(?:action|act|do|cmd|command|op|operation|task|method|mode|step|stage|page|view|screen|tab|form|type|target|event|func|function|route|path|next|redirect|return|url|id|ids|uid|user|account|record|item|all|\w+id|\w+_id)$")] private static partial Regex Doing();
    [GeneratedRegex(@"\b(?:usd|eur|gbp|chf|dollars?|euros?|pounds?|pay\w*|paid|refund\w*|transfer\w*|charg\w*|bill|billed|billing|invoice\w*|amount|price|fee|fees|cost|costs|bid|donat\w*|subscri\w*|order\w*|buy\w*|purchas\w*|sale|sell|delet\w*|remov\w*|eras\w*|wip(?:e|ed)|reset\w*|terminat\w*|cancel\w*|clos(?:e|ed|ing)|resign\w*|agree\w*|consent\w*|authori[sz]\w*|approv\w*|sign|signs|signed|signature|terms|publish\w*|public|publicly|post|posted|sent|send|sends|message|shar(?:e|ed)|admin\w*|permission\w*|rights|grant\w*|upgrade\w*|account|final)\b|losch|entfern|bestell|zahl|supprim|payer|elimin|borra|pagar")] private static partial Regex Grave();
}
