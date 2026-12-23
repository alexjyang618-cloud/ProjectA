using System.Runtime.InteropServices;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>The three cues. Loaded once into memory that never moves, because Windows keeps reading it while it plays.</summary>
internal static class Sounds
{
    private static readonly Dictionary<string, nint> Loaded = [];
    private static readonly Lock Gate = new();

    public static void Play(string name) => _ = Task.Run(() =>
    {
        // Away from the UI thread: a sleeping sound device can take a while to answer.
        try
        {
            nint at;
            lock (Gate)
            {
                if (!Loaded.TryGetValue(name, out at))
                {
                    if (Assets.Bytes(name) is { Length: > 44 } wav) { at = Marshal.AllocHGlobal(wav.Length); Marshal.Copy(wav, 0, at, wav.Length); }
                    Loaded[name] = at;
                }
            }
            if (at != 0) UiNative.PlaySoundW(at, 0, UiNative.SND_MEMORY | UiNative.SND_ASYNC | UiNative.SND_NODEFAULT);
        }
        catch (Exception e) { Log.Error("sound", e); }
    });
}
