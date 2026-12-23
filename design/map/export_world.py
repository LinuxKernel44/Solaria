"""Exporte le monde de la carte validée vers les données lues par le jeu.

Repère du jeu : x vers l'est, z vers le nord, en mètres, de 0 à 4096. y = 0 est le niveau de la mer.
Les fichiers .bytes font SIZE x SIZE, ligne 0 = sud (z = 0).
"""
import json
from pathlib import Path

import numpy as np
from scipy import ndimage
from scipy.spatial import cKDTree

SPRING = 125.0                           # altitude des sources
H_OFFSET, H_SCALE = 100.0, 50.0          # u16 = (mètres + 100) * 50
OUT = Path(__file__).resolve().parents[2] / "Solaria" / "Assets" / "Resources" / "World"


def export(g):
    N, WORLD, M = g["N"], g["WORLD"], g["M"]
    land, sd, h, X, Y, xx, yy = (g[k] for k in ("land", "sd", "h", "X", "Y", "xx", "yy"))
    blob, smooth, fbm, lake = (g[k] for k in ("blob", "smooth", "fbm", "lake"))
    LAKE = g["LAKE_LEVEL"]
    cliff, marsh, wgt, alt, plateau = (g[k] for k in ("cliff", "marsh", "wgt", "alt", "plateau"))
    OUT.mkdir(parents=True, exist_ok=True)
    hg = h.astype(np.float32).copy()

    # plages en pente douce, sauf falaises
    beach = land & (sd < 70) & (cliff < .4) & (marsh < .4)
    hg = np.where(beach, 0.15 + (hg - 0.15) * smooth(0, 70, sd), hg)

    # fonds marins, lagon peu profond
    depth = np.clip(-sd, 0, None)
    bed = -(0.5 + 38 * (1 - np.exp(-depth / 260)))
    lg = np.clip(blob(.51, .86, .15, .11) * 1.6, 0, 1) * .85
    bed = bed * (1 - lg) + (-2.6) * lg * smooth(0, 40, depth)
    hg = np.where(land, hg, bed)

    # pics adoucis : au-dessus de 150 m, les arêtes en aiguille sont arrondies
    hg = hg + (ndimage.gaussian_filter(hg, 5) - hg) * smooth(140, 280, hg)

    water = np.full((N, N), np.nan, np.float32)
    water[~land] = 0.0
    water[lake] = LAKE

    # marais : sol au-dessus des mares
    pools = g["pools"]
    in_marsh = land & (marsh > .5)
    hg = np.where(in_marsh & ~pools, np.maximum(hg, 3.0), hg)
    hg = np.where(pools, 1.3, hg)
    water[pools] = 2.6

    # rivières : niveau d'eau qui ne remonte jamais de la source à l'embouchure
    pts, lvl, half = [], [], []
    waterfall = None
    for idx, (line, w0, w1) in enumerate(g["RIVERS"]):
        px = np.clip(line * N, 0, N - 1)
        ground = ndimage.map_coordinates(hg, [px[:, 1], px[:, 0]], order=1)
        level = np.minimum.accumulate(ground - 1.0)
        if idx == 0:
            level = np.maximum(level, LAKE)
        if idx == 1:                       # sortie du lac : elle part de sa surface et descend en pente douce
            dist = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(line, axis=0).T))]) * WORLD
            level = np.maximum(np.minimum(level, LAKE), LAKE - 0.035 * dist)
        level = np.maximum(level, 0.0)
        level = np.minimum.accumulate(ndimage.uniform_filter1d(level, 41, mode="nearest"))
        if idx == 0:                                       # la Cascade des Brumes
            k = int(np.argmin(np.hypot(line[:, 0] - .505, line[:, 1] - .312)))
            top = level[k] + 16
            level[:k] = np.maximum(level[:k], top)
            flow = (line[min(k + 4, len(line) - 1)] - line[max(k - 4, 0)])
            flow = flow / np.linalg.norm(flow)
            waterfall = (line[k], float(top), float(level[k]), (w0 + (w1 - w0) * k / len(line)), flow)
        t = np.linspace(0, 1, len(line))
        keep = level <= SPRING          # plus haut, les torrents resteraient des rubans suspendus
        pts.append(line[keep] * WORLD)
        lvl.append(level[keep])
        half.append(((w0 + (w1 - w0) * t) / 2 * 1.15)[keep])
    pts, lvl, half = map(np.concatenate, (pts, lvl, half))
    tree = cKDTree(pts)
    q = np.stack([(xx + .5 / N) * WORLD, (yy + .5 / N) * WORLD], -1).reshape(-1, 2)
    d, i = tree.query(q, distance_upper_bound=60)
    ok = np.isfinite(d)
    d = np.where(ok, d, 1e9).reshape(N, N).astype(np.float32)
    i = np.where(ok, i, 0).reshape(N, N)
    L, W = lvl[i].astype(np.float32), half[i].astype(np.float32)
    inside = (d < W) & ~lake
    bank = (d >= W) & (d < W + 26) & ~lake & land
    t = smooth(0, 1, (d - W) / 26)
    hg = np.where(bank, (L + 0.45) * (1 - t) + hg * t, hg)
    river_bed = L - 0.4 - 1.6 * np.clip(1 - (d / np.maximum(W, 1)) ** 2, 0, 1)
    hg = np.where(inside, np.minimum(river_bed, np.where(land, river_bed, hg)), hg)
    water = np.where(inside, np.maximum(L, 0.0), water)

    # le lac ne doit pas fuir : ses abords restent au-dessus de sa surface, chenal de sortie excepté
    near = ndimage.distance_transform_edt(~lake) * (WORLD / N)
    need = LAKE + 0.4 - np.clip(near - 12, 0, None) * 0.2
    hg = np.where(land & ~lake & ~inside & (near < 40), np.maximum(hg, need), hg)

    # carte des eaux : on déborde un peu sous les berges pour ne pas laisser de jour
    has = ~np.isnan(water)
    dist, (iy, ix) = ndimage.distance_transform_edt(~has, return_indices=True)
    water = np.where((~has) & (dist <= 2), water[iy, ix], water)

    # ------------------------------------------------------------ sols
    b = wgt
    lav = g["lav"]
    path_m = g_path_mask(g, N)
    beach_w = g["beach_w"]
    sand = ((sd < beach_w) & (cliff < .4) & (marsh < .4)).astype(np.float32)
    sand = np.maximum(sand, smooth(1.0, -0.5, hg - np.nan_to_num(water, nan=-999)) * ~inside)
    rock = np.maximum(smooth(200, 300, alt) * (1 - plateau), ((sd < 24) & (cliff >= .4) & land) * 1.0)
    snow = smooth(400, 470, alt)
    red = np.clip(b[5] * 1.3 + plateau, 0, 1)
    dry = b[4]
    forest = np.clip(b[1] + b[3] + b[6] * .7 + smooth(95, 160, alt) * smooth(.15, .4, g["mount"]), 0, 1)
    grass = np.clip(b[0] + b[2] + b[6] * .3, 0, 1)
    layers = [grass, forest, sand, dry, rock, red, snow, path_m]
    W8 = np.stack(layers).astype(np.float32)

    def over(k, a):                       # la couche k recouvre les autres selon a
        W8[:] *= (1 - a)
        W8[k] += a

    W8 /= np.maximum(W8.sum(0), 1e-3)
    over(4, np.clip(rock, 0, 1).astype(np.float32))
    over(6, np.clip(snow, 0, 1).astype(np.float32))
    over(2, np.clip(sand, 0, 1).astype(np.float32))
    over(7, path_m.astype(np.float32))

    tint = np.einsum("kij,kc->ijc", b, np.array([c for _, c, _ in g["BIOMES"]], np.float32))
    tint = tint * (1 + .12 * fbm(60, 3))[..., None]

    biome = g["biome"].astype(np.uint8)
    biome[(alt > 105) & (g["mount"] > .3)] = 7
    biome[alt > 300] = 8
    biome[sand > .5] = 9

    maze_r = g["maze_r"]
    field = g["field_mask"]
    mask = (path_m > .3) * 1 + lav * 2 + field * 4 + (maze_r < g["MR"] + .006) * 8

    def flip(a):
        return np.ascontiguousarray(a[::-1])

    def half(a):                           # sols et teintes : 4 m par point suffisent
        a = a.astype(np.float32)
        return ((a[::2, ::2] + a[1::2, ::2] + a[::2, 1::2] + a[1::2, 1::2]) / 4)

    def u16(a):
        return np.clip((a + H_OFFSET) * H_SCALE, 1, 65535).astype("<u2")

    flip(u16(hg)).tofile(OUT / "height.bytes")
    flip(np.where(np.isnan(water), 0, u16(np.nan_to_num(water))).astype("<u2")).tofile(OUT / "water.bytes")
    flip((np.clip(half(np.moveaxis(W8[:4], 0, -1)), 0, 1) * 255).astype(np.uint8)).tofile(OUT / "splat0.bytes")
    flip((np.clip(half(np.moveaxis(W8[4:], 0, -1)), 0, 1) * 255).astype(np.uint8)).tofile(OUT / "splat1.bytes")
    tint_rgba = np.dstack([np.clip(tint, 0, 255).astype(np.uint8), np.full((N, N), 255, np.uint8)])
    flip(half(tint_rgba).astype(np.uint8)).tofile(OUT / "tint.bytes")
    flip(biome).tofile(OUT / "biome.bytes")
    flip(mask.astype(np.uint8)).tofile(OUT / "mask.bytes")

    # ------------------------------------------------------------ lieux et constructions
    def wp(u, v):
        return [round(float(u) * WORLD, 1), round((1 - float(v)) * WORLD, 1)]

    st = []

    def add(kind, u, v, rot=0.0, scale=1.0):
        x, z = wp(u, v)
        st.append({"kind": kind, "x": x, "z": z, "rot": float(rot), "scale": float(scale)})

    V = (.425, .545)
    for k, (dx, dy) in enumerate([(-.018, -.004), (-.006, -.014), (.008, .002), (-.010, .012),
                                  (.014, .016), (-.024, .014), (.002, .026)]):
        add("house", V[0] + dx, V[1] + dy, (k * 73) % 360, 1 + .12 * (k % 3))
    add("barn", .562, .515, 20)
    add("windmill", .556, .555, 0)
    for k, (u, v) in enumerate([(.762, .268), (.778, .272), (.771, .256)]):
        add("stilt_house", u, v, k * 110)
    add("tent", .800, .488, 30)
    add("tent", .816, .510, 200)
    add("watchtower", .808, .470)
    add("house", .452, .742, 160, .9)
    add("house", .437, .752, 100, .85)
    add("pier", .462, .765, 185)
    add("refuge", .56, .22, 40)
    for k, (u, v) in enumerate([(.185, .735), (.197, .742), (.180, .750), (.200, .725)]):
        add("ruin", u, v, k * 40)
    add("temple", .190, .737)
    add("lighthouse", .945, .405)
    add("arch", .825, .72, 60)
    add("shipwreck", .585, .862, 70)
    add("crystals", .375, .230)
    add("maze_treasure", g["MCX"], g["MCY"])

    walls = []
    for x0, y0, x1, y1 in sorted(g["MAZE_WALLS"]):
        a, c = wp(x0 / N, y0 / N), wp(x1 / N, y1 / N)
        walls.append([a[0], a[1], c[0], c[1]])

    pois = [{"id": n, "name": name, "x": wp(u, v)[0], "z": wp(u, v)[1]} for n, u, v, name, _ in g["POIS"]]
    wf_pt, top, low, width, flow = waterfall
    info = {
        "size": N, "splatSize": N // 2, "world": WORLD, "lakeLevel": float(LAKE), "heightOffset": H_OFFSET, "heightScale": H_SCALE,
        "spawn": wp(.431, .556),
        "waterfall": {"x": wp(*wf_pt)[0], "z": wp(*wf_pt)[1], "top": top, "bottom": low, "width": float(width) * 1.15,
                      "dx": float(flow[0]), "dz": float(-flow[1])},
        "pois": pois, "structures": st, "mazeWalls": [{"a": w[0], "b": w[1], "c": w[2], "d": w[3]} for w in walls],
    }
    (OUT / "info.json").write_text(json.dumps(info, ensure_ascii=False))
    print("export ->", OUT, f"h [{hg.min():.0f}, {hg.max():.0f}] m, {len(walls)} haies, {len(st)} constructions")


def g_path_mask(g, N):
    return g["path_mask"]
