using System.Diagnostics;
using Cue.Core;
using Cue.Core.Voice;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Cue.App.Voice;

/// <summary>
/// Turns other programs down while the owner talks or Cue speaks, and back up right after. Music from a laptop's own
/// speakers is the loudest thing its microphone hears, and it hides where a sentence ends. Only programs that play on the
/// speakers in use, each by its own volume; the volume of the PC stays. All of it runs on one thread that nobody waits for.
/// </summary>
internal sealed class OtherSound : IDisposable
{
    /// <summary>A shortcut with the right Ctrl key is over by then, and should not make the music dip.</summary>
    private const int DelayMs = 150;

    private readonly string file;
    private readonly Func<bool> wanted;
    private readonly Lowered lowered;
    private readonly WayBack back;
    private readonly AutoResetEvent wake = new(false);
    private readonly Thread thread;
    private volatile bool listening, speaking, closed;

    /// <param name="wanted">False: the owner wants other programs left alone.</param>
    public OtherSound(string folder, Func<bool> wanted)
    {
        this.wanted = wanted;
        file = Path.Combine(folder, "turned-down.txt");
        lowered = Lowered.Read(Saved());
        back = new WayBack(lowered);
        thread = new Thread(Loop) { IsBackground = true, Name = "Cue other sound" };
        thread.Start();
    }

    /// <summary>The microphone is on. Returns at once.</summary>
    public bool Listening { set { value &= wanted(); if (listening == value) return; listening = value; wake.Set(); } }
    /// <summary>Cue is speaking. Returns at once.</summary>
    public bool Speaking { set { value &= wanted(); if (speaking == value) return; speaking = value; wake.Set(); } }

    private void Loop()
    {
        const float full = 1;
        var now = full;
        // The last Cue may have ended in the middle.
        Raise();
        while (!closed)
        {
            // A program that is still too quiet was not there or did not answer. While others are turned down, its turn comes afterwards.
            if (!wake.WaitOne(now == full && back.Wait is { } ms ? ms : Timeout.Infinite)) { Raise(); continue; }
            while (!closed && (listening ? Lowered.WhileListening : speaking ? Lowered.WhileSpeaking : full) is var want && want != now)
            {
                if (now == full && listening && wake.WaitOne(DelayMs)) continue;
                back.Afresh();
                if (now != full) Raise();
                if (want != full) Lower(want);
                now = want;
            }
        }
        if (now != full) { back.Afresh(); Raise(); }
        // Whatever is owed then is on disk, for the next start.
        for (var more = 0; more < 3 && back.Trouble; more++) { Thread.Sleep(100); Raise(); }
    }

    private void Raise() => Pass("back up", () => back.Raise(() => new AllSpeakers(), Save, Failed));

    private void Lower(float share) => Pass("down", () =>
    {
        using var devices = new MMDeviceEnumerator();
        if (!devices.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var speakers) || speakers is null) return 0;
        using (speakers) return Lower(speakers, share);
    });

    private static void Pass(string way, Func<int> work)
    {
        try
        {
            var clock = Stopwatch.StartNew();
            var count = work();
            if (count > 0) Log.Info("sound", $"{count} program{(count == 1 ? "" : "s")} turned {way} in {clock.ElapsedMilliseconds} ms");
        }
        catch (Exception e) { Failed(e); }
    }

    private static void Failed(Exception e) => Log.Error("sound", e);

    private int Lower(MMDevice device, float share)
    {
        var todo = new List<(AudioSessionControl Session, float Volume)>();
        var sessions = device.AudioSessionManager.Sessions;
        try
        {
            for (var i = 0; i < sessions.Count; i++)
            {
                AudioSessionControl? s = null;
                try
                {
                    s = sessions[i];
                    if (s.State != AudioSessionState.AudioSessionStateActive || s.IsSystemSoundsSession || s.GetProcessID == Environment.ProcessId
                        || s.SimpleAudioVolume.Mute || lowered.Lower(s.GetSessionIdentifier, s.SimpleAudioVolume.Volume, share) is not { } volume) continue;
                    todo.Add((s, volume));
                    s = null;
                }
                // It went away just now. The others still get quieter.
                catch (Exception e) { Failed(e); }
                finally { s?.Dispose(); }
            }
            // On disk first. Without that a crash would leave the music quiet for good, so then it stays as it is.
            if (todo.Count == 0 || !Save()) return 0;
            var count = 0;
            foreach (var (s, volume) in todo)
            {
                try { s.SimpleAudioVolume.Volume = volume; count++; }
                catch (Exception e) { Failed(e); }
            }
            return count;
        }
        finally { foreach (var (s, _) in todo) s.Dispose(); }
    }

    /// <summary>All of them, not only those in use: headphones may have been plugged in meanwhile.</summary>
    private sealed class AllSpeakers : IRow<IRow<IProgramSound>>
    {
        private readonly MMDeviceEnumerator devices = new();
        private readonly MMDeviceCollection all;

        public AllSpeakers()
        {
            try { all = devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active); }
            catch { devices.Dispose(); throw; }
        }

        public int Count => all.Count;
        public IRow<IProgramSound> Open(int i) => new Programs(all[i]);
        public void Dispose() { all.Dispose(); devices.Dispose(); }
    }

    private sealed class Programs : IRow<IProgramSound>
    {
        private readonly MMDevice device;
        private readonly SessionCollection sessions;

        public Programs(MMDevice device)
        {
            this.device = device;
            try { sessions = device.AudioSessionManager.Sessions; }
            catch { device.Dispose(); throw; }
        }

        public int Count => sessions.Count;
        public IProgramSound Open(int i) => new Program(sessions[i]);
        public void Dispose() => device.Dispose();
    }

    private sealed class Program(AudioSessionControl session) : IProgramSound
    {
        public string Id => session.GetSessionIdentifier;
        public float Volume { get => session.SimpleAudioVolume.Volume; set => session.SimpleAudioVolume.Volume = value; }
        public void Dispose() => session.Dispose();
    }

    private string Saved()
    {
        try { return File.Exists(file) ? File.ReadAllText(file) : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("sound", e); return ""; }
    }

    private bool Save()
    {
        try
        {
            if (lowered.Any) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file + ".tmp", lowered.Text); File.Move(file + ".tmp", file, true); }
            else if (File.Exists(file)) File.Delete(file);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("sound", e); return false; }
    }

    /// <summary>Gives every program its volume back before it returns, unless Windows does not answer.</summary>
    public void Dispose()
    {
        if (closed) return;
        closed = true;
        wake.Set();
        if (Thread.CurrentThread != thread) thread.Join(1500);
    }
}
