"""Draws the Ostra app icon from the app's own mark in NavIcons.Mark.

Usage: make_icon.py ostra-1024.png [ostra.ico]  (the .ico is the Windows icon)
"""
import math, sys
from PIL import Image, ImageDraw

SS = 4                      # supersampling
N = 1024 * SS
TOP, BOTTOM = (0x4F, 0x6B, 0xFF), (0x2A, 0x47, 0xE0)   # VaBrand dark and light

# Background gradient, clipped to a macOS-style rounded tile (824px on a 1024 canvas).
grad = Image.new("RGB", (N, N))
gd = ImageDraw.Draw(grad)
for y in range(N):
    t = y / (N - 1)
    gd.line([(0, y), (N, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)))
mask = Image.new("L", (N, N), 0)
m0, m1 = 100 * SS, 924 * SS
ImageDraw.Draw(mask).rounded_rectangle([m0, m0, m1, m1], radius=185 * SS, fill=255)
img = Image.new("RGBA", (N, N), (0, 0, 0, 0))
img.paste(grad, (0, 0), mask)

# Mark: "M18,44 A19,19 0 1 1 46,44 M20,54 L44,54" on a 64 grid, stroke 6, round caps.
s = 560 * SS / 64
ox, oy = N / 2 - 32 * s, N / 2 - 33 * s
P = lambda x, y: (ox + x * s, oy + y * s)
w = 6 * s
d = ImageDraw.Draw(img)
cy = 44 - math.sqrt(19 ** 2 - 14 ** 2)
cx, r = 32, 19
start = math.degrees(math.atan2(44 - cy, 18 - cx))
end = math.degrees(math.atan2(44 - cy, 46 - cx)) + 360
x0, y0 = P(cx - r - 3, cy - r - 3)
x1, y1 = P(cx + r + 3, cy + r + 3)
d.arc([x0, y0, x1, y1], start=start, end=end, fill="white", width=round(w))
def cap(x, y):
    px, py = P(x, y)
    d.ellipse([px - w / 2, py - w / 2, px + w / 2, py + w / 2], fill="white")
cap(18, 44); cap(46, 44)
d.line([P(20, 54), P(44, 54)], fill="white", width=round(w))
cap(20, 54); cap(44, 54)

icon = img.resize((1024, 1024), Image.LANCZOS)
icon.save(sys.argv[1], optimize=True)
if len(sys.argv) > 2:
    # Windows has no safe-area margin: crop to the tile so it fills the taskbar slot.
    sizes = [(s, s) for s in (16, 24, 32, 48, 64, 128, 256)]
    icon.crop((100, 100, 924, 924)).resize((256, 256), Image.LANCZOS).save(sys.argv[2], sizes=sizes)
