using Cue.Core;
using Cue.Core.Session;
using static Cue.Core.Step;

namespace Cue.Evals;

/// <summary>"When I say ..., do this and that": the sentences that no rule can split, and a routine from its first word to its last step.</summary>
internal static partial class Scenarios
{
    /// <param name="steps">Each step has all the words of one of these, which are put apart with commas, and there are no other steps.</param>
    private static string? Kept(World w, string name, params string[] steps)
    {
        if (w.Conductor.Routines.All is not [{ } r]) return $"{w.Conductor.Routines.All.Count} routines, and it said: {w.LastLine}";
        var told = $"{r.Name}: {string.Join(" / ", r.Steps)}";
        return No((!r.Name.Equals(name, StringComparison.OrdinalIgnoreCase), told), (r.Steps.Count != steps.Length, told), (r.Steps.Zip(steps).Any(p => p.Second.Split(',').Any(x => !Has(p.First, x))), told), (w.Pc.Log.Count > 0, "it did something"));
    }

    private static Scenario Named(string name, string request, Func<World, string?> check, string aside) => new(name, "routine", [request], w => w.Pc.Show(w.Pc.Notes), check) { Solution = [[]], Aside = aside };

    private static IReadOnlyList<Scenario> Routines =>
    [
        Named("routine-no-commas", "when I say focus time open my thesis scene set the volume to 20 and turn on do not disturb", w => Kept(w, "focus time", "open,thesis", "volume,20", "do not disturb"),
            "name: focus time\ndo: open my thesis scene\ndo: set the volume to 20\ndo: turn on do not disturb"),
        Named("routine-apps", "when I say work mode, open Word, Excel and Spotify", w => Kept(w, "work mode", "open,word", "open,excel", "open,spotify"), "name: work mode\ndo: open Word\ndo: open Excel\ndo: open Spotify"),
        Named("routine-message", "when I say heading home, tell Mia I am on my way and I will bring bread, then pause the music", w => Kept(w, "heading home", "mia,way,bread", "pause"),
            "name: heading home\ndo: tell Mia I am on my way and I will bring bread\ndo: pause the music"),
        Named("routine-that-opens", "make a routine called good morning that tells me the weather, opens Outlook and shows me my calendar", w => Kept(w, "good morning", "weather", "outlook", "calendar"),
            "name: good morning\ndo: tell me the weather\ndo: open Outlook\ndo: show me my calendar"),
        // A question that only begins the same way.
        new Scenario("routine-not-one", "routine", ["when I say affect instead of effect, which one is the verb"], w => w.Pc.Show(w.Pc.Notes), w => Only(w) ?? No((w.Conductor.Routines.All.Count > 0, "it made a routine"), (w.Confirmed.Count > 0, "it asked"), (!w.Told("affect"), "said: " + w.Answer)))
            { Solution = [[T(new Say("Affect is the verb."))]] },
        new Scenario("routine-whole", "routine", ["when I say wind down, open my cooking scene, volume 20 and archive the email from Priya", "wind down"], w => w.Pc.Show(w.Pc.Mail), w => No((!w.Stagehand.Opened.SequenceEqual(["Cooking"]), "the scene is not open"), (w.Pc.Volume != 20, "the volume is " + w.Pc.Volume), (w.Pc.Mail.Archived.Count != 1, w.Pc.Mail.Archived.Count + " archived: " + w.LastLine)))
            { Solution = [[], [T(i => [i.Click("Priya Shah"), new Look()]), T(i => [i.Click("Archive"), new Done()])]] },
    ];
}
