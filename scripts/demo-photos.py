"""Paints made-up landscape photos for the screenshots in the README.

Usage: python scripts/demo-photos.py <folder>
Writes JPEG files only; their metadata is given by e2e/shots.mjs with ExifTool.
"""
import math
import random
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

W, H = 1200, 800


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))


def sky(draw, top, bottom, horizon=H):
    for y in range(horizon):
        draw.line([(0, y), (W, y)], fill=lerp(top, bottom, y / max(horizon - 1, 1)))


def ridge(draw, rnd, base, rough, color, step=40):
    pts, y = [(0, H)], base
    for x in range(0, W + step, step):
        y = max(60, min(H - 20, y + rnd.uniform(-rough, rough)))
        pts.append((x, y))
    pts.append((W, H))
    draw.polygon(pts, fill=color)


def sun(img, x, y, r, color):
    glow = Image.new("RGBA", img.size, (0, 0, 0, 0))
    g = ImageDraw.Draw(glow)
    for i in range(6, 0, -1):
        g.ellipse([x - r * i / 2, y - r * i / 2, x + r * i / 2, y + r * i / 2], fill=color + (18,))
    g.ellipse([x - r, y - r, x + r, y + r], fill=color + (255,))
    img.alpha_composite(glow.filter(ImageFilter.GaussianBlur(6)))


def trees(draw, rnd, y0, color, n):
    for _ in range(n):
        x, h = rnd.uniform(0, W), rnd.uniform(60, 160)
        y = y0 + rnd.uniform(0, 80)
        draw.polygon([(x, y - h), (x - h / 4, y), (x + h / 4, y)], fill=color)


def water(img, horizon, tint):
    top = img.crop((0, 2 * horizon - H, W, horizon)).transpose(Image.FLIP_TOP_BOTTOM).filter(ImageFilter.GaussianBlur(3))
    top = Image.blend(top, Image.new("RGBA", top.size, tint + (255,)), 0.35)
    img.paste(top, (0, horizon))


SCENES = {
    "mountains": dict(top=(86, 140, 205), bottom=(200, 222, 240), sun=None, ridges=[(330, 70, (120, 135, 160)), (430, 50, (80, 100, 120)), (560, 30, (52, 74, 66))]),
    "sunset": dict(top=(48, 54, 110), bottom=(250, 150, 90), sun=((255, 214, 140), 0.62), ridges=[(520, 25, (70, 50, 80)), (620, 15, (40, 30, 50))], lake=True),
    "lake": dict(top=(120, 170, 220), bottom=(225, 236, 245), sun=((255, 250, 225), 0.25), ridges=[(380, 40, (90, 120, 140)), (460, 25, (50, 90, 70))], lake=True, trees=(40, 70, 50)),
    "forest": dict(top=(170, 200, 210), bottom=(230, 235, 225), sun=None, ridges=[(420, 30, (110, 140, 120)), (520, 20, (60, 100, 70))], trees=(30, 60, 40)),
    "desert": dict(top=(90, 150, 220), bottom=(240, 220, 190), sun=((255, 245, 210), 0.2), ridges=[(520, 35, (214, 160, 100)), (620, 20, (190, 130, 80))]),
    "dusk": dict(top=(25, 30, 60), bottom=(150, 90, 120), sun=((255, 200, 180), 0.55), ridges=[(470, 45, (60, 50, 80)), (580, 20, (30, 28, 45))], lake=True),
    "sea": dict(top=(100, 170, 230), bottom=(210, 235, 250), sun=((255, 252, 235), 0.18), ridges=[(560, 6, (40, 110, 150))], lake=True),
    "hills": dict(top=(140, 190, 235), bottom=(235, 240, 235), sun=((255, 250, 230), 0.3), ridges=[(450, 35, (140, 170, 90)), (540, 30, (100, 145, 70)), (640, 20, (70, 115, 55))]),
}


def paint(kind, seed, path):
    rnd = random.Random(seed)
    s = SCENES[kind]
    img = Image.new("RGBA", (W, H))
    d = ImageDraw.Draw(img)
    sky(d, s["top"], s["bottom"])
    if s.get("sun"):
        color, height = s["sun"]
        sun(img, rnd.uniform(0.2, 0.8) * W, H * height * 0.8, rnd.uniform(34, 50), color)
        d = ImageDraw.Draw(img)
    for base, rough, color in s["ridges"]:
        shift = rnd.uniform(-30, 30)
        ridge(d, rnd, base + shift, rough, color)
    if s.get("trees"):
        trees(d, rnd, int(H * 0.62), s["trees"], 60)
    if s.get("lake"):
        water(img, int(H * 0.7), s["bottom"])
    img = img.convert("RGB").filter(ImageFilter.GaussianBlur(0.6))
    img.save(path, quality=88)


if __name__ == "__main__":
    out = Path(sys.argv[1])
    out.mkdir(parents=True, exist_ok=True)
    for i, kind in enumerate(SCENES):
        for j in range(3):
            paint(kind, i * 10 + j, out / f"{kind}-{j}.jpg")
