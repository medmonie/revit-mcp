r"""0.47.0 in Revit (2024 or 2027): template standards (phase 24, gaps G7, G29 to G31). Rebar hook, bar and cover types
and two rebar shapes (test values), cover types on a floor and a wall, project units, a line pattern and a line style,
wall line weights, a phase filter, a selection set used as a view filter. Everything runs in a new scratch project
(model_new) that is left open and never saved. Output tests\results\live_v047.txt.
"""
import json
import math
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

FAILED = []
conn = bridge_client.pin()
P = bridge_client.call("ping", connection=conn)
print("Revit", P.get("revitVersion"), "bridge", P.get("bridgeVersion"), flush=True)


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=1800):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:500]}", flush=True)
    if not ok:
        FAILED.append(title)


def edit(title, ops, dry=False):
    try:
        r = call("edit", {"document_id": doc, "operations": ops, "dry_run": dry})
    except Exception as exc:
        r = {"applied": False, "error": str(exc)}
    out(title, r)
    return r


def res(r, i=0):
    return (((r.get("results") or [{}])[i]).get("result")) or {}


def err(r):
    return json.dumps(r, default=str)


def loc(eid):
    els = call("get_elements", {"ids": [eid]}).get("elements") or [{}]
    return els[0]


def length(eid):
    return (loc(eid).get("location") or {}).get("length")


def near(a, b, tol=2.0):
    return a is not None and b is not None and abs(a - b) <= tol


check("bridge 0.47.x", str(P.get("bridgeVersion")).startswith("0.47"), P.get("bridgeVersion"))
REV = str(P.get("revitVersion") or "")
IS2027 = REV.startswith("2027")
new = call("model_new", {"activate": True})
doc = new["documentId"]
print("scratch:", new.get("title"), flush=True)
for i in range(150):
    try:
        if call("get_edit_permission", timeout=60).get("editingAllowed"):
            break
    except Exception as exc:
        print("waiting for Revit:", str(exc)[:120], flush=True)
    if i == 0:
        print("Asking for edit permission: answer the dialog in Revit ...", flush=True)
        try:
            call("edit", {"document_id": doc, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "probe"}]}, timeout=60)
        except Exception as exc:
            print("probe:", exc, flush=True)
    time.sleep(2)

views = call("list_views", {"limit": 500}).get("views") or []
plans = [v for v in views if v.get("type") in ("EngineeringPlan", "FloorPlan")]
check("the scratch has a plan view", bool(plans), [v.get("name") for v in views][:10])
plan = plans[0]["name"]
levels = call("list_levels")["levels"]
L0 = levels[0]["name"]
wtypes = call("list_types", {"category": "walls", "limit": 200}).get("types") or []
wtype = next((t for t in wtypes if "basic" in (t.get("family") or "").lower()), wtypes[0])["type"]
ftypes = call("list_types", {"category": "floors", "limit": 200}).get("types") or []
ftype = ftypes[0]["type"] if ftypes else None

# ---------------------------------------------------------------- set-up: walls, a floor, a 3D view
r = edit("set-up", [
    {"op": "wall_create", "type": wtype, "level": L0, "height": 3000, "structural": False, "walls": [
        {"start": [0, 0], "end": [6000, 0]}, {"start": [6000, 0], "end": [6000, 4000]}]},
    {"op": "floor_create", "type": ftype, "level": L0, "boundary": [[0, 0], [6000, 0], [6000, 4000], [0, 4000]]},
    {"op": "view_3d_create", "name": "MCP 047 3D"},
])
check("set-up applied", r.get("applied"), err(r)[:600])
w1, w2 = (res(r, 0).get("ids") or [None, None])[:2]
fl = res(r, 1).get("id")
V3 = "MCP 047 3D"


lr = call("list_reinforcement_types", {"limit": 500})
shapes0 = lr.get("rebarShapeList") or []
params0 = sorted({p for s in shapes0 for p in (s.get("parameters") or [])})
print("shape parameters in the template:", params0[:20], flush=True)

# ---------------------------------------------------------------- G7 rebar standards (values are test values, not a standard)
ops = [{"op": "rebar_standards_create",
        "hook_types": [{"name": "MCP 047 Hook 90", "angle": 90, "extension_multiplier": 12}],
        "bar_types": [{"name": "MCP 047 T13", "diameter": 13, "bend_diameter": 52, "hook_bend_diameter": 52, "stirrup_bend_diameter": 26,
                       "hook_lengths": {"MCP 047 Hook 90": 180}}],
        "cover_types": [{"name": "MCP 047 C40", "cover": 40}, {"name": "MCP 047 C75", "cover": 75}],
        "shapes": [{"name": "MCP 047 L", "segments": [{"param": "A", "length": 1000, "turn": 90}, {"param": "B", "length": 300}]},
                   {"name": "MCP 047 U", "segments": [{"param": "A", "length": 300, "turn": -90}, {"param": "B", "length": 800, "turn": -90}, {"param": "C", "length": 300}]}]}]
r = edit("rebar_standards_create", ops)
check("standards created", r.get("applied") and res(r).get("created") == 6, err(r)[:900])
lr = call("list_reinforcement_types", {"limit": 500})
bt = next((b for b in lr.get("barTypes") or [] if b.get("name") == "MCP 047 T13"), {})
check("bar type reads back 13 mm", near(bt.get("diameterMm"), 13, 0.01), bt)
check("bar allows the new hook", "MCP 047 Hook 90" in (bt.get("hooksAllowed") or []), bt.get("hooksAllowed"))
hk = next((h for h in lr.get("hookTypes") or [] if h.get("name") == "MCP 047 Hook 90"), {})
check("hook 90 deg x12", near(hk.get("angleDeg"), 90, 0.01) and near(hk.get("extensionMultiplier"), 12, 0.001), hk)
shp = {s.get("name"): s for s in lr.get("rebarShapeList") or []}
check("shape L made with A, B", sorted(shp.get("MCP 047 L", {}).get("parameters") or []) == ["A", "B"], shp.get("MCP 047 L"))
check("shape U made with A, B, C", sorted(shp.get("MCP 047 U", {}).get("parameters") or []) == ["A", "B", "C"], shp.get("MCP 047 U"))
r = edit("same names again (refused)", ops)
check("existing names refused", not r.get("applied") and "exists" in err(r), err(r)[:300])
r = edit("hook update", [{"op": "rebar_standards_create", "if_exists": "update", "hook_types": [{"name": "MCP 047 Hook 90", "angle": 90, "extension_multiplier": 10}]}])
check("hook updated to x10", r.get("applied") and near((res(r).get("items") or [{}])[0].get("extensionMultiplier"), 10, 0.001), err(r)[:300])
r = edit("unknown shape parameter (refused)", [{"op": "rebar_standards_create", "shapes": [{"name": "MCP bad", "segments": [{"param": "ZZZ", "length": 100}]}]}])
check("unknown parameter refused with the list", not r.get("applied") and "Available" in err(r), err(r)[:300])

# set-up: a floor and a wall to host covers
r = edit("hosts", [{"op": "floor_create", "type": ftype, "level": L0, "boundary": [[0, 0], [4000, 0], [4000, 3000], [0, 3000]], "structural": True},
                   {"op": "wall_create", "type": wtype, "level": L0, "height": 3000, "structural": True, "walls": [{"start": [0, 5000], "end": [4000, 5000]}]}])
fl = res(r, 0).get("id"); wl = (res(r, 1).get("ids") or [None])[0]
r = edit("rebar_cover_set floor top / bottom", [{"op": "rebar_cover_set", "hosts": [fl], "top": "MCP 047 C40", "bottom": "MCP 047 C75"}])
check("floor covers set", r.get("applied") and res(r).get("hosts") == 1, err(r)[:400])
e = call("get_element", {"id": fl})
pars = json.dumps(e, default=str)
check("floor shows the cover types", "MCP 047 C40" in pars and "MCP 047 C75" in pars, pars[:300])
r = edit("rebar_cover_set wall all", [{"op": "rebar_cover_set", "hosts": [wl], "all": "MCP 047 C40"}])
check("wall common cover set", r.get("applied") and res(r).get("hosts") == 1, err(r)[:400])
r = edit("unknown cover type (refused)", [{"op": "rebar_cover_set", "hosts": [fl], "top": "nope"}])
check("unknown cover refused", not r.get("applied"), err(r)[:300])

# ---------------------------------------------------------------- G29 units
r = edit("units_set", [{"op": "units_set", "specs": {"Length": {"unit": "Millimeters", "accuracy": 1, "symbol": "mm"},
                                                     "Area": {"unit": "SquareMeters", "accuracy": 0.01}}, "decimal_symbol": "dot"}])
check("units set", r.get("applied") and len(res(r).get("specs") or []) == 2, err(r)[:500])
sp = {s.get("spec"): s for s in res(r).get("specs") or []}
check("length symbol mm", any(s.get("symbol") == "mm" for s in sp.values()), sp)
r = edit("wrong unit for spec (refused)", [{"op": "units_set", "specs": {"Length": {"unit": "SquareMeters"}}}])
check("wrong unit refused with valid list", not r.get("applied") and "Valid" in err(r), err(r)[:300])
r = edit("unknown spec (refused)", [{"op": "units_set", "specs": {"Lenght": {"accuracy": 1}}}])
check("unknown spec refused", not r.get("applied"), err(r)[:300])

# ---------------------------------------------------------------- G30 line patterns and object styles
r = edit("line_pattern_create", [{"op": "line_pattern_create", "name": "MCP 047 Dash", "segments": [{"kind": "dash", "length": 6}, {"kind": "space", "length": 3}, {"kind": "dot"}, {"kind": "space", "length": 3}]}])
check("line pattern made", r.get("applied") and res(r).get("segments") == 4, err(r)[:300])
r = edit("line style (Lines subcategory)", [{"op": "object_style_set", "category": "Lines", "subcategory": "MCP 047 Red", "create": True,
                                            "projection_weight": 5, "color": "#FF0000", "line_pattern": "MCP 047 Dash"}])
o = res(r)
check("line style created", r.get("applied") and o.get("created") and o.get("projectionWeight") == 5 and o.get("color") == "#FF0000"
      and o.get("linePattern") == "MCP 047 Dash", err(r)[:400])
r = edit("draw with the new line style", [{"op": "detail_lines_create", "view": plan, "line_style": "MCP 047 Red", "lines": [{"start": [0, -1000], "end": [4000, -1000]}]}])
check("detail line uses the style", r.get("applied"), err(r)[:300])
r = edit("walls projection weight 3, cut 6", [{"op": "object_style_set", "category": "walls", "projection_weight": 3, "cut_weight": 6}])
check("walls weights", res(r).get("projectionWeight") == 3 and res(r).get("cutWeight") == 6, err(r)[:300])
r = edit("missing subcategory without create (refused)", [{"op": "object_style_set", "category": "Lines", "subcategory": "MCP none", "projection_weight": 2}])
check("missing subcategory refused", not r.get("applied") and "create" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G31 phase filters and selection sets
r = edit("phase_filter_create", [{"op": "phase_filter_create", "name": "MCP 047 Show New", "new": "overridden", "existing": "by_category",
                                  "demolished": "not_displayed", "temporary": "not_displayed"}])
pr = res(r).get("presentation") or {}
check("phase filter made", r.get("applied") and pr.get("demolished") == "DontShow" and pr.get("new") == "ShowOverriden", err(r)[:300])
ph = call("list_phases")
check("list_phases sees it", "MCP 047 Show New" in json.dumps(ph), json.dumps(ph)[:300])
r = edit("selection_set_create", [{"op": "selection_set_create", "name": "MCP 047 Set", "ids": [fl, wl]}])
check("selection set with 2", res(r).get("elements") == 2, err(r)[:300])
r = edit("selection set add", [{"op": "selection_set_create", "name": "MCP 047 Set", "ids": [wl], "if_exists": "add"}])
check("add keeps 2 (no duplicate)", res(r).get("elements") == 2, err(r)[:300])
r = edit("filter_apply with the selection set", [{"op": "filter_apply", "filter": "MCP 047 Set", "view": plan, "color": "#00AA00", "halftone": True}])
check("selection set applied as a view filter", r.get("applied"), err(r)[:300])

print("\nSUMMARY:", "ALL CHECKS OK" if not FAILED else f"{len(FAILED)} NOT AS EXPECTED: {FAILED}", flush=True)
print("The scratch project is left open and unsaved: close it without saving.", flush=True)
