using Cue.Core.Voice;

namespace Cue.Core.Session;

public sealed partial class Router
{
    /// <summary>Cue's own words are "it" for this long after they came up.</summary>
    private static readonly TimeSpan AnswerMemory = TimeSpan.FromSeconds(90);
    /// <summary>A shorter answer was only a remark: "Here is the article." Then "read it to me" means the article.</summary>
    private const int LongAnswer = 200;

    /// <summary>"Read this to me": a voice needs no Claude for that. What asks for a part of a page, or for more than reading, does.</summary>
    private void Reading() => When("(please |just |start |begin )*read(ing)?\\b.*", (_, now) =>
    {
        if (ReadWords.Asked(now.Low) is not { } wish) return null;
        var last = recent.All.LastOrDefault() is { } e && clock.Now - e.At < AnswerMemory ? e : null;
        var selected = now.Screen?.Selection is { Length: > 0 };
        switch (wish.What)
        {
            case ReadWhat.Answer: return last is { Answer.Length: > 0 } ? Aloud(wish with { Text = last.Answer }) : null;
            // Which paragraph, only Claude can find out.
            case ReadWhat.Part: return selected ? Aloud(new(ReadWhat.Selection)) : null;
            case ReadWhat.It when now.Screen is null: return null;
            case ReadWhat.It when selected: return Aloud(new(ReadWhat.Selection));
            case ReadWhat.It when last is { Answer.Length: >= LongAnswer }: return Aloud(new(ReadWhat.Answer, Text: last.Answer));
            // "Is there a mail from Dana?" "Yes." "Read it to me."
            case ReadWhat.It when last is { Answer.Length: > 0 }: return null;
            case ReadWhat.It: return Aloud(new(ReadWhat.This, wish.FromTop));
            default: return Aloud(wish);
        }
    });

    private static Instant Aloud(ReadWish wish) => new([], InstantAct.ReadAloud) { Read = wish };
}
