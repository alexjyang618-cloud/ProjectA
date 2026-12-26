using System.Text.RegularExpressions;

namespace Cue.Core.Voice;

/// <summary>One sentence or a part of a long one, as a voice says it.</summary>
/// <param name="Begins">A paragraph begins here: a voice takes a longer breath before it.</param>
public sealed record ReadPiece(string Text, int Paragraph, bool Begins);

/// <summary>
/// A text that is read aloud, cut into pieces that a voice makes one by one. A piece is short enough that stopping, going on and going
/// back need no place within it.
/// </summary>
public sealed partial class ReadingText
{
    /// <summary>About twenty minutes.</summary>
    public const int Most = 20_000;
    /// <summary>A voice makes a piece in one go, so none is longer than this.</summary>
    internal const int Longest = 300;
    private const int First = 60, Usual = 200, Block = 1500;
    internal const string TooLong = "That is as much as I read in one go. To go on, select the part after it and say “read this”.";

    public IReadOnlyList<ReadPiece> Pieces { get; }
    /// <summary>What to tell the owner at the end, because it was not everything. Or empty.</summary>
    public string Rest { get; }
    /// <summary>The letters are of a script that Cue's voices do not speak.</summary>
    public bool Foreign { get; }
    private readonly int[] before;
    private readonly int all;

    private ReadingText(List<ReadPiece> pieces, string rest, bool foreign)
    {
        // The last thing heard, so that whoever only listens knows it too.
        if (pieces.Count > 0 && rest.Length > 0) pieces.Add(new(SpokenText.For(rest), pieces[^1].Paragraph + 1, true));
        (Pieces, Rest, Foreign) = (pieces, rest, foreign);
        before = new int[pieces.Count];
        for (var i = 0; i < pieces.Count; i++) { before[i] = all; all += pieces[i].Text.Length; }
    }

    /// <param name="text">Paragraphs, each on a line of its own.</param>
    /// <param name="rest">What to say at the end when there was more than this.</param>
    public static ReadingText Of(string text, string rest = "")
    {
        if (!Speakable(text)) return new([], "", true);
        var pieces = new List<ReadPiece>();
        var (paragraph, taken) = (0, 0);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var begins = true;
            foreach (var block in Blocks(line))
            {
                if (taken + block.Length > Most && taken > 0) return new(pieces, TooLong, false);
                taken += block.Length;
                foreach (var piece in SpokenText.Pieces(SpokenText.For(block), pieces.Count == 0 ? First : Usual, Usual).SelectMany(Short))
                {
                    if (!piece.Any(char.IsLetterOrDigit)) continue;
                    pieces.Add(new(piece, paragraph, begins));
                    begins = false;
                }
            }
            if (!begins) paragraph++;
        }
        return new(pieces, rest, false);
    }

    /// <summary>How much of it lies before this piece, 0 to 1.</summary>
    public double Share(int at) => all == 0 || at >= before.Length ? 1 : (double)before[Math.Max(0, at)] / all;

    /// <summary>The first piece of the paragraph after this one's, or null when this is the last.</summary>
    public int? Next(int at)
    {
        for (var i = at + 1; i < Pieces.Count; i++) if (Pieces[i].Paragraph != Pieces[at].Paragraph) return i;
        return null;
    }

    /// <summary>The first piece of this one's paragraph.</summary>
    public int Start(int at)
    {
        while (at > 0 && Pieces[at - 1].Paragraph == Pieces[at].Paragraph) at--;
        return at;
    }

    /// <summary>At least half of the letters are Latin ones: of others the voices say nothing, or nonsense.</summary>
    private static bool Speakable(string text)
    {
        int letters = 0, latin = 0;
        foreach (var c in text)
        {
            if (!char.IsLetter(c)) continue;
            letters++;
            if (c < '\u0250' || c is >= '\u1E00' and < '\u1F00') latin++;
        }
        return latin * 2 >= letters;
    }

    /// <summary>A page without line breaks is no paragraph of 12,000 letters: cut at the ends of sentences.</summary>
    private static IEnumerable<string> Blocks(string line)
    {
        while (line.Length > Block)
        {
            var cut = Ends().Matches(line[..Block]) is [.., var last] && last.Index > Block / 3 ? last.Index + 1 : line.LastIndexOf(' ', Block);
            if (cut < Block / 3) cut = char.IsHighSurrogate(line[Block - 1]) ? Block - 1 : Block;
            yield return line[..cut].Trim();
            line = line[cut..].Trim();
        }
        if (line.Length > 0) yield return line;
    }

    /// <summary>Something without a single space, such as a long key.</summary>
    private static IEnumerable<string> Short(string piece)
    {
        while (piece.Length > Longest)
        {
            var cut = piece.LastIndexOf(' ', Longest - 1);
            if (cut < Longest / 3) cut = char.IsHighSurrogate(piece[Longest - 1]) ? Longest - 1 : Longest;
            yield return piece[..cut].Trim();
            piece = piece[cut..].Trim();
        }
        if (piece.Length > 0) yield return piece;
    }

    [GeneratedRegex(@"[.!?][""'”’)]?(?=\s)")] private static partial Regex Ends();
}
