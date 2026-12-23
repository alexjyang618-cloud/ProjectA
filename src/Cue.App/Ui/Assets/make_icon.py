"""Makes cue.ico: the orb, a dark disc with white dots. Needs Pillow. Run: python3 make_icon.py [preview.png]"""
import math, os, sys
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
INK, RIM = (0x11, 0x15, 0x1C), 0.2          # the rim keeps the disc apart from a dark taskbar
FINE = 8                                    # drawn this many times larger, then made smaller

# Small sizes are laid out in whole pixels: how far the dots are apart, across and down, and how wide each one is, row by
# row. The icon by the clock has the same dots (Tray.cs).
SMALL = {
    16: (4, 4, ["22", "222", "22"]),
    20: (4, 4, ["222", "2222", "222"]),
    24: (4, 4, ["222", "2222", "22222", "2222", "222"]),
    32: (6, 5, ["222", "2442", "24442", "2442", "222"]),
    40: (8, 7, ["222", "2442", "24642", "2442", "222"]),
    48: (8, 7, ["444", "4664", "46664", "4664", "444"]),
}
# Large ones show the front half of the ball that the orb really is, with this many dots all around it, and their size.
LARGE = {64: (100, 0.066), 128: (170, 0.051), 256: (240, 0.041)}


def grey(share):
    return tuple(round(i + (255 - i) * share) for i in INK)


def ball(count, tilt=0.35, turn=0.6):
    """Dots spread evenly over a ball: x to the right, y up, z towards the eye. Only those in front, from the back to the front."""
    golden, out = math.pi * (3 - math.sqrt(5)), []
    for i in range(count):
        y = 1 - 2 * (i + 0.5) / count
        r, a = math.sqrt(1 - y * y), i * golden + turn
        x, z = r * math.cos(a), r * math.sin(a)
        y, z = y * math.cos(tilt) - z * math.sin(tilt), y * math.sin(tilt) + z * math.cos(tilt)
        if z > 0.05:
            out.append((x, y, z))
    return sorted(out, key=lambda p: p[2])


def draw(px):
    s = px * FINE
    img = Image.new("RGBA", (s, s), (255, 255, 255, 0))
    d = ImageDraw.Draw(img)

    def dot(x, y, r, colour):
        d.ellipse([(x - r) * FINE, (y - r) * FINE, (x + r) * FINE - 1, (y + r) * FINE - 1], fill=colour)

    c, line = px / 2, max(1, px / 128)
    disc = c if px < 64 else c * 0.97
    dot(c, c, disc, grey(RIM))
    dot(c, c, disc - line, INK)
    if px in SMALL:
        across, down, rows = SMALL[px]
        for i, row in enumerate(rows):
            for j, w in enumerate(int(w) for w in row):
                x, y = c + (j - (len(row) - 1) / 2) * across, c + (i - (len(rows) - 1) / 2) * down
                if w > 2:
                    dot(x, y, w / 2, grey(1))
                else:                       # two pixels are a square, or they would be a grey smudge
                    d.rectangle([(x - 1) * FINE, (y - 1) * FINE, (x + 1) * FINE - 1, (y + 1) * FINE - 1], fill=grey(1))
    else:
        count, size = LARGE[px]
        for x, y, z in ball(count):
            near = z ** 1.2
            dot(c + x * disc * 0.8, c - y * disc * 0.8, size * disc * (0.35 + 0.65 * near) * (1 + 0.6 * max(0, near - 0.5)), grey(0.3 + 0.7 * near))
    return img.resize((px, px), Image.BOX)


SIZES = [256, 128, 64, 48, 40, 32, 24, 20, 16]
frames = {n: draw(n) for n in SIZES}
frames[256].save(os.path.join(HERE, "cue.ico"), sizes=[(n, n) for n in SIZES], append_images=[frames[n] for n in SIZES[1:]])
print("cue.ico", os.path.getsize(os.path.join(HERE, "cue.ico")), "bytes")
# The same orb in the corner of the installer, with the air around it that the installer itself does not leave.
corner = Image.new("RGBA", (352, 352), (255, 255, 255, 0))
corner.paste(frames[256], (48, 48))
corner.save(os.path.join(HERE, "..", "..", "..", "..", "setup", "orb.png"), optimize=True)
if len(sys.argv) > 1:
    # Each size as it is, and the small ones again as large as the largest, on a light and a dark ground.
    sheet = Image.new("RGB", (1180, 1140), (238, 242, 247))
    ImageDraw.Draw(sheet).rectangle([0, 570, 1180, 1140], fill=(32, 32, 34))
    for top in (0, 570):
        x = 10
        for n in SIZES:
            sheet.paste(frames[n], (x, top + 10), frames[n]); x += n + 10
        for k, n in enumerate((48, 32, 24, 20, 16)):
            big = frames[n].resize((n * (220 // n),) * 2, Image.NEAREST)
            sheet.paste(big, (10 + k * 232, top + 300), big)
    sheet.save(sys.argv[1])
