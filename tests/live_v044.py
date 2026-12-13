r"""0.44.0 in Revit (2024 or 2027): view templates (set, duplicate, default for a view type, apply by view type, info)
and reference planes (several at once, parallel offsets, set, work plane, list). Everything runs in a new scratch
project (model_new) that is left open and never saved. Needs the edit permission (answer the dialog once).
Output tests\results\live_v044.txt.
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
P = bridge_client.call("ping", connection=conn)
print("Revit", P.get("revitVersion"), "bridge", P.get("bridgeVersion"), flush=True)


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=1800):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:400]}", flush=True)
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


check("bridge 0.44.x", str(P.get("bridgeVersion")).startswith("0.44"), P.get("bridgeVersion"))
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

# ---------------------------------------------------------------- view templates
r = edit("create a template from a plan", [{"op": "view_template_create", "view": plan, "name": "MCP 044 Plan"}])
check("template created", r.get("applied"), res(r))
info = call("view_template_info", {"template": "MCP 044 Plan"})
out("view_template_info", info)
check("info lists controlled properties", len(info.get("controls") or []) > 3, len(info.get("controls") or []))
controlled = info.get("controls") or []
prop = next((n for n in controlled if "range" in n.lower()), controlled[0] if controlled else None)
r = edit("set scale, detail, hide a category, stop controlling a property", [{
    "op": "view_template_set", "template": "MCP 044 Plan", "scale": 50, "detail_level": "fine",
    "hide_categories": ["Structural Columns"], "exclude": [prop]}])
check("view_template_set applied", r.get("applied"), res(r).get("changed"))
info2 = call("view_template_info", {"template": "MCP 044 Plan"})
check("scale 50, detail Fine", info2.get("scale") == 50 and info2.get("detailLevel") == "Fine", (info2.get("scale"), info2.get("detailLevel")))
check("Structural Columns hidden", "Structural Columns" in (info2.get("hiddenCategories") or []), info2.get("hiddenCategories"))
check(f"'{prop}' no longer controlled", prop in (info2.get("doesNotControl") or []) and prop not in (info2.get("controls") or []))
r = edit("include it again", [{"op": "view_template_set", "template": "MCP 044 Plan", "include": [prop]}])
check("include puts it back", prop in (call("view_template_info", {"template": "MCP 044 Plan"}).get("controls") or []))
r = edit("unknown property refused", [{"op": "view_template_set", "template": "MCP 044 Plan", "exclude": ["No Such Property"]}])
check("unknown property refused with the list", not r.get("applied") and "has no property" in json.dumps(r), str(r.get("error") or r)[:300])
r = edit("crop on a template (sent straight to the add-in, past the server's key check)",
         [{"op": "view_template_set", "template": "MCP 044 Plan", "crop_active": True}])
check("crop on a template refused by the add-in", not r.get("applied") and "has no crop active" in json.dumps(r), str(r.get("error"))[:200])
r = edit("duplicate the template", [{"op": "view_template_duplicate", "template": "MCP 044 Plan", "name": "MCP 044 Plan B"}])
check("duplicate made", r.get("applied") and res(r).get("name") == "MCP 044 Plan B", res(r))
all_info = call("view_template_info")
vtypes = all_info.get("viewTypes") or []
plan_el = next((e for e in call("get_elements", {"category": "Views", "limit": 2000, "params": ["bip:VIEW_NAME"]}).get("elements") or []
                if (e.get("params") or {}).get("bip:VIEW_NAME") == plan or e.get("name") == plan), {})
plan_type = plan_el.get("type") or next((t["viewType"] for t in vtypes if t["family"] in ("StructuralPlan", "FloorPlan")), None)
plan_family = next((t["family"] for t in vtypes if t["viewType"] == plan_type), "")
print("plan view type:", plan_type, flush=True)
r = edit("default template for new plans", [{"op": "view_template_default", "template": "MCP 044 Plan", "view_type": plan_type}])
check("default set", r.get("applied") and res(r).get("set"), res(r))
r = edit("a section type refuses a plan template", [{"op": "view_template_default", "template": "MCP 044 Plan",
                                                      "view_types": [t["viewType"] for t in vtypes if t["family"] == "Section"][:1]}])
check("mismatched default refused and listed", r.get("applied") and res(r).get("refused"), res(r).get("refused"))
lvl2 = levels[-1]["name"]
r = edit("new plan picks up the default", [{"op": "view_plan_create", "level": lvl2, "name": "MCP 044 new plan",
                                            "kind": "structural" if plan_family == "StructuralPlan" else "floor"}])
check("view_plan_create reports the template it got", res(r).get("template") == "MCP 044 Plan", res(r))
info3 = call("view_template_info", {"template": "MCP 044 Plan"})
check("the new plan uses the template", "MCP 044 new plan" in (info3.get("usedBy") or []), info3.get("usedBy"))
r = edit("apply B to every plan of the type", [{"op": "view_template_apply", "template": "MCP 044 Plan B", "view_type": plan_type}])
check("applied by view type", r.get("applied") and res(r).get("applied", 0) >= 2, res(r))
r = edit("apply only where no template", [{"op": "view_template_apply", "template": "MCP 044 Plan", "view_type": plan_type,
                                           "only_without_template": True}])
check("only_without_template leaves them", res(r).get("applied") == 0 or "No views" in json.dumps(r), res(r) or r.get("error"))
allinfo = call("view_template_info")
row = next((t for t in allinfo.get("templates") or [] if t["name"] == "MCP 044 Plan"), {})
check("the template lists its view type default", plan_type in (row.get("defaultFor") or []), row)

# ---------------------------------------------------------------- reference planes
r = edit("two planes from lines", [{"op": "reference_planes_create", "planes": [
    {"start": [0, 0, 0], "end": [0, 10000, 0], "name": "MCP RP A"},
    {"start": [5000, 0, 0], "end": [5000, 10000, 0], "name": "MCP RP B"}]}])
check("two planes made", r.get("applied") and res(r).get("created") == 2, res(r))
r = edit("parallel to A at offsets", [{"op": "reference_planes_create", "parallel_to": "MCP RP A", "offsets": [1500, -1500], "prefix": "MCP RP A off "}])
check("two offset planes", r.get("applied") and res(r).get("created") == 2, res(r))
r = edit("same name again, skip", [{"op": "reference_planes_create", "planes": [{"start": [0, 0, 0], "end": [0, 5000, 0], "name": "MCP RP A"}],
                                    "if_exists": "skip"}])
check("if_exists skip", r.get("applied") and res(r).get("skipped") == ["MCP RP A"], res(r))
r = edit("same name again, fail", [{"op": "reference_planes_create", "planes": [{"start": [0, 0, 0], "end": [0, 5000, 0], "name": "MCP RP A"}]}])
check("duplicate name refused", not r.get("applied"), str(r.get("error"))[:200])
lst = call("list_reference_planes", {"name_contains": "MCP RP"})
out("list_reference_planes", lst)
xs = sorted(round(p["start"][0]) for p in lst.get("planes") or [])
check("four planes at x -1500 / 0 / 1500 / 5000", len(xs) == 4 and set(xs) >= {0, 5000} and {abs(x) for x in xs if x not in (0, 5000)} == {1500}, xs)
r = edit("rename, move and flip B", [{"op": "reference_plane_set", "plane": "MCP RP B", "name": "MCP RP B2", "offset": 500, "flip": True}])
check("reference_plane_set applied", r.get("applied") and set(res(r).get("changed") or []) == {"name", "offset", "flip"}, res(r))
b2 = next((p for p in call("list_reference_planes", {"name_contains": "B2"}).get("planes") or []), {})
check("B2 moved 500 along its normal", b2 and abs(abs(b2["start"][0] - 5000) - 500) < 1, b2.get("start"))
r = edit("work plane of the plan: level", [{"op": "work_plane_set", "view": plan, "plane": levels[0]["name"]}])
check("work plane from a level", r.get("applied"), res(r))
r = edit("3D view and a vertical work plane", [{"op": "view_3d_create", "name": "MCP 044 3D"},
                                               {"op": "work_plane_set", "view": "MCP 044 3D", "plane": "MCP RP A"}])
check("work plane from a reference plane in 3D", r.get("applied"), res(r, 1))
lst2 = call("list_reference_planes", {"name_contains": "MCP RP A"})
a = next((p for p in lst2.get("planes") or [] if p["name"] == "MCP RP A"), {})
check("A shows a work plane made from it", (a.get("workPlanes") or 0) >= 1, a)
r = edit("unknown datum refused", [{"op": "work_plane_set", "view": plan, "plane": "No Such Plane"}])
check("unknown datum refused", not r.get("applied"), str(r.get("error"))[:200])

# ---------------------------------------------------------------- V/G overrides on a template
r = edit("category override on the template", [{"op": "graphics_override", "view": "MCP 044 Plan", "categories": ["Structural Framing"],
                                                "color": "red", "line_weight": 6}])
check("graphics_override takes a template name", r.get("applied") and res(r).get("template") is True, res(r))
r = edit("element ids on a template refused", [{"op": "graphics_override", "view": "MCP 044 Plan", "ids": [1], "color": "red"}])
check("ids on a template refused", not r.get("applied") and "category overrides" in json.dumps(r), str(r.get("error"))[:200])

# ---------------------------------------------------------------- a watch ends by itself
w = call("watch_start", {"minutes": 1})
check("watch_start takes minutes", w.get("minutes") == 1, w)
print("waiting 65 s for the watch to end ...", flush=True)
time.sleep(65)
edit("a change after the watch ended", [{"op": "level_create", "elevation": 99000, "name": "MCP 044 after watch"}])
wc = call("watch_changes")
check("an ended watch records nothing more and is removed", wc.get("ended") and wc.get("stopped") and wc.get("count") == 0, {k: wc.get(k) for k in ("ended", "stopped", "count", "events")})
try:
    call("watch_changes")
    check("the ended watch is gone", False)
except Exception as exc:
    check("the ended watch is gone", "not watched" in str(exc), str(exc)[:150])

# ---------------------------------------------------------------- cancel reaches a running batch_read
import threading
samples = Path(rf"C:\Program Files\Autodesk\Revit {P.get('revitVersion')}\Samples")
files = [str(f) for f in sorted(samples.glob("*.rvt"))] if samples.exists() else []
if len(files) >= 3:
    box = {}
    def run():
        try:
            box["r"] = call("batch_read", {"paths": files, "action": "count_by_category", "max_files": 20}, timeout=900)
        except Exception as exc:
            box["e"] = str(exc)
    t = threading.Thread(target=run)
    t.start()
    time.sleep(1.0)
    c = bridge_client.call("cancel", {"of": "live_v044"}, connection=conn, timeout=30)
    t.join(600)
    br = box.get("r") or {}
    out("cancel + batch_read", {"cancel": c, "batch_read": {k: br.get(k) for k in ("cancelled", "read", "files", "complete", "resumeAfter")}, "error": box.get("e")})
    check("cancel answered while Revit was busy", c.get("cancelRequested") is True, c)
    check("batch_read stopped early with resumeAfter", br.get("cancelled") is True and br.get("read", 99) < len(files) and br.get("resumeAfter"),
          {k: br.get(k) for k in ("cancelled", "read", "files")})
else:
    print("cancel check skipped: Revit's Samples folder has fewer than three .rvt files", flush=True)

docs = call("list_documents")["documents"]
print("scratch left open, unsaved:", [(d["title"], d.get("unsaved")) for d in docs if d["documentId"] == doc], flush=True)
print("ALL CHECKS OK" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
