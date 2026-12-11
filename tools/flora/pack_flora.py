"""Pack Tom's vegetation for the game (D17).

    python -I tools/flora/pack_flora.py        # from the repo root → Game/assets/flora/

For every species in content/vegetation/flora.json and both specimens (A, B), the three LOD GLBs of the
Polish_Landscapes "Varied" set become one GLB with three nodes (LOD0, LOD1, LOD2) whose meshes share one set of
materials and textures. The source files each embed the same textures, so this cuts disk and VRAM to a third.
Also writes Game/assets/flora/flora.json: the species table the game reads (ids, layers, heights, autumn).
"""
import csv
import json
import pathlib
import re
import struct

ROOT = pathlib.Path(__file__).resolve().parents[2]
OUT = ROOT / "Game" / "assets" / "flora"


def read_glb(path):
    b = path.read_bytes()
    assert b[:4] == b"glTF"
    n = struct.unpack_from("<I", b, 12)[0]
    j = json.loads(b[20:20 + n])
    bin_len = struct.unpack_from("<I", b, 20 + n)[0]
    return j, b[20 + n + 8:20 + n + 8 + bin_len]


def write_glb(path, j, binary):
    js = json.dumps(j, separators=(",", ":")).encode("utf-8")
    js += b" " * ((4 - len(js) % 4) % 4)
    binary += b"\0" * ((4 - len(binary) % 4) % 4)
    total = 12 + 8 + len(js) + 8 + len(binary)
    with open(path, "wb") as f:
        f.write(struct.pack("<III", 0x46546C67, 2, total))
        f.write(struct.pack("<II", len(js), 0x4E4F534A)); f.write(js)
        f.write(struct.pack("<II", len(binary), 0x004E4942)); f.write(binary)


def merge(lod_paths):
    """LOD0's file is the base (materials, textures); LOD1/LOD2 contribute only their mesh data."""
    base, base_bin = read_glb(lod_paths[0])
    out = {k: v for k, v in base.items() if k not in ("nodes", "scenes", "scene", "meshes")}
    buffer = bytearray(base_bin)
    accessors, views = list(base["accessors"]), list(base["bufferViews"])
    meshes, nodes = [], []
    for lod, path in enumerate(lod_paths):
        j, binary = (base, base_bin) if lod == 0 else read_glb(path)
        if lod == 0:
            remap = {i: i for i in range(len(j["accessors"]))}
        else:
            # Append only the buffer views the mesh's accessors use (not this file's copy of the textures),
            # then the accessors, re-indexed.
            mesh0 = j["meshes"][j["nodes"][0]["mesh"]]
            used = set()
            for p in mesh0["primitives"]:
                used.update(p["attributes"].values())
                if "indices" in p: used.add(p["indices"])
            view_map = {}
            for vi in sorted({j["accessors"][a]["bufferView"] for a in used}):
                v = dict(j["bufferViews"][vi])
                while len(buffer) % 4: buffer.append(0)
                start = v.get("byteOffset", 0)
                v["byteOffset"] = len(buffer); v["buffer"] = 0
                buffer += binary[start:start + v["byteLength"]]
                view_map[vi] = len(views); views.append(v)
            remap = {}
            for ai in sorted(used):
                a = dict(j["accessors"][ai]); a["bufferView"] = view_map[a["bufferView"]]
                remap[ai] = len(accessors); accessors.append(a)
        mesh = j["meshes"][j["nodes"][0]["mesh"]]
        prims = []
        for p in mesh["primitives"]:
            p = json.loads(json.dumps(p))
            p["attributes"] = {k: remap[v] for k, v in p["attributes"].items()}
            if "indices" in p: p["indices"] = remap[p["indices"]]
            # Materials: same order (wood, foliage) in every LOD of the set; use LOD0's.
            prims.append(p)
        meshes.append({"name": f"LOD{lod}", "primitives": prims})
        nodes.append({"name": f"LOD{lod}", "mesh": lod})
    out.update(accessors=accessors, bufferViews=views, meshes=meshes, nodes=[{"name": "Plant", "children": [0, 1, 2]}] + [
        dict(n, mesh=n["mesh"]) for n in nodes])
    # Node 0 is the root; LOD nodes follow it.
    out["nodes"][0]["children"] = [1, 2, 3]
    for i in range(1, 4): out["nodes"][i]["mesh"] = i - 1
    out["scenes"] = [{"nodes": [0]}]
    out["scene"] = 0
    out["buffers"] = [{"byteLength": len(buffer)}]
    return out, bytes(buffer)


def _accessor(j, binary, index):
    import numpy as np
    acc = j["accessors"][index]
    view = j["bufferViews"][acc["bufferView"]]
    start = view.get("byteOffset", 0) + acc.get("byteOffset", 0)
    comps = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}[acc["type"]]
    dtype = {5126: np.float32, 5125: np.uint32, 5123: np.uint16, 5121: np.uint8}[acc["componentType"]]
    size = np.dtype(dtype).itemsize * comps
    stride = view.get("byteStride", size)
    raw = np.frombuffer(binary, dtype=np.uint8, count=stride * (acc["count"] - 1) + size, offset=start)
    rows = np.lib.stride_tricks.as_strided(raw, shape=(acc["count"], size), strides=(stride, 1))
    return rows.copy().view(dtype).reshape(acc["count"], comps)


def trunk_radius(path, height=0.8):
    """The trunk at 0.8 m up, for collision (D25): [x, z, radius] in metres, the centre relative to the plant's
    origin (trunks lean). The wood triangles are cut by that plane; the centre is the cut points' median and the radius
    their median distance from it (low branches spread further but are few at that height). [0, 0, 0] when no wood
    reaches that height (reeds)."""
    import numpy as np
    j, binary = read_glb(path)
    rs = []
    for mesh in j["meshes"]:
        for prim in mesh["primitives"]:
            mat = j["materials"][prim["material"]]["name"].lower() if "material" in prim else ""
            if "wood" not in mat or "indices" not in prim:
                continue
            pos = _accessor(j, binary, prim["attributes"]["POSITION"])
            tri = _accessor(j, binary, prim["indices"]).reshape(-1, 3)
            a, b, c = pos[tri[:, 0]], pos[tri[:, 1]], pos[tri[:, 2]]
            for p0, p1 in ((a, b), (b, c), (c, a)):
                y0, y1 = p0[:, 1] - height, p1[:, 1] - height
                cross = (y0 * y1) < 0
                t = (y0[cross] / (y0[cross] - y1[cross]))[:, None]
                q = p0[cross] + (p1[cross] - p0[cross]) * t
                rs.append(q)
    q = np.concatenate(rs) if rs else np.zeros((0, 3))
    q = q[np.hypot(q[:, 0], q[:, 2]) < 2.0]
    if not len(q):
        return [0.0, 0.0, 0.0]
    cx, cz = float(np.median(q[:, 0])), float(np.median(q[:, 2]))
    r = float(np.median(np.hypot(q[:, 0] - cx, q[:, 2] - cz)))
    return [round(cx, 3), round(cz, 3), round(r, 3)]


def main():
    cfg = json.loads(re.sub(r"^\s*//.*$", "", (ROOT / "content" / "vegetation" / "flora.json").read_text(encoding="utf-8"), flags=re.M))
    src = pathlib.Path(cfg["source"])
    catalog = {r["file"]: r for r in csv.DictReader(open(src / "catalog.csv", encoding="utf-8"))}
    OUT.mkdir(parents=True, exist_ok=True)
    table = []
    total = 0
    for sp in cfg["species"]:
        heights, trunks = [], []
        for v in "AB":
            lods = [src / sp["dir"] / f"{sp['id']}_{v}_LOD{n}.glb" for n in range(3)]
            j, binary = merge(lods)
            dest = OUT / f"{sp['id']}_{v}.glb"
            write_glb(dest, j, binary)
            total += dest.stat().st_size
            heights.append(float(catalog[f"{sp['dir']}/{sp['id']}_{v}_LOD0.glb"]["height_m"]))
            trunks.append(trunk_radius(lods[0]))
        table.append({"id": sp["id"], "layer": sp["layer"], "autumn": sp["autumn"], "height_m": heights, "trunk_m": trunks,
                      "common_name": catalog[f"{sp['dir']}/{sp['id']}_A_LOD0.glb"]["common_name"]})
        print(f"{sp['id']}: {heights[0]:.1f} / {heights[1]:.1f} m, trunk r {trunks[0][2]:.2f} / {trunks[1][2]:.2f} m")
    (OUT / "flora.json").write_text(json.dumps({"species": table}, indent=1), encoding="utf-8")
    print(f"{len(table)} species, {len(table) * 2} files, {total / 1048576:.1f} MB")


if __name__ == "__main__":
    main()
