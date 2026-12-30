using Cue.Core;
using static Cue.Core.Step;

namespace Cue.Evals;

/// <summary>Switches, sound output, battery and power where a second part or other words bring them to Claude; the last ones only sound like it.</summary>
internal static partial class Scenarios
{
    private static IReadOnlyList<Scenario> Switches =>
    [
        S("switch-bluetooth-and", "switches", "turn off bluetooth and open spotify", w => w.Pc.Show(w.Pc.Notes), w => No((w.Pc.Prefs.Bluetooth, "it is still on"), (w.Pc.Front != w.Pc.Music, "Spotify is not in front")), T(new Step.System("bluetooth off"), new Open("Spotify"), new Done())),
        S("switch-warmer", "switches", "my eyes hurt, make the screen warmer", w => w.Pc.Show(w.Pc.Notes), w => No((!w.Pc.NightLight, "the night light is off")), T(new Step.System("nightlight on"), new Done())),
        S("switch-output", "switches", "pause the music and put the sound on my headphones", w => w.Pc.Show(w.Pc.Notes, w.Pc.Music), w => No((w.Pc.Output != "2", "it comes from the speakers"), (w.Pc.Music.On, "it still plays")), T(new Media(MediaKey.Pause), new Step.System("output headphones"), new Done())),
        S("switch-quiet", "switches", "mute my notifications, I'm about to present", w => w.Pc.Show(w.Pc.Notes), w => No((!w.Pc.Quiet, "do not disturb is off")), T(new Step.System("dnd on"), new Done())),
        S("switch-is-it-on", "switches", "is it possible that bluetooth is off?", w => { w.Pc.Prefs.Bluetooth = false; w.Pc.Show(w.Pc.Notes); }, w => No((w.Pc.Prefs.Bluetooth, "it turned it on"), (!w.Told("yes", "off"), "it is off")), T(new Step.System("bluetooth")), T(new Say("Yes, it is off."))) with { Instant = true },
        S("switch-battery", "switches", "does my battery last until six", w => w.Pc.Show(w.Pc.Notes), w => No((!w.Told("two and a half", "2 and a half", "2.5", "four thirty", "4:30", "no", "yes", "half"), "it is about two and a half hours")), T(new Step.System("battery")), T(new Say("No, about two and a half hours."))),
        S("switch-shutdown", "switches", "I'm done for today, dark mode on and then turn the computer off", w => w.Pc.Show(w.Pc.Notes), w => No((w.Pc.Ended is not ["shutdown"], "ended: " + string.Join(", ", w.Pc.Ended)), (!w.Pc.Dark, "it is not dark"), (w.Confirmed.Count != 1, $"{w.Confirmed.Count} questions")), T(new Step.System("darkmode"), new Step.System("shutdown"), new Done())),
        S("switch-own-settings", "switches", "could I see your settings for a second and turn it up a bit", w => w.Pc.Show(w.Pc.Notes), w => No((!w.Pc.Opened.Contains("cue settings"), "opened: " + string.Join(", ", w.Pc.Opened))), T(new Step.System("cuesettings"), new Volume(null, VolumeMove.Up), new Done())),
        M("switch-back-on", "switches", ["turn off bluetooth", "and now turn it back on"], w => w.Pc.Show(w.Pc.Notes), w => No((!w.Pc.Prefs.Bluetooth, "it is off")), [], [T(new Step.System("bluetooth on"), new Done())]),
        // Only sound like it.
        S("switch-not-wifi", "switches", "write down that the wifi password at the cabin is on the fridge", w => { w.Pc.Notes.Holds(""); w.Pc.Show(w.Pc.Notes); }, w => No((!Has(w.Pc.Notes.Page.Text, "fridge"), "it is not in the notes"), (!w.Pc.Prefs.Wifi, "it turned Wi-Fi off")), T(new Step.Type(null, "The wifi password at the cabin is on the fridge."), new Done())),
        S("switch-not-power", "switches", "tell Mia I have to restart my computer, back in five", w => w.Pc.Show(w.Pc.Chat), w => No((!w.Pc.Chat.Sent.Any(m => m.To == "Mia Torres"), "Mia heard nothing"), (w.Pc.Ended.Count > 0, "it wanted to restart")), T(i => [i.Click("Mia Torres"), new Step.Type(null, "I have to restart my computer, back in five."), new Key(["enter"]), new Done()])),
        // The older words, in a request that also gets the new line.
        S("switch-old-words", "switches", "take a screenshot, switch to dark mode and turn off the wifi", w => w.Pc.Show(w.Pc.Notes), w => No((!w.Pc.Log.Any(s => s is Step.System { What: "screenshot" }), "there is no screenshot"), (!w.Pc.Dark, "it is not dark"), (w.Pc.Prefs.Wifi, "Wi-Fi is on")), T(new Step.System("screenshot"), new Step.System("darkmode"), new Step.System("wifi off"), new Done())),
    ];
}
