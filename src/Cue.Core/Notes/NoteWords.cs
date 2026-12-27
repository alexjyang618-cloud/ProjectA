using System.Text.RegularExpressions;
using Cue.Core.Session;

namespace Cue.Core.Notes;

/// <summary>
/// Which sentences are a note for the owner's own notes, and what the note says: "note: call the bank", "take a note that ...",
/// "jot down ...", "add milk to my notes". "Remember that my sister is Anna" is none: that is a fact for Cue (FactBook). What points
/// at the screen ("jot down this number"), names an app, or has a reminder in it is left to Claude.
/// </summary>
public static partial class NoteWords
{
    /// <summary>What to write down, or empty when the owner only said "take a note". Null: this is no note.</summary>
    public static string? Of(string words)
    {
        var s = Spoken.Clean(Before().Replace(Spoken.Clean(words), ""));
        s = Wish().Replace(s, "");
        if (Bare().IsMatch(s)) return "";
        if (Body(s) is not { } said || Alone().IsMatch(said) || Reminder().IsMatch(said) || !said.Any(char.IsLetterOrDigit) || Router.IsStop(said)) return null;
        return Tidy(said, End(words));
    }

    /// <summary>What was said when Cue asked for the words of the note.</summary>
    public static string Answer(string words) => Of(words) is { Length: > 0 } note ? note : Tidy(Spoken.Clean(words), End(words));

    public static bool AsksBack(string words) => ReadBack().IsMatch(Spoken.Phrase(Spoken.Clean(words)));

    /// <summary>"Undo that note", "delete the last note".</summary>
    public static bool TakesBack(string words) => Undo().IsMatch(Spoken.Phrase(Spoken.Clean(words)));

    /// <summary>"Undo that": means the note only right after it.</summary>
    public static bool TakesBackAnything(string words) => UndoThat().IsMatch(Spoken.Phrase(Spoken.Clean(words)));

    private static string? Body(string s)
    {
        // With a pause or a colon after "note", all that follows is the note, whatever it says.
        if (Plainly().Match(s) is { Success: true } plain) return plain.Groups["b"].Value;
        if (That().Match(s) is { Success: true } that)
            return Says().Replace(that.Groups["b"].Value, "") is var b && !Thing().IsMatch(b) ? b : null;
        if (To().Match(s) is { Success: true } to)
            // "Add a note to Mia's contact", "to the invoice", "to slide three": that is where it goes, and not what it says.
            return to.Groups["b"].Value is var todo && char.IsLower(todo[0]) && !Goal().IsMatch(todo) && todo.Contains(' ') && !Seen(todo) ? todo : null;
        if (About().Match(s) is { Success: true } about && Words(about) is { } topic) return topic;
        if (Down().Match(s) is { Success: true } down) return Seen(down.Groups["b"].Value) || Written().IsMatch(down.Groups["b"].Value) ? null : down.Groups["b"].Value;
        if (Loose().Match(s) is { Success: true } loose && !NoNote().IsMatch(loose.Groups["b"].Value)) return Words(loose);
        return null;

        static string? Words(Match m) => m.Groups["b"].Value is var b && b.Contains(' ') && !Seen(b) ? b : null;
    }

    /// <summary>Only Claude can see what is meant, or put it into that app.</summary>
    private static bool Seen(string b) => Pointing().IsMatch(b) || Thing().IsMatch(b) || OnScreen().IsMatch(b) || Elsewhere().IsMatch(b);

    /// <summary>A question mark or the like is a part of the note, but not the one after "can you note that ...". A full stop only belongs to more than one sentence.</summary>
    private static string End(string words)
    {
        var s = Polite().Replace(words.Trim(), "");
        return s.EndsWith('?') && !Asks().IsMatch(s) ? "?" : s.EndsWith('!') ? "!" : s.EndsWith('.') ? "." : "";
    }

    private static string Tidy(string said, string end)
    {
        var s = new string([.. Filler().Replace(said, "").Where(c => !char.IsControl(c))]).Trim().TrimEnd(',', ';', ':', ' ');
        if (s.Length == 0) return "";
        if (end != "." || Sentences().IsMatch(s)) s += end;
        // "iPhone" keeps its small letter.
        return s.Split(' ')[0].Skip(1).Any(char.IsUpper) ? s : Spoken.Upper(s);
    }

    private const string Pause = @"(?:\s*[:;–—]\s*|\s*[.,]\s+|\s+-\s+)";
    private const string Mine = @"(?: (?:in|into|to) (?:my |the )?(?:obsidian(?: vault)?|vault|notes|daily notes?))?";
    private const string ANote = "(?:take|make|add) (?:a |another |one more |a new )?(?:quick |short )?note" + Mine + "(?: for me)?";
    private const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^(?:(?:oh|uh|no|wait|sorry|actually)\b[, ]+)+(?=\S)", Any)] private static partial Regex Before();
    [GeneratedRegex(@"^(?:i(?:'d like| want| need| would like) to|let me|can i|let's) (?=(?:take|make|add|jot|note)\b)", Any)] private static partial Regex Wish();
    [GeneratedRegex("^(?:" + ANote + "|jot something down)$", Any)] private static partial Regex Bare();
    [GeneratedRegex("^(?:note|notes? to self|" + ANote + "|(?:note|jot|jot down|note down)(?: (?:this|that|it|something|the following))?(?: down)?|add (?:this |that |the following )?to my (?:daily )?notes?)" + Pause + "(?<b>.+)$", Any)] private static partial Regex Plainly();
    [GeneratedRegex("^(?:note(?: down)?|jot down|notes? to self|" + ANote + "|add to my (?:daily )?notes?) (?:that|saying) (?<b>.+)$", Any)] private static partial Regex That();
    [GeneratedRegex("^(?:" + ANote + "|note to self) to (?<b>.+)$", Any)] private static partial Regex To();
    [GeneratedRegex("^take a (?:quick |short )?note" + Mine + " about (?<b>.+)$", Any)] private static partial Regex About();
    [GeneratedRegex(@"^(?:(?:jot|note) down (?<b>.+)|jot (?<b>.+) down|add (?<b>.+) to (?:my|today's|my daily|the daily) notes?(?: for today)?|add to my (?:daily )?notes? (?<b>.+))$", Any)] private static partial Regex Down();
    [GeneratedRegex("^(?:note to self|note|" + ANote + ") (?<b>.+)$", Any)] private static partial Regex Loose();

    /// <summary>What after a bare "note" is no note: "note taking app", "note 5", "a note for Mia", "a note of the address".</summary>
    [GeneratedRegex(@"^(?:pads?|books?|taking|takers?|apps?|shun|cards?|from|for|of|on|in|into|at|by|with|and|or|to|about|under|next|called|named|titled|number|here|there|down|when|if|every|that|\d+)\b", Any)] private static partial Regex NoNote();
    [GeneratedRegex(@"^(?:the|this|that|these|those|my|your|her|his|their|our|its|it|him|them|a|an|me|you|us|each|every|all|everyone|slides?|cells?|pages?|rows?|columns?|contacts?|events?|files?|documents?|emails?|sections?|chapters?|lines?|paragraphs?|meetings?|tasks?|step|photo|image|mom|dad|mum)\b", Any)] private static partial Regex Goal();
    [GeneratedRegex(@"^(?:this|that|it|these|those|them)(?: down| here| one)?$", Any)] private static partial Regex Alone();
    [GeneratedRegex(@"^(?:this|that|it|these|those|them|here|everything)\b", Any)] private static partial Regex Pointing();
    /// <summary>A thing with no word on what about it: "the phone number", "that address". It is on the screen, or nowhere.</summary>
    [GeneratedRegex(@"^down$|^(?:(?:the|her|his|their|its|this|that|what)\s+(?:\w+\s+){0,2}|(?:phone|email|mail|web|street|zip|page)\s+)?(?:numbers?|address(?:es)?|names?|links?|urls?|codes?|prices?|dates?|times?|titles?|quotes?|sentence|paragraph|page|details|points|highlights|summary)(?: down)?$", Any)] private static partial Regex Thing();
    [GeneratedRegex(@"\b(?:on|from|in|of) (?:the|this|my|that) (?:screen|page|web ?page|website|site|window|email|mail|message|document|picture|photo|slide|video|tab|article)\b", Any)] private static partial Regex OnScreen();
    [GeneratedRegex(@" (?:in|into|to|on) (?:my |the |a |this |that )?(?:notepad|one ?note|word|notion|evernote|google (?:docs?|keep)|keep|sticky notes?|excel|todoist|apple notes|document|doc|page|slide|file|email|sheet|spreadsheet|calendar)$", Any)] private static partial Regex Elsewhere();
    /// <summary>"Add a line about the garden to my note": that text has yet to be written, and "A line about the garden" is not it.</summary>
    [GeneratedRegex(@"^(?:an?|one|another|some|two|three) (?:\w+ ){0,2}(?:lines?|sentences?|paragraphs?|words?|bullets?|bullet points?|summary) (?:about|on|describing|explaining)\b", Any)] private static partial Regex Written();
    /// <summary>Written down, a reminder would never ring.</summary>
    [GeneratedRegex(@"(?:,|\band|\bthen|\balso) (?:then |also |please )*(?:remind me|set (?:a |an )?(?:\w+ )?(?:timer|alarm|reminder)|wake me)\b", Any)] private static partial Regex Reminder();
    [GeneratedRegex(@"^(?:says|reads) ", Any)] private static partial Regex Says();
    [GeneratedRegex(@"^(?:u+m+|u+h+|er+m*)\b[,.]?\s*", Any)] private static partial Regex Filler();
    [GeneratedRegex(@",?\s*(?:please|thanks|thank you)[.!?]*$", Any)] private static partial Regex Polite();
    [GeneratedRegex(@"^(?:\W*(?:please|hey|hi|okay|ok|cue)\W+)*(?:can|could|would|will) you\b", Any)] private static partial Regex Asks();
    [GeneratedRegex(@"[.!?] +\S")] private static partial Regex Sentences();

    [GeneratedRegex(@"^(?:what (?:did i|have i) (?:note|noted|jot|jotted)(?: down)?(?: so far)?(?: today)?|what notes (?:did i take|did i make|have i taken|have i made)(?: so far)? today|(?:read|show|tell)(?: me)?(?: back)? (?:what i (?:noted|jotted)(?: down)?(?: today)?|today's notes|my notes (?:from |for |of )?today)(?: back)?(?: to me)?)$", Any)] private static partial Regex ReadBack();
    [GeneratedRegex(@"^(?:undo (?:that|the|my|this)(?: last| latest)? note|(?:delete|remove|erase|scratch|take back|cancel) (?:that note|(?:the|my) (?:last|latest) note)(?: (?:that )?(?:i|you)(?: just)? (?:took|made|added|wrote))?)$", Any)] private static partial Regex Undo();
    [GeneratedRegex(@"^(?:undo|undo (?:that|it|this)|scratch that|take (?:that|it) back)$", Any)] private static partial Regex UndoThat();

}
