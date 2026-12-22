#!/usr/bin/env python3
"""Bake IBM Plex Mono into the glyph atlas the game draws all its text with.

Writes Assets/ui/font.png: a 4-pixel white strip on top (for solid fills), then a 16-column
grid of glyphs, white on transparent. The cell size is written into the PNG's text chunk and
mirrored as constants in Text.cs. Run from the mantis/ folder.
"""
from PIL import Image, ImageDraw, ImageFont
from PIL.PngImagePlugin import PngInfo

CHARS = [chr(c) for c in range(32, 127)] + list("·°—…▸")
SIZE, CW, CH, COLS, TOP = 20, 12, 24, 16, 4
font = ImageFont.truetype("../fonts/IBMPlexMono-Medium.ttf", SIZE)
rows = (len(CHARS) + COLS - 1) // COLS
img = Image.new("RGBA", (COLS * CW, TOP + rows * CH), (255, 255, 255, 0))
d = ImageDraw.Draw(img)
d.rectangle([0, 0, 3, 3], fill=(255, 255, 255, 255))
ascent, _ = font.getmetrics()
for i, ch in enumerate(CHARS):
    x, y = (i % COLS) * CW, TOP + (i // COLS) * CH
    # each glyph is drawn into its own cell and clipped there, so nothing bleeds into a neighbour
    cell = Image.new("RGBA", (CW, CH), (255, 255, 255, 0))
    ImageDraw.Draw(cell).text((0, (CH - SIZE) // 2 - 2), ch, font=font, fill=(255, 255, 255, 255))
    img.alpha_composite(cell, (x, y))
meta = PngInfo()
meta.add_text("cells", f"{CW}x{CH}")
img.save("Assets/ui/font.png", pnginfo=meta)
print(img.size, len(CHARS), "glyphs")
