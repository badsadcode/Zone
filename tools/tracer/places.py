"""Settlements from the built-up mask: houses merged into places with an outline, a centre and a size.

Building plots come later (BadBuilding step); here a place is an area where buildings stand.
"""
import numpy as np
from scipy import ndimage
from skimage import measure

import lines

ROAD_REMOVE_ITER = 2     # opening removes thin road lines from "built"
ROAD_CUT_WIDTH_PX = 9    # traced roads are cut out of "built" this wide (the art draws roads ~5 px)
DENSITY_WINDOW_PX = 25   # ~100 m
DENSITY_MIN = 0.30       # share of built pixels in the window for a place to count
MERGE_ITER = 4          # dilation joins neighbouring houses into one place (~20 m)
MIN_AREA_PX = 1500       # ~23,000 m² of buildings: a village; smaller clusters are farmsteads
FARMSTEAD_MIN_PX = 120   # ~1,800 m²: below this it is speckle (a shed, a misread roof)


def extract(built_mask, landmarks_px, road_lines_px=()):
    """road_lines_px: traced roads and rail; they are cut out so they do not chain villages together."""
    built_mask = built_mask & ~_draw_lines(built_mask.shape, road_lines_px, ROAD_CUT_WIDTH_PX)
    core = ndimage.binary_opening(built_mask, iterations=ROAD_REMOVE_ITER)
    # A place is where buildings are dense, not merely present: shadowy forest edges also read as "built".
    density = ndimage.uniform_filter(core.astype(np.float32), DENSITY_WINDOW_PX)
    dense = density > DENSITY_MIN
    core &= ndimage.binary_dilation(dense, iterations=DENSITY_WINDOW_PX // 2)
    merged = ndimage.binary_closing(ndimage.binary_dilation(core, iterations=MERGE_ITER), iterations=2)
    comps, n = ndimage.label(merged)
    places = []
    for k in range(1, n + 1):
        comp = comps == k
        built = int((core & comp).sum())
        if built < FARMSTEAD_MIN_PX:
            continue
        kind = "settlement" if built >= MIN_AREA_PX else "farmstead"
        rows, cols = np.nonzero(comp)
        contour = max(measure.find_contours(np.pad(comp, 1).astype(float), 0.5), key=len)
        outline = lines.simplify_ring([(c - 1, r - 1) for r, c in contour], 2.0)
        place = {"kind": kind, "centre_px": [float(cols.mean()), float(rows.mean())],
                 "built_px": built, "outline_px": outline.tolist()}
        place["landmarks"] = [lid for lid, (lx, ly) in landmarks_px.items() if comp[int(ly), int(lx)]]
        places.append(place)
    places.sort(key=lambda p: -p["built_px"])
    return places


def _draw_lines(shape, polylines, width):
    from PIL import Image, ImageDraw
    img = Image.new("1", (shape[1], shape[0]), 0)
    d = ImageDraw.Draw(img)
    for pts in polylines:
        d.line([tuple(p) for p in pts], fill=1, width=width)
    return np.asarray(img, dtype=bool)
