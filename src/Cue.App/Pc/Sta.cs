namespace Cue.App.Pc;

/// <summary>
/// Shell and clipboard calls want a thread of their own kind, and a broken shell extension or a hung clipboard owner can block them
/// for good. Each piece of work gets a background thread; whoever waits has a limit and walks away when it is over.
/// </summary>
internal static class Sta
{
    public static Task<T> Run<T>(string name, Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true, Name = "Cue " + name };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        // When nobody waits any more, a late failure must not reach the crash handler.
        _ = done.Task.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        return done.Task;
    }
}
