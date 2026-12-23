using System.Text.RegularExpressions;

namespace Cue.Core.Session;

public sealed record Fact(string Text, DateTime At);

/// <summary>
/// What the owner asked Cue to remember: short facts in facts.json, sent along with every request. So it stays small, and
/// nothing that looks like a password, a card number or a key is ever kept.
/// </summary>
public sealed partial class FactBook
{
    public const int Most = 60, Longest = 200;
    public const string NoSecrets = "I do not keep passwords, codes or card numbers. A password manager is the safe place for that.";

    private readonly string path;
    private readonly IClock clock;
    private readonly object gate = new();
    private Fact[] all;

    public FactBook(DataFolders folders, IClock clock)
    {
        this.clock = clock;
        path = Path.Combine(folders.Roaming, "facts.json");
        all = [.. SmallFile.Read<Fact>(path).Where(f => !string.IsNullOrWhiteSpace(f.Text)).TakeLast(Most)];
    }

    /// <summary>Raised after a change, for a settings window that lists them.</summary>
    public event Action? Changed;

    public IReadOnlyList<Fact> All => Volatile.Read(ref all);
    public IReadOnlyList<string> Texts => [.. All.Select(f => f.Text)];

    /// <summary>A miss carries a sentence for the owner.</summary>
    public StepResult Remember(string text)
    {
        text = Words.Cut(Space().Replace(text, " ").Trim(), Longest);
        if (text.Length < 3) return StepResult.Miss("There was nothing to remember.");
        if (LooksSecret(text)) return StepResult.Miss(NoSecrets);
        lock (gate)
        {
            var key = Key(text);
            // The same fact again only gets a new date. The oldest goes when the book is full.
            all = [.. all.Where(f => Key(f.Text) != key).TakeLast(Most - 1), new Fact(text, clock.Now)];
            SmallFile.Write(path, all);
        }
        Changed?.Invoke();
        return StepResult.Did("remembered: " + text);
    }

    /// <summary>Forgets every fact that has all the words of 'about', or everything when the owner says "everything".</summary>
    public StepResult Forget(string about)
    {
        var words = Content(about);
        int gone;
        lock (gate)
        {
            var every = Key(about) is "everything" or "all" or "all facts" or "everything about me";
            if (!every && words.Count == 0) return StepResult.Miss("I did not catch what to forget.");
            var left = every ? [] : all.Where(f => !words.IsSubsetOf(Content(f.Text))).ToArray();
            gone = all.Length - left.Length;
            if (gone > 0) { all = left; SmallFile.Write(path, all); }
        }
        if (gone == 0) return StepResult.Miss("I had nothing written down about that.");
        Changed?.Invoke();
        return StepResult.Did(gone == 1 ? "forgot 1 fact" : $"forgot {gone} facts");
    }

    public void Remove(Fact fact)
    {
        lock (gate) { all = [.. all.Where(f => f != fact)]; SmallFile.Write(path, all); }
        Changed?.Invoke();
    }

    public static bool LooksSecret(string text)
    {
        if (SecretWords().IsMatch(text) || SocialSecurity().IsMatch(text) || KnownKeys().IsMatch(text)) return true;
        foreach (Match m in LongDigits().Matches(text))
            if (Luhn(m.Value)) return true;
        // Card numbers can also arrive spelled out: "four two four two ...".
        if (text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(w => Spoken.Digit(w) is not null) >= 12) return true;
        return text.Split(' ').Any(Scrambled);
    }

    /// <summary>One long word that mixes cases and digits is a password or a key, unless it is an address or a path.</summary>
    private static bool Scrambled(string word) =>
        word.Length >= 10 && !word.Contains('@') && !word.Contains("://") && !word.Contains('/') && !word.Contains('\\')
        && word.Any(char.IsUpper) && word.Any(char.IsLower) && word.Any(char.IsDigit)
        && word.Zip(word.Skip(1)).Count(p => Kind(p.First) != Kind(p.Second)) >= 4;

    private static int Kind(char c) => char.IsDigit(c) ? 0 : char.IsUpper(c) ? 1 : char.IsLower(c) ? 2 : 3;

    private static bool Luhn(string digits)
    {
        int sum = 0, n = 0;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            if (!char.IsAsciiDigit(digits[i])) continue;
            var d = digits[i] - '0';
            if (n++ % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return n is >= 13 and <= 19 && sum % 10 == 0;
    }

    private static string Key(string s) => string.Join(' ', Spoken.Tokens(s));

    private static readonly HashSet<string> Small =
        ["the", "a", "an", "my", "is", "are", "i", "me", "that", "of", "to", "in", "on", "for", "about", "and", "owner", "owners", "s", "fact", "you", "what", "said", "was"];
    private static HashSet<string> Content(string s) => [.. Spoken.Tokens(s).Where(w => !Small.Contains(w))];

    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"\bpass ?(word|code|phrase)s?\b(?! manager)|\bpin( code| number)?( (is|to|for)\b.*|:|=)? ?\d|\b(cvv|cvc|ssn)\b|\bsecurity code\b|\bsocial security\b|\b(api|secret|private|access) key\b|\b(recovery|backup|verification|one.time) (code|phrase|key)s?\b|\bseed phrase\b|\b(credit|debit) card number\b", RegexOptions.IgnoreCase)]
    private static partial Regex SecretWords();
    [GeneratedRegex(@"\b\d{3}[- ]\d{2}[- ]\d{4}\b")] private static partial Regex SocialSecurity();
    [GeneratedRegex(@"\b(sk-|ghp_|gho_|github_pat_|xox[bp]-|AKIA|AIza|eyJ)[A-Za-z0-9_-]{8,}")] private static partial Regex KnownKeys();
    [GeneratedRegex(@"\d(?:[ -]?\d){12,18}")] private static partial Regex LongDigits();
}
