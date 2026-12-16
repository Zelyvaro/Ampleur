# -*- coding: utf-8 -*-
"""Dessine assets/ampleur.ico (et un PNG) : un anneau ouvert qui prend de l'ampleur."""
import math, os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
S = 1024
im = Image.new('RGBA', (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
d.rounded_rectangle((32, 32, S - 32, S - 32), 230, fill=(21, 24, 18, 255))
lime, c, r, w = (200, 241, 105, 255), S / 2, 262, 118
d.arc((c - r - w / 2, c - r - w / 2, c + r + w / 2, c + r + w / 2), 0, 270, fill=lime, width=w)
for a in (0, 270):
    x, y = c + r * math.cos(math.radians(a)), c + r * math.sin(math.radians(a))
    d.ellipse((x - w / 2, y - w / 2, x + w / 2, y + w / 2), fill=lime)
x, y = c + 192, c - 192
d.ellipse((x - 76, y - 76, x + 76, y + 76), fill=lime)
im.resize((256, 256), Image.LANCZOS).save(os.path.join(ROOT, 'assets', 'ampleur.png'))
im.resize((256, 256), Image.LANCZOS).save(os.path.join(ROOT, 'assets', 'ampleur.ico'), sizes=[(n, n) for n in (16, 20, 24, 32, 40, 48, 64, 128, 256)])
