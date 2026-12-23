"""Makes listen.wav, done.wav and ask.wav: three quiet cues. Standard library only. Run: python3 make_sounds.py"""
import math, os, struct, wave

RATE = 44100
HERE = os.path.dirname(os.path.abspath(__file__))


def note(freq, seconds, attack, decay, start=0.0, gain=1.0):
    """A soft struck tone: a sine, a little of its octave and twelfth that die sooner, and no click at either end."""
    def at(t):
        t -= start
        if t < 0 or t > seconds:
            return 0.0
        rise = 0.5 - 0.5 * math.cos(math.pi * min(1.0, t / attack))
        tail = min(1.0, (seconds - t) / 0.03)
        body = math.exp(-t / decay)
        s = math.sin(2 * math.pi * freq * t) * body
        s += 0.22 * math.sin(2 * math.pi * 2 * freq * t) * math.exp(-t / (decay * 0.45))
        s += 0.06 * math.sin(2 * math.pi * 3 * freq * t) * math.exp(-t / (decay * 0.25))
        return gain * rise * tail * s
    return at


def write(name, seconds, voices, peak_db):
    n = int(RATE * seconds)
    raw = [sum(v(i / RATE) for v in voices) for i in range(n)]
    top = max(abs(x) for x in raw)
    scale = 10 ** (peak_db / 20) / top
    data = b"".join(struct.pack("<h", int(round(x * scale * 32767))) for x in raw)
    with wave.open(os.path.join(HERE, name), "wb") as f:
        f.setnchannels(1); f.setsampwidth(2); f.setframerate(RATE); f.writeframes(data)
    print(name, f"{seconds * 1000:.0f} ms", len(data), "bytes")


# G4, D5 and G5: one chord, so the three belong together. listen is the shortest and quietest: the microphone is already on.
write("listen.wav", 0.14, [note(392.00, 0.14, 0.012, 0.045)], -28)
write("done.wav", 0.30, [note(587.33, 0.20, 0.010, 0.060, 0.0, 0.8), note(392.00, 0.22, 0.012, 0.080, 0.075)], -27)
write("ask.wav", 0.34, [note(392.00, 0.20, 0.010, 0.060), note(587.33, 0.24, 0.010, 0.085, 0.095)], -24)
