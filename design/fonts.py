"""Rebuild the three embedded UI faces. Requires fonttools 4.69.1.
Usage: python design/fonts.py path/to/noto.ttf path/to/dmsans.ttf
"""
from hashlib import sha256
from pathlib import Path
from sys import argv

from fontTools.fontBuilder import FontBuilder
from fontTools.pens.recordingPen import DecomposingRecordingPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont

root = Path(__file__).resolve().parents[1]
src = root / "src"
assets = src / "Assets"

def load(filename, digest):
    if sha256(Path(filename).read_bytes()).hexdigest() != digest:
        raise ValueError(f"Unexpected font: {filename}")
    font = TTFont(filename)
    assert font["head"].unitsPerEm == 1000
    return font

han = load(argv[1], "a3041811a78c361b1de50f953c805e0244951c21c5bd412f7232ef0d899af0da")
latin = load(argv[2], "8cd08d97e89c24d0aa92edd2f0f4c8ee6195eee9b7c9f154865a58b02f0c1c0d")
chars = set(range(32, 127))
for path in [*src.glob("*.cs"), *src.glob("*.axaml")]:
    chars.update(ord(c) for c in path.read_text("utf-8") if ord(c) >= 128)
chars.update(map(ord, "×·●…「」【】（）。，！：？、—“”‘’→–"))
cmap = {code:f"uni{code:04X}" for code in sorted(chars)}

def make_face(style, weight, han_weight, latin_weight):
    cjk = han.getGlyphSet(location={"wght":han_weight})
    roman = latin.getGlyphSet(location={"wght":latin_weight, "opsz":14})
    glyphs = {".notdef": TTGlyphPen(None).glyph()}
    metrics = {".notdef":(600, 0)}
    for code, name in cmap.items():
        use_latin = code < 128 or chr(code) in "·×•"
        source, glyphset = (latin, roman) if use_latin else (han, cjk)
        glyph = glyphset[source.getBestCmap()[code]]
        paths = DecomposingRecordingPen(glyphset)
        glyph.draw(paths)
        # Align cap height to the visual center of the CJK em. Keep numeric
        # advances stable across digits and weights, including IPv4 addresses.
        advance = round(glyph.width)
        width = 628 if 48 <= code <= 57 else 280 if chr(code) in " .·" else advance
        pen = TTGlyphPen(None)
        paths.replay(TransformPen(pen, (1,0,0,1,round((width-advance)/2),30 if use_latin else 0)))
        outline = pen.glyph()
        outline.recalcBounds(None)
        glyphs[name] = outline
        metrics[name] = width, outline.xMin

    builder = FontBuilder(1000, isTTF=True)
    builder.setupGlyphOrder(list(glyphs))
    builder.setupCharacterMap(cmap)
    builder.setupGlyf(glyphs)
    builder.setupHorizontalMetrics(metrics)
    builder.setupHorizontalHeader(ascent=990, descent=-230, lineGap=0)
    family = "PrismLink Sans"
    full = f"{family} {style}"
    builder.setupNameTable({
        "familyName": family, "styleName":style, "fullName":full,
        "typographicFamily":family, "typographicSubfamily":style,
        "uniqueFontIdentifier":f"{full} 1.000", "psName":"PrismLinkSans-"+style,
        "version":"Version 1.000", "copyright":han["name"].getDebugName(0)+" "+latin["name"].getDebugName(0),
        "licenseDescription":"This modified font is licensed under the SIL Open Font License, Version 1.1.",
        "licenseInfoURL":"https://openfontlicense.org/"
    })
    builder.setupOS2(sTypoAscender=990, sTypoDescender=-230, sTypoLineGap=0,
        usWinAscent=990, usWinDescent=230, usWeightClass=weight, sxHeight=560, sCapHeight=730,
        fsSelection=64 if weight==400 else 0)
    builder.setupPost()
    builder.setupMaxp()
    builder.font["head"].created=builder.font["head"].modified=3827692800
    builder.font.recalcTimestamp=False
    path = assets / ("PrismLinkSans-"+style+".ttf")
    builder.save(path)
    saved=TTFont(path)
    assert set(saved.getBestCmap())==chars
    assert {saved["hmtx"][cmap[ord(c)]][0] for c in "0123456789"}=={628}
    print(path.name, len(chars), "code points,", path.stat().st_size, "bytes")

make_face("Regular", 400, 425, 455)
make_face("Medium", 500, 510, 555)
make_face("SemiBold", 600, 610, 675)
