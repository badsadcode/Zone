"""Placeholder ground detail textures (D14): tileable, procedural, greyscale.

    python -I tools/groundgen/groundgen.py      # from the repo root → Game/assets/ground/

Each material is 512 px over 4 m (128 px per metre) and tiles seamlessly (all noise is built in the frequency
domain, so it is periodic by construction). Albedo is a *detail* map: mid-grey on average, multiplied onto the map
art's colour in the shader, so the basin keeps Tom's palette. Height drives the normal map; roughness is derived.
These are stand-ins until a proper ground set exists; the shader takes colour textures too.
"""
import pathlib

import numpy as np
from PIL import Image

SIZE = 512
OUT = pathlib.Path(__file__).resolve().parents[2] / "Game" / "assets" / "ground"

# Layer order = the shader's texture-array order. Keep in sync with terrain.gdshader.
LAYERS = ["grass", "forest_floor", "soil", "marsh", "gravel", "asphalt", "dirt_track", "riverbed"]


def periodic_noise(rng, scale_px, power=2.0):
    """Gaussian-filtered white noise in the frequency domain: periodic, roughly normalised to [-1, 1]."""
    f = np.fft.fftfreq(SIZE)
    fx, fy = np.meshgrid(f, f)
    r = np.sqrt(fx * fx + fy * fy)
    spectrum = np.exp(-(r * scale_px) ** power) * (rng.standard_normal((SIZE, SIZE)) + 1j * rng.standard_normal((SIZE, SIZE)))
    n = np.real(np.fft.ifft2(spectrum))
    return n / (np.abs(n).max() + 1e-9)


def fbm(rng, base_px, octaves=4):
    out, amp, s = np.zeros((SIZE, SIZE)), 1.0, base_px
    for _ in range(octaves):
        out += amp * periodic_noise(rng, s)
        amp *= 0.5
        s /= 2.0
    return out / np.abs(out).max()


def blobs(rng, count, r_min, r_max, stretch=1.0):
    """Random soft ellipses (stones, leaves), wrapped around the edges so the tile stays seamless."""
    h = np.zeros((SIZE, SIZE))
    yy, xx = np.mgrid[0:SIZE, 0:SIZE]
    for _ in range(count):
        cx, cy = rng.uniform(0, SIZE, 2)
        r = rng.uniform(r_min, r_max)
        a = rng.uniform(0, np.pi)
        dx = (xx - cx + SIZE / 2) % SIZE - SIZE / 2
        dy = (yy - cy + SIZE / 2) % SIZE - SIZE / 2
        u = (dx * np.cos(a) + dy * np.sin(a)) / (r * stretch)
        v = (-dx * np.sin(a) + dy * np.cos(a)) / r
        d = u * u + v * v
        h = np.maximum(h, np.clip(1 - d, 0, 1) ** 0.5 * rng.uniform(0.5, 1.0))
    return h


def cracks(rng, count):
    """Random-walk lines (asphalt cracks), wrapped."""
    m = np.zeros((SIZE, SIZE))
    for _ in range(count):
        x, y = rng.uniform(0, SIZE, 2)
        a = rng.uniform(0, 2 * np.pi)
        for _ in range(int(rng.uniform(60, 260))):
            a += rng.normal(0, 0.35)
            x, y = (x + np.cos(a)) % SIZE, (y + np.sin(a)) % SIZE
            m[int(y), int(x)] = 1
    from scipy import ndimage
    return ndimage.gaussian_filter(m, 0.8, mode="wrap") * 3


def material(name, rng):
    """Returns (height 0..1, albedo detail 0..1 around 0.5, roughness 0..1)."""
    yy, xx = np.mgrid[0:SIZE, 0:SIZE] / SIZE
    if name == "grass":
        blades = periodic_noise(rng, 1.5) * 0.6 + periodic_noise(rng, 3) * 0.4
        clumps = fbm(rng, 60)
        h = 0.5 + 0.35 * blades + 0.15 * clumps
        alb = 0.5 + 0.22 * blades + 0.18 * clumps
        rough = 0.85 + 0.1 * blades
    elif name == "forest_floor":
        leaves = blobs(rng, 900, 6, 16, stretch=1.8)
        h = 0.3 + 0.5 * leaves + 0.2 * fbm(rng, 40)
        alb = 0.45 + 0.3 * (leaves - 0.3) + 0.12 * fbm(rng, 20)
        rough = 0.9 - 0.1 * leaves
    elif name == "soil":
        # Furrows every ~0.7 m along X (the shader can rotate per field later).
        furrow = np.sin(xx * 2 * np.pi * 6 + 0.6 * fbm(rng, 80)) * 0.5 + 0.5
        clods = blobs(rng, 500, 3, 8) + 0.3 * periodic_noise(rng, 2)
        h = 0.2 + 0.55 * furrow + 0.25 * clods
        alb = 0.48 + 0.18 * (furrow - 0.5) + 0.12 * clods
        rough = 0.95 - 0.05 * furrow
    elif name == "marsh":
        puddles = np.clip(fbm(rng, 90) * 1.6 - 0.3, 0, 1)
        reeds = np.abs(periodic_noise(rng, 1.2)) * (1 - puddles)
        h = 0.5 - 0.35 * puddles + 0.2 * reeds
        alb = 0.5 - 0.28 * puddles + 0.15 * reeds
        rough = np.clip(0.85 - 0.75 * puddles, 0.08, 1)   # puddles are wet and shiny
    elif name == "gravel":
        stones = blobs(rng, 2400, 2, 6)
        h = 0.25 + 0.7 * stones
        alb = 0.45 + 0.35 * (stones - 0.4) + 0.1 * periodic_noise(rng, 1)
        rough = 0.8 + 0.1 * stones
    elif name == "asphalt":
        grain = periodic_noise(rng, 1) * 0.5 + fbm(rng, 50) * 0.5
        c = np.clip(cracks(rng, 18), 0, 1)
        patches = np.clip(fbm(rng, 120) * 2 - 0.6, 0, 1)
        h = 0.6 + 0.1 * grain - 0.5 * c
        alb = 0.5 + 0.08 * grain - 0.3 * c + 0.12 * patches
        rough = 0.75 + 0.1 * grain - 0.2 * patches
    elif name == "dirt_track":
        ruts = np.exp(-((yy * SIZE % (SIZE / 2) - SIZE / 4) / 40.0) ** 2)   # two wheel ruts per tile across Y
        pebbles = blobs(rng, 400, 2, 5)
        h = 0.5 - 0.25 * ruts + 0.3 * pebbles + 0.15 * fbm(rng, 30)
        alb = 0.5 - 0.1 * ruts + 0.2 * pebbles + 0.1 * fbm(rng, 30)
        rough = 0.9 - 0.1 * ruts
    elif name == "riverbed":
        pebbles = blobs(rng, 1200, 3, 10)
        h = 0.3 + 0.5 * pebbles + 0.2 * fbm(rng, 60)
        alb = 0.45 + 0.25 * pebbles + 0.1 * fbm(rng, 60)
        rough = 0.35 + 0.3 * (1 - pebbles)   # wet
    else:
        raise ValueError(name)
    norm = lambda a: np.clip(a, 0, 1)
    return norm(h), norm(alb), norm(rough)


def normal_map(h, strength):
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * strength
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * strength
    n = np.stack([-dx, dy, np.ones_like(h)], -1)   # OpenGL convention (+Y up), as Godot expects
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return ((n * 0.5 + 0.5) * 255).astype(np.uint8)


STRENGTH = {"grass": 6, "forest_floor": 8, "soil": 10, "marsh": 5, "gravel": 12, "asphalt": 6, "dirt_track": 8, "riverbed": 10}


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    sheet = Image.new("RGB", (SIZE // 2 * len(LAYERS), SIZE // 2 * 2))
    for i, name in enumerate(LAYERS):
        rng = np.random.default_rng(1000 + i)   # deterministic per material
        h, alb, rough = material(name, rng)
        alb = np.clip(alb - alb.mean() + 0.5, 0, 1)   # detail must not shift the map's colour on average
        a8 = (alb * 255).astype(np.uint8)
        Image.fromarray(np.stack([a8] * 3, -1)).save(OUT / f"{name}_albedo.png")
        Image.fromarray(normal_map(h, STRENGTH[name])).save(OUT / f"{name}_normal.png")
        Image.fromarray((rough * 255).astype(np.uint8)).save(OUT / f"{name}_roughness.png")
        tile = Image.fromarray(a8).convert("RGB").resize((SIZE // 2, SIZE // 2))
        sheet.paste(tile, (i * SIZE // 2, 0))
        sheet.paste(Image.fromarray(normal_map(h, STRENGTH[name])).resize((SIZE // 2, SIZE // 2)), (i * SIZE // 2, SIZE // 2))
        print(f"{name}: albedo mean {alb.mean():.2f}")
    sheet.save(pathlib.Path(__file__).parent / "contact_sheet.png")


if __name__ == "__main__":
    main()
