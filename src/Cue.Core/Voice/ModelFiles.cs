// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Cue.Core.Voice;

public enum ModelKind { Hearing, Voice, Speaker, Wake }

/// <summary>One file of a model, pinned by size and SHA-256. Any of the addresses gives the same bytes.</summary>
public sealed record ModelFile(string Name, long Size, string Sha256, params string[] Urls);

/// <summary>The same files in one .tar.bz2: the second source when the first is out of reach.</summary>
public sealed record ModelArchive(string Url, long Size, string Sha256, string Folder);

public sealed record ModelPack(ModelKind Kind, string Id, string Title, IReadOnlyList<ModelFile> Files, ModelArchive? Archive = null)
{
    public long Size { get; } = Files.Sum(f => f.Size);
    /// <summary>"663 MB", for the download button.</summary>
    public string SizeText => $"{Size / 1_000_000.0:0} MB";
}

/// <summary>The pinned models and the rules for fetching them. No file or network calls here, so they are tested anywhere.</summary>
public static class ModelFiles
{
    private const string Parakeet = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8/resolve/84b478d541cdbf0c296a7ab5f1e20a6f8f998114/";
    private const string Supertonic = "https://huggingface.co/csukuangfj2/sherpa-onnx-supertonic-tts-int8-2026-03-06/resolve/5dec5897b86e2b293790eedb5e1f561a3295651f/";
    private const string Speakers = "https://huggingface.co/csukuangfj/speaker-embedding-models/resolve/7829dca2f727a909e19d85983779c16db91a8f98/";
    private const string Releases = "https://github.com/k2-fsa/sherpa-onnx/releases/download/";

    public const string Gate = "silero_vad.onnx";

    /// <summary>
    /// NVIDIA Parakeet TDT 0.6B v2 (English), int8, and the small Silero voice model. The single files are 180 MB more to
    /// download than the archive, but there is nothing to unpack: that takes 70 seconds (measured) and twice the disk space,
    /// so from about 20 Mbit/s on the single files are ready first. All hashes were computed from the real files.
    /// </summary>
    public static readonly ModelPack Hearing = new(ModelKind.Hearing, "parakeet-tdt-0.6b-v2-int8", "Speech recognition",
    [
        new("encoder.int8.onnx", 652_282_309, "92a10bd9c23936ea0566c29f963bc57c2a5df4261b6a8921c39abea66557ca8b", Parakeet + "encoder.int8.onnx"),
        new("decoder.int8.onnx", 7_257_753, "4d097bae3bac5c96018d5293ba39f1b657296102b142affda40378f38b020f41", Parakeet + "decoder.int8.onnx"),
        new("joiner.int8.onnx", 1_739_080, "77a29f3e5ac7d37074e0af465391b80f314015d5b97f0f90c6c7767f1d56f428", Parakeet + "joiner.int8.onnx"),
        new("tokens.txt", 9_384, "ec182b70dd42113aff6c5372c75cac58c952443eb22322f57bbd7f53977d497d", Parakeet + "tokens.txt"),
        new(Gate, 643_854, "9e2449e1087496d8d4caba907f23e0bd3f78d91fa552479bb9c23ac09cbb1fd6", Releases + "asr-models/silero_vad.onnx"),
    ],
    new(Releases + "asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8.tar.bz2", 482_440_461, "6fc4426b54aa549a0019b8a75b8dea59164e71790a37ac56a045ad57f915f714",
        "sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8"));

    /// <summary>Supertonic (English, ten voices), int8: the natural voice.</summary>
    public static readonly ModelPack Voice = new(ModelKind.Voice, "supertonic-en-int8", "Natural voice",
    [
        new("duration_predictor.int8.onnx", 1_521_526, "6d556b3691165c364be91dc0bd894656b5949f5acd2750d8ec2f954010845011", Supertonic + "duration_predictor.int8.onnx"),
        new("text_encoder.int8.onnx", 27_431_318, "dd5f535ed629f7df86071043e15f541ce1b2ab7f1bdbce4c7892b307bca79fa3", Supertonic + "text_encoder.int8.onnx"),
        new("vector_estimator.int8.onnx", 40_686_657, "9cce89801068dc998719fbc91777f99f3f4d16ee36592281f8703f32e305daa2", Supertonic + "vector_estimator.int8.onnx"),
        new("vocoder.int8.onnx", 25_977_132, "db99c36fb871fbfb128b903662995f2e22213e875f2434f319f8d10ee0f10e90", Supertonic + "vocoder.int8.onnx"),
        new("tts.json", 8_699, "ee531d9af9b80438a2ed703e22155ee6c83b12595ab22fd3bb6de94c7502fe96", Supertonic + "tts.json"),
        new("unicode_indexer.bin", 262_144, "06557ec23778a2c67130a99e28f5f550b9598fc1f04049cbb35d864549913154", Supertonic + "unicode_indexer.bin"),
        new("voice.bin", 517_168, "12e0919ffc641ff20858026a4c655fbd9e5c414800bb1b756c9d4011e2536325", Supertonic + "voice.bin"),
    ],
    new(Releases + "tts-models/sherpa-onnx-supertonic-tts-int8-2026-03-06.tar.bz2", 84_692_981, "8c74359f63edd5045d47747f65331f0f6dbcbc91d7e898dd756d631295fe3259",
        "sherpa-onnx-supertonic-tts-int8-2026-03-06"));

    /// <summary>WeSpeaker CAM++ (VoxCeleb): tells one voice from another. Only fetched while the owner wants "Only my voice".</summary>
    public static readonly ModelPack Speaker = new(ModelKind.Speaker, "wespeaker-campplus-en", "The voice check",
    [
        new("speaker.onnx", 29_281_675, "00eddc01af58afef93d870df1138e41711619b4b7c1c505b48106ee003daa833",
            Releases + "speaker-recongition-models/wespeaker_en_voxceleb_CAM++.onnx", Speakers + "wespeaker_en_voxceleb_CAM++.onnx"),
    ]);

    private const string Wakes = "https://huggingface.co/mwalikokelvo/sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20/resolve/c2bcb01bdac46ff111a9302205e5a2f8f337c9f5/kevo-wake-model/";
    public const string WakeEncoder = "encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx", WakeDecoder = "decoder-epoch-13-avg-2-chunk-16-left-64.onnx", WakeJoiner = "joiner-epoch-13-avg-2-chunk-16-left-64.int8.onnx";

    /// <summary>
    /// The keyword model of the sherpa-onnx project (English and Chinese, by sounds and not by letters): listens for "Hey Cue". Only fetched while the owner
    /// wants the wake word. The single files are a copy that somebody else keeps, so the project's own archive, six times as large, stands behind them; the
    /// hashes were computed from the archive, and the copy has the same.
    /// </summary>
    public static readonly ModelPack Wake = new(ModelKind.Wake, "kws-zipformer-zh-en-3m", "The wake word",
    [
        new(WakeEncoder, 4_599_656, "408bbd740838c42d5bf6d1c5b80b3c88b616c7860b92d980328b5b068c76ae48", Wakes + WakeEncoder),
        new(WakeDecoder, 759_829, "63a22dd60f40fff082ac3e09afa507f6787da36df76ded2fbe145fa233e22c21", Wakes + WakeDecoder),
        new(WakeJoiner, 86_629, "190d4067b4cc20b72a42a1916e69d92052000fb7051a427ebb1bc72a69207dc1", Wakes + WakeJoiner),
        new("tokens.txt", 1_928, "2d3f32311f9b692b964da3c90e830258d3e78e013cb0c992dbfb15cd5a1a71b0", Wakes + "tokens.txt"),
    ],
    new(Releases + "kws-models/sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20.tar.bz2", 32_885_699, "68447f4fbc67e70eee3a93961f36e81e98f47aef73ce7e7ca00885c6cd3616a6",
        "sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20"));

    public static ModelPack For(ModelKind kind) => kind switch { ModelKind.Hearing => Hearing, ModelKind.Speaker => Speaker, ModelKind.Wake => Wake, _ => Voice };

    /// <summary>Written last into a finished folder, with this text in it. A half-made folder never counts.</summary>
    public const string Marker = "installed.txt";
    public static string Stamp(ModelPack m) => string.Join('\n', m.Files.Select(f => f.Name + " " + f.Sha256));

    /// <summary>Every file there with exactly its size, and the marker of this version of the list.</summary>
    public static bool Installed(ModelPack m, Func<string, long?> sizeOf, Func<string, string?> read) =>
        m.Files.All(f => sizeOf(f.Name) == f.Size) && read(Marker)?.Trim().Replace("\r", "") == Stamp(m);

    public enum Next { Append, Restart, Complete, Fail }

    /// <summary>
    /// What to do with a server's answer to "from this byte on, please". 206 from the asked byte: append. 200: it sends the
    /// whole file, so start over. 416 with everything already here: done. Anything else is a failure.
    /// </summary>
    public static Next After(int status, long asked, long? starts, long expected) => status switch
    {
        200 => Next.Restart,
        206 when starts == asked => Next.Append,
        416 when asked == expected => Next.Complete,
        416 => Next.Restart,
        _ => Next.Fail,
    };

    /// <summary>
    /// The file an archive entry unpacks to, or null to skip it. Only the listed files in the listed folder count, so no
    /// entry can write anywhere else ("../", absolute paths, extra files).
    /// </summary>
    public static string? Entry(ModelPack m, string name)
    {
        var parts = name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).SkipWhile(p => p == ".").ToArray();
        return parts.Length == 2 && parts[0] == m.Archive?.Folder && m.Files.Any(f => f.Name == parts[1]) ? parts[1] : null;
    }

    /// <summary>Seconds to wait before try number n (from 1): 1, 2, 4, 8, then 15.</summary>
    public static int Wait(int attempt) => Math.Min(15, 1 << Math.Clamp(attempt - 1, 0, 4));

    /// <summary>"120 of 663 MB".</summary>
    public static string Progress(long done, long total) => $"{done / 1_000_000.0:0} of {total / 1_000_000.0:0} MB";
}
