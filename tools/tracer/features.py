"""Per-pixel features of the map art for land-cover classification.

Colour (CIE Lab) at two blur scales plus local texture (standard deviation of lightness), because forest and fields
can share a colour but never a texture, and water is the smoothest thing on the map.
"""
import numpy as np
from PIL import Image
from scipy import ndimage
from skimage.color import rgb2lab


def load_rgb(path):
    return np.asarray(Image.open(path).convert("RGB"), dtype=np.float32) / 255.0


def local_std(channel, sigma):
    mean = ndimage.gaussian_filter(channel, sigma)
    mean_sq = ndimage.gaussian_filter(channel * channel, sigma)
    return np.sqrt(np.maximum(mean_sq - mean * mean, 0.0))


def compute(rgb):
    """Returns an (H, W, F) float32 array of features, each roughly unit-scaled."""
    lab = rgb2lab(rgb).astype(np.float32)
    L, a, b = lab[..., 0], lab[..., 1], lab[..., 2]
    feats = []
    for sigma in (1.0, 4.0):
        feats += [ndimage.gaussian_filter(L, sigma) / 20.0,
                  ndimage.gaussian_filter(a, sigma) / 8.0,
                  ndimage.gaussian_filter(b, sigma) / 8.0]
    feats.append(local_std(L, 2.0) / 4.0)   # fine texture: tree crowns, roofs
    feats.append(local_std(L, 6.0) / 4.0)   # coarse texture: forest vs field
    return np.stack(feats, axis=-1).astype(np.float32)
