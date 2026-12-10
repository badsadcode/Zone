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

    OUT.mkdir(parents=True, exist_ok=True)
    pal = Image.fromarray(land, mode="P")
    pal.putpalette(sum((list(classify.COLOURS[c]) for c in classify.CLASSES), []))
    pal.save(OUT / "landcover.png", optimize=True)
    # The same classes as raw bytes (row-major, row 0 north), gzipped: trivial to read from C# without an image library.
    import gzip
    with gzip.GzipFile(OUT / "landcover.u8.gz", "wb", mtime=0) as gz:
        gz.write(land.astype(np.uint8).tobytes())
    (OUT / "wierna.world.json").write_text(json.dumps(recipe, indent=1), encoding="utf-8")
    preview(rgb, land, rivers, lakes, lines_, found, landmarks_px).resize((PREVIEW_PX, PREVIEW_PX), Image.LANCZOS) \
        .save(OUT / "preview.jpg", quality=85)

    print(f"wrote {OUT}: {len(recipe['rivers'])} rivers, {len(recipe['lakes'])} lakes, {len(recipe['roads'])} roads, "
          f"{len(recipe['rail'])} rail, {len(recipe['places'])} places "
          f"({sum(p['kind'] == 'settlement' for p in recipe['places'])} settlements)")


def preview(rgb, land, rivers, lakes, lines_, found, landmarks_px):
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
    for k, (x, y) in landmarks_px.items():
        d.ellipse([x - 12, y - 12, x + 12, y + 12], outline=(255, 0, 255), width=4)
        d.text((x + 16, y - 8), k, fill=(255, 255, 255))
    return img


if __name__ == "__main__":
    main()
