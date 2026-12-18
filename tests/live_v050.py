r"""0.50.0 in Revit (2024 or 2027): phase 24 gaps G32, G33. The MCP provenance stamp (extensible storage written inside
each MCP edit: creator, last change, change count; dry runs leave none; elements not touched by the MCP have none), read
back by ids, by operation id and as a summary; on Revit 2027 embodied carbon assets on materials, the shared parameter
file and the extended properties read (refused with the reason on 2024). Everything runs in a new scratch project
(model_new) that is left open and never saved; files go to tests\results\v050_out. Output tests\results\live_v050.txt.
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


check("bridge 0.50.x", str(P.get("bridgeVersion")).startswith("0.50"), P.get("bridgeVersion"))
REV = str(P.get("revitVersion") or "")
IS2027 = REV.startswith("2027")
OUT = HERE / "results" / "v050_out"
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

levels = call("list_levels")["levels"]
old_level = levels[0]["id"]


def stamp(eid):
    r = call("provenance", {"ids": [eid]})
    return ((r.get("elements") or [{}])[0]).get("stamp")


# ---------------------------------------------------------------- G32 provenance
r = call("provenance")
out("provenance before any edit", r)
check("no stamps in a new model", r.get("stamped") == 0, r)
r = edit("level and grid", [{"op": "level_create", "elevation": 6000, "name": "MCP 050 L"},
                            {"op": "grid_create", "start": [0, 0], "end": [0, 8000], "name": "MCP-A"}])
op1 = r.get("operationId")
lvl, grid = res(r, 0).get("id"), res(r, 1).get("id")
check("edit applied with a provenance count", r.get("applied") and (r.get("provenance") or {}).get("stamped", 0) >= 2 and lvl and grid, err(r)[:600])
s_l, s_g = stamp(lvl), stamp(grid)
out("stamps after the first edit", {"level": s_l, "grid": s_g})
check("level stamped as created by the edit", s_l and s_l["created"]["operationId"] == op1 and s_l["created"]["operations"] == "level_create, grid_create"
      and s_l["changes"] == 0 and s_l["bridge"] == "0.50.0" and s_l["created"]["utc"], s_l)
check("grid stamped as created by the edit", s_g and s_g["created"]["operationId"] == op1, s_g)
r = edit("rename the grid", [{"op": "rename", "id": grid, "name": "MCP-B"}])
op2 = r.get("operationId")
s_g2 = stamp(grid)
check("grid change stamped, creator kept", r.get("applied") and s_g2 and s_g2["created"]["operationId"] == op1
      and s_g2["changed"]["operationId"] == op2 and s_g2["changes"] >= 1, s_g2)
check("level not changed by the rename", (stamp(lvl) or {}).get("changed", {}).get("operationId") == op1, stamp(lvl))
check("element the MCP never touched has no stamp", stamp(old_level) is None, stamp(old_level))
r = edit("dry run level (rolled back)", [{"op": "level_create", "elevation": 9000, "name": "MCP 050 DRY"}], dry=True)
summary = call("provenance")
out("provenance summary", summary)
ids_ops = [o.get("operationId") for o in summary.get("operations") or []]
check("summary lists both edits, newest first", op1 in ids_ops and op2 in ids_ops, ids_ops)
check("dry run left no stamp", not any(e.get("name") == "MCP 050 DRY" for e in (call("list_levels").get("levels") or [])), summary.get("stamped"))
by_op = call("provenance", {"operation_id": op1})
out("provenance of the first edit", by_op)
check("by operation id: the level and the grid", by_op.get("created", 0) >= 2 and lvl in [e["id"] for e in by_op.get("elements") or []], by_op)
r = edit("undo-free check: delete the grid", [{"op": "delete", "ids": [grid]}])
check("deleting a stamped element works", r.get("applied"), err(r)[:300])

# ---------------------------------------------------------------- G33 embodied carbon, shared parameter file (2027)
mats = call("list_materials", {"limit": 500}).get("materials") or []
names = [m.get("name") for m in mats]
conc = next((n for n in names if "concrete" in n.lower()), names[0])
steel = next((n for n in names if "steel" in n.lower() and n != conc), names[1])
print("materials:", conc, "|", steel, flush=True)
if IS2027:
    r = edit("coefficient given (refused: Revit 2027 API has no setter)", [{"op": "material_carbon_set", "materials": [conc], "coefficient": 250.5, "unit": "per_volume", "new_asset": "x"}])
    check("coefficient refused with the reason", not r.get("applied") and "does not let add-ins set a carbon coefficient" in err(r), err(r)[:400])
    r = edit("new empty asset on concrete, with source", [{"op": "material_carbon_set", "materials": [conc], "new_asset": "MCP 050 carbon", "source": "EPD-TEST-050"}])
    check("new asset made and assigned", r.get("applied") and res(r).get("asset") == "MCP 050 carbon" and res(r).get("created") is True
          and res(r).get("coefficient") is None and res(r).get("source") == "EPD-TEST-050", err(r)[:600] or res(r))
    r2 = call("material_carbon", {"materials": [conc]})
    out("material_carbon", r2)
    c = ((r2.get("materials") or [{}])[0]).get("carbon") or {}
    check("material_carbon reads it", c.get("asset") == "MCP 050 carbon" and c.get("source") == "EPD-TEST-050", c)
    r = edit("again without replace (refused)", [{"op": "material_carbon_set", "materials": [conc], "asset": "MCP 050 carbon"}])
    check("existing asset refused", not r.get("applied") and "already has a carbon asset" in err(r), err(r)[:300])
    r = edit("steel gets concrete's asset", [{"op": "material_carbon_set", "materials": [steel], "from_material": conc}])
    check("from_material shares the asset", r.get("applied") and res(r).get("asset") == "MCP 050 carbon", err(r)[:400])
    r2 = call("material_carbon", {"materials": [conc, steel]})
    ids = {((m.get("carbon") or {}).get("assetId")) for m in r2.get("materials") or []}
    check("both materials point at one asset", len(ids) == 1 and None not in ids, r2)
    r = edit("unknown asset (refused)", [{"op": "material_carbon_set", "materials": [steel], "asset": "No Such Asset", "if_exists": "replace"}])
    check("unknown asset refused with the list", not r.get("applied") and "MCP 050 carbon" in err(r), err(r)[:400])
    r = edit("two choices (refused)", [{"op": "material_carbon_set", "materials": [steel], "asset": "MCP 050 carbon", "remove": True}])
    check("exactly one choice", not r.get("applied") and "exactly one" in err(r), err(r)[:300])
    r = edit("remove from steel", [{"op": "material_carbon_set", "materials": [steel], "remove": True}])
    r2 = call("material_carbon", {"materials": [steel]})
    check("asset removed from steel", r.get("applied") and ((r2.get("materials") or [{}])[0]).get("carbon") is None, err(r)[:300] or r2)
    r = edit("shared parameter file", [{"op": "shared_parameter_file_write", "folder": str(OUT), "name": "mcp050_sp"}])
    pc = (r.get("postCommit") or [{}])[0]
    check("shared parameter file written", r.get("applied") and pc.get("status") == "completed" and (OUT / "mcp050_sp.txt").exists(), err(r)[:600])
    r = edit("same file again (refused)", [{"op": "shared_parameter_file_write", "folder": str(OUT), "name": "mcp050_sp"}])
    check("existing file refused", not r.get("applied"), err(r)[:300])
    r2 = call("extended_properties")
    out("extended_properties", r2)
    check("extended_properties answers", isinstance(r2.get("links"), list), r2)
    s_m = call("provenance", {"ids": [m.get("id") for m in mats if m.get("name") == conc]})
    check("material stamped by the carbon edit", (((s_m.get("elements") or [{}])[0]).get("stamp") or {}).get("changes", -1) >= 0, s_m)
else:
    r = edit("material_carbon_set on 2024 (refused)", [{"op": "material_carbon_set", "materials": [conc], "new_asset": "MCP 050 carbon"}])
    check("material_carbon_set needs 2027", not r.get("applied") and "2027" in err(r), err(r)[:300])
    r = edit("shared_parameter_file_write on 2024 (refused)", [{"op": "shared_parameter_file_write", "folder": str(OUT)}])
    check("shared_parameter_file_write needs 2027", not r.get("applied") and "2027" in err(r), err(r)[:300])
    for a in ("material_carbon", "extended_properties"):
        try:
            call(a)
            check(f"{a} needs 2027", False, "answered on 2024")
        except Exception as exc:
            check(f"{a} needs 2027", "2027" in str(exc), str(exc)[:300])

print("\nSUMMARY:", "ALL CHECKS OK" if not FAILED else f"{len(FAILED)} NOT AS EXPECTED: {FAILED}", flush=True)
print("The scratch project is left open and unsaved: close it without saving.", flush=True)
