"""Makes cue.ico: three footlights on a dark stage. Needs Pillow. Run: python3 make_icon.py [preview.png]"""
import os, sys
from PIL import Image, ImageChops, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
BLACKOUT, RAIL, AMBER, HOT = (16, 19, 26), (52, 61, 79), (255, 190, 134), (255, 236, 214)


def beam(size, x, base, top, foot, head, strength):
    """Light going up from a lamp: a widening shape that fades towards its top."""
    shape = Image.new("L", (size, size), 0)
    ImageDraw.Draw(shape).polygon([(x - foot, base), (x + foot, base), (x + head, top), (x - head, top)], fill=255)
    shape = shape.filter(ImageFilter.GaussianBlur(size * 0.008))
    fade = Image.new("L", (1, size), 0)
    for y in range(size):
        t = (y - top) / max(1, base - top)
        fade.putpixel((0, y), int(255 * strength * max(0.0, min(1.0, t)) ** 1.15) if y <= base else 0)
    return ImageChops.multiply(shape, fade.resize((size, size)))


def draw(px):
    s = px * 8 if px >= 48 else px * 16
    u = s / 100
    small = px <= 24
    tile = Image.new("L", (s, s), 0)
    pad = 0 if small else 3 * u
    ImageDraw.Draw(tile).rounded_rectangle([pad, pad, s - 1 - pad, s - 1 - pad], radius=22 * u, fill=255)
    img = Image.new("RGB", (s, s), BLACKOUT)
    lamps = [(27, 40, .75), (50, 14, 1.0), (73, 40, .75)] if not small else [(24, 42, .85), (50, 12, 1.0), (76, 42, .85)]
    base, r = (78, 6.2) if not small else (80, 8.6)
    for x, top, k in lamps:
        img.paste(Image.new("RGB", (s, s), AMBER), (0, 0), beam(s, x * u, (base - 5) * u, top * u, 4 * u, (12.5 if not small else 12) * u, k))
    d = ImageDraw.Draw(img)
    for x, _, _ in lamps:
        d.ellipse([(x - r) * u, (base - r) * u, (x + r) * u, (base + r) * u], fill=HOT if x == 50 else AMBER)
    if not small:
        ImageDraw.Draw(img).rounded_rectangle([pad, pad, s - 1 - pad, s - 1 - pad], radius=22 * u, outline=RAIL, width=max(1, int(1.2 * u)))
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
