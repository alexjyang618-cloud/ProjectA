using System.Text.RegularExpressions;

namespace Cue.Core.Session;

/// <summary>More ways to say what the other rules know. These come last, so nothing that had a meaning before gets another one here.</summary>
public sealed partial class Router
{
    private void Phrases()
    {
        MoreTimers(); MoreSound(); MorePlaces();
    }

    private void MoreTimers()
    {
        // "set another 5 minute timer", "add a timer for 5 minutes", "start a countdown for 5 minutes"
        const string begin = "((set|start|add|make|create|begin|give me|put on|run) )", a = "((another|one more|a new|an extra|a second|an|a) )";
        When($"{begin}?{a}?(?<t>.+?) (?<k>timer|countdown)|{begin}{a}(timer|countdown) (for|of|from) (?<t>.+)|{a}?countdown (for|of) (?<t>.+)", (m, _) =>
            Spoken.Length(Plural(m.Groups["t"].Value)) is { } t && t <= TimeSpan.FromDays(1) ? new Step.Timer(t, "") : null);
        // "extend the timer 5 minutes": without "by", so the length has to be one and the rest a timer.
        When("(extend|lengthen|prolong) (?<t>(the |my |that )?(.+ )?timer)( for| another)? (?<a>.+)", (m, _) => More(m.Groups["a"].Value, m.Groups["t"].Value, 1));
        // Without the word "timer" only while one runs. What rings now is not made shorter.
        When("(take|knock|shave) (?<a>.+?) off|(take|knock|shave) off (?<a>.+)", (m, _) =>
            Counting && Timers!.Rings.Up.Count == 0 && TimerWords.Amount(m.Groups["a"].Value) is { Length: { } by } ? Ask(TimerOp.Add, AnyTimer, -by) : null);
        When("how (much time|many minutes|long) do i( still)? have( left)?|how much time (do i have |have i got |is )?left", (_, _) => Counting ? new Instant([], InstantAct.TimersLeft) : null);
        When("(what's|what is|whats|how much is) (still )?(left|remaining) (on|in|of) (?<t>.+)", (m, _) => Target(m.Groups["t"].Value) is { } pick ? new Instant([], InstantAct.TimersLeft, pick) : null);
        // An alarm for seven could be for the evening. Nobody is woken then. After midnight "tomorrow" may be this morning, so then it is asked.
        When("wake me( up)? (tomorrow|tomorrow at|at) (?<t>[a-z0-9: ]+?)(?<d> tomorrow)?", (m, now) =>
            now.Low.Contains("tomorrow") && clock.Now.Hour >= 5 && !DayPart().IsMatch(m.Groups["t"].Value) && At($"tomorrow at {m.Groups["t"].Value} am") is { Hour: >= 5 and <= 11 } at ? new Step.Remind(at, "Alarm") : null);
    }

    /// <summary>A timer is there, and not only reminders.</summary>
    private bool Counting => Timers?.All.Any(t => !t.Reminder) == true;

    private void MoreSound()
    {
        const string sound = "(the |my )?(volume|sound|audio)( level)?", music = "(the |my )?music";
        When($"(set |put |turn )?{sound} (up |down )?(to |at )?half( way)?|half volume", new Step.Volume(50));
        When($"turn {music} up( a bit| a little| a little bit| some)?|turn up {music}( a bit| a little)?", new Step.Volume(null, VolumeMove.Up));
        When($"turn {music} down( a bit| a little| a little bit| some)?|turn down {music}( a bit| a little)?", new Step.Volume(null, VolumeMove.Down));
        When($"turn {music} (up|down) to {N}|turn (up|down) {music} to {N}", (m, _) => Percent(m.Groups["n"].Value) is { } n ? new Step.Volume(n) : null);
        // "It" is the sound, as in "turn it down", unless the talk was just about how bright the screen is, or of a timer or the heating.
        When($"turn it (up|down) to {N}", (m, _) => Percent(m.Groups["n"].Value) is { } n && !(recent.All.LastOrDefault() is { } last && clock.Now - last.At < TimerMemory && NoSound().IsMatch(last.Request)) && !TimerTalk ? new Step.Volume(n) : null);
    }

    private void MorePlaces()
    {
        When("(open|open up|show me) (the |my )?documents", (_, _) => AppMatch.Find("documents", apps()) is null && Named("documents") is null ? new Step.Open("documents") : null);
        // "youtube cats": the site first and then what to look for, as people type it.
        When("(youtube|you tube|wikipedia) .+", (_, now) => SiteFirst().Match(now.Text) is { Success: true } m && m.Groups["q"].Value is var q && !NoQuery().IsMatch(q) && !Second().IsMatch(q) && !Elsewhere().IsMatch(q) && !Pointing().IsMatch(q)
            && AppMatch.Find(now.Low, apps()) is null && Named(now.Low) is null ? new Step.Web(m.Groups["s"].Value.StartsWith('w') || m.Groups["s"].Value.StartsWith('W') ? "wikipedia" : "youtube", q) : null);
    }

    [GeneratedRegex(@"\b(am|pm|a m|p m|noon|midday|midnight|morning|afternoon|evening|night|tonight)\b")] private static partial Regex DayPart();
    [GeneratedRegex(@"\b(bright\w*|dim\w*|dark\w*|light\w*|screen|display|monitor|zoom|heat\w*|thermostat|temperature|font|speed|timer)\b", RegexOptions.IgnoreCase)] private static partial Regex NoSound();
    [GeneratedRegex(@"^(?<s>youtube|you tube|wikipedia) (?<q>.+)$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)] private static partial Regex SiteFirst();
    /// <summary>What is said of the site, or done with it: "youtube is down", "youtube music", "youtube full screen".</summary>
    [GeneratedRegex(@"^(is|isn't|are|was|has|hasn't|does|doesn't|did|didn't|do|will|won't|can|can't|keeps?|says?|not|no|for|on|in|off|or|and|to|at|from|won|sounds?|looks?|wants?|needs?|stopped|again|instead|please|link|page|site|website|tab|window|app|music|studio|tv|kids|premium|shorts|settings|history|account|playlists?|subscriptions?|channel|notifications?|volume|full ?screen|mode|home|homepage|login|sign|log|play|pause|open|close|search|new|url|downloader|download)\b|\b(tab|window|app|page|website|full ?screen)$", RegexOptions.IgnoreCase)] private static partial Regex NoQuery();
}
