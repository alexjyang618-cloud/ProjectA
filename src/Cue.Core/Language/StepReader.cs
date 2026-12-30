using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// Turns Claude's lines into steps as they arrive. A card or write block becomes one step at its end line. Prose is reported to
/// 'dropped' and never runs; an answer that is nothing but prose becomes a say (and a card when it is long), so the owner still hears it.
/// </summary>
public sealed partial class StepReader : IStepReader
{
    /// <summary>No honest block is longer. What comes after this many characters is left out.</summary>
    internal const int MostBlock = 200_000;

    public async IAsyncEnumerable<Step> ReadAsync(IAsyncEnumerable<string> lines, Action<string>? dropped, [EnumeratorCancellation] CancellationToken ct)
    {
        Block? block = null;
        List<string>? open = null; // a step whose quote goes on over several lines
        var prose = new List<string>();
        var any = false;
        string? told = null; // an entry of a list behind a sentence

        await foreach (var chunk in lines.WithCancellation(ct).ConfigureAwait(false))
        {
            foreach (var line in chunk.Split('\n').Select(l => l.TrimEnd('\r')))
            {
                if (block is not null)
                {
                    if (block.Ends(line)) { if (block.Finish() is { } step) { any = true; yield return step; } block = null; continue; }
                    // card "Title" or write "text" on one line is complete unless more text follows it.
                    if (block.OneLine && string.IsNullOrWhiteSpace(line)) { block.Rest(); continue; }
                    if (!block.OneLine || !Complete(line)) { block.Add(line); continue; }
                    any = true;
                    yield return block.Finish()!;
                    block = null;
                }
                if (open is not null)
                {
                    // type 7 "Dear Dana,  ...  Alex" with real line breaks is one step. A line that is surely a step means the quote was forgotten.
                    var closes = ClosingQuote().IsMatch(line) && !SureStep().IsMatch(line.Trim()) && !EndsInAPair(line);
                    if (!closes && !(SureStep().IsMatch(line.Trim()) && StepParser.ParseLine(line).Count > 0) && open.Count < 400) { open.Add(line); continue; }
                    if (closes) open.Add(line);
                    foreach (var step in Joined(open)) { any = true; yield return step; }
                    open = null;
                    if (closes) continue;
                }
                if (string.IsNullOrWhiteSpace(line) || Fence().IsMatch(line) || EndLine().IsMatch(line)) continue;
                if (told is not null)
                {
                    // "To print it:", "1. Open Settings", "2. Choose the printer": that is told to the owner, and Cue does not do half of it.
                    if (Block.Start(line) is not null || OpenQuote().IsMatch(line) || StepParser.ParseLine(line).Count > 0) foreach (var step in StepParser.ParseLine(told)) { any = true; yield return step; }
                    else { prose.Add(told.Trim()); dropped?.Invoke(told); }
                    told = null;
                }
                if (Block.Start(line) is { } start) { block = start; continue; }
                if (OpenQuote().IsMatch(line) && !Folder().IsMatch(line)) { open = [line]; continue; }
                var steps = StepParser.ParseLine(line);
                // Only the line after it says whether this is a step or a part of an answer.
                if (!any && prose.Count > 0 && steps.Count > 0 && Told().IsMatch(line)) { told = line; continue; }
                if (steps.Count == 0) { prose.Add(line.Trim()); dropped?.Invoke(line); continue; }
                // "I can't control lights from this PC." and then done: the sentence was the answer.
                if (!any && steps[0] is Step.Done) foreach (var step in FromProse(prose)) yield return step;
                foreach (var step in steps) { any = true; yield return step; }
            }
        }
        ct.ThrowIfCancellationRequested();

        if (told is not null) foreach (var step in StepParser.ParseLine(told)) { any = true; yield return step; }
        if (open is not null) foreach (var step in Joined(open)) { any = true; yield return step; }
        if (block is not null)
        {
            // Never ended: it still counts, but steps after the text are steps and not text.
            foreach (var step in block.FinishOpen()) { any = true; yield return step; }
        }
        if (!any) foreach (var step in FromProse(prose)) yield return step;
    }

    /// <summary>The file is called "Budget": the last quote belongs to a word of the text, and the text goes on.</summary>
    private static bool EndsInAPair(string line)
    {
        List<int> quotes = [.. Enumerable.Range(0, line.Length).Where(i => line[i] == '"' && (i == 0 || line[i - 1] != '\\'))];
        return quotes.Count % 2 == 0 && quotes is [.., var from, var to] && to > from + 1 && (from == 0 || line[from - 1] is ' ' or '\t' or '(') && !char.IsWhiteSpace(line[from + 1]);
    }

    private static IReadOnlyList<Step> Joined(List<string> lines)
    {
        while (lines.Count > 1 && string.IsNullOrWhiteSpace(lines[^1])) lines.RemoveAt(lines.Count - 1);
        return StepParser.ParseLine(string.Join("\\n", lines));
    }

    /// <summary>A step stands behind the block. "1. Open Settings" under a title is its text: steps are written small, and without a mark in front.</summary>
    private static bool Complete(string line) => line.TrimStart() is [>= 'a' and <= 'z', ..] && StepParser.ParseLine(line).Count > 0;

    internal static IEnumerable<Step> FromProse(IReadOnlyList<string> prose)
    {
        // Lines that look like broken steps are not an answer, and neither is a plan: "I need to open it first, so I'll click it."
        if (prose.Count == 0 || !prose.Any(p => p.Split(' ').Length >= 3) || prose.Any(Broken) || Plan().IsMatch(prose[^1])) yield break;
        var all = string.Join('\n', prose);
        var plain = Spaces().Replace(Marks().Replace(all, ""), " ").Trim();
        if (plain.Length == 0) yield break;
        if (plain.Length <= 220) { yield return new Step.Say(plain); yield break; }
        var stop = FirstSentence().Match(plain);
        yield return new Step.Say(stop.Success && stop.Length <= 220 ? stop.Value.Trim() : "Here is what I found.");
        yield return new Step.Card(all);
    }

    /// <summary>It was meant to be a step.</summary>
    internal static bool Broken(string line) => BrokenStep().IsMatch(line.Trim());

    /// <summary>A card or write block that is being collected.</summary>
    private sealed class Block(bool card, string? first, bool oneLine)
    {
        private readonly List<string> _lines = first is null ? [] : [first];
        private int _length = first?.Length ?? 0;
        private int _blank;
        /// <summary>It began as a complete one-line block; more text may still follow.</summary>
        public bool OneLine { get; private set; } = oneLine;

        public static Block? Start(string line)
        {
            var m = BlockStart().Match(line);
            if (!m.Success) return null;
            var card = m.Groups[1].Value.Equals("card", StringComparison.OrdinalIgnoreCase);
            var rest = m.Groups[2].Value.Trim();
            if (rest.Length == 0) return new(card, null, false);
            // write "Dear Dana, without its closing quote is only the beginning: an empty line after it does not end it.
            var whole = !Unclosed().IsMatch(rest);
            if (StepParser.ParseLine(line) is [Step.Card c]) return new(card, c.Markdown, whole);
            if (StepParser.ParseLine(line) is [Step.Write w]) return new(card, w.Text, whole);
            // write "Dear Dana, ... with the closing quote on a later line, or no quotes at all.
            if (Quoted.IsDouble(rest[0])) return StepParser.ParseLine(line).Count > 0 ? null : new(card, rest[1..], false);
            // A capital and a sentence is prose: "Write the letter yourself."
            return char.IsUpper(line.TrimStart()[0]) ? null : new(card, rest, false);
        }

        public bool Ends(string line) => EndLine().IsMatch(line);

        /// <summary>An empty line behind a block that may be complete. It belongs to it only when more text comes.</summary>
        public void Rest() => _blank++;

        public void Add(string line)
        {
            OneLine = false;
            for (; _blank > 0; _blank--) _lines.Add("");
            if (_length > MostBlock) return;
            _length += line.Length + 1;
            _lines.Add(line);
        }

        public Step? Finish() => Make(_lines);

        public IEnumerable<Step> FinishOpen()
        {
            var end = _lines.Count;
            while (end > 0 && (string.IsNullOrWhiteSpace(_lines[end - 1]) || SurelyStep(_lines[end - 1]))) end--;
            if (end == 0) end = _lines.Count > 0 && first is not null ? 1 : 0;
            if (Make(_lines.Take(end)) is { } step) yield return step;
            foreach (var line in _lines.Skip(end)) foreach (var s in StepParser.ParseLine(line)) yield return s;
        }

        private static bool SurelyStep(string line) => SureStep().IsMatch(line) && StepParser.ParseLine(line).Count > 0;

        private Step? Make(IEnumerable<string> lines)
        {
            var body = lines.ToList();
            while (body.Count > 0 && string.IsNullOrWhiteSpace(body[0])) body.RemoveAt(0);
            while (body.Count > 0 && string.IsNullOrWhiteSpace(body[^1])) body.RemoveAt(body.Count - 1);
            // Text wrapped in a code fence goes in without it. A fence inside a card is Markdown and stays.
            if (!card && body.Count > 2 && Fence().IsMatch(body[0]) && body[^1].Trim() == "```") body = body[1..^1];
            if (body.Count == 0) return null;
            var text = string.Join('\n', body);
            // The opening quote was taken off at the start, so its partner goes too.
            if (first is not null && body.Count > 1 && text.Count(c => c == '"') % 2 == 1 && text[^1] == '"') text = text[..^1];
            return card ? new Step.Card(text) : new Step.Write(text);
        }
    }

    [GeneratedRegex(@"^\s*(card|write)(?:\s*:\s*$|\s+(?=\S)|\s*$)(.*)$", RegexOptions.IgnoreCase)] private static partial Regex BlockStart();
    /// <summary>A step that takes text, with a quote that this line does not close.</summary>
    [GeneratedRegex(@"^\s*(?:type(?:\s+#?\d+)?|say|copy|note|ask|remember|curtain)\s*:?\s*""(?:[^""\\]|\\.)*$", RegexOptions.IgnoreCase)] private static partial Regex OpenQuote();
    /// <summary>type 4 "C:\Reports\": the last backslash belongs to the folder, and the quote behind it ends the text.</summary>
    [GeneratedRegex(@"^[^""]*""(?:[A-Za-z]:|~|%\w+%|\\\\[^\\""]+)\\[^""]*\\""\s*\.?\s*$")] private static partial Regex Folder();
    [GeneratedRegex(@"(?:^|[^\\])""\s*\.?\s*$")] private static partial Regex ClosingQuote();
    [GeneratedRegex(@"^""(?:[^""\\]|\\.)*$")] private static partial Regex Unclosed();
    /// <summary>An entry of a list, written large and without quotes or a number.</summary>
    [GeneratedRegex(@"^\s*(?:[-*•]|\d{1,2}[.)])\s+\p{Lu}\p{Ll}+\s+[^""“\d\s]")] private static partial Regex Told();
    [GeneratedRegex(@"^\s*end[\s_-]?(?:card|write)\s*[.""]?\s*$", RegexOptions.IgnoreCase)] private static partial Regex EndLine();
    [GeneratedRegex(@"^\s*```[\w-]*\s*$")] private static partial Regex Fence();
    [GeneratedRegex(@"^(?:(?:done|look|read|see|hard)|(?:say|ask|key|click|double|right|type|open|note|copy|remember|web|run|find|search)\s+(?:\w+\s+)?(?:"".*""|[a-z0-9+]+)|(?:click|pick|check|uncheck|show|hover)\s+\d+(?:\s.*)?|scroll (?:up|down|top|bottom)(?: \d+| page)?|(?:wait|focus|close|minimize) \d+|(?:go|find|search|calc|cancel|curtain)\s+"".*""|point \d+ \d+ "".*""|(?:snap \d+|media|volume|system) [a-z0-9]+)$")] private static partial Regex SureStep();
    /// <summary>A lower-case verb followed by a number or a quote: a step with a mistake in it, not a sentence.</summary>
    [GeneratedRegex(@"^(?:click|double|right|type|pick|check|uncheck|key|press|scroll|drag|point|show|wait|focus|close|snap|minimize|web|go|volume|media|brightness|system|run|timer|remind|scene|put|place|open|find|search)\s+(?:[""“\d(]|\S+$)")] private static partial Regex BrokenStep();
    /// <summary>The writer says what they are about to do.</summary>
    [GeneratedRegex(@"\b(?:I['’]ll|I will|I['’]m going to|let me|I need to|I['’]d need to|I have to|I should|the next step) (?!tell|let you|leave|stop|say|know|stay)", RegexOptions.IgnoreCase)] private static partial Regex Plan();
    [GeneratedRegex(@"(?m)^\s*(?:#{1,6}\s+|[-*•]\s+|>\s+)|\*\*|__|`")] private static partial Regex Marks();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^.+?[.!?](?=\s|$)")] private static partial Regex FirstSentence();
}
