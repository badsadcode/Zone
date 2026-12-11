"""Zone map tracer: map art → world recipe (TECH_PLAN §2.1, D5).

    python -I tools/tracer/trace.py            # from the repo root

Reads design/wierna-basin-v2 (art + layout.json) and the hand knobs beside this file (samples.json for land cover,
guides.json for rivers, roads and rail). Writes content/world/wierna/:
    landcover.png     land-cover classes as palette indices, one per map pixel
    wierna.world.json the recipe: rivers, lakes, roads, rail, places, landmarks, in world metres
    preview.jpg       everything drawn over the art, for checking by eye

Deterministic: the same inputs give the same files. Coordinates follow D3/D4: 8192 m square centred on the origin,
+X east, -Z north; a pixel centre (c, r) is at x = (c + 0.5) * 8192 / W - 4096.
"""
import json
import pathlib
import sys

import numpy as np
from PIL import Image, ImageDraw

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import classify  # noqa: E402
import features  # noqa: E402
import places  # noqa: E402
import buildings  # noqa: E402
from scipy import ndimage  # noqa: E402
import roads  # noqa: E402
import water  # noqa: E402

ROOT = HERE.parent.parent
DESIGN = ROOT / "design" / "wierna-basin-v2"
OUT = ROOT / "content" / "world" / "wierna"
WORLD_SIZE = 8192.0
FORMAT = "zone.world/1"
PREVIEW_PX = 1400


class Frame:
    def __init__(self, w, h):
        self.w, self.h = w, h
        self.mpp = WORLD_SIZE / w

    def xz(self, px, py):
        """Pixel coordinates (pixel centres at integer + 0, as produced by the tracer) → world metres."""
        return [round((px + 0.5) * WORLD_SIZE / self.w - WORLD_SIZE / 2, 2),
                round((py + 0.5) * WORLD_SIZE / self.h - WORLD_SIZE / 2, 2)]

    def line(self, pts):
        return [self.xz(x, y) for x, y in pts]


def place_id(prefix, x, z):
    """Ids from position (rounded to 50 m), so a retrace keeps ids while places stay put (BadWORLD needs stable ids)."""
    return f"{prefix}@{int(round(x / 50) * 50)},{int(round(z / 50) * 50)}"


def main():
    layout = json.loads((DESIGN / "layout.json").read_text(encoding="utf-8"))
    samples = classify.load_samples(HERE / "samples.json")
    guides = json.loads((HERE / "guides.json").read_text(encoding="utf-8"))

    print("features...")
    rgb = features.load_rgb(DESIGN / "Zone-Wierna-Basin-V2.webp")
    H, W, _ = rgb.shape
    f = Frame(W, H)
    print("land cover...")
    land = classify.classify(features.compute(rgb), samples)
    print("water...")
    rivers, lakes, _ = water.extract(land == classify.CLASSES.index("water"), guides)
    print("roads and rail...")
    lines_ = roads.extract(rgb, guides)
    print("places...")
    landmarks_px = {k: (u * W, v * H) for k, (u, v) in layout["landmarks"].items()}
    found = places.extract(land == classify.CLASSES.index("built"), landmarks_px,
                           [r["points_px"] for r in lines_["roads"] + lines_["rail"]])

    recipe = {
        "format": FORMAT,
        "world": "wierna",
        "title": layout["title"],
        "source": {"art": "design/wierna-basin-v2/Zone-Wierna-Basin-V2.webp", "art_version": layout["version"],
                   "size_px": [W, H], "metres_per_pixel": f.mpp},
        "size_m": WORLD_SIZE,
        "landcover": {"image": "landcover.png", "raw": "landcover.u8.gz", "size_px": [W, H], "classes": classify.CLASSES},
        "landmarks": [{"id": k, "pos": f.xz(x - 0.5, y - 0.5)} for k, (x, y) in landmarks_px.items()],
        "rivers": [{"id": r["id"], "name": r["name"], "joins": r["joins"],
                    "points": [p + [round(w * f.mpp, 1)] for p, w in zip(f.line(r["points_px"]), r["width_px"])]}
                   for r in rivers],
        "lakes": [],
        "roads": [{"id": r["id"], "name": r["name"], "class": r["class"], "width_m": r["width_m"],
                   "points": f.line(r["points_px"])} for r in lines_["roads"]],
        "rail": [{"id": r["id"], "name": r["name"], "tracks": r["tracks"], "width_m": r["width_m"],
                  "points": f.line(r["points_px"])} for r in lines_["rail"]],
        "places": [],
    }
    for lk in lakes:
        outline = f.line(lk["outline_px"])
        cx, cz = np.mean(outline, axis=0)
        recipe["lakes"].append({"id": place_id("lake", cx, cz), "area_m2": round(lk["area_px"] * f.mpp ** 2),
                                "outline": outline})
    for p in found:
        cx, cz = f.xz(*p["centre_px"])
        item = {"id": place_id(p["kind"], cx, cz), "kind": p["kind"], "centre": [cx, cz],
                "built_m2": round(p["built_px"] * f.mpp ** 2), "outline": f.line(p["outline_px"])}
        if p["landmarks"]:
            item["landmarks"] = p["landmarks"]
        recipe["places"].append(item)

    # Building sites from the art's roofs (D19), each tied to the place it stands in.
    print("buildings...")
    place_img = Image.new("I", (W, H), -1)
    pd = ImageDraw.Draw(place_img)
    for i, p in enumerate(found):
        pd.polygon([tuple(q) for q in p["outline_px"]], fill=i)
    place_ids = np.asarray(place_img)
    def place_at(x, y):
        k = int(place_ids[min(max(int(y), 0), H - 1), min(max(int(x), 0), W - 1)])
        return recipe["places"][k]["id"] if k >= 0 else None
    sites, roof_px = buildings.extract(rgb, land == classify.CLASSES.index("built"),
                              [r["points_px"] for r in lines_["roads"] + lines_["rail"]], place_at)
    recipe["buildings"] = []
    for b in sites:
        x, z = f.xz(b["x_px"], b["y_px"])
        recipe["buildings"].append({"id": place_id("building", x, z).replace("@", "@") , "pos": [x, z],
                                    "angle": round(b["angle"], 4), "art_length_m": round(b["length_px"] * f.mpp, 1),
                                    "art_width_m": round(b["width_px"] * f.mpp, 1), "roof": b["roof"], "kind": b["kind"], "place": b["place"]})
    # Guided landmark buildings (guides.json). Automatic finds inside the guides' exclusion boxes are dropped (at the
    # works they are yards, cars and coal; at the glasshouses, pieces of glass); elsewhere overlaps settle it.
    boxes = guides.get("no_auto_buildings_px", [])
    def excluded(b):
        px = ((b["pos"][0] + WORLD_SIZE / 2) / f.mpp - 0.5, (b["pos"][1] + WORLD_SIZE / 2) / f.mpp - 0.5)
        return any(x0 <= px[0] <= x1 and y0 <= px[1] <= y1 for x0, y0, x1, y1 in boxes)
    recipe["buildings"] = [b for b in recipe["buildings"] if not excluded(b)]
    for g in guides.get("buildings", []):
        # "rows": [count, spacing_m] repeats the building side by side, across its length.
        count, spacing = g.get("rows", [1, 0])
        a = np.radians(g["angle_deg"])
        for k in range(count):
            off = (k - (count - 1) / 2) * spacing
            x, z = f.xz(*g["at"])
            x, z = x - np.sin(a) * off, z + np.cos(a) * off
            item = {"id": g["id"] if count == 1 else f"{g['id']}_{k + 1:02d}", "pos": [round(float(x), 2), round(float(z), 2)],
                    "angle": round(float(a), 4), "kind": "guided", "place": place_at(*g["at"]), "size_m": g["size_m"],
                    "style": g["style"], "levels": g.get("levels")}
            for key in ("type", "start_year", "preset"):
                if key in g: item[key] = g[key]
            recipe["buildings"].append(item)
    # Ids from position: two roofs within 50 m share a rounding cell, so ids use 10 m here.
    for item in recipe["buildings"]:
        if item["kind"] != "guided":
            item["id"] = f"building@{int(round(item['pos'][0] / 10) * 10)},{int(round(item['pos'][1] / 10) * 10)}"
    seen = {}
    for item in recipe["buildings"]:
        n = seen.get(item["id"], 0); seen[item["id"]] = n + 1
        if n: item["id"] += f"#{n}"
    print(f"  {len(recipe['buildings'])} building sites ({sum(1 for b in recipe['buildings'] if b['place'])} in places)")

    OUT.mkdir(parents=True, exist_ok=True)
    # The art paints its roads and rail ~20 m wide; the game models them at their real width. Paint them out of the
    # colour (inpainted from the surroundings) and give the land under them its neighbours' class (D14). The art's
    # roofs go too: the buildings stand there now, at their real size (D19).
    # The brooks too (D23): the game carves and fills them at their real width, and the art's dark outline beside the
    # painted band smeared into dark blobs along their banks. In the band only the water keeps its class (a gravel
    # bed): the dark outline read as a one-pixel strip of marsh, whose mud blended into dark scallops on the banks.
    brook_img = Image.new("1", (W, H), 0)
    bd = ImageDraw.Draw(brook_img)
    for r in rivers:
        if max(r["width_px"]) * f.mpp >= 20:
            continue
        pts = r["points_px"]
        for (a, b), w in zip(zip(pts, pts[1:]), r["width_px"]):
            bd.line([tuple(a), tuple(b)], fill=1, width=int(round(w + 5)))
    brooks_px = np.asarray(brook_img, dtype=bool)
    brook_banks = brooks_px & (land != classify.CLASSES.index("water"))
    colour, land = remove_painted_lines(rgb, land, lines_, ndimage.binary_dilation(roof_px, iterations=1) | brooks_px, brook_banks)
    Image.fromarray((colour * 255).astype(np.uint8)).save(OUT / "colour.webp", quality=92, method=6)
    recipe["colour"] = "colour.webp"

    pal = Image.fromarray(land, mode="P")
    pal.putpalette(sum((list(classify.COLOURS[c]) for c in classify.CLASSES), []))
    pal.save(OUT / "landcover.png", optimize=True)
    # The same classes as raw bytes (row-major, row 0 north), gzipped: trivial to read from C# without an image library.
    import gzip
    with gzip.GzipFile(OUT / "landcover.u8.gz", "wb", mtime=0) as gz:
        gz.write(land.astype(np.uint8).tobytes())
    # Buildings one per line: there are thousands of them.
    body = {k: v for k, v in recipe.items() if k != "buildings"}
    text = json.dumps(body, indent=1)[:-2]
    text += ',\n "buildings": [\n' + ",\n".join("  " + json.dumps(b) for b in recipe["buildings"]) + "\n ]\n}"
    (OUT / "wierna.world.json").write_text(text, encoding="utf-8")
    preview(rgb, land, rivers, lakes, lines_, found, landmarks_px, sites).resize((PREVIEW_PX, PREVIEW_PX), Image.LANCZOS) \
        .save(OUT / "preview.jpg", quality=85)

    print(f"wrote {OUT}: {len(recipe['rivers'])} rivers, {len(recipe['lakes'])} lakes, {len(recipe['roads'])} roads, "
          f"{len(recipe['rail'])} rail, {len(recipe['places'])} places "
          f"({sum(p['kind'] == 'settlement' for p in recipe['places'])} settlements)")


PAINTED_ROAD_HALF_PX = 4.5   # the art's rail band, ~18 m wide at 3.92 m per pixel
ROAD_SEARCH_HALF_PX = 9      # look this far either side of a traced road for its painted band


def remove_painted_lines(rgb, land, lines_, roofs, reclass=None):
    from scipy import ndimage
    H, W, _ = rgb.shape
    def near(lines, half):
        img = Image.new("1", (W, H), 0)
        d = ImageDraw.Draw(img)
        for r in lines:
            d.line([tuple(p) for p in r["points_px"]], fill=1, width=int(half * 2))
        return np.asarray(img, dtype=bool)

    # Roads: the pale, unsaturated pixels near the traced line, i.e. the painted band itself (and its bridge),
    # grown a little to take its soft edge. Rail: a band around the line (the art draws it dark and busy).
    lum = rgb.mean(-1)
    sat = rgb.max(-1) - rgb.min(-1)
    local = ndimage.uniform_filter(lum, 15)
    pale = (lum > local + 0.04) & (sat < 0.10)
    road_mask = near(lines_["roads"], ROAD_SEARCH_HALF_PX) & pale
    road_mask = ndimage.binary_dilation(ndimage.binary_closing(road_mask, iterations=2), iterations=2)
    road_mask |= near(lines_["roads"], 1.5)
    mask = road_mask | near(lines_["rail"], PAINTED_ROAD_HALF_PX)
    line_mask = mask.copy() if reclass is None else mask | reclass
    mask = mask | roofs
    # Inpaint by normalised convolution at growing scales: each masked pixel takes the blurred colour of the
    # unmasked pixels around it, the closest scale that has enough of them.
    colour = rgb.copy()
    known = (~mask).astype(np.float64)
    filled = np.zeros(mask.shape, bool)
    for sigma in (3, 6, 12, 24):
        w = ndimage.gaussian_filter(known, sigma)
        for c in range(3):
            num = ndimage.gaussian_filter(rgb[..., c] * known, sigma)
            take = mask & ~filled & (w > 0.15)
            colour[..., c][take] = (num / np.maximum(w, 1e-6))[take]
        filled |= mask & (w > 0.15)
    # A little grain so the patch doesn't read as a smooth smear.
    rng = np.random.default_rng(3)
    colour[mask] += rng.normal(0, 0.012, (int(mask.sum()), 3))
    colour = np.clip(colour, 0, 1)
    # Land class under the band: the nearest class outside it (roofs keep theirs: built).
    _, (iy, ix) = ndimage.distance_transform_edt(line_mask, return_indices=True)
    land = land[iy, ix]
    return colour, land


def preview(rgb, land, rivers, lakes, lines_, found, landmarks_px, recipe_buildings_px=()):
    pal = np.array([classify.COLOURS[c] for c in classify.CLASSES], np.float32)
    img = Image.fromarray((0.35 * pal[land] + 0.65 * rgb * 255).astype(np.uint8))
    d = ImageDraw.Draw(img)
    for p in found:
        d.polygon([tuple(q) for q in p["outline_px"]], outline=(255, 255, 255) if p["kind"] == "settlement" else (200, 200, 200),
                  width=3 if p["kind"] == "settlement" else 1)
    for lk in lakes:
        d.polygon([tuple(q) for q in lk["outline_px"]], outline=(0, 120, 255), width=3)
    for r in rivers:
        d.line([tuple(q) for q in r["points_px"]], fill=(0, 60, 220), width=5 if r["id"] == "wierna" else 3)
    for r in lines_["roads"]:
        d.line([tuple(q) for q in r["points_px"]], fill={"main": (230, 30, 30), "local": (250, 150, 0), "track": (160, 100, 50)}[r["class"]], width=4)
    for r in lines_["rail"]:
        d.line([tuple(q) for q in r["points_px"]], fill=(20, 20, 20), width=6)
    for b in recipe_buildings_px:
        c, s_ = np.cos(b["angle"]), np.sin(b["angle"])
        hl, hw = b["length_px"] / 2, b["width_px"] / 2
        corners = [(b["x_px"] + c * a - s_ * w, b["y_px"] + s_ * a + c * w) for a, w in ((-hl, -hw), (hl, -hw), (hl, hw), (-hl, hw))]
        d.polygon(corners, outline=(255, 230, 0), width=1)
    for k, (x, y) in landmarks_px.items():
        d.ellipse([x - 12, y - 12, x + 12, y + 12], outline=(255, 0, 255), width=4)
        d.text((x + 16, y - 8), k, fill=(255, 255, 255))
    return img


if __name__ == "__main__":
    main()
