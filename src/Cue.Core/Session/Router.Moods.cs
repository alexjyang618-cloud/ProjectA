using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>What a scene does to the volume and to dark mode, asked and changed in words, and its version before.</summary>
public sealed partial class Router
{
    private void SceneMoods()
    {
        const string which = "(the |my )?(?<s>.+?)( scene)?";
        const string things = "(the |my )?(?<t>volume|sound|dark mode|theme|colou?rs|music|anything|mood)( level)?";
        const string touch = "(change|changing|touch|touching|set|setting|adjust|adjusting|play|playing|turn on|turning on|switch on|use|using|turn down|turn up)";
        When($"what does {which} change( (on|about) (my |the |this )?(pc|computer|laptop))?|what does (the |my )?(?<s>.+?) scene (do|set)( to (my |the |this )?(pc|computer|laptop|sound|volume))?", (m, _) =>
            Which(m) is { } name && scenes!.MoodOf(name) is { Length: > 0 } told ? new Step.Say(told) : null);
        When($"{which} (should not|shouldn'?t|should never|must not|should stop|must stop) {touch} {things}|(don'?t let|stop) {which} (from )?{touch} {things}", (m, _) =>
            Which(m) is { } name ? new Step.Scene(SceneAct.Mood, name, m.Groups["t"].Value switch
            {
                "volume" or "sound" => "volume off", "music" => "music off", "anything" or "mood" => "off", _ => "dark leave",
            }) : null);
        When($"{which} should (set|turn|put|change) (the |my )?(volume|sound) (up |down )?(to|at) {N}", (m, _) => Percent(m.Groups["n"].Value) is { } n && Which(m) is { } name ? new Step.Scene(SceneAct.Mood, name, $"volume {n}") : null);
        When($"{which} should (use|be in|turn on|switch on|switch to) (?<d>dark|light) mode", (m, _) => Which(m) is { } name ? new Step.Scene(SceneAct.Mood, name, m.Groups["d"].Value == "dark" ? "dark on" : "dark off") : null);
        const string old = "(old|older|last|previous|earlier) version of";
        When($"(bring|get|give me|put|go)( me)? back (to )?the {old} {which}|(restore|bring back|open) the {old} {which}|(undo|revert) (the |my )?((last|latest) )?changes? (to|in) (the |my )?(?<s>.+?) scene", (m, _) =>
            Which(m) is { } name ? new Step.Scene(SceneAct.Back, name) : null);
    }

    /// <summary>The scene that is named, or the open one for "this scene". Anything else is not about a scene.</summary>
    private string? Which(Match m) => m.Groups["s"].Value is "this" or "this scene" or "the current" or "current" or "scene" ? scenes!.Current : Named(m.Groups["s"].Value);
}
