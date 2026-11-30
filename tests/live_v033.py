r"""Live test of 0.33.0 (phase 11 remainder) in a scratch project made by model_new (real edits, closed with its changes
discarded): pile caps with foundation piles and column piles, column attach / remove, wall attach (2027; refused on 2024),
section properties, a truss, DirectShape markers / boxes / mesh. Families come from Revit's own library.
Output tests\results\live_v033_<revit>.txt.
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
LIB = Path(rf"C:\ProgramData\Autodesk\RVT {REVIT}\Libraries")
FILES = [f for f in LIB.rglob("*.rfa")] if LIB.exists() else []
print("library families:", len(FILES), flush=True)


def lib(pred, label):
    for f in sorted(FILES, key=lambda x: (("Imperial" in str(x)), len(str(x)))):
        if pred(f.name, str(f)):
            return f
    print("NOT FOUND in the library:", label, flush=True)
    return None


def load(f):
    if not f:
        return []
    r = edit(f"family_load {f.name}", [{"op": "family_load", "path": str(f)}])
    return (first(r).get("types") or []) if r else []


def tname(types):
    t = (types or [None])[0]
    if isinstance(t, dict):
        return str(t.get("id") or t.get("name"))
    return t


cap_t = tname(load(lib(lambda n, p: "pile cap" in n.lower() and "2" in n, "pile cap (2 piles)") or lib(lambda n, p: "pile cap" in n.lower(), "pile cap")))
pile_t = tname(load(lib(lambda n, p: n.lower().startswith("pile") and "cap" not in n.lower(), "pile")))
wcol_t = tname(load(lib(lambda n, p: "Structural Columns" in p and "Steel" in p and ("wide flange" in n.lower() or n.upper().startswith("HE") or "universal column" in n.lower()), "steel column")))
wbeam_t = tname(load(lib(lambda n, p: "Structural Framing" in p and ("wide flange" in n.lower() or n.upper().startswith("IPE") or "universal beam" in n.lower()) and "column" not in n.lower(), "steel beam")))
ccol_t = tname(load(lib(lambda n, p: "Structural Columns" in p and "concrete" in n.lower() and "rectangular" in n.lower(), "concrete column")))
truss_t = tname(load(lib(lambda n, p: "Truss" in p and n.lower().endswith(".rfa"), "truss")))
print("types:", cap_t, pile_t, wcol_t, wbeam_t, ccol_t, truss_t, flush=True)


def box(i):
    return read("get_element", {"id": i, "include_type": False}).get("box") or {}


# ------------------------------------------------------------------ pile caps with foundation piles
if cap_t and pile_t:
    base = {"op": "pile_cap_create", "type": cap_t, "level": lv, "caps": [{"at": [0, 0], "mark": "PC1"}, {"at": [8000, 0], "rotation": 30, "mark": "PC2"}],
            "pile_type": pile_t, "piles": [[-450, 0], [450, 0]], "embedment": 75}
    edit("pile_cap_create with pile_length on a fixed-length pile family (refused)", [{**base, "pile_length": 12000}], expect_error="length")
    r = edit("pile_cap_create: 2 caps x 2 piles, the family's own length", [base])
    res = first(r)
    if res.get("caps"):
        out("a pile (parameters)", read("get_element", {"id": res["caps"][0]["piles"][0], "include_type": False}), 6000)
    check("2 caps, 4 piles", res.get("created") == 2 and res.get("piles") == 4, json.dumps(res)[:400])
    if res.get("caps"):
        c0 = res["caps"][0]
        pb = box(c0["piles"][0])
        print("pile box", pb, "cap bottom", c0.get("bottomElevation"), flush=True)
        check("pile top = cap bottom + 75", near((pb.get("max") or [0, 0, None])[2], c0.get("bottomElevation") + 75, 5), f"{pb} vs {c0.get('bottomElevation')}")
        c1 = res["caps"][1]
        p1 = [box(i) for i in c1["piles"]]
        cx = [((b["min"][0] + b["max"][0]) / 2, (b["min"][1] + b["max"][1]) / 2) for b in p1]
        import math
        exp = [(8000 + s * 450 * math.cos(math.radians(30)), s * 450 * math.sin(math.radians(30))) for s in (-1, 1)]
        check("rotated cap: piles turned 30 degrees with it", all(near(a[0], b[0], 15) and near(a[1], b[1], 15) for a, b in zip(sorted(cx), sorted(exp))), f"{cx} vs {exp}")
else:
    FAILED.append("no pile cap / pile family in the library")

if cap_t and ccol_t:
    r = edit("pile_cap_create: column piles 10000, embedment 100", [{"op": "pile_cap_create", "type": cap_t, "level": lv, "points": [[0, 12000]],
             "pile_type": ccol_t, "pile_category": "column", "piles": [[0, 0]], "pile_length": 10000, "embedment": 100}])
    c0 = (first(r).get("caps") or [{}])[0]
    if c0.get("piles"):
        pb = box(c0["piles"][0])
        top = c0["bottomElevation"] + 100
        check("column pile from cap bottom + 100 down 10000", near(pb["max"][2], top, 3) and near(pb["min"][2], top - 10000, 3), f"{pb} top {top}")
    edit("column piles without length (refused)", [{"op": "pile_cap_create", "type": cap_t, "level": lv, "points": [[0, 20000]], "pile_type": ccol_t,
         "pile_category": "column", "piles": [[0, 0]]}], expect_error="pile_length")
if cap_t:
    edit("piles without pile_type (refused)", [{"op": "pile_cap_create", "type": cap_t, "level": lv, "points": [[0, 24000]], "piles": [[0, 0]]}], expect_error="pile_type")

# ------------------------------------------------------------------ column and wall attachment
ftype = next((t for t in read("list_types", {"category": "floors"})["types"]), None)
wtype = next((t for t in read("list_types", {"category": "walls"})["types"] if "basic" in (t.get("family") or "").lower()), None)
col = wall = wall_low = floor = None
if wcol_t and ftype:
    r = edit("column 4000 high, floor at 3000, wall 4000 high under it", [
        {"op": "column_create", "type": wcol_t, "level": lv, "points": [[20000, 0]], "height": 4000},
        {"op": "floor_create", "type": str(ftype["id"]), "level": lv, "offset": 3000, "boundary": [[18000, -2000], [22000, -2000], [22000, 2000], [18000, 2000]]},
        {"op": "wall_create", "type": str((wtype or {}).get("id")), "level": lv, "height": 4000, "structural": False, "walls": [{"start": [18500, 1000], "end": [21500, 1000]}]},
        {"op": "wall_create", "type": str((wtype or {}).get("id")), "level": lv, "height": 2000, "structural": False, "walls": [{"start": [18500, -1000], "end": [21500, -1000]}]}])
    if r:
        col = (r[0].get("ids") or [None])[0]
        floor = (r[1].get("ids") or [r[1].get("id")])[0] if r[1] else None
        wall = ((r[2] or {}).get("ids") or [None])[0]
        wall_low = ((r[3] or {}).get("ids") or [None])[0]
        print("column", col, "floor", floor, "wall", wall, flush=True)
if col and floor:
    before = box(col)["max"][2]
    a = edit("column_attach top to the floor", [{"op": "column_attach", "ids": [col], "target": floor}])
    after = box(col)["max"][2]
    check("column top now under 4000 (at the floor)", first(a).get("attached") == 1 and after < before - 100 and near(after, 3000, 400), f"{before} -> {after}")
    rm = edit("column_attach remove", [{"op": "column_attach", "ids": [col], "remove": True}])
    check("detached, column keeps its attached height (as Revit's Detach)", first(rm).get("removed") == 1 and near(box(col)["max"][2], after, 2), str(box(col)))
    edit("column_attach remove again (refused: nothing attached)", [{"op": "column_attach", "ids": [col], "remove": True}], expect_error="no top attachment")
    view3d = next((v["id"] for v in read("list_views", {"type": "ThreeD", "limit": 50}).get("views", [])), None)
    if view3d:
        edit("column_attach to a view (refused)", [{"op": "column_attach", "ids": [col], "target": view3d}], expect_error="no column was attached")
if wall and floor:
    if REVIT.startswith("2027"):
        before = box(wall)["max"][2]
        a = edit("wall_attach top to the floor (2027)", [{"op": "wall_attach", "ids": [wall], "target": floor}])
        after = box(wall)["max"][2]
        w0 = (first(a).get("walls") or [{}])[0]
        check("wall above the floor: attached, reported as not moved, warned", first(a).get("attached") == 1 and w0.get("before") == w0.get("after") == after
              and w0.get("attachedTo"), json.dumps(w0))
        edit("wall_attach remove", [{"op": "wall_attach", "ids": [wall], "remove": True}])
        check("wall still 4000", near(box(wall)["max"][2], before, 2), str(box(wall)))
        a = edit("wall_attach: a 2000 wall's top up to the floor above (2027)", [{"op": "wall_attach", "ids": [wall_low], "target": floor}])
        up = box(wall_low)["max"][2]
        check("low wall top raised to the floor", near(up, 3000, 400) and up > 2100, f"2000 -> {up}")
    else:
        edit("wall_attach on 2024 (refused)", [{"op": "wall_attach", "ids": [wall], "target": floor}], expect_error="2027")

# ------------------------------------------------------------------ section properties
if wbeam_t:
    edit("a steel beam placed (section data is computed for types in use)", [{"op": "beam_create", "type": wbeam_t, "level": lv,
         "beams": [{"start": [0, 40000], "end": [6000, 40000]}]}])
    sp = read("section_properties", {"types": [wbeam_t]})
    out("section_properties (steel beam type)", sp)
    t0 = (sp.get("types") or [{}])[0]
    check("steel beam: section shape and dimensions (API section or the type's section parameters)",
          (bool(t0.get("section")) and (t0.get("dimensions") or {}).get("heightMm", 0) > 50) or len(t0.get("parameters") or {}) >= 4, json.dumps(t0)[:600])
spa = read("section_properties", {"limit": 50})
out("section_properties default", spa, 5000)
check("section_properties default lists framing / column types", spa.get("count", 0) > 0, f"{spa.get('count')} types, {spa.get('withoutSectionData')} without data")

# ------------------------------------------------------------------ trusses
if truss_t:
    r = edit("truss_create 12 m at 4000", [{"op": "truss_create", "type": truss_t, "level": lv, "offset": 4000, "lines": [{"start": [0, 30000], "end": [12000, 30000]}]}])
    check("one truss", first(r).get("created") == 1, json.dumps(first(r))[:300])
else:
    print("no truss family in the library: truss_create not run", flush=True)

# ------------------------------------------------------------------ DirectShape markers
r = edit("marker_create: 2 spheres (one from a clash-list item)", [{"op": "marker_create", "name": "MCP test", "points": [[0, 0, 1000], {"point": [1000, 0, 1000], "label": "clash A"}], "comment": "from live_v033"}])
m1 = first(r)
check("2 markers", m1.get("created") == 2, json.dumps(m1))
r = edit("marker_create replace with a box", [{"op": "marker_create", "name": "MCP test", "replace": True, "boxes": [{"min": [0, 0, 0], "max": [500, 400, 300]}]}])
m2 = first(r)
check("replaced 2, made 1 box", m2.get("replaced") == 2 and m2.get("created") == 1, json.dumps(m2))
if m2.get("ids"):
    b = box(m2["ids"][0])
    check("box 500 x 400 x 300", near(b["max"][0] - b["min"][0], 500, 1) and near(b["max"][2] - b["min"][2], 300, 1), str(b))
r = edit("marker_create mesh (tetrahedron)", [{"op": "marker_create", "name": "MCP mesh", "mesh": {"vertices": [[0, 5000, 0], [1000, 5000, 0], [0, 6000, 0], [0, 5000, 1000]],
         "faces": [[0, 2, 1], [0, 1, 3], [1, 2, 3], [0, 3, 2]]}}])
check("mesh shape made", first(r).get("created") == 1, json.dumps(first(r)))
edit("marker_create with points and boxes (refused)", [{"op": "marker_create", "points": [[0, 0, 0]], "boxes": [{"min": [0, 0, 0], "max": [1, 1, 1]}]}], expect_error="give one of")

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
check("scratch closed, nothing saved", cl.get("discardedChanges") is True, json.dumps(cl))
print("\nALL CHECKS AS EXPECTED" if not FAILED else "\nNOT AS EXPECTED: " + "; ".join(FAILED))
sys.exit(1 if FAILED else 0)
