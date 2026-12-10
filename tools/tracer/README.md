# Map tracer

Turns Tom's map art into the world recipe (TECH_PLAN §2.1, D5, D10).

```powershell
pip install -r tools/tracer/requirements.txt
python -I tools/tracer/trace.py
```

Writes `content/world/wierna/`: `wierna.world.json` (the recipe, world metres), `landcover.png` (one class per map
pixel), `preview.jpg` (everything over the art). About a minute.

## How it works

| Stage | File | Method |
|---|---|---|
| Land cover | `classify.py`, `features.py` | Colour at two scales + texture; each pixel takes the vote of its nearest training pixels from `samples.json`; then map rules (marsh only near water, orchards are big blocks, small water blobs are roofs). |
| Rivers, lakes | `water.py` | Rivers: cheapest path between the waypoints in `guides.json` through the water mask (hugs the centreline, crosses bridges); width measured along it. Lakes: water bodies no river runs through. |
| Roads, rail | `roads.py` | Ridge filter finds pale lines (roads) and dark lines (rail); the router snaps the waypoints onto them; Chaikin smoothing. Widths are real ones, not the art's. |
| Places | `places.py` | Dense built-up areas (roads cut out) become settlements (≥ ~23,000 m² of buildings) or farmsteads. Ids come from position (50 m), so they survive a retrace. |

## Tweaking (Tom: "close, then tweak")

- **A whole area is the wrong class:** add a patch of the right class over it in `samples.json` (centre in map pixels).
- **A river, road or rail goes the wrong way:** move or add a waypoint in `guides.json`. Waypoints only need to be near.
- **A missing road or brook:** add an entry to `guides.json`.
- **Something is not water:** add a box to `not_water` in `guides.json`.
- Thresholds are named constants at the top of each stage file.

Map pixels: 2088 px for 8192 m (3.92 m per pixel), column 0 west, row 0 north.
