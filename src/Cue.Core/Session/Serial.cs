namespace Cue.Core.Session;

/// <summary>
/// One thing at a time, without a lock held while it runs. Whoever posts into an empty box runs what is in it, so a key press
/// is handled at once on the thread it came on. Everything posted must be quick: it only changes state and starts work.
/// </summary>
internal sealed class Mailbox(string name)
{
    private readonly Queue<Action> waiting = new();
    private bool busy;

    /// <summary>Runs after each one, in the box: for what follows from how things stand, whatever changed it.</summary>
    public Action? After { get; set; }

    public void Post(Action act)
    {
        lock (waiting)
        {
            waiting.Enqueue(act);
            if (busy) return;
            busy = true;
        }
        while (true)
        {
            Action next;
            lock (waiting)
            {
                if (waiting.Count == 0) { busy = false; return; }
                next = waiting.Dequeue();
            }
            try { next(); }
            catch (Exception e) { Log.Error(name, e); }
            try { After?.Invoke(); }
            catch (Exception e) { Log.Error(name, e); }
        }
    }
}

/// <summary>
/// Calls into a device that may be slow (the microphone, the voice), in order and never on the caller's thread.
/// A device that hangs delays only its own next call.
/// </summary>
internal sealed class Lane(string name)
{
    private readonly object gate = new();
    private Task last = Task.CompletedTask;

    public Task Run(Action act, Action<Exception>? failed = null)
    {
        lock (gate)
        {
            return last = last.ContinueWith(_ =>
            {
                try { act(); }
                catch (Exception e) { Log.Error(name, e); failed?.Invoke(e); }
            }, CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
        }
    }
}

/// <summary>Holds a request still while the owner talks: nothing is clicked or typed until it is clear what they want.</summary>
internal sealed class Gate
{
    private TaskCompletionSource? closed;

    public void Pause()
    {
        Interlocked.CompareExchange(ref closed, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), null);
    }

    public void Resume() => Interlocked.Exchange(ref closed, null)?.TrySetResult();

    public bool Closed => Volatile.Read(ref closed) is not null;

    public Task WhenOpen(CancellationToken ct) => Volatile.Read(ref closed) is { } c ? c.Task.WaitAsync(ct) : Task.CompletedTask;
}
