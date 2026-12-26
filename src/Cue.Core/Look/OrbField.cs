// The looks are adapted from Thinking Orbs 0.1.2 by Yogesh (MIT, thinking-orbs-LICENSE.txt).
using static Cue.Core.Look.OrbShapes;
using static Cue.Core.Look.OrbTimes;

namespace Cue.Core.Look;

/// <summary>
/// The dots of the orb: always the same 240. A new look sends the white ones to where white is needed next, and every dot
/// glides there from where it is. It keeps no clock of its own, touches no Windows API and is for one thread at a time.
/// </summary>
public sealed class OrbField
{
    public const int Count = 240;
    /// <summary>A frame that comes later than this does not make the dots jump: time stood still. The PC may have slept for hours.</summary>
    private const double LongestFrame = 60;
    private const double StartYaw = 0.6;

    /// <summary>What is left of a dot's way from where it was when the look changed.</summary>
    private struct Way { public double X, Y, R, A, Wait, Take; }

    private readonly OrbScene scene = new();
    private readonly OrbMark[] drawn = new OrbMark[Count], seen = new OrbMark[Count];
    private readonly Way[] ways = new Way[Count];
    private readonly OrbDot[] dots = new OrbDot[Count];
    /// <summary>The place on the ball that each dot has, and its number in the crew, or -1.</summary>
    private readonly int[] home = new int[Count], crew = new int[Count];
    private double since, clock, yaw, pace, level, loud;
    private bool calm, fresh;

    public OrbField(OrbLook look = OrbLook.Rest) => Start(look);

    private void Start(OrbLook look)
    {
        for (var i = 0; i < Count; i++) (home[i], crew[i]) = (i, -1);
        (clock, since, yaw, pace) = (0, 0, StartYaw, Tau / 6500);
        scene.Restart();
        var shape = look is OrbLook.Clicking or OrbLook.Typing;
        Look = shape ? OrbLook.Slow : look;                          // a plain ball first, so that the crew comes from somewhere
        Land();
        if (!shape) return;
        Set(look);
        Land();
    }

    public OrbLook Look { get; private set; }

    /// <summary>The dots as they are now. The same memory every time.</summary>
    public ReadOnlySpan<OrbDot> Dots => dots;

    /// <summary>How loud it is, 0 to 1. The dots follow it a little later, so that a meter with 30 values a second does not shake them.</summary>
    public double Level
    {
        get => level;
        set => level = double.IsFinite(value) ? Clamp(value) : 0;
    }

    /// <summary>Nothing travels: a new look is there at once and stands still. Only the level still shows.</summary>
    public bool Calm
    {
        get => calm;
        set { if (calm == value) return; calm = value; if (calm) Stand(); }
    }

    /// <summary>Works out the tables and runs every look once, so that the first change on the UI thread is as fast as the others. For any thread.</summary>
    public static void Warm()
    {
        var field = new OrbField();
        foreach (var look in Enum.GetValues<OrbLook>())
        {
            field.Set(look);
            field.Step(16);
        }
        Span<byte> pixels = stackalloc byte[16 * 16 * 4];
        OrbPaint.Dots(field.Dots, pixels, 16, 16, 16 * 4, 16.0 / 60, 0xFFFFFFFF);
    }

    /// <summary>A new look. The dots stay where they are until the next <see cref="Step"/>.</summary>
    public void Set(OrbLook next)
    {
        if (next == Look) return;
        bool had = Look is OrbLook.Clicking or OrbLook.Typing, shape = next is OrbLook.Clicking or OrbLook.Typing;
        Span<int> whites = stackalloc int[Count];
        var many = 0;
        for (var i = 0; i < Count; i++) if (crew[i] >= 0 || drawn[i].Lit > 0.4) whites[many++] = i;

        (Look, since) = (next, clock);
        scene.Restart();
        scene.Begin(Look, 0, clock, yaw, loud);
        if (shape) CallCrew(had);
        else { Array.Fill(crew, -1); SendHome(whites[..many]); }

        for (var i = 0; i < Count; i++)
        {
            var goal = Target(i);
            ref var p = ref drawn[i];
            ref var w = ref ways[i];
            (w.X, w.Y, w.R, w.A) = (p.X - goal.X, p.Y - goal.Y, p.R - goal.R, p.A - goal.A);
            // The crew sets off one after the other, in the order of the letters.
            w.Wait = crew[i] < 0 ? 0 : crew[i] * (next == OrbLook.Typing ? 17 : 6);
            w.Take = 460 + 130 * Math.Min(1, Math.Sqrt(w.X * w.X + w.Y * w.Y));
        }
        if (calm) Stand();
    }

    /// <summary>For the pointer and the lines: the same 24 dots as in the shape before, or the ones that are near and bright.</summary>
    private void CallCrew(bool had)
    {
        var who = new int[Crew];
        Pair(Crew, Count, (k, i) =>
        {
            if (had && crew[i] < 0) return double.PositiveInfinity;
            var ((x, y), p) = (scene.Goal(k, pressed: false), drawn[i]);
            return (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y) + (had ? 0 : (1 - p.A) * 0.6 - p.Lit * 0.5);
        }, who);
        Array.Fill(crew, -1);
        for (var k = 0; k < Crew; k++) crew[who[k]] = k;
    }

    /// <summary>Back on the ball: dots that are white now get the places that will be white, by trading places with whoever has them.</summary>
    private void SendHome(ReadOnlySpan<int> whites)
    {
        Span<bool> wanted = stackalloc bool[Count];
        for (var j = 0; j < Count; j++) { seen[j] = scene.Place(j); wanted[j] = seen[j].Lit > 0.4; }
        var free = new List<int>(whites.Length);
        foreach (var i in whites) if (wanted[home[i]]) wanted[home[i]] = false; else free.Add(i);
        var goals = new List<int>(Count);
        for (var j = 0; j < Count; j++) if (wanted[j]) goals.Add(j);
        if (free.Count == 0 || goals.Count == 0) return;

        var who = new int[free.Count];
        Pair(free.Count, goals.Count, (a, b) =>
        {
            var (p, g) = (drawn[free[a]], seen[goals[b]]);
            return (p.X - g.X) * (p.X - g.X) + (p.Y - g.Y) * (p.Y - g.Y);
        }, who);
        for (var a = 0; a < who.Length; a++)
        {
            if (who[a] < 0) continue;
            int i = free[a], other = Array.IndexOf(home, goals[who[a]]);
            (home[i], home[other]) = (home[other], home[i]);
        }
    }

    /// <summary>Where a dot belongs now: its place on the ball, or its place in the arrow or the lines.</summary>
    private OrbMark Target(int i)
    {
        var m = scene.Place(home[i]);
        if (crew[i] >= 0) scene.Join(crew[i], ref m);
        return m;
    }

    /// <summary>Time goes on by this many ms. True while the dots change.</summary>
    public bool Step(double ms)
    {
        if (calm)
        {
            if (loud != level) { loud = level; if (Look == OrbLook.Listening) Draw(); }
            (var news, fresh) = (fresh, false);
            return news;
        }
        var dt = ms > 0 ? Math.Min(ms, LongestFrame) : 0;            // not a number counts as nothing, too
        var s = clock - since;
        clock += dt;
        loud += (level - loud) * (1 - Math.Exp(-dt / (level > loud ? 45 : 160)));
        if (Look == OrbLook.Slow) yaw += Rewind(2 * (s + dt)) - Rewind(2 * s);
        else { pace += (Tau / Turn(Look) - pace) * (1 - Math.Exp(-dt / 320)); yaw += pace * dt; }
        Draw();
        return true;
    }

    /// <summary>For pictures: the same dots every time, as they are this long after the look came, with nothing on its way.</summary>
    public void Settle(double ms)
    {
        loud = level;
        Start(Look);
        if (calm) Stand();
        else for (var left = Math.Min(ms, 60_000); left > 0; left -= 16) Step(Math.Min(16, left));
    }

    private void Draw()
    {
        var s = clock - since;
        scene.Begin(Look, s, clock, yaw, loud);
        for (var i = 0; i < Count; i++)
        {
            var m = Target(i);
            ref var w = ref ways[i];
            var left = w.Take > 0 ? 1 - Ease((s - w.Wait) / w.Take) : 0;
            if (left > 0) { m.X += w.X * left; m.Y += w.Y * left; m.R += w.R * left; m.A += w.A * left; }
            drawn[i] = m;
            dots[i] = new(m.X, m.Y, m.R, Clamp(m.A));                // on its way a dot can be brighter than white
        }
        fresh = true;
    }

    /// <summary>Everything that is on its way arrives.</summary>
    private void Land()
    {
        for (var i = 0; i < Count; i++) ways[i].Take = 0;
        Draw();
    }

    /// <summary>Calm: a moment of the look that says what it is.</summary>
    private void Stand()
    {
        (yaw, loud, since) = (StartYaw, level, 0);
        clock = Pose(Look);
        scene.Restart();
        Land();
    }

    /// <summary>How long after its start a look shows best what it is, in ms.</summary>
    private static double Pose(OrbLook look) => look switch
    {
        OrbLook.Listening => 150,                                    // the swell of the voice halfway out
        OrbLook.Open => 1400,                                        // the breath at its fullest
        OrbLook.Reading => 450,
        OrbLook.Searching or OrbLook.Command => 700,
        OrbLook.Thinking => 900,
        OrbLook.Clicking or OrbLook.Waiting => 1500,                 // right after a click; the comet in front
        OrbLook.Working => 500,                                      // the ring of light at the middle
        _ => 0,
    };

    /// <summary>For the tests: as if this much time had gone by in the look that is there.</summary>
    internal void Age(double ms) { clock += ms; yaw += pace * ms; }
}
