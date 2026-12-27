namespace Cue.Core.Voice;

/// <summary>
/// What Windows says about where a microphone or loudspeaker is. A Bluetooth headset has to be known as one: while its microphone is
/// open, Windows plays everything in it as a phone call.
/// </summary>
/// <param name="Bus">The bus of its driver, such as "USB" or "BTHENUM".</param>
/// <param name="Adapter">The name of its driver's device, such as "Realtek(R) Audio".</param>
/// <param name="Container">The thing it is a part of. All that is built into the PC has the same one.</param>
public sealed record MicLabels(string Bus = "", string Adapter = "", Guid? Container = null)
{
    private static readonly Guid ThisPc = new("00000000-0000-0000-ffff-ffffffffffff");

    /// <summary>
    /// The bus alone does not tell. Where Intel's sound chip talks to the headset by itself, AirPods stand on the bus INTELAUDIO, as the
    /// laptop's own microphone does (seen on the owner's). The driver has Bluetooth in its name then.
    /// </summary>
    public bool Bluetooth => Bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) || Adapter.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase);

    /// <summary>Surely a part of this PC. What cannot be read counts as not built in.</summary>
    public bool BuiltIn => Container == ThisPc && !Bluetooth;

    /// <summary>For the log.</summary>
    public string Place => $"{(Bluetooth ? "Bluetooth" : BuiltIn ? "built in" : "not built in")}, bus {(Bus.Length > 0 ? Bus : "unknown")}";
}
