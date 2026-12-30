namespace Cue.Core.Voice;

/// <summary>A piece of a word as the recogniser gives it, and where it lies in the sound, in seconds. One that begins a word begins with a space.</summary>
public readonly record struct HeardPiece(string Text, float At, float Length);

/// <summary>Where the phrase is in a sound, in seconds.</summary>
/// <param name="From">Where it begins.</param>
/// <param name="Name">Where its last sound begins, the name.</param>
/// <param name="To">Where it ends, as near as the words tell.</param>
/// <param name="Followed">Another word comes right after it.</param>
/// <param name="Doubt">The words are ordinary English too, such as "thank you". With more of the sound they may turn into something else.</param>
public readonly record struct PhraseAt(float From, float Name, float To, bool Followed, bool Doubt = false);

/// <summary>
/// "Hey Cue", as words: whether it was said, where it ends, and what is left of a request without it. The recogniser does not know the name
/// and writes it in several ways.
/// </summary>
public static class WakePhrase
{
    public const string Name = "Hey Cue";

    /// <summary>
    /// What the big recogniser really wrote for "Hey Cue" in the measurements, small letters in one piece.
    /// </summary>
    private static readonly HashSet<string> Seen = ["heyq", "heycue", "heyqueue", "heykyu", "heykew", "heykewie", "heycuey", "heikyu", "heykyo", "heykiwi", "heykiwa", "heykewa", "heykewy", "heykey", "heycuba", "heycuban", "heycube", "hecube", "hecue",
        "hayq", "haycue", "hiq", "hicue", "hiku", "hikyu", "hq", "aq", "kq", "hakeyou", "hikyou", "hicyou"];
    /// <summary>
    /// It wrote these too, above all with noise in the room, and most are English. The small model tells a "hey you" and a "thank you" from the phrase, so
    /// with its word for it they count, but only where nothing was said in front: "I hate you" and "I'll take you there" sound like the phrase to both.
    /// </summary>
    private static readonly HashSet<string> Alike = ["heyyou", "hateyou", "takeyou", "thankyou", "hankyou", "hexyou", "hugh", "hakey", "hiki", "haiq"];
    /// <summary>With a comma or an end behind it. "Hey, cute dog" is about a dog.</summary>
    private const string Cute = "heycute";
    private static readonly int Longest = Seen.Max(s => s.Length);

    /// <summary>A pause of this long, and what was said before it does not belong to it.</summary>
    internal const float Apart = 0.5f;
    /// <summary>The name is over after this at the latest when no other word says where, and never sooner than <see cref="ShortestName"/>.</summary>
    internal const float LongestName = 0.35f, ShortestName = 0.12f;
    /// <summary>The next word begins a little before the recogniser says that it does.</summary>
    internal const float Before = 0.06f;

    /// <summary>The phrase in the words of a sound, or null. The last one counts: whoever says it twice means what comes after the second.</summary>
    public static PhraseAt? Find(IReadOnlyList<HeardPiece> pieces) => Look(pieces) is { } found ? found.Where : null;

    /// <summary>The words after the phrase, or null when it is not in them.</summary>
    public static string? After(IReadOnlyList<HeardPiece> pieces) => Look(pieces) is { } found ? Text(pieces.Skip(found.Next)) : null;

    /// <summary>Of the phrase said twice, what can be left behind the first: nothing, or a bit of the second.</summary>
    internal static bool Echo(string rest) => Letters(rest) is var r && (r is "" or "hey" or "eh" || Alike.Contains(r));

    /// <summary>The words that begin at a time or later: for a phrase that is known to be before it, however it is written.</summary>
    public static string From(IReadOnlyList<HeardPiece> pieces, float at)
    {
        for (var i = 0; i < pieces.Count; i++) if (pieces[i].At >= at && Begins(pieces[i])) return Text(pieces.Skip(i));
        return "";
    }

    private static (PhraseAt Where, int Next)? Look(IReadOnlyList<HeardPiece> pieces)
    {
        (PhraseAt, int)? found = null;
        for (var i = 0; i < pieces.Count; i++)
        {
            if (i > 0 && !Begins(pieces[i])) continue;
            var (said, last) = ("", i);
            for (var j = i; j < pieces.Count && said.Length <= Longest; j++)
            {
                said += Letters(pieces[j].Text);
                if (Letters(pieces[j].Text).Length > 0) last = j;
                if (!(Seen.Contains(said) || found is null && Alike.Contains(said) && Alone(pieces, i) || said == Cute && Stops(pieces, j)) || GoesOn(pieces, j)) continue;
                // "Hey Qa": what is left of that word is the end of the name.
                var next = j + 1;
                while (next < pieces.Count && !(Begins(pieces[next]) && Word(pieces, next))) next++;
                var name = pieces[last].At;
                var followed = next < pieces.Count;
                var to = Math.Clamp(followed ? pieces[next].At - Before : float.MaxValue, name + ShortestName, followed ? float.MaxValue : name + LongestName);
                // After a pause the next word says nothing about the end of the name.
                found = (new(pieces[i].At, name, Math.Min(to, name + 2 * LongestName), followed && to <= name + 2 * LongestName, Alike.Contains(said)), next);
            }
        }
        return found;
    }

    /// <summary>The same word goes on: "hey cute" is not "hey cu". A capital Q is a letter that is said alone, whatever stands behind it.</summary>
    private static bool GoesOn(IReadOnlyList<HeardPiece> pieces, int at) =>
        at + 1 < pieces.Count && !Begins(pieces[at + 1]) && Letters(pieces[at + 1].Text).Length > 0 && !pieces[at].Text.EndsWith('Q');

    /// <summary>Nothing was said right before this one.</summary>
    private static bool Alone(IReadOnlyList<HeardPiece> pieces, int at)
    {
        for (var i = at - 1; i >= 0; i--)
            if (Letters(pieces[i].Text).Length > 0) return pieces[at].At - (pieces[i].At + pieces[i].Length) >= Apart;
        return true;
    }

    private static bool Stops(IReadOnlyList<HeardPiece> pieces, int at) => pieces[at].Text[^1] is ',' or '.' || at + 1 == pieces.Count || pieces[at + 1].Text.Trim() is "," or "." or "!";

    /// <summary>The space can be a piece of its own, with the letters in the next one.</summary>
    private static bool Begins(HeardPiece piece) => piece.Text.Length > 0 && !char.IsLetterOrDigit(piece.Text[0]) && piece.Text[0] is not ('\'' or ',' or '.' or '!' or '?');
    private static bool Word(IReadOnlyList<HeardPiece> pieces, int at) => Letters(pieces[at].Text).Length > 0 || at + 1 < pieces.Count && !Begins(pieces[at + 1]) && Letters(pieces[at + 1].Text).Length > 0;
    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    private static string Text(IEnumerable<HeardPiece> pieces) => Capital(string.Concat(pieces.Select(p => p.Text)).Trim());
    private static string Capital(string text) => text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>
    /// A request without the phrase in front of it: it was said once more, or to a microphone that was open anyway, or the end of the name came along
    /// with the first word. Nothing else is taken away.
    /// </summary>
    public static string Without(string words)
    {
        foreach (var many in (ReadOnlySpan<int>)[2, 1])
        {
            var parts = words.Split(' ', many + 1, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < many) continue;
            var said = string.Concat(parts.Take(many).Select(Letters));
            // One word alone: "Q" and "cue" are the end of the name. "Queue the next song" is a request.
            var name = Seen.Contains(said) || said == Cute && parts[many - 1][^1] is ',' or '.' || many == 1 && (said is "q" or "cue" || parts.Length == 1 && said is "queue" or "ooh" or "oo");
            if (name) return parts.Length > many ? Capital(parts[many].TrimStart()) : "";
        }
        return words;
    }
}
