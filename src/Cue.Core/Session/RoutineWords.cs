using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Session;

public enum RoutineAct { Make, List, Tell, Delete, Rename, Change }

/// <summary>What the owner wants with their routines.</summary>
/// <param name="Name">As they said it. Empty: it was not said, or it is not clear where it ends.</param>
/// <param name="Steps">Make: the requests. Empty: none was said. Null: the sentence cannot be split surely, so <paramref name="Said"/> is for Claude.</param>
/// <param name="To">Rename: the new name.</param>
/// <param name="Plain">Make: they said "routine", so there is no doubt that they want one.</param>
public sealed record RoutineAsk(RoutineAct Act, string Name = "", IReadOnlyList<string>? Steps = null, string Said = "", string To = "", bool Plain = false);

/// <summary>
/// Reads "when I say focus time, open my thesis scene, volume 20 and ..." and what else is said about routines. Splitting a sentence
/// into requests is language, so this answers only where every part begins like an order; the rest is for Claude.
/// </summary>
internal static partial class RoutineWords
{
    /// <summary>The same for "Focus time", "focus time." and "my focus time routine".</summary>
    public static string Key(string name)
    {
        var s = Around().Replace(Spoken.Phrase(Spoken.Clean(name)), "");
        return string.Concat(Spoken.Tokens(s).Select(w => Spoken.Digit(w)?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? w));
    }

    /// <summary>The routine whose name these words are, with "run" or "my ... routine" around it or not.</summary>
    /// <param name="plain">Whether words are a plain command. That always wins: a scene or an app may have come later than the routine.</param>
    public static Routine? Find(string words, RoutineBook book, Func<string, bool> plain)
    {
        if (book.All.Count == 0 || words.Length > 100) return null;
        var s = Correcting().Replace(Spoken.Clean(words), "");
        if (Named(s) is { } sure) return sure;
        // "Focused thyme": the whole sentence sounds like a name and is nothing else.
        return Voice.OwnWords.Fix(s, book.Names) is var better && better != s ? Named(better) : null;

        Routine? Named(string said)
        {
            if (book.Get(said) is { } whole && (Called().IsMatch(said.TrimEnd('.', '!', '?', ' ')) || !plain(said))) return whole;
            if (Running().Match(said) is not { Success: true } m || book.Get(m.Groups["n"].Value) is not { } r) return null;
            return m.Groups["r"].Success || m.Groups["q"].Success || !plain(said) ? r : null;
        }
    }

    /// <summary>"Stop focus time", while it runs.</summary>
    public static bool Stops(string words, Routine r) => Stopping().Match(Spoken.Clean(words)) is { Success: true } m && (Key(m.Groups["n"].Value) == Key(r.Name) || Key(m.Groups["n"].Value) is "" or "routine");

    /// <summary>Something to be done with the routines themselves, or null.</summary>
    public static RoutineAsk? Read(string words, RoutineBook book)
    {
        if (words.Length > 3_000) return null;
        var s = Correcting().Replace(Spoken.Clean(words), "");
        if (s.Length == 0) return null;
        if (WhenISay().Match(s) is { Success: true } w) return Make(w.Groups["rest"].Value, s, plain: false);
        if (AtTheEnd().Match(s) is { Success: true } e && First(e.Groups["body"].Value) is { } verb && Orders.Contains(verb) && !Free.Contains(verb))
            return Split(e.Groups["body"].Value) is { } steps && Good(e.Groups["n"].Value) is { } name ? new(RoutineAct.Make, name, steps, s) : new(RoutineAct.Make, Said: s);
        if (!s.Contains("routine", StringComparison.OrdinalIgnoreCase))
        {
            // Without the word only for a name there is: "what does focus time do" and "delete focus time".
            if (Telling().Match(s) is { Success: true } t && book.Get(t.Groups["n"].Value) is { } told) return new(RoutineAct.Tell, told.Name);
            if (Deleting().Match(s) is { Success: true } d && book.Get(d.Groups["n"].Value) is { } gone) return new(RoutineAct.Delete, gone.Name);
            if (Renaming().Match(s) is { Success: true } r && book.Get(r.Groups["n"].Value) is { } other) return new(RoutineAct.Rename, other.Name, To: Trim(r.Groups["to"].Value));
            return null;
        }
        if (Listing().IsMatch(s)) return new(RoutineAct.List);
        if (Making().Match(s) is { Success: true } m) return Make(m.Groups["rest"].Value, s, plain: true);
        if (Telling().Match(s) is { Success: true } what && Meant(what.Groups["n"].Value) is { } a) return new(RoutineAct.Tell, a);
        if (Deleting().Match(s) is { Success: true } delete && Meant(delete.Groups["n"].Value) is { } b) return new(RoutineAct.Delete, b);
        if (Renaming().Match(s) is { Success: true } rename && Meant(rename.Groups["n"].Value) is { } c) return new(RoutineAct.Rename, c, To: Trim(rename.Groups["to"].Value));
        // "Add Spotify to my focus time routine".
        if (Changing().IsMatch(s) && book.All.FirstOrDefault(r => Spoken.Compact(s).Contains(Spoken.Compact(r.Name), StringComparison.Ordinal)) is { } known) return new(RoutineAct.Change, known.Name);
        return null;

        // "What is a good morning routine?" and "delete my workout routine" may be about anything. "The routine focus time" is not, also when there is none.
        string? Meant(string name) => book.Get(Bare(name)) is { } r ? r.Name : TheRoutine().IsMatch(name) && Bare(TheRoutine().Replace(name, "")) is { Length: > 0 } said ? book.Get(said)?.Name ?? said : null;
    }

    private static RoutineAsk Make(string rest, string all, bool plain)
    {
        rest = CalledSo().Replace(rest.Trim(' ', ','), "");
        if (rest.Length == 0) return new(RoutineAct.Make, Steps: [], Said: all, Plain: plain);
        string name, body;
        if (InQuotes().Match(rest) is { Success: true } q) (name, body) = (q.Groups["n"].Value, rest[q.Length..]);
        else if (LeadIn().Match(rest) is { Success: true } lead && (Pause().Match(rest) is not { Success: true } before || lead.Index <= before.Index)) (name, body) = (rest[..lead.Index], rest[(lead.Index + lead.Length)..]);
        else if (Pause().Match(rest) is { Success: true } pause) (name, body) = (rest[..pause.Index], rest[(pause.Index + pause.Length)..]);
        // "Make a routine called focus time". After "when I say" there has to be more, so the comma was only not heard.
        else return plain && Good(rest) is { } only ? new(RoutineAct.Make, only, [], all, Plain: true) : new(RoutineAct.Make, Said: all, Plain: plain);
        if (Good(name) is not { } good) return new(RoutineAct.Make, Said: all, Plain: plain);
        body = Leading().Replace(body, "").Trim();
        return new(RoutineAct.Make, good, body.Length == 0 ? [] : Split(body), all, Plain: plain);
    }

    /// <summary>A name that can stand as it was said. "That opens" is no name, and an order in the middle of it means that a comma was not heard.</summary>
    private static string? Good(string name)
    {
        name = Trim(name);
        var words = Spoken.Tokens(name);
        return words.Length is 0 or > 5 || name.Length > RoutineBook.LongestName || words.Any(w => w is "that" or "which" or "to" or "and" or "for") || words.Skip(1).Any(w => Orders.Contains(w) && !Nouns.Contains(w)) ? null : name;
    }

    internal static string Trim(string name)
    {
        name = Around().Replace(name.Trim(' ', '.', ',', ':', ';', '!', '?', '"', '\''), "").Trim();
        return Spoken.Upper(name);
    }

    private static string Bare(string name) => Trim(CalledSo().Replace(name, ""));

    /// <summary>The requests in a sentence, or null when that is not sure: every one of them has to begin like an order.</summary>
    public static IReadOnlyList<string>? Split(string body)
    {
        var parts = Between().Split(body).Select(Tidy).Where(p => p.Length > 0).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            if (First(parts[i]) is not { } verb || !Orders.Contains(verb)) return null;
            // "Tell Mia I am late and call me back": where a message ends is not for rules. At the end of all, nothing comes after it.
            if (Free.Contains(verb) && i < parts.Count - 1 || Joining().IsMatch(parts[i])) return null;
        }
        return parts.Count == 0 ? null : parts;
    }

    /// <summary>One request without what only joined it to the one before.</summary>
    internal static string Tidy(string part)
    {
        part = Space().Replace(part, " ").Trim(' ', ',', ';', '.', '!', '?', ':');
        string before;
        do { before = part; part = Joined().Replace(part, "").Trim(); } while (part != before);
        return Spoken.Clean(part);
    }

    /// <summary>It begins with a verb, so "I will ..." can stand before it.</summary>
    internal static bool Begins(string s) => First(s) is { } verb && Orders.Contains(verb) && verb is not ("volume" or "brightness" or "dark" or "light" or "what" or "whats" or "how");

    private static string? First(string s) => Spoken.Tokens(s).FirstOrDefault();

    /// <summary>How requests begin that are plainly orders.</summary>
    private static readonly HashSet<string> Orders =
        ["open", "close", "set", "turn", "play", "pause", "stop", "start", "launch", "run", "switch", "go", "show", "hide", "mute", "unmute", "lock", "put", "move", "snap", "minimize", "minimise", "maximize", "maximise", "take", "empty",
         "make", "increase", "decrease", "raise", "lower", "dim", "brighten", "enable", "disable", "volume", "brightness", "resume", "skip", "read", "check", "find", "search", "look", "tell", "give", "send", "write", "type", "text", "email",
         "message", "say", "reply", "remind", "wake", "add", "create", "save", "wrap", "quit", "exit", "summarize", "summarise", "what", "whats", "how", "bring", "clear", "copy", "paste", "click", "press", "scroll", "refresh", "reload",
         "connect", "disconnect", "restart", "log", "sign", "pull", "load", "join", "call", "cancel", "ask", "google", "note", "remember", "post", "do", "kill", "arrange", "focus", "dark", "light", "archive", "delete", "remove", "print", "fill", "download", "sort", "shut"];

    /// <summary>After these comes text or a question of any form, which can have a comma or an "and" of its own.</summary>
    private static readonly HashSet<string> Free =
        ["tell", "send", "write", "type", "text", "email", "message", "say", "reply", "remind", "search", "find", "look", "google", "add", "remember", "note", "post", "what", "whats", "how", "ask", "create", "make", "call", "read", "give", "check"];

    /// <summary>Also the end of a name: "work start", "movie light", "deep focus".</summary>
    private static readonly HashSet<string> Nouns = ["start", "stop", "focus", "light", "dark", "volume", "brightness", "call", "play", "check", "note", "post", "text", "email", "message", "read", "look", "run", "save", "load", "wake", "wrap", "press", "log", "empty", "work"];

    // ---- Claude splits it ----

    /// <summary>What Claude is asked, in a conversation of its own. The owner's sentence is all it gets.</summary>
    public static string Question(string said)
    {
        var sb = new StringBuilder();
        sb.Append("The owner gives a name to a list of requests, so that saying the name later does all of them. Nothing is done now, so write no steps. Answer in exactly this form and nothing else:\n");
        sb.Append("name: the words they will say\ndo: the first request\ndo: the next request\n\n");
        sb.Append("Each request is one order that is clear when it is said alone, in the owner's own words and in their order. Keep a message together with its whole text. Two apps to open are two requests. Repeat a verb they left out (\"open Word and Excel\" is \"open Word\" and \"open Excel\"). Add nothing they did not say. ");
        sb.Append("If they gave no name, write \"name: none\". If they do not set up such a list, but ask or want something else, answer only: none\n\n");
        sb.Append($"The owner said: {said.ReplaceLineEndings(" ")}\n");
        return sb.ToString();
    }

    /// <summary>What Claude made of it. Null: the owner wants something else, or the answer cannot be used.</summary>
    /// <param name="name">The name when it is known already.</param>
    public static (string Name, IReadOnlyList<string> Steps)? Answer(IEnumerable<string> lines, string said, out bool other, string name = "")
    {
        other = false;
        var steps = new List<string>();
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            if (Line().Match(line) is not { Success: true } m)
            {
                if (steps.Count == 0 && line.Trim('.', ' ').Equals("none", StringComparison.OrdinalIgnoreCase)) { other = true; return null; }
                continue;
            }
            var value = m.Groups["v"].Value.Trim().Trim('"');
            if (m.Groups["k"].Value.Equals("do", StringComparison.OrdinalIgnoreCase)) { if (Tidy(value) is { Length: > 0 } step) steps.Add(step); }
            else if (name.Length == 0 && !value.Trim('.').Equals("none", StringComparison.OrdinalIgnoreCase)) name = Trim(value);
        }
        var own = Spoken.Tokens(said).ToHashSet();
        // Only what the owner said: a name in its words, and requests that share at least half of theirs.
        if (Spoken.Tokens(name).Any(w => !own.Contains(w))) name = "";
        if (steps.Count == 0 || steps.Any(s => Spoken.Tokens(s) is var w && w.Count(own.Contains) * 2 < w.Length)) return null;
        return (name, steps);
    }

    // ---- what the owner reads ----

    /// <summary>"1. open my thesis scene. 2. volume 20."</summary>
    public static string Told(IReadOnlyList<string> steps) => string.Join(' ', steps.Select((s, i) => $"{i + 1}. {s.TrimEnd('.', '!', '?')}."));
    public static string Listed(IReadOnlyList<string> steps) => string.Join('\n', steps.Select((s, i) => $"{i + 1}. {s}"));

    /// <summary>
    /// The words of a saved request as the safety rules see them. "Click yes" is an answer when the owner says it with the question before
    /// them. Said weeks ago, it is none. So a saved request names no button.
    /// </summary>
    public static string NoYes(string request) => Pressing().Replace(request, "use");

    [GeneratedRegex(@"\b(?:click|press|hit|tap|choose|select|push)\b", RegexOptions.IgnoreCase)] private static partial Regex Pressing();
    [GeneratedRegex(@"^(?:the |my |our |a |an )+(?=\S)| routine$", RegexOptions.IgnoreCase)] private static partial Regex Around();
    [GeneratedRegex(@" routine$", RegexOptions.IgnoreCase)] private static partial Regex Called();
    [GeneratedRegex(@"^(?:routine )?(?:called |named )", RegexOptions.IgnoreCase)] private static partial Regex CalledSo();
    [GeneratedRegex(@"^(?:the |my )?routine (?:called |named )?(?=\S)", RegexOptions.IgnoreCase)] private static partial Regex TheRoutine();
    [GeneratedRegex(@"^(?:(?:run|start|do|begin|trigger|activate|(?<open>open|launch|play|use))(?: up)? )?(?:the |my |our )?(?<q>routine (?:called |named )?)?(?<n>.+?)(?<r> routine)?[.!?]*$(?(open)(?(r)|(?(q)|(?!))))", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)] private static partial Regex Running();
    [GeneratedRegex(@"^(?:stop|cancel|end|quit|abort|interrupt) (?:the |my |this |that )?(?:routine )?(?<n>.*)$", RegexOptions.IgnoreCase)] private static partial Regex Stopping();
    [GeneratedRegex(@"^(?:(?:oh|uh|wait) )*(?:no|wait|sorry|actually)\s*,\s*(?=\S)", RegexOptions.IgnoreCase)] private static partial Regex Correcting();
    [GeneratedRegex(@"^(?:(?:from now on|in future),? )?(?:every time|each time|any time|anytime|whenever|when|if|once) i (?:say|tell you)(?: to you)?(?: the words?)?[,:]? (?<rest>.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex WhenISay();
    [GeneratedRegex(@"^(?<body>.+?),? (?:every time|each time|whenever|when) i say (?<n>[^,.;:]+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex AtTheEnd();
    [GeneratedRegex(@"^(?:make|create|add|set up|save|build|define)(?: me)?(?: a| an| the| my| this)?(?: new)? routine\b[:,]?(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex Making();
    [GeneratedRegex(@"^(?:what|which) routines (?:do i have|are there|have i got|did i (?:save|make))|^(?:list|show)(?: me)?(?: all)?(?: my| the)? routines$|^what are my routines$|^do i have (?:any )?routines$", RegexOptions.IgnoreCase)] private static partial Regex Listing();
    [GeneratedRegex(@"^what(?: does|'s in| is in|'s| is| are the steps (?:of|in)) (?<n>.+?)(?: (?:do|mean))?$|^(?:show|tell|read)(?: me)? (?<n>(?:the |my )?(?:routine .+|.+ routine))$", RegexOptions.IgnoreCase)] private static partial Regex Telling();
    [GeneratedRegex(@"^(?:delete|remove|forget|erase|get rid of) (?<n>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Deleting();
    [GeneratedRegex(@"^(?:rename|change the name of) (?<n>.+?) (?:to|into|as) (?<to>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Renaming();
    [GeneratedRegex(@"^(?:add|change|edit|update|put|remove|take)\b", RegexOptions.IgnoreCase)] private static partial Regex Changing();
    [GeneratedRegex(@"^(?:(?:called|named|for|with the name) )?""(?<n>[^""]+)""[.,:;]?\s*")] private static partial Regex InQuotes();
    [GeneratedRegex(@"\s*[,:;.!?](?=\s|$)\s*")] private static partial Regex Pause();
    [GeneratedRegex(@"[,:]? (?:i want you to|i'd like you to|i would like you to|you should|you have to|you need to|do the following|do this|it should|cue should|that means|it means|then)\b[,:]? ?", RegexOptions.IgnoreCase)] private static partial Regex LeadIn();
    [GeneratedRegex(@"^(?:(?:please|then|and|i want you to|i'd like you to|i would like you to|you should|you have to|you need to|do the following|do this|it should|cue should|that means|it means|can you|could you)\b[,: ]*)+", RegexOptions.IgnoreCase)] private static partial Regex Leading();
    [GeneratedRegex(@"\s*[,;.!?:](?=\s|$)\s*|\s+(?:and then|then|and)\s+(?=(?:open|close|set|turn|play|pause|stop|start|launch|run|switch|go|show|hide|mute|unmute|lock|put|move|snap|minimi[sz]e|maximi[sz]e|take|empty|make|increase|decrease|raise|lower|dim|brighten|enable|disable|volume|brightness|resume|skip|read|check|find|search|look|tell|give|send|write|type|text|email|message|say|reply|remind|add|create|save|wrap|quit|exit|summari[sz]e|what|what's|how|bring|clear|copy|paste|click|press|scroll|refresh|reload|connect|disconnect|restart|pull|load|join|call|cancel|ask|google|note|remember|post|do|archive|delete|remove|print|fill|download|sort|shut)\b)", RegexOptions.IgnoreCase)] private static partial Regex Between();
    /// <summary>Something is left that may be a second request: "Word and Excel".</summary>
    [GeneratedRegex(@"\b(?:and|then)\b|&", RegexOptions.IgnoreCase)] private static partial Regex Joining();
    [GeneratedRegex(@"^(?:and|then|also|finally|lastly|first|second|third|after that|afterwards|next(?=,))\b[, ]*", RegexOptions.IgnoreCase)] private static partial Regex Joined();
    [GeneratedRegex(@"^(?:[-*]\s*|\d+[.)]\s*)?(?<k>name|do)\s*:\s*(?<v>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Line();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
}
