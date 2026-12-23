"""Convert Natural Earth's land boundary lines into a compact binary blob.

The layout is land.bin's, with open lines in place of closed rings (little-endian):
    magic  4s   "DFGB"
    ver    u16  1
    lines  u16
    per line:
        count u16
        count * (i16 lon, i16 lat)   quantised at SCALE units per degree

Usage:
    python make_borders_bin.py ne_50m_admin_0_boundary_lines_land.geojson \
                               ../Assets/land.bin ../Assets/borders.bin

land.bin is read as well because the coastlines in it have been simplified. A border that
stops exactly where the real coast is would stop short of the drawn one, or run out into the
sea, so loose ends are moved onto the nearest drawn coast.

The input is Natural Earth 1:50m, public domain, 760 KB. Like the coastline source it is not
committed; Assets/borders.bin is. Fetch it from:

    https://github.com/nvkelso/natural-earth-vector/blob/master/geojson/ne_50m_admin_0_boundary_lines_land.geojson
"""
import json
import math
import struct
import sys
from collections import Counter

from make_land_bin import SCALE, dp

TOLERANCE = 0.07       # degrees; half a pixel on a 1080p globe
LONGEST = 2.5          # degrees between points, so a straight border follows the curve
REACH = 0.6            # how far a loose end may be moved to meet the coast, degrees


def read_rings(path):
    with open(path, "rb") as fh:
        blob = fh.read()
    assert blob[:4] == b"DFGL", "not a land.bin"
    count, at, rings = struct.unpack_from("<H", blob, 6)[0], 8, []
    for _ in range(count):
        n = struct.unpack_from("<H", blob, at)[0]
        v = struct.unpack_from(f"<{2 * n}h", blob, at + 2)
        at += 2 + 4 * n
        rings.append([(v[2 * i] / SCALE, v[2 * i + 1] / SCALE) for i in range(n)])
    return rings


def nearest_on_coast(p, rings):
    """Closest point on any drawn coastline, and how far off it is in degrees."""
    px, py = p
    k = max(0.05, math.cos(math.radians(py)))      # a degree of longitude is shorter up here
    best, where = 1e9, p
    for ring in rings:
        for (ax, ay), (bx, by) in zip(ring, ring[1:]):
            if min(ay, by) - py > REACH or py - max(ay, by) > REACH:
                continue
            dx, dy = (bx - ax) * k, by - ay
            seg = dx * dx + dy * dy
            t = 0.0 if seg == 0 else max(0.0, min(1.0, ((px - ax) * k * dx + (py - ay) * dy) / seg))
            qx, qy = ax + (bx - ax) * t, ay + dy * t
            d = math.hypot((px - qx) * k, py - qy)
            if d < best:
                best, where = d, (qx, qy)
    return best, where


def on_land(p, rings):
    """Even-odd test against the drawn coastlines."""
    x, y = p
    inside = False
    for ring in rings:
        for (ax, ay), (bx, by) in zip(ring, ring[1:]):
            if (ay > y) != (by > y) and x < ax + (y - ay) / (by - ay) * (bx - ax):
                inside = not inside
    return inside


def trim(line, rings):
    """Cuts off whatever runs out to sea from the far end, exactly at the drawn coast."""
    line = list(line)
    while len(line) >= 2 and not on_land(line[-1], rings) and not on_land(line[-2], rings):
        line.pop()
    if len(line) >= 2 and not on_land(line[-1], rings):
        a, b = line[-2], line[-1]
        for _ in range(24):
            mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)
            if on_land(mid, rings):
                a = mid
            else:
                b = mid
        line[-1] = a
    return line


def densify(line):
    out = [line[0]]
    for (ax, ay), (bx, by) in zip(line, line[1:]):
        n = max(1, math.ceil(math.hypot(bx - ax, by - ay) / LONGEST))
        out += [(ax + (bx - ax) * i / n, ay + (by - ay) * i / n) for i in range(1, n + 1)]
    return out


def main(src, land, dst):
    with open(src, "r", encoding="utf-8") as fh:
        data = json.load(fh)
    rings = read_rings(land)

    lines, raw, at_sea = [], 0, 0
    for feat in data["features"]:
        g = feat["geometry"]
        parts = [g["coordinates"]] if g["type"] == "LineString" else g["coordinates"]
        for part in parts:
            pts = [(float(c[0]), float(c[1])) for c in part]
            raw += len(pts)
            if len(pts) < 2:
                continue
            lines.append(pts)

    # An end nothing else touches is one that reaches the sea.
    def key(p):
        return round(p[0], 4), round(p[1], 4)

    ends = Counter(key(p) for line in lines for p in (line[0], line[-1]))
    inner = {key(p) for line in lines for p in line[1:-1]}
    out, moved, loose = [], [], 0
    for line in lines:
        # A few run down the middle of a strait, or carry on along one after leaving the land.
        # With no coast beneath them they look like a scratch on the water.
        simp = densify(dp(line, TOLERANCE))
        simp = trim(trim(simp, rings)[::-1], rings)[::-1]
        if len(simp) < 2:
            at_sea += 1
            print("  at sea, left out: near lat %.1f lon %.1f" % (line[0][1], line[0][0]))
            continue
        for i in (0, -1):
            p = simp[i]
            if ends[key(p)] > 1 or key(p) in inner:
                continue
            d, q = nearest_on_coast(p, rings)
            if d <= REACH:
                simp[i] = q
                moved.append(d)
            else:
                loose += 1
        out.append(simp)
    out.sort(key=len, reverse=True)

    with open(dst, "wb") as fh:
        fh.write(b"DFGB")
        fh.write(struct.pack("<HH", 1, len(out)))
        for line in out:
            fh.write(struct.pack("<H", len(line)))
            for lon, lat in line:
                fh.write(struct.pack("<hh", round(lon * SCALE), round(lat * SCALE)))

    print(f"lines {len(out)}  points {raw} -> {sum(map(len, out))}")
    print(f"ends moved to the coast {len(moved)}, by {sum(moved) / max(1, len(moved)):.2f} deg "
          f"on average and {max(moved, default=0):.2f} at most; left loose inland {loose}; lines at sea left out {at_sea}")


if __name__ == "__main__":
    main(*sys.argv[1:4])
