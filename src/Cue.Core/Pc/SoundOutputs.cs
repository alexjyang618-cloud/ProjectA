using System.Text.RegularExpressions;

namespace Cue.Core.Pc;

/// <summary>What the sound comes out of, as Windows sorts it (PKEY_AudioEndpoint_FormFactor).</summary>
public enum OutputForm { Other, Speakers, Headphones, Screen }

/// <param name="Name">As Windows shows it: "Headphones (Jabra Evolve2 65)".</param>
public sealed record SoundOutput(string Id, string Name, OutputForm Form = OutputForm.Other, bool InUse = false);

/// <summary>Finds the output that is meant by "my headphones", "the Jabra" or "the laptop speakers".</summary>
public static partial class SoundOutputs
{
    private static readonly HashSet<string> Noise = ["the", "my", "a", "an", "to", "on", "through", "sound", "audio", "output", "device", "devices", "one", "ones", "other", "please", "s"];
    private static readonly HashSet<string> Inside = ["laptop", "laptops", "computer", "computers", "pc", "pcs", "internal", "built", "in", "builtin", "own", "normal", "regular"];

    /// <summary>One output, or none: then Close holds those between which nobody can decide.</summary>
    public readonly record struct Choice(SoundOutput? Hit, IReadOnlyList<SoundOutput> Close);

    public static Choice Pick(string said, IReadOnlyList<SoundOutput> all)
    {
        var words = Words.Split(said).Where(w => !Noise.Contains(w)).ToList();
        if (Join(words) is { Count: > 0 } joined) words = joined;
        var form = words.Select(FormOf).FirstOrDefault(f => f is not null);
        var own = words.Any(Inside.Contains);
        var name = words.Where(w => FormOf(w) is null && !Inside.Contains(w)).ToList();
        if (form is null && name.Count == 0) return new(null, []);

        List<SoundOutput> found = [.. all];
        if (name.Count > 0)
        {
            found = [.. all.Where(o => Has(o, name))];
            // Heard a little wrong: "Jabbra" for "Jabra".
            if (found.Count == 0)
            {
                var ranked = NameMatch.Rank(string.Join(' ', name), all, o => [Inner(o.Name), .. Words.Split(Inner(o.Name)).Where(w => w.Length > 3)], NameMatch.Good);
                found = [.. NameMatch.Best(ranked).Select(f => f.Item).DistinctBy(o => o.Id)];
            }
        }
        // "The Jabra speaker" may be called a headset by Windows, so a kind only decides between several of that name.
        if (form is { } kind && (name.Count == 0 || found.Count > 1) && found.Where(o => Is(o, kind)).ToList() is var some && (some.Count > 0 || name.Count == 0)) found = some;
        if (found.Count > 1 && own && found.Where(o => BuiltIn().IsMatch(o.Name)).ToList() is { Count: > 0 } inside) found = inside;
        // A Bluetooth headset has two: one for music and one of poor quality for calls.
        if (found.Count > 1 && found.Where(o => !HandsFree().IsMatch(o.Name)).ToList() is { Count: > 0 } music) found = music;
        return found.Count switch { 1 => new(found[0], []), 0 => new(null, []), _ => found.Where(o => o.InUse).Take(2).ToList() is [var now] ? new(now, []) : new(null, found) };
    }

    /// <summary>"Speakers (Realtek(R) Audio)" without its trade marks, in one line.</summary>
    public static string Short(string name) => Words.Short(Marks().Replace(name, ""), 48);

    /// <summary>All of them in a sentence, the one in use first.</summary>
    public static string Say(IReadOnlyList<SoundOutput> all)
    {
        if (all.Count == 0) return "No speakers or headphones are connected";
        var now = all.FirstOrDefault(o => o.InUse);
        var rest = List(all.Where(o => o != now), "and");
        return now is null ? $"There are {rest}" : rest.Length == 0 ? $"The sound comes from {Short(now.Name)}, the only output" : $"The sound comes from {Short(now.Name)}. There is also {rest}";
    }

    /// <summary>Why nothing was switched, with what there is instead.</summary>
    public static string Missing(string said, Choice choice, IReadOnlyList<SoundOutput> all) =>
        all.Count == 0 ? "no speakers or headphones are connected"
        : choice.Close.Count > 0 ? $"several outputs fit: {List(choice.Close, "and")}. Say which one"
        : $"no sound output called {Words.Short(said, 40)} is connected. There is {List(all, "and")}";

    private static string List(IEnumerable<SoundOutput> some, string last)
    {
        var names = some.Take(8).Select(o => Short(o.Name)).ToList();
        return names.Count < 2 ? string.Concat(names) : string.Join(", ", names.SkipLast(1)) + $" {last} " + names[^1];
    }

    /// <summary>"Head phones" and "ear buds", as speech recognition may write them.</summary>
    private static List<string> Join(List<string> words)
    {
        var list = new List<string>();
        foreach (var w in words)
            if (list.Count > 0 && (list[^1], w) is ("head", "phones" or "set" or "phone") or ("ear", "buds" or "phones" or "bud" or "pods") or ("loud", "speaker" or "speakers")) list[^1] += w;
            else list.Add(w);
        return list;
    }

    private static OutputForm? FormOf(string word) => word switch
    {
        "speaker" or "speakers" or "loudspeaker" or "loudspeakers" => OutputForm.Speakers,
        "headphone" or "headphones" or "headset" or "headsets" or "earphone" or "earphones" or "earbud" or "earbuds" => OutputForm.Headphones,
        "monitor" or "monitors" or "tv" or "television" or "screen" or "display" or "hdmi" => OutputForm.Screen,
        _ => null,
    };

    private static bool Is(SoundOutput o, OutputForm form) => o.Form == form || Words.Split(o.Name).Any(w => FormOf(w) == form);

    /// <summary>Every word stands in the name, or all of them in one piece do: "air pods" in "AirPods Pro".</summary>
    private static bool Has(SoundOutput o, List<string> words)
    {
        var own = Words.Split(o.Name);
        return words.All(own.Contains) || Words.Squash(words) is { Length: > 2 } all && Words.Squash(own).Contains(all, StringComparison.Ordinal);
    }

    /// <summary>What stands in the brackets is the thing itself.</summary>
    private static string Inner(string name) => name.IndexOf('(') is > 0 and var at ? name[(at + 1)..].TrimEnd(')') : name;

    [GeneratedRegex(@"\((R|TM|C)\)|[®™©]", RegexOptions.IgnoreCase)] private static partial Regex Marks();
    [GeneratedRegex(@"realtek|high definition audio|internal|built.?in|smart sound|sst|conexant|cirrus|senary|synaptics", RegexOptions.IgnoreCase)] private static partial Regex BuiltIn();
    [GeneratedRegex(@"hands.?free", RegexOptions.IgnoreCase)] private static partial Regex HandsFree();
}
