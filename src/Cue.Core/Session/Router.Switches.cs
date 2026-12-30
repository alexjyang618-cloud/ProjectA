using System.Text.RegularExpressions;
using Cue.Core.Pc;

namespace Cue.Core.Session;

/// <summary>Switches of Windows, the sound output, the battery, and what ends the session: the plain words for them.</summary>
public sealed partial class Router
{
    private static Step.System Sys(SystemKind kind, bool? on = null, string name = "") => new(new SystemWord(kind, on, name).ToString());

    /// <summary>No program is in front. Not when that is not known yet.</summary>
    private static bool OnDesktop(Now now) => now.Screen is { } s && (s.Handle == 0 || Language.Surface.Explorer(s));

    private void Switches()
    {
        foreach (var (kind, name, bare) in new[]
        {
            (SystemKind.Wifi, "(the |my )?(wi-?fi|wi fi|wireless|wlan)( connection)?", ""),
            (SystemKind.Bluetooth, "(the |my )?(bluetooth|blue tooth)", ""),
            // "Night mode" can be the dark mode too, so that one is not here.
            (SystemKind.NightLight, "(the |my )?(night ?light|blue light filter)", "night ?light"),
            (SystemKind.Airplane, "(the |my )?(air ?plane|aeroplane|flight|plane) mode", "(air ?plane|aeroplane|flight) mode|(go into|enter) (air ?plane|flight) mode"),
            (SystemKind.DoNotDisturb, "(the |my )?(do not disturb|don't disturb|dnd|focus assist)( mode)?", "do not disturb|don't disturb|dnd"),
        })
        {
            When($"(turn|switch|put) on {name}( again)?|(turn|switch|put) {name} (back )?on( again)?|(enable|activate) {name}|{name} on" + (bare.Length > 0 ? "|" + bare : ""), Sys(kind, true));
            When($"(turn|switch) off {name}( again)?|(turn|switch) {name} (back )?off( again)?|(disable|deactivate) {name}|{name} off" + (kind == SystemKind.Airplane ? $"|(leave|exit) {name}" : ""), Sys(kind, false));
            When($"is {name} (still |turned |switched )?(on|off|enabled|disabled|active)|(do i have|have i got) {name} (turned |switched )?(on|off)" + (kind == SystemKind.Airplane ? $"|am i in {name}" : ""), Sys(kind));
            // Asked in a roundabout way. "Is it possible to turn it off" and "why is it off" are other questions.
            When($"(is it possible|could it be|is it possibly) (that )?{name} is (still |turned |switched |currently )?(on|off)|is {name} (currently )?(on or off|off or on)|((check|tell me|see|find out|do you know) )(if|whether) {name} is (still |turned |switched |currently )?(on|off)( or (on|off|not))?", Sys(kind));
        }

        When("(which|what) (are my |are the |are )?(sound |audio )?outputs?( devices?)?( are there| do i have| have i got| are available| can i (use|choose|pick)| is (on|active|in use|selected))?|(list|show)( me)? (the |my |all )*(sound |audio )?output(s| devices)"
            + "|what('s| is) (my|the) (sound|audio) output( device)?|where('s| is| does) (the |my )?(sound|audio|music) (coming|come|playing) (out of|from)|(which|what) (speakers?|headphones) am i using", Sys(SystemKind.Output));
        const string sound = "(the |my )?(sound|audio|music)( output| device)?|(the |my )?output( device)?";
        When($"(?<clear>(switch|change|set|move|put|send|route) ({sound})( back| over)? (to|through|on|over)|play (the )?(sound|audio) (through|on|over|from)|(sound|audio)( output)? (to|through|on|over)) (?<o>.+)|(switch|change|go)( back| over)? to (?<o>.+)|use (?<o>.+)|play (it |this |that |everything |music |the music )?(through|on|over) (?<o>.+)", (m, now) =>
        {
            var name = AsWell().Replace(m.Groups["o"].Value, "");
            if (!SoundDevice().IsMatch(name) && !(m.Groups["clear"].Success && ScreenDevice().IsMatch(name))) return null;
            // A program of that name is meant by "switch to Bose Music".
            if (!m.Groups["clear"].Success && (now.Screen is { } s && AppMatch.Window(name, s.Windows, false) is not null || AppMatch.Find(name, apps()) is not null)) return null;
            return Sys(SystemKind.Output, null, Bare(name));
        });

        const string box = "(the |my |this )?(computer|pc|laptop|notebook|machine)", all = "(the |my |this )?(computer|pc|laptop|notebook|machine|system|windows)";
        When($"(what('s| is) |how('s| is) |check |tell me |show me )?(my |the )?battery( life| level| status| percentage| percent| charge)?( at| doing| like)?|how much (battery|charge)( life| power)?( is| do i have| have i got| does {box} have)?( left| remaining)?( on {box}| in {box})?"
            + $"|how full is (my |the )?battery|how long (will|does) (my |the )?battery last|is (it|(my |the )?battery|{box}) (still )?(charging|plugged in|charged)|am i (still )?(charging|plugged in)", Sys(SystemKind.Battery));

        // Safety asks before each of these. "Shut down at eleven" or "restart Spotify" is something else.
        When($"(restart|reboot)( {all})?", Sys(SystemKind.Restart));
        When($"(shut ?down|power (off|down))( {all})?|(shut|power) {box} (down|off)|(turn|switch) off {box}|(turn|switch) {box} off", Sys(SystemKind.ShutDown));
        When($"hibernate( {all})?|put {box} (in|into) hibernation|go into hibernation", Sys(SystemKind.Hibernate));
        When($"(sign|log) (me )?(out|off) (of|from) ({all}|my windows account)", Sys(SystemKind.SignOut));
        // On a web page or in a program "sign out" is a button there.
        When("(sign|log) (me )?(out|off)", (_, now) => OnDesktop(now) ? Sys(SystemKind.SignOut) : null);
        When($"(cancel|abort|stop|call off) (the |that |this )?(shut ?down|shutting down|restart|restarting|reboot|sign ?out|signing out)|call (the |that )?(shut ?down|restart) off|(don't|do not) (shut ?down|restart|reboot|sign (me )?out|turn off)( {all})?|(don't|do not) (turn|shut) {box} (off|down)|keep {box} (on|running)", Sys(SystemKind.CallOff));

        // "Your" is Cue's. Speech recognition writes the name as it sounds.
        const string mine = "(cue('?s)?|queue('?s)?|q('?s)?|your)( own| app)?", pages = "(settings|preferences|options)";
        When($"(open|open up|show|show me|go to|bring up|pull up) (the )?{mine} {pages}|(open|open up|show|show me|go to|bring up|pull up) (the )?{pages} (of|for|in) (cue|queue|q)|your {pages}", Sys(SystemKind.CueSettings));
        When("(open|open up|show|show me|go to|bring up|pull up) (the |my )?(windows|windows'|system|laptop) settings", new Step.Open("settings:home"));
        // In front of a program it may be the program's own, and Claude sees that. On the desktop there is only one.
        When("(open|open up) (the |my )?settings", (_, now) => OnDesktop(now) ? new Step.Open("settings:home") : null);
    }

    [GeneratedRegex(@"^(?!.*\b(settings?|app|window|tab|volume|and|for|in|at)\b)((.* )?(speakers?|head ?phones?|head ?sets?|earphones?|ear ?buds|sound ?bar)|(.* )?(jabra|air ?pods|bose|sennheiser|jbl)( .*)?)$")] private static partial Regex SoundDevice();
    /// <summary>Only where the sound was named: "switch to the monitor" is about the picture.</summary>
    [GeneratedRegex(@"^(the |my )?(\w+ )?(tv|television|monitor|screen|display|hdmi|beats|sonos)$")] private static partial Regex ScreenDevice();
    [GeneratedRegex(@" (instead|again)$")] private static partial Regex AsWell();
}
