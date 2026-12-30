using System.IO;
using System.Text;
using Cue.Core.Voice;
using SherpaOnnx;

namespace Cue.App.Voice;

// No Windows calls in this file: it is linked into a console program to measure it anywhere.

/// <summary>
/// The small keyword model behind the wake word, through sherpa-onnx: a streaming Zipformer of 3 million parameters that is told by its sounds what
/// to listen for. About 25 MB of memory. Loaded only while that switch is on.
/// </summary>
internal sealed class PhraseSpotter : IPhraseModel
{
    /// <summary>"Hey Cue" in the sounds of the CMU dictionary, as the model's own word list has them.</summary>
    internal const string Phrase = "HH EY1 K Y UW1";
    /// <summary>
    /// "Thank you" ends in the same sounds and is said all day. The model listens for it too, so that the two compete, and nothing comes of it.
    /// <see cref="WakePhrase"/> relies on that.
    /// </summary>
    private const string Decoy = "TH AE1 NG K Y UW1";
    private const string Name = "cue";
    /// <summary>
    /// Loose on purpose: how much a step along the phrase counts for, and how sure the model has to be. The big recogniser is asked afterwards.
    /// Measured (docs/MEASUREMENTS.md).
    /// </summary>
    internal const float Boost = 2, Sure = 0.05f;

    private readonly KeywordSpotter spotter;
    private readonly Lock busy = new();
    private bool disposed;

    /// <exception cref="FileNotFoundException">A model file is missing. The native library ends the whole program for that, so it is checked first.</exception>
    public PhraseSpotter(string folder, float boost = Boost, float sure = Sure)
    {
        string At(string name) => new FileInfo(Path.Combine(folder, name)) is { Exists: true, Length: > 0 } f ? f.FullName : throw new FileNotFoundException("Wake word file missing", name);
        var c = new KeywordSpotterConfig();
        c.FeatConfig.SampleRate = Sound.Rate;
        c.FeatConfig.FeatureDim = 80;
        c.ModelConfig.Transducer.Encoder = At(ModelFiles.WakeEncoder);
        c.ModelConfig.Transducer.Decoder = At(ModelFiles.WakeDecoder);
        c.ModelConfig.Transducer.Joiner = At(ModelFiles.WakeJoiner);
        c.ModelConfig.Tokens = At("tokens.txt");
        // One thread: it runs all day, and has 320 ms of time for each 320 ms of sound.
        c.ModelConfig.NumThreads = 1;
        c.ModelConfig.Provider = "cpu";
        c.ModelConfig.Debug = 0;
        // Four, as is usual, lose the phrase in a room that is not silent.
        c.MaxActivePaths = 8;
        c.NumTrailingBlanks = 1;
        c.KeywordsScore = boost;
        c.KeywordsThreshold = sure;
        c.KeywordsBuf = $"{Phrase} @{Name}\n{Decoy} @thanks\n";
        c.KeywordsBufSize = Encoding.UTF8.GetByteCount(c.KeywordsBuf);
        Native.Load();
        spotter = new KeywordSpotter(c);
    }

    public IPhraseEar Listen() => new Ear(this);

    private sealed class Ear(PhraseSpotter model) : IPhraseEar
    {
        private OnlineStream? stream;

        public bool Hear(float[] sound)
        {
            lock (model.busy)
            {
                if (model.disposed) return false;
                stream ??= model.spotter.CreateStream();
                stream.AcceptWaveform(Sound.Rate, sound);
                var said = false;
                while (model.spotter.IsReady(stream))
                {
                    model.spotter.Decode(stream);
                    var heard = model.spotter.GetResult(stream).Keyword;
                    if (heard.Length == 0) continue;
                    said |= heard == Name;
                    // Or it says the same thing at every step from here on.
                    model.spotter.Reset(stream);
                }
                return said;
            }
        }

        public void Dispose() { lock (model.busy) { stream?.Dispose(); stream = null; } }
    }

    public void Dispose()
    {
        lock (busy)
        {
            if (disposed) return;
            disposed = true;
            spotter.Dispose();
        }
    }
}
