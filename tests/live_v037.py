r"""Live test of 0.37.0 (phase 22 completion) in a scratch project made by model_new (closed discarding changes):
sweep, blend with a yes / no visibility parameter, a size table and a nested family; a wall-based opening family placed
in a wall (cuts it); a face-based plate on a slab top. Output tests\results\live_v037.txt.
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
RES = HERE / "results"
RES.mkdir(exist_ok=True)


def box(i):
    return read("get_element", {"id": i, "include_type": False}).get("box") or {}


def fam(title, spec):
    r = edit(title, [spec])
    res = first(r)
    out(title + " (result)", res, 3000)
    return res


def ok_built(res):
    return res.get("status") == "built, flexed, saved and loaded" and all(f.get("ok") for f in res.get("flex") or [])


# ------------------------------------------------------------------ sweep (level-based)
res = fam("family_create: sweep kerb along an L path", {"op": "family_create", "name": "MCP Kerb", "template": "Metric Generic Model",
          "solids": [{"kind": "sweep", "path": [[0, 0], [2000, 0], [2000, 1000]], "profile": [[0, 0], [150, 0], [150, 300], [0, 300]]}]})
sz = ((res.get("flex") or [{}])[0]).get("size") or [0, 0, 0]
check("sweep built: 300 high, about 2000 x 1000 in plan", ok_built(res) and near(sz[2], 300, 0.5) and sz[0] > 1900 and sz[1] > 900, json.dumps(res.get("flex")))

# ------------------------------------------------------------------ plate to nest
res = fam("family_create: small plate (to nest)", {"op": "family_create", "name": "MCP Cap Plate", "template": "Metric Generic Model",
          "solids": [{"profile": [[-200, -200], [200, -200], [200, 200], [-200, 200]], "from": 0, "to": 20}]})
check("cap plate built", ok_built(res), str(res.get("status")))

# ------------------------------------------------------------------ blend + visibility + size table + nested
csv = RES / "MCP Pedestal Sizes.csv"
csv.write_text(",B##length##millimeters,H##length##millimeters\nP1,600,800\nP2,700,900\n", encoding="utf-8")
res = fam("family_create: blend pedestal, a cap shown by a yes / no parameter, a size table, the plate nested on top", {"op": "family_create",
          "name": "MCP Pedestal", "template": "Metric Generic Model",
          "parameters": [{"name": "Show Cap", "type": "yes_no", "value": True, "group": "graphics"}],
          "solids": [{"kind": "blend", "profile": [[-300, -300], [300, -300], [300, 300], [-300, 300]],
                      "top_profile": [[-150, -150], [150, -150], [150, 150], [-150, 150]], "from": 0, "to": 800, "label": "pedestal"},
                     {"profile": [[-100, -100], [100, -100], [100, 100], [-100, 100]], "from": 800, "to": 900, "visible": "Show Cap", "label": "cap"}],
          "nested": [{"family": "MCP Cap Plate", "at": [0, 0, 900]}],
          "size_tables": [str(csv)],
          "types": [{"name": "With cap", "values": {"Show Cap": True}}, {"name": "No cap", "values": {"Show Cap": False}}]})
flex = {f["type"]: f for f in res.get("flex") or []}
check("blend pedestal built and flexed (both types)", ok_built(res) and set(flex) == {"With cap", "No cap"}, json.dumps(res.get("flex"))[:300])
check("blend: 600 wide at the base, 900 high with the cap", flex.get("With cap", {}).get("size") and near(flex["With cap"]["size"][0], 600, 0.5)
      and near(flex["With cap"]["size"][2], 900, 0.5), json.dumps(flex.get("With cap")))
check("size table imported (2 rows)", any(t.get("rows") == 2 for t in res.get("sizeTables") or []), json.dumps(res.get("sizeTables")))
check("plate nested", len(res.get("nested") or []) == 1, json.dumps(res.get("nested")))
try:
    out("family_inspect MCP Pedestal", read("family_inspect", {"family": "MCP Pedestal"}), 2500)
except Exception as exc:
    print("family_inspect:", exc, flush=True)

# ------------------------------------------------------------------ wall-based opening
wt = next((t for t in read("list_types", {"category": "walls"}).get("types", []) if t.get("family") == "Basic Wall"), None)
r = edit("a 3000 high wall", [{"op": "wall_create", "type": str(wt["id"]), "level": lv, "height": 3000, "walls": [{"start": [0, 10000], "end": [6000, 10000]}]}])
wall = (first(r).get("ids") or [None])[0]
res = fam("family_create: wall-based void (API cannot cut the template wall: reported)", {"op": "family_create", "name": "MCP Wall Void",
          "template": "Metric Generic Model wall based",
          "solids": [{"plane": "front", "void": True, "profile": [[-300, 0], [300, 0], [300, 600], [-300, 600]], "from": -1000, "to": 1000}]})
check("void in a wall-based family: the limit is reported with the 'openings' hint", ok_built(res) and any("openings" in x for x in (res.get("lockFailures") or [])),
      json.dumps({k: res.get(k) for k in ("status", "templateHostCuts", "lockFailures")}))
res = fam("family_create: wall-based opening (opening cut on the template wall)", {"op": "family_create", "name": "MCP Wall Opening",
          "template": "Metric Generic Model wall based",
          "openings": [{"profile": [[-300, 0], [300, 0], [300, 600], [-300, 600]]}]})
check("wall-based family built with an opening on its host", ok_built(res) and len(res.get("openings") or []) == 1, json.dumps({k: res.get(k) for k in ("status", "openings", "types", "lockFailures")}))
vol0 = (read("get_elements", {"ids": [wall], "params": ["Volume"]}).get("elements") or [{}])[0].get("params", {}).get("Volume")
fp = edit("family_place the opening in the wall at 1000 above the level", [{"op": "family_place", "category": "generic_models", "type": "MCP Wall Opening",
          "level": lv, "host": wall, "points": [[3000, 10000]], "offset": 1000}])
check("placed in the wall", first(fp).get("host") == wall and first(fp).get("created") == 1, json.dumps(first(fp)))
vol1 = (read("get_elements", {"ids": [wall], "params": ["Volume"]}).get("elements") or [{}])[0].get("params", {}).get("Volume")
print("wall volume", vol0, "->", vol1, flush=True)
check("wall volume reduced by the opening", vol0 is not None and vol1 is not None and str(vol1) != str(vol0), f"{vol0} -> {vol1}")
edit("wall-based family without a host (refused)", [{"op": "family_place", "category": "generic_models", "type": "MCP Wall Opening", "level": lv, "points": [[0, 0]]}],
     expect_error="hosted family")

# ------------------------------------------------------------------ face-based plate on a slab
ft = next((t for t in read("list_types", {"category": "floors"}).get("types", [])), None)
r = edit("slab", [{"op": "floor_create", "type": str(ft["id"]), "level": lv, "boundary": [[10000, 0], [14000, 0], [14000, 4000], [10000, 4000]]}])
slab = (first(r).get("ids") or [first(r).get("id")])[0]
res = fam("family_create: face-based plate", {"op": "family_create", "name": "MCP Face Plate", "template": "Metric Generic Model face based",
          "solids": [{"profile": [[-100, -100], [100, -100], [100, 100], [-100, 100]], "from": 0, "to": 20}]})
check("face-based family built", ok_built(res), str(res.get("status")))
fp = edit("family_place the face plate on the slab top", [{"op": "family_place", "category": "generic_models", "type": "MCP Face Plate", "level": lv,
          "host": slab, "points": [[12000, 2000]]}])
pid = (first(fp).get("ids") or [None])[0]
if pid:
    b = box(pid); sb = box(slab)
    check("face plate sits on the slab top", near(b["min"][2], sb["max"][2], 1) and near(b["max"][2] - b["min"][2], 20, 0.5), f"{b} slab {sb}")

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
check("scratch closed, nothing saved", cl.get("discardedChanges") is True, json.dumps(cl))
print("\nALL CHECKS AS EXPECTED" if not FAILED else "\nNOT AS EXPECTED: " + "; ".join(FAILED))
sys.exit(1 if FAILED else 0)
