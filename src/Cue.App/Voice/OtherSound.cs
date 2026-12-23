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
    private readonly AutoResetEvent wake = new(false);
    private readonly Thread thread;
    private volatile bool listening, speaking, closed;

    /// <param name="wanted">False: the owner wants other programs left alone.</param>
    public OtherSound(string folder, Func<bool> wanted)
    {
        this.wanted = wanted;
        file = Path.Combine(folder, "turned-down.txt");
        lowered = Lowered.Read(Saved());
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
        if (lowered.Any) Pass(full);
        while (!closed)
        {
            wake.WaitOne();
            while (!closed && (listening ? Lowered.WhileListening : speaking ? Lowered.WhileSpeaking : full) is var want && want != now)
            {
                if (now == full && listening && wake.WaitOne(DelayMs)) continue;
                if (now != full) Pass(full);
                if (want != full) Pass(want);
                now = want;
            }
        }
        if (now != full) Pass(full);
    }

    private void Pass(float share)
    {
        var down = share < 1;
        try
        {
            var clock = Stopwatch.StartNew();
            using var devices = new MMDeviceEnumerator();
            var count = 0;
            if (down)
            {
                if (!devices.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var speakers) || speakers is null) return;
                using (speakers) count = Lower(speakers, share);
            }
            else
            {
                // All of them: headphones may have been plugged in meanwhile.
                var seen = new HashSet<string>();
                using var all = devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                foreach (var device in all) using (device) count += Raise(device, seen);
                lowered.Settled(seen);
                Save();
            }
            if (count > 0) Log.Info("sound", $"{count} program{(count == 1 ? "" : "s")} turned {(down ? "down" : "back up")} in {clock.ElapsedMilliseconds} ms");
        }
        catch (Exception e) { Log.Error("sound", e); }
    }

    private int Lower(MMDevice device, float share)
    {
        var todo = new List<(AudioSessionControl Session, float Volume)>();
        var sessions = device.AudioSessionManager.Sessions;
        try
        {
            for (var i = 0; i < sessions.Count; i++)
            {
                var s = sessions[i];
                if (s.State == AudioSessionState.AudioSessionStateActive && !s.IsSystemSoundsSession && s.GetProcessID != Environment.ProcessId
                    && !s.SimpleAudioVolume.Mute && lowered.Lower(s.GetSessionIdentifier, s.SimpleAudioVolume.Volume, share) is { } volume) todo.Add((s, volume));
                else s.Dispose();
            }
            // On disk first. Without that a crash would leave the music quiet for good, so then it stays as it is.
            if (todo.Count == 0 || !Save()) return 0;
            foreach (var (s, volume) in todo) s.SimpleAudioVolume.Volume = volume;
            return todo.Count;
        }
        finally { foreach (var (s, _) in todo) s.Dispose(); }
    }

    private int Raise(MMDevice device, HashSet<string> seen)
    {
        var count = 0;
        var sessions = device.AudioSessionManager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            using var s = sessions[i];
            var id = s.GetSessionIdentifier;
            if (lowered.Raise(id, s.SimpleAudioVolume.Volume) is { } volume) { s.SimpleAudioVolume.Volume = volume; count++; }
            seen.Add(id);
        }
        return count;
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
            if (lowered.Any) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, lowered.Text); }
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
