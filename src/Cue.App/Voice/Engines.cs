// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Cue.Core;
using Cue.Core.Voice;
using SherpaOnnx;

namespace Cue.App.Voice;

// The code around sherpa-onnx. No Windows calls in this file: it is linked into a console program to measure it anywhere.

internal static class Native
{
    private static int done;

    /// <summary>
    /// Loads the onnxruntime.dll that belongs to sherpa-onnx before anything else can. Windows has an older one of the same
    /// name in System32, and whichever is loaded first serves the whole process.
    /// </summary>
    public static void Load()
    {
        if (Interlocked.Exchange(ref done, 1) != 0) return;
        var name = OperatingSystem.IsWindows() ? "onnxruntime.dll" : "libonnxruntime.so";
        var home = AppContext.BaseDirectory;
        foreach (var folder in new[] { home, Path.Combine(home, "runtimes", RuntimeInformation.RuntimeIdentifier, "native") })
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out _)) return;
        }
    }

    /// <summary>
    /// ONNX Runtime's threads look for more work in a busy loop before they sleep. As installed they do so for so long that a decode of 3 s of
    /// speech took 4.3 s of processor time; with 0.2 ms it is 1.1 to 1.6 s with as many threads, and on a busy PC it is done sooner, because fewer threads are in
    /// the way. See docs/MEASUREMENTS.md. A model with one thread, as the gate and the speaker model have, has none that could wait.
    /// </summary>
    private static readonly string[] Patience = ["SessionConfig.session.intra_op.spin_duration_us=200", "SessionConfig.session.intra_op.spin_backoff_max=4"];

    /// <summary>Makes a model whose threads soon sleep. sherpa-onnx takes such settings only from a file, which it reads while the model is made.</summary>
    public static T Patient<T>(Func<string, T> make)
    {
        string? file = null;
        try
        {
            // For a file that it cannot open the library ends the whole program, and it cannot open one with other than ASCII letters in its path
            // (measured), as in the folder of an owner named Jürgen. Without the setting it is only slower.
            try { File.WriteAllLines(file = Path.GetTempFileName(), Patience); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return make("cpu"); }
            return make(Ascii.IsValid(file) ? "cpu:" + file : "cpu");
        }
        finally { try { if (file is not null) File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>The library itself will not load on this PC: another download of a model does not help.</summary>
    public static bool Missing(Exception e) => e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException
        || e is TypeInitializationException { InnerException: { } inner } && Missing(inner);
}

/// <summary>NVIDIA Parakeet TDT 0.6B v2 (English) through sherpa-onnx. Takes about 0.9 GB of memory while loaded.</summary>
internal sealed class Parakeet : IDisposable
{
    public static readonly string[] Files = ["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"];

    private readonly OfflineRecognizer recognizer;
    private readonly ReaderWriterLockSlim busy = new();     // read: a decode; write: the end of the recogniser
    private readonly uint[] cores;                          // where it runs
    private HashSet<int>? others;                           // the threads of other models, until its own have been put there
    private bool disposed;

    /// <summary>
    /// Eight threads on a chip that has fast cores to spare for them: 0.74 of the time that four take there on a busy PC, 0.90 on a quiet one
    /// (measured, 6 fast and 10 slow cores).
    /// Elsewhere four, as before: more was not measured there, and the rest of the PC stays quick while the owner talks.
    /// </summary>
    public static int Threads(int processors) => FastCores.For(8).Length > 0 ? 8 : Math.Clamp(processors / 2, 2, 4);

    /// <param name="hotScore">Not null for a beam search, which is slower but can be given hotwords, each token of which then counts for
    /// this much more. Only the replay asks for it.</param>
    /// <exception cref="FileNotFoundException">A model file is missing. The native library ends the whole program for that, so it is checked first.</exception>
    public Parakeet(string folder, int threads, float? hotScore = null)
    {
        foreach (var f in Files)
            if (new FileInfo(Path.Combine(folder, f)) is not { Exists: true, Length: > 0 }) throw new FileNotFoundException("Speech model file missing", f);
        Native.Load();
        var c = new OfflineRecognizerConfig();
        c.FeatConfig.SampleRate = Sound.Rate;
        c.FeatConfig.FeatureDim = 80;
        c.ModelConfig.Transducer.Encoder = Path.Combine(folder, Files[0]);
        c.ModelConfig.Transducer.Decoder = Path.Combine(folder, Files[1]);
        c.ModelConfig.Transducer.Joiner = Path.Combine(folder, Files[2]);
        c.ModelConfig.Tokens = Path.Combine(folder, Files[3]);
        c.ModelConfig.ModelType = "nemo_transducer";
        c.ModelConfig.NumThreads = threads;
        c.ModelConfig.Debug = 0;
        (cores, others) = (FastCores.For(threads), FastCores.Threads());
        // Hotwords work here with modified_beam_search, but each decode then takes 1.5 times as long: see docs/MEASUREMENTS.md.
        c.DecodingMethod = "greedy_search";
        if (hotScore is not { } score)
        {
            recognizer = Make(c);
            return;
        }
        // To cut hotwords into tokens it wants a list with a score for each token. It is read once, while the recogniser is made.
        var vocabulary = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(vocabulary, HotVocabulary.From(File.ReadLines(c.ModelConfig.Tokens)));
            c.DecodingMethod = "modified_beam_search";
            c.HotwordsScore = score;
            c.ModelConfig.ModelingUnit = "bpe";
            c.ModelConfig.BpeVocab = vocabulary;
            recognizer = Make(c);
        }
        finally { File.Delete(vocabulary); }
    }

    private static OfflineRecognizer Make(OfflineRecognizerConfig c) => Native.Patient(provider =>
    {
        c.ModelConfig.Provider = provider;
        return new OfflineRecognizer(c);
    });

    /// <summary>16 kHz mono sound to words. Also for two calls at once; cannot be stopped halfway.</summary>
    public string Decode(float[] sound) => Decode(sound, null);

    /// <param name="hotwords">Names to listen for in this sound, with "/" between them. Greedy search takes no notice of them.</param>
    public string Decode(float[] sound, string? hotwords)
    {
        busy.EnterReadLock();
        try
        {
            if (disposed) return "";
            // The thread that calls does a share of the work, so it goes where the others are, and back.
            FastCores.Here(cores);
            using var stream = hotwords is null ? recognizer.CreateStream() : Hot.Stream(recognizer, hotwords);
            stream.AcceptWaveform(Sound.Rate, sound);
            recognizer.Decode(stream);
            // Its threads have their names once they have run.
            if (Interlocked.Exchange(ref others, null) is { } before) Log.Info("ears", $"{FastCores.Lift(before, cores)} threads for the recogniser, {(cores.Length > 0 ? $"on {cores.Length} fast processors" : "wherever Windows puts them")}");
            return stream.Result.Text ?? "";
        }
        finally
        {
            FastCores.Here([]);
            busy.ExitReadLock();
        }
    }

    /// <summary>The same, piece by piece with the time of each in the sound: the wake word has to know where it ends.</summary>
    public IReadOnlyList<HeardPiece> Pieces(float[] sound)
    {
        lock (busy)
        {
            if (disposed) return [];
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(Sound.Rate, sound);
            recognizer.Decode(stream);
            var r = stream.Result;
            var (pieces, at, length) = (r.Tokens ?? [], r.Timestamps ?? [], r.Durations ?? []);
            return [.. pieces.Take(at.Length).Select((p, i) => new HeardPiece(p, at[i], i < length.Length ? length[i] : 0))];
        }
    }

    public void Dispose()
    {
        busy.EnterWriteLock();
        try
        {
            if (disposed) return;
            disposed = true;
            recognizer.Dispose();
        }
        finally { busy.ExitWriteLock(); }
    }

    /// <summary>A stream with hotwords. The library can make one, but its C# package leaves the call out.</summary>
    private static class Hot
    {
        [DllImport("sherpa-onnx-c-api")] private static extern IntPtr SherpaOnnxCreateOfflineStreamWithHotwords(HandleRef recognizer, byte[] hotwords);
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_handle")] private static extern ref HandleRef Handle(OfflineRecognizer recognizer);
        [UnsafeAccessor(UnsafeAccessorKind.Constructor)] private static extern OfflineStream Wrap(IntPtr stream);

        public static OfflineStream Stream(OfflineRecognizer recognizer, string hotwords) =>
            Wrap(SherpaOnnxCreateOfflineStreamWithHotwords(Handle(recognizer), Encoding.UTF8.GetBytes(hotwords + "\0")));
    }
}

/// <summary>The Silero voice model: knows a voice from typing, music and chairs. About 0.1 ms per frame.</summary>
internal sealed class SileroGate : IVoiceGate, IDisposable
{
    private readonly VoiceActivityDetector detector;
    private readonly Lock busy = new();
    private bool disposed;

    public SileroGate(string file)
    {
        if (new FileInfo(file) is not { Exists: true, Length: > 0 }) throw new FileNotFoundException("Voice model missing", file);
        Native.Load();
        var c = new VadModelConfig();
        c.SampleRate = Sound.Rate;
        c.NumThreads = 1;
        c.Provider = "cpu";
        c.Debug = 0;
        c.SileroVad.Model = file;
        c.SileroVad.Threshold = 0.5f;
        // As short as it goes: the listener does its own smoothing and counts its own silence.
        c.SileroVad.MinSilenceDuration = 0.064f;
        c.SileroVad.MinSpeechDuration = 0.064f;
        c.SileroVad.MaxSpeechDuration = 100;
        c.SileroVad.WindowSize = VoiceGate.Frame;
        detector = new VoiceActivityDetector(c, 70);
    }

    public bool Hear(ReadOnlySpan<float> frame)
    {
        lock (busy)
        {
            if (disposed) return false;
            detector.AcceptWaveform(frame.ToArray());
            while (!detector.IsEmpty()) detector.Pop();     // it also collects the speech; that is not needed here
            return detector.IsSpeechDetected();
        }
    }

    public void Reset()
    {
        lock (busy)
        {
            if (disposed) return;
            detector.Reset();
            detector.Clear();
        }
    }

    public void Dispose()
    {
        lock (busy)
        {
            if (disposed) return;
            disposed = true;
            detector.Dispose();
        }
    }
}

/// <summary>
/// Supertonic, a natural English voice with ten speakers, through sherpa-onnx. It reads letters, not a word list, so names
/// such as Spotify or Obsidian come out too. (Kokoro sounds as good, but this version of sherpa-onnx leaves out every word
/// that is not in its word list.)
/// </summary>
internal sealed class NaturalVoice : IDisposable
{
    public const int Speakers = 10;
    /// <summary>
    /// More steps sound smoother and cost about 20 ms each for a short sentence. The words are equally clear to a recogniser
    /// from two to eight (measured), so this is a matter of taste.
    /// </summary>
    public const int Steps = 5;

    private readonly OfflineTts tts;
    private readonly Lock busy = new();
    private volatile bool stop;
    private bool disposed;

    public int Rate { get; }

    /// <exception cref="FileNotFoundException">A model file is missing. The native library ends the whole program for that, so it is checked first.</exception>
    public NaturalVoice(string folder, int threads)
    {
        string File(string name) => new FileInfo(Path.Combine(folder, name)) is { Exists: true, Length: > 0 } f ? f.FullName : throw new FileNotFoundException("Voice file missing", name);
        var c = new OfflineTtsConfig();
        c.Model.Supertonic.DurationPredictor = File("duration_predictor.int8.onnx");
        c.Model.Supertonic.TextEncoder = File("text_encoder.int8.onnx");
        c.Model.Supertonic.VectorEstimator = File("vector_estimator.int8.onnx");
        c.Model.Supertonic.Vocoder = File("vocoder.int8.onnx");
        c.Model.Supertonic.TtsJson = File("tts.json");
        c.Model.Supertonic.UnicodeIndexer = File("unicode_indexer.bin");
        c.Model.Supertonic.VoiceStyle = File("voice.bin");
        c.Model.NumThreads = threads;
        c.Model.Debug = 0;
        c.MaxNumSentences = 1;
        Native.Load();
        tts = Native.Patient(provider =>
        {
            c.Model.Provider = provider;
            return new OfflineTts(c);
        });
        Rate = tts.SampleRate;
    }

    /// <summary>One piece of text to sound, mono, at <see cref="Rate"/>. Empty when stopped.</summary>
    public float[] Make(string text, int speaker, float speed, int steps = Steps)
    {
        lock (busy)
        {
            if (disposed) return [];
            stop = false;
            var how = new OfflineTtsGenerationConfig
            {
                Sid = Math.Clamp(speaker, 0, Speakers - 1), Speed = Math.Clamp(speed, 0.6f, 2f), NumSteps = steps, SilenceScale = 0.2f,
                Extra = new System.Collections.Hashtable { ["lang"] = "en" },
            };
            var made = tts.GenerateWithConfig(text, how, (_, _, _, _) => stop ? 0 : 1);
            try { return stop || made.NumSamples <= 0 ? [] : made.Samples; }
            finally { made.Dispose(); }
        }
    }

    /// <summary>The piece that is being made is not wanted any more.</summary>
    public void Stop() => stop = true;

    public void Dispose()
    {
        stop = true;
        lock (busy)
        {
            if (disposed) return;
            disposed = true;
            tts.Dispose();
        }
    }
}

/// <summary>
/// The small model behind "Only my voice": turns some sound of somebody talking into numbers that are near each other for one voice
/// and further apart for two. Loaded only while that switch is on. 15 to 30 ms for the first words (measured).
/// </summary>
internal sealed class SpeakerModel : IVoiceModel
{
    private readonly SpeakerEmbeddingExtractor extractor;
    private readonly Lock busy = new();
    private bool disposed;

    /// <exception cref="FileNotFoundException">The file is missing. The native library ends the whole program for that, so it is checked first.</exception>
    public SpeakerModel(string file, int threads)
    {
        if (new FileInfo(file) is not { Exists: true, Length: > 0 }) throw new FileNotFoundException("Speaker model missing", file);
        Native.Load();
        extractor = new SpeakerEmbeddingExtractor(new SpeakerEmbeddingExtractorConfig { Model = file, NumThreads = threads, Provider = "cpu", Debug = 0 });
    }

    public float[]? Describe(float[] sound)
    {
        lock (busy)
        {
            if (disposed) return null;
            using var stream = extractor.CreateStream();
            stream.AcceptWaveform(Sound.Rate, sound);
            stream.InputFinished();
            return extractor.IsReady(stream) ? extractor.Compute(stream) : null;
        }
    }

    public void Dispose()
    {
        lock (busy)
        {
            if (disposed) return;
            disposed = true;
            extractor.Dispose();
        }
    }
}
