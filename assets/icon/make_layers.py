"""Writes the layers for Icon Composer: SVGs (strokes converted to filled paths) and 1024 px PNGs.

Run from anywhere: python3 assets/icon/make_layers.py  (needs Pillow)
Also writes the Windows icon, desktop/src/Ostra.Desktop/Assets/ostra.ico (from Ostra.icon if it exists).
Geometry is NavIcons.Mark, "M18,44 A19,19 0 1 1 46,44 M20,54 L44,54" on a 64 grid, stroke 6 as in assets/logo.
"""
import math
import subprocess
import tempfile
from pathlib import Path
from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parent
CX, CY, R, H = 32.0, 44 - math.sqrt(19 ** 2 - 14 ** 2), 19.0, 3.0
SCALE = 11.0                         # mark is about 484 x 526 px, well inside the icon grid's safe area
MID_Y = (CY - R - H + 54 + H) / 2    # centre the drawn shape, not the 64 grid


def px(x, y):
    return 512 + (x - CX) * SCALE, 512 + (y - MID_Y) * SCALE


def at(cx, cy, r, a):
    return cx + r * math.cos(a), cy + r * math.sin(a)


START = math.atan2(44 - CY, 18 - CX)
END = math.atan2(44 - CY, 46 - CX) + 2 * math.pi


def svg_paths():
    def p(pt):
        return "{:.2f},{:.2f}".format(*px(*pt))

    def a(r, large, sweep, to):
        return f"A{r * SCALE:.2f},{r * SCALE:.2f} 0 {large} {sweep} {p(to)}"

    outer0, outer1 = at(CX, CY, R + H, START), at(CX, CY, R + H, END)
    inner0, inner1 = at(CX, CY, R - H, START), at(CX, CY, R - H, END)
    ring = " ".join([f"M{p(outer0)}", a(R + H, 1, 1, outer1), a(H, 0, 1, inner1),
                     a(R - H, 1, 0, inner0), a(H, 0, 1, outer0), "Z"])
    base = " ".join([f"M{p((20, 54 - H))}", f"L{p((44, 54 - H))}", a(H, 0, 1, (44, 54 + H)),
                     f"L{p((20, 54 + H))}", a(H, 0, 1, (20, 54 - H)), "Z"])
    return ring, base


def polygons():
    def arc(cx, cy, r, a0, a1, n=240):
        return [px(*at(cx, cy, r, a0 + (a1 - a0) * i / n)) for i in range(n + 1)]

    end_c, start_c = at(CX, CY, R, END), at(CX, CY, R, START)
    ring = (arc(CX, CY, R + H, START, END) + arc(*end_c, H, END, END + math.pi)
            + arc(CX, CY, R - H, END, START) + arc(*start_c, H, START + math.pi, START + 2 * math.pi))
    base = arc(44, 54, H, -math.pi / 2, math.pi / 2) + arc(20, 54, H, math.pi / 2, 3 * math.pi / 2)
    return ring, base


def write_svg(name, body):
    (OUT / f"{name}.svg").write_text(
        f'<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 1024 1024">\n{body}\n</svg>\n')


def foreground(name, colour):
    write_svg(name, "\n".join(f'  <path fill="{colour}" d="{d}"/>' for d in svg_paths()))
    big = Image.new("RGBA", (4096, 4096), (0, 0, 0, 0))
    draw = ImageDraw.Draw(big)
    for poly in polygons():
        draw.polygon([(x * 4, y * 4) for x, y in poly], fill=colour)
    big.resize((1024, 1024), Image.LANCZOS).save(OUT / f"{name}.png", optimize=True)


def background(name, colour):
    write_svg(name, f'  <rect width="1024" height="1024" fill="{colour}"/>')
    Image.new("RGB", (1024, 1024), colour).save(OUT / f"{name}.png", optimize=True)


foreground("foreground-ring", "#FFFFFF")
foreground("foreground-ring-dark", "#4F6BFF")
background("background-light", "#2A47E0")
background("background-dark", "#0B0B0D")


def windows_icon():
    """Windows shows the same logo as the Mac: Icon Composer's own rendering of Ostra.icon once it exists,
    the flat layers on a rounded tile until then."""
    document = OUT / "Ostra.icon"
    if document.exists():
        developer = subprocess.run(["xcode-select", "-p"], capture_output=True, text=True, check=True).stdout.strip()
        ictool = Path(developer).parent / "Applications/Icon Composer.app/Contents/Executables/ictool"
        with tempfile.TemporaryDirectory() as folder:
            png = Path(folder) / "icon.png"
            subprocess.run([ictool, document, "--export-image", "--output-file", png, "--platform", "macOS",
                            "--rendition", "Default", "--width", "1024", "--height", "1024", "--scale", "1"],
                           check=True, capture_output=True)
            tile = Image.open(png).convert("RGBA")
        # Windows has no safe-area margin: crop to the tile, ignoring its soft shadow.
        tile = tile.crop(tile.getchannel("A").point(lambda a: 255 if a > 200 else 0).getbbox())
    else:
        tile = Image.open(OUT / "background-light.png").convert("RGBA")
        tile.alpha_composite(Image.open(OUT / "foreground-ring.png"))
        mask = Image.new("L", (4096, 4096), 0)
        ImageDraw.Draw(mask).rounded_rectangle([0, 0, 4095, 4095], radius=920, fill=255)
        tile.putalpha(mask.resize((1024, 1024), Image.LANCZOS))
    tile.resize((256, 256), Image.LANCZOS).save(
        OUT.parents[1] / "desktop/src/Ostra.Desktop/Assets/ostra.ico",
        sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
    print("Windows icon from", "Ostra.icon" if document.exists() else "the flat layers")

windows_icon()
