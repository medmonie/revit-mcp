r"""0.51.0 in Revit (2024 or 2027): phase 24 gaps G34, G35. adaptive_family_create (placement points, open curve,
closed extrusion and surface; refusals), adaptive_place (instances on given points, point count checked, non-adaptive
type refused), directshape_create (mesh as a DirectShape type placed at several points with rotation, an existing type
placed again, an STL file read by ShapeImporter, refusals). Everything runs in a new scratch project (model_new) that is
left open and never saved; families and files go to tests\results\v051_out. Output tests\results\live_v051.txt.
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


check("bridge 0.51.x", str(P.get("bridgeVersion")).startswith("0.51"), P.get("bridgeVersion"))
REV = str(P.get("revitVersion") or "")
IS2027 = REV.startswith("2027")
OUT = HERE / "results" / "v051_out"
OUT.mkdir(parents=True, exist_ok=True)
for f in OUT.iterdir():
    try:
        f.unlink()
    except OSError:
        pass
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


OUTS = str(OUT)
FAM = "generic_models"


def fam_type(family):
    ts = call("list_types", {"category": FAM, "limit": 2000}).get("types") or []
    for t in ts:
        if t.get("family") == family:
            return f"{family} : {t.get('type')}"
    return None


# ---------------------------------------------------------------- G34 adaptive families
sq = [[0, 0, 0], [2000, 0, 0], [2000, 1000, 0], [0, 1000, 0]]
r = edit("adaptive family: 4 points, closed, extrusion 500", [{"op": "adaptive_family_create", "name": "MCP 051 Box", "points": sq,
                                                              "connect": "closed", "form": "extrusion", "depth": 500, "folder": OUTS}])
check("box family built, saved and loaded", res(r).get("loaded") is True and res(r).get("adaptivePoints") == 4 and res(r).get("formId"), err(r)[:800])
r = edit("adaptive family: 4 points, closed surface", [{"op": "adaptive_family_create", "name": "MCP 051 Panel", "points": sq,
                                                       "connect": "closed", "form": "surface", "folder": OUTS}])
check("panel family built and loaded", res(r).get("loaded") is True and res(r).get("formId"), err(r)[:800])
r = edit("adaptive family: 2 points, open curve", [{"op": "adaptive_family_create", "name": "MCP 051 Line", "points": [[0, 0, 0], [3000, 0, 0]], "folder": OUTS}])
check("2-point family built and loaded", res(r).get("loaded") is True and res(r).get("adaptivePoints") == 2 and res(r).get("curves") == 1, err(r)[:800])
r = edit("extrusion without a closed loop (refused)", [{"op": "adaptive_family_create", "name": "MCP 051 Bad", "points": sq, "form": "extrusion", "depth": 100, "folder": OUTS}])
check("extrusion needs closed", not r.get("applied") and "needs connect" in err(r), err(r)[:300])
r = edit("coincident points (refused)", [{"op": "adaptive_family_create", "name": "MCP 051 Bad", "points": [[0, 0, 0], [0, 0, 0], [10, 0, 0]], "folder": OUTS}])
check("coincident points refused", not r.get("applied") and "coincide" in err(r), err(r)[:300])
r = edit("same name again (refused)", [{"op": "adaptive_family_create", "name": "MCP 051 Box", "points": sq, "folder": OUTS, "overwrite": True}])
check("existing family refused", not r.get("applied") and "already has a family" in err(r), err(r)[:300])

box = fam_type("MCP 051 Box")
print("box type:", box, flush=True)
check("box type listed", box is not None, box)
if box:
    inst = [{"points": [[10000, 0, 0], [12000, 0, 0], [12000, 1000, 0], [10000, 1000, 0]]},
            {"points": [[15000, 0, 0], [18000, 0, 500], [18000, 1500, 500], [15000, 1500, 0]], "comment": "sloped"}]
    r = edit("adaptive_place: 2 boxes", [{"op": "adaptive_place", "type": box, "instances": inst}])
    rr = res(r)
    ok = r.get("applied") and rr.get("created") == 2 and rr.get("placementPoints") == 4
    if ok:
        got = rr["instances"][1]["points"]
        ok = all(near(a, b, 1) for p1, p2 in zip(got, inst[1]["points"]) for a, b in zip(p1, p2))
    check("2 instances on the given points", ok, err(r)[:800])
    ids = [i["id"] for i in rr.get("instances") or []]
    if ids:
        b = (call("get_element", {"id": ids[0], "include_type": False}).get("box")) or {}
        check("first box 2000 x 1000 x 500", b and near(b["max"][0] - b["min"][0], 2000, 2) and near(b["max"][1] - b["min"][1], 1000, 2)
              and near(b["max"][2] - b["min"][2], 500, 2), b)
    r = edit("3 points for a 4-point family (refused)", [{"op": "adaptive_place", "type": box, "instances": [{"points": [[0, 0, 0], [1, 0, 0], [1, 1, 0]]}]}])
    check("point count checked", not r.get("applied") and "4 placement points" in err(r), err(r)[:300])
line = fam_type("MCP 051 Line")
if line:
    r = edit("adaptive_place: line at z 3000 via level-free points", [{"op": "adaptive_place", "type": line, "instances": [{"points": [[0, 5000, 3000], [4000, 5000, 3000]]}]}])
    check("2-point instance placed", r.get("applied") and res(r).get("created") == 1, err(r)[:400])
cols = call("list_types", {"category": "columns", "limit": 50}).get("types") or []
if cols:
    ct = f"{cols[0].get('family')} : {cols[0].get('type')}"
    r = edit("non-adaptive type (refused)", [{"op": "adaptive_place", "type": ct, "category": "columns", "instances": [{"points": [[0, 0, 0]]}]}])
    check("non-adaptive type refused", not r.get("applied") and "not an adaptive component" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G35 DirectShape
DS_IDS = []
_edit = edit


def edit(title, ops, dry=False):  # noqa: F811  (collect DirectShape ids)
    r = _edit(title, ops, dry)
    if r.get("applied") and ops and ops[0].get("op") == "directshape_create":
        DS_IDS.extend(res(r).get("ids") or [])
    return r


tet = {"vertices": [[0, 0, 0], [1000, 0, 0], [0, 1000, 0], [0, 0, 1000]], "faces": [[0, 2, 1], [0, 1, 3], [1, 2, 3], [0, 3, 2]]}
r = edit("mesh tetra as a type at 3 points, rotated 30", [{"op": "directshape_create", "category": FAM, "name": "MCP 051 Tet", "mesh": tet,
                                                          "type_name": "MCP 051 Tet type", "points": [[0, 20000, 0], [3000, 20000, 0], [6000, 20000, 0]], "rotation": 30}])
rr = res(r)
check("type made and 3 instances", r.get("applied") and rr.get("typeCreated") is True and rr.get("created") == 3, err(r)[:800])
fb = rr.get("firstBox") or {}
check("first instance at its point with geometry", fb and fb["min"][1] >= 19000 and fb["max"][2] > 900, fb)
r = edit("existing type at 1 point", [{"op": "directshape_create", "category": FAM, "name": "MCP 051 Tet", "type": "MCP 051 Tet type", "points": [[9000, 20000, 0]]}])
check("existing type placed", r.get("applied") and res(r).get("created") == 1 and res(r).get("typeCreated") is False, err(r)[:500])
r = edit("same type_name again (refused)", [{"op": "directshape_create", "category": FAM, "name": "x", "mesh": tet, "type_name": "MCP 051 Tet type"}])
check("duplicate type refused", not r.get("applied") and "already exists" in err(r), err(r)[:300])
r = edit("several points without a type (refused)", [{"op": "directshape_create", "category": FAM, "name": "x", "mesh": tet, "points": [[0, 0, 0], [1, 1, 0]]}])
check("several points need a type", not r.get("applied") and "need a type" in err(r), err(r)[:300])
r = edit("nothing to build (refused)", [{"op": "directshape_create", "category": FAM, "name": "x"}])
check("source / mesh / type required", not r.get("applied") and "Give one of" in err(r), err(r)[:300])
r = edit("single mesh, no type, at a point", [{"op": "directshape_create", "category": FAM, "name": "MCP 051 Single", "mesh": tet, "points": [[0, 25000, 0]]}])
fb = res(r).get("firstBox") or {}
check("single shape moved to its point", r.get("applied") and fb and near(fb["min"][1], 25000, 2), err(r)[:500])

stl = OUT / "mcp051_cube.stl"
facets = []
v = [(0, 0, 0), (1000, 0, 0), (1000, 1000, 0), (0, 1000, 0), (0, 0, 1000), (1000, 0, 1000), (1000, 1000, 1000), (0, 1000, 1000)]
for a, b, c in [(0, 2, 1), (0, 3, 2), (4, 5, 6), (4, 6, 7), (0, 1, 5), (0, 5, 4), (1, 2, 6), (1, 6, 5), (2, 3, 7), (2, 7, 6), (3, 0, 4), (3, 4, 7)]:
    facets.append("facet normal 0 0 0\n outer loop\n" + "".join(f"  vertex {v[k][0]} {v[k][1]} {v[k][2]}\n" for k in (a, b, c)) + " endloop\nendfacet\n")
stl.write_text("solid cube\n" + "".join(facets) + "endsolid cube\n")
r = edit("STL cube through ShapeImporter, as a type at 2 points", [{"op": "directshape_create", "category": FAM, "name": "MCP 051 STL", "source": str(stl),
                                                                  "type_name": "MCP 051 STL type", "points": [[0, 30000, 0], [5000, 30000, 0]]}])
rr = res(r)
check("STL imported and placed (or ShapeImporter refused with the reason)",
      (r.get("applied") and rr.get("created") == 2 and (rr.get("geometryObjects") or 0) > 0) or "ShapeImporter" in err(r), err(r)[:800])
if rr.get("firstBox"):
    b = rr["firstBox"]
    print("STL first box size:", [round(b["max"][i] - b["min"][i], 1) for i in range(3)], "(1000 = file units read as mm)", flush=True)
r = edit("unknown extension (refused)", [{"op": "directshape_create", "category": FAM, "name": "x", "source": str(OUT / "mcp051_cube.txt")}])
check("bad file refused", not r.get("applied") and ("not found" in err(r) or "not a format" in err(r)), err(r)[:300])
r = edit("STL with scale 0.1", [{"op": "directshape_create", "category": FAM, "name": "MCP 051 STL scaled", "source": str(stl), "scale": 0.1, "points": [[0, 45000, 0]]}])
b = res(r).get("firstBox") or {}
check("scale applied to the file's geometry", r.get("applied") and b and near(b["max"][2] - b["min"][2], (rr.get("firstBox") and (rr["firstBox"]["max"][2] - rr["firstBox"]["min"][2]) or 0) * 0.1, 2)
      and near(b["min"][1], 45000, 2), err(r)[:600])
r = edit("scale with a mesh (refused)", [{"op": "directshape_create", "category": FAM, "name": "x", "mesh": tet, "scale": 2}])
check("scale only with source", not r.get("applied") and "goes with source" in err(r), err(r)[:300])
want = set(DS_IDS)
ds = call("get_elements", {"ids": sorted(want)}).get("elements") or []
check("DirectShapes readable with get_elements", len(want) >= 7 and {e.get("id") for e in ds} >= want, [len(want), len(ds)])
r = edit("dry run of a box family (nothing made)", [{"op": "adaptive_family_create", "name": "MCP 051 Dry", "points": sq, "connect": "closed", "form": "surface", "folder": OUTS}], dry=True)
check("dry run builds nothing", "dry run" in str(res(r).get("status")) and fam_type("MCP 051 Dry") is None, err(r)[:300])

print("\nSUMMARY:", "ALL CHECKS OK" if not FAILED else f"{len(FAILED)} NOT AS EXPECTED: {FAILED}", flush=True)
