using System.Globalization;

namespace Cue.Core.Voice;

/// <summary>
/// The list that sherpa-onnx needs to cut hotwords into tokens: each token with a score, the likelier the higher. The model comes
/// with the tokens alone, but they are numbered in the order in which they were learned, the commonest first: so minus the number will do.
/// </summary>
public static class HotVocabulary
{
    /// <param name="tokens">The lines of the model's tokens.txt: a token, a space and its number.</param>
    public static IEnumerable<string> From(IEnumerable<string> tokens)
    {
        foreach (var line in tokens)
            if (line.LastIndexOf(' ') is > 0 and var at && int.TryParse(line.AsSpan(at + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                yield return string.Create(CultureInfo.InvariantCulture, $"{line.AsSpan(0, at)}\t-{number}");
    }

    /// <summary>The signs in the names that the model has no token for. With one of them sherpa-onnx drops hotwords and says so only in its own log.</summary>
    public static string Unknown(string names, IEnumerable<string> tokens)
    {
        var known = From(tokens).Select(l => l[..l.IndexOf('\t')]).Where(t => t.Length == 1).Select(t => t[0]).ToHashSet();
        return string.Concat(names.Where(c => c is not (' ' or '/') && !known.Contains(c)).Distinct());
    }
}
