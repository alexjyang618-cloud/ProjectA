using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>Some: something is there that was not. Grave: and it speaks of money, deleting, sending, rights or consent.</summary>
internal enum News { None, Some, Grave }

/// <summary>
/// What Cue typed, chose and ticked itself in this job. A page that shows it again tells nothing new. Only whole values count and never
/// their single words, and none that speaks of danger itself: the owner's list may have been written by somebody else.
/// </summary>
internal sealed class OwnValues
{
    private readonly HashSet<string> whole = [], initials = [], chosen = [], ticked = [];

    public void Clear() { whole.Clear(); initials.Clear(); chosen.Clear(); ticked.Clear(); }
    public void Tick(string label) => ticked.Add(RiskyWords.Fold(label));
    public bool Ticked(string label) => ticked.Contains(RiskyWords.Fold(label));
    public bool Chose(string value) => chosen.Contains(RiskyWords.Fold(value));

    /// <param name="typed">It was typed, and not chosen in a list.</param>
    public void Add(string value, bool typed = false)
    {
        if (!typed) chosen.Add(RiskyWords.Fold(value));
        foreach (var line in value.Split('\n'))
        {
            var fold = FormSeen.Plain(line);
            if (fold.Length < 3 || FormSeen.IsGrave(line)) continue;
            whole.Add(fold);
            if (FormSeen.Words(fold) is { Length: > 1 and < 5 } names) { initials.Add(string.Concat(names.Select(n => n[0]))); initials.Add($"{names[0][0]}{names[^1][0]}"); }
        }
    }

    /// <summary>"AR" in the circle beside Ana Ruiz.</summary>
    public bool Initials(string word) => initials.Contains(word);
    /// <summary>A folded text without the values that stand in it whole: "Ana Ruiz was added" says no more than "was added".</summary>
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
    private readonly HashSet<string> fields = [], buttons = [], buttonWords = [], popupWords = [], states = [], lines = [], words = [], links = [], actions = [];
    private readonly List<(string Name, string Value)> query = [];
    private List<Control> controls = [];
    /// <summary>The lines of the page. Left: without what Cue entered and without the row's own buttons, which are in Does.</summary>
    private readonly List<(string Line, string Fold, string Left, bool Own, string[] Does)> text = [];
    /// <summary>The buttons and links that belong to the row of a record Cue entered, and what they do.</summary>
    private readonly Dictionary<Control, string> beside = [];

    /// <param name="before">What drop-downs and boxes showed before the form was filled in.</param>
    public static FormSeen Of(ScreenState s, OwnValues own, IEnumerable<string>? before = null)
    {
        var f = new FormSeen { title = Plain(s.Title), controls = [.. s.Controls.Where(c => IsInput(c) || c.Role is "button" or "link")] };
        foreach (var c in f.controls)
        {
            var name = Plain(c.Label);
            if (c.Role == "link") { f.links.Add(name); continue; }
            f.words.UnionWith(Words(name));
            if (c.Role == "button") { f.buttons.Add(name); f.buttonWords.UnionWith(Words(name)); }
            else f.fields.Add(Name(c));
            if (c.Role == "popup") f.popupWords.UnionWith(Words(name));
        }
        f.Rows(s, own);
        f.states.UnionWith(StatesOf(s));
        f.states.UnionWith(before ?? []);
        f.query.AddRange(Query(s.Url));
        return f;
    }

    /// <summary>
    /// Many pages list what they saved, with "Edit" and "Delete" in each row. Such a word belongs to a row when a button or link has just
    /// that name and it stands behind a value Cue entered, in the same line or in the next ones. "Delete Ana Ruiz" as a sentence is none.
    /// </summary>
    private void Rows(ScreenState s, OwnValues own)
    {
        var named = controls.Where(c => c.Role is "button" or "link").Select(c => Plain(c.Label)).ToHashSet();
        var told = new List<string>();
        var row = false;
        foreach (var line in (s.Text ?? "").Split('\n'))
        {
            var (fold, plain) = (RiskyWords.Fold(line), Plain(line));
            lines.Add(fold);
            words.UnionWith(Words(plain));
            if (plain.Length == 0) { text.Add((line, fold, "", false, [])); continue; }
            var all = Words(plain);
            var n = all.Length;
            while (n > 0 && RowWords.Contains(all[n - 1]) && named.Contains(all[n - 1])) n--;
            var front = string.Join(' ', all[..n]);
            var rest = own.Without(front);
            string[] does = all[n..];
            var mine = rest != front;
            if (named.Contains(plain) && mine && RowWords.Contains(rest)) (rest, does) = ("", [rest]); // the button "Delete Ana Ruiz" itself
            else if (!mine && !(row && n == 0)) (rest, does) = (own.Without(plain), []);
            row = mine || does.Length > 0;
            told.AddRange(does);
            text.Add((line, fold, rest, mine, does));
        }
        actions.UnionWith(told);
        // The same among the controls, for a page whose text does not show them.
        var loose = new List<(Control On, string Does)>();
        row = false;
        foreach (var c in s.Controls)
        {
            var name = Plain(c.Label);
            var rest = own.Without(name);
            if (c.Role is "button" or "link" && RowWords.Contains(rest)) { if (row || rest != name) { beside[c] = rest; actions.Add(rest); } else loose.Add((c, rest)); }
            else row = rest != name;
        }
        // No more of them than there are rows that name them: one more is a button of its own.
        foreach (var group in loose.GroupBy(l => l.Does))
            if (group.Count() <= told.Count(t => t == group.Key)) foreach (var (c, does) in group) beside[c] = does;
    }

    /// <summary>What is here that was not in the form of the yes.</summary>
    public News NewsSince(FormSeen yes, OwnValues own)
    {
        var news = News.None;
        if (title != yes.title) Add(title);
        foreach (var c in controls)
        {
            var name = Plain(c.Label);
            if (c.Role is "button" or "link")
            {
                if ((c.Role == "button" ? yes.buttons : yes.links).Contains(name)) continue;
                if (beside.TryGetValue(c, out var does)) { if (!yes.actions.Contains(does)) Add(""); continue; }
                var left = own.Without(name);
                // A message that can be closed is no danger.
                if (IsGrave(c.Label) && left is not ("close" or "cancel")) Add(name);
                else if (c.Role == "button" && !Words(left).All(w => yes.buttonWords.Contains(w) || own.Initials(w) || w is "edit" or "view" or "select")) Add("");
                continue;
            }
            if (!yes.fields.Contains(Name(c)))
            {
                var rest = Words(own.Without(name));
                if (name.Length == 0 || !rest.All(w => w is "select" or "row" || c.Role == "popup" && yes.popupWords.Contains(w)) || IsStrong(name)) Add(name);
            }
            if (State(c) is not { } state || yes.states.Contains(state)) continue;
            if (c.Role == "popup" ? !own.Chose(c.Value ?? "") : !own.Ticked(c.Label)) Add(c.Role == "popup" ? c.Value ?? "" : name);
        }
        foreach (var (line, fold, rest, mine, does) in text)
        {
            if (yes.lines.Contains(fold) || Marks.Contains(fold)) continue;
            if (Currency().IsMatch(line) || IsGrave(rest)) return News.Grave;
            var left = Words(rest);
            if (!left.All(w => yes.words.Contains(w) || Saved.Contains(w) || own.Initials(w) && (mine || left.Length == 1)) || !does.All(yes.actions.Contains)) Add("");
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

    /// <summary>What a row of a list offers for its own record. Paying or sending is not among it.</summary>
    private static readonly HashSet<string> RowWords = [.. Words("edit view open copy duplicate delete remove bearbeiten anzeigen loschen entfernen modifier voir supprimer editar ver eliminar borrar excluir modifica elimina rimuovi bewerken bekijken verwijderen")];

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
    [GeneratedRegex(@"\b(?:usd|eur|gbp|chf|dollars?|euros?|pounds?|pay\w*|paid|refund\w*|transfer\w*|charg\w*|bill|billed|billing|invoice\w*|amount|price|fee|fees|cost|costs|wire\w*|bid|donat\w*|subscri\w*|order\w*|buy\w*|purchas\w*|sale|sell|delet\w*|remov\w*|eras\w*|wip(?:e|ed)|reset\w*|terminat\w*|cancel\w*|clos(?:e|ed|ing)|resign\w*|agree\w*|consent\w*|authori[sz]\w*|approv\w*|sign|signs|signed|signature|terms|publish\w*|public|publicly|post|posted|sent|send|sends|message|shar(?:e|ed)|admin\w*|permission\w*|rights|grant\w*|upgrade\w*|account|final)\b|losch|entfern|bestell|zahl|supprim|payer|elimin|borra|pagar")] private static partial Regex Grave();
}
