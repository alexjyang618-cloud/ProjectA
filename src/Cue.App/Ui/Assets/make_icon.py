"""Makes cue.ico: the stage while someone speaks. Needs Pillow. Run: python3 make_icon.py [preview.png]"""
import math, os, sys
from PIL import Image, ImageChops, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
BLACKOUT, RAIL, AMBER, HOT = (16, 19, 26), (52, 61, 79), (255, 190, 134), (255, 236, 214)


def glow(size, x, base, wide, high, strength):
    """Light rising from a lamp: brightest at the lamp, gone at its rim. The same fall-off as the lamps in the app."""
    img = Image.new("L", (size, size), 0)
    px = img.load()
    for y in range(max(0, int(base - high)), min(size, int(base) + 1)):
        for at in range(max(0, int(x - wide)), min(size, int(x + wide) + 1)):
            d = math.hypot((at - x) / wide, (y - base) / high)
            if d < 1:
                px[at, y] = int(255 * strength * (1 - d) ** 2.1)
    return img


def draw(px):
    """The stage while someone speaks: a dark panel, a row of lamps, and a dome of light in the middle."""
    small = px <= 24
    s = max(512, px * 3) if px >= 48 else px * 8
    u = s / 100
    pad = 0 if px <= 32 else 3 * u
    tile = Image.new("L", (s, s), 0)
    ImageDraw.Draw(tile).rounded_rectangle([pad, pad, s - 1 - pad, s - 1 - pad], radius=22 * u, fill=255)
    lamps, r, base = ([18, 39.3, 60.7, 82], 6.6, 79) if small else ([18, 34, 50, 66, 82], 4.6, 79)
    light = Image.new("L", (s, s), 0)
    for x in lamps:
        k = math.exp(-((x - 50) / 26) ** 2)
        light = ImageChops.add(light, glow(s, x * u, base * u, (17 + 12 * k) * u, (18 + 50 * k) * u, 0.35 + 0.5 * k))
    img = Image.composite(Image.new("RGB", (s, s), AMBER), Image.new("RGB", (s, s), BLACKOUT), light)
    d = ImageDraw.Draw(img)
    for x in lamps:
        k = math.exp(-((x - 50) / 26) ** 2)
        c = tuple(int(a + (b - a) * k) for a, b in zip(AMBER, HOT))
        d.ellipse([(x - r) * u, (base - r) * u, (x + r) * u, (base + r) * u], fill=c)
    if px > 32:
        d.rounded_rectangle([pad, pad, s - 1 - pad, s - 1 - pad], radius=22 * u, outline=RAIL, width=max(1, int(1.2 * u)))
    out = img.convert("RGBA")
    out.putalpha(tile)
    return out.resize((px, px), Image.LANCZOS)


SIZES = [256, 128, 64, 48, 40, 32, 24, 20, 16]
frames = {n: draw(n) for n in SIZES}
frames[256].save(os.path.join(HERE, "cue.ico"), sizes=[(n, n) for n in SIZES], append_images=[frames[n] for n in SIZES[1:]])
print("cue.ico", os.path.getsize(os.path.join(HERE, "cue.ico")), "bytes")
if len(sys.argv) > 1:
    sheet = Image.new("RGB", (640, 560), (225, 228, 232))
    ImageDraw.Draw(sheet).rectangle([0, 280, 640, 560], fill=(28, 28, 30))
    for row in (0, 280):
        x = 10
        for n in SIZES:
            sheet.paste(frames[n], (x, row + 10), frames[n]); x += n + 10
    sheet.save(sys.argv[1])
