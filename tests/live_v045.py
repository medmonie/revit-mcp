r"""0.45.0 in Revit (2024 or 2027): annotation (dimension_create / set / type, text notes with width, alignment, leaders and
formatting, text_note_set, find / replace, text types, tag modes, symbols) and the Modify tools (offset, trim / extend,
split with gap, scale, rotate copy, mirror about a grid, paint, cut geometry, copy to levels / views, wall join type).
Everything runs in a new scratch project (model_new) that is left open and never saved. Needs the edit permission
(answer the dialog once). Output tests\results\live_v045.txt.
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


check("bridge 0.45.x", str(P.get("bridgeVersion")).startswith("0.45"), P.get("bridgeVersion"))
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

# ---------------------------------------------------------------- set-up: grids, a level, walls
r = edit("set-up", [
    {"op": "grid_create", "start": [0, -3000], "end": [0, 12000], "name": "G1"},
    {"op": "grid_create", "start": [6000, -3000], "end": [6000, 12000], "name": "G2"},
    {"op": "level_create", "elevation": levels[0].get("elevation", 0) + 4000, "name": "MCP 045 Up", "plan": "floor"},
    {"op": "wall_create", "type": wtype, "level": L0, "height": 3000, "structural": False, "walls": [
        {"start": [0, 0], "end": [5000, 0]},          # w1  (corner with w2)
        {"start": [6000, 1000], "end": [6000, 8000]},  # w2
        {"start": [1000, 3000], "end": [4000, 3000]},  # w3  (extend to G2, then split)
        {"start": [1000, 5000], "end": [8000, 5000]},  # w4  (crosses G2: trim)
        {"start": [-4000, 9000], "end": [-1000, 9000]},  # w5 (scale)
    ]},
])
check("set-up applied", r.get("applied"), err(r)[:600])
w1, w2, w3, w4, w5 = (res(r, 3).get("ids") or [None] * 5)[:5]
up_plan = next((v["name"] for v in call("list_views", {"limit": 500}).get("views") or []
                if v.get("type") in ("EngineeringPlan", "FloorPlan") and v.get("name") != plan), None)

# ---------------------------------------------------------------- trim / extend
r = edit("trim_extend corner w1 / w2", [{"op": "trim_extend", "mode": "corner", "ids": [w1, w2]}])
check("corner: w1 extended to 6000", near(length(w1), 6000), length(w1))
check("corner: w2 extended to 8000", near(length(w2), 8000), length(w2))
r = edit("trim_extend to G2 (w3 extends, w4 is trimmed keeping the west part)",
         [{"op": "trim_extend", "boundary": "G2", "ids": [w3, w4], "keep": [[2000, 3000], [2000, 5000]]}])
check("w3 extended to G2 (5000)", near(length(w3), 5000), length(w3))
check("w4 trimmed at G2 (5000)", near(length(w4), 5000), length(w4))
r = edit("trim_extend to a parallel boundary (refused)", [{"op": "trim_extend", "boundary": "G2", "ids": [w2]}])
check("parallel boundary refused clearly", not r.get("applied") and "parallel" in err(r), err(r)[:300])

# ---------------------------------------------------------------- wall join type (before splitting w1)
r = edit("wall_join_type miter at the w1 / w2 corner", [{"op": "wall_join_type", "ids": [w1, w2], "join": "miter"}])
check("join type set on a joined end", r.get("applied") and any(it.get("ends") for it in res(r).get("items") or []), err(r)[:400])

# ---------------------------------------------------------------- split
r = edit("split w3 at x=3000 with a 200 gap", [{"op": "split", "ids": [w3], "points": [[3000, 3000]], "gap": 200}])
pieces = ((res(r).get("items") or [{}])[0]).get("pieces") or []
check("split made two pieces", len(pieces) == 2, pieces)
if len(pieces) == 2:
    check("piece lengths 1900 + 2900", near(length(pieces[0]), 1900) and near(length(pieces[1]), 2900), [length(x) for x in pieces])
r = edit("split w1 into 3 equal parts", [{"op": "split", "ids": [w1], "parts": 3}])
p3 = ((res(r).get("items") or [{}])[0]).get("pieces") or []
check("three parts of 2000", len(p3) == 3 and all(near(length(x), 2000) for x in p3), [length(x) for x in p3])

# ---------------------------------------------------------------- offset, rotate copy, mirror, scale
r = edit("offset w4 by 1000 toward y=7000 (copy)", [{"op": "offset", "ids": [w4], "distance": 1000, "toward": [3000, 7000]}])
made = res(r).get("created") or []
check("offset copy at y=6000", made and near(((loc(made[0]).get("location") or {}).get("start") or [0, 0])[1], 6000), made)
r = edit("rotate copy of w2 by 90 about (6000,0)", [{"op": "rotate", "ids": [w2], "center": [6000, 0], "angle": 90, "copy": True}])
check("rotate copy returns new ids, original kept", r.get("applied") and res(r).get("copy") and near(length(w2), 8000), err(r)[:300])
r = edit("mirror w4 about grid G1 (copy)", [{"op": "mirror", "ids": [w4], "axis": "G1"}])
mids = res(r).get("ids") or []
mstart = ((loc(mids[0]).get("location") or {}).get("start") or [1]) if mids else [1]
check("mirrored copy lies west of G1", bool(mids) and mstart[0] < 0, mstart)
r = edit("scale w5 x2 about its start", [{"op": "scale", "ids": [w5], "factor": 2, "center": [-4000, 9000]}])
check("scaled wall is 6000 long", near(length(w5), 6000), length(w5))

# ---------------------------------------------------------------- paint
mats = call("list_materials", {"limit": 50}).get("materials") or []
mat = mats[0]["name"] if mats else None
if mat:
    r = edit("paint w2 side faces", [{"op": "paint", "ids": [w2], "material": mat, "faces": "sides"}])
    check("faces painted", r.get("applied") and (res(r).get("items") or [{}])[0].get("faces", 0) > 0, err(r)[:400])
    r = edit("remove paint", [{"op": "paint", "ids": [w2], "remove": True}])
    check("paint removed", r.get("applied"), err(r)[:300])

# ---------------------------------------------------------------- cut geometry: wall cuts wall (solid cut), then uncut
r = edit("cut_geometry wall by wall", [{"op": "cut_geometry", "cutter": w2, "ids": [w5]}])
check("solid cut made", r.get("applied") and (res(r).get("items") or [{}])[0].get("cut") == "solid", err(r)[:300])
r = edit("uncut", [{"op": "cut_geometry", "cutter": w2, "ids": [w5], "uncut": True}])
check("cut removed", r.get("applied") and (res(r).get("items") or [{}])[0].get("cut") == "solid", err(r)[:300])
r = edit("uncut again (nothing to remove: refused)", [{"op": "cut_geometry", "cutter": w2, "ids": [w5], "uncut": True}])
check("second uncut refused clearly", not r.get("applied") and "no cut" in err(r), err(r)[:300])

# ---------------------------------------------------------------- copy to levels
ops = [{"op": "copy_to_levels", "ids": [w2], "levels": ["MCP 045 Up"]}]
r = edit("copy_to_levels w2 -> MCP 045 Up", ops)
it = (res(r).get("items") or [{}])[0]
copies = it.get("ids") or []
check("copy made", bool(copies), err(r)[:400])
if copies:
    e = loc(copies[0])
    check("copy is on MCP 045 Up", e.get("level") == "MCP 045 Up", e.get("level"))
    z = ((e.get("location") or {}).get("start") or [0, 0, None])[2]
    check("copy sits 4000 above", near(z, levels[0].get("elevation", 0) + 4000, 5), z)
if ftype:
    r = edit("floor + copy_to_levels", [{"op": "floor_create", "type": ftype, "level": L0, "boundary": [[0, 0], [6000, 0], [6000, 8000], [0, 8000]]}])
    fid = res(r).get("id") or (res(r).get("ids") or [None])[0]
    if fid:
        r = edit("copy floor to MCP 045 Up", [{"op": "copy_to_levels", "ids": [fid], "levels": ["MCP 045 Up"]}])
        fc = ((res(r).get("items") or [{}])[0].get("ids") or [None])[0]
        check("floor copy on MCP 045 Up", fc and loc(fc).get("level") == "MCP 045 Up", err(r)[:400])

# ---------------------------------------------------------------- dimensions
r = edit("dimension G1 to G2 (aligned)", [{"op": "dimension_create", "view": plan, "at": [3000, -2000], "references": [{"grid": "G1"}, {"grid": "G2"}]}])
d1 = res(r).get("id")
check("grid dimension = 6000", near((res(r).get("values") or [None])[0], 6000), err(r)[:300])
r = edit("horizontal chain: G1 + both faces of w2", [{"op": "dimension_create", "view": plan, "style": "horizontal", "at": [3000, 9500],
         "references": [{"grid": "G1"}, {"element": w2}]}])
vals = res(r).get("values") or []
check("chain of two segments ending at the wall's faces", len(vals) == 2 and vals[1] and vals[1] > 50, vals)
d2 = res(r).get("id")
r = edit("face nearest a point", [{"op": "dimension_create", "view": plan, "style": "horizontal", "at": [3000, 10500],
         "references": [{"grid": "G1"}, {"element": w2, "near": [5000, 4000]}]}])
check("one segment to the near face (< 6000)", len(res(r).get("values") or []) == 1 and (res(r).get("values") or [9e9])[0] < 6000, err(r)[:300])
r = edit("a level dimension in a section", [{"op": "section_create", "start": [-1000, 4000], "end": [8000, 4000], "name": "MCP 045 Sec"}])
r = edit("levels in the section (vertical)", [{"op": "dimension_create", "view": "MCP 045 Sec", "style": "vertical", "at": [7000, 4000],
         "references": [{"level": L0}, {"level": "MCP 045 Up"}]}])
check("level dimension = 4000", near((res(r).get("values") or [None])[0], 4000), err(r)[:300])
r = edit("dimension of non-parallel references (refused)", [{"op": "dimension_create", "view": plan, "references": [{"grid": "G1"}, {"line": w1}]}])
check("non-parallel refused", not r.get("applied"), err(r)[:300])

r = edit("dimension_set: override + prefix; chain segment above", [
    {"op": "dimension_set", "ids": [d1], "value_override": "TYP", "suffix": " C/C"},
    {"op": "dimension_set", "ids": [d2], "segments": [{"index": 1, "above": "CLR"}], "locked": False}])
check("dimension_set applied", r.get("applied"), err(r)[:400])
ann = call("list_annotations", {"view": plan, "kind": ["dimensions"]})
check("override shows in list_annotations", "text_override" in json.dumps(ann.get("issues") or {}), ann.get("issues"))
r = edit("dimension_type_set: new type with mm, 1 decimal", [{"op": "dimension_type_set", "name": "MCP 045 Dim", "size": 2.5, "unit": "mm", "decimals": 1}])
check("dimension type made", r.get("applied") and res(r).get("created"), err(r)[:300])
edit("apply the new dimension type", [{"op": "dimension_set", "ids": [d1], "type": "MCP 045 Dim"}])

# ---------------------------------------------------------------- text
r = edit("text type: new, Arial 3.5 bold, transparent, border", [{"op": "text_type_set", "name": "MCP 045 Text", "font": "Arial", "size": 3.5,
         "bold": True, "background": "transparent", "border": True}])
check("text type made", r.get("applied") and res(r).get("created"), err(r)[:300])
r = edit("text note with width, centre, leader, bold range", [{"op": "text_note_create", "view": plan, "position": [2000, 11000],
         "text": "alpha note\rsecond line", "width": 40, "align": "center", "leaders": [{"end": [1000, 9000]}], "bold": True, "range": "alpha"}])
tn = res(r).get("id")
check("note made with a leader and formatting", r.get("applied") and res(r).get("leaders") == 1 and "bold" in (res(r).get("formatted") or []), err(r)[:400])
r = edit("text_note_set: append, italic range, type, rotate, remove leaders", [{"op": "text_note_set", "ids": [tn], "append": "third alpha",
         "italic": True, "range": "third", "type": "MCP 045 Text", "rotate": 15, "remove_leaders": True}])
check("text_note_set applied", r.get("applied") and (res(r).get("items") or [{}])[0].get("leaders") == 0, err(r)[:400])
r = edit("text_find_replace alpha -> beta (plan only, whole word)", [{"op": "text_find_replace", "view": plan, "find": "alpha", "replace": "beta", "whole_word": True}])
check("two replacements", res(r).get("replaced") == 2, err(r)[:400])
ann = call("list_annotations", {"view": plan, "kind": ["text"]})
t = next((i for i in ann.get("items") or [] if i.get("id") == tn), {})
check("text now says beta, type MCP 045 Text", "beta note" in (t.get("text") or "") and t.get("type") == "MCP 045 Text", t)
r = edit("width too small (refused)", [{"op": "text_note_set", "ids": [tn], "width": 0.01}])
check("width refusal names the range", not r.get("applied") and "allows" in err(r), err(r)[:300])
if up_plan:
    r = edit("copy_to_views: the note into the upper plan", [{"op": "copy_to_views", "ids": [tn], "views": [up_plan]}])
    check("note copied to the other view", ((res(r).get("items") or [{}])[0]).get("created") == 1, err(r)[:300])

# ---------------------------------------------------------------- tags and symbols
# the scratch's Level 1 is a structural plan, which hides non-structural walls: tag in the architectural plan of MCP 045 Up
r = edit("tag_elements walls, mode category (MCP 045 Up)", [{"op": "tag_elements", "view": "MCP 045 Up", "category": "walls", "mode": "category"}])
check("walls tagged (or a clear 'no tag loaded')", (r.get("applied") and res(r).get("tagged", 0) > 0) or "tag" in err(r).lower(), err(r)[:300])
r = edit("tag_elements mode material (MCP 045 Up)", [{"op": "tag_elements", "view": "MCP 045 Up", "category": "walls", "mode": "material", "skip_tagged": False}])
check("material mode runs (tags or a clear 'no material tag loaded')", r.get("applied") or "tag" in err(r).lower(), err(r)[:300])
r = edit("dimension_set leader on a chain (refused)", [{"op": "dimension_set", "ids": [d2], "leader": True}])
check("chain leader refused clearly", not r.get("applied") and "chain" in err(r), err(r)[:300])
syms = call("list_types", {"category": "generic annotations", "limit": 50}).get("types") or []
if syms:
    r = edit("symbol_place", [{"op": "symbol_place", "view": plan, "type": str(syms[0]["id"]), "points": [[-2000, -2000], [-1000, -2000]]}])
    check("symbols placed", res(r).get("placed") == 2, err(r)[:300])
else:
    print("----- symbol_place skipped: no generic annotation family in the template", flush=True)
r = edit("symbol_place with a wall type (refused)", [{"op": "symbol_place", "view": plan, "type": wtype, "points": [[0, 0]]}])
check("non-annotation family refused", not r.get("applied"), err(r)[:300])

print("\nSUMMARY:", "ALL CHECKS OK" if not FAILED else f"{len(FAILED)} NOT AS EXPECTED: {FAILED}", flush=True)
print("The scratch project is left open and unsaved: close it without saving.", flush=True)
