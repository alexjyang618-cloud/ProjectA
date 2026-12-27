// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Diagnostics;
using Cue.Core;
using Cue.Core.Voice;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using System.Runtime.CompilerServices;

namespace Cue.App.Voice;

/// <summary>A microphone as the settings window lists it. The Id goes into Settings.Microphone; null there follows Windows.</summary>
public sealed record MicDevice(string Id, string Name, bool IsDefault);

/// <summary>What <see cref="Ears"/> needs of a microphone. The checks have one that plays a recording.</summary>
internal interface IMic : IDisposable
{
    string? Problem { get; }
    event Action? Changed;
    void Start(Action<ReadOnlySpan<float>> hear, Action<string> failed);
    void Stop();
    void Refresh();
    /// <summary>For kept takes: which one it is, and how its last opening went.</summary>
    MicFacts Facts => new();
}

/// <summary>
/// The microphone through WASAPI, shared with other programs, on one thread that does nothing else. Sound comes in the
/// device's own format and leaves as 16 kHz mono. A device that disappears or changes in the middle of a take is replaced
/// by the new one, and the take goes on.
/// </summary>
/// <remarks>
/// Opening a device takes 10 to 40 ms on most PCs, but 100 to 300 ms where the maker's sound effects load each time, or
/// after a while without use. So every opening is measured, and a device that was slow once stays prepared between takes:
/// opened, but not recording (<see cref="MicPace"/>). Only one that is built into the PC, and never when Windows lists the
/// prepared device as in use, which would keep the microphone sign lit. A Bluetooth headset loses its good sound for music
/// while its microphone is open, so Cue opens that one only to record.
/// </remarks>
internal sealed class Mic : IMic
{
    private readonly Func<string?> chosen;
    private readonly Func<string> mode;
    private readonly AutoResetEvent command = new(false), sound = new(false);
    private readonly Thread thread;
    private readonly Lock gate = new();
    private volatile bool disposed;
    private Take? wanted;                   // under the gate

    /// <summary>One request to record.</summary>
    private sealed record Take(Action<ReadOnlySpan<float>> Hear, Action<string> Failed);

    // Only the microphone thread touches these.
    private MMDeviceEnumerator? devices;
    private MMDeviceNotificationClient? notices;
    private AudioClient? client;
    private AudioCaptureClient? capture;
    private Resampler? resampler;
    private SampleKind kind;
    private int channels, frameBytes;
    private float[] mono = new float[4800];
    private readonly List<float> ready = new(4800);
    private readonly MicPace pace = new();
    private bool bluetooth, looked, warm, rested;
    private bool unsure;                    // kept open after a take, and not yet known how Windows shows that
    private string said = "";               // the way of listening that the log knows of
    private volatile string? openId, refused;       // refused: a mode this device does not have
    private string? namedId;
    private volatile bool changed;
    private bool running;                   // this one records right now
    /// <summary>How many microphones of this program record right now: the one for requests, and the level meter of the settings.</summary>
    private static int recording;

    /// <summary>Why recording does not work now, as a sentence for the owner, or null.</summary>
    public string? Problem { get; private set; }
    public MicFacts Facts { get => facts; private set => facts = value; }
    private volatile MicFacts facts = new();
    /// <summary><see cref="Problem"/> changed. On the microphone thread.</summary>
    public event Action? Changed;

    /// <param name="chosen">Settings.Microphone: a device id, or null for the Windows default.</param>
    /// <param name="mode">Settings.MicMode.</param>
    public Mic(Func<string?> chosen, Func<string>? mode = null)
    {
        (this.chosen, this.mode) = (chosen, mode ?? (() => "default"));
        thread = new Thread(Loop) { IsBackground = true, Name = "Cue microphone", Priority = ThreadPriority.Highest };
        thread.Start();
    }

    /// <summary>
    /// Records from now on and hands over 16 kHz mono sound, on the microphone thread. Returns at once. 'failed' is called
    /// with a sentence for the owner when there is no sound to be had.
    /// </summary>
    public void Start(Action<ReadOnlySpan<float>> hear, Action<string> failed)
    {
        lock (gate) wanted = new Take(hear, failed);
        command.Set();
    }

    public void Stop()
    {
        lock (gate) wanted = null;
        command.Set();
    }

    /// <summary>Looks at the device again: the settings changed, or the owner says it is plugged in now.</summary>
    public void Refresh()
    {
        refused = null;
        changed = true;
        command.Set();
    }

    /// <summary>This device would not open in that mode, so the usual one is in its place.</summary>
    internal bool Refuses(string mode) => refused == mode;

    private Take? Wanted { get { lock (gate) return wanted; } }

    // ---- the thread -----------------------------------------------------------------------------------------------

    private void Loop()
    {
        while (!disposed)
        {
            try
            {
                if (Wanted is { } take) { Record(take); continue; }
                // Back to the top after it: a key press that came meanwhile has used up the signal that the wait below needs.
                if (changed || !looked) { changed = false; Prepare(); continue; }
                if (unsure)
                {
                    if (command.WaitOne(700)) continue;     // time for Windows to write down that recording stopped
                    // Windows keeps one entry for the whole program, and Cue's own level meter records too: no telling until it is off.
                    if (Volatile.Read(ref recording) > 0) continue;
                    unsure = false;
                    // Opened anew and not recorded from, a device is usually not listed. Prepare finds out.
                    if (client is not null && WindowsSaysInUse()) { Prepare(); continue; }
                }
                // With a problem it looks again every few seconds: the owner may just have allowed the microphone.
                if (command.WaitOne(Problem is null ? 60_000 : 3000)) continue;
                if (Problem is not null) looked = false;
                // Some devices are quick at start and slow once they had a rest: measured once more, before the owner notices.
                else if (!rested && client is null && !bluetooth) (rested, looked) = (true, false);
            }
            catch (Exception e)
            {
                Log.Error("mic", e);
                Close();
                command.WaitOne(1000);
            }
        }
        Close();
        try { notices?.Dispose(); devices?.Dispose(); } catch (Exception e) { Log.Error("mic", e); }
    }

    /// <summary>
    /// Opens the device without recording: finds problems before the owner does, and measures how long it takes. Not a Bluetooth
    /// headset: its music would sound like a phone call for that moment, and its microphone is slow every time.
    /// </summary>
    private void Prepare()
    {
        looked = true;
        if (Problem == BlockedText && BlockedByWindows()) return;       // still blocked: no need to knock
        Close();
        if (OnlyHeadset()) { Report(BlockedByWindows() ? BlockedText : null); return; }
        var clock = Stopwatch.StartNew();
        if (Open() is { } why) { Report(why); return; }
        // The first opening of all also loads the sound system; what counts is how long the next one takes.
        if (!warm && clock.ElapsedMilliseconds > MicPace.SlowMs)
        {
            Close();
            clock.Restart();
            if (Open() is { } again) { Report(again); return; }
        }
        warm = true;
        pace.Opened(clock.ElapsedMilliseconds);
        Log.Info("mic", $"opens in {clock.ElapsedMilliseconds} ms{(pace.Keep ? ", stays prepared" : "")}");
        Report(null);
        if (pace.Keep)
        {
            command.WaitOne(700);           // time for Windows to write down who uses the microphone
            if (Wanted is not null) return;
            // The level meter in the settings is recording: what Windows says now is about that. Asked again when it is off.
            if (Volatile.Read(ref recording) > 0) { unsure = true; return; }
            if (!WindowsSaysInUse()) return;
            Log.Info("mic", "is not kept prepared: Windows would show it as in use");
            pace.ListedInUse();
        }
        Close();
    }

    /// <summary>The microphone of the next take is a Bluetooth headset's. Looks, and opens nothing.</summary>
    private bool OnlyHeadset()
    {
        try
        {
            using var device = Find();
            if (device is null) return false;       // Open says what is wrong
            Meet(device);
            return bluetooth;
        }
        catch (Exception e) { Log.Error("mic", e); return false; }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Record(Take take)
    {
        var clock = Stopwatch.StartNew();
        var tries = 0;
        bool any = false, first = true;
        Facts = Facts with { OpenMs = null, FirstSoundMs = null };
        var silentSince = Environment.TickCount64;
        while (!disposed && ReferenceEquals(Wanted, take))
        {
            if (changed) { changed = false; Close(); }
            if (client is null)
            {
                var why = Open();
                if (why is not null && (++tries >= 3 || Problem is not null)) { Fail(take, why); return; }
                if (why is not null) { command.WaitOne(120); continue; }
            }
            try
            {
                resampler!.Reset();
                client!.Start();
                if (!running) { running = true; Interlocked.Increment(ref recording); }
                var opened = clock.ElapsedMilliseconds;
                // Only an opening without trouble says how quick the device is.
                if (first && tries == 0 && pace.Opened(opened)) Log.Info("mic", "was slow to open: stays prepared from now on");
                first = false;
                Report(null);
                silentSince = Environment.TickCount64;
                while (!disposed && !changed && ReferenceEquals(Wanted, take))
                {
                    sound.WaitOne(100);
                    if (Read(take)) { if (!any) Began(opened, clock.ElapsedMilliseconds); any = true; silentSince = Environment.TickCount64; tries = 0; }
                    // Some drivers stop sending without an error, for example after sleep. A headset takes a while to wake up.
                    else if (Environment.TickCount64 - silentSince > (bluetooth ? 3000 : 700)) throw new TimeoutException();
                }
            }
            catch (Exception e)
            {
                Log.Error("mic", e);
                Close();
                if (++tries >= 3) { Fail(take, Sentence(e)); return; }
                continue;
            }
            if (changed) continue;
            Rest();
        }
    }

    private void Began(long opened, long first)
    {
        Facts = Facts with { OpenMs = (int)opened, FirstSoundMs = (int)first };
        Log.Info("mic", $"open after {opened} ms, first sound after {first} ms");
    }

    private void Rest()
    {
        if (client is null) return;
        try
        {
            client.Stop();
            Stopped();
            client.Reset();
            if (pace.Keep || Wanted is not null) { unsure = true; return; }
        }
        catch (Exception e) { Log.Error("mic", e); }
        Close();
    }

    private void Stopped()
    {
        if (!running) return;
        running = false;
        Interlocked.Decrement(ref recording);
    }

    private void Fail(Take take, string why)
    {
        Close();
        looked = false;
        lock (gate) if (ReferenceEquals(wanted, take)) wanted = null;
        Report(why);
        take.Failed(why);
    }

    private void Report(string? why)
    {
        if (why == Problem) return;
        Problem = why;
        if (why is not null) Log.Info("mic", "does not work: " + why);
        Changed?.Invoke();
    }

    /// <summary>All sound that is waiting, to the take. False when there was none.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private unsafe bool Read(Take take)
    {
        var any = false;
        while (capture!.GetNextPacketSize() > 0)
        {
            var at = capture.GetBuffer(out var frames, out var flags);
            try
            {
                if (frames == 0) break;
                any = true;
                if (mono.Length < frames) mono = new float[frames];
                if ((flags & AudioClientBufferFlags.Silent) != 0) mono.AsSpan(0, frames).Clear();
                else Sound.ToMono(new ReadOnlySpan<byte>((void*)at, frames * frameBytes), kind, channels, mono);
            }
            finally { capture.ReleaseBuffer(frames); }
            ready.Clear();
            resampler!.Add(mono.AsSpan(0, frames), ready);
            if (ready.Count > 0) take.Hear(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ready));
        }
        return any;
    }

    // ---- the device -----------------------------------------------------------------------------------------------

    /// <summary>Opens the device, ready to start. Null when that worked, else a sentence for the owner.</summary>
    private string? Open()
    {
        MMDevice? device = null;
        AudioClient? c = null;
        try
        {
            device = Find();
            if (device is null) return "No microphone was found. Plug one in, or turn it on in Windows Settings, System, Sound.";
            openId = device.ID;
            Meet(device);
            var wish = mode() is "speech" or "raw" ? mode() : "default";
            var use = wish == refused ? "default" : wish;
            WaveFormat format;
            SampleKind k;
            try { (c, format, k) = Begin(device, use); }
            catch (Exception e) when (use != "default")
            {
                // The device may not have this mode, or something else is wrong: then the usual way fails too and says what.
                Log.Info("mic", $"refuses the mode {use}: {e.GetType().Name} 0x{e.HResult:X8}");
                (c, format, k) = Begin(device, "default");
                (refused, use) = (use, "default");
            }
            var how = $"mode {use}{(use == wish ? "" : $" instead of {wish}")}, {format.SampleRate} Hz, {format.Channels} channels";
            if (how != said) Log.Info("mic", said = how);
            c.SetEventHandle(sound.SafeWaitHandle.DangerousGetHandle());
            capture = c.AudioCaptureClient;
            (kind, channels, frameBytes) = (k, format.Channels, format.BlockAlign);
            resampler = new Resampler(format.SampleRate);
            client = c;
            return null;
        }
        catch (Exception e)
        {
            Log.Error("mic", e);
            try { c?.Dispose(); } catch (Exception again) { Log.Error("mic", again); }
            (client, capture) = (null, null);
            if (e is ObjectDisposedException or InvalidCastException) Forget();
            return Sentence(e);
        }
        finally { try { device?.Dispose(); } catch (Exception e) { Log.Error("mic", e); } }
    }

    /// <summary>What there is to know about the device that is used now. Only looked up for another one: this is in the way of the first word.</summary>
    private void Meet(MMDevice device)
    {
        var id = device.ID;
        if (id == namedId) return;
        var labels = Labels(device);
        bluetooth = labels.Bluetooth;
        Facts = new(NameOf(device), bluetooth);
        pace.Device(id, labels.BuiltIn);
        Log.Info("mic", $"is {Facts.Name}: {labels.Place}");
        namedId = id;
    }

    /// <summary>A client that listens in this mode. A client that refused something cannot be used again, so each try has its own.</summary>
    private static (AudioClient, WaveFormat, SampleKind) Begin(MMDevice device, string mode)
    {
        var c = device.CreateAudioClient();
        try
        {
            // Before the format is asked for: it can differ per mode.
            if (mode == "speech") c.SetClientProperties(AudioStreamCategory.Speech);
            else if (mode == "raw") c.SetClientProperties(AudioStreamCategory.Other, AudioClientStreamOptions.Raw);
            var format = c.MixFormat;
            const AudioClientStreamFlags events = AudioClientStreamFlags.EventCallback;
            if (KindOf(format) is { } k) c.Initialize(AudioClientShareMode.Shared, events, 2_000_000, 0, format, Guid.Empty);
            else
            {
                // A format Cue cannot read: Windows converts it.
                format = WaveFormat.CreateIeeeFloatWaveFormat(Sound.Rate, 1);
                k = SampleKind.Float32;
                c.Initialize(AudioClientShareMode.Shared, events | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality, 2_000_000, 0, format, Guid.Empty);
            }
            return (c, format, k);
        }
        catch
        {
            try { c.Dispose(); } catch (Exception e) { Log.Error("mic", e); }
            throw;
        }
    }

    private void Close()
    {
        var c = client;
        (client, capture, openId) = (null, null, null);
        Stopped();
        if (c is null) return;
        try { c.Stop(); } catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        try { c.Dispose(); } catch (Exception e) { Log.Error("mic", e); }
    }

    private void Forget()
    {
        try { notices?.Dispose(); devices?.Dispose(); } catch (Exception e) { Log.Error("mic", e); }
        (notices, devices) = (null, null);
    }

    private MMDevice? Find()
    {
        if (devices is null)
        {
            devices = new MMDeviceEnumerator();
            // These come on a thread of the sound system that must not wait or call back into it: only flags are set.
            notices = devices.CreateNotificationClient(false);
            notices.DefaultDeviceChanged += (_, e) => { if (e.Flow == DataFlow.Capture && e.Role == Role.Console && string.IsNullOrEmpty(chosen())) Refresh(); };
            notices.DeviceStateChanged += (_, e) => { if (e.DeviceId == openId || Problem is not null || e.DeviceId == chosen()) Refresh(); };
        }
        if (chosen() is { Length: > 0 } id)
        {
            try
            {
                var d = devices.GetDevice(id);
                if (d.State == DeviceState.Active) return d;
                d.Dispose();
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ArgumentException) { Log.Error("mic", e); }
            // The chosen one is unplugged. Then it goes as if none was chosen: any microphone is better than none.
        }
        if (!devices.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Console, out var found) || found is null) return null;
        if (!IsBluetooth(found)) return found;
        // Listening through a Bluetooth headset takes a second or two to begin, which swallows the first words, and turns
        // the music in it into a phone call. The laptop's own microphone does neither. Who wants the headset can choose it.
        if (OwnMicrophone(devices) is not { } own) return found;
        found.Dispose();
        return own;
    }

    private static MMDevice? OwnMicrophone(MMDeviceEnumerator devices)
    {
        MMDevice? best = null;
        using var all = devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
        foreach (var d in all)
        {
            // Of several, the one that is built in: a webcam may point elsewhere.
            if (IsMicrophone(d) && Labels(d) is { Bluetooth: false } l && (best is null || l.BuiltIn && !Labels(best).BuiltIn)) { best?.Dispose(); best = d; }
            else d.Dispose();
        }
        return best;
    }

    private static readonly PropertyKey FormFactor = new(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);

    /// <summary>And not a line input or what the PC itself plays ("Stereo Mix").</summary>
    private static bool IsMicrophone(MMDevice device)
    {
        const uint microphone = 4;
        try { return device.Properties.TryGetValue<object>(FormFactor, out var form) && Convert.ToUInt32(form) == microphone && !device.FriendlyName.Contains("Mix", StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) { Log.Error("mic", e); return false; }
    }

    /// <summary>
    /// The bus, the name of the driver's device, and the container. The second is not the documented name of the adapter
    /// (PKEY_DeviceInterface_FriendlyName): for a headset that one can be the owner's name for it, which says nothing of Bluetooth.
    /// </summary>
    private static readonly PropertyKey Enumerator = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24),
        Adapter = new(new Guid("b3f8fa53-0004-438e-9003-51a46e139bfc"), 6), Container = new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

    private static string NameOf(MMDevice device)
    {
        try { return device.FriendlyName; }
        catch (Exception e) { Log.Error("mic", e); return ""; }
    }

    internal static bool IsBluetooth(MMDevice device) => Labels(device).Bluetooth;

    private static MicLabels Labels(MMDevice device) =>
        new(Label<string>(device, Enumerator) ?? "", Label<string>(device, Adapter) ?? "", Label<object>(device, Container) as Guid?);

    private static T? Label<T>(MMDevice device, PropertyKey key) where T : class
    {
        try { return device.Properties.TryGetValue<object>(key, out var value) ? value as T : null; }
        catch (Exception e) { Log.Error("mic", e); return null; }
    }

    private static readonly Guid FloatFormat = new("00000003-0000-0010-8000-00aa00389b71"), PcmFormat = new("00000001-0000-0010-8000-00aa00389b71");

    private static SampleKind? KindOf(WaveFormat f)
    {
        var encoding = f is WaveFormatExtensible x ? x.SubFormat == FloatFormat ? WaveFormatEncoding.IeeeFloat : x.SubFormat == PcmFormat ? WaveFormatEncoding.Pcm : f.Encoding : f.Encoding;
        return (encoding, f.BitsPerSample) switch
        {
            (WaveFormatEncoding.IeeeFloat, 32) => SampleKind.Float32,
            (WaveFormatEncoding.Pcm, 16) => SampleKind.Int16,
            (WaveFormatEncoding.Pcm, 24) => SampleKind.Int24,
            (WaveFormatEncoding.Pcm, 32) => SampleKind.Int32,
            _ => null,
        };
    }

    // ---- what went wrong -------------------------------------------------------------------------------------------

    public const string BlockedText = "Windows is blocking the microphone. In Windows Settings, Privacy & security, Microphone, turn on \"Microphone access\" and \"Let desktop apps access your microphone\".";
    public const string MutedText = "The microphone gives no sound at all. It may be muted: press the microphone key on the keyboard, or look in Windows Settings, System, Sound.";

    private static string Sentence(Exception e) => e.HResult switch
    {
        unchecked((int)0x80070005) => BlockedText,
        _ when BlockedByWindows() => BlockedText,
        AudioClientErrorCode.DeviceInUse => "Another app keeps the microphone for itself. Close that app and try again.",
        AudioClientErrorCode.ServiceNotRunning => "The sound system of Windows is not running. Restart the PC.",
        AudioClientErrorCode.DeviceInvalidated or AudioClientErrorCode.EndpointCreateFailed or AudioClientErrorCode.ResourcesInvalidated => "The microphone is gone. Plug it in again, or choose another one in Cue's settings.",
        _ => "The microphone could not be opened. Choose another one in Cue's settings, or restart the PC.",
    };

    private const string Consent = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    /// <summary>The privacy switches of Windows: for the whole PC, for this account, and for desktop apps.</summary>
    public static bool BlockedByWindows()
    {
        try
        {
            foreach (var (root, path) in new[] { (Registry.LocalMachine, Consent), (Registry.CurrentUser, Consent), (Registry.CurrentUser, Consent + @"\NonPackaged") })
            {
                using var key = root.OpenSubKey(path);
                if (key?.GetValue("Value") is string s && s.Equals("Deny", StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Error("mic", e); }
        return false;
    }

    /// <summary>
    /// Windows writes down when each program began and stopped using the microphone; "stopped: 0" means now. That is what
    /// its microphone sign shows. No entry: never used. When it cannot be read the answer is yes, to be on the safe side.
    /// </summary>
    private static bool WindowsSaysInUse()
    {
        try
        {
            var path = Consent + @"\NonPackaged\" + (Environment.ProcessPath ?? "").Replace('\\', '#');
            using var key = Registry.CurrentUser.OpenSubKey(path);
            return key is not null && key.GetValue("LastUsedTimeStop") is not (long and not 0);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Error("mic", e); return true; }
    }

    /// <summary>The microphones that are plugged in and on. Takes a moment: not on the UI thread.</summary>
    public static IReadOnlyList<MicDevice> List()
    {
        var list = new List<MicDevice>();
        try
        {
            using var all = new MMDeviceEnumerator();
            string? first = null;
            if (all.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Console, out var d)) using (d) first = d.ID;
            using var found = all.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
            foreach (var m in found) using (m) list.Add(new MicDevice(m.ID, m.FriendlyName, m.ID == first));
        }
        catch (Exception e) { Log.Error("mic", e); }
        return list;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lock (gate) wanted = null;
        command.Set();
        if (Thread.CurrentThread != thread) thread.Join(1500);
    }
}
