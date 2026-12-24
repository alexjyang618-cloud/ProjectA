namespace Cue.App.Screen;

/// <summary>
/// Runs blocking work on a thread of its own. UI Automation and Win32 calls can hang with the app they ask; then only
/// this thread hangs, and whoever waits goes on without it. A fresh thread also starts at once, however busy the pool is.
/// </summary>
internal static class Worker
{
    public static Task<T> Run<T>(string name, Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                ScreenNative.UsePhysicalPixels();
                done.TrySetResult(work());
            }
            catch (OperationCanceledException e) { done.TrySetCanceled(e.CancellationToken); }
            catch (Exception e) { done.TrySetException(e); }
        }) { IsBackground = true, Name = name };
        // UI Automation must not share an apartment with a UI thread.
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return done.Task;
    }
}

/// <summary>
/// One thread that is kept, for a small question beside every read: a thread of its own each time leaves its handle to the garbage
/// collector. While it is still busy with the last question, perhaps for a hung app, a new one takes its place and it ends with that.
/// </summary>
internal sealed class Helper(string name) : IDisposable
{
    private sealed class Loop { public readonly SemaphoreSlim Ready = new(0); public Func<Action>? Next; public bool Left; }
    private readonly Lock gate = new();
    private Loop? loop;

    public Task<T> Run<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            if (loop is null || loop.Next is not null)
            {
                if (loop is not null) loop.Left = true;
                var made = loop = new Loop();
                Worker.Run(name, () => { Work(made); return true; });
            }
            loop.Next = () => { try { var result = work(); return () => done.TrySetResult(result); } catch (Exception e) { return () => done.TrySetException(e); } };
            loop.Ready.Release();
        }
        return done.Task;
    }

    /// <summary>Lets the thread end. Asked once more, it begins anew.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (loop is not { } last) return;
            loop = null;
            last.Left = true;
            if (last.Next is not null) return;
            last.Next = () => () => { };
            last.Ready.Release();
        }
    }

    private void Work(Loop mine)
    {
        while (true)
        {
            mine.Ready.Wait();
            var answer = mine.Next!();
            bool left;
            // Free first, and then the answer: whoever waited for it may ask again at once.
            lock (gate) { mine.Next = null; left = mine.Left; }
            answer();
            if (left) { mine.Ready.Dispose(); return; }
        }
    }
}
