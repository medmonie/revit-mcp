r"""Live test of 0.34.0 (phase 19, rebar shop drawings) in a scratch project made by model_new (real edits, closed with its
changes discarded): rebar_from_shape, reinforcement_to_bars, rebar_split (2027; refused on 2024), bending details, tag_edit,
tag_by_example (2027; refused on 2024). Output tests\results\live_v034.txt.
"""
import json
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

FAILED = []
conn = bridge_client.pin()
REVIT = str(bridge_client.call("ping", connection=conn).get("revitVersion"))
print("Revit", REVIT, flush=True)
doc = None


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def read(m, p=None, timeout=900):
    return call(m, {**(p or {}), "document_id": doc}, timeout=timeout)


def out(title, v, limit=3000):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {detail}", flush=True)
    if not ok:
        FAILED.append(title)


def edit(title, ops, expect_error=None, dry=False):
    try:
        res = call("edit", {"document_id": doc, "dry_run": dry, "operations": ops})
    except Exception as exc:
        res = {"applied": False, "error": str(exc)}
    out(title, res)
    err = res.get("error") if not (res.get("applied") or (dry and res.get("succeeded"))) else None
    if expect_error:
        check(f"{title} refused", bool(err) and expect_error.lower() in str(err).lower(), str(err)[:250])
        return None
    if err:
        FAILED.append(title)
        return None
    return [r.get("result") for r in res.get("results") or []]


def first(r):
    return (r or [{}])[0] or {}


def near(a, b, tol):
    return a is not None and b is not None and abs(a - b) <= tol


new = call("model_new", {"activate": True})
doc = new["documentId"]
for i in range(150):
    try:   # Revit stays busy while its 'allow editing' dialog is open: keep waiting
        if call("get_edit_permission", timeout=60).get("editingAllowed"):
            break
    except Exception as exc:
        print("waiting for Revit:", str(exc)[:120], flush=True)
    if i == 0:
        print("Asking for edit permission: click Yes in Revit ...", flush=True)
        try:
            call("edit", {"document_id": doc, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "probe"}]}, timeout=60)
        except Exception as exc:
            print("probe:", exc, flush=True)
    time.sleep(2)



lv = read("list_levels")["levels"][0]["name"]


def box(i):
    return read("get_element", {"id": i, "include_type": False}).get("box") or {}


types = read("list_reinforcement_types", {"limit": 300})
bars = sorted(types.get("barTypes") or [], key=lambda b: abs((b.get("diameterMm") or 0) - 12))
bar = bars[0]["name"] if bars else None
shapes = types.get("rebarShapeList") or []
print("bar", bar, "shapes", len(shapes), [s["name"] for s in shapes[:30]], flush=True)
lshape = next((s for s in shapes if s["style"] == "Standard" and len(s.get("parameters") or []) == 2 and s["name"].replace("M_", "").startswith("11")), None) \
    or next((s for s in shapes if s["style"] == "Standard" and len(s.get("parameters") or []) == 2), None)
lshape = lshape or next((s for s in shapes if s["name"] in ("11", "M_11")), None)
print("L shape", lshape, flush=True)

ftypes = read("list_types", {"category": "floors"}).get("types", [])
wtypes = read("list_types", {"category": "walls"}).get("types", [])
concrete = lambda ts: next((t for t in ts if "concrete" in (t.get("type") or "").lower()), ts[0] if ts else None)
ft, wt = concrete(ftypes), concrete([t for t in wtypes if t.get("family") == "Basic Wall"] or wtypes)
r = edit("slab and two walls", [
    {"op": "floor_create", "type": str(ft["id"]), "level": lv, "structural": True, "boundary": [[0, 0], [6000, 0], [6000, 4000], [0, 4000]]},
    {"op": "wall_create", "type": str(wt["id"]), "level": lv, "height": 3000, "structural": True, "walls": [{"start": [0, 8000], "end": [6000, 8000]}, {"start": [0, 11000], "end": [6000, 11000]}]}])
slab = (r[0].get("ids") or [r[0].get("id")])[0]
walls = r[1].get("ids") or []

sb = box(slab)
zlo, zhi = sb["min"][2], sb["max"][2]
print("slab z", zlo, zhi, flush=True)

# ------------------------------------------------------------------ rebar_from_shape
shape_set = None
if lshape and bar:
    r = edit("rebar_from_shape: one bar of shape %s in the wall, 2000 x 2500 box" % lshape["name"], [{"op": "rebar_from_shape", "host": walls[0], "bar": bar,
             "shape": lshape["name"], "origin": [1000, 8000, 250], "x_vector": [2000, 0, 0], "y_vector": [0, 0, 2500], "mark": "W1"}])
    res = first(r)
    one = res.get("id")
    bx = box(one) if one else {}
    check("bar fitted into the box (2000 wide, 2500 high)", res.get("fittedToBox") is True and bool(bx) and near(bx["max"][0] - bx["min"][0], 2000, 30)
          and near(bx["max"][2] - bx["min"][2], 2500, 30), json.dumps({"box": bx, "dims": res.get("dimensions")}))
    r = edit("rebar_from_shape: 2 layers (count 2 over 100 across the wall)", [{"op": "rebar_from_shape", "host": walls[0], "bar": bar,
             "shape": lshape["name"], "origin": [3500, 8050, 250], "x_vector": [2000, 0, 0], "y_vector": [0, 0, 2500], "count": 2, "length": 100}])
    res = first(r)
    shape_set = res.get("id")
    check("shape set of 2 bars, normal -Y", res.get("bars") == 2 and res.get("normal") == [0, -1, 0], json.dumps(res)[:300])
    h = round(zhi - zlo - 80)
    edit("rebar_from_shape not square (refused)", [{"op": "rebar_from_shape", "host": slab, "bar": bar, "shape": lshape["name"],
         "origin": [500, 3000, zlo + 40], "x_vector": [3000, 0, 0], "y_vector": [100, 0, 100]}], expect_error="square")
    edit("rebar_from_shape unknown shape (refused with the list)", [{"op": "rebar_from_shape", "host": slab, "bar": bar, "shape": "NO-SUCH",
         "origin": [500, 3000, zlo + 40], "x_vector": [3000, 0, 0], "y_vector": [0, 0, 100]}], expect_error="shapes in this model")
else:
    FAILED.append("no L-shaped rebar shape or bar type in the template")

# ------------------------------------------------------------------ path reinforcement to single bars
converted = []
if bar:
    pr = edit("path_reinforcement on the slab", [{"op": "path_reinforcement", "host": slab, "path": [[300, 3700], [5700, 3700]],
              "bar": bar, "spacing": 250, "length": 1000, "face": "bottom", "flip": True}])
    pid = first(pr).get("id")
    if pid:
        cv = edit("reinforcement_to_bars", [{"op": "reinforcement_to_bars", "ids": [pid]}])
        it = (first(cv).get("items") or [{}])[0]
        converted = it.get("ids") or []
        check("path system became rebar sets with the same bars", it.get("rebarSets", 0) >= 1 and it.get("bars") == first(pr).get("bars"), json.dumps(it)[:300])
        edit("reinforcement_to_bars on a wall (refused)", [{"op": "reinforcement_to_bars", "ids": [walls[0]]}], expect_error="not area or path")

# ------------------------------------------------------------------ split (2027)
if shape_set:
    if REVIT.startswith("2027"):
        sp = edit("rebar_split: the 23-bar set after bars 10 and 20", [{"op": "rebar_split", "id": converted[0], "after": [10, 20]}])
        sets = first(sp).get("sets") or []
        check("split into 3 sets of 10 + 10 + 3", sorted(s.get("bars") or 0 for s in sets) == [3, 10, 10], json.dumps(first(sp))[:400])
        converted = [s["id"] for s in sets]
        edit("rebar_split outside the set (refused)", [{"op": "rebar_split", "id": shape_set, "after": [2]}], expect_error="outside")
    else:
        edit("rebar_split on 2024 (refused)", [{"op": "rebar_split", "id": shape_set, "after": [1]}], expect_error="2027")

# ------------------------------------------------------------------ bending details
targets = converted[:1]
if targets:
    edit("drafting view", [{"op": "drafting_view_create", "name": "MCP drafting", "scale": 20}])
    edit("bending_detail_place in a drafting view (refused: the bar is not in it)", [{"op": "bending_detail_place", "ids": targets[:1], "view": "MCP drafting", "at": [0, 0]}],
         expect_error="not shown in view")
    edit("section across the slab", [{"op": "section_create", "start": [-1000, 2000], "end": [7000, 2000], "name": "MCP BD section", "depth": 3000}])
    bd = edit("bending_detail_place in the section", [{"op": "bending_detail_place", "ids": targets, "view": "MCP BD section", "at": [0, -1500], "step": 800}])
    res = first(bd)
    check("bending details placed", res.get("created") == len(targets), json.dumps(res)[:400])
    edit("bending_detail_place on a wall (refused)", [{"op": "bending_detail_place", "ids": [walls[0]], "view": "MCP BD section", "at": [0, -1500]}], expect_error="no bending detail")

# ------------------------------------------------------------------ tags: edit and by example
tg = edit("tag the first wall", [{"op": "tag_elements", "ids": [walls[0]], "leader": False}])
tags = first(tg).get("ids") or []
if tags:
    t0 = tags[0]
    e1 = edit("tag_edit: leader on, head 1500 up", [{"op": "tag_edit", "ids": [t0], "leader": True, "dy": 1500}])
    row = (first(e1).get("tags") or [{}])[0]
    check("tag has a leader and moved", row.get("leader") is True, json.dumps(row))
    e2 = edit("tag_edit: elbow", [{"op": "tag_edit", "ids": [t0], "elbow": [2000, 9000]}])
    row2 = (first(e2).get("tags") or [{}])[0]
    check("elbow set", row2.get("elbow") is not None and near(row2["elbow"][0], 2000, 1) and near(row2["elbow"][1], 9000, 1), json.dumps(row2))
    if REVIT.startswith("2027"):
        te = edit("tag_by_example: the second wall like the first", [{"op": "tag_by_example", "example": t0, "ids": [walls[1]]}])
        check("tag by example made one tag", first(te).get("created") == 1, json.dumps(first(te))[:300])
    else:
        edit("tag_by_example on 2024 (refused)", [{"op": "tag_by_example", "example": t0, "ids": [walls[1]]}], expect_error="2027")
    edit("tag_edit on a wall (refused)", [{"op": "tag_edit", "ids": [walls[0]], "dy": 100}], expect_error="not a tag")
else:
    FAILED.append("no wall tag could be made in the active view")

rl = read("rebar_list", {"hosts": [slab]})
out("rebar_list of the slab", {k: rl.get(k) for k in ("count", "totals")} if isinstance(rl, dict) else rl)

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
check("scratch closed, nothing saved", cl.get("discardedChanges") is True, json.dumps(cl))
print("\nALL CHECKS AS EXPECTED" if not FAILED else "\nNOT AS EXPECTED: " + "; ".join(FAILED))
sys.exit(1 if FAILED else 0)
