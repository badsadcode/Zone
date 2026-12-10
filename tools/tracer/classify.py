"""Land-cover classification of the map art by nearest training patches (samples.json).

Precision is not the goal (Tom: "close, then tweak"): a believable layout to derive terrain and scatter from.
Corrections happen by editing samples.json, and later by painting in BadWORLD.
"""
import json
import numpy as np
from scipy import ndimage
from scipy.spatial import cKDTree

import features

CLASSES = ["water", "forest", "field", "meadow", "marsh", "orchard", "built"]
COLOURS = {  # preview colours, not game colours
    "water": (40, 110, 220), "forest": (20, 90, 30), "field": (225, 200, 90), "meadow": (140, 210, 90),
    "marsh": (150, 110, 170), "orchard": (240, 130, 40), "built": (220, 40, 40),
}


def training_set(feats, samples):
    half = samples["half"]
    xs, ys = [], []
    for name, centres in samples["classes"].items():
        k = CLASSES.index(name)
        for cx, cy in centres:
            patch = feats[cy - half:cy + half + 1, cx - half:cx + half + 1].reshape(-1, feats.shape[-1])
            xs.append(patch)
            ys.append(np.full(len(patch), k))
    return np.concatenate(xs), np.concatenate(ys)


def classify(feats, samples, k=15, smooth=5):
    X, y = training_set(feats, samples)
    tree = cKDTree(X)
    H, W, C = feats.shape
    _, idx = tree.query(feats.reshape(-1, C), k=k, workers=-1)
    votes = np.zeros((H * W, len(CLASSES)), np.float32)
    for j in range(k):
        votes[np.arange(H * W), y[idx[:, j]]] += 1
    votes = votes.reshape(H, W, -1)
    # Spatial smoothing of the votes: neighbours agree, speckle goes away.
    for c in range(votes.shape[-1]):
        votes[..., c] = ndimage.uniform_filter(votes[..., c], smooth)
    return apply_rules(votes)


# Rules that know what the map means, applied on top of the colour votes. Distances in pixels (3.92 m each).
MARSH_MAX_FROM_WATER = 60      # ~235 m: marsh is wet ground beside water, not a brown field on a hill
ORCHARD_MIN_AREA = 1500        # ~23,000 m²: orchards are big regular blocks; smaller blobs are autumn trees
WATER_MIN_AREA = 150           # ~2,300 m²
MIN_REGION_AREA = 40          # speckle smaller than this joins its surroundings


def apply_rules(votes):
    W_, F_, M_, O_ = (CLASSES.index(c) for c in ("water", "forest", "marsh", "orchard"))
    lab = votes.argmax(-1)

    # Small water blobs are grey roofs and dark furrows, not ponds.
    regions, n = ndimage.label(lab == W_)
    sizes = ndimage.sum(np.ones_like(regions), regions, index=np.arange(1, n + 1))
    votes[..., W_][np.isin(regions, np.nonzero(sizes < WATER_MIN_AREA)[0] + 1)] = -1
    lab = votes.argmax(-1)

    # Far from water: neither marsh nor (as a fallback) water.
    far = ndimage.distance_transform_edt(lab != W_) > MARSH_MAX_FROM_WATER
    votes[..., M_][far] = -1
    votes[..., W_][far] = -1
    lab = votes.argmax(-1)

    regions, n = ndimage.label(lab == O_)
    sizes = ndimage.sum(np.ones_like(regions), regions, index=np.arange(1, n + 1))
    small = np.isin(regions, np.nonzero(sizes < ORCHARD_MIN_AREA)[0] + 1)
    votes[..., O_][small] = -1
    lab = votes.argmax(-1)

    return absorb_speckle(lab, MIN_REGION_AREA).astype(np.uint8)


def absorb_speckle(lab, min_area):
    """Regions smaller than min_area take the most common class in their neighbourhood."""
    out = lab.copy()
    for c in np.unique(lab):
        regions, n = ndimage.label(lab == c)
        if n == 0:
            continue
        sizes = ndimage.sum(np.ones_like(regions), regions, index=np.arange(1, n + 1))
        small = np.isin(regions, np.nonzero(sizes < min_area)[0] + 1)
        out[small] = 255
    # Fill the holes from the nearest kept pixel.
    holes = out == 255
    if holes.any():
        _, (iy, ix) = ndimage.distance_transform_edt(holes, return_indices=True)
        out = out[iy, ix]
    return out


def load_samples(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)
