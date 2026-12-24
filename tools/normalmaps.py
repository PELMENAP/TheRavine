#!/usr/bin/env python3
"""Normal maps from the colour textures of the ground, the bark and the building block.

Usage: python3 tools/normalmaps.py      (needs numpy and Pillow)

Light tones count as high, dark ones as low. Every map tiles as its source does and keeps the Unity convention: green points up.
The order of LAYERS is the order of TerrainTextureArray.asset, then rock and snow; the terrain shader reads layers by these numbers.
"""

import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
TEXTURES = ROOT / "Assets/Sprites/Textures"
GROUND = TEXTURES / "Ground"
OUT = TEXTURES / "Normals"

SIZE = 512
MAX_SLOPE = 1.6

# Name, RMS slope, weights of the relief bands from the finest (1 px) to the coarsest (16 px).
FINE = (0.35, 0.8, 1.0, 0.7, 0.4)
SOFT = (0.1, 0.4, 0.9, 1.0, 0.8)
LAYERS = (
    ("Savanna", 0.22, FINE),
    ("Steppe", 0.22, FINE),
    ("Taiga", 0.4, FINE),
    ("TempFor", 0.4, FINE),
    ("TempRain", 0.4, FINE),
    ("TropFor", 0.34, FINE),
    ("TropRain", 0.38, FINE),
    ("Tundra", 0.55, FINE),
    ("Desert", 0.24, SOFT),
    ("Swamp", 0.28, FINE),
    ("Cliff", 0.6, FINE),
    ("Snow", 0.16, SOFT),
)


def luminance(path, size):
    image = Image.open(path).convert("RGB")
    if image.size != (size, size):
        # Tiled before scaling, so that the filter sees the neighbour across the seam.
        w, h = image.size
        tiled = Image.new("RGB", (w * 3, h * 3))
        for i in range(9):
            tiled.paste(image, (i % 3 * w, i // 3 * h))
        image = tiled.resize((size * 3, size * 3), Image.BICUBIC).crop((size, size, size * 2, size * 2))
    return np.asarray(image, np.float64) @ (0.299 / 255, 0.587 / 255, 0.114 / 255)


def blur(field, sigma):
    fy = np.fft.fftfreq(field.shape[0])[:, None]
    fx = np.fft.rfftfreq(field.shape[1])[None, :]
    return np.fft.irfft2(np.fft.rfft2(field) * np.exp(-2 * (np.pi * sigma) ** 2 * (fx * fx + fy * fy)), field.shape)


# The coarsest band drops out: large light and dark patches are colour, not relief.
def relief(tone, weights):
    height = np.zeros_like(tone)
    previous = blur(tone, 0.5)
    for i, weight in enumerate(weights):
        sigma = 2.0 ** i
        level = blur(tone, sigma)
        band = previous - level
        height += weight * sigma * band / max(band.std(), 1e-6)
        previous = level
    return height


def slopes(height):
    return ((np.roll(height, -1, 1) - np.roll(height, 1, 1)) * 0.5,
            (np.roll(height, 1, 0) - np.roll(height, -1, 0)) * 0.5)


# Slope along u and v at the given strength; steep single pixels are bent under MAX_SLOPE.
def scaled(height, rms):
    u, v = slopes(height)
    k = rms / max(np.sqrt(np.mean(u * u + v * v)), 1e-6)
    u, v = u * k, v * k
    bend = 1 / np.sqrt(1 + (u * u + v * v) / MAX_SLOPE ** 2)
    return u * bend, v * bend


def encode(u, v):
    normal = np.stack((-u, -v, np.ones_like(u)), -1)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    return np.round(normal * 127.5 + 127.5).astype(np.uint8)


def ground():
    return np.concatenate([encode(*scaled(relief(luminance(GROUND / f"{name}.jpg", SIZE), weights), rms))
                           for name, rms, weights in LAYERS], 1)


def birch():
    return encode(*scaled(relief(luminance(TEXTURES / "Birch1 1.png", 256), (0, 0.2, 1.0, 1.0, 0.3)), 0.22))


def spruce(size=256):
    return relief(luminance(TEXTURES / "Spruce 1.png", size), (0, 0.1, 1.0, 1.0, 0.6))


# The grain of a branch runs along u, because a stick is a cube stretched along x.
def branch():
    height = spruce().T
    return encode(*scaled(blur_along(height, 10), 0.45))


def blur_along(field, sigma):
    fx = np.fft.rfftfreq(field.shape[1])[None, :]
    return np.fft.irfft(np.fft.rfft(field, axis=1) * np.exp(-2 * (np.pi * sigma * fx) ** 2), field.shape[1], axis=1)


# Hewn stone: the relief of the cliff inside a worn edge, so that every block of a wall can be told apart.
def block(size=256, edge=0.05):
    u, v = scaled(relief(luminance(GROUND / "Cliff.jpg", size), (0.2, 0.6, 1.0, 1.0, 0.6)), 0.3)
    at = (np.arange(size) + 0.5) / size
    ramp = np.clip(1 - np.minimum(at, 1 - at) / edge, 0, 1) ** 1.5 * np.sign(0.5 - at)
    wear = 0.75 + 0.25 * np.clip(blur(luminance(GROUND / "Cliff.jpg", size), 4) * 2 - 0.5, 0, 1)
    return encode(u + ramp[None, :] * wear, v - ramp[:, None] * wear)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    maps = {"SurfaceNormals": ground, "BirchBarkNormal": birch, "SpruceBarkNormal": lambda: encode(*scaled(spruce(), 0.45)),
            "BranchNormal": branch, "BlockNormal": block}
    for name, build in maps.items():
        Image.fromarray(build()).save(OUT / f"{name}.png")
        print(OUT / f"{name}.png")


if __name__ == "__main__":
    sys.exit(main())
