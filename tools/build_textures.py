#!/usr/bin/env python3
"""Fabrique les textures du jeu à partir des matières CC0 d'ambientCG (https://ambientcg.com).

Usage : build_textures.py <dossier contenant les JPG extraits>
Sortie : Solaria/Assets/Textures/{Terrain,Surface,Foliage}
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageEnhance, ImageFilter
from scipy import ndimage

SRC = Path(sys.argv[1])
OUT = Path(__file__).resolve().parents[1] / "Solaria" / "Assets" / "Textures"
rng = np.random.default_rng(11)


def load(name, kind, size):
    return Image.open(SRC / f"{name}_1K-JPG_{kind}.jpg").convert("RGB").resize((size, size), Image.LANCZOS)


def tone(im, mul=(1, 1, 1), sat=1.0, gamma=1.0):
    a = (np.asarray(im, np.float32) / 255) ** gamma * np.array(mul, np.float32)
    return ImageEnhance.Color(Image.fromarray((np.clip(a, 0, 1) * 255).astype(np.uint8))).enhance(sat)


# l'ordre de ces listes est celui des couches dans le jeu
TERRAIN = [  # herbe, sous-bois, sable, herbe sèche, roche, roche rouge, neige, terre
    ("Grass001", dict(mul=(1.12, 1.18, .95), sat=1.1)),
    ("Ground037", dict(mul=(1.05, 1.12, .95))),
    ("Ground054", dict(mul=(1.18, 1.10, .92))),
    ("Grass004", dict(mul=(1.35, 1.12, .72), sat=.9)),
    ("Rock030", dict(mul=(1.05, 1.03, 1.0))),
    ("Rock023", dict(mul=(1.30, .80, .58), sat=1.2)),
    ("Snow006", dict(mul=(1.04, 1.06, 1.10))),
    ("Ground048", dict(mul=(1.05, .95, .82))),
]
SURFACE = [  # écorce, planches, tuiles, enduit, briques, pierre
    ("Bark012", {}), ("Planks012", {}), ("RoofingTiles006", dict(sat=1.15)),
    ("PaintedPlaster017", dict(mul=(1.08, 1.05, .98))), ("Bricks090", {}), ("Rock023", {}),
]

for folder, table in (("Terrain", TERRAIN), ("Surface", SURFACE)):
    (OUT / folder).mkdir(parents=True, exist_ok=True)
    for i, (name, t) in enumerate(table):
        tone(load(name, "Color", 1024), **t).save(OUT / folder / f"{i:02d}_c.jpg", quality=90)
        load(name, "NormalGL", 1024).save(OUT / folder / f"{i:02d}_n.jpg", quality=92)


# ------------------------------------------------------------------ feuillages
def leaves(name):
    """Découpe les feuilles d'une planche, chacune redressée tige vers le bas."""
    c = Image.open(SRC / f"{name}_1K-JPG_Color.jpg").convert("RGB")
    a = Image.open(SRC / f"{name}_1K-JPG_Opacity.jpg").convert("L")
    lab, n = ndimage.label(np.asarray(a) > 100)
    out = []
    for sl in ndimage.find_objects(lab):
        if (sl[0].stop - sl[0].start) * (sl[1].stop - sl[1].start) < 3000:
            continue
        box = (sl[1].start, sl[0].start, sl[1].stop, sl[0].stop)
        leaf = c.crop(box).convert("RGBA")
        leaf.putalpha(a.crop(box))
        if name == "LeafSet019":                       # rameaux couchés : pointe vers le haut
            leaf = leaf.rotate(90, expand=True)
        out.append(leaf)
    assert out, name
    return out


def paste(canvas, leaf, cx, cy, length, angle, light=1.0):
    """Feuille de longueur donnée, base en (cx, cy), pointant selon angle (0 = haut, sens horaire)."""
    k = length / leaf.height
    l = leaf.resize((max(1, int(leaf.width * k)), max(1, int(length))), Image.LANCZOS)
    if light != 1.0:
        al = l.getchannel("A")
        l = ImageEnhance.Brightness(l.convert("RGB")).enhance(light).convert("RGBA")
        l.putalpha(al)
    pad = Image.new("RGBA", (l.width, l.height * 2), (0, 0, 0, 0))
    pad.paste(l, (0, 0))
    r = pad.rotate(-angle, expand=True, resample=Image.BICUBIC)
    canvas.alpha_composite(r, (int(cx - r.width / 2), int(cy - r.height / 2))) if 0 <= cx < canvas.width and 0 <= cy < canvas.height else None


def cluster(name, count, length, mul=(1, 1, 1), droop=False, flat=1.0):
    S = 1024
    cv = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    dr = ImageDraw.Draw(cv)
    for a in np.linspace(0, 2 * np.pi, 7, endpoint=False):           # brindilles
        dr.line([S / 2, S / 2, S / 2 + np.cos(a) * S * .3, S / 2 + np.sin(a) * S * .3 * flat], fill=(96, 72, 46, 255), width=9)
    lv = leaves(name)
    for i in range(count):
        r = np.sqrt(rng.random()) * S * .36
        a = rng.random() * 2 * np.pi
        x, y = S / 2 + np.cos(a) * r, S / 2 + np.sin(a) * r * flat
        ang = 180 + rng.uniform(-25, 25) if droop else np.degrees(a) + 90 + rng.uniform(-50, 50)
        paste(cv, lv[rng.integers(len(lv))], x, y, length * rng.uniform(.75, 1.15), ang, .62 + .55 * i / count)
    return tint_rgba(cv, mul)


def tint_rgba(im, mul):
    a = np.asarray(im, np.float32).copy()
    a[..., :3] *= np.array(mul, np.float32)
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGBA")


def palm():
    S = 1024
    cv = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    lv = leaves("LeafSet003")
    for i in range(46):
        t = i / 46
        y = S * (.97 - .9 * t)
        ln = S * .46 * np.sin(np.pi * (.12 + .82 * t))
        for side in (-1, 1):
            paste(cv, lv[rng.integers(len(lv))].resize((110, 620)), S / 2, y, ln, side * (68 - 40 * t) + rng.uniform(-5, 5), .85 + .3 * t)
    ImageDraw.Draw(cv).line([S / 2, S, S / 2, S * .06], fill=(150, 140, 70, 255), width=16)
    return tint_rgba(cv, (.85, 1.15, .8))


def blades(n, color, tip, spread, height, width, seeds=None, stem=False):
    S = 1024
    cv = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    dr = ImageDraw.Draw(cv)
    for _ in range(n):
        x0 = S / 2 + rng.uniform(-spread, spread) * S * .5
        h = S * height * rng.uniform(.55, 1.0)
        bend = rng.uniform(-.18, .18) * S + (x0 - S / 2) * .35
        sh = rng.uniform(.75, 1.2)
        pts = []
        for t in np.linspace(0, 1, 14):
            pts.append((x0 + bend * t * t, S - h * t, width * (1 - t * .92) * (1 if not stem else .5), t))
        for (ax, ay, aw, at), (bx, by, bw, _) in zip(pts, pts[1:]):
            col = tuple(int(min(255, (color[k] * (1 - at) + tip[k] * at) * sh)) for k in range(3)) + (255,)
            dr.polygon([(ax - aw, ay), (ax + aw, ay), (bx + bw, by), (bx - bw, by)], fill=col)
        if seeds:
            bx, by = pts[-1][0], pts[-1][1]
            for k in range(seeds[1]):
                ox, oy = rng.uniform(-13, 13), k * 13 + rng.uniform(-4, 4)
                v = rng.uniform(.8, 1.25)
                c = tuple(int(min(255, q * v)) for q in seeds[0]) + (255,)
                dr.ellipse([bx + ox - 13, by + oy - 10, bx + ox + 13, by + oy + 10], fill=c)
    return cv


def flowers():
    cv = blades(60, (58, 110, 36), (130, 180, 60), .55, .5, 9)
    dr = ImageDraw.Draw(cv)
    for _ in range(26):
        x, y = rng.uniform(180, 844), rng.uniform(380, 700)
        col = [(255, 232, 70), (250, 250, 250), (236, 90, 140), (255, 140, 50), (130, 110, 240)][rng.integers(5)]
        dr.line([x, y, x + rng.uniform(-30, 30), 1020], fill=(60, 110, 40, 255), width=7)
        for a in np.linspace(0, 2 * np.pi, 7, endpoint=False):
            dr.ellipse([x + np.cos(a) * 28 - 22, y + np.sin(a) * 22 - 18, x + np.cos(a) * 28 + 22, y + np.sin(a) * 22 + 18], fill=col + (255,))
        dr.ellipse([x - 17, y - 14, x + 17, y + 14], fill=(240, 180, 30, 255))
    return cv


def hedge():
    """Mur de feuilles opaque et raccordable."""
    S = 1024
    cv = Image.new("RGBA", (S * 2, S * 2), (26, 58, 24, 255))
    lv = leaves("LeafSet024")
    pos = rng.uniform(0, S, (1500, 2))
    ang = rng.uniform(0, 360, 1500)
    for i, ((x, y), a) in enumerate(zip(pos, ang)):
        leaf = lv[i % len(lv)]
        light = .5 + .7 * i / len(pos)
        for dx in (0, S):                      # répété en damier pour le raccord
            for dy in (0, S):
                paste(cv, leaf, x + dx + S // 4, y + dy + S // 4, 120, a, light)
    return tint_rgba(cv.crop((S // 2, S // 2, S // 2 + S, S // 2 + S)), (.85, 1.05, .75))


FOLIAGE = [
    cluster("LeafSet024", 190, 175, (.95, 1.08, .8)),                 # 0 chêne
    cluster("LeafSet019", 70, 420, (.8, .95, .9), flat=.8),           # 1 pin
    cluster("LeafSet017", 120, 230, (.8, 1.1, .7)),                   # 2 jungle
    cluster("LeafSet003", 230, 150, (.95, 1.0, 1.05)),                # 3 olivier
    palm(),                                                           # 4 palme
    cluster("LeafSet003", 330, 95, (1.15, 1.12, .6), flat=.55),       # 5 acacia
    cluster("LeafSet003", 190, 190, (1.05, 1.15, .7), droop=True),    # 6 saule
    blades(150, (56, 105, 28), (176, 214, 82), .8, .92, 11),          # 7 herbe
    blades(70, (92, 128, 84), (110, 140, 100), .7, .9, 8, seeds=((142, 98, 208), 16), stem=True),  # 8 lavande
    flowers(),                                                        # 9 fleurs
    hedge(),                                                          # 10 haie
    blades(45, (86, 120, 46), (190, 180, 100), .55, .98, 13, seeds=((132, 84, 48), 9)),            # 11 roseaux
    blades(110, (170, 140, 60), (236, 212, 128), .8, .82, 10),        # 12 herbe sèche
    cluster("LeafSet024", 190, 175, (1.0, 1.05, .75)),                # 13 pommier (les fruits sont ajoutés ensuite)
]
apple = ImageDraw.Draw(FOLIAGE[13])
for _ in range(16):
    x, y = rng.uniform(250, 774), rng.uniform(250, 774)
    apple.ellipse([x - 30, y - 30, x + 30, y + 30], fill=(205, 40, 32, 255))
    apple.ellipse([x - 17, y - 19, x - 2, y - 5], fill=(250, 150, 110, 255))

(OUT / "Foliage").mkdir(parents=True, exist_ok=True)
for i, im in enumerate(FOLIAGE):
    im = im.resize((512, 512), Image.LANCZOS)
    a = np.asarray(im).copy()
    # couleur étalée sous la transparence pour éviter les liserés sombres aux niveaux de mipmap
    solid = a[..., 3] > 128
    iy, ix = ndimage.distance_transform_edt(~solid, return_distances=False, return_indices=True)
    a[..., :3] = a[iy, ix, :3]
    Image.fromarray(a, "RGBA").save(OUT / "Foliage" / f"{i:02d}.png", optimize=True)

sheet = Image.new("RGB", (512 * 7, 512 * 2), (150, 190, 235))
for i in range(len(FOLIAGE)):
    im = Image.open(OUT / "Foliage" / f"{i:02d}.png")
    sheet.paste(im, ((i % 7) * 512, (i // 7) * 512), im)
if len(sys.argv) > 2:
    sheet.resize((1792, 512)).save(sys.argv[2])
print("textures ->", OUT)
