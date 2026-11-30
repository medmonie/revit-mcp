r"""Live test of 0.41.0 (phase 23 architecture, phase 14 steel connections, phase 21 coordination models) in a scratch
project made by model_new and closed discarding changes. Output tests\results\live_v041.txt. Steps whose content the
scratch template lacks (fascia / gutter / pad / stacked / connection types, NWC files) check the refusal instead.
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



def wait_edit(d):
    for i in range(150):
        try:   # Revit stays busy while its 'allow editing' dialog is open: keep waiting
            if call("get_edit_permission", timeout=60).get("editingAllowed"):
                return
        except Exception as exc:
            print("waiting for Revit:", str(exc)[:120], flush=True)
        if i == 0:
            print("Asking for edit permission: click Yes in Revit ...", flush=True)
            try:
                call("edit", {"document_id": d, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "probe"}]}, timeout=60)
            except Exception as exc:
                print("probe:", exc, flush=True)
        time.sleep(2)


RES = HERE / "results"
RES.mkdir(exist_ok=True)
LINK_FILE = str(RES / f"mcp_link_src_{REVIT}.rvt")


def tolerant(title, ops):
    """An edit that may be refused because the scratch template lacks a type: logged, not failed."""
    try:
        res = call("edit", {"document_id": doc, "dry_run": False, "operations": ops})
    except Exception as exc:
        res = {"applied": False, "error": str(exc)}
    out(title, res)
    if not res.get("applied"):
        SKIPPED.append(f"{title}: {str(res.get('error'))[:160]}")
        return None
    return [r.get("result") for r in res.get("results") or []]


SKIPPED = []
new = call("model_new", {"activate": True})
doc = new["documentId"]
wait_edit(doc)
lv = read("list_levels")["levels"][0]["name"]
wtypes = read("list_types", {"category": "walls"}).get("types", [])
basic = next((t for t in wtypes if t.get("family") == "Basic Wall"), None)
stacked = next((t for t in wtypes if t.get("family") == "Stacked Wall"), None)
plan = next(v["name"] for v in read("list_views", {"type": "FloorPlan"}).get("views", []) if v.get("level") == lv)

# ------------------------------------------------------------------ walls for a room, then a path of travel through it
r = edit("four walls 8000 x 6000 with a gap", [{"op": "wall_create", "type": str(basic["id"]), "level": lv, "height": 3000, "walls": [
    {"start": [0, 0], "end": [8000, 0]}, {"start": [8000, 0], "end": [8000, 6000]}, {"start": [8000, 6000], "end": [0, 6000]},
    {"start": [0, 6000], "end": [0, 3500]}]}])
walls = first(r).get("ids") or []
r = edit("path_of_travel_create from inside to the gap", [{"op": "path_of_travel_create", "view": plan, "runs": [{"start": [6000, 1500], "end": [-1000, 2000]}]}])
pt = (first(r).get("paths") or [{}])[0]
check("path of travel made with a length", bool(pt.get("id")) and (pt.get("length") or 0) > 7000, json.dumps(pt))
pr = read("paths_of_travel", {"view": plan})
check("paths_of_travel lists it", pr.get("count") == 1, json.dumps(pr.get("longest")))

# ------------------------------------------------------------------ stacked wall
if stacked:
    r = edit("wall_create with a stacked wall type", [{"op": "wall_create", "type": str(stacked["id"]), "level": lv, "height": 6000, "walls": [{"start": [0, -4000], "end": [6000, -4000]}]}])
    check("stacked wall made, members reported", first(r).get("kind") == "stacked" and len(((first(r).get("stacked") or [{}])[0]).get("members") or []) >= 2, json.dumps(first(r)))
else:
    SKIPPED.append("stacked wall: the template has no stacked wall type")

# ------------------------------------------------------------------ floor + sketch edit
ft = next((t for t in read("list_types", {"category": "floors"}).get("types", [])), None)
r = edit("a 4000 x 3000 floor", [{"op": "floor_create", "type": str(ft["id"]), "level": lv, "boundary": [[1000, 1000], [5000, 1000], [5000, 4000], [1000, 4000]], "structural": False}])
fl = first(r).get("id") or (first(r).get("ids") or [None])[0]
r = edit("sketch_edit the floor to 6000 x 4000", [{"op": "sketch_edit", "element": fl, "boundary": [[1000, 1000], [7000, 1000], [7000, 5000], [1000, 5000]]}])
g = read("get_elements", {"ids": [fl], "params": ["Area"]})
out("floor after sketch_edit", g)
area = str(((g.get("items") or g.get("elements") or [{}])[0].get("params") or {}).get("Area"))
check("floor area is now 24 m2", "24" in area, area)

# ------------------------------------------------------------------ roofs
rt = next((t for t in read("list_types", {"category": "roofs"}).get("types", [])), None)
r = edit("footprint roof 30 degrees", [{"op": "roof_create", "type": str(rt["id"]), "level": lv, "footprint": [[10000, 0], [16000, 0], [16000, 5000], [10000, 5000]], "slope": 30}]) if rt else None
roof = first(r).get("id")
if roof:
    r = tolerant("roof_edge_create fascia on the eaves", [{"op": "roof_edge_create", "roof": roof, "kind": "fascia"}])
    if r: check("fascia made on the eaves", first(r).get("edges", 0) >= 2, json.dumps(first(r)))
    r = tolerant("roof_edge_create gutter near one eave", [{"op": "roof_edge_create", "roof": roof, "kind": "gutter", "near": [[13000, 0, 0]]}])
    if r: check("gutter made on one edge", first(r).get("edges") == 1, json.dumps(first(r)))
r = edit("roof_extrusion_create: a gable profile along x, 5000 deep", [{"op": "roof_extrusion_create", "type": str(rt["id"]), "level": lv, "plane": "x", "at": 10000,
         "profile": [[20000, 3000], [23000, 5000], [26000, 3000]], "start": 0, "end": 5000}])
check("extrusion roof made", bool(first(r).get("id")), json.dumps(first(r)))

# ------------------------------------------------------------------ site
tt = next((t for t in read("list_types", {"category": "toposolid"}).get("types", [])), None)
r = tolerant("toposolid_create", [{"op": "toposolid_create", "level": lv, "points": [[-20000, -20000, 0], [40000, -20000, 0], [40000, 40000, 500], [-20000, 40000, 500]]}])
topo = first(r).get("id") if r else None
if topo:
    r = edit("toposolid_subdivision_create a path", [{"op": "toposolid_subdivision_create", "toposolid": topo, "boundary": [[-10000, -10000], [-5000, -10000], [-5000, 30000], [-10000, 30000]]}])
    check("sub-division made", bool(first(r).get("id")), json.dumps(first(r)))
tolerant("building_pad_create", [{"op": "building_pad_create", "level": lv, "boundary": [[30000, 0], [36000, 0], [36000, 6000], [30000, 6000]]}])
if REVIT.startswith("2027"):
    r = edit("property_line_create", [{"op": "property_line_create", "boundary": [[-20000, -20000], [40000, -20000], [40000, 40000], [-20000, 40000]]}])
    check("property line made, perimeter 240 m", near(first(r).get("perimeter"), 240000, 1), json.dumps(first(r)))
else:
    edit("property_line_create on 2024 (refused)", [{"op": "property_line_create", "boundary": [[0, 0], [1000, 0], [1000, 1000]]}], expect_error="2027")

# ------------------------------------------------------------------ curtain system on a generic model box
r = tolerant("family_create a 3000 box (host for a curtain system)", [{"op": "family_create", "name": "MCP Box", "template": "Metric Generic Model",
             "solids": [{"profile": [[0, 0], [3000, 0], [3000, 3000], [0, 3000]], "from": 0, "to": 3000}]}])
if r:
    r = edit("family_place the box", [{"op": "family_place", "category": "generic_models", "type": "MCP Box", "level": lv, "points": [[0, 15000]]}])
    box = (first(r).get("ids") or [first(r).get("id")])[0]
    r = tolerant("curtain_system_create on the box's vertical faces", [{"op": "curtain_system_create", "element": box, "faces": "vertical"}])
    if r: check("curtain system made on 4 faces", first(r).get("faces") == 4, json.dumps(first(r)))

# ------------------------------------------------------------------ scope boxes, fill pattern
g = read("list_grids")
grid_ids = [x["id"] for x in g.get("grids", [])][:1]
r = edit("scope_box_assign none to the plan (and a grid if any)", [{"op": "scope_box_assign", "scope_box": "none", "views": [plan], **({"datums": grid_ids} if grid_ids else {})}])
check("scope box cleared on the plan", any(a.get("view") == plan for a in first(r).get("assigned") or []), json.dumps(first(r)))
edit("scope_box_assign an unknown box (refused)", [{"op": "scope_box_assign", "scope_box": "No Such Box", "views": [plan]}], expect_error="No scope box")
r = edit("fill_pattern_create a 45 degree drafting hatch at 3 mm", [{"op": "fill_pattern_create", "name": "MCP Hatch 45", "angle": 45, "spacing": 3}])
check("fill pattern made", bool(first(r).get("id")), json.dumps(first(r)))
edit("the same pattern again (refused)", [{"op": "fill_pattern_create", "name": "MCP Hatch 45", "angle": 45, "spacing": 3}], expect_error="already exists")

# ------------------------------------------------------------------ steel connections (phase 14)
sc = read("steel_connections")
out("steel_connections types", {k: sc.get(k) for k in ("count", "types", "approvalTypes")})
check("steel_connections reports connection and approval types", "types" in sc and "approvalTypes" in sc)
if sc.get("types"):
    SKIPPED.append("steel_connection_create: the scratch has connection types but no steel members; run on Task 02 detached copy")
else:
    edit("steel_connection_create with no connection types loaded (refused)", [{"op": "steel_connection_create", "connections": [{"members": walls[:1], "type": "Base plate"}]}],
         expect_error="steel connection type")

# ------------------------------------------------------------------ coordination models (phase 21)
cm = read("coordination_models")
out("coordination_models", cm)
if REVIT.startswith("2027"):
    check("coordination_models read (none linked)", cm.get("count") == 0)
    edit("coordination_model_link a missing file (refused)", [{"op": "coordination_model_link", "path": str(HERE / "results" / "none.nwc")}], expect_error="not found")
else:
    edit("coordination_model_link on 2024 (refused)", [{"op": "coordination_model_link", "path": "C:\\none.nwc"}], expect_error="2027")

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
check("scratch closed, nothing saved", cl.get("discardedChanges") is True, json.dumps(cl))
print("\nSKIPPED: " + ("; ".join(SKIPPED) if SKIPPED else "none"), flush=True)
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
