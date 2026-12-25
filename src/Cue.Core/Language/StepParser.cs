// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Globalization;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// The step language of Contracts/Steps.cs. Forgiving about quotes, capitals and full stops; strict about numbers and verbs:
/// anything it does not know is null and never runs. The prompt that teaches the language is in Prompt.cs.
/// </summary>
public static partial class StepParser
{
    private static readonly HashSet<string> Verbs = new(StringComparer.Ordinal)
    {
        "click", "ctrl+click", "shift+click", "double", "right", "type", "pick", "check", "uncheck", "key", "scroll", "drag", "point", "hover", "show", "look", "read", "see", "wait", "open", "focus", "close", "snap",
        "minimize", "maximize", "web", "go", "volume", "media", "brightness", "system", "find", "search", "calc", "run", "timer", "remind", "cancel", "copy", "clipboard",
        "weather", "scene", "stage", "put", "curtain", "say", "card", "write", "ask", "note", "remember", "forget", "hard", "done",
    };

    private static readonly Dictionary<string, string> VerbAliases = new(StringComparer.Ordinal)
    {
        ["press"] = "key", ["keys"] = "key", ["hotkey"] = "key", ["doubleclick"] = "double", ["double-click"] = "double", ["dblclick"] = "double",
        ["mouseover"] = "hover", ["ctrl-click"] = "ctrl+click", ["control+click"] = "ctrl+click", ["shift-click"] = "shift+click",
        ["rightclick"] = "right", ["right-click"] = "right", ["launch"] = "open", ["goto"] = "go", ["minimise"] = "minimize", ["maximise"] = "maximize",
        ["choose"] = "pick", ["select"] = "pick", ["reminder"] = "remind", ["place"] = "put", ["calculate"] = "calc", ["websearch"] = "search",
    };

    /// <summary>Sites the browser can search directly. Another first word after "web" is part of the search words.</summary>
    internal static readonly HashSet<string> Sites = new(StringComparer.Ordinal)
    {
        "google", "youtube", "wikipedia", "amazon", "maps", "gmail", "drive", "docs", "calendar", "github", "reddit", "spotify", "x", "linkedin", "instagram",
        "facebook", "tiktok", "ebay", "netflix", "images", "news", "bing", "duckduckgo", "translate", "stackoverflow", "imdb", "scholar", "pinterest", "etsy", "walmart",
        "notion", "chatgpt", "claude", "perplexity", "outlook", "twitch", "whatsapp", "booking", "tripadvisor", "yelp",
    };

    private static readonly Dictionary<string, string> SiteAliases = new(StringComparer.Ordinal)
    {
        ["twitter"] = "x", ["googlemaps"] = "maps", ["map"] = "maps", ["wiki"] = "wikipedia", ["yt"] = "youtube", ["mail"] = "gmail", ["web"] = "google", ["site"] = "google", ["search"] = "google", ["insta"] = "instagram",
        ["stack-overflow"] = "stackoverflow", ["ddg"] = "duckduckgo",
    };

    /// <summary>One line to one step. Null for prose, unknown verbs, bad numbers, and for a line that holds several steps (see <see cref="ParseLine"/>).</summary>
    public static Step? Parse(string line)
    {
        var text = Bare(line);
        return text.Length == 0 || text.Contains('\n') || Several(text) is not null ? null : One(text);
    }

    /// <summary>Every step on the line: usually one, more when they are joined with " | ". Empty when any part is not a step.</summary>
    public static IReadOnlyList<Step> ParseLine(string line)
    {
        var text = Bare(line);
        if (text.Length == 0 || text.Contains('\n')) return [];
        if (Several(text) is { } many) return many;
        return One(text) is { } step ? [step] : [];
    }

    /// <summary>Without the list marks and code marks a model puts around a step now and then.</summary>
    private static string Bare(string line)
    {
        var s = Marker().Replace(line.Trim(), "");
        if (s.Length > 2 && s[0] == '`' && s[^1] == '`') s = s.Trim('`').Trim();
        return s;
    }

    private static List<Step>? Several(string text)
    {
        if (!text.Contains('|')) return null;
        var pieces = new List<string>();
        var open = '\0'; // the quote this piece is in: a curly one inside straight ones is just text
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (Quoted.IsDouble(text[i]) && (i == 0 || text[i - 1] != '\\'))
            {
                if (open == '\0') open = text[i];
                else if ((open == '"') == (text[i] == '"')) open = '\0';
            }
            else if (text[i] == '|' && open == '\0' && i > 0 && text[i - 1] == ' ' && (i + 1 == text.Length || text[i + 1] == ' '))
            {
                pieces.Add(text[start..i]);
                start = i + 1;
            }
        }
        pieces.Add(text[start..]);
        if (pieces.Count < 2) return null;
        var steps = new List<Step>();
        foreach (var piece in pieces.Select(p => p.Trim()).Where(p => p.Length > 0))
        {
            if (One(piece) is not { } step) return null;
            steps.Add(step);
        }
        return steps.Count == 0 ? null : steps;
    }

    private static Step? One(string text)
    {
        var cut = text.IndexOfAny([' ', '\t']);
        // say"Hello" without the space
        var quote = text.AsSpan().IndexOfAny("\"“");
        if (quote > 0 && (cut < 0 || quote < cut)) cut = quote;
        var word = cut < 0 ? text : text[..cut];
        var rest = cut < 0 ? "" : text[cut..].Trim();
        var bare = rest.Length == 0;
        var verb = word.ToLowerInvariant().TrimEnd(':');
        if (bare) verb = verb.TrimEnd('.', '!', ';', ',');
        if (VerbAliases.TryGetValue(verb, out var alias)) verb = alias;
        // The quick model leaves out "system" now and then. As the whole line these words mean nothing else.
        if (bare && verb is "darkmode" or "lightmode" or "emptybin" or "showdesktop" or "screenshot") return new Step.System(verb);
        if (!Verbs.Contains(verb)) return null;
        // "Open the file and click Save." is a sentence about steps, not a step.
        if (char.IsUpper(word[0]) && !char.IsUpper(word[^1]) && !bare && verb is not ("say" or "ask") && Sentence().IsMatch(rest)) return null;

        switch (verb)
        {
            case "click": return Click(rest, ClickKind.Single);
            case "ctrl+click" or "shift+click": return Click($"{rest} {verb[..verb.IndexOf('+')]}", ClickKind.Single) is Step.Click { Held: not HeldKey.None } several ? several : null;
            case "double": return Click(rest, ClickKind.Double);
            case "right": return Click(rest, ClickKind.Right);
            case "point": return WithKey().IsMatch(rest) ? Click(rest, ClickKind.Single) as Step.Point : Point(rest);
            case "hover": return Click(rest, ClickKind.Single) is Step.Click { Held: HeldKey.None } over ? new Step.Hover(over.N, over.Label) : null;
            case "show": return Show(rest);
            case "type": return Type(rest);
            case "pick": return Pick(rest);
            case "check": return Check(rest, true);
            case "uncheck": return Check(rest, false);
            case "key":
            {
                var combo = rest.Trim('"', '“', '”');
                if (combo.Length > 1 && combo[^1] == '.' && combo[^2] is not ('+' or ' ')) combo = combo[..^1];
                return KeyNames.Parse(combo) is { } keys ? new Step.Key(keys) : null;
            }
            case "scroll": return Scroll(rest);
            case "drag": return DragArgs().Match(rest) is { Success: true } d && Int(d.Groups[1].Value) is { } a && Int(d.Groups[2].Value) is { } b && a != b ? new Step.Drag(a, b) : null;

            case "look" when bare || Filler(rest): return new Step.Look();
            case "read" when bare || Filler(rest): return new Step.Read();
            case "see" when bare || Word(rest) is "window": return new Step.See();
            case "see" when Word(rest) is "screen" or "whole" or "whole screen" or "full screen": return new Step.See(true);
            case "wait": return bare ? new Step.Wait(2) : Seconds().Match(rest) is { Success: true } s && Int(s.Groups[1].Value) is { } n ? new Step.Wait(Math.Min(15, n)) : null;

            case "open": return Open(rest);
            case "focus": return Window(rest) is { } f ? new Step.Focus(f) : null;
            case "close": return Window(rest) is { } c ? new Step.Close(c) : null;
            case "maximize": return Window(rest) is { } m ? new Step.Snap(m, Slot.Full) : null;
            case "minimize": return Word(rest) is "all" ? new Step.Minimize(null) : Window(rest) is { } w ? new Step.Minimize(w) : null;
            case "snap": return Snap(rest);
            case "web": return Web(rest);
            case "go": return Quoted.Last(rest, QuoteMode.Path)?.Trim().TrimEnd('.') is { } url && Address().IsMatch(url) ? new Step.Go(url) : null;

            case "volume": return Volume(Word(rest));
            case "media": return Media(Word(rest)) is { } key ? new Step.Media(key) : null;
            case "brightness": return Brightness(Word(rest));
            case "system": return System(Word(rest)) is { } what ? new Step.System(what) : Pc.SystemWord.Parse(rest) is { } more ? new Step.System(more.ToString()) : OwnVerb().IsMatch(rest) ? One(rest) : null; // system volume up
            case "find": return Words(rest) is { } query ? new Step.Find(query) : null;
            case "search": return Search(rest);
            case "calc": return Quoted.Last(rest)?.Trim() is { Length: > 0 } sum ? new Step.Calc(sum) : null;
            case "run": return Quoted.Last(rest, QuoteMode.Command)?.Trim() is { Length: > 0 } command ? new Step.Run(command) : null;
            case "timer": return Timer(rest);
            case "remind": return Remind(rest);
            case "cancel": return new Step.Cancel(Cancelled(rest) ?? "");
            case "copy": return Quoted.Last(rest) is { Length: > 0 } copy ? new Step.Copy(copy) : null;
            case "clipboard" when bare || Word(rest) is "read": return new Step.Clipboard();
            case "weather": return new Step.Weather(bare ? "" : Place(rest));

            case "scene": return Scene(rest);
            case "stage": return Words(rest) is { } stage ? new Step.Stage(stage) : null;
            // place 3 left: a window that is open.
            case "put": return rest.Length > 0 && char.IsAsciiDigit(rest[0]) ? Snap(rest) : Put(rest);
            case "curtain": return new Step.Curtain(Quoted.Last(rest)?.Trim() ?? "");

            case "say": return Said(rest) is { } say ? new Step.Say(say) : null;
            // Blocks belong to StepReader; a short one on a single line is fine too.
            case "card": return Quoted.Last(rest, QuoteMode.Text, out var q1) is { Length: > 0 } card && q1 ? new Step.Card(card) : null;
            case "write": return Quoted.Last(rest, QuoteMode.Text, out var q2) is { Length: > 0 } write && q2 ? new Step.Write(write) : null;
            case "ask": return Said(rest) is { } ask ? new Step.Ask(ask) : null;
            case "note": return Said(rest) is { } note ? new Step.Note(note) : null;
            case "remember": return Said(rest) is { } fact ? new Step.Remember(fact) : null;
            case "forget": return Said(rest) is { } about ? new Step.Forget(about) : null;
            case "hard" when bare || Remark(rest): return new Step.Hard();
            case "done" when bare || Remark(rest): return new Step.Done();
            default: return null;
        }
    }

    /// <summary>click 9 "Last row" shift. A double or a right click with a key held is nothing that Claude was taught, so it is no step.</summary>
    private static Step? Click(string rest, ClickKind kind)
    {
        if (WithKey().Match(rest) is not { Success: true } k) return Plain(rest, kind);
        var held = k.Groups[2].Value.StartsWith("s", StringComparison.OrdinalIgnoreCase) ? HeldKey.Shift : HeldKey.Ctrl;
        return Plain(k.Groups[1].Value, kind) switch
        {
            Step.Click { Kind: ClickKind.Single } c => c with { Held = held },
            Step.Point { Kind: ClickKind.Single } p => p with { Held = held },
            _ => null,
        };
    }

    private static Step? Plain(string rest, ClickKind kind)
    {
        if (Numbered().Match(rest) is not { Success: true } m || Int(m.Groups[1].Value) is not { } n) return null;
        var tail = m.Groups[2].Value.Trim();
        // click 640 210 "play" is a place in the picture
        if (Numbered().Match(tail) is { Success: true } second && second.Groups[2].Value.Length > 0) return Point($"{n} {tail}", kind);
        if (tail.Length == 0) return new Step.Click(n, null, kind);
        if (Quoted.Last(tail) is not { } label || Int(label) is not null && !Quoted.IsDouble(tail[0])) return null;
        label = label.Trim();
        return new Step.Click(n, label.Length == 0 ? null : label, kind);
    }

    private static Step? Point(string rest, ClickKind kind = ClickKind.Single)
    {
        if (PointArgs().Match(rest) is not { Success: true } m) return null;
        if (!int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var x) || !int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var y)) return null;
        var how = m.Groups[1].Value.ToLowerInvariant();
        var tail = m.Groups[4].Value;
        if (how.Length == 0 && PointKind().Match(tail) is { Success: true } k) { how = k.Groups[2].Value.ToLowerInvariant(); tail = k.Groups[1].Value; }
        kind = how switch { "double" => ClickKind.Double, "right" => ClickKind.Right, _ => kind };
        return Quoted.Last(tail)?.Trim() is { Length: > 0 } name ? new Step.Point(x, y, name, kind) : null;
    }

    /// <summary>show 12 "Click Layer" | show 640 210 "Click here". Without words nobody knows what to do there.</summary>
    private static Step? Show(string rest)
    {
        if (Numbered().Match(rest) is not { Success: true } m || Int(m.Groups[1].Value) is not { } n) return null;
        var tail = m.Groups[2].Value.Trim();
        if (tail.Length > 0 && !Quoted.IsDouble(tail[0])) return Point(rest) is Step.Point { Kind: ClickKind.Single } p ? new Step.Show(null, OneLine(p.Name), p.X, p.Y) : null;
        return Quoted.Last(tail) is { } words && OneLine(words) is { Length: > 0 } caption ? new Step.Show(n, caption) : null;
    }

    private static Step? Type(string rest)
    {
        if (rest.Length == 0) return null;
        if (!Quoted.IsDouble(rest[0]) && Numbered().Match(rest) is { Success: true } m && Int(m.Groups[1].Value) is { } n)
            return Quoted.Last(m.Groups[2].Value, QuoteMode.Text, out var quoted) is { } into && (into.Length > 0 || quoted) ? new Step.Type(n, into) : null; // type 4 "" empties the field
        return Quoted.Last(rest) is { Length: > 0 } text ? new Step.Type(null, text) : null;
    }

    /// <summary>
    /// pick 7 "Canada", or with the control's name: pick 7 "Country" "Canada", pick 7 "Canada" in "Country". The name stands in quotes:
    /// "pick 2 or 3 songs you like" is a sentence, and a field would get its words.
    /// </summary>
    private static Step? Pick(string rest)
    {
        if (Numbered().Match(rest) is not { Success: true } m || Int(m.Groups[1].Value) is not { } n) return null;
        var tail = m.Groups[2].Value.Trim();
        string? label = null;
        if (tail.Length > 0 && Quoted.IsDouble(tail[0]) && Quoted.First(tail, QuoteMode.Text, out var more) is { } first && more.Length > 0)
        {
            if (Quoted.IsDouble(more[0])) (label, tail) = (first, more);
            else if (InList().Match(more) is { Success: true } at) return Of(first, at.Groups[1].Value);
            // Two pairs of quotes and words between them: which part is the name is a guess. An odd one is an inch mark: "15" wide".
            else if (tail.Count(Quoted.IsDouble) % 2 == 0 && !Quoted.Ends(tail)) return null;
        }
        return Quoted.Last(tail, QuoteMode.Text, out var quoted) is { } option && quoted ? Of(option, label) : null;

        Step? Of(string option, string? of) => OneLine(option) is { Length: > 0 } name ? new Step.Pick(n, name, OneLine(of ?? "") is { Length: > 0 } control ? control : null) : null;
    }

    /// <summary>check 9 | check 9 "Events" | check 9 "Events" off. Without a number it is a sentence: "check the page".</summary>
    private static Step? Check(string rest, bool on)
    {
        if (Numbered().Match(rest) is not { Success: true } m || Int(m.Groups[1].Value) is not { } n) return null;
        var tail = m.Groups[2].Value.Trim();
        if (OnOff().Match(tail) is { Success: true } state)
        {
            var to = state.Groups[2].Value.Equals("on", StringComparison.OrdinalIgnoreCase);
            if (to && !on) return null; // uncheck 9 on: who knows
            (tail, on) = (state.Groups[1].Value.Trim(), to);
        }
        if (tail.Length == 0) return new Step.Check(n, null, on);
        if (Quoted.Last(tail, QuoteMode.Text, out var quoted) is not { } label || !quoted) return null;
        return new Step.Check(n, OneLine(label) is { Length: > 0 } name ? name : null, on);
    }

    private static string OneLine(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static Step? Scroll(string rest)
    {
        var words = Word(rest).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("to" or "the" or "of")).ToArray();
        // "scroll down page", also "scroll down one page" and "scroll page down". Several at once would pass over what is on them.
        if (words.Any(w => w is "page" or "pages") && words.Except(["page", "pages", "a", "one", "next", "previous"]).Where(w => Int(w) is null).ToArray() is [("down" or "up") and var to]) return new Step.Scroll(to == "down" ? 1 : -1, Page: true);
        words = [.. words.Where(w => w != "page")];
        switch (words)
        {
            case ["top"] or ["up", "top" or "end"]: return new Step.Scroll(-1, true);
            case ["bottom"] or ["end"] or ["down", "bottom" or "end"]: return new Step.Scroll(1, true);
            case ["down"]: return new Step.Scroll(9);
            case ["up"]: return new Step.Scroll(-9);
            case ["down" or "up", var count] when Int(count) is { } n: return new Step.Scroll(Math.Min(100, n) * (words[0] == "down" ? 1 : -1));
            default: return null;
        }
    }

    private static Step? Open(string rest)
    {
        var what = Quoted.Last(rest, QuoteMode.Path, out var quoted)?.Trim();
        if (what is null) return null;
        if (!quoted && SceneFirst().Match(what) is { Success: true } scene) return new Step.Scene(SceneAct.Open, Quoted.Last(scene.Groups[1].Value)?.Trim() ?? "");
        if (!quoted) what = what.TrimEnd('.').TrimEnd();
        if (what.Length == 0) return null;
        // Taught as "system cuesettings", and written as something to open now and then. No app has that name.
        if (Pc.Words.Squash(what) is "cuesettings" or "cuessettings" or "settingscuesettings") return new Step.System("cuesettings");
        return WebLink().IsMatch(what) ? new Step.Go(what) : new Step.Open(what);
    }

    private static Step? Snap(string rest)
    {
        if (Numbered().Match(rest) is not { Success: true } m || Int(m.Groups[1].Value) is not { } n) return null;
        var place = LabelFirst().Replace(m.Groups[2].Value, "").Trim();
        if (place.StartsWith("to ", StringComparison.OrdinalIgnoreCase)) place = place[3..];
        return SlotOf(place) is { } slot ? new Step.Snap(n, slot) : null;
    }

    internal static Slot? SlotOf(string name) => SlotMarks().Replace(name.ToLowerInvariant(), "") switch
    {
        "full" or "fullscreen" or "max" or "maximize" or "maximized" or "whole" => Slot.Full,
        "left" or "lefthalf" => Slot.Left,
        "right" or "righthalf" => Slot.Right,
        "topleft" or "lefttop" or "upperleft" => Slot.TopLeft,
        "topright" or "righttop" or "upperright" => Slot.TopRight,
        "bottomleft" or "leftbottom" or "lowerleft" => Slot.BottomLeft,
        "bottomright" or "rightbottom" or "lowerright" => Slot.BottomRight,
        "leftthird" or "firstthird" => Slot.LeftThird,
        "middlethird" or "centerthird" or "centrethird" => Slot.MiddleThird,
        "rightthird" or "lastthird" => Slot.RightThird,
        "leftwide" or "wideleft" or "lefttwothirds" => Slot.LeftWide,
        "rightwide" or "wideright" or "righttwothirds" => Slot.RightWide,
        "top" or "tophalf" => Slot.Top,
        "bottom" or "bottomhalf" => Slot.Bottom,
        "center" or "centre" or "middle" => Slot.Center,
        _ => null,
    };

    private static Step? Web(string rest)
    {
        if (rest.Length == 0) return null;
        if (Quoted.IsDouble(rest[0]))
        {
            var words = Quoted.First(rest, QuoteMode.Text, out var more)?.Trim() ?? "";
            // web "google flights" "boston to lisbon": a site whose name is more than one word
            if (more.Length > 0) return SiteName().IsMatch(words) && Quoted.IsDouble(more[0]) && Quoted.Last(more)?.Trim() is { } then ? new Step.Web(Site(words) ?? words.ToLowerInvariant(), then) : null;
            words = Quoted.Last(rest)?.Trim() ?? "";
            return words.Length == 0 ? null : WebLink().IsMatch(words) ? new Step.Go(words) : new Step.Web("google", words);
        }
        var cut = rest.IndexOf(' ');
        var site = cut < 0 ? rest : rest[..cut];
        var query = cut < 0 ? "" : rest[(cut + 1)..].Trim();
        if (WebLink().IsMatch(rest)) return new Step.Go(rest);
        if (query.Length == 0) return Site(site) is { } home ? new Step.Web(home, "") : null;
        var name = Site(site);
        // web google flights "boston to lisbon"
        if (Quoted.IsDouble(rest[^1]) && rest.AsSpan().IndexOfAny("\"“") is var open and > 0 && rest[..open].Trim() is var said && said.Contains(' ') && SiteName().IsMatch(said) && Quoted.Last(rest[open..])?.Trim() is { } asked)
            return new Step.Web(said.ToLowerInvariant(), asked);
        // A quoted query marks the word before it as the site, even one this list does not know.
        if (name is null && Quoted.IsDouble(query[0]) && SiteWord().IsMatch(site)) name = site.ToLowerInvariant();
        if (name is null) return new Step.Web("google", rest.TrimEnd('.'));
        return Quoted.Last(query)?.Trim() is { } text ? new Step.Web(name, text) : null;
    }

    /// <summary>search "words", and search google "words" for the same. Another site's name means that site: search youtube "jazz".</summary>
    private static Step? Search(string rest)
    {
        if (rest.Length > 0 && !Quoted.IsDouble(rest[0]) && Quoted.IsDouble(rest[^1]))
            return Web(rest) switch { Step.Web { Site: "google" } w => new Step.Search(w.Query), var other => other };
        return Words(rest) is { } words ? new Step.Search(words) : null;
    }

    private static string? Site(string raw)
    {
        var s = raw.Trim().ToLowerInvariant().TrimEnd(':', '.');
        if (s.StartsWith("www.", StringComparison.Ordinal)) s = s[4..];
        if (s.EndsWith(".com", StringComparison.Ordinal) && Sites.Contains(s[..^4])) s = s[..^4];
        if (SiteAliases.TryGetValue(s, out var alias)) s = alias;
        return Sites.Contains(s) ? s : null;
    }

    private static Step? Volume(string rest)
    {
        if (Percent(rest) is { } level) return new Step.Volume(level);
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;
        var move = words[0] switch { "up" => VolumeMove.Up, "down" => VolumeMove.Down, "mute" or "off" => VolumeMove.Mute, "unmute" or "on" => VolumeMove.Unmute, _ => VolumeMove.Set };
        if (words.Length == 1) return move == VolumeMove.Set ? rest == "max" ? new Step.Volume(100) : null : new Step.Volume(null, move);
        var by = Percent(words[^1]);
        if (words.Length > 3 || words.Length == 3 && words[1] != "by" || by is null) return null;
        return move is VolumeMove.Up or VolumeMove.Down ? new Step.Volume(by, move) : words is ["set" or "to", _] ? new Step.Volume(by) : null;
    }

    private static Step? Brightness(string rest)
    {
        if (Percent(rest) is { } level) return new Step.Brightness(level);
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words is not [("up" or "down") and var way, ..] || words.Length > 2) return null;
        var by = words.Length == 2 ? Percent(words[1]) : Step.Brightness.Some;
        return by is > 0 ? new Step.Brightness(0, way == "up" ? by.Value : -by.Value) : null;
    }

    private static MediaKey? Media(string rest) => rest switch
    {
        "playpause" or "play/pause" or "play pause" or "toggle" => MediaKey.PlayPause,
        "play" or "resume" => MediaKey.Play,
        "pause" or "stop" => MediaKey.Pause,
        "next" or "skip" or "next track" or "forward" => MediaKey.Next,
        "previous" or "prev" or "previous track" or "back" => MediaKey.Previous,
        _ => null,
    };

    /// <summary>The quick model now and then writes the kind of the argument too: "system kind: darkmode".</summary>
    private static string? System(string rest) => SlotMarks().Replace(rest[(rest.LastIndexOf(':') + 1)..], "") switch
    {
        "lock" => "lock",
        "sleep" => "sleep",
        "screenshot" => "screenshot",
        "darkmode" or "dark" => "darkmode",
        "lightmode" or "light" => "lightmode",
        "emptybin" or "emptyrecyclebin" or "emptytrash" => "emptybin",
        "showdesktop" or "desktop" => "showdesktop",
        _ => null,
    };

    private static Step? Timer(string rest)
    {
        if (TimerArgs().Match(rest) is not { Success: true } m) return null;
        var total = TimeSpan.Zero;
        foreach (Match part in TimePart().Matches(m.Groups[1].Value))
        {
            if (!double.TryParse(part.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) || n > 100_000) return null;
            total += part.Groups[2].Value.ToLowerInvariant()[0] switch { 'h' => TimeSpan.FromHours(n), 'm' => TimeSpan.FromMinutes(n), _ => TimeSpan.FromSeconds(n) };
        }
        if (total < TimeSpan.FromSeconds(1) || total > TimeSpan.FromDays(7)) return null;
        var label = m.Groups[2].Value.Trim();
        return new Step.Timer(total, label.Length == 0 ? "" : Quoted.Last(label)?.Trim() ?? "");
    }

    private static Step? Remind(string rest)
    {
        if (RemindArgs().Match(rest) is not { Success: true } m) return null;
        var tail = m.Groups[3].Value;
        var every = Repeat.Once;
        if (Every().Match(tail) is { Success: true } e)
        {
            tail = e.Groups[1].Value;
            every = e.Groups[2].Value.ToLowerInvariant() switch { "weekday" or "weekdays" => Repeat.Weekdays, "week" or "weekly" => Repeat.Weekly, "month" or "monthly" => Repeat.Monthly, _ => Repeat.Daily };
        }
        var label = Quoted.Last(tail)?.Trim();
        if (string.IsNullOrEmpty(label)) return null;
        return DateTime.TryParseExact($"{m.Groups[1].Value} {m.Groups[2].Value}", ["yyyy-MM-dd H:mm", "yyyy-MM-dd H:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? new Step.Remind(at, label, every) : null;
    }

    /// <summary>cancel "pasta" | cancel timer "pasta" | cancel all timers</summary>
    private static string? Cancelled(string rest)
    {
        if (rest.Length > 0 && Quoted.IsDouble(rest[^1]) && rest.AsSpan().IndexOfAny("\"“") is > 0 and var open) rest = rest[open..];
        var which = Quoted.Last(rest)?.Trim().TrimEnd('.');
        return which is not null && AllTimers().IsMatch(which) ? "all" : which;
    }

    private static Step? Scene(string rest)
    {
        var act = Quoted.First(rest, QuoteMode.Text, out var more)?.ToLowerInvariant().TrimEnd('.');
        var name = Quoted.Last(more)?.Trim() ?? "";
        return act switch
        {
            "list" => new Step.Scene(SceneAct.List),
            "open" or "start" when name.Length > 0 => new Step.Scene(SceneAct.Open, name),
            "delete" or "remove" when name.Length > 0 => new Step.Scene(SceneAct.Delete, name),
            // Without a name these two mean the scene that is open now.
            "save" => new Step.Scene(SceneAct.Save, name),
            "wrap" => new Step.Scene(SceneAct.Wrap, name),
            _ => null,
        };
    }

    private static Step? Put(string rest)
    {
        if (PutArgs().Match(rest) is not { Success: true } m || SlotOf(m.Groups[1].Value) is not { } slot) return null;
        var kind = m.Groups[2].Value.ToLowerInvariant();
        var tail = m.Groups[3].Value;
        if (kind == "web") return Web(tail) switch
        {
            Step.Web w => new Step.Put(slot, PutKind.Web, w.Site, w.Query),
            Step.Go g => new Step.Put(slot, PutKind.Url, g.Url),
            _ => null,
        };
        if (Quoted.Last(tail, QuoteMode.Path)?.Trim() is not { Length: > 0 } what) return null;
        return kind switch
        {
            "url" or "site" or "page" => Address().IsMatch(what) ? new Step.Put(slot, PutKind.Url, what) : null,
            "file" or "folder" => new Step.Put(slot, PutKind.File, what),
            "app" => new Step.Put(slot, PutKind.App, what),
            _ => new Step.Put(slot, WebLink().IsMatch(what) ? PutKind.Url : PathLike().IsMatch(what) ? PutKind.File : PutKind.App, what),
        };
    }

    /// <summary>The place only. A day may be named too, but the forecast that comes back holds the next days anyway.</summary>
    private static string Place(string rest)
    {
        var place = Quoted.IsDouble(rest[0]) ? Quoted.First(rest, QuoteMode.Text, out _) ?? "" : rest.TrimEnd('.');
        return DayWord().Replace(place.Trim(), "").Trim(' ', ',');
    }

    /// <summary>ASCII digits only, 1 to 99999.</summary>
    private static int? Int(string s)
    {
        s = s.Trim();
        return s.Length is > 0 and < 6 && s.All(char.IsAsciiDigit) && int.Parse(s, CultureInfo.InvariantCulture) is > 0 and var n ? n : null;
    }

    private static int? Percent(string s)
    {
        s = s.Replace("percent", "", StringComparison.Ordinal).TrimEnd('%', ' ');
        if (s.StartsWith("to ", StringComparison.Ordinal)) s = s[3..];
        return s.Length is > 0 and < 4 && s.All(char.IsAsciiDigit) ? Math.Min(100, int.Parse(s, CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>A window number; a copied title after it is fine.</summary>
    private static int? Window(string rest) =>
        Numbered().Match(rest) is { Success: true } m && (m.Groups[2].Value.Length == 0 || Quoted.IsDouble(m.Groups[2].Value[0])) ? Int(m.Groups[1].Value) : null;

    private static string Word(string rest) => rest.Trim().Trim('"', '“', '”').TrimEnd('.', '!').ToLowerInvariant().Trim();
    private static string? Words(string rest) => Quoted.Last(rest, QuoteMode.Path)?.Trim().TrimEnd('.') is { Length: > 0 } s ? s : null;
    private static string? Said(string rest) => Quoted.Last(rest)?.Trim() is { Length: > 0 } s ? s : null;
    private static bool Filler(string rest) => Word(rest) is "again" or "window" or "screen" or "page" or "the screen" or "the page";
    private static bool Remark(string rest) => rest[0] is '(' or '#' || Quoted.IsDouble(rest[0]);

    [GeneratedRegex(@"^(?:[-*•>:]\s+|\d{1,2}[.)]\s+)")] private static partial Regex Marker();
    [GeneratedRegex(@"^(volume|media|brightness)\s", RegexOptions.IgnoreCase)] private static partial Regex OwnVerb();
    [GeneratedRegex(@"^#?(\d+)(?![\d.]*\.\d)[,:.]?(?:\s+|(?=[""“])|$)(.*)$")] private static partial Regex Numbered();
    /// <summary>Only behind the closing quote, or behind the number alone: a name may end that way.</summary>
    [GeneratedRegex(@"^(.*[""”]|#?\d+),?\s+(?:\+ ?|with )?(ctrl|control|shift)\.?$", RegexOptions.IgnoreCase)] private static partial Regex WithKey();
    [GeneratedRegex(@"^(?:in|from|for|on|under)\s+[""“]([^""“”]+)[""”]\.?$", RegexOptions.IgnoreCase)] private static partial Regex InList();
    [GeneratedRegex(@"^((?:[""“'].*[""”'])?)\s*\b(on|off)\.?$", RegexOptions.IgnoreCase)] private static partial Regex OnOff();
    [GeneratedRegex(@"^(?:(single|double|right)\s+)?(\d{1,5})\s*[,x ]\s*(\d{1,5})(?:\s+|(?=[""“]))(.+)$", RegexOptions.IgnoreCase)] private static partial Regex PointArgs();
    [GeneratedRegex(@"^([""“].*[""”])\s+(double|right)$", RegexOptions.IgnoreCase)] private static partial Regex PointKind();
    [GeneratedRegex(@"^#?(\d+)(?:\s+[""“][^""”]*[""”])?\s+(?:(?:to|onto|->)\s+)?#?(\d+)(?:\s+[""“][^""”]*[""”])?\.?$", RegexOptions.IgnoreCase)] private static partial Regex DragArgs();
    [GeneratedRegex(@"^(\d+)\s*(?:s|sec|secs|seconds?)?\.?$", RegexOptions.IgnoreCase)] private static partial Regex Seconds();
    [GeneratedRegex(@"^[""“][^""”]*[""”]\s*")] private static partial Regex LabelFirst();
    [GeneratedRegex(@"[\s_-]")] private static partial Regex SlotMarks();
    [GeneratedRegex(@"^scene\s+([""“].+)$", RegexOptions.IgnoreCase)] private static partial Regex SceneFirst();
    [GeneratedRegex(@"^[""“]?((?:\d+(?:\.\d+)?\s*(?:hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)(?![a-z])\s*(?:and\s+)?)+)[""”]?\s*(.*)$", RegexOptions.IgnoreCase)] private static partial Regex TimerArgs();
    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*([hms])", RegexOptions.IgnoreCase)] private static partial Regex TimePart();
    [GeneratedRegex(@"^[""“]?(\d{4}-\d{2}-\d{2})(?:\s+|T)(\d{1,2}:\d{2}(?::\d{2})?)[""”]?\s+(.+)$")] private static partial Regex RemindArgs();
    /// <summary>"stretch" every weekday: only after the closing quote, so that a name may end that way.</summary>
    [GeneratedRegex(@"^([""“].*[""”])\s*,?\s*(?:every\s+)?(day|daily|weekdays?|week|weekly|month|monthly)\.?$", RegexOptions.IgnoreCase)] private static partial Regex Every();
    [GeneratedRegex(@"^all(?: (?:the |my )?(?:timers|reminders|alarms|timers and reminders))?$", RegexOptions.IgnoreCase)] private static partial Regex AllTimers();
    [GeneratedRegex(@"^((?:top|bottom|upper|lower|left|right|middle|center|centre|full|wide|max)(?:[\s_-]?(?:left|right|top|bottom|half|third|wide|screen|two[\s_-]?thirds))?)\s+(?:(url|app|file|folder|web|site|page)\s+)?(.+)$", RegexOptions.IgnoreCase)] private static partial Regex PutArgs();
    [GeneratedRegex(@"^https?://\S+$", RegexOptions.IgnoreCase)] internal static partial Regex WebLink();
    /// <summary>Something with a scheme, or a host with a dot in it. No spaces. Safety decides which schemes are allowed.</summary>
    [GeneratedRegex(@"^(?:[a-z][a-z0-9+.-]*:\S+|(?:[^\s/?#""]+@)?[\p{L}\p{N}-]+(?:\.[\p{L}\p{N}-]+)+(?::\d+)?(?:[/?#]\S*)?|localhost(?::\d+)?(?:/\S*)?|\[[0-9a-f:]+\]\S*)$", RegexOptions.IgnoreCase)] private static partial Regex Address();
    [GeneratedRegex(@"^(?:[a-z]:[\\/]|\\\\|~[\\/]|%\w+%)", RegexOptions.IgnoreCase)] private static partial Regex PathLike();
    [GeneratedRegex(@"^[a-z0-9][a-z0-9.-]*$", RegexOptions.IgnoreCase)] private static partial Regex SiteWord();
    [GeneratedRegex(@"^[a-z0-9][a-z0-9.+-]*(?: [a-z0-9.+-]+){0,2}$", RegexOptions.IgnoreCase)] private static partial Regex SiteName();
    [GeneratedRegex(@"(?:^|[\s,]+)(?:right now|now|today|tonight|tomorrow|this week|next week|(?:this )?weekend|(?:on )?(?:mon|tues|wednes|thurs|fri|satur|sun)day)$", RegexOptions.IgnoreCase)] private static partial Regex DayWord();
    [GeneratedRegex(@"^[^""“]*\s\S+\s[^""“]*[.!?:]$")] private static partial Regex Sentence();
}
