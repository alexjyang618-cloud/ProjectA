"""Makes Cue's text fonts from Inter, as packed for npm: @fontsource-variable/inter 5.2.8 (SIL Open Font License 1.1).

WPF reads neither woff2 nor the axes of a variable font, so each weight Cue uses becomes a TrueType file of its own:
Regular, Medium and SemiBold at the optical size for text, and SemiBold at the one for large type. Latin and the extended
Latin letters are two families, because the package keeps them in two files; WPF goes from one to the next by itself.
Everything else (Greek, Cyrillic, Asian scripts) comes from Windows' own Segoe UI.

WPF cannot set letters closer either, and the design does: 0.8% of the size for text, 2.4% for large type. So that is in the
advance widths here.

    npm pack @fontsource-variable/inter@5.2.8 && tar xzf fontsource-variable-inter-5.2.8.tgz
    pip install fonttools brotli
    python make_fonts.py package/files
"""
import pathlib
import sys

from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

source = pathlib.Path(sys.argv[1])
here = pathlib.Path(__file__).parent
WIN = (3, 1, 0x409)

for subset, extra in (("latin", ""), ("latin-ext", " Ext")):
    for family, weight, style, size, closer in (("Cue Inter", 400, "Regular", 14, 0.008), ("Cue Inter", 500, "Medium", 14, 0.008), ("Cue Inter", 600, "SemiBold", 14, 0.011), ("Cue Inter Display", 600, "SemiBold", 32, 0.024)):
        font = TTFont(source / f"inter-{subset}-standard-normal.woff2")
        font = instancer.instantiateVariableFont(font, {"wght": weight, "opsz": size})
        font.flavor = None
        less = round(font["head"].unitsPerEm * closer)
        for glyph, (advance, bearing) in font["hmtx"].metrics.items():
            if advance > less:                      # marks that sit on the letter before have no width of their own
                font["hmtx"].metrics[glyph] = (advance - less, bearing)
        if "STAT" in font:
            del font["STAT"]
        name, names = family + extra, font["name"]
        for old in {r.nameID for r in names.names} & {1, 2, 3, 4, 6, 16, 17, 21, 22, 25}:
            names.removeNames(old)
        # Windows' old scheme knows four styles a family, so the others say their weight in the family and name the real one apart.
        plain = style == "Regular"
        post = f"{name.replace(' ', '')}-{style}"
        for id_, text in ((1, name if plain else f"{name} {style}"), (2, "Regular"), (3, f"5.2.8;{post}"), (4, name if plain else f"{name} {style}"), (6, post), (16, name), (17, style)):
            names.setName(text, id_, *WIN)
        font["OS/2"].usWeightClass = weight
        font["OS/2"].fsSelection = font["OS/2"].fsSelection & ~0b100001 | 0b1000000     # neither italic nor bold: "regular"
        font["head"].macStyle = 0
        file = here / f"inter{'-display' if 'Display' in family else ''}-{style.lower()}{'-ext' if extra else ''}.ttf"
        font.save(file)
        print(file.name, file.stat().st_size, len(font.getBestCmap()), sorted({f.FeatureTag for f in font['GSUB'].table.FeatureList.FeatureRecord}) if "GSUB" in font else [])
