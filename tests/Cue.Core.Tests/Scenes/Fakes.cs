using System.Collections.Concurrent;
using Cue.Core.Scenes;

namespace Cue.Core.Tests.Scenes;

internal sealed class FakeClock : IClock
{
    public DateTime Now { get; set; } = new(2026, 12, 23, 14, 0, 0, DateTimeKind.Local);
}

internal sealed class FakeStage : IStage
{
    public ConcurrentQueue<object> Log { get; } = new();
    public IReadOnlyList<Show> Shows => [.. Log.OfType<Show>()];
    public IReadOnlyList<TitleCard> Titles => [.. Log.OfType<TitleCard>()];
    public void Render(Show show) => Log.Enqueue(show);
    public void Level(double level) { }
    public void Title(TitleCard card) => Log.Enqueue(card);
    public void Toast(string title, string text) { }
}

/// <summary>A pretend desktop. Places are remembered, so a test can look at where things ended up.</summary>
internal class FakeHost(FakeStage stage) : ISceneHost
{
    public List<SceneItem> Desktop { get; set; } = [];
    public ConcurrentQueue<SceneItem> Placed { get; } = new();
    public ConcurrentQueue<(IReadOnlyList<SceneItem> Keep, bool Close)> Cleared { get; } = new();
    public ConcurrentQueue<SceneMood> Moods { get; } = new();
    public Func<SceneItem, CancellationToken, Task<StepResult>> OnPlace { get; set; } = (i, _) => Task.FromResult(StepResult.Did("opened " + i.What));
    public Func<CancellationToken, Task>? OnCapture { get; set; }
    private int busy;
    public int MostAtOnce;

    public async Task<IReadOnlyList<SceneItem>> CaptureAsync(CancellationToken ct)
    {
        if (OnCapture is { } wait) await wait(ct);
        return [.. Desktop];
    }

    public async Task<StepResult> PlaceAsync(SceneItem item, CancellationToken ct)
    {
        stage.Log.Enqueue("place " + item.What);
        var now = Interlocked.Increment(ref busy);
        lock (this) MostAtOnce = Math.Max(MostAtOnce, now);
        try
        {
            var r = await OnPlace(item, ct);
            if (r.Ok) Placed.Enqueue(item);
            return r;
        }
        finally { Interlocked.Decrement(ref busy); }
    }

    public Task ClearAsync(IReadOnlyList<SceneItem> keep, bool close, CancellationToken ct) { stage.Log.Enqueue("clear"); Cleared.Enqueue((keep, close)); return Task.CompletedTask; }
    public Task SetMoodAsync(SceneMood mood, CancellationToken ct) { Moods.Enqueue(mood); return Task.CompletedTask; }

    /// <summary>Where each thing was put last.</summary>
    public Dictionary<string, SceneItem> Last => Placed.GroupBy(p => p.What).ToDictionary(g => g.Key, g => g.Last());
}

internal sealed class FullHost(FakeStage stage) : FakeHost(stage), ISceneHostExtras
{
    public int Monitors { get; set; } = 1;
    public ConcurrentQueue<IReadOnlyList<SceneItem>> Finished { get; } = new();
    public Task FinishAsync(IReadOnlyList<SceneItem> items, CancellationToken ct) { Finished.Enqueue(items); return Task.CompletedTask; }
}

/// <summary>A folder of its own for each test, deleted afterwards.</summary>
internal sealed class Temp : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "cue-scenes-" + Guid.NewGuid().ToString("N"));
    public DataFolders Folders => new(Path.Combine(Root, "roaming"), Path.Combine(Root, "local"));
    public string Scenes => Path.Combine(Root, "roaming", "scenes");
    public SceneStore Store() => new(Folders);
    /// <summary>A store without the starter scenes.</summary>
    public SceneStore Empty() { Directory.CreateDirectory(Scenes); return new(Folders); }
    public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } }
}

internal static class Make
{
    public static readonly Box LeftHalf = new(0, 0, 0.5, 1), RightHalf = new(0.5, 0, 0.5, 1);

    public static SceneItem Word(string path = @"C:\Users\me\Thesis\Chapter 2.docx", Box? place = null, bool min = false) =>
        new() { Kind = PutKind.File, What = path, Exe = "winword.exe", Title = Titles.Leaf(path) + " - Word", Place = place ?? LeftHalf, Minimized = min };
    public static SceneItem Page(string url, string title = "", params string[] tabs) =>
        new() { Kind = PutKind.Url, What = url, Exe = "chrome.exe", Title = title.Length > 0 ? title + " - Google Chrome" : "", Place = RightHalf, Tabs = tabs };
    public static SceneItem Folder(string path) => new() { Kind = PutKind.File, What = path, Exe = "explorer.exe", Title = Titles.Leaf(path) + " - File Explorer", Place = RightHalf };
    public static SceneItem App(string name, string exe = "", string title = "", bool min = false) => new() { Kind = PutKind.App, What = name, Exe = exe, Title = title, Place = LeftHalf, Minimized = min };
}
