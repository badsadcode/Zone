"""Rivers and lakes from the water mask, guided by hand waypoints (guides.json).

Rivers: the cheapest path between consecutive waypoints, where cost is low deep inside water, so the route hugs the
centreline and still crosses gaps (bridges, misclassified bits). Width is measured along the route. Points run
downstream (the guide's order).
Lakes: water bodies the rivers do not run through (oxbows, ponds), as outline polygons.
"""
import numpy as np
from scipy import ndimage
from skimage import measure
from skimage.graph import route_through_array

import lines

SIMPLIFY_PX = 1.5
OFF_WATER_COST = 4.0       # per pixel outside water: allowed (bridges, gaps), but avoided
MIN_WIDTH_PX = 1.0         # a brook where the mask lost it is still ~4 m wide
LAKE_MIN_AREA_PX = 150


def clean_mask(water):
    m = ndimage.binary_opening(water, iterations=1)
    m = ndimage.binary_closing(m, iterations=2)
    return ndimage.binary_fill_holes(m)


def route(cost, points):
    """points: [(x, y), ...] in pixels. Returns [(row, col), ...] through all of them."""
    path = []
    H, W = cost.shape
    clamp = lambda x, y: (min(max(int(y), 0), H - 1), min(max(int(x), 0), W - 1))
    for a, b in zip(points, points[1:]):
        seg, _ = route_through_array(cost, clamp(*a), clamp(*b), fully_connected=True, geometric=True)
        path += seg if not path else seg[1:]
    return path


def extract(water_mask, guides):
    water_mask = water_mask.copy()
    for x0, y0, x1, y1 in guides.get("not_water", []):   # grey roofs that look like ponds
        water_mask[y0:y1, x0:x1] = False
    mask = clean_mask(water_mask)
    dist = ndimage.distance_transform_edt(mask)
    cost = np.where(mask, 1.0 / (1.0 + dist) ** 1.5, OFF_WATER_COST).astype(np.float64)

    rivers, used = [], np.zeros_like(mask)
    for rid, g in guides["rivers"].items():
        path = route(cost, g["points"])
        for r, c in path:
            used[r, c] = True
        xy = lines.simplify([(c, r) for r, c in path], SIMPLIFY_PX)
        xy = lines.simplify(lines.chaikin(xy, 2), 0.3)
        widths = [max(float(dist[int(round(y)), int(round(x))]) * 2, MIN_WIDTH_PX) for x, y in xy]
        # A bridge (or a misread pixel) breaks the mask and pinches the measured width; a high percentile over a
        # stretch of the river ignores the pinch.
        widths = ndimage.percentile_filter(np.array(widths), 80, size=15, mode="nearest")
        if "max_width_px" in g:   # the mask merges a brook with its wet banks; the guide knows better
            widths = np.minimum(widths, g["max_width_px"])
        widths = widths.tolist()
        rivers.append({"id": rid, "name": g.get("name", rid), "joins": g.get("joins"),
                       "points_px": xy.tolist(), "width_px": widths})

    # Lakes: water components no river runs through.
    comps, n = ndimage.label(mask)
    river_comps = set(np.unique(comps[used & mask])) - {0}
    lakes = []
    for k in range(1, n + 1):
        if k in river_comps:
            continue
        comp = comps == k
        area = int(comp.sum())
        if area < LAKE_MIN_AREA_PX:
            continue
        contour = max(measure.find_contours(np.pad(comp, 1).astype(float), 0.5), key=len)
        outline = lines.simplify_ring([(c - 1, r - 1) for r, c in contour], SIMPLIFY_PX)
        lakes.append({"id": f"lake_{len(lakes) + 1:02d}", "outline_px": outline.tolist(), "area_px": area})
    return rivers, lakes, mask
