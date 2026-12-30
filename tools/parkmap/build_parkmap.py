#!/usr/bin/env python3
"""
Builds src/ShinyWonderland/Resources/Raw/parkmap.json - the vector data behind the custom park map.

Geometry source: OpenStreetMap (c) OpenStreetMap contributors, ODbL - https://www.openstreetmap.org/copyright
Only shapes and positions are used; the app draws them in its own illustrated style. Keep the attribution line.

Usage:
    python3 tools/parkmap/build_parkmap.py                       # downloads from the Overpass API
    python3 tools/parkmap/build_parkmap.py ways.json nodes.json  # saved Overpass responses

The map is locked to the park, the lots beside it and the front gate. Coordinates are metres
(x east, y south) from the north-west corner of that area, so the app places anything with a GPS
fix (rides, you, your car) with one linear projection - well under a metre off at this size.
"""
import json
import math
import os
import random
import sys
import urllib.parse
import urllib.request

# download area - generous, the map is cropped to the park + lots afterwards
FETCH = (43.8355, -79.5485, 43.8495, -79.5345)
OUT = os.path.join(os.path.dirname(__file__), "..", "..", "src", "ShinyWonderland", "Resources", "Raw", "parkmap.json")

PARK_NAME = "Canada's Wonderland"
GATE_NAME = "Front Gate"
LOT_REACH_M = 120    # parking lots within this distance of the park are part of the map
MARGIN_M = 35        # breathing room around the locked area

# headline rides that aren't coaster tracks in OSM - shown on the overview zoom with the coasters
FEATURED = ["Yukon Striker", "Behemoth", "Leviathan", "Drop Tower", "WindSeeker", "Wonder Mountain's Guardian", "Skyhawk"]

# themed areas whose rides only appear once you zoom in (kids & water park rides crowd the overview)
DETAIL_AREAS = ["Planet Snoopy", "KidZville", "Splash Works"]

RESIDENTIAL_BUILDINGS = {"detached", "semidetached_house", "terrace", "house", "apartments", "residential", "garage", "garages", "shed"}
POI_TYPES = {"fast_food": "food", "restaurant": "food", "cafe": "food", "ice_cream": "food", "toilets": "wc", "atm": "atm", "information": "info"}

# simplification tolerance (metres) per kind - finer for things you zoom in on
TOLERANCE = {"coaster": 0.4, "slide": 0.4, "building": 0.4, "path": 0.6, "aisle": 0.8}


class Projection:
    def __init__(self, north, west):
        self.lat0, self.lon0 = north, west
        self.m_lat = 111132.954 - 559.822 * math.cos(2 * math.radians(north)) + 1.175 * math.cos(4 * math.radians(north))
        self.m_lon = 111412.84 * math.cos(math.radians(north)) - 93.5 * math.cos(3 * math.radians(north))

    def xy(self, lat, lon):
        return ((lon - self.lon0) * self.m_lon, (self.lat0 - lat) * self.m_lat)


# ---------------------------------------------------------------- geometry helpers

def simplify(pts, tol):
    """Douglas-Peucker on a list of (x, y)."""
    if len(pts) < 3:
        return pts
    keep = [False] * len(pts)
    keep[0] = keep[-1] = True
    stack = [(0, len(pts) - 1)]
    while stack:
        a, b = stack.pop()
        ax, ay = pts[a]
        bx, by = pts[b]
        dx, dy = bx - ax, by - ay
        length = math.hypot(dx, dy)
        best, idx = 0.0, -1
        for i in range(a + 1, b):
            px, py = pts[i]
            d = abs(dy * px - dx * py + bx * ay - by * ax) / length if length else math.hypot(px - ax, py - ay)
            if d > best:
                best, idx = d, i
        if best > tol and idx > 0:
            keep[idx] = True
            stack.append((a, idx))
            stack.append((idx, b))
    return [p for p, k in zip(pts, keep) if k]


def stitch(ways):
    """Joins multipolygon member ways into closed rings."""
    rings = []
    pending = [list(w) for w in ways if len(w) > 1]
    while pending:
        ring = pending.pop(0)
        changed = True
        while ring[0] != ring[-1] and changed:
            changed = False
            for i, w in enumerate(pending):
                if w[0] == ring[-1]:
                    ring += w[1:]
                elif w[-1] == ring[-1]:
                    ring += w[::-1][1:]
                elif w[-1] == ring[0]:
                    ring = w[:-1] + ring
                elif w[0] == ring[0]:
                    ring = w[::-1][:-1] + ring
                else:
                    continue
                pending.pop(i)
                changed = True
                break
        rings.append(ring)
    return rings


def signed_area(pts):
    return sum(pts[i][0] * pts[(i + 1) % len(pts)][1] - pts[(i + 1) % len(pts)][0] * pts[i][1] for i in range(len(pts))) / 2


def point_in(pts, x, y):
    inside = False
    j = len(pts) - 1
    for i in range(len(pts)):
        xi, yi = pts[i]
        xj, yj = pts[j]
        if (yi > y) != (yj > y) and x < (xj - xi) * (y - yi) / (yj - yi) + xi:
            inside = not inside
        j = i
    return inside


def seg_dist(a, b, x, y):
    ax, ay = a
    bx, by = b
    dx, dy = bx - ax, by - ay
    t = 0.0 if dx == dy == 0 else max(0.0, min(1.0, ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy)))
    return math.hypot(ax + t * dx - x, ay + t * dy - y)


def bounds(pts):
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    return min(xs), min(ys), max(xs), max(ys)


def label_point(pts):
    """Grid search for the interior point furthest from the outline - centroids fall outside concave areas."""
    x0, y0, x1, y1 = bounds(pts)
    best, best_d = ((x0 + x1) / 2, (y0 + y1) / 2), -1.0
    steps = 40
    for gx in range(steps + 1):
        for gy in range(steps + 1):
            x = x0 + (x1 - x0) * gx / steps
            y = y0 + (y1 - y0) * gy / steps
            if not point_in(pts, x, y):
                continue
            d = min(seg_dist(pts[i], pts[(i + 1) % len(pts)], x, y) for i in range(len(pts)))
            if d > best_d:
                best, best_d = (x, y), d
    return best


# ---------------------------------------------------------------- OSM -> map kinds

def classify(tags, closed):
    """Returns the map kind for an OSM element, or None to drop it."""
    if tags.get("tourism") == "theme_park":
        return "park"
    if tags.get("place") == "locality" and "name" in tags:
        return "area"
    if tags.get("roller_coaster") == "track":
        return "coaster"
    if tags.get("roller_coaster") == "station" and closed:
        return "building"
    if tags.get("amenity") == "parking" and closed:
        return "parking"
    if tags.get("service") == "parking_aisle":
        return "aisle"
    if tags.get("leisure") == "swimming_pool" and closed:
        return "pool"
    if (tags.get("natural") == "water" or tags.get("water") or tags.get("amenity") == "fountain") and closed:
        return "water"
    if tags.get("waterway") in ("stream", "canal", "river") or tags.get("attraction") == "river_rafting":
        return "waterline"
    if tags.get("attraction") in ("water_slide", "tube_slide", "raft_slide"):
        return "slide"
    if tags.get("railway") in ("miniature", "monorail", "narrow_gauge"):
        return "rail"
    if tags.get("landuse") == "forest" or tags.get("natural") in ("wood", "scrub"):
        return "forest" if closed else None
    if (tags.get("landuse") in ("grass", "meadow", "recreation_ground") or tags.get("leisure") in ("garden", "park", "playground", "pitch")) and closed:
        return "green"
    if tags.get("natural") == "bare_rock" and closed:
        return "rock"
    if "building" in tags and closed:
        return None if tags["building"] in RESIDENTIAL_BUILDINGS else "building"
    hw = tags.get("highway")
    if hw in ("pedestrian", "footway") and tags.get("area") == "yes" and closed:
        return "plaza"
    if hw in ("footway", "pedestrian", "path", "steps", "cycleway"):
        return "path"
    if hw in ("tertiary", "unclassified", "residential", "service", "tertiary_link"):
        return "road"
    return None  # highways and anything else outside the park's world


def element_rings(el):
    """[(lat, lon) ring] for a way or multipolygon relation, plus whether it is an area."""
    if el["type"] == "way":
        geom = el.get("geometry") or []
        if len(geom) < 2:
            return [], False
        return [[(p["lat"], p["lon"]) for p in geom]], geom[0] == geom[-1] and len(geom) > 3
    if el["type"] == "relation":
        outers = [[(p["lat"], p["lon"]) for p in m["geometry"]] for m in el.get("members", []) if m.get("role") == "outer" and m.get("geometry")]
        return stitch(outers), True
    return [], False


def fetch():
    s, w, n, e = FETCH
    box = f"({s},{w},{n},{e})"
    query = (
        f"[out:json][timeout:90];(way{box};relation{box}[type=multipolygon];);out geom;"
        f"(node{box}[barrier=gate][name];node{box}[amenity~\"^(fast_food|restaurant|cafe|ice_cream|toilets|atm)$\"];node{box}[tourism=information];);out;"
    )
    req = urllib.request.Request(
        "https://overpass-api.de/api/interpreter",
        data=urllib.parse.urlencode({"data": query}).encode(),
        headers={"User-Agent": "park-map-builder/1.0"},
    )
    with urllib.request.urlopen(req, timeout=180) as r:
        return json.load(r)["elements"]


def main():
    if len(sys.argv) > 1:
        elements = []
        for path in sys.argv[1:]:
            with open(path) as f:
                elements += json.load(f)["elements"]
    else:
        elements = fetch()

    # ---- 1. lock the map area: park + nearby lots + front gate
    park_el = next(e for e in elements if e.get("tags", {}).get("tourism") == "theme_park" and e["tags"].get("name") == PARK_NAME)
    park_ring = element_rings(park_el)[0][0]
    rough = Projection(max(p[0] for p in park_ring), min(p[1] for p in park_ring))
    px0, py0, px1, py1 = bounds([rough.xy(*p) for p in park_ring])

    area = list(park_ring)
    lot_rings = []
    for el in elements:
        if el["type"] != "way" or el.get("tags", {}).get("amenity") != "parking":
            continue
        rings, closed = element_rings(el)
        if not closed:
            continue
        bx0, by0, bx1, by1 = bounds([rough.xy(*p) for p in rings[0]])
        # lots beside or above the park - the ones south of it belong to the shops across the road
        near = bx1 >= px0 - LOT_REACH_M and bx0 <= px1 + LOT_REACH_M and by1 >= py0 - LOT_REACH_M and by0 <= py1 - LOT_REACH_M
        if near and (bx1 - bx0) * (by1 - by0) > 1500:  # skip stray little lots
            area += rings[0]
            lot_rings.append(rings[0])
    gate = next((e for e in elements if e["type"] == "node" and e.get("tags", {}).get("name") == GATE_NAME), None)
    if gate:
        area.append((gate["lat"], gate["lon"]))

    north, south = max(p[0] for p in area), min(p[0] for p in area)
    west, east = min(p[1] for p in area), max(p[1] for p in area)
    edge = Projection(north, west)
    north += MARGIN_M / edge.m_lat
    south -= MARGIN_M / edge.m_lat
    west -= MARGIN_M / edge.m_lon
    east += MARGIN_M / edge.m_lon

    proj = Projection(north, west)
    width, height = proj.xy(south, east)

    def inside_map(ring):
        return any(south <= lat <= north and west <= lon <= east for lat, lon in ring)

    # only the park's world is drawn: things inside the gates, the lots, and the roads into them
    park_zone = [proj.xy(*p) for p in park_ring]
    lot_zones = [[proj.xy(*p) for p in r] for r in lot_rings]

    def in_park(pts):
        return any(point_in(park_zone, x, y) for x, y in pts)

    def near_lots(pts, gap=25.0):
        for zone in lot_zones:
            for x, y in pts:
                if point_in(zone, x, y) or any(seg_dist(zone[i], zone[(i + 1) % len(zone)], x, y) < gap for i in range(len(zone))):
                    return True
        return False

    def belongs(kind, pts):
        if kind in ("park", "area", "coaster"):
            return True
        if kind == "parking":
            return near_lots(pts, 1.0)
        if kind in ("road", "aisle"):
            return near_lots(pts) or in_park(pts)
        return in_park(pts)

    # ---- 2. features
    features = []
    for el in elements:
        if el["type"] == "node":
            continue
        tags = el.get("tags", {})
        rings, closed = element_rings(el)
        if not rings or not any(inside_map(r) for r in rings):
            continue
        kind = classify(tags, closed)
        if kind is None:
            continue

        for ring in rings:
            pts = simplify([proj.xy(lat, lon) for lat, lon in ring], TOLERANCE.get(kind, 1.0))
            if len(pts) < 2 or not belongs(kind, pts):
                continue
            if closed and signed_area(pts) < 0:
                pts = pts[::-1]  # same winding everywhere so merged fills union instead of cutting holes
            feature = {"k": kind, "p": [round(v, 1) for xy in pts for v in xy]}
            if closed:
                feature["c"] = 1
            name = tags.get("name")
            if name and kind in ("area", "parking", "coaster", "park", "slide"):
                feature["n"] = name
            features.append(feature)

    def rings_of(kind):
        return [list(zip(f["p"][0::2], f["p"][1::2])) for f in features if f["k"] == kind and f.get("c")]

    park_poly = rings_of("park")[0]

    # ---- 3. one label per named area/lot, inside its largest ring
    largest = {}
    for ft in features:
        if ft["k"] in ("area", "parking") and "n" in ft:
            a = abs(signed_area(list(zip(ft["p"][0::2], ft["p"][1::2]))))
            if a > largest.get(ft["n"], (0, None))[0]:
                largest[ft["n"]] = (a, ft)
    for _, ft in largest.values():
        lx, ly = label_point(list(zip(ft["p"][0::2], ft["p"][1::2])))
        ft["l"] = [round(lx, 1), round(ly, 1)]

    # ---- 4. lollipop trees scattered over the park's woods and lawns (deterministic)
    blockers = [(bounds(r), r) for kind in ("building", "water", "pool", "plaza", "parking") for r in rings_of(kind)]
    line_boxes = [(bounds(l), l) for l in (list(zip(f["p"][0::2], f["p"][1::2])) for f in features if f["k"] in ("coaster", "path", "road", "slide", "rail"))]

    def clear_of_lines(x, y, gap):
        for (x0, y0, x1, y1), l in line_boxes:
            if x0 - gap <= x <= x1 + gap and y0 - gap <= y <= y1 + gap:
                if any(seg_dist(l[i], l[i + 1], x, y) < gap for i in range(len(l) - 1)):
                    return False
        return True

    rnd = random.Random(1981)
    trees = []
    for kind, spacing in (("forest", 10.0), ("green", 19.0)):
        for ring in rings_of(kind):
            if abs(signed_area(ring)) < 250:
                continue
            x0, y0, x1, y1 = bounds(ring)
            gy = y0
            while gy < y1:
                gx = x0
                while gx < x1:
                    x = gx + rnd.uniform(-0.4, 0.4) * spacing
                    y = gy + rnd.uniform(-0.4, 0.4) * spacing
                    r = rnd.uniform(3.2, 5.6) if kind == "forest" else rnd.uniform(2.8, 4.6)
                    ok = point_in(ring, x, y) and point_in(park_poly, x, y)
                    ok = ok and not any(b[0] - r <= x <= b[2] + r and b[1] - r <= y <= b[3] + r and point_in(poly, x, y) for b, poly in blockers)
                    if ok and clear_of_lines(x, y, r + 1.5):
                        trees += [round(x, 1), round(y, 1), round(r, 1)]
                    gx += spacing
                gy += spacing

    # ---- 5. points of interest: the main gate, food, restrooms, info, ATMs inside the park
    pois = []
    for el in elements:
        if el["type"] != "node":
            continue
        tags = el.get("tags", {})
        x, y = proj.xy(el["lat"], el["lon"])
        if tags.get("name") == GATE_NAME:
            pois.append({"t": "gate", "n": "Main Gate", "x": round(x, 1), "y": round(y, 1)})
            continue
        kind = POI_TYPES.get(tags.get("amenity")) or POI_TYPES.get(tags.get("tourism"))
        if kind and point_in(park_poly, x, y):
            poi = {"t": kind, "x": round(x, 1), "y": round(y, 1)}
            if tags.get("name"):
                poi["n"] = tags["name"]
            pois.append(poi)

    result = {
        "attribution": "Map data © OpenStreetMap contributors",
        "originLatitude": north,
        "originLongitude": west,
        "metersPerDegreeLatitude": round(proj.m_lat, 3),
        "metersPerDegreeLongitude": round(proj.m_lon, 3),
        "north": round(north, 6),
        "south": round(south, 6),
        "east": round(east, 6),
        "west": round(west, 6),
        "width": round(width, 1),
        "height": round(height, 1),
        "featured": FEATURED,
        "detailAreas": DETAIL_AREAS,
        "trees": trees,
        "pois": pois,
        "features": features,
    }
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w") as f:
        json.dump(result, f, separators=(",", ":"), ensure_ascii=False)

    counts = {}
    for ft in features:
        counts[ft["k"]] = counts.get(ft["k"], 0) + 1
    print(f"wrote {os.path.normpath(OUT)} ({os.path.getsize(OUT) // 1024} KB) {width:.0f}x{height:.0f}m, {len(trees) // 3} trees, {len(pois)} pois", counts)
    print(f"bounds N {north:.6f} S {south:.6f} W {west:.6f} E {east:.6f}")


if __name__ == "__main__":
    main()
