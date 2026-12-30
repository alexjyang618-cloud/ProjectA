using System.Diagnostics;
using System.IO;
using Cue.Core;
using Cue.Core.Voice;
using Windows.Media.SpeechSynthesis;

namespace Cue.App.Voice;

/// <summary>A voice to choose in the settings. Id goes into Settings.Voice. Natural ones need the download.</summary>
public sealed record VoiceChoice(string Id, string Name, bool Natural);

/// <summary>
/// Speaks. The voices that come with Windows are always there and start at once. The natural voice is a download of 96 MB
/// and sounds much more like a person; while it is still loading, or if it fails, Windows speaks.
/// Settings.Voice: "" takes the natural voice when it is there and a Windows voice otherwise; "windows" the best Windows
/// voice; "natural:3" one of the ten natural speakers; anything else a Windows voice by id or name.
/// Never throws; silence is the fallback. Events come on worker threads.
/// </summary>
public sealed partial class Mouth : IVoiceOut, ISpeaks, IDisposable
{
    /// <summary>
    /// Four threads make a short sentence in 0.73 of the time that two took (measured). Two were better while ONNX Runtime's threads waited in
    /// a busy loop (<see cref="Native.Patient"/>).
    /// </summary>
    private static readonly int Threads = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);

    private readonly Func<Settings> settings;
    private readonly SpeechModels models;
    private readonly OtherSound? others;
    private readonly Lock gate = new();
    private readonly SemaphoreSlim windowsTurn = new(1, 1);
    private SpeechSynthesizer? windows;
    private NaturalVoice? natural;
    private Task loading = Task.CompletedTask;
    private Player? playing;
    private int turn, sounding;
    private bool failed;
    private volatile bool disposed;

    /// <summary>0 to 1, about 30 times a second while speaking.</summary>
    public event Action<double>? Level;
    /// <summary>True at the first sound of each line, false when the voice ends or is stopped and no other line can be heard.</summary>
    public event Action<bool>? Speaking;

    internal Mouth(Func<Settings> settings, SpeechModels models, OtherSound? others = null)
    {
        (this.settings, this.models, this.others) = (settings, models, others);
        models.Changed += OnModels;
        _ = Task.Run(async () =>
        {
            // The first sentence of all loads the voice of Windows: better now than when it counts.
            try { await WindowsSound("Ready.", settings()); } catch (Exception e) { Log.Error("voice", e); }
        });
        Reload();
    }

    /// <summary>The ten natural voices, by how they sound. The first of each kind is the default choice.</summary>
    private static readonly string[] Names = ["Clara", "Ivy", "Nora", "Ruby", "Elsa", "James", "Henry", "Leo", "Owen", "Arthur"];

    /// <summary>All voices, natural ones first (also when they still need the download).</summary>
    public static IReadOnlyList<VoiceChoice> Voices()
    {
        var list = Names.Select((n, i) => new VoiceChoice($"natural:{i + 1}", $"{n}, natural {(i < 5 ? "woman's" : "man's")} voice", true)).ToList();
        try
        {
            list.AddRange(SpeechSynthesizer.AllVoices.Where(v => v.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase)).Select(v => new VoiceChoice(v.Id, $"{v.DisplayName} ({v.Language})", false)));
        }
        catch (Exception e) { Log.Error("voice", e); }
        return list;
    }

    private void OnModels()
    {
        lock (gate) failed = false;
        Reload();
    }

    /// <summary>The settings changed: loads or unloads the natural voice. A finished download is noticed without this.</summary>
    public void Reload()
    {
        lock (gate)
        {
            if (disposed || !loading.IsCompleted) return;
            var want = !failed && Speaker(settings().Voice) is not null && models.VoiceInstalled;
            if (want == natural is not null) return;
            loading = Task.Run(() => Load(want));
            // The settings may have changed again meanwhile.
            loading.ContinueWith(_ => Reload(), TaskScheduler.Default);
        }
    }

    private void Load(bool want)
    {
        NaturalVoice? made = null, old;
        if (want)
        {
            // As for the ears: the native library ends the program over a damaged file, and this note tells the next start.
            var note = Path.Combine(models.VoiceFolder, "loading.txt");
            var clock = Stopwatch.StartNew();
            try
            {
                if (File.Exists(note) && (File.ReadAllText(note).Length >= 3 || !models.Verify(ModelKind.Voice))) { lock (gate) failed = true; return; }
                File.WriteAllText(note, (File.Exists(note) ? File.ReadAllText(note) : "") + "x");
                made = new NaturalVoice(models.VoiceFolder, Threads);
                made.Make("Hello there.", 0, 1);
                Log.Info("voice", $"natural voice ready after {clock.ElapsedMilliseconds} ms");
            }
            catch (Exception e) { Log.Error("voice", e); made?.Dispose(); made = null; }
            try { File.Delete(note); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("voice", e); }
        }
        lock (gate) { (old, natural) = (natural, disposed ? null : made); failed = want && made is null; }
        if (disposed) made?.Dispose();
        old?.Dispose();
    }

    /// <summary>The natural speaker (from 0) the settings ask for, or null when they ask for a Windows voice.</summary>
    private static int? Speaker(string voice)
    {
        if (voice.Length == 0 || voice.Equals("natural", StringComparison.OrdinalIgnoreCase)) return 0;
        return voice.StartsWith("natural:", StringComparison.OrdinalIgnoreCase) && int.TryParse(voice.AsSpan(8), out var n) ? Math.Clamp(n - 1, 0, NaturalVoice.Speakers - 1) : null;
    }

    public void Say(string text) => Say(text, null);

    /// <summary>With a voice id: a sample of that voice for the settings, whatever is chosen there now.</summary>
    public void Say(string text, string? voice)
    {
        if (disposed) return;
        string spoken;
        try { spoken = SpokenText.For(text); }
        catch (Exception e) { Log.Error("voice", e); spoken = text; }
        var mine = Hush();
        if (spoken.Length == 0) return;
        var s = settings();
        if (voice is not null) s = s with { Voice = voice };
        _ = Task.Run(() => Speak(spoken, s, mine));
    }

    public void Stop() => Hush();

    /// <summary>Silences what is being said and gives the number of the new turn. Older turns see it and end.</summary>
    private int Hush()
    {
        lock (gate)
        {
            playing?.Stop();
            playing = null;
            natural?.Stop();
            return ++turn;
        }
    }

    private bool Mine(int t) => !disposed && Volatile.Read(ref turn) == t;

    private async Task Speak(string text, Settings s, int mine)
    {
        try
        {
            var clock = Stopwatch.StartNew();
            NaturalVoice? voice;
            lock (gate) voice = natural;
            var speaker = Speaker(s.Voice);
            if (voice is not null && speaker is { } n && SpeakNaturally(voice, text, n, (float)s.VoiceSpeed, mine, clock)) return;
            await SpeakWindows(text, s, mine, clock);
        }
        catch (Exception e) { Log.Error("voice", e); }
    }

    /// <summary>False when not a sound came out, so that Windows can say it.</summary>
    private bool SpeakNaturally(NaturalVoice voice, string text, int speaker, float speed, int mine, Stopwatch clock)
    {
        Player? player = null;
        try
        {
            player = Open(voice.Rate, mine);
            if (player is null) return true;
            var first = true;
            foreach (var piece in SpokenText.Pieces(text))
            {
                if (!Mine(mine)) return true;
                var sound = voice.Make(piece, speaker, speed);
                if (!Mine(mine)) return true;
                if (sound.Length == 0) { if (first) return false; continue; }
                if (first) Log.Info("voice", $"natural, first sound made in {clock.ElapsedMilliseconds} ms");
                player.Add(Wav.Trim(sound, voice.Rate, first ? 5 : 40, 160));
                first = false;
            }
            return true;
        }
        catch (Exception e) { Log.Error("voice", e); return false; }
        finally { player?.Complete(); }
    }

    private async Task SpeakWindows(string text, Settings s, int mine, Stopwatch clock)
    {
        Player? player = null;
        try
        {
            var first = true;
            foreach (var piece in SpokenText.Pieces(text, first: 120, most: 400))
            {
                var made = await WindowsSound(piece, s);
                if (made is not { } sound || !Mine(mine)) return;
                if (first)
                {
                    Log.Info("voice", $"Windows, first sound made in {clock.ElapsedMilliseconds} ms");
                    if ((player = Open(sound.Rate, mine)) is null) return;
                }
                player!.Add(Wav.Trim(sound.Samples, sound.Rate, first ? 5 : 40, 200));
                first = false;
            }
        }
        finally { player?.Complete(); }
    }

    private Player? Open(int rate, int mine)
    {
        lock (gate)
        {
            if (!Mine(mine)) return null;
            return playing = new Player(rate, level => { if (level == 0 || Mine(mine)) Tell(Level, level); }, Sounding);
        }
    }

    /// <summary>A new line can start before the old one has ended: silence is only told when both are over.</summary>
    private void Sounding(bool on)
    {
        lock (gate)
        {
            sounding += on ? 1 : -1;
            if (!on && sounding > 0) return;
        }
        if (others is not null) others.Speaking = on;
        Tell(Speaking, on);
    }

    private static void Tell<T>(Action<T>? what, T value) { try { what?.Invoke(value); } catch (Exception e) { Log.Error("voice", e); } }

    /// <summary>One piece from the voice of Windows, or null when there is no voice at all.</summary>
    internal async Task<(float[] Samples, int Rate)?> WindowsSound(string text, Settings s)
    {
        if (!await windowsTurn.WaitAsync(TimeSpan.FromSeconds(10))) return null;
        try
        {
            windows ??= new SpeechSynthesizer();
            if (Choose(s.Voice) is { } voice && windows.Voice?.Id != voice.Id) windows.Voice = voice;
            var o = windows.Options;
            o.SpeakingRate = Math.Clamp(s.VoiceSpeed, 0.5, 3);
            o.AppendedSilence = SpeechAppendedSilence.Min;
            using var stream = await windows.SynthesizeTextToStreamAsync(text).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            using var copy = new MemoryStream((int)Math.Min(stream.Size, 64_000_000));
            await stream.AsStreamForRead().CopyToAsync(copy);
            return Wav.Read(copy.GetBuffer().AsSpan(0, (int)copy.Length));
        }
        finally { windowsTurn.Release(); }
    }

    /// <summary>The chosen voice, else an English one: the owner's default if it is English, or the first there is.</summary>
    private static VoiceInformation? Choose(string wanted)
    {
        var all = SpeechSynthesizer.AllVoices;
        if (wanted.Length > 0 && all.FirstOrDefault(v => v.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase) || v.DisplayName.Contains(wanted, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        bool English(VoiceInformation v) => v.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        if (SpeechSynthesizer.DefaultVoice is { } usual && English(usual)) return usual;
        return all.FirstOrDefault(v => v.Language.Equals("en-US", StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(English) ?? SpeechSynthesizer.DefaultVoice;
    }

    public void Dispose()
    {
        if (disposed) return;
        models.Changed -= OnModels;
        Hush();
        disposed = true;
        NaturalVoice? old;
        lock (gate) (old, natural) = (natural, null);
        old?.Dispose();
        try { windows?.Dispose(); } catch (Exception e) { Log.Error("voice", e); }
    }
}
