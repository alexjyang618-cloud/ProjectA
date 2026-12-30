using Cue.Core.Voice;

namespace Cue.Core.Session;

/// <summary>A name that the owner corrects in the typing box goes on the list of their words, so that it is heard right the next time.</summary>
public sealed partial class Conductor
{
    /// <summary>Changes the settings the way the settings window does. Without it nothing is learned.</summary>
    public Action<Func<Settings, Settings>>? ChangeSettings { get; set; }

    private void Learn(string heard, string sent)
    {
        if (closed || ChangeSettings is not { } change) return;
        bool App(string word) => AppMatch.IsName(word, shell.Apps) || Names.All.Any(p => AppMatch.IsName(word, [p.Meant]));
        List<string> kept = [];
        foreach (var word in LearnedWords.From(heard, sent, settings().Words, App))
        {
            change(s => OwnWords.Has(word, s.Words) ? s : s with { Words = OwnWords.Add(s.Words, word).Words });
            // A full list takes no more, and then there is nothing to tell.
            if (OwnWords.Has(word, settings().Words)) kept.Add($"“{word}”");
        }
        if (kept.Count == 0) return;
        Log.Info("words", $"{kept.Count} learned from a correction");
        stage.Toast("Cue", $"Cue will write {string.Join(" and ", kept)} from now on. Settings, Talking has the list.");
    }
}
