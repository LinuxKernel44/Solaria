#!/usr/bin/env python3
"""Carte affichée dans le jeu (recadrée sur la carte validée) et icône de l'application."""
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

root = Path(__file__).resolve().parents[1]
assets = root / "Solaria" / "Assets"
(assets / "Resources").mkdir(parents=True, exist_ok=True)
Image.open(root / "design/map/carte_v2.png").crop((0, 0, 2048, 2048)).resize((1024, 1024), Image.LANCZOS).save(assets / "Resources/carte.png", optimize=True)

S = 1024
yy, xx = np.mgrid[0:S, 0:S] / S
sky = np.array([44, 132, 232]) * (1 - yy[..., None]) + np.array([168, 222, 250]) * yy[..., None]
icon = Image.fromarray(sky.astype(np.uint8), "RGB").convert("RGBA")
d = ImageDraw.Draw(icon)
for r, a in ((250, 50), (205, 90)):
    d.ellipse([650 - r, 300 - r, 650 + r, 300 + r], fill=(255, 226, 120, a))
d.ellipse([500, 150, 800, 450], fill=(255, 208, 52, 255))
d.polygon([(60, 720), (350, 290), (470, 470), (540, 400), (820, 720)], fill=(74, 108, 140, 255))
d.polygon([(265, 416), (350, 290), (434, 416), (385, 392), (350, 430), (310, 390)], fill=(250, 252, 255, 255))
d.ellipse([-220, 640, 760, 1280], fill=(92, 178, 70, 255))
d.ellipse([420, 690, 1260, 1260], fill=(64, 148, 62, 255))
d.rectangle([0, 850, S, S], fill=(34, 190, 196, 255))
d.ellipse([-100, 770, 640, 930], fill=(248, 224, 158, 255))
d.line([(300, 830), (322, 720), (362, 628)], fill=(140, 96, 56, 255), width=30, joint="curve")
for dx, dy in ((-150, 40), (-105, -55), (15, -85), (135, -25), (115, 80)):
    d.line([(362, 628), (362 + dx * .6, 628 + dy * .5 - 22), (362 + dx, 628 + dy)], fill=(36, 120, 52, 255), width=34, joint="curve")
icon.convert("RGB").save(assets / "Icon.png", optimize=True)
Image.new("RGBA", (64, 64), (0, 0, 0, 0)).save(assets / "IconFront.png")
print("ok")
