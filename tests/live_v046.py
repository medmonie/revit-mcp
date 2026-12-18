r"""0.46.0 in Revit (2024 or 2027): coordination views (phase 24, gaps G1 to G6). Section box (box, around elements),
camera, lock / unlock and zoom of a 3D view; temporary isolate / hide and reset; workset and link visibility (refusals:
the scratch is not workshared and has no links); analysis results at points and on a floor face (values given here);
site location; show_elements outline; in-canvas markers. Everything runs in a new scratch project (model_new) that is
left open and never saved. Needs the edit permission (answer the dialog once). Output tests\results\live_v046.txt.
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


check("bridge 0.46.x", str(P.get("bridgeVersion")).startswith("0.46"), P.get("bridgeVersion"))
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
    {"op": "view_3d_create", "name": "MCP 046 3D"},
])
check("set-up applied", r.get("applied"), err(r)[:600])
w1, w2 = (res(r, 0).get("ids") or [None, None])[:2]
fl = res(r, 1).get("id")
V3 = "MCP 046 3D"

# ---------------------------------------------------------------- G1 section box and camera
r = edit("view_3d_set section box around w1 + 500", [{"op": "view_3d_set", "view": V3, "around": [w1], "margin": 500}])
sb = res(r).get("sectionBox") or {}
check("section box on", res(r).get("sectionBoxActive") is True, err(r)[:400])
check("box min x = -500", near((sb.get("min") or [None])[0], -500, 5), sb)
check("box max x >= 6500 (wall end + corner join + 500)", ((sb.get("max") or [0])[0] or 0) >= 6495, sb)
r = edit("view_3d_set explicit box + camera + lock + zoom", [{"op": "view_3d_set", "view": V3,
         "section_box": {"min": [-1000, -1000, -500], "max": [7000, 5000, 3500]},
         "eye": [20000, -20000, 15000], "target": [3000, 2000, 1500], "lock": True, "zoom": True}])
check("box + camera + lock applied", r.get("applied") and res(r).get("locked") is True, err(r)[:400])
info = call("view_3d_info", {"view": V3})
out("view_3d_info", info)
check("view_3d_info box max z = 3500", near(((info.get("sectionBox") or {}).get("max") or [0, 0, None])[2], 3500, 5), info.get("sectionBox"))
check("view_3d_info eye", near((info.get("eye") or [None])[0], 20000, 5), info.get("eye"))
r = edit("move camera of a locked view (refused)", [{"op": "view_3d_set", "view": V3, "eye": [0, -20000, 5000], "target": [0, 0, 0]}])
check("locked view refused clearly", not r.get("applied") and "locked" in err(r), err(r)[:300])
r = edit("unlock + section box off", [{"op": "view_3d_set", "view": V3, "lock": False, "section_box_off": True}])
check("unlocked, box off", r.get("applied") and res(r).get("locked") is False and res(r).get("sectionBoxActive") is False, err(r)[:300])
r = edit("view_3d_set on a plan (refused)", [{"op": "view_3d_set", "view": plan, "section_box_off": True}])
check("plan refused", not r.get("applied") and "not a 3D view" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G2 temporary isolate / hide
r = edit("isolate w1 in the plan", [{"op": "view_temporary", "view": plan, "mode": "isolate", "ids": [w1]}])
check("isolate active", res(r).get("active") is True, err(r)[:300])
check("view_3d_info sees temp mode", call("view_3d_info", {"view": V3}).get("temporaryHideIsolate") in (False, True))
r = edit("hide floors category in the 3D view", [{"op": "view_temporary", "view": V3, "mode": "hide", "categories": ["floors"]}])
check("hide categories applied", r.get("applied") and res(r).get("count") == 1, err(r)[:300])
r = edit("reset plan", [{"op": "view_temporary", "view": plan, "mode": "reset"}])
check("reset: was active", res(r).get("wasActive") is True, err(r)[:300])
r = edit("ids and categories together (refused)", [{"op": "view_temporary", "view": plan, "mode": "hide", "ids": [w1], "categories": ["walls"]}])
check("both refused", not r.get("applied"), err(r)[:300])

# ---------------------------------------------------------------- G3 worksets / links (scratch is not workshared, has no links)
r = edit("worksets on a non-workshared model (refused)", [{"op": "view_visibility_set", "view": plan, "worksets": {"Shared Levels and Grids": "hidden"}}])
check("non-workshared refused clearly", not r.get("applied") and "not workshared" in err(r), err(r)[:300])
r = edit("link that is not there (refused)", [{"op": "view_visibility_set", "view": plan, "links_reset": ["nolink.rvt"]}])
check("missing link refused", not r.get("applied"), err(r)[:300])
vi = call("view_visibility_info", {"view": plan})
out("view_visibility_info", vi)
check("view_visibility_info answers", vi.get("view") == plan and vi.get("links") == [], vi)

# ---------------------------------------------------------------- G4 analysis display (values given here)
r = edit("analysis_display points (markers)", [{"op": "analysis_display", "view": V3, "name": "MCP 046 test", "unit": "kN/m2",
         "points": [{"at": [0, 0, 3000], "value": 1.5}, {"at": [3000, 2000, 3000], "value": 4.0}, {"at": [6000, 4000, 3000], "value": 7.25}],
         "style": {"name": "MCP 046 markers", "kind": "markers", "min_color": [0, 0, 255], "max_color": [255, 0, 0]}}])
check("points shown", r.get("applied") and res(r).get("values") == 3 and res(r).get("max") == 7.25, err(r)[:400])
check("style assigned", res(r).get("displayStyle") == "MCP 046 markers", err(r)[:300])
r = edit("floor temporarily hidden in the 3D view (refused clearly)", [{"op": "analysis_display", "view": V3, "name": "MCP 046 test",
         "elements": [{"id": fl, "value": 3.0}]}])
check("hidden floor refused clearly", not r.get("applied") and "not visible" in err(r), err(r)[:300])
edit("reset the 3D view", [{"op": "view_temporary", "view": V3, "mode": "reset"}])
r = edit("analysis_display on the floor's top face", [{"op": "analysis_display", "view": V3, "name": "MCP 046 test",
         "elements": [{"id": fl, "value": 3.0}]}])
check("floor face coloured", r.get("applied") and res(r).get("primitives", 0) >= 1, err(r)[:400])
r = edit("analysis_display_clear", [{"op": "analysis_display_clear", "view": V3}])
check("cleared", res(r).get("cleared") is True, err(r)[:300])
r = edit("points and elements together (refused)", [{"op": "analysis_display", "view": V3, "name": "x", "points": [{"at": [0, 0], "value": 1}], "elements": [{"id": fl, "value": 1}]}])
check("both refused", not r.get("applied"), err(r)[:300])

# ---------------------------------------------------------------- G5 site location
r = edit("site_location_set Abu Dhabi", [{"op": "site_location_set", "latitude": 24.4539, "longitude": 54.3773, "time_zone": 4, "place": "MCP 046 Abu Dhabi"}])
check("site set", r.get("applied") and near(res(r).get("latitudeDeg"), 24.4539, 1e-4) and near(res(r).get("longitudeDeg"), 54.3773, 1e-4), err(r)[:400])
check("time zone 4", res(r).get("timeZoneHours") == 4, err(r)[:300])
co = call("get_coordinates")
check("get_coordinates shows the site", near(((co.get("site") or {}).get("latitudeDeg")), 24.4539, 1e-4), co.get("site"))
r = edit("latitude without longitude (refused)", [{"op": "site_location_set", "latitude": 24}])
check("refused", not r.get("applied"), err(r)[:300])
r = edit("match_city", [{"op": "site_location_set", "latitude": 30.0444, "longitude": 31.2357, "match_city": True}])
if IS2027:
    check("2027 match_city applied", r.get("applied"), err(r)[:400])
else:
    check("2024 match_city refused clearly", not r.get("applied") and "2027" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G6 outline zoom and in-canvas markers
call("edit", {"document_id": doc, "operations": [{"op": "view_activate", "view": V3}]})
try:
    s = call("show_elements", {"ids": [w1, w2], "outline": True, "margin": 1000})
    check("show_elements outline", s.get("shown") == 2 and s.get("outline"), s)
except Exception as exc:
    check("show_elements outline", False, exc)
try:
    m = call("canvas_markers", {"points": [[0, 0, 3000], [6000, 4000, 3000]], **({"tooltip": "MCP 046"} if IS2027 else {})})
    check("two canvas markers", m.get("markers") == 2, m)
    c2 = call("canvas_markers_clear")
    check("markers cleared", c2.get("cleared") == 2, c2)
except Exception as exc:
    check("canvas markers", False, exc)

print("\nSUMMARY:", "ALL CHECKS OK" if not FAILED else f"{len(FAILED)} NOT AS EXPECTED: {FAILED}", flush=True)
print("The scratch project is left open and unsaved: close it without saving.", flush=True)
