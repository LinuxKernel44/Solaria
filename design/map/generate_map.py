#!/usr/bin/env python3
"""Carte 2D du monde (proposition). Déterministe : la même graine redonne la même île.

Le relief calculé ici (hauteur en mètres + biomes) est destiné à servir de base au terrain du jeu.
"""
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage

VERSION = "v2"
SEED = 7
N = 2048                      # pixels de côté
WORLD = 4096.0                # mètres de côté
M = WORLD / N                 # mètres par pixel
rng = np.random.default_rng(SEED)

yy, xx = np.mgrid[0:N, 0:N].astype(np.float32) / N   # coordonnées 0..1, nord en haut


# ---------------------------------------------------------------- bruit
def noise(cells):
    g = rng.random((cells + 3, cells + 3)).astype(np.float32)
    z = ndimage.zoom(g, (N + 2 * N / cells) / (cells + 3), order=3)
    o = int(N / cells)
    return z[o:o + N, o:o + N] * 2 - 1


def fbm(cells, octaves=5, gain=0.5):
    out = np.zeros((N, N), np.float32)
    amp, tot = 1.0, 0.0
    for i in range(octaves):
        out += amp * noise(cells * 2 ** i)
        tot += amp
        amp *= gain
    return out / tot


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


wx, wy = fbm(6), fbm(6)
X, Y = xx + 0.045 * wx, yy + 0.045 * wy          # coordonnées déformées (formes naturelles)


def blob(cx, cy, rx, ry, warped=True):
    px, py = (X, Y) if warped else (xx, yy)
    return np.exp(-(((px - cx) / rx) ** 2 + ((py - cy) / ry) ** 2))


def poly_mask(pts):
    im = Image.new("L", (N, N), 0)
    ImageDraw.Draw(im).polygon([(x * N, y * N) for x, y in pts], fill=255)
    return np.array(im) > 127


# ---------------------------------------------------------------- forme de l'île
coast = [(.13, .20), (.24, .09), (.38, .11), (.50, .06), (.63, .10), (.74, .08), (.85, .16),
         (.84, .27), (.90, .36), (.97, .37), (.975, .43), (.89, .46), (.93, .58), (.92, .74),
         (.84, .86), (.72, .90), (.64, .83), (.57, .76), (.49, .75), (.43, .80), (.37, .91),
         (.24, .94), (.12, .86), (.07, .73), (.11, .61), (.05, .49), (.09, .36), (.07, .28)]
m0 = poly_mask(coast)
sd = (ndimage.distance_transform_edt(m0) - ndimage.distance_transform_edt(~m0)).astype(np.float32) * M
sd = ndimage.map_coordinates(sd, [np.clip(Y * N, 0, N - 1), np.clip(X * N, 0, N - 1)], order=1)
sd += 70 * fbm(24, 4)
land = sd > 0
for cx, cy, r in [(.47, .875, .017), (.535, .905, .011), (.575, .865, .008), (.43, .925, .008)]:  # îlots
    land |= ((X - cx) ** 2 + (Y - cy) ** 2) < (r * (1 + .5 * fbm(40, 3))) ** 2
sd = np.where(land, np.maximum(ndimage.distance_transform_edt(land) * M, 0.5),
              -ndimage.distance_transform_edt(~land) * M).astype(np.float32)

# ---------------------------------------------------------------- relief
MCX, MCY, MR = .675, .628, .078                  # labyrinthe : centre et rayon
maze_r = np.hypot(xx - MCX, yy - MCY)
d = np.clip(sd, 0, None)
h = 2 + 38 * (1 - np.exp(-d / 420))
h += fbm(9, 6) * 22 * smooth(20, 250, d)

ridged = (1 - np.abs(fbm(11, 6, .55))) ** 3
mount = np.maximum.reduce([blob(.40, .20, .11, .085), blob(.54, .17, .12, .09),
                           blob(.67, .21, .09, .08), .55 * blob(.28, .22, .09, .07)])
h += mount * (170 + 520 * ridged) * smooth(0, 260, d)

west_hills = blob(.19, .51, .15, .17)
h += west_hills * (35 + 40 * fbm(16, 4)) * smooth(0, 200, d)
jungle_hills = blob(.20, .76, .11, .10)
h += jungle_hills * (45 + 55 * fbm(14, 5)) * smooth(0, 180, d)

# canyon : plateau en terrasses, entaillé de gorges
plateau = smooth(.25, .65, blob(.815, .735, .085, .085))
ph = 110 + 14 * fbm(20, 3)
h = h * (1 - plateau) + ph * plateau
gorge = smooth(.10, .02, np.abs(fbm(9, 3)) + 0.0)
h -= 75 * gorge * plateau
terr = np.floor(h / 18) * 18 + 18 * smooth(.6, 1, (h / 18) % 1)
h = h * (1 - plateau) + terr * plateau

# marais : plat et bas
marsh = smooth(.2, .7, blob(.775, .235, .085, .075))
h = h * (1 - marsh) + (3 + 1.5 * fbm(40, 3)) * marsh
h = np.where(land, np.maximum(h, 1.2), 0)

flat = smooth(MR + .035, MR, maze_r)
h = h * (1 - flat) + np.median(h[maze_r < MR]) * flat

# lac central
LAKE_LEVEL = 34.0
lake_f = blob(.475, .475, .085, .062) + .7 * blob(.545, .445, .045, .035)
lake = (lake_f > .50) & land
shore = smooth(.12, .50, lake_f) * (1 - plateau)
h = h * (1 - shore) + (LAKE_LEVEL + 1.5) * shore
h = np.where(lake, LAKE_LEVEL - 14 * smooth(.5, 1.1, lake_f), h)


# ---------------------------------------------------------------- rivières
def catmull(pts, n=80):
    p = [pts[0]] + pts + [pts[-1]]
    out = []
    for i in range(1, len(p) - 2):
        p0, p1, p2, p3 = map(np.array, p[i - 1:i + 3])
        for t in np.linspace(0, 1, n, endpoint=False):
            out.append(.5 * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t
                             + (3 * p1 - p0 - 3 * p2 + p3) * t ** 3))
    return np.array(out)


RIVERS = []


def river(pts, w0, w1, mask_im):
    line = catmull(pts, 140)
    t = np.linspace(0, 1, len(line))
    tang = np.gradient(line, axis=0)
    nrm = np.stack([-tang[:, 1], tang[:, 0]], 1)
    nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-9
    wob = .007 * np.sin(t * 41 + rng.random() * 6) + .004 * np.sin(t * 97 + rng.random() * 6)
    line = line + nrm * (wob * np.sin(np.pi * t) ** .3)[:, None]
    RIVERS.append((line.copy(), w0, w1))
    dr = ImageDraw.Draw(mask_im)
    for (x, y), k in zip(line * N, t):
        r = (w0 + (w1 - w0) * k) / M / 2
        dr.ellipse([x - r, y - r, x + r, y + r], fill=255)


rim = Image.new("L", (N, N), 0)
river([(.505, .185), (.47, .25), (.505, .31), (.47, .37), (.485, .43)], 7, 20, rim)      # pics -> lac
river([(.47, .52), (.44, .58), (.47, .64), (.52, .69), (.515, .77)], 18, 34, rim)        # lac -> lagon
river([(.385, .215), (.33, .32), (.29, .43), (.30, .55), (.26, .66), (.29, .76), (.30, .93)], 6, 26, rim)  # jungle
river([(.62, .215), (.69, .24), (.75, .23), (.80, .20), (.87, .19)], 8, 30, rim)         # marais
rv = (np.array(rim) > 127) & land & ~lake
dr_px = ndimage.distance_transform_edt(~rv) * M
h -= 9 * np.exp(-(dr_px / 45) ** 2) * land * ~lake
h = np.where(land, np.maximum(h, 0.8), h)

pools = (fbm(60, 3) > .22) & (marsh > .5) & land
water_in = lake | rv | pools

# ---------------------------------------------------------------- biomes
#        nom                 couleur      graines (x, y, poids)
BIOMES = [
    ("Prairies fleuries",    (139, 199, 78),  [(.47, .55, 1.15), (.57, .48, 1.0), (.42, .42, .9), (.58, .63, 1.0), (.52, .33, .8), (.66, .45, 1.0), (.66, .75, .9)]),
    ("Forêt des grands chênes", (74, 145, 62), [(.22, .26, 1.1), (.31, .36, 1.0), (.14, .31, .9), (.62, .33, .7)]),
    ("Champs de lavande",  (176, 184, 98),  [(.17, .50, 1.6), (.29, .57, 1.25), (.27, .45, 1.1), (.11, .60, 1.2)]),
    ("Jungle tropicale",     (36, 128, 72),   [(.20, .77, 1.2), (.31, .72, .9), (.32, .85, .9)]),
    ("Savane",               (222, 188, 96),  [(.82, .48, .8), (.88, .55, .7)]),
    ("Canyon rouge",         (199, 108, 66),  [(.82, .735, .85), (.87, .69, .6)]),
    ("Marais",               (112, 145, 92),  [(.775, .235, .95)]),
]
score = np.stack([np.min([np.hypot(X - x, Y - y) / w for x, y, w in seeds], axis=0)
                  for _, _, seeds in BIOMES]).astype(np.float32)
wgt = np.exp(-(score - score.min(0)) / .018)
wgt /= wgt.sum(0)
biome = score.argmin(0)

cols = np.array([c for _, c, _ in BIOMES], np.float32)
img = np.einsum("kij,kc->ijc", wgt, cols)
img *= (1 + .10 * fbm(48, 4))[..., None]


def mix(mask, color):
    global img
    a = np.clip(mask, 0, 1)[..., None]
    img = img * (1 - a) + np.array(color, np.float32) * a


# strates du canyon
band = (np.floor(h / 9) % 3)
for k, c in enumerate([(214, 126, 72), (178, 88, 58), (228, 158, 96)]):
    mix(.75 * wgt[5] * (band == k), c)
mix(wgt[5] * gorge * plateau, (128, 64, 48))

# champs de lavande : parcelles en mosaïque, chacune avec sa propre orientation de rangées
seeds = np.array([(x, y) for x in np.arange(.04, .46, .052) for y in np.arange(.32, .72, .052)], np.float32)
seeds += rng.uniform(-.018, .018, seeds.shape).astype(np.float32)
angles = rng.uniform(-1.4, 1.4, len(seeds))
dist = np.stack([np.hypot(X - x, Y - y) for x, y in seeds])
near2 = np.partition(dist, 1, axis=0)[:2]
cell = dist.argmin(0)
ang = angles[cell]
v = -xx * np.sin(ang) + yy * np.cos(ang)
lav = (wgt[2] > .6) & land & ~water_in & (near2[1] - near2[0] > .004) & (rng.random(len(seeds))[cell] > .12)
mix(lav * 1.0, (154, 114, 200))
mix((lav & ((v * N) % 9 < 3.5)) * 1.0, (110, 86, 158))
del dist

# champs cultivés près de la ferme
field_mask = np.zeros((N, N), bool)
for i, c in enumerate([(236, 205, 90), (170, 200, 70), (222, 180, 80), (150, 190, 80)]):
    ox, oy = .583 + .030 * (i % 2), .535 + .026 * (i // 2)
    f = (np.abs(X - ox) < .013) & (np.abs(Y - oy) < .011) & ~water_in
    mix(f * 1.0, c)
    field_mask |= f & land
    mix((f & ((xx * N) % 8 < 2)) * .25, (90, 110, 40))

# altitude
alt = h + 25 * fbm(40, 4)
mix(smooth(95, 160, alt) * (1 - plateau) * smooth(.15, .4, mount), (62, 112, 74))
mix(smooth(230, 310, alt), (150, 138, 120))
mix(smooth(420, 480, alt), (248, 250, 255))

# plages (falaises autour du phare et au nord)
cliff = np.maximum(blob(.95, .40, .06, .06), blob(.50, .07, .16, .04))
beach_w = 34 + 55 * blob(.50, .79, .14, .08) + 16 * fbm(30, 3)
mix(((sd > 0) & (sd < beach_w) & (cliff < .4) & (marsh < .4)) * 1.0, (247, 226, 164))
mix(((sd > 0) & (sd < 22) & (cliff >= .4)) * 1.0, (140, 128, 112))

# ---------------------------------------------------------------- labyrinthe
CELL, WALL = 9, 3
rad = int(MR * N // CELL)
cells = [(i, j) for i in range(-rad, rad + 1) for j in range(-rad, rad + 1) if np.hypot(i, j) <= rad]
inside = set(cells)
court = {c for c in cells if np.hypot(*c) <= 2.3}
opened, seen, stack = set(), {(0, 0)}, [(0, 0)]
while stack:
    i, j = stack[-1]
    nb = [n for n in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)) if n in inside and n not in seen]
    if not nb:
        stack.pop()
        continue
    n = nb[rng.integers(len(nb))]
    opened.add(frozenset([(i, j), n]))
    seen.add(n)
    stack.append(n)
assert seen == inside                            # tout le labyrinthe est atteignable
gates = {((0, -rad), (0, -rad - 1)), ((0, rad), (0, rad + 1)), ((-rad, 0), (-rad - 1, 0)), ((rad, 0), (rad + 1, 0))}
MAZE_WALLS = set()
floor_im, wall_im = Image.new("L", (N, N), 0), Image.new("L", (N, N), 0)
fd, wd = ImageDraw.Draw(floor_im), ImageDraw.Draw(wall_im)
ox, oy = MCX * N - CELL / 2, MCY * N - CELL / 2
for i, j in cells:
    x0, y0 = ox + i * CELL, oy + j * CELL
    fd.rectangle([x0 - 1, y0 - 1, x0 + CELL + 1, y0 + CELL + 1], fill=255)
for i, j in cells:
    x0, y0 = ox + i * CELL, oy + j * CELL
    for n, seg in (((i + 1, j), (x0 + CELL, y0, x0 + CELL, y0 + CELL)), ((i - 1, j), (x0, y0, x0, y0 + CELL)),
                   ((i, j + 1), (x0, y0 + CELL, x0 + CELL, y0 + CELL)), ((i, j - 1), (x0, y0, x0 + CELL, y0))):
        link = frozenset([(i, j), n])
        if link in opened or ((i, j), n) in gates or ((i, j) in court and n in court):
            continue
        MAZE_WALLS.add(tuple(round(float(q), 1) for q in seg))
        wd.rectangle([seg[0] - 1, seg[1] - 1, seg[2] + 1, seg[3] + 1], fill=255)
maze_floor = np.array(floor_im) > 127
maze_wall = np.array(wall_im) > 127
mix(maze_floor * 1.0, (222, 206, 158))
mix(np.roll(maze_wall, (4, 4), (0, 1)) & maze_floor, (138, 126, 96))     # ombre des haies
mix(maze_wall * 1.0, (38, 108, 52))
mix((maze_wall & (fbm(200, 2) > .15)) * .8, (84, 158, 68))

# ---------------------------------------------------------------- ombrage (soleil au nord-ouest)
gy, gx = np.gradient(ndimage.gaussian_filter(h, 1.2), M)
z = 1.6
nrm = np.sqrt(1 + (z * gx) ** 2 + (z * gy) ** 2)
sun = np.array([-.55, -.55, .63])
lum = (-z * gx * sun[0] - z * gy * sun[1] + sun[2]) / nrm
shade = np.clip(1 + .72 * (lum - sun[2]), .55, 1.32)
img = np.where(land[..., None], img * shade[..., None], img)

# ---------------------------------------------------------------- eau
depth = np.clip(-sd, 0, None)
sea = np.zeros((N, N, 3), np.float32)
stops = [0, 14, 70, 180, 520]
for ch, vals in enumerate([(178, 84, 40, 28, 18), (238, 214, 172, 124, 88), (226, 214, 208, 184, 148)]):
    sea[..., ch] = np.interp(depth, stops, vals)
lagoon = blob(.51, .86, .15, .11)[..., None]
sea = sea * (1 - lagoon * .8) + np.array((70, 224, 208), np.float32) * lagoon * .8
sea *= (1 + .035 * fbm(70, 3))[..., None]
img = np.where(land[..., None], img, sea)
mix(((depth > 3) & (depth < 9)) * .55, (255, 255, 255))          # écume
reef = np.abs(np.hypot((X - .505) / 1.25, Y - .80) - .145) < .006
mix((reef & ~land & (Y > .83) & (fbm(50, 3) > -.15)) * .8, (196, 246, 220))
mix(water_in * 1.0, (58, 170, 218))
mix((lake & (lake_f > .80)) * .6, (32, 128, 196))

canvas = Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB").convert("RGBA")


# ---------------------------------------------------------------- végétation
def stamp(kind, r, col):
    s = 4
    R = r * s
    im = Image.new("RGBA", (R * 5, R * 5), (0, 0, 0, 0))
    dr = ImageDraw.Draw(im)
    c = R * 2
    lite = tuple(min(255, int(v * 1.35)) for v in col)
    dr.ellipse([c - R * .7, c - R * .5, c + R * 1.5, c + R * 1.4], fill=(20, 40, 30, 85))
    if kind == "round":
        dr.ellipse([c - R, c - R, c + R, c + R], fill=col)
        dr.ellipse([c - R * .65, c - R * .7, c + R * .25, c + R * .15], fill=lite)
    elif kind in ("pine", "palm"):
        n, inner = (7, .5) if kind == "pine" else (6, .18)
        k = 1.0 if kind == "pine" else 1.45
        pts = [(c + np.cos(a) * R * (k if i % 2 == 0 else inner),
                c + np.sin(a) * R * (k if i % 2 == 0 else inner))
               for i, a in enumerate(np.linspace(0, 2 * np.pi, n * 2, endpoint=False))]
        dr.polygon(pts, fill=col)
        dr.ellipse([c - R * .25, c - R * .25, c + R * .25, c + R * .25], fill=lite)
    else:                                                        # acacia : large et plat
        dr.ellipse([c - R * 1.5, c - R * .9, c + R * 1.5, c + R * .7], fill=col)
        dr.ellipse([c - R, c - R * .8, c + R * .4, c], fill=lite)
    return im.resize((r * 5, r * 5), Image.LANCZOS)


STAMPS = {
    "chene": [stamp("round", r, c) for r in (5, 6, 7) for c in [(46, 112, 48), (62, 130, 50), (88, 140, 46)]],
    "pin": [stamp("pine", r, c) for r in (5, 6) for c in [(34, 82, 60), (44, 96, 66)]],
    "jungle": [stamp("round", r, c) for r in (6, 7, 9) for c in [(20, 100, 56), (30, 124, 60), (58, 138, 50)]],
    "palmier": [stamp("palm", r, c) for r in (6, 7) for c in [(36, 140, 62), (70, 156, 54)]],
    "olivier": [stamp("round", r, c) for r in (3, 4) for c in [(112, 134, 92), (96, 122, 80)]],
    "acacia": [stamp("acacia", r, c) for r in (4, 5) for c in [(122, 134, 52), (146, 140, 56)]],
    "saule": [stamp("round", r, c) for r in (4, 5) for c in [(96, 138, 72), (74, 118, 70)]],
    "buisson": [stamp("round", r, c) for r in (2, 3) for c in [(130, 100, 56), (110, 120, 60)]],
}

STEP = 13
dense = fbm(18, 4)
ferme = blob(.60, .55, .045, .04)
village = blob(.425, .545, .030, .026)
for j in range(N // STEP):
    for i in range(N // STEP):
        px = int(i * STEP + rng.integers(0, STEP))
        py = int(j * STEP + rng.integers(0, STEP))
        if not (0 <= px < N and 0 <= py < N):
            continue
        if maze_r[py, px] < MR + .012 or not land[py, px] or water_in[py, px] or sd[py, px] < 18 or ferme[py, px] > .35 or village[py, px] > .4:
            continue
        a, b, dn = alt[py, px], biome[py, px], dense[py, px]
        roll = rng.random()
        kind = None
        if a > 280:
            continue
        if a > 105 and mount[py, px] > .3:
            kind = "pin" if roll < .75 else None
        elif sd[py, px] < 75 and b in (0, 3, 4) and cliff[py, px] < .4:
            kind = "palmier" if roll < .28 else None
        elif b == 0:
            kind = "chene" if roll < (.45 if dn > .2 else .02) else None
        elif b == 1:
            kind = ("chene" if roll < .72 else "pin") if roll < .9 and dn > -.45 else None
        elif b == 2:
            field = lav[py, px]
            kind = None if field else ("olivier" if roll < .22 else "pin" if roll < .28 else None)
        elif b == 3:
            kind = "jungle" if roll < .82 else "palmier" if roll < .94 else None
        elif b == 4:
            kind = "acacia" if roll < .07 else "buisson" if roll < .14 else None
        elif b == 5:
            kind = "buisson" if roll < .07 else None
        elif b == 6:
            kind = "saule" if roll < .30 else None
        if kind:
            t = STAMPS[kind][rng.integers(len(STAMPS[kind]))]
            canvas.alpha_composite(t, (max(px - t.width // 2, 0), max(py - t.height // 2, 0)))

dr = ImageDraw.Draw(canvas, "RGBA")
for _ in range(9000):                                            # fleurs
    px, py = rng.integers(0, N, 2)
    if maze_r[py, px] > MR + .012 and biome[py, px] == 0 and land[py, px] and not water_in[py, px] and sd[py, px] > 60 and alt[py, px] < 90 and dense[py, px] < .05:
        c = [(255, 236, 90), (255, 255, 255), (244, 110, 150), (255, 150, 60)][rng.integers(4)]
        dr.ellipse([px, py, px + 3, py + 3], fill=c)


# ---------------------------------------------------------------- chemins, constructions
def P(x, y):
    return (x * N, y * N)


PATH_IM = Image.new("L", (N, N), 0)


def path(pts):
    line = catmull(pts, 90)
    ImageDraw.Draw(PATH_IM).line([P(*q) for q in line], fill=255, width=3, joint="curve")
    for i in range(0, len(line) - 6, 9):
        seg = [P(*q) for q in line[i:i + 6]]
        dr.line(seg, fill=(92, 60, 36, 255), width=7)
        dr.line(seg, fill=(240, 214, 160, 255), width=4)


V = (.425, .545)
path([V, (.50, .555), (.585, .535), (.68, .50), (.80, .495)])                    # ferme -> safari\npath([(.68, .50), (.675, .545)])                                                # entrée du labyrinthe
path([(.80, .495), (.85, .45), (.90, .415), (.945, .405)])                     # phare
path([(.80, .495), (.785, .58), (.785, .66), (.825, .72)])                     # canyon
path([(.68, .50), (.735, .39), (.765, .285)])                                 # marais
path([V, (.36, .50), (.27, .50), (.19, .49)])                                  # lavande
path([(.36, .50), (.33, .62), (.25, .68), (.19, .74)])                         # ruines
path([V, (.415, .65), (.455, .74)])                                            # port
path([V, (.40, .45), (.42, .36), (.45, .29), (.505, .255), (.56, .22)])        # refuge


def house(x, y, roof=(204, 76, 52), s=8):
    px, py = P(x, y)
    dr.rectangle([px - s + 4, py - s + 5, px + s + 4, py + s + 5], fill=(20, 30, 30, 90))
    dr.rectangle([px - s, py - s * .7, px + s, py + s * .7], fill=roof, outline=(90, 40, 30))
    dr.line([px - s, py, px + s, py], fill=(255, 190, 160), width=2)


for dx, dy in [(-.018, -.004), (-.006, -.014), (.008, .002), (-.010, .012), (.014, .016), (-.024, .014), (.002, .026)]:
    house(V[0] + dx, V[1] + dy)
house(.562, .515, (176, 58, 46), 11)
house(.556, .555, (226, 226, 226), 6)                                          # moulin
for a in (0, np.pi / 2):
    cx, cy = P(.556, .555)
    dr.line([cx - 18 * np.cos(a + .6), cy - 18 * np.sin(a + .6), cx + 18 * np.cos(a + .6), cy + 18 * np.sin(a + .6)],
            fill=(250, 250, 250), width=4)
for x, y in [(.762, .268), (.778, .272), (.771, .256)]:
    house(x, y, (150, 112, 70), 6)                                             # pilotis
for x, y in [(.800, .488), (.816, .510)]:
    house(x, y, (226, 206, 160), 7)                                            # camp safari
for x, y in [(.452, .742), (.437, .752)]:
    house(x, y, (80, 128, 186), 7)                                             # port
cx, cy = P(.462, .765)
dr.line([cx, cy, cx + 8, cy + 56], fill=(130, 92, 56), width=9)                # ponton
house(.56, .22, (130, 80, 50), 9)                                              # refuge
for x, y in [(.185, .735), (.197, .742), (.180, .750), (.200, .725)]:
    px, py = P(x, y)
    dr.rectangle([px - 7, py - 7, px + 7, py + 7], fill=(178, 176, 150), outline=(96, 94, 80), width=2)
px, py = P(.95, .405)
dr.ellipse([px - 13, py - 13, px + 13, py + 13], fill=(250, 250, 250), outline=(190, 40, 40), width=6)
px, py = P(.825, .72)
dr.arc([px - 24, py - 18, px + 24, py + 30], 180, 360, fill=(116, 52, 34), width=12)
px, py = P(.585, .862)
dr.polygon([(px - 26, py + 22), (px + 14, py + 8), (px + 20, py + 18), (px - 16, py + 32)], fill=(110, 76, 48))
dr.line([px - 4, py + 18, px - 10, py - 6], fill=(80, 56, 36), width=4)        # épave

# ---------------------------------------------------------------- grille et textes
BOLD = "/usr/share/fonts/noto/NotoSans-Bold.ttf"
REG = "/usr/share/fonts/noto/NotoSans-Regular.ttf"
ITAL = "/usr/share/fonts/noto/NotoSerif-BoldItalic.ttf"


def font(p, s):
    return ImageFont.truetype(p, s)


for k in range(1, 8):                                            # grille 512 m
    t = k * N / 8
    dr.line([t, 0, t, N], fill=(255, 255, 255, 55), width=2)
    dr.line([0, t, N, t], fill=(255, 255, 255, 55), width=2)
for k in range(8):
    t = (k + .5) * N / 8
    dr.text((t, 24), "ABCDEFGH"[k], font=font(BOLD, 34), fill="white", anchor="mm", stroke_width=3, stroke_fill=(20, 50, 60))
    dr.text((24, t), str(k + 1), font=font(BOLD, 34), fill="white", anchor="mm", stroke_width=3, stroke_fill=(20, 50, 60))


def label(x, y, text, size, f=ITAL, fill=(255, 255, 255)):
    dr.multiline_text(P(x, y), text, font=font(f, size), fill=fill, anchor="mm", align="center",
                      stroke_width=4, stroke_fill=(24, 44, 36), spacing=2)


label(.475, .130, "LES PICS BLANCS", 52)
label(.195, .235, "Forêt des\nGrands Chênes", 44)
label(.175, .455, "Champs de\nLavande", 52)
label(.215, .835, "Jungle\nÉmeraude", 46)
label(.475, .478, "Lac Miroir", 40, fill=(220, 244, 255))
label(.595, .390, "Grandes Prairies", 44)
label(.870, .545, "Savane", 40)
label(.675, .735, "Grand Labyrinthe", 42)
label(.820, .830, "Canyon Rouge", 40)
label(.755, .165, "Marais des Lucioles", 38)
label(.565, .945, "Lagon Turquoise", 44, fill=(225, 255, 250))

POIS = [
    (1, .425, .510, "Village des Rives", "point de départ"),
    (2, .585, .585, "Ferme et moulin", "cultures, animaux"),
    (3, .560, .252, "Refuge du Pic", "vue sur toute l'île"),
    (4, .505, .315, "Cascade des Brumes", "grotte derrière l'eau"),
    (5, .160, .745, "Ruines anciennes", "temple à explorer"),
    (6, .415, .755, "Port de pêche", "barques et ponton"),
    (7, .618, .862, "Épave", "plongée dans le lagon"),
    (8, .950, .372, "Phare de la Pointe", "falaises"),
    (9, .815, .462, "Camp safari", "tour d'observation"),
    (10, .855, .710, "Arche Rouge", "gorges et escalade"),
    (11, .775, .295, "Village sur pilotis", "pontons dans le marais"),
    (12, .375, .230, "Grotte de cristal", "souterrain"),
    (13, .675, .628, "Cœur du labyrinthe", "trésor au centre"),
]
for n, x, y, *_ in POIS:
    px, py = P(x, y)
    dr.ellipse([px - 23, py - 23, px + 23, py + 23], fill=(255, 206, 40), outline=(60, 34, 10), width=4)
    dr.text((px, py - 1), str(n), font=font(BOLD, 27), fill=(50, 28, 6), anchor="mm")

# échelle
x0, y0 = 70, N - 66
dr.rounded_rectangle([x0 - 22, y0 - 52, x0 + 1000 / M + 30, y0 + 30], 12, fill=(16, 36, 46, 185))
for k in range(4):
    dr.rectangle([x0 + k * 250 / M, y0, x0 + (k + 1) * 250 / M, y0 + 12], fill="white" if k % 2 == 0 else (30, 30, 30), outline="white")
dr.text((x0, y0 - 26), "0", font=font(BOLD, 24), fill="white", anchor="lm")
dr.text((x0 + 1000 / M, y0 - 26), "1 km", font=font(BOLD, 24), fill="white", anchor="rm")

# ---------------------------------------------------------------- légende
W = 700
sheet = Image.new("RGB", (N + W, N), (247, 243, 232))
sheet.paste(canvas.convert("RGB"), (0, 0))
s = ImageDraw.Draw(sheet)
ink = (34, 48, 44)
x = N + 44
s.text((x, 40), "L'ÎLE DU SOLEIL", font=font(ITAL, 56), fill=ink)
s.text((x, 118), f"Proposition de carte {VERSION} · nom provisoire", font=font(REG, 28), fill=ink)
s.text((x, 156), f"4,1 × 4,1 km · 1 case = 512 m · point culminant {int(h.max())} m", font=font(REG, 26), fill=ink)

y = 226
s.text((x, y), "Lieux", font=font(BOLD, 36), fill=ink)
y += 62
for n, _, _, name, desc in POIS:
    s.ellipse([x, y, x + 46, y + 46], fill=(255, 206, 40), outline=(60, 34, 10), width=3)
    s.text((x + 23, y + 22), str(n), font=font(BOLD, 25), fill=(50, 28, 6), anchor="mm")
    s.text((x + 64, y - 4), name, font=font(BOLD, 29), fill=ink)
    s.text((x + 64, y + 30), desc, font=font(REG, 23), fill=(96, 106, 100))
    y += 67

y += 10
s.text((x, y), "Biomes", font=font(BOLD, 36), fill=ink)
y += 62
legend = [(c, n) for n, c, _ in BIOMES]
legend += [((38, 108, 52), "Grand labyrinthe de haies"), ((62, 112, 74), "Forêt de pins d'altitude"), ((248, 250, 255), "Sommets enneigés"),
           ((247, 226, 164), "Plages de sable"), ((70, 224, 208), "Lagon et récif")]
for c, n in legend:
    s.rounded_rectangle([x, y, x + 46, y + 32], 6, fill=c, outline=ink, width=2)
    s.text((x + 64, y - 3), n, font=font(REG, 27), fill=ink)
    y += 43
s.text((x, y + 18), "Tirets clairs : chemins de terre", font=font(REG, 25), fill=ink)

out = Path(__file__).resolve().parent / f"carte_{VERSION}.png"
sheet.save(out, optimize=True)
print(out, sheet.size, f"h_max={h.max():.0f} m", f"terre={land.mean() * WORLD ** 2 / 1e6:.1f} km2")

path_mask = ndimage.gaussian_filter((np.array(PATH_IM) > 127).astype(np.float32), .8)
import export_world
export_world.export(globals())
