"""Skeleton → graph → polylines. Shared by rivers, roads and rail."""
import numpy as np
from scipy import ndimage
from skimage.morphology import skeletonize

_N8 = [(-1, -1), (-1, 0), (-1, 1), (0, -1), (0, 1), (1, -1), (1, 0), (1, 1)]


def skeleton(mask):
    return skeletonize(mask)


def trace_paths(skel):
    """Splits a skeleton into paths between junctions and ends. Returns a list of [(row, col), ...]."""
    sk = skel.astype(bool)
    nb = ndimage.convolve(sk.astype(np.uint8), np.ones((3, 3), np.uint8), mode="constant") - 1
    nb[~sk] = 0
    nodes = sk & (nb != 2)
    visited = np.zeros_like(sk)
    H, W = sk.shape
    paths = []

    def neighbours(r, c):
        for dr, dc in _N8:
            rr, cc = r + dr, c + dc
            if 0 <= rr < H and 0 <= cc < W and sk[rr, cc]:
                yield rr, cc

    starts = list(zip(*np.nonzero(nodes)))
    for r0, c0 in starts:
        for r1, c1 in neighbours(r0, c0):
            if visited[r1, c1] and not nodes[r1, c1]:
                continue
            path = [(r0, c0), (r1, c1)]
            prev, cur = (r0, c0), (r1, c1)
            while not nodes[cur]:
                visited[cur] = True
                nxt = [p for p in neighbours(*cur) if p != prev and p not in path[-3:]]
                if not nxt:
                    break
                prev, cur = cur, nxt[0]
                path.append(cur)
            key = (min(path[0], path[-1]), max(path[0], path[-1]), len(path))
            paths.append((key, path))
    # Junction-to-junction paths are found from both ends: keep one of each.
    unique = {}
    for key, path in paths:
        unique.setdefault(key, path)
    # Closed loops with no node (a lake's skeleton ring) are ignored: lakes are polygons.
    return list(unique.values())


def simplify(points, tolerance):
    """Douglas–Peucker on a list of (x, y)."""
    pts = np.asarray(points, float)
    if len(pts) < 3:
        return pts
    keep = np.zeros(len(pts), bool)
    keep[[0, -1]] = True
    stack = [(0, len(pts) - 1)]
    while stack:
        a, b = stack.pop()
        if b <= a + 1:
            continue
        seg = pts[b] - pts[a]
        norm = np.hypot(*seg) or 1.0
        d = np.abs(np.cross(seg, pts[a + 1:b] - pts[a])) / norm
        i = int(d.argmax())
        if d[i] > tolerance:
            keep[a + 1 + i] = True
            stack += [(a, a + 1 + i), (a + 1 + i, b)]
    return pts[keep]


def simplify_ring(points, tolerance):
    """Douglas–Peucker for a closed ring (first point may equal the last): split at the farthest point."""
    pts = np.asarray(points, float)
    if len(pts) > 1 and np.allclose(pts[0], pts[-1]):
        pts = pts[:-1]
    if len(pts) < 4:
        return pts
    far = int(np.hypot(*(pts - pts[0]).T).argmax())
    a = simplify(pts[:far + 1], tolerance)
    b = simplify(np.vstack([pts[far:], pts[:1]]), tolerance)
    return np.vstack([a[:-1], b[:-1]])


def chaikin(points, iterations=2):
    """Corner cutting: turns a pixel staircase into a smooth curve; keeps both end points."""
    pts = np.asarray(points, float)
    for _ in range(iterations):
        if len(pts) < 3:
            break
        q = 0.75 * pts[:-1] + 0.25 * pts[1:]
        r = 0.25 * pts[:-1] + 0.75 * pts[1:]
        mid = np.empty((2 * len(q), 2))
        mid[0::2], mid[1::2] = q, r
        pts = np.vstack([pts[:1], mid[1:-1], pts[-1:]])
    return pts


def path_length(path):
    p = np.asarray(path, float)
    return float(np.hypot(*np.diff(p, axis=0).T).sum()) if len(p) > 1 else 0.0


def prune_spurs(paths, min_len, is_end):
    """Removes paths shorter than min_len that end in a dead end (skeleton whiskers)."""
    return [p for p in paths if path_length(p) >= min_len or not (is_end(p[0]) or is_end(p[-1]))]
