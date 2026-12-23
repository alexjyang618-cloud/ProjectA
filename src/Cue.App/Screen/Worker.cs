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
