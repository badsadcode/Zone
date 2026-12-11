"""Building sites from the map art's roofs (D19).

The art draws every house as a little roof, about three times its real size. Roofs are compact patches of roof
colour (red-brown tiles, grey slate or sheet, dark tar) inside built-up land, off the traced roads. Each becomes a
site: position, orientation (the patch's main axis), its size in the art, and its roof colour. Real sizes are
decided later, in Core, from the place and the art size.
"""
import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

MIN_PX = 10         # smaller patches are sheds, cars, noise
MAX_PX = 4000       # bigger ones are yards, not roofs


def roof_mask(rgb):
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    lum = rgb.mean(-1)
    sat = rgb.max(-1) - rgb.min(-1)
    red = (r > g + 0.06) & (r > b + 0.09) & (lum > 0.2)                  # tiles
    grey = (sat < 0.06) & (lum > 0.22) & (lum < 0.62)                     # slate, sheet, concrete
    dark = (sat < 0.07) & (lum < 0.22) & (lum > 0.08)                     # tar, old sheet
    green = (g > r + 0.01) & (g > b + 0.01)
    return (red | grey | dark) & ~green, red, grey, dark


def extract(rgb, built_mask, road_lines_px, places_lookup):
    """built_mask: the land-cover built class. places_lookup(x_px, y_px) -> place id or None.
    Returns the sites and the mask of every roof pixel used (to paint the art's roofs out of the ground colour)."""
    H, W, _ = rgb.shape
    mask, red, grey, dark = roof_mask(rgb)
    # Only in built-up land (grown a little: roofs sit at the edge of the class) and off the roads.
    near_built = ndimage.binary_dilation(built_mask, iterations=2)
    img = Image.new("1", (W, H), 0)
    d = ImageDraw.Draw(img)
    for pts in road_lines_px:
        d.line([tuple(p) for p in pts], fill=1, width=7)
    roads = np.asarray(img, dtype=bool)
    mask &= near_built & ~roads
    # Halls first: big grey/dark roofs broken up by skylights and patches; closed up hard, kept when large.
    hall_mask = ndimage.binary_closing((grey | dark) & near_built & ~roads, iterations=3)
    hall_mask = ndimage.binary_opening(hall_mask, iterations=2)
    halls = _sites(hall_mask, red, grey, dark, places_lookup, HALL_MIN_PX, MAX_PX, 0.6, "hall")
    covered = np.zeros(mask.shape, bool)
    for h in halls:
        covered |= h.pop("_pixels")
    roofs = covered.copy()
    # Then ordinary roofs, outside the halls.
    mask = ndimage.binary_opening(mask & ~ndimage.binary_dilation(covered, iterations=2), iterations=1)
    small = _sites(mask, red, grey, dark, places_lookup, MIN_PX, HALL_MIN_PX * 2, 0.55, "roof")
    for s in small:
        roofs |= s.pop("_pixels")
    return halls + small, roofs


HALL_MIN_PX = 300


def _sites(mask, red, grey, dark, places_lookup, min_px, max_px, fill, kind):
    labels, n = ndimage.label(mask)
    sites = []
    for k, sl in enumerate(ndimage.find_objects(labels), start=1):
        if sl is None:
            continue
        comp = labels[sl] == k
        area = int(comp.sum())
        if area < min_px or area > max_px:
            continue
        ys, xs = np.nonzero(comp)
        xs = xs + sl[1].start
        ys = ys + sl[0].start
        cx, cy = xs.mean(), ys.mean()
        # Main axis by PCA; extents along and across it.
        cov = np.cov(np.stack([xs - cx, ys - cy]))
        evals, evecs = np.linalg.eigh(cov)
        major = evecs[:, 1]
        angle = float(np.arctan2(major[1], major[0]))
        along = (xs - cx) * major[0] + (ys - cy) * major[1]
        across = -(xs - cx) * major[1] + (ys - cy) * major[0]
        length = float(along.max() - along.min() + 1)
        width = float(across.max() - across.min() + 1)
        # A roof is compact: it fills most of its own rectangle.
        if area < fill * length * width:
            continue
        colour = "red" if red[ys, xs].mean() > 0.5 else "dark" if dark[ys, xs].mean() > 0.5 else "grey"
        pixels = np.zeros(mask.shape, bool)
        pixels[ys, xs] = True
        sites.append({"x_px": float(cx), "y_px": float(cy), "angle": angle, "length_px": length, "width_px": width,
                      "area_px": area, "roof": colour, "kind": kind, "place": places_lookup(cx, cy), "_pixels": pixels})
    return sites
