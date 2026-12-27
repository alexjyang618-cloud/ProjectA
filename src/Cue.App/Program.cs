using System.Windows;
using System.Windows.Threading;
using Cue.App.Start;
using Cue.Core;
using Cue.Core.Pc;

namespace Cue.App;

/// <summary>
/// The start. One Cue runs at a time: starting it again asks the running one to open its typing box, so a pinned icon is
/// one more way in. "--startup" starts it quietly, "--quit" ends the running one, "--data DIR" keeps everything in DIR.
/// </summary>
internal static class Program
{
    private const string Single = @"Local\Cue.OneAtATime", Knock = @"Local\Cue.Knock", Leave = @"Local\Cue.Leave", Older = @"Local\Cue.Older";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--outline", var program, var file]) return Outline.Write(program, file);
        if (args is ["--replay", .. var rest]) return ReplayStart.Run(rest);
        var quiet = args.Contains(Autostart.Switch);
        using var one = new Mutex(false, Single);
        using var knock = new EventWaitHandle(false, EventResetMode.AutoReset, Knock);
        using var leave = new EventWaitHandle(false, EventResetMode.AutoReset, Leave);
        using var older = new EventWaitHandle(false, EventResetMode.AutoReset, Older);
        var first = Take(one, TimeSpan.Zero);
        if (args.Contains("--quit"))
        {
            if (first) { one.ReleaseMutex(); return 0; }
            leave.Set();
            // The caller may want to replace the files, so it waits until the other Cue is gone.
            if (Take(one, TimeSpan.FromSeconds(10))) { one.ReleaseMutex(); return 0; }
            return 1;
        }
        // Started from a fresh download, and newer than the installed Cue: that is an update. An old one that was lying around is not.
        var arrival = Builds.Arrive(first, Place.Temporary, args.Contains("--data"), Place.Standing);
        if (arrival == Arrival.Replace) { leave.Set(); first = Take(one, TimeSpan.FromSeconds(10)); }
        if (!first) { if (!quiet) { knock.Set(); if (arrival == Arrival.KnockAsOlder) older.Set(); } return 0; }
        // An old wish to leave is not for this Cue.
        leave.Reset(); knock.Reset(); older.Reset();

        var folders = Array.IndexOf(args, "--data") is >= 0 and var i && i + 1 < args.Length
            ? new DataFolders(Path.Combine(Path.GetFullPath(args[i + 1]), "roaming"), Path.Combine(Path.GetFullPath(args[i + 1]), "local")) : DataFolders.Default;
        using var log = new LogFile(folders.Logs);
        // up: the app loop was reached, so a failure from here on is no failed start. leaving: Cue was asked to go.
        bool up = false, leaving = false, held = true;
        RegisteredWaitHandle[] waits = [];
        // Before a message that waits for a click: a Cue that no longer answers must not keep the name, or "start it again" would only
        // knock at it and an update would find a Cue that seems to run; and it must not listen any longer, or it takes the knock or
        // the wish to leave that was meant for the Cue started after it.
        void LetGo() { foreach (var w in waits) w.Unregister(null); waits = []; if (held) { one.ReleaseMutex(); one.Dispose(); held = false; } }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) Log.Error("crash", x); log.Dispose(); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("task", e.Exception.InnerException ?? e.Exception); e.SetObserved(); };
        try
        {
            // Programs that Cue opens may inherit this folder and hold on to it. Cue's own could then not be replaced by an update.
            if (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } profile) Environment.CurrentDirectory = profile;
            // Set first: everything made on this thread afterwards posts its events here.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            // One broken window must not end a Cue that is in the middle of something.
            app.DispatcherUnhandledException += (_, e) => { Log.Error("window", e.Exception); e.Handled = true; };
            using var cue = new CueApp(app.Dispatcher, folders, log, quiet);
            void Go() { Volatile.Write(ref leaving, true); app.Shutdown(); }
            cue.Quit += Go;
            waits = new[]
            {
                ThreadPool.RegisterWaitForSingleObject(knock, (_, _) => app.Dispatcher.BeginInvoke(cue.Knocked), null, -1, false),
                ThreadPool.RegisterWaitForSingleObject(leave, (_, _) => app.Dispatcher.BeginInvoke(Go), null, -1, false),
                ThreadPool.RegisterWaitForSingleObject(older, (_, _) => app.Dispatcher.BeginInvoke(cue.OlderStarted), null, -1, false),
            };
            // Leaving: unless a handler says no, WPF ends the app right after this event, also when Windows is then not shut down.
            // A failure on that way out must not put a message that waits for a click into the middle of a shutdown.
            app.SessionEnding += (_, _) => { Volatile.Write(ref leaving, true); cue.Flush(); };
            up = true;
            app.Run();
            Volatile.Write(ref leaving, true);
            foreach (var w in waits) w.Unregister(null);
            waits = [];
        }
        // Seen on the owner's laptop: the drawing thread of Windows failed while Cue was closing for an update. The message below then
        // said that Cue could not start and waited for a click, Cue never left, and the installer gave up. On the way out there is
        // nobody to tell and nothing left to save: what is wrong goes into the log, and Cue goes.
        catch (Exception e) when (up && Volatile.Read(ref leaving))
        {
            Log.Error("close", e);
            return 0;
        }
        // After hours of work it is no failed start either, and saying so would send the owner looking in the wrong place.
        catch (Exception e) when (up)
        {
            Log.Error("crash", e);
            LetGo();
            MessageBox.Show($"Cue stopped because something went wrong: {e.Message}\n\nStart it again from the Start menu. The log is in {log.Folder}.", "Cue", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        catch (Exception e)
        {
            Log.Error("start", e);
            LetGo();
            MessageBox.Show($"Cue could not start: {e.Message}\n\nThe log is in {log.Folder}.", "Cue", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        finally { if (held) one.ReleaseMutex(); }
        return 0;
    }

    /// <summary>Also when the last owner of the mutex crashed: then it is free, and Windows says so with an exception.</summary>
    private static bool Take(Mutex m, TimeSpan wait)
    {
        try { return m.WaitOne(wait); } catch (AbandonedMutexException) { return true; }
    }
}
