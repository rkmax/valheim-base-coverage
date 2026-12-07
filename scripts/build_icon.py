"""Draws package/thunderstore/icon.png (256x256, the size Thunderstore asks for)."""
import math
from pathlib import Path

from PIL import Image, ImageDraw

S, K = 256, 4  # drawn at 4x and scaled down, for smooth edges
INK = (10, 12, 16, 255)
img = Image.new("RGBA", (S * K, S * K), (38, 44, 52, 255))
d = ImageDraw.Draw(img)


def xy(pts):
    return [(x * K, y * K) for x, y in pts]


def shape(pts, color):
    d.polygon(xy(pts), fill=color, outline=INK, width=5 * K)


def disc(cx, cy, rx, color, ry=None):
    ry = rx if ry is None else ry
    d.ellipse(xy([(cx - rx, cy - ry), (cx + rx, cy + ry)]), fill=color, outline=INK, width=5 * K)


# map grid
for i in range(0, S, 32):
    d.line(xy([(i, 0), (i, S)]), fill=(52, 60, 70, 255), width=2 * K)
    d.line(xy([(0, i), (S, i)]), fill=(52, 60, 70, 255), width=2 * K)

BLUE = (70, 140, 235, 255)
YELLOW = (255, 209, 64, 255)
WHITE = (236, 239, 244, 255)

# protected ground: a painted patch around the base
patch = [(66, 92), (112, 58), (172, 66), (200, 112), (190, 176), (136, 202), (76, 186), (54, 138)]
d.polygon(xy(patch), fill=INK)
d.line(xy(patch + patch[:2]), fill=INK, width=14 * K, joint="curve")
d.polygon(xy(patch), fill=BLUE)
d.line(xy(patch + patch[:2]), fill=BLUE, width=4 * K, joint="curve")

# workbench range: dotted yellow circle
for i in range(16):
    a = math.radians(i * 22.5)
    disc(128 + 110 * math.cos(a), 128 + 110 * math.sin(a), 11, YELLOW)

# your base
shape([(102, 166), (102, 128), (128, 102), (154, 128), (154, 166)], WHITE)

out = Path(__file__).resolve().parent.parent / "package" / "thunderstore" / "icon.png"
out.parent.mkdir(parents=True, exist_ok=True)
img.resize((S, S), Image.LANCZOS).save(out)
print(out)
