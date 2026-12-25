using System.Text.RegularExpressions;

namespace Cue.Core.Pc;

public enum SystemKind { Wifi, Bluetooth, Airplane, NightLight, DoNotDisturb, Output, Battery, Restart, ShutDown, SignOut, Hibernate, CallOff, CueSettings }

/// <summary>
/// The words after "system" that are more than one fixed act: switches with on, off or neither (then the step tells how it is), the sound
/// output with a name, and what ends the session. <see cref="ToString"/> is the one spelling that travels in Step.System.
/// </summary>
public sealed partial record SystemWord(SystemKind Kind, bool? On = null, string Name = "")
{
    public const string CallOffShutdown = "cancelshutdown";
    private const int MostName = 80;

    /// <summary>Null: not one of these words. The older ones, such as "darkmode", are none.</summary>
    public static SystemWord? Parse(string? said)
    {
        if (said is null or { Length: > 200 }) return null;
        // The quick model now and then writes the kind of the argument too: "system kind: wifi off".
        var text = Kinds().Replace(said.Trim(), "").Trim().TrimEnd('.', '!');
        if (Output().Match(text) is { Success: true } o)
        {
            var name = string.Join(' ', o.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim('"', '“', '”', '\'', ' ', '.');
            return new(SystemKind.Output, null, name.Length > MostName ? name[..MostName] : name);
        }
        // The remark that taught it, written along with it: "wifi (is it on?)".
        var words = Words.Split(Remark().Replace(text, ""));
        bool? on = null;
        if (words.Count > 1 && words[^1] is "on" or "off") { on = words[^1] == "on"; words.RemoveAt(words.Count - 1); }
        SystemKind? kind = string.Concat(words) switch
        {
            "wifi" or "wireless" or "wlan" => SystemKind.Wifi,
            "bluetooth" => SystemKind.Bluetooth,
            "airplane" or "airplanemode" or "aeroplanemode" or "flightmode" => SystemKind.Airplane,
            "nightlight" => SystemKind.NightLight,
            "dnd" or "donotdisturb" or "dontdisturb" or "focusassist" => SystemKind.DoNotDisturb,
            "battery" => SystemKind.Battery,
            "restart" or "reboot" => SystemKind.Restart,
            "shutdown" or "poweroff" => SystemKind.ShutDown,
            "signout" or "logout" or "logoff" or "signoff" => SystemKind.SignOut,
            "hibernate" => SystemKind.Hibernate,
            CallOffShutdown or "cancelrestart" => SystemKind.CallOff,
            "cuesettings" => SystemKind.CueSettings,
            _ => null,
        };
        // "shutdown off" says nothing clear, and guessing there is out of the question.
        return kind is { } k && (on is null || Switches(k)) ? new(k, on) : null;
    }

    public override string ToString()
    {
        var word = Kind switch
        {
            SystemKind.Wifi => "wifi", SystemKind.Bluetooth => "bluetooth", SystemKind.Airplane => "airplane", SystemKind.NightLight => "nightlight", SystemKind.DoNotDisturb => "dnd", SystemKind.Output => "output",
            SystemKind.Battery => "battery", SystemKind.Restart => "restart", SystemKind.ShutDown => "shutdown", SystemKind.SignOut => "signout", SystemKind.Hibernate => "hibernate", SystemKind.CallOff => CallOffShutdown, _ => "cuesettings",
        };
        return On is { } on ? $"{word} {(on ? "on" : "off")}" : Name.Length > 0 ? $"{word} {Name}" : word;
    }

    /// <summary>Has an on and an off.</summary>
    public static bool Switches(SystemKind k) => k is SystemKind.Wifi or SystemKind.Bluetooth or SystemKind.Airplane or SystemKind.NightLight or SystemKind.DoNotDisturb;

    /// <summary>It only tells something, and changes nothing.</summary>
    public bool Asks => Kind == SystemKind.Battery || Switches(Kind) && On is null || Kind == SystemKind.Output && Name.Length == 0;

    /// <summary>What is open closes, or the PC goes off.</summary>
    public bool Ends => Kind is SystemKind.Restart or SystemKind.ShutDown or SystemKind.SignOut or SystemKind.Hibernate;

    /// <summary>
    /// Asked for in plain words, the sentence of this step is the last word, also when it did not work: nobody else can bring back a
    /// radio that is not there, and without Wi-Fi Claude cannot even be asked. A switch in Windows Settings that was not found is left to
    /// Claude, who sees the page.
    /// </summary>
    public bool Settles => Kind is not (SystemKind.Airplane or SystemKind.NightLight or SystemKind.DoNotDisturb);

    /// <summary>Its result says more than "done": the owner should read or hear that sentence.</summary>
    public bool Tells => Asks || Ends || Kind is SystemKind.CallOff;

    /// <summary>What Windows calls it.</summary>
    public string Title => Kind switch
    {
        SystemKind.Wifi => "Wi-Fi", SystemKind.Bluetooth => "Bluetooth", SystemKind.Airplane => "airplane mode", SystemKind.NightLight => "night light", SystemKind.DoNotDisturb => "do not disturb",
        SystemKind.Output => "the sound output", SystemKind.Battery => "the battery", _ => "the PC",
    };

    public string Doing => this switch
    {
        { On: { } on } => $"Turning {Title} {(on ? "on" : "off")}",
        { Asks: true } => $"Looking at {Title}",
        { Kind: SystemKind.Output } => "Switching the sound",
        { Kind: SystemKind.CueSettings } => "Opening Cue's settings",
        _ => "One moment",
    };

    /// <summary>How a switch stands: "Wi-Fi is on".</summary>
    /// <param name="already">It was like that before Cue touched it.</param>
    public string State(bool on, bool already = false)
    {
        var state = $"{Title} {(already ? "was" : "is")} {(on ? "on" : "off")}{(already ? " already" : "")}";
        // Whoever has just lost the internet should know that the way back needs none.
        return Kind == SystemKind.Wifi && On == false && !already ? state + ". “Wi-Fi on” brings it back, without internet too" : state;
    }

    [GeneratedRegex(@"\s*\([^()]*\)$")] private static partial Regex Remark();
    [GeneratedRegex(@"^kind\s*:\s*", RegexOptions.IgnoreCase)] private static partial Regex Kinds();
    [GeneratedRegex(@"^[""“]?(?:sound |audio )?outputs?\b[""”]?\s*:?\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex Output();
}
