using Cue.Core;
using Cue.Core.Pc;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Cue.App.Pc;

/// <summary>Play, pause and skip in whatever app has music or a video, through the same list the volume flyout shows. The media keys are the fallback.</summary>
internal static class NowPlaying
{
    public static async Task<StepResult> DoAsync(MediaKey what, CancellationToken ct)
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(ct).WaitAsync(TimeSpan.FromSeconds(1.5), ct);
            if (Choose(manager, what) is { } session && await ActAsync(session, what, ct) is { } done) return done;
        }
        catch (Exception e) when (e is not OperationCanceledException) { Log.Error("media", e); }
        return await KeyAsync(what, ct);
    }

    /// <summary>Loads what the first press would otherwise wait for.</summary>
    public static async Task WarmAsync() => await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

    private static Status StatusOf(Session s) { try { return s.GetPlaybackInfo().PlaybackStatus; } catch (Exception) { return Status.Closed; } }

    /// <summary>Pause and skip mean what is playing now. Play means what Windows last played.</summary>
    private static Session? Choose(GlobalSystemMediaTransportControlsSessionManager manager, MediaKey what)
    {
        var current = manager.GetCurrentSession();
        if (what == MediaKey.Play) return current;
        if (current is not null && StatusOf(current) == Status.Playing) return current;
        return manager.GetSessions().FirstOrDefault(s => StatusOf(s) == Status.Playing) ?? current;
    }

    private static async Task<StepResult?> ActAsync(Session s, MediaKey what, CancellationToken ct)
    {
        var playing = StatusOf(s) == Status.Playing;
        if (what == MediaKey.PlayPause) what = playing ? MediaKey.Pause : MediaKey.Play;
        if (what == MediaKey.Pause && !playing) return StepResult.Did("nothing was playing", await DescribeAsync(s, ct));
        if (what == MediaKey.Play && playing) return StepResult.Did("it was already playing", await DescribeAsync(s, ct));

        var before = what is MediaKey.Next or MediaKey.Previous ? await TitleAsync(s, ct) : null;
        var asked = what switch { MediaKey.Play => s.TryPlayAsync(), MediaKey.Pause => s.TryPauseAsync(), MediaKey.Next => s.TrySkipNextAsync(), _ => s.TrySkipPreviousAsync() };
        try { if (!await asked.AsTask(ct).WaitAsync(TimeSpan.FromSeconds(1.5), ct)) return null; }
        // It may still do it. The key on top would skip twice, or start again what has just been paused.
        catch (TimeoutException) { return StepResult.Did($"asked the app to {what switch { MediaKey.Play => "play", MediaKey.Pause => "pause", MediaKey.Next => "skip to the next track", _ => "go back a track" }}; it has not answered yet"); }

        // The new title comes a moment after the skip. "Previous" often starts the same song again, so the wait is short.
        for (int i = 0; before is not null && i < 14; i++)
        {
            await Task.Delay(50, ct);
            if (await TitleAsync(s, ct) is { } now && now != before) break;
        }
        var fact = what switch { MediaKey.Play => "started playing", MediaKey.Pause => "paused", MediaKey.Next => "skipped to the next track", _ => "went back a track" };
        return StepResult.Did(fact, await DescribeAsync(s, ct));
    }

    private static async Task<(string Title, string Artist)?> TitleAsync(Session s, CancellationToken ct)
    {
        try
        {
            var p = await s.TryGetMediaPropertiesAsync().AsTask(ct).WaitAsync(TimeSpan.FromSeconds(1), ct);
            return p is null ? null : (Words.Short(p.Title ?? "", 90), Words.Short(p.Artist ?? "", 60));
        }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    /// <summary>What is on, as data: a video's title is written by strangers.</summary>
    private static async Task<string?> DescribeAsync(Session s, CancellationToken ct) =>
        await TitleAsync(s, ct) is { Title.Length: > 0 } t ? $"\"{t.Title}\"" + (t.Artist.Length > 0 ? $" by {t.Artist}" : "") + (AppName(s.SourceAppUserModelId) is { Length: > 0 } app ? $" ({app})" : "") : null;

    /// <summary>"Spotify" from "Spotify.exe" or "SpotifyAB.SpotifyMusic_zpd!Spotify". Ids that are only numbers say nothing.</summary>
    private static string AppName(string? id)
    {
        var s = id ?? "";
        s = s[(s.LastIndexOf('!') + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = AppCatalog.FileName(s)[..^4];
        return s switch { "MSEdge" => "Edge", "App" => "", _ when s.Length > 24 || s.All(char.IsAsciiHexDigit) => "", _ => s };
    }

    private static async Task<StepResult> KeyAsync(MediaKey what, CancellationToken ct)
    {
        PcNative.Tap(what switch { MediaKey.Next => 0xB0, MediaKey.Previous => 0xB1, _ => (ushort)0xB3 });
        await Task.Delay(150, ct);
        return StepResult.Did(what switch { MediaKey.Next => "pressed the next track key", MediaKey.Previous => "pressed the previous track key", _ => "pressed the play/pause key" } + "; no app shows Windows what it plays");
    }
}
