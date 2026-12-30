using System.Diagnostics;
using Cue.Core.Voice;

namespace Cue.Core.Session;

/// <summary>
/// "Tidy what I dictate": one quick turn between the last word and the cursor, in a conversation of its own that carries nothing out. It may
/// only make a dictation better, never later or lost: whatever goes wrong with it, the words are written as they were heard, and nothing is said.
/// </summary>
public sealed partial class Conductor
{
    /// <summary>The owner looks at the cursor and waits. Longer than this, and the untidied words are better.</summary>
    internal static readonly TimeSpan Tidying = TimeSpan.FromSeconds(2.5);
    internal const string TidyLine = "Tidying";

    private bool Tidies(string text) => settings().DictateTidy && brain.Health.State is BrainState.Ready or BrainState.Starting && TidyWords.Worth(text);

    /// <summary>The tidied text, or the same one. Never throws.</summary>
    private async Task<string> TidyAsync(string text, CancellationToken stop)
    {
        var from = Stopwatch.GetTimestamp();
        string? tidy = null;
        var how = "could not be used";
        using var limit = new CancellationTokenSource(Tidying, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, stop);
        var token = both.Token;
        var asked = Task.Run(async () =>
        {
            var lines = new List<string>();
            await using var talk = brain.Begin(Tier.Quick);
            await foreach (var line in talk.SendAsync(new BrainTurn(TidyWords.Question(text)), token).ConfigureAwait(false))
                if (lines.Count < 200) lines.Add(line);
            return lines;
        }, token);
        // Also when it is given up here, its end has to be looked at by somebody.
        _ = asked.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        try
        {
            tidy = TidyWords.Answer(await asked.WaitAsync(token).ConfigureAwait(false), text);
            // The owner's names are spelled as the owner spells them, here too.
            if (tidy is not null) (tidy, how) = (OwnWords.Fix(tidy, settings().Words), "was used");
        }
        catch (OperationCanceledException) { how = stop.IsCancellationRequested ? "was called off" : "was too late"; }
        catch (BrainException e) { how = $"did not come ({e.State})"; }
        catch (Exception e) { Log.Error("tidy", e); how = "did not come"; }
        Log.Info("tidy", $"the answer {how}, {Stopwatch.GetElapsedTime(from).TotalMilliseconds:0} ms");
        return tidy ?? text;
    }

    /// <summary>The words are being written now. Only while the stage still belongs to them.</summary>
    private void Tidied(string words, CancellationToken stop) => box.Post(() =>
    {
        if (!closed && !stop.IsCancellationRequested && active is null && listen is null && !typing && writes == 1) Render(new Show { Mode = Mode.Thinking, Heard = words });
    });
}
