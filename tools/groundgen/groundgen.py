"""Ground layers for the terrain shader, from Tom's Zone texture pack (D14).

    python -I tools/groundgen/groundgen.py      # from the repo root → Game/assets/ground/

layers.json says which pack material each layer uses. The pack is colour only, so this derives the rest:
    <layer>_albedo.png     the pack's colour map, as is (512 px)
    <layer>_normal.png     from the colour's lightness as a height proxy (OpenGL convention, as Godot expects)
    <layer>_roughness.png  the pack's roughness hint, varied a little with the lightness (darker = damper = smoother)
Everything tiles: the derived maps wrap around the edges like the colour does.
"""
import csv
import json
import pathlib

import numpy as np
from PIL import Image
from scipy import ndimage

ROOT = pathlib.Path(__file__).resolve().parents[2]
OUT = ROOT / "Game" / "assets" / "ground"
NORMAL_STRENGTH = 1.5   # brightness is only a guess at height: keep the relief gentle


def main():
    cfg = json.loads((pathlib.Path(__file__).parent / "layers.json").read_text(encoding="utf-8"))
    pack = ROOT / cfg["pack"]
    hints = roughness_hints(pack)
    OUT.mkdir(parents=True, exist_ok=True)
    sheet = Image.new("RGB", (256 * len(cfg["layers"]), 512))
    for i, entry in enumerate(cfg["layers"]):
        name = entry["layer"]
        rgb = Image.open(pack / entry["file"]).convert("RGB")
        if rgb.size != (512, 512):
            rgb = rgb.resize((512, 512), Image.LANCZOS)
        rgb.save(OUT / f"{name}_albedo.png")
        a = np.asarray(rgb, dtype=np.float64) / 255.0
        lum = a @ [0.2126, 0.7152, 0.0722]
        height = ndimage.gaussian_filter(lum, 1.2, mode="wrap")
        dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * NORMAL_STRENGTH * 4
        dy = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) * NORMAL_STRENGTH * 4
        n = np.stack([-dx, dy, np.ones_like(height)], -1)
        n /= np.linalg.norm(n, axis=-1, keepdims=True)
        normal = ((n * 0.5 + 0.5) * 255).astype(np.uint8)
        Image.fromarray(normal).save(OUT / f"{name}_normal.png")
        hint = hints.get(entry["file"], 0.85)
        rough = np.clip(hint + (lum - lum.mean()) * 0.4, 0.05, 1.0)
        Image.fromarray((rough * 255).astype(np.uint8)).save(OUT / f"{name}_roughness.png")
        sheet.paste(rgb.resize((256, 256)), (i * 256, 0))
        sheet.paste(Image.fromarray(normal).resize((256, 256)), (i * 256, 256))
        print(f"{name}: {entry['file']} (roughness {hint})")
    sheet.save(pathlib.Path(__file__).parent / "contact_sheet.png")
    (OUT / "layers.json").write_text(json.dumps(
        {"layers": [e["layer"] for e in cfg["layers"]], "tile_m": [e.get("tile_m", 4) for e in cfg["layers"]],
         "tint": [e.get("tint", 0.4) for e in cfg["layers"]]}, indent=1),
        encoding="utf-8")


def roughness_hints(pack):
    """Suggested roughness per file, from whichever indexes the pack has: the first pack's CSV, or the Direct set's
    JSON files (`textures[].roughness_hint` in the pilot, `materials[].suggested_roughness` in the continuation)."""
    hints = {}
    for csv_path in pack.glob("material-index*.csv"):
        with open(csv_path, encoding="utf-8") as f:
            for row in csv.DictReader(f):
                hints[row["path"]] = float(row["roughness_hint"])
    for json_path in pack.glob("material-index*.json"):
        d = json.loads(json_path.read_text(encoding="utf-8"))
        for item in d.get("textures", []) + d.get("materials", []):
            value = item.get("roughness_hint", item.get("suggested_roughness"))
            if value is not None and "file" in item:
                hints[item["file"]] = float(value)
    return hints


if __name__ == "__main__":
    main()
