using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>
/// What of a screen is worth hearing: the selected text, or the text of the document or page in front without its menus, buttons and
/// advertisements. It uses what the eyes have read anyway. Where nobody can tell the text from the rest, too much is read rather than too little.
/// </summary>
/// <param name="Text">Paragraphs, each on a line of its own. Empty when there is nothing.</param>
/// <param name="Rest">What to say at the end when there was more. Or empty.</param>
public sealed partial record MainText(string Text, string Rest = "")
{
    internal const string GoesOn = "That is as far as I could see from here. To go on, scroll down and say “read this page”.";
    internal const string SelectionGoesOn = "The selection goes on, but that is as much as I read in one go.";
    internal const string OnlyShown = "That was only what shows on the screen. For all of it, click into the page, press Control and A, and say “read this”.";
    /// <summary>The eyes give 12,000 letters at most, so a text about that long was cut.</summary>
    internal const int Full = 11_500;
    /// <summary>Letters of whole sentences that make a page an article, and not a list or a chat.</summary>
    private const int Article = 200;

    public static MainText Nothing { get; } = new("");

    /// <summary>What the owner has selected, or nothing.</summary>
    public static MainText Selected(ScreenState screen)
    {
        if (screen.Selection is not { } s || !s.Any(char.IsLetterOrDigit)) return Nothing;
        var cut = SelectionMark().Replace(s, "");
        return new(Paragraphs(Lines(cut)), cut.Length < s.Length ? SelectionGoesOn : "");
    }

    /// <summary>The page or document in front, from where it is scrolled to.</summary>
    public static MainText Page(ScreenState screen)
    {
        var text = screen.Text ?? "";
        var document = screen.OwnText > 0 && screen.OwnText <= text.Length;
        var cut = (document ? screen.OwnText : text.Length) >= Full && !screen.TextWhole;
        if (document) text = text[..screen.OwnText];
        text = DrawnMark().Replace(text, "");
        // What lies above was not asked for: the owner reads on from here.
        if (UpMark().Match(text) is { Success: true } up) text = text[..up.Index];
        var below = DownMark().Match(text);
        List<string> lines = below.Success ? [.. Lines(text[..below.Index]), "", .. Lines(text[(below.Index + below.Length)..])] : [.. Lines(text)];
        // A document holds only its own words. A window or a web page also names what stands around them.
        var kept = Paragraphs(document ? lines : Body(lines, screen));
        if (cut) kept = WholeSentences(kept);
        // A page that is drawn as a picture: the words that were recognised in it.
        if (screen.Drawn.Count > 0 && Letters(kept) < Article && Drawn(screen.Drawn) is var seen && Letters(seen) > Letters(kept)) return new(seen, OnlyShown);
        return Letters(kept) == 0 ? Nothing : new(kept, cut ? GoesOn : "");
    }

    private static int Letters(string s) => s.Count(char.IsLetterOrDigit);

    private static IEnumerable<string> Lines(string text) => text.Split('\n').Select(l => l.Trim());

    // ---- web pages and windows -------------------------------------------------------------------------------------

    private static List<string> Body(List<string> lines, ScreenState screen)
    {
        HashSet<string> names = [.. screen.Controls.Where(c => c.Role is not ("row" or "listitem" or "treeitem" or "image" or "textarea" or "field") && c.Label.Length is > 0 and < 120).Select(c => c.Label.Trim())];
        bool Around(string l) => l.Length > 0 && (names.Contains(l) || Noise(l));
        var first = lines.FindIndex(l => Prose(l) && !Around(l));
        var last = lines.FindLastIndex(l => Prose(l) && !Around(l));
        if (first < 0 || lines.Skip(first).Take(last - first + 1).Where(Prose).Sum(l => l.Length) < Article) return [.. lines.Where(l => !Around(l))];
        // The headline and who wrote it stand right above the first sentence.
        for (int more = 0, at = first - 1; at >= 0 && more < 3; at--)
        {
            if (lines[at].Length == 0) continue;
            if (Around(lines[at])) break;
            first = at;
            more++;
        }
        return [.. lines.Skip(first).Take(last - first + 1).Where(l => !Around(l))];
    }

    /// <summary>A sentence, or most of one: buttons and menus have few words and no full stop.</summary>
    internal static bool Prose(string line)
    {
        if (line.Contains("  ", StringComparison.Ordinal) && Cells(line).Count(c => c.Count(ch => ch == ' ') < 4) > 1) return false;
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        return words >= 14 || words >= 8 && Stops().IsMatch(line) || words >= 4 && Ends().IsMatch(line);
    }

    private static string[] Cells(string line) => line.Split("  ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>What stands on most pages and belongs to none.</summary>
    internal static bool Noise(string line)
    {
        if (!line.Any(char.IsLetterOrDigit)) return true;
        // A row of names side by side is a menu. A table has figures, or only two columns.
        if (Cells(line) is { Length: >= 3 } cells && cells.All(c => c.Count(ch => ch == ' ') < 3 && !c.Any(char.IsDigit))) return true;
        return line.Length < 80 && Furniture().IsMatch(line.TrimEnd('.', ':', '…', ' ')) || line.Length < 600 && Cookies().IsMatch(line) || line.Length < 200 && Legal().IsMatch(line);
    }

    // ---- lines into paragraphs --------------------------------------------------------------------------------------

    /// <summary>Puts together what was only broken because the line was full. A pause in the middle of a sentence is worse than none between two short lines.</summary>
    internal static string Paragraphs(IEnumerable<string> lines)
    {
        var all = new List<string>();
        string before = "", last = "";
        var (gap, joined) = (true, false);
        foreach (var line in lines)
        {
            if (line.Length == 0) { gap = true; continue; }
            if (line == last && line.Length > 3) continue;
            var open = !gap && before.Length > 0 && !Ends().IsMatch(before) && before[^1] is not (':' or ';');
            if (open && before.Length > 20 && before[^1] is '-' or '\u00AD' && before.Length > 1 && char.IsLetter(before[^2]) && char.IsLower(line[0])) (all[^1], joined) = (all[^1][..^1] + line, true);
            else if (open && (char.IsLower(line[0]) && before.Count(c => c == ' ') >= 4 || joined && last.Length >= 45)) (all[^1], joined) = (all[^1] + " " + line, true);
            else { all.Add(line); joined = false; }
            (before, last, gap) = (all[^1], line, false);
        }
        return string.Join('\n', all);
    }

    /// <summary>A text that was cut somewhere ends with its last whole sentence.</summary>
    internal static string WholeSentences(string text)
    {
        if (Ends().IsMatch(text)) return text;
        return Inner().Matches(text) is [.., var last] && text.Length - last.Index < 600 && last.Index > 0 ? text[..(last.Index + last.Length)] : text.TrimEnd('…', ' ');
    }

    /// <summary>Lines that were recognised in a picture: those that stand close under each other are one paragraph.</summary>
    internal static string Drawn(IReadOnlyList<Control> lines)
    {
        var text = new StringBuilder();
        Box before = default;
        foreach (var line in lines)
        {
            var (b, words) = (line.Box, line.Label.Trim());
            if (words.Length == 0) continue;
            var under = text.Length > 0 && b.Y > before.Y && b.Y - before.Bottom < 0.8 * before.H && Math.Abs(b.H - before.H) < 0.35 * Math.Max(b.H, before.H) && b.X < before.Right && before.X < b.Right;
            if (text.Length > 0) text.Append(under ? ' ' : '\n');
            text.Append(words);
            before = b;
        }
        return text.ToString();
    }

    // The marks that PageText and Eyes write. MainTextMarks in tests/Cue.WindowsCheck keeps the two together.
    [GeneratedRegex(@"\n*^\[Further down, not on screen now:\]$\n?", RegexOptions.Multiline)] private static partial Regex DownMark();
    [GeneratedRegex(@"\n*^\[Further up, not on screen now:\]$\n?", RegexOptions.Multiline)] private static partial Regex UpMark();
    [GeneratedRegex(@"\A\[This page is drawn as a picture[^\]\n]*\]\n?")] private static partial Regex DrawnMark();
    [GeneratedRegex(@"\n\[The selection goes on\.\]\z")] private static partial Regex SelectionMark();

    [GeneratedRegex(@"[.!?…][""'”’»)\]]*(\[\d+\])*$")] private static partial Regex Ends();
    [GeneratedRegex(@"[.!?][""'”’»)\]]*(?=\s)")] private static partial Regex Inner();
    [GeneratedRegex(@"[.!?:;…,](\s|$)")] private static partial Regex Stops();
    [GeneratedRegex(@"^(advertise(ment|ments|with us)?|ads?|sponsored( content| by .+)?|promoted|share( this)?( (article|page|story|post))?|save( for later)?|print|email|copy link|link copied|skip to (the )?(main )?(content|navigation|article)|(main )?menu|navigation|search|close|dismiss|sign (in|up|out)|log (in|out)|my account|subscribe( now| today)?|(read|show|load|see|view|learn) (more|less|all)( .{1,20})?|continue reading|follow( us| me)?|like|reply|comments?|\d+ (comments?|likes?|shares?|views?|replies)|\d+ ?min(ute)?s?( read)?|previous|next|back|back to top|home|listen( to (this )?article)?|play|pause|mute|facebook|twitter|x|instagram|linkedin|whatsapp|pinterest|reddit|youtube|tiktok|related( articles| stories| posts| topics)?|more from .{1,40}|more on this( story)?|most (read|popular|viewed)|trending( now)?|recommended( for you)?|you (may|might) (also )?like|newsletters?|sign up for .{1,50}|accept( all)?( cookies)?|reject( all)?( cookies)?|(cookie|privacy) (settings|policy|preferences)|terms( of (use|service))?|help|contact( us)?|about( us)?|edit|expand|collapse|table of contents|jump to .{1,30})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Furniture();
    [GeneratedRegex(@"\b(we|this (web)?site|our partners|by (continuing|clicking)|you)\b.*\bcookies?\b.*\b(consent|accept|settings|preferences|experience|privacy|agree|policy|personali[sz]e)|\b(accept|reject|manage) (all )?cookies\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Cookies();
    [GeneratedRegex(@"^(©|\(c\) ?\d{4}|copyright\b)|\ball rights reserved\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Legal();
}
