r"""0.61.0 to 0.67.0 in Revit (2024 or 2027). Part A in a new scratch project (model_new, never saved by the test):
viewport / schedule / annotation alignment (G27), toposolid_import from a points file and a LandXML surface (G23),
OBJ / STL / SAT / DWFx / DXF exports (G40), sync / save quality gates and the activity log (G44, G45), MCP resources
and prompts through the server code (G48), worksharing on, workset rename / delete and local_create refusals (G38).
Part B on a COPY of the Task 03 model (closed WITHOUT saving): routing preferences, MEP size tables, pipe segments and
fluids (G11, G12), sizing calculator and analytical network / systems (G13, G14), fabrication (G15).
The quality gates are switched off again at the end. Output tests\results\live_v067.txt.
"""
import json
import shutil
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402


FAILED, SKIPPED = [], []
conn = bridge_client.pin()
P = bridge_client.call("ping", connection=conn)
REV = str(P.get("revitVersion") or "")
IS2027 = REV.startswith("2027")
print("Revit", REV, "bridge", P.get("bridgeVersion"), flush=True)
RES = HERE / "results"
RES.mkdir(exist_ok=True)
doc = None


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=2500):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:600]}", flush=True)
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


def read(m, p=None):
    return call(m, {**(p or {}), "document_id": doc})


def allowed():
    try:
        return bool(call("get_edit_permission", timeout=60).get("editingAllowed"))
    except Exception:
        return False


def ensure_permission():
    if allowed():
        return
    print("Asking Revit for edit permission: Mohamed clicks Yes in Revit's dialog ...", flush=True)
    try:
        call("edit", {"document_id": doc, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "MCP permission probe"}]}, timeout=60)
    except Exception as exc:
        print("probe:", exc, flush=True)
    for _ in range(900):
        if allowed():
            print("permission granted", flush=True)
            return
        time.sleep(2)
    raise SystemExit("Edit permission was not granted within 30 minutes; stopping.")








SOURCE = Path(r"C:\Users\mohamed.hamed\Desktop\Revit MCP\Electrical\Mohamed Khaled-Task 03-67227036.rvt")
X0, Y0 = 150000, 170000   # an empty corner far from the building for the runs


def info(title, v):
    print(f"----- INFO {title}: {str(v)[:900]}", flush=True)


def near(a, b, tol=0.6):
    return a is not None and b is not None and abs(a - b) < tol


SOURCE = Path(r"C:\Users\mohamed.hamed\Desktop\Revit MCP\Electrical\Mohamed Khaled-Task 03-67227036.rvt")
OUT = RES / "exports_v067"


def types_of(category):
    try:
        return read("list_types", {"category": category, "limit": 300}).get("types", [])
    except Exception as exc:
        print(f"list_types {category}: {exc}", flush=True)
        return []


def post(r, i=0):
    return (r.get("postCommit") or [{}])[i] if r.get("postCommit") else {}


check("bridge 0.67 or later", tuple(int(x) for x in str(P.get("bridgeVersion") or "0.0").split(".")[:2]) >= (0, 67), P.get("bridgeVersion"))

# =================================================================== PART A: scratch project
new = call("model_new", {"activate": True})
doc = new["documentId"]
print("scratch:", new.get("title"), flush=True)
ensure_permission()
levels = read("list_levels").get("levels", [])
L1 = levels[0]["name"]
wt = types_of("walls")
wtype = next((t["type"] for t in wt if "Generic" in str(t.get("type"))), wt[0]["type"] if wt else None)
r = edit("walls for the exports and the sheet", [{"op": "wall_create", "type": wtype, "level": L1, "height": 3000,
          "walls": [{"start": [0, 0], "end": [8000, 0]}, {"start": [8000, 0], "end": [8000, 6000]}, {"start": [8000, 6000], "end": [0, 6000]}]}])
check("walls made", r.get("applied") and res(r).get("created") == 3, err(res(r)))
views = read("list_views", {"limit": 300}).get("views", [])
plan = next((v for v in views if v.get("type") in ("FloorPlan", "Floor Plan") or "Plan" in str(v.get("type"))), None)
info("plan view", plan)
r = edit("3D view MCP 3D", [{"op": "view_3d_create", "name": "MCP 3D v067"}])
v3 = res(r).get("name")

# ---------------------------------------------------------------- G27 viewport / schedule / annotation alignment
r = edit("sheet, plan viewport, wall schedule on it", [
    {"op": "sheet_create", "number": "MCP-67", "name": "Align test"},
    {"op": "schedule_create", "category": "walls", "fields": ["Type", "Length"], "name": "MCP Walls v067"}])
sh = res(r, 0)
r2 = edit("place plan and schedule", [{"op": "viewport_place", "sheet": "MCP-67", "view": plan["name"], "position": [300, 300]},
                                       {"op": "viewport_place", "sheet": "MCP-67", "view": "MCP Walls v067", "position": [100, 150]}])
vp, sch = res(r2, 0).get("id"), res(r2, 1).get("id")
check("viewport and schedule placed", r2.get("applied") and vp and sch and res(r2, 1).get("schedule") is True, err(r2.get("results")))
if vp and sch:
    r = edit("schedule: its top_left to [50, 400]", [{"op": "viewport_align", "viewports": [sch], "anchor": "top_left", "position": [50, 400]}])
    row = (res(r).get("viewports") or [{}])[0]
    check("schedule top_left now at [50, 400]", r.get("applied") and row.get("kind") == "schedule" and near((row.get("at") or [0])[0], 50, 1) and near((row.get("at") or [0, 0])[1], 400, 1), err(row))
    r = edit("crop region on for the plan (2027 crop-region anchors need it)", [{"op": "view_set", "view": plan["id"], "crop_active": True}])
    check("plan crop on", r.get("applied"), r.get("error"))
    r = edit("schedule: its top_left on the viewport's top_left (match)", [{"op": "viewport_align", "viewports": [sch], "anchor": "top_left", "match": vp}])
    row = (res(r).get("viewports") or [{}])[0]
    check("schedule aligned to the viewport (match)", r.get("applied") and row.get("kind") == "schedule", err(res(r)))
    info("2027 crop-region anchors need the crop on; 2024 uses the box", row)
    if IS2027:
        r = edit("viewport view_origin to [200, 200] (2027)", [{"op": "viewport_align", "viewports": [vp], "anchor": "view_origin", "position": [200, 200]}])
        check("2027: viewport view_origin aligned", r.get("applied") and ((res(r).get("viewports") or [{}])[0]).get("kind") == "viewport", err(r.get("results") or r.get("error")))
    else:
        r = edit("viewport centre to [250, 250] (2024 box)", [{"op": "viewport_align", "viewports": [vp], "anchor": "center", "position": [250, 250]}])
        row = (res(r).get("viewports") or [{}])[0]
        check("2024: viewport centre at [250, 250]", r.get("applied") and near((row.get("at") or [0])[0], 250, 1), err(row))
        r = edit("view_origin on 2024 (refused)", [{"op": "viewport_align", "viewports": [vp], "anchor": "view_origin", "position": [1, 1]}])
        check("2024: view_origin refused", not r.get("applied") and "needs Revit 2027" in err(r), r.get("error"))
    r = edit("schedule view_origin (refused)", [{"op": "viewport_align", "viewports": [sch], "anchor": "view_origin", "position": [1, 1]}])
    check("schedule with view_origin refused", not r.get("applied") and ("view origin" in err(r) or "needs Revit 2027" in err(r)), r.get("error"))
    r = edit("a wall in viewport_align (refused)", [{"op": "viewport_align", "viewports": [res(edit("one more wall", [{"op": "wall_create", "type": wtype, "level": L1, "height": 3000, "walls": [{"start": [0, 9000], "end": [2000, 9000]}]}])).get("ids", [0])[0]], "position": [1, 1]}])
    check("non-viewport refused", not r.get("applied") and "not a viewport or a schedule" in err(r), r.get("error"))
if plan:
    r = edit("three text notes in the plan", [{"op": "text_note_create", "view": plan["name"], "position": [x, y], "text": t}
                                              for x, y, t in ((1000, 1000, "A"), (1500, 2000, "BB"), (2500, 3000, "CCC"))])
    ids = [res(r, i).get("id") for i in range(3)]
    if all(ids):
        r = edit("align the notes on their left edge", [{"op": "annotation_align", "ids": ids, "edge": "left"}])
        items = res(r).get("items") or []
        check("annotation_align left: 3 items, the leftmost did not move", r.get("applied") and len(items) == 3 and any(abs(x.get("moved") or 0) < 0.01 for x in items), err(res(r)))
        r = edit("align them again: nothing moves", [{"op": "annotation_align", "ids": ids, "edge": "left"}])
        check("second alignment moves nothing", r.get("applied") and all(abs(x.get("moved") or 0) < 0.5 for x in res(r).get("items") or []), err(res(r)))
        r = edit("align top at 5000", [{"op": "annotation_align", "ids": ids, "edge": "top", "to": 5000}])
        check("annotation_align top to 5000", r.get("applied") and res(r).get("at") == 5000, err(res(r)))
    else:
        SKIPPED.append("annotation_align: text notes not made")

# ---------------------------------------------------------------- G23 toposolid_import
OUT.mkdir(exist_ok=True)
csv = OUT / "survey_points.csv"
csv.write_text("id,x,y,z\n" + "\n".join(f"P{i},{x},{y},{z}" for i, (x, y, z) in enumerate(
    [(100, 100, 10.0), (140, 100, 10.5), (140, 140, 11.2), (100, 140, 10.8), (120, 120, 12.0)])), encoding="utf-8")
r = edit("toposolid from a CSV in metres, internal coordinates", [{"op": "toposolid_import", "file": str(csv), "unit": "m", "order": "pxyz", "coordinates": "internal", "level": L1}])
t = res(r)
ext = t.get("extent") or {}
check("CSV toposolid: 5 points, extent x 100000..140000 mm, top 12000", r.get("applied") and t.get("points") == 5 and near((ext.get("min") or [0])[0], 100000, 2)
      and near((ext.get("max") or [0])[0], 140000, 2) and near((ext.get("max") or [0, 0, 0])[2], 12000, 2), err(t))
xml = OUT / "survey.xml"
pts = [(1, 2000.0, 1000.0, 5.0), (2, 2000.0, 1060.0, 5.5), (3, 2050.0, 1060.0, 6.0), (4, 2050.0, 1000.0, 5.2)]
xml.write_text('<?xml version="1.0"?><LandXML xmlns="http://www.landxml.org/schema/LandXML-1.2" version="1.2"><Units><Metric linearUnit="meter"/></Units>'
               '<Surfaces><Surface name="EG"><Definition surfType="TIN"><Pnts>' + "".join(f'<P id="{i}">{n} {e} {z}</P>' for i, n, e, z in pts)
               + '</Pnts></Definition></Surface><Surface name="FG"><Definition surfType="TIN"><Pnts><P id="1">0 0 0</P></Pnts></Definition></Surface></Surfaces></LandXML>', encoding="utf-8")
r = edit("LandXML with two surfaces, none named (refused)", [{"op": "toposolid_import", "file": str(xml), "level": L1, "coordinates": "internal"}])
check("two surfaces: refused and named", not r.get("applied") and "EG" in err(r) and "FG" in err(r), r.get("error"))
r = edit("set the project position east 1000 m, north 2000 m", [{"op": "shared_coordinates", "action": "set_position", "confirm": "set_position", "east": 1000000, "north": 2000000, "elevation": 0, "angle": 0}])
check("project position set", r.get("applied"), err(r.get("results") or r.get("error")))
r = edit("LandXML surface EG in shared coordinates (N E Z)", [{"op": "toposolid_import", "file": str(xml), "surface": "EG", "level": L1}])
t = res(r)
ext = t.get("extent") or {}
# shared E 1000..1060 m, N 2000..2050 m minus the position (E 1000 m, N 2000 m): internal x 0..60000, y 0..50000
check("LandXML in shared coordinates lands at internal x 0..60000, y 0..50000", r.get("applied") and t.get("unit") == "m"
      and near((ext.get("min") or [9e9])[0], 0, 5) and near((ext.get("max") or [0])[0], 60000, 5) and near((ext.get("max") or [0, 0])[1], 50000, 5), err(t))
r = edit("points file without unit (refused)", [{"op": "toposolid_import", "file": str(csv), "level": L1}])
check("points file needs a unit", not r.get("applied") and "unit" in err(r), r.get("error"))
r = edit("topography_link_reload with no link: names toposolid_import", [{"op": "topography_link_reload"}])
check("link reload message points to toposolid_import", not r.get("applied") and "toposolid_import" in err(r), r.get("error"))

# ---------------------------------------------------------------- G40 exports
for f in OUT.glob("v067_*"):
    f.unlink()
r = edit("export OBJ, STL, SAT, DWFx and DXF", [
    {"op": "export_obj", "folder": str(OUT), "name": "v067_model", "view": v3, "unit": "mm", "overwrite": True},
    {"op": "export_stl", "folder": str(OUT), "name": "v067_model", "view": v3, "unit": "mm", "overwrite": True},
    {"op": "export_sat", "folder": str(OUT), "name": "v067_sat", "views": [v3], "overwrite": True},
    {"op": "export_dwfx", "folder": str(OUT), "name": "v067_plan", "views": [plan["name"]], "overwrite": True},
    {"op": "export_dxf", "folder": str(OUT), "views": [plan["name"]], "name_template": "v067_{name}", "overwrite": True}])
pcs = r.get("postCommit") or []
info("postCommit", pcs)
files = sorted(p.name for p in OUT.glob("v067_*"))
info("files", files)
for ext_ in (".obj", ".stl", ".sat", ".dwfx", ".dxf"):
    check(f"export wrote a {ext_} file", any(f.lower().endswith(ext_) for f in files) and all(x.get("status") == "completed" for x in pcs), files)
r = edit("SAT of a sheet (refused)", [{"op": "export_sat", "folder": str(OUT), "views": ["MCP-67"]}])
check("SAT of a sheet refused", not r.get("applied") and "not sheets" in err(r), r.get("error"))

# ---------------------------------------------------------------- G44 / G45 quality gates and activity
r = edit("guard_set dry run (writes nothing)", [{"op": "guard_set", "on": "save", "mode": "block", "checks": {"warnings_over": 0}}], dry=True)
g = read("guard_status")
check("dry run left the save gate unset", not ((g.get("settings") or {}).get("save") or {}).get("mode") == "block", err(g.get("settings")))
r = edit("a wall over wall 1 (gives Revit an overlap warning for the gate)", [{"op": "wall_create", "type": wtype, "level": L1, "height": 3000,
          "walls": [{"start": [2000, 0], "end": [6000, 0]}]}])
info("warnings now", len(read("list_warnings").get("warnings") or []))
r = edit("save gate: block above 0 warnings or any CAD import", [{"op": "guard_set", "on": "save", "mode": "block", "checks": {"warnings_over": 0, "cad_imports": 0}, "test": True}])
check("guard_set written", r.get("applied") and post(r).get("status") == "completed", err(r.get("postCommit")))
info("what the gate finds now", res(r).get("wouldFindNow"))
g = read("guard_status", {"run": True})
check("guard_status shows the save gate", ((g.get("settings") or {}).get("save") or {}).get("mode") == "block", err(g.get("settings")))
found_now = next((x.get("findings") for x in (g.get("now") or []) if x.get("on") == "save"), None) or []
info("findings now", found_now)
if found_now:
    # The scratch is never saved: the save is only sent when the gate is certain to block it.
    # The scratch has never been saved, so the gate is tried with save_as into the test output folder; the gate cancels it.
    r = edit("save_as the scratch with the gate on (the gate stops it)", [{"op": "save_as", "path": str(OUT / "gate_test_v067.rvt"), "overwrite": True}])
    pc = post(r)
    check("save blocked by the gate (postCommit failed)", pc.get("status") == "failed", err(r.get("postCommit")))
    check("no file written", not (OUT / "gate_test_v067.rvt").exists(), str(OUT))
    g = read("guard_status")
    last = (g.get("recent") or [{}])[0]
    check("gate result recorded: blocked, by MCP", last.get("blocked") is True and last.get("byMcp") is True and last.get("on") == "save", err(last))
else:
    SKIPPED.append("blocked save: the scratch had no findings, so no save was sent")
r = edit("save gate: warn only", [{"op": "guard_set", "on": "save", "mode": "warn", "checks": {"warnings_over": 0}}])
check("warn mode stored", r.get("applied") and res(r).get("mode") == "warn", err(res(r)))
r = edit("unknown check (refused)", [{"op": "guard_set", "on": "sync", "mode": "warn", "checks": {"nothing": 1}}])
check("unknown check refused", not r.get("applied") and "unknown check" in err(r), r.get("error"))
r = edit("gates off again", [{"op": "guard_set", "on": "save", "mode": "off"}, {"op": "guard_set", "on": "sync", "mode": "off"}])
g = read("guard_status", {"activity": 50})
check("gates off", all(((g.get("settings") or {}).get(k) or {}).get("mode") == "off" for k in ("save", "sync")), err(g.get("settings")))
act = g.get("activity") or []
check("activity log lists recent edits", len(act) >= 5 and any("guard_set" in a for a in act), act[:6])

# ---------------------------------------------------------------- G48 resources and prompts (server code against this Revit)
try:
    import mcp_extras  # noqa: E402
    lv = json.loads(mcp_extras._read("list_levels", None))
    check("resource revit://model/levels reads the levels", isinstance(lv, dict) and "levels" in lv, str(lv)[:300])
    act = json.loads(mcp_extras._read("guard_status", None))
    check("resource revit://session/activity reads guard_status", "activity" in act, str(act)[:300])
    txt = mcp_extras._prompt_text("site_from_survey", {"file": "x.xml", "level": L1})
    check("prompt site_from_survey names toposolid_import", "toposolid_import" in txt and L1 in txt, txt[:200])
except Exception as exc:
    check("resources / prompts", False, exc)

# ---------------------------------------------------------------- G38 worksharing
r = edit("local_create is its own action: as an edit op it is refused", [{"op": "local_create", "target": str(OUT / "x.rvt")}])
check("local_create not an edit op", not r.get("applied"), r.get("error"))
try:
    lc = call("local_create", {"document_id": doc, "central": str(csv), "target": str(OUT / "local_test.rvt")})
    check("local_create from a non-model refused", False, lc)
except Exception as exc:
    check("local_create from a non-Revit file refused", "central" in str(exc) or "not" in str(exc), exc)
r = edit("workset_rename before worksharing (refused)", [{"op": "workset_rename", "workset": "Workset1", "name": "X"}])
check("workset ops need worksharing", not r.get("applied") and "worksharing_enable" in err(r), r.get("error"))
r = edit("worksharing on", [{"op": "worksharing_enable", "levels_workset": "Shared Levels and Grids", "default_workset": "MCP Default"}])
check("worksharing enabled", r.get("applied") and post(r).get("status") == "completed", err(r.get("postCommit")))
ws = call("worksharing_status", {"document_id": doc})
check("worksharing_status: workshared", ws.get("workshared") is True, err({k: ws.get(k) for k in ("workshared", "central")}))
r = edit("worksets MCP A and MCP B", [{"op": "workset_create", "names": ["MCP A", "MCP B"]}])
check("worksets made", r.get("applied") and len(res(r).get("created") or []) == 2, err(res(r)))
wall2 = res(edit("a wall to move", [{"op": "wall_create", "type": wtype, "level": L1, "height": 3000, "walls": [{"start": [0, 12000], "end": [3000, 12000]}]}])).get("ids", [None])[0]
edit("wall to MCP A", [{"op": "workset_set", "ids": [wall2], "workset": "MCP A"}])
r = edit("rename MCP A -> MCP A2", [{"op": "workset_rename", "workset": "MCP A", "name": "MCP A2"}])
check("workset renamed", r.get("applied") and res(r).get("to") == "MCP A2", err(res(r)))
r = edit("rename to an existing name (refused)", [{"op": "workset_rename", "workset": "MCP A2", "name": "MCP B"}])
check("duplicate name refused", not r.get("applied") and "exists already" in err(r), r.get("error"))
r = edit("delete MCP A2 without choice (refused)", [{"op": "workset_delete", "workset": "MCP A2"}])
check("delete needs move_to or delete_elements", not r.get("applied") and "move_to" in err(r), r.get("error"))
r = edit("delete MCP A2, its wall to MCP B", [{"op": "workset_delete", "workset": "MCP A2", "move_to": "MCP B"}])
check("workset deleted, 1 element moved", r.get("applied") and res(r).get("status") == "deleted" and res(r).get("elements", 0) >= 1, err({"r": res(r), "error": r.get("error")}))
names = [w.get("name") for w in read("list_worksets").get("worksets") or []]
check("MCP A2 gone, MCP B kept", "MCP A2" not in names and "MCP B" in names, names)
r = edit("delete MCP B with its elements", [{"op": "workset_delete", "workset": "MCP B", "delete_elements": True}])
info("delete with elements", {"r": res(r), "post": r.get("postCommit")})
check("workset with elements deleted", r.get("applied") and res(r).get("status") == "deleted", err({"r": res(r), "error": r.get("error")}))
print("Part A done: the scratch project stays open, unsaved changes; Mohamed closes it with No.", flush=True)

# =================================================================== PART B: Task 03 copy (MEP)
if not SOURCE.exists():
    raise SystemExit("Task 03 model not found")
COPY = RES / f"task03_copy_v067_{REV[:4]}.rvt"
shutil.copyfile(SOURCE, COPY)
o = call("model_open", {"path": str(COPY), "activate": True}, timeout=1800)
out("model_open Task 03 copy", {k: o.get(k) for k in ("title", "documentId", "active", "alreadyOpen")})
if not o.get("documentId") or o.get("alreadyOpen") or not o.get("active"):
    raise SystemExit("The test needs a newly opened, active copy of Task 03. No test edits were sent to it.")
doc = o["documentId"]
ensure_permission()
levels = read("list_levels").get("levels", [])
lv = next((x["name"] for x in levels if "GROUND" in x["name"].upper()), levels[0]["name"])
X0, Y0 = 150000, 170000

# ---------------------------------------------------------------- G11 routing preferences
rp = read("routing_preferences")
types = rp.get("types") or []
info("pipe / duct types", [(t.get("type"), t.get("kind")) for t in types][:20])
pipe_t = next((t for t in types if t.get("kind") == "pipe" and not t.get("error")), None)
duct_t = next((t for t in types if t.get("kind") == "duct" and not t.get("error")), None)
check("routing_preferences lists groups and rules", bool(types) and all("groups" in t or t.get("error") for t in types), err(types[:1]))
mt = pipe_t or duct_t
if mt:
    elbows = (mt.get("groups") or {}).get("elbows") or []
    info("elbows rules", elbows)
    if elbows:
        part = elbows[0]["part"]
        r = edit("add an elbow rule for 15..50 mm at index 0", [{"op": "routing_preference_set", "type": mt["type"], "group": "elbows",
                 "rules": [{"part": part, "min_size": 15, "max_size": 50, "description": "MCP small", "index": 0}]}])
        now = ((res(r).get("now") or {}).get("groups") or {}).get("elbows") or []
        check("elbow rule added first with 15..50", r.get("applied") and now and now[0].get("description") == "MCP small"
              and near((now[0].get("criteria") or [{}])[0].get("min"), 15, 0.5) and near((now[0].get("criteria") or [{}])[0].get("max"), 50, 0.5), err(now[:2]))
        r = edit("remove it again", [{"op": "routing_preference_set", "type": mt["type"], "group": "elbows", "remove": [0]}])
        now2 = ((res(r).get("now") or {}).get("groups") or {}).get("elbows") or []
        check("rule removed", r.get("applied") and len(now2) == len(elbows), err(now2[:2]))
        jn = "tap" if mt.get("preferredJunction") == "tee" else "tee"
        r = edit(f"preferred junction -> {jn}", [{"op": "routing_preference_set", "type": mt["type"], "junction": jn}])
        check("junction changed", r.get("applied") and (res(r).get("now") or {}).get("preferredJunction") == jn, err(res(r).get("changed")))
    r = edit("unknown fitting (refused, lists loaded)", [{"op": "routing_preference_set", "type": mt["type"], "group": "elbows", "rules": [{"part": "No Such : Fitting"}]}])
    check("unknown part refused", not r.get("applied") and "Loaded" in err(r), r.get("error"))
    r = edit("min above max (refused)", [{"op": "routing_preference_set", "type": mt["type"], "group": "elbows", "rules": [{"part": "x", "min_size": 50, "max_size": 15}]}])
    check("min above max refused", not r.get("applied"), r.get("error"))
else:
    SKIPPED.append("routing preferences: no pipe or duct type in Task 03")

# ---------------------------------------------------------------- G12 size tables, segments, fluids
for dom in ("pipe", "duct", "conduit", "cable_tray"):
    m = read("mep_settings", {"domain": dom})
    out(f"mep_settings {dom}", m, 1500)
    check(f"mep_settings {dom} read", m.get("domain") == dom or dom == "cable_tray" and "sizes" in m, err(m)[:300])
d = read("mep_settings", {"domain": "duct"})
r = edit("duct round size 333 added", [{"op": "mep_sizes_set", "domain": "duct", "shape": "round", "add": [{"nominal": 333}]}])
check("round duct size added", r.get("applied") and res(r).get("count") == ((d.get("shapes") or {}).get("round") or {}).get("count", 0) + 1, err(res(r)))
r = edit("and removed", [{"op": "mep_sizes_set", "domain": "duct", "shape": "round", "remove": [333]}])
check("round duct size removed", r.get("applied") and res(r).get("removed") == 1, err(res(r)))
cs = read("mep_settings", {"domain": "conduit"}).get("standards") or []
if cs:
    std = cs[0]["standard"]
    r = edit("new conduit standard MCP Std from the first, with a 77 mm size", [{"op": "mep_sizes_set", "domain": "conduit", "standard": "MCP Std", "based_on": std,
             "add": [{"nominal": 77, "inner": 75, "outer": 80, "bend_radius": 400}]}])
    check("conduit standard made with a size", r.get("applied") and res(r).get("added") == 1, err(res(r)))
r = edit("cable tray size 777", [{"op": "mep_sizes_set", "domain": "cable_tray", "add": [{"nominal": 777}]}])
check("cable tray size added", r.get("applied") and res(r).get("added") == 1, err(res(r)))
pm = read("mep_settings", {"domain": "pipe"})
segs = pm.get("segments") or []
mats = read("list_materials", {"limit": 50}).get("materials") or []
mat = next((x.get("name") for x in mats if "Steel" in str(x.get("name"))), (mats[0].get("name") if mats else None))
if segs and mat:
    r = edit("pipe segment from a material and a new schedule MCP-SCH, sizes copied", [{"op": "pipe_segment_create", "material": mat, "schedule": "MCP-SCH", "create_schedule": True,
             "copy_sizes_from": segs[0]["name"], "sizes": [{"nominal": 999, "inner": 980, "outer": 1010}], "roughness": 0.05}])
    s = res(r)
    check("pipe segment made", r.get("applied") and s.get("newSchedule") is True and s.get("sizes") == (segs[0].get("sizeCount") or 0) + 1 and near(s.get("roughness"), 0.05, 0.001), err(s))
    if r.get("applied"):
        r = edit("segment size 999 removed", [{"op": "mep_sizes_set", "domain": "pipe", "segment": s.get("name"), "remove": [999]}])
        check("segment size removed", r.get("applied") and res(r).get("removed") == 1, err(res(r)))
    r = edit("schedule missing without create_schedule (refused)", [{"op": "pipe_segment_create", "material": mat, "schedule": "MCP-NONE", "sizes": [{"nominal": 20}]}])
    check("missing schedule refused", not r.get("applied") and "create_schedule" in err(r), r.get("error"))
else:
    SKIPPED.append("pipe segment: no segments or materials")
r = edit("fluid MCP Glycol with two temperatures", [{"op": "fluid_set", "name": "MCP Glycol", "temperatures": [
          {"temperature": 10, "density": 1040, "viscosity": 0.0035}, {"temperature": 40, "density": 1025, "viscosity": 0.0018}]}])
f = res(r)
temps = f.get("temperatures") or []
check("fluid made with 2 temperatures, values back as given", r.get("applied") and f.get("created") and len(temps) == 2
      and near(temps[0].get("density"), 1040, 0.01) and near(temps[0].get("viscosity"), 0.0035, 1e-6), err(f))
r = edit("fluid: remove 40 °C, add 25 °C", [{"op": "fluid_set", "name": "MCP Glycol", "remove": [40], "temperatures": [{"temperature": 25, "density": 1032, "viscosity": 0.0025}]}])
check("fluid table changed", r.get("applied") and sorted(round(x["temperature"]) for x in res(r).get("temperatures") or []) == [10, 25], err(res(r)))

# ---------------------------------------------------------------- G13 / G14 sizing and analytical network
dtypes = types_of("ducts")
dt = next((t for t in dtypes if "Round" in str(t.get("family")) or "Round" in str(t.get("type"))), dtypes[0] if dtypes else None)
duct = None
if dt:
    r = edit("a round duct run for the network", [{"op": "mep_route", "kind": "duct", "level": lv, "type": str(dt["id"]), "path": [[X0, Y0], [X0 + 6000, Y0]], "z": 3000, "diameter": 400}])
    duct = ((res(r).get("items") or [{}])[0]).get("id")
    check("duct made", r.get("applied") and duct, err(res(r))[:300])
if IS2027:
    if duct:
        c1 = read("mep_size_calc", {"flow": 500, "method": "friction", "target": 1.0, "like": duct, "snap": True})
        out("mep_size_calc like a duct", c1)
        check("2027 size calc by friction like the duct: diameter > 0", ((c1.get("calculated") or {}).get("diameter") or 0) > 0, err(c1))
    c2 = read("mep_size_calc", {"flow": 500, "method": "velocity", "target": 5, "domain": "duct", "shape": "rectangular", "roughness": 0.09, "density": 1.2, "viscosity": 1.8e-5, "height": 300})
    out("mep_size_calc rectangular by velocity", c2)
    check("2027 rectangular by velocity with height 300: width > 0", ((c2.get("fixedSide") or {}).get("width") or 0) > 0 and near((c2.get("fixedSide") or {}).get("height"), 300, 1), err(c2))
else:
    try:
        read("mep_size_calc", {"flow": 1, "method": "friction", "target": 1, "domain": "duct", "roughness": 0.09, "density": 1.2, "viscosity": 1.8e-5})
        check("2024: mep_size_calc refused", False)
    except Exception as exc:
        check("2024: mep_size_calc refused (needs 2027)", "2027" in str(exc), exc)
if duct:
    try:
        nw = read("mep_network", {"element": duct, "critical_path": True})
        out("mep_network", nw, 1500)
        check("mep_network read (segments listed)", (nw.get("segmentCount") or 0) >= 1, err({k: nw.get(k) for k in ("segmentCount", "nodeCount", "critical")}))
    except Exception as exc:
        check("mep_network explains missing analytical data", "network based calculations" in str(exc), exc)
r = edit("analytical water loops and an air system", [
    {"op": "analytical_system_create", "kind": "water", "name": "MCP CHW", "loop_type": "ChilledWater", "chiller": "WaterCooled"},
    {"op": "analytical_system_create", "kind": "water", "name": "MCP HW", "loop_type": "HotWater"}])
check("water loops made", r.get("applied"), err(r.get("results") or r.get("error")))
r = edit("air system using the loops", [{"op": "analytical_system_create", "kind": "air", "name": "MCP AHU", "fan": "VariableVolume", "cooling_coil": "ChilledWater",
          "heating_coil": "HotWater", "chilled_water_loop": "MCP CHW", "hot_water_loop": "MCP HW", "heat_exchanger": "None"}])
check("air system made with loops", r.get("applied") and len(res(r).get("set") or []) >= 5, err(res(r) or r.get("error")))
r = edit("air system with the hot water loop as chilled water (refused)", [{"op": "analytical_system_create", "kind": "air", "name": "MCP bad", "chilled_water_loop": "MCP HW"}])
check("wrong loop kind refused", not r.get("applied") and "expected ChilledWater" in err(r), r.get("error"))
spaces = (read("list_spaces", {"limit": 5}).get("spaces") or [])
sp_ids = [s.get("id") for s in spaces[:2] if s.get("id")]
r = edit("zone equipment VAV on MCP AHU" + (" with two spaces" if sp_ids else ""), [{"op": "zone_equipment_create", "name": "MCP VAV", "type": "VAVBox", "behavior": "GroupSpaces",
          "air_system": "MCP AHU", **({"spaces": sp_ids} if sp_ids else {})}])
check("zone equipment made", r.get("applied") and "type" in (res(r).get("set") or []), err(res(r) or r.get("error")))
r = edit("systems analysis report view (not run)", [{"op": "systems_analysis_report", "name": "MCP Systems Report", "style": "loads"}])
check("systems analysis report view made", r.get("applied") and res(r).get("requested") is False, err(res(r) or r.get("error")))
r = edit("hvac loads report view", [{"op": "hvac_loads_report", "name": "MCP Loads Report"}])
if IS2027:
    check("2027: HVAC loads report view made", r.get("applied"), err(res(r) or r.get("error")))
else:
    check("2024: hvac_loads_report refused", not r.get("applied") and "2027" in err(r), r.get("error"))
an = read("mep_analytical_systems")
out("mep_analytical_systems", an, 2000)
check("analytical systems read: MCP AHU and MCP VAV listed", any(s.get("name") == "MCP AHU" for s in an.get("systems") or []) and any(z.get("name") == "MCP VAV" for z in an.get("zoneEquipment") or []), err(an)[:400])

# ---------------------------------------------------------------- G15 fabrication
fi = read("fabrication_info")
out("fabrication_info", fi, 2500)
inst = [x for x in fi.get("installed") or [] if x.get("name")]
check("fabrication_info read", "installed" in fi and "parts" in fi, err(fi)[:300])
if duct:
    r = edit("convert without a configuration (refused)" if not fi.get("current") else "convert (config present)", [{"op": "fabrication_convert", "elements": [duct], "service": "x"}])
    if not fi.get("current"):
        check("convert refused: no configuration", not r.get("applied") and "fabrication_config_set" in err(r), r.get("error"))
r = edit("configuration that is not installed (refused)", [{"op": "fabrication_config_set", "configuration": "No Such Config"}])
check("unknown configuration refused", not r.get("applied") and "No fabrication configuration" in err(r), r.get("error"))
if inst:
    cfg = inst[0]["name"]
    r = edit(f"set configuration {cfg}", [{"op": "fabrication_config_set", "configuration": cfg}])
    check("configuration set", r.get("applied") and res(r).get("configuration") == cfg, err(res(r) or r.get("error")))
    fi2 = read("fabrication_info")
    svc = next((s for s in ((fi2.get("current") or {}).get("services") or [])), None)
    if svc:
        r = edit(f"load service {svc['name']}", [{"op": "fabrication_config_set", "load": [svc["name"]]}])
        check("service loaded", r.get("applied") and svc["name"] in (res(r).get("loaded") or []), err(res(r) or r.get("error")))
        fb = read("fabrication_info", {"service": svc["name"]})
        lsvc = ((fb.get("current") or {}).get("loaded") or [{}])[0]
        straight = None
        for pal in lsvc.get("palettes") or []:
            for b in pal.get("buttons") or []:
                if b.get("straight") and not b.get("hanger"):
                    straight = (pal["index"], b["index"], b["name"])
                    break
            if straight:
                break
        info("straight button", straight)
        if straight:
            r = edit("place a fabrication straight", [{"op": "fabrication_part_place", "service": svc["name"], "palette": straight[0], "button": straight[1], "level": lv, "at": [X0, Y0 + 20000, 3000]}])
            check("fabrication part placed", r.get("applied") and res(r).get("id"), err(res(r) or r.get("error")))
        if duct and r.get("applied") is not None:
            r = edit("convert the design duct to the service", [{"op": "fabrication_convert", "elements": [duct], "service": svc["name"]}])
            info("convert", res(r) or r.get("error"))
    else:
        SKIPPED.append("fabrication services: configuration has none")
else:
    SKIPPED.append("fabrication configuration: none installed on this PC (only the refusals were tested)")

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
out("model_close the copy (changes discarded)", cl)
check("Task 03 copy closed without saving", "closed" in cl, err(cl))

print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("SUMMARY: ALL CHECKS OK" if not FAILED else "SUMMARY: NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
