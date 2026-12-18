r"""0.54.0 in Revit (2024 or 2027): phase 25 gap G18, the electrical analytical model, in a new scratch project
(model_new, never saved): voltage types and a distribution system, analytical nodes source -> bus -> load (and on 2027
a transformer), refusals, area-based load type, boundary lines and a load area, an area-based load fed from the bus,
connect / disconnect, power_distribution read back, dry run. Edit permission: Mohamed answers Revit's dialog; the test
waits up to 30 minutes. Output tests\results\live_v054.txt.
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



check("bridge 0.54 or later", tuple(int(x) for x in str(P.get("bridgeVersion") or "0.0").split(".")[:2]) >= (0, 54), P.get("bridgeVersion"))
new = call("model_new", {"activate": True})
doc = new["documentId"]
print("scratch:", new.get("title"), flush=True)
ensure_permission()


def node(rows, name):
    return next((n for n in rows or [] if n.get("name") == name), {})


r = edit("voltage types, distribution system, load classification", [
    {"op": "electrical_settings_add", "voltage_types": [{"name": "MCP 400", "volts": 400, "min": 380, "max": 420}, {"name": "MCP 230", "volts": 230, "min": 220, "max": 240}],
     "distribution_systems": [{"name": "MCP 400/230 3P4W", "phase": "three", "configuration": "wye", "wires": 4, "line_to_line": "MCP 400", "line_to_ground": "MCP 230"}]},
    {"op": "load_classification_set", "name": "MCP Power"}])
check("settings made", r.get("applied"), r.get("error"))
es = read("electrical_settings")
vt = next((v for v in es.get("voltageTypes") or [] if v.get("name") == "MCP 400"), {})
check("voltage type stored as 400 V (VoltageType values are volts)", abs((vt.get("volts") or 0) - 400) < 0.01 and abs((vt.get("min") or 0) - 380) < 0.01, err(vt))
DS = "MCP 400/230 3P4W"
if IS2027:
    nodes = [{"kind": "source", "name": "MCP SRC", "distribution_system": DS, "power_rating": 1000},
             {"kind": "bus", "name": "MCP MDB", "fed_by": "MCP SRC", "distribution_system": DS, "current_rating": 1600},
             {"kind": "load", "name": "MCP Chiller", "fed_by": "MCP MDB", "load": 50000, "power_factor": 0.85, "load_classification": "MCP Power", "phases": 3, "voltage": 400}]
else:
    nodes = [{"kind": "source", "name": "MCP SRC", "voltage": 400},
             {"kind": "bus", "name": "MCP MDB", "fed_by": "MCP SRC", "voltage": 400, "current_rating": 1600},
             {"kind": "load", "name": "MCP Chiller", "fed_by": "MCP MDB", "load": 50000, "power_factor": 0.85, "load_classification": "MCP Power", "voltage": 400}]
r = edit("power_node_create source -> bus -> load", [{"op": "power_node_create", "nodes": nodes}])
rows = res(r).get("nodes") or []
src, mdb, ch = node(rows, "MCP SRC"), node(rows, "MCP MDB"), node(rows, "MCP Chiller")
check("3 nodes made", r.get("applied") and len(rows) == 3, err(rows))
check("feed chain SRC -> MDB -> Chiller", mdb.get("fedBy") == ["MCP SRC"] and ch.get("fedBy") == ["MCP MDB"] and "MCP MDB" in (src.get("feeds") or []), err(rows))
check("load values kept (50000 VA, pf 0.85, class)", abs((ch.get("loadVA") or 0) - 50000) < 1 and abs((ch.get("powerFactor") or 0) - 0.85) < 0.001
      and ch.get("loadClassification") == "MCP Power", err(ch))
check("bus rating kept (1600 A)", abs((mdb.get("currentRating") or 0) - 1600) < 0.1, err(mdb))
if IS2027:
    check("2027: bus voltage from its distribution system is 400 V", abs((mdb.get("voltage") or 0) - 400) < 0.5, err(mdb))
    check("2027: distribution system and source rating kept", mdb.get("distributionSystem") == DS and abs((src.get("powerRatingKVA") or 0) - 1000) < 0.01, err({"src": src, "mdb": mdb}))
pd = read("power_distribution")
check("power_distribution: bus total load includes the chiller", (node(pd.get("nodes"), "MCP MDB").get("totalLoadVA") or 0) >= 49999, err(node(pd.get("nodes"), "MCP MDB")))
r = edit("same node name again (refused)", [{"op": "power_node_create", "nodes": [{"kind": "bus", "name": "MCP MDB"}]}])
check("duplicate name refused", not r.get("applied") and "exists" in err(r), r.get("error"))
r = edit("load fed from a load (refused by Revit)", [{"op": "power_node_create", "nodes": [{"kind": "load", "name": "MCP L2", "fed_by": "MCP Chiller", "load": 100}]}])
check("feeding from a load refused", not r.get("applied") and "cannot be fed" in err(r), r.get("error"))
r = edit("current_rating on a load (refused)", [{"op": "power_node_create", "nodes": [{"kind": "load", "name": "MCP L3", "current_rating": 10}]}])
check("parameter that does not apply refused", not r.get("applied") and "does not apply" in err(r), r.get("error"))
if IS2027:
    r = edit("transformer with secondary system, a panel bus under it", [{"op": "power_node_create", "nodes": [
        {"kind": "transformer", "name": "MCP TX", "fed_by": "MCP MDB", "distribution_system": DS, "secondary_distribution_system": DS, "power_rating": 250},
        {"kind": "bus", "name": "MCP SMDB", "fed_by": "MCP TX", "distribution_system": DS, "current_rating": 400}]}])
    tx = node(res(r).get("nodes"), "MCP TX")
    check("2027 transformer rating and secondary system kept", r.get("applied") and abs((tx.get("powerRatingKVA") or 0) - 250) < 0.01
          and tx.get("secondaryDistributionSystem") == DS, err(tx))
    r = edit("voltage on a 2027 bus (refused with the reason)", [{"op": "power_node_create", "nodes": [{"kind": "bus", "name": "MCP B9", "voltage": 400}]}])
    check("2027: bus voltage refused (comes from distribution system)", not r.get("applied") and "distribution_system" in err(r), r.get("error"))
else:
    r = edit("power_rating on 2024 (refused)", [{"op": "power_node_create", "nodes": [{"kind": "source", "name": "MCP S2", "power_rating": 100}]}])
    check("2024: 2027-only node values refused with the reason", not r.get("applied") and "2027" in err(r), r.get("error"))

r = edit("area_load_type_create MCP Office 25 VA/m2", [{"op": "area_load_type_create", "name": "MCP Office", "density": 25, "power_factor": 0.9, "load_classification": "MCP Power"}])
t = res(r).get("type") or {}
check("load type made with density, pf, class", r.get("applied") and abs((t.get("densityVAm2") or 0) - 25) < 0.01 and abs((t.get("powerFactor") or 0) - 0.9) < 0.001
      and t.get("loadClassification") == "MCP Power", err(t))
r = edit("same type again (refused)", [{"op": "area_load_type_create", "name": "MCP Office", "density": 25}])
check("existing type refused without if_exists", not r.get("applied") and "if_exists" in err(r), r.get("error"))
r = edit("update density to 30", [{"op": "area_load_type_create", "name": "MCP Office", "density": 30, "if_exists": "update"}])
check("density updated to 30", r.get("applied") and abs(((res(r).get("type") or {}).get("densityVAm2") or 0) - 30) < 0.01, err(res(r)))
r = edit("update power factor alone to 0.95", [{"op": "area_load_type_create", "name": "MCP Office", "power_factor": 0.95, "if_exists": "update"}])
t = res(r).get("type") or {}
check("power factor alone changed, density kept at 30", r.get("applied") and abs((t.get("powerFactor") or 0) - 0.95) < 0.001
      and abs((t.get("densityVAm2") or 0) - 30) < 0.01, err(t))

r = edit("boundary 20 x 10 m on Level 1 with load areas", [{"op": "area_load_boundary_create", "level": "Level 1",
                                                           "loops": [[[0, 0], [20000, 0], [20000, 10000], [0, 10000]]]}])
la = res(r).get("loadAreas") or []
check("4 boundary lines and a 200 m2 load area", r.get("applied") and len(res(r).get("lines") or []) == 4 and any(abs((a.get("areaM2") or 0) - 200) < 1 for a in la), err(res(r)))
r = edit("area_load_create MCP Office L1 fed by MCP MDB", [{"op": "area_load_create", "name": "MCP Office L1", "level": "Level 1", "type": "MCP Office", "fed_by": "MCP MDB", "voltage": 400}])
al = res(r).get("areaLoad") or {}
check("area-based load made on the load area, fed by MCP MDB", r.get("applied") and al.get("fedBy") == "MCP MDB" and al.get("type") == "MCP Office" and len(al.get("loadAreas") or []) == 1, err(al))
check("Revit computes about 200 m2 x 30 VA/m2 = 6000 VA", abs((al.get("loadVA") or 0) - 6000) < 60, err(al))
r = edit("no free load area left (refused)", [{"op": "area_load_create", "name": "MCP Office L1b", "level": "Level 1", "type": "MCP Office"}])
check("second load without a free load area refused", not r.get("applied") and "No free electrical load area" in err(r), r.get("error"))
r = edit("disconnect the area load", [{"op": "power_node_connect", "node": "MCP Office L1", "disconnect": True}])
check("area load disconnected", r.get("applied") and (res(r).get("areaLoad") or {}).get("fedBy") is None, err(res(r)))
r = edit("connect it again", [{"op": "power_node_connect", "node": "MCP Office L1", "fed_by": "MCP MDB"}])
check("area load fed again", r.get("applied") and (res(r).get("areaLoad") or {}).get("fedBy") == "MCP MDB", err(res(r)))
r = edit("disconnect the chiller from MCP MDB", [{"op": "power_node_connect", "node": "MCP Chiller", "disconnect_from": "MCP MDB"}])
check("node disconnected", r.get("applied") and (res(r).get("node") or {}).get("fedBy") == [], err(res(r)))
r = edit("connect the chiller again", [{"op": "power_node_connect", "node": "MCP Chiller", "fed_by": "MCP MDB"}])
check("node fed again", r.get("applied") and (res(r).get("node") or {}).get("fedBy") == ["MCP MDB"], err(res(r)))
r = edit("dry run of a node", [{"op": "power_node_create", "nodes": [{"kind": "bus", "name": "MCP DRY"}]}], dry=True)
pd = read("power_distribution")
out("power_distribution", pd, 4000)
check("dry run leaves no node", not node(pd.get("nodes"), "MCP DRY"), [n.get("name") for n in pd.get("nodes") or []])
check("read lists the area load, type and load area", len(pd.get("areaLoads") or []) == 1 and len(pd.get("areaLoadTypes") or []) >= 1 and len(pd.get("loadAreas") or []) >= 1,
      err({k: len(pd.get(k) or []) for k in ("areaLoads", "areaLoadTypes", "loadAreas")}))

print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("SUMMARY: ALL CHECKS OK" if not FAILED else "SUMMARY: NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
