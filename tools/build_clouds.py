#!/usr/bin/env python3
"""Builds the noise texture the sky draws its clouds from: 512 x 512, four channels, tiling.

R soft variations (overcast sky), G cumulus shapes, B billowing detail of their edges,
A large-scale weather (where clouds gather). Raw bytes, read by SkyWeather.
"""
from pathlib import Path

import numpy as np

SIZE = 512
OUT = Path(__file__).resolve().parents[1] / "Solaria" / "Assets" / "Resources" / "World" / "clouds.bytes"
rng = np.random.default_rng(23)

y, x = np.mgrid[0:SIZE, 0:SIZE] / SIZE


def perlin(cells):
    angle = rng.uniform(0, 2 * np.pi, (cells, cells))
    gx, gy = np.cos(angle), np.sin(angle)
    px, py = x * cells, y * cells
    ix, iy = px.astype(int), py.astype(int)
    fx, fy = px - ix, py - iy

    def corner(dx, dy):
        cx, cy = (ix + dx) % cells, (iy + dy) % cells
        return gx[cy, cx] * (fx - dx) + gy[cy, cx] * (fy - dy)

    u, v = (t * t * t * (t * (t * 6 - 15) + 10) for t in (fx, fy))
    low = corner(0, 0) * (1 - u) + corner(1, 0) * u
    high = corner(0, 1) * (1 - u) + corner(1, 1) * u
    return low * (1 - v) + high * v


def worley(cells):
    """1 at the heart of a puff, falling to 0 between puffs."""
    jx, jy = rng.uniform(0, 1, (2, cells, cells))
    px, py = x * cells, y * cells
    ix, iy = px.astype(int), py.astype(int)
    best = np.full(x.shape, 9.0)
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            cx, cy = (ix + dx) % cells, (iy + dy) % cells
            d = (ix + dx + jx[cy, cx] - px) ** 2 + (iy + dy + jy[cy, cx] - py) ** 2
            best = np.minimum(best, d)
    return 1 - np.clip(np.sqrt(best), 0, 1)


def octaves(noise, sizes, gain=0.5):
    return sum(noise(n) * gain ** k for k, n in enumerate(sizes))


def unit(a):
    return (a - a.min()) / (a.max() - a.min())


def even(a):
    """Spreads the values evenly, so a threshold in the shader is directly a share of the sky."""
    ranks = np.empty(a.size)
    ranks[a.ravel().argsort()] = np.arange(a.size)
    return (ranks / (a.size - 1)).reshape(a.shape)


# the shapes are bent by a second noise: straight cell borders would show otherwise
wx, wy = octaves(perlin, (6, 12, 24)) * 0.035, octaves(perlin, (6, 12, 24)) * 0.035
soft = unit(octaves(perlin, (4, 8, 16, 32, 64), 0.55))
body = unit(octaves(perlin, (5, 10, 20, 40, 80), 0.55))
x0, y0 = x, y
x, y = (x0 + wx) % 1, (y0 + wy) % 1
puffs = unit(octaves(worley, (7, 14, 28, 56), 0.55))
x, y = x0, y0
detail = unit(octaves(worley, (24, 48, 96), 0.6))
cumulus = body * 0.55 + puffs * 0.45
weather = octaves(perlin, (2, 4, 8))

channels = [soft, even(cumulus), even(detail), even(weather)]
data = np.stack([np.round(c * 255).astype(np.uint8) for c in channels], axis=-1)
OUT.write_bytes(data.tobytes())
print(f"{OUT} {data.nbytes} bytes")
