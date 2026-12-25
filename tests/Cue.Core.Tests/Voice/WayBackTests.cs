using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class WayBackTests
{
    private sealed class Row<T>(IReadOnlyList<Func<T>> items) : IRow<T>
    {
        public int Count => items.Count;
        public T Open(int i) => items[i]();
        public void Dispose() { }
    }

    private sealed class Sound(string id, float volume) : IProgramSound
    {
        public bool NoId, NoRead, NoWrite, Gone;
        public float Level = volume;
        public string Id => NoId ? throw new InvalidOperationException("no id") : id;
        public float Volume
        {
            get => NoRead ? throw new InvalidOperationException("no volume") : Level;
            set { if (NoWrite) throw new InvalidOperationException("no change"); Level = value; }
        }
        public void Dispose() { }
    }

    /// <summary>A PC with programs on some speakers, and what Cue does to it.</summary>
    private sealed class Pc
    {
        public readonly List<List<Sound>> Speakers = [];
        public readonly Lowered Lowered;
        public readonly WayBack Back;
        public int Failures, Saves;
        public bool NoDevices, NoDisk;
        public int BadSpeaker = -1;
        public string Disk = "";

        public Pc(Lowered? lowered = null) { Lowered = lowered ?? new(); Back = new WayBack(Lowered); }

        public Sound Plays(string id, float volume, int speaker = 0)
        {
            while (Speakers.Count <= speaker) Speakers.Add([]);
            var s = new Sound(id, volume);
            Speakers[speaker].Add(s);
            return s;
        }

        public Pc Quiet()
        {
            foreach (var s in Speakers.SelectMany(s => s)) if (Lowered.Lower(s.Id, s.Level) is { } v) s.Level = v;
            Save();
            Back.Afresh();
            return this;
        }

        private bool Save() { Saves++; if (NoDisk) return false; Disk = Lowered.Text; return true; }

        public int Raise() => Back.Raise(
            () => NoDevices ? throw new InvalidOperationException("no sound service") : new Row<IRow<IProgramSound>>(
                [.. Speakers.Select((on, i) => (Func<IRow<IProgramSound>>)(() => i == BadSpeaker ? throw new InvalidOperationException("unplugged")
                    : new Row<IProgramSound>([.. on.Select(s => (Func<IProgramSound>)(() => s.Gone ? throw new InvalidOperationException("gone") : s))])))]),
            Save, _ => Failures++);
    }

    [Fact]
    public void All_get_their_volume_back_and_then_nothing_is_owed()
    {
        var pc = new Pc();
        var (a, b) = (pc.Plays("music", 0.8f), pc.Plays("film", 1, 1));
        Assert.Null(pc.Back.Wait);
        Assert.Equal(2, pc.Quiet().Raise());
        Assert.Equal((0.8f, 1f), (a.Level, b.Level));
        Assert.Null(pc.Back.Wait);
        Assert.False(pc.Back.Trouble);
        Assert.Equal("", pc.Disk);
        var saves = pc.Saves;
        Assert.Equal(0, pc.Raise());
        Assert.Equal(saves, pc.Saves);
    }

    /// <summary>One app that closed at that moment left all the others at 7 percent.</summary>
    [Theory]
    [InlineData("gone")] [InlineData("id")] [InlineData("read")] [InlineData("write")]
    public void One_that_fails_costs_the_others_nothing_and_gets_its_turn_again(string how)
    {
        var pc = new Pc();
        var (first, bad, last) = (pc.Plays("a", 0.5f), pc.Plays("b", 0.6f), pc.Plays("c", 0.7f));
        pc.Quiet();
        (bad.Gone, bad.NoId, bad.NoRead, bad.NoWrite) = (how == "gone", how == "id", how == "read", how == "write");
        Assert.Equal(2, pc.Raise());
        Assert.Equal((0.5f, 0.7f), (first.Level, last.Level));
        Assert.True(pc.Back.Trouble);
        Assert.Equal(250, pc.Back.Wait);
        Assert.Equal(1, pc.Failures);
        (bad.Gone, bad.NoId, bad.NoRead, bad.NoWrite) = (false, false, false, false);
        Assert.Equal(1, pc.Raise());
        Assert.Equal(0.6f, bad.Level);
        Assert.Null(pc.Back.Wait);
        Assert.Equal("", pc.Disk);
    }

    /// <summary>A browser has several entries of one name. One that is done must not strike out the other.</summary>
    [Fact]
    public void Two_windows_of_one_program_both_come_back()
    {
        var pc = new Pc();
        var (one, two) = (pc.Plays("browser", 0.8f), pc.Plays("browser", 0.4f));
        pc.Quiet();
        two.NoWrite = true;
        Assert.Equal(1, pc.Raise());
        two.NoWrite = false;
        Assert.Equal(1, pc.Raise());
        Assert.Equal((0.8f, 0.4f), (one.Level, two.Level));
        Assert.Null(pc.Back.Wait);
    }

    [Fact]
    public void Speakers_that_fail_do_not_stop_the_others()
    {
        var pc = new Pc();
        var (a, b) = (pc.Plays("a", 0.5f), pc.Plays("b", 0.6f, 1));
        pc.Quiet().BadSpeaker = 0;
        Assert.Equal(1, pc.Raise());
        Assert.Equal(0.6f, b.Level);
        Assert.True(pc.Back.Trouble);
        pc.BadSpeaker = -1;
        Assert.Equal(1, pc.Raise());
        Assert.Equal(0.5f, a.Level);
    }

    /// <summary>Cue starts with Windows, and then the sound service may not answer yet.</summary>
    [Fact]
    public void After_a_crash_the_way_back_waits_for_the_sound_service_and_for_the_program()
    {
        var before = new Pc();
        before.Plays("music", 0.8f);
        before.Quiet();
        var pc = new Pc(Lowered.Read(before.Disk)) { NoDevices = true };
        Assert.Equal(0, pc.Raise());
        Assert.Equal(250, pc.Back.Wait);
        pc.NoDevices = false;
        Assert.Equal(0, pc.Raise());                    // the music program is not open yet
        Assert.False(pc.Back.Trouble);
        Assert.Equal(20_000, pc.Back.Wait);
        var music = pc.Plays("music", 0.8f * Lowered.WhileListening);
        Assert.Equal(1, pc.Raise());
        Assert.Equal(0.8f, music.Level, 3);
        Assert.Null(pc.Back.Wait);
    }

    [Fact]
    public void Headphones_that_were_unplugged_get_theirs_when_they_are_back()
    {
        var pc = new Pc();
        var music = pc.Plays("music", 0.8f);
        pc.Quiet();
        var headphones = pc.Speakers[0];
        pc.Speakers.Clear();
        Assert.Equal(0, pc.Raise());
        Assert.NotNull(pc.Back.Wait);
        pc.Speakers.Add(headphones);
        Assert.Equal(1, pc.Raise());
        Assert.Equal(0.8f, music.Level);
    }

    [Theory]
    [InlineData(0.05f)] [InlineData(0.1f)] [InlineData(0.5f)] [InlineData(0f)]
    public void A_volume_the_owner_set_is_never_raised(float own)
    {
        var pc = new Pc();
        var music = pc.Plays("music", 0.9f);
        pc.Quiet();
        music.Level = own;
        Assert.Equal(0, pc.Raise());
        Assert.Equal(own, music.Level);
        Assert.Null(pc.Back.Wait);
        // And it is settled: what they set later is theirs as well.
        music.Level = 0.9f * Lowered.WhileListening;
        Assert.Equal(0, pc.Raise());
        Assert.Equal(0.9f * Lowered.WhileListening, music.Level);
    }

    [Fact]
    public void Tries_get_rare_and_the_log_does_not_fill()
    {
        var pc = new Pc { NoDevices = true };
        pc.Plays("music", 0.8f);
        pc.Quiet();
        var waits = new List<int?>();
        for (var i = 0; i < 40; i++) { pc.Raise(); waits.Add(pc.Back.Wait); }
        Assert.Equal([250, 1000, 3000, 10_000, 20_000], waits.Take(5));
        Assert.Equal(60_000, waits[^1]);
        Assert.Equal(4, pc.Failures);
        pc.Back.Afresh();
        pc.Raise();
        Assert.Equal(250, pc.Back.Wait);
    }

    [Fact]
    public void A_window_that_fails_for_ever_does_not_keep_the_other_one_open_for_ever()
    {
        var pc = new Pc();
        pc.Plays("browser", 0.8f);
        pc.Plays("browser", 0.4f);
        pc.Quiet();
        pc.Speakers[0][1].NoRead = true;
        for (var i = 0; i < 4; i++) { pc.Raise(); Assert.NotNull(pc.Back.Wait); }
        pc.Raise();
        Assert.Null(pc.Back.Wait);
    }

    [Fact]
    public void A_note_that_could_not_be_removed_is_removed_later()
    {
        var pc = new Pc();
        pc.Plays("music", 0.8f);
        pc.Quiet().NoDisk = true;
        Assert.Equal(1, pc.Raise());
        Assert.NotEqual("", pc.Disk);
        Assert.Equal(250, pc.Back.Wait);
        pc.NoDisk = false;
        Assert.Equal(0, pc.Raise());
        Assert.Equal("", pc.Disk);
        Assert.Null(pc.Back.Wait);
    }
}
