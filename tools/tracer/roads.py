"""Roads and rail: hand waypoints routed along the lines drawn in the map art.

A ridge filter finds thin pale lines (roads) and thin dark lines (rail); the router follows the strongest ridge
between consecutive waypoints, so a waypoint only needs to be near the drawn line.
"""
import numpy as np
from skimage.filters import sato

import lines
from water import route

SIMPLIFY_PX = 2.5   # drops the pixel staircase; Chaikin then rounds what is left
ROAD_WIDTH_M = {"main": 7.0, "local": 5.0, "track": 3.5}   # real widths, not the art's exaggerated ones
RAIL_TRACK_GAUGE_SPACING_M = 4.5


def ridge_cost(lightness, dark, sigmas):
    r = sato(lightness, sigmas=sigmas, black_ridges=dark)
    r = r / (np.percentile(r, 99.5) + 1e-6)
    return (1.0 / (0.05 + np.clip(r, 0, 1))).astype(np.float64)


def extract(rgb, guides):
    L = rgb.mean(-1)
    # Roads are drawn as pale bands ~5 px wide: a fine filter locks onto one edge of the band (20 m off), so roads
    # use a coarser one. Rail tracks really are thin dark lines.
    pale, dark = ridge_cost(L, dark=False, sigmas=[2, 3]), ridge_cost(L, dark=True, sigmas=[1, 2])
    out = {"roads": [], "rail": []}
    for kind, cost in (("roads", pale), ("rail", dark)):
        for rid, g in guides.get(kind, {}).items():
            path = route(cost, g["points"])
            xy = lines.simplify([(c, r) for r, c in path], SIMPLIFY_PX)
            xy = lines.simplify(lines.chaikin(xy, 3), 0.3)
            item = {"id": rid, "name": g.get("name", rid), "points_px": xy.tolist()}
            if kind == "roads":
                item["class"] = g.get("class", "local")
                item["width_m"] = ROAD_WIDTH_M[item["class"]]
            else:
                item["tracks"] = g.get("tracks", 1)
                item["width_m"] = 3.0 + RAIL_TRACK_GAUGE_SPACING_M * (item["tracks"] - 1)
            out[kind].append(item)
    return out
