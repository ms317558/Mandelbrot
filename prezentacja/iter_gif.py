# GIF do prezentacji: zbior Mandelbrota po n iteracjach (n = 1, 2, 3, ...).
# Uzycie: python prezentacja/iter_gif.py  ->  prezentacja/mandel_iter.gif
import os
import numpy as np
from PIL import Image, ImageDraw, ImageFont

SIZE, R, MAX_IT = 700, 2.1, 300  # obraz SIZExSIZE, widok [-R,R]^2 (iter=1 to kolo |c|<=2)
STEPS = list(range(1, 21)) + [25, 30, 40, 60, 100, 300]

# esc[p] = pierwsze k, dla ktorego |z_k| > 2 (z_1 = c); MAX_IT+1 gdy nie uciekl
ax = np.linspace(-R, R, SIZE)
c = ax[None, :] - 1j * ax[:, None]
z = np.zeros_like(c)
esc = np.full(c.shape, MAX_IT + 1)
for k in range(1, MAX_IT + 1):
    alive = esc > MAX_IT
    z[alive] = z[alive] ** 2 + c[alive]
    esc[alive & (np.abs(z) > 2)] = k

# paleta: 0 = czarny (wnetrze), 1..254 = gradient po liczbie iteracji ucieczki, 255 = bialy (napis)
t = np.linspace(0, 1, 254)[:, None] ** 0.5  # niebieski (szybka ucieczka) -> zloty (blisko zbioru)
grad = ((1 - t) * [30, 60, 140] + t * [255, 210, 90]).astype(np.uint8)
palette = [0, 0, 0] + grad.flatten().tolist() + [255, 255, 255]

try:
    font = ImageFont.truetype("arial.ttf", 36)
except OSError:
    font = ImageFont.load_default()

frames = []
for n in STEPS:
    idx = np.where(esc > n, 0, 1 + (esc - 1) * 253 // max(n, 20)).astype(np.uint8)
    img = Image.fromarray(idx, "P")
    img.putpalette(palette)
    ImageDraw.Draw(img).text((20, 15), f"iter = {n}", fill=255, font=font)
    frames.append(img)

durations = [700] * 5 + [400] * 15 + [600] * (len(STEPS) - 21) + [3000]
assert len(durations) == len(frames)
out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "mandel_iter.gif")
frames[0].save(out, save_all=True, append_images=frames[1:], duration=durations, loop=0)
print(out)
