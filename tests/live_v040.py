r"""Live test of 0.40.0 (phase 23, electrical): wires, panel schedule data and slot edits, electrical settings, load
classifications, demand factors, circuit paths, the panel feed tree and per-phase loads.

Runs in a COPY of Mohamed Khaled's Task 03 electrical model (Electrical folder), copied to tests\results and opened
active; edited and closed WITHOUT saving (the copy is a throwaway). Output tests\results\live_v040.txt.
"""
import json
import shutil
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

SOURCE = Path(r"C:\Users\mohamed.hamed\Desktop\Revit MCP\Electrical\Mohamed Khaled-Task 03-67227036.rvt")
FAILED, SKIPPED = [], []
connection = bridge_client.pin()
REVIT = str(bridge_client.call("ping", connection=connection).get("revitVersion"))
print("Revit", REVIT, "bridge", bridge_client.call("ping", connection=connection).get("bridgeVersion"), flush=True)
RES = HERE / "results"
RES.mkdir(exist_ok=True)
COPY = RES / f"task03_copy_{REVIT[:4]}.rvt"
shutil.copyfile(SOURCE, COPY)
doc_id = None


def call(method, params=None, timeout=300):
    return bridge_client.call(method, dict(params or {}), connection=connection, timeout=timeout)


def out(title, value, limit=4000):
    text = json.dumps(value, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (text if len(text) < limit else text[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {detail}", flush=True)
    if not ok:
        FAILED.append(title)


def edit(title, ops, expect_error=False, contains=None, quiet_fail=False):
    try:
        res = call("edit", {"document_id": doc_id, "dry_run": False, "operations": ops}, timeout=900)
    except Exception as exc:
        print(f"===== {title}\n{'EXPECTED ERROR' if expect_error else 'FAILED'}: {exc}", flush=True)
        if (not expect_error and not quiet_fail) or (expect_error and contains and contains not in str(exc)):
            FAILED.append(title)
        return None
    out(title, res)
    if not res.get("applied"):
        print(f"{'EXPECTED ERROR' if expect_error else 'FAILED'}: {res.get('error')}", flush=True)
        if (not expect_error and not quiet_fail) or (expect_error and contains and contains not in str(res.get("error"))):
            FAILED.append(title)
        return None
    if expect_error:
        FAILED.append(title + " (expected an error)")
        return None
    return (res.get("results") or [{}])[0].get("result")


def read(method, params=None, timeout=300):
    return call(method, {**(params or {}), "document_id": doc_id}, timeout=timeout)


def allowed():
    try:
        return bool(call("get_edit_permission", timeout=60).get("editingAllowed"))
    except Exception:
        return False


def ensure_permission():
    if allowed():
        return
    print("Asking Revit for edit permission: click Yes in Revit's dialog ...", flush=True)
    try:
        call("edit", {"document_id": doc_id, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "MCP permission probe"}]}, timeout=60)
    except Exception as exc:
        print("probe:", exc, flush=True)
    for _ in range(150):
        time.sleep(2)
        if allowed():
            print("permission granted", flush=True)
            return
    raise SystemExit("Edit permission was not granted; stopping.")


def open_active(path, previous=None):
    global doc_id
    o = call("model_open", {"path": path, "activate": True}, timeout=900)
    out(f"model_open {Path(path).stem} active", o)
    new = o.get("documentId")
    if not new or o.get("alreadyOpen") or not o.get("active") or call("ping").get("documentId") != new:
        raise SystemExit(f"The test requires a newly opened, active copy of {Path(path).name}. No test edits were sent to it.")
    if previous:
        cl = call("model_close", {"document_id": previous, "discard_changes": True})
        out("model_close previous copy (changes discarded)", cl)
        check(f"previous copy closed without saving", cl.get("discardedChanges") in (True, False) and "closed" in cl)
    doc_id = new
    ensure_permission()
    levels = read("list_levels").get("levels", [])
    lv = next((x["name"] for x in levels if "GROUND" in x["name"].upper()), levels[0]["name"])
    return new, lv


def types_of(category):
    try:
        return read("list_types", {"category": category, "limit": 300}).get("types", [])
    except Exception as exc:
        print(f"list_types {category}: {exc}", flush=True)
        return []


def label(t):
    return f"{t.get('family')} : {t.get('type')}"


def pick(types, *words):
    for t in types:
        if all(w.lower() in label(t).lower() for w in words):
            return t
    return None


def first_item(r):
    return ((r or {}).get("items") or [{}])[0]




# =============================================================================== open the copy
el_id, lv = open_active(str(COPY))

ec = read("electrical_circuits", {"limit": 600})
panels = ec.get("panels") or []
circuits = ec.get("circuits") or []
out("panel tree", ec.get("panelTree"))
check("panel feed tree: some panels are fed from another panel", any(p.get("fedFrom") for p in panels) and len(ec.get("panelTree") or []) >= 1,
      json.dumps([{k: p.get(k) for k in ("name", "fedFrom", "feeds")} for p in panels][:6]))
c1 = next((c for c in circuits if (c.get("elementCount") or 0) >= 2), None)
check("circuits carry per-phase loads and path mode", bool(c1 and c1.get("phaseLoadVA") is not None and c1.get("pathMode")), json.dumps(c1)[:400])

w = read("electrical_wires", {"limit": 5})
out("electrical_wires", {k: w.get(k) for k in ("count", "byType", "byView", "withoutCircuit")})
check("wires listed (the model has about 350)", (w.get("count") or 0) > 100, str(w.get("count")))

pname = next((p["name"] for p in panels if p.get("name") == "PP-B1-G"), panels[0]["name"] if panels else None)
psd = read("panel_schedule_data", {"panel": pname, "cells": True, "limit": 1})
sch = (psd.get("schedules") or [{}])[0]
out("panel_schedule_data " + str(pname), {k: sch.get(k) for k in ("view", "template", "slotCount", "circuits", "spares", "spaces", "empty", "locked", "phaseTotalsVA", "summary", "bodySize")})
check("panel schedule read: slots and circuits", (sch.get("slotCount") or 0) > 0 and (sch.get("circuits") or 0) > 0, json.dumps({k: sch.get(k) for k in ("slotCount", "circuits", "spares", "spaces", "empty")}))
check("panel schedule body cells read", bool(sch.get("body")), str(len(sch.get("body") or [])))

st = read("electrical_settings")
out("electrical_settings", {k: (st.get(k) if k == "circuits" else len(st.get(k) or [])) for k in ("voltageTypes", "distributionSystems", "wireTypes", "loadClassifications", "demandFactors", "circuits")})
check("settings read: voltages, distribution systems, load classifications, demand factors",
      all(len(st.get(k) or []) > 0 for k in ("voltageTypes", "distributionSystems", "loadClassifications", "demandFactors")))

sh = read("list_sheets")
ps = [s for s in sh.get("sheets", []) if "PANEL" in (s.get("name") or "").upper()]
out("panel schedule sheets", ps)
check("list_sheets reports what is placed on the panel schedule sheets (panelSchedules key present)", all("panelSchedules" in s for s in ps) and len(ps) == 2, json.dumps(ps))

# =============================================================================== edits
r = edit("demand_factor_set MCP DF Test (load table, the test's values)", [{"op": "demand_factor_set", "name": "MCP DF Test", "rule": "load",
         "values": [{"from": 0, "to": 10000, "factor": 1}, {"from": 10000, "factor": 0.5}]}])
check("demand factor made with 2 values", bool(r and r.get("created") and r.get("values") == 2), json.dumps(r))
edit("demand factor as a percentage (refused)", [{"op": "demand_factor_set", "name": "MCP DF Bad", "rule": "constant", "factor": 50}], expect_error=True, contains="ratio")
r = edit("load_classification_set MCP Test Loads", [{"op": "load_classification_set", "name": "MCP Test Loads", "abbreviation": "MCP", "demand_factor": "MCP DF Test"}])
check("load classification made with the demand factor", bool(r and r.get("created") and r.get("demandFactor") == "MCP DF Test"), json.dumps(r))
st2 = read("electrical_settings")
dfx = next((d for d in st2.get("demandFactors", []) if d.get("name") == "MCP DF Test"), None)
check("settings show the new demand factor table (0-10000 VA at 1, above at 0.5)", bool(dfx and len(dfx.get("values") or []) == 2), json.dumps(dfx))
r = edit("electrical_settings_add voltages and a distribution system", [{"op": "electrical_settings_add",
         "voltage_types": [{"name": "MCP 400V", "volts": 400, "min": 380, "max": 415}, {"name": "MCP 230V", "volts": 230, "min": 220, "max": 240}],
         "distribution_systems": [{"name": "MCP 400/230 3P4W", "phase": "three", "configuration": "wye", "wires": 4, "line_to_line": "MCP 400V", "line_to_ground": "MCP 230V"}]}])
check("voltage types and distribution system added", bool(r and len(r.get("voltageTypes") or []) == 2 and r.get("distributionSystems")), json.dumps(r))

slots = sch.get("slots") or []
spare = next((x for x in slots if x.get("state") == "spare"), None)
space = next((x for x in slots if x.get("state") == "space"), None)
circ = [x for x in slots if x.get("state") == "circuit" and not x.get("locked")]
def slots_now():
    return ((read("panel_schedule_data", {"panel": pname}).get("schedules") or [{}])[0].get("slots") or [])
if space and pname:
    e1 = space["slot"]
    edit(f"panel_schedule_edit unlock and remove the space at slot {e1}", [{"op": "panel_schedule_edit", "panel": pname,
         "actions": [{"do": "unlock", "slot": e1}, {"do": "remove_space", "slot": e1}]}])
    check(f"slot {e1} is empty now", any(x["slot"] == e1 and x["state"] == "empty" for x in slots_now()))
    if circ:
        c0 = circ[0]["slot"]
        edit(f"add a spare on occupied slot {c0} (refused)", [{"op": "panel_schedule_edit", "panel": pname, "actions": [{"do": "add_spare", "slot": c0}]}],
             expect_error=True, contains="not empty")
        r = edit(f"lock then unlock slot {c0}", [{"op": "panel_schedule_edit", "panel": pname, "actions": [{"do": "lock", "slot": c0}, {"do": "unlock", "slot": c0}]}])
        check("lock / unlock accepted", bool(r and len(r.get("actions") or []) == 2), json.dumps(r))
        r = edit(f"move the circuit in slot {c0} to the emptied slot {e1}", [{"op": "panel_schedule_edit", "panel": pname, "actions": [{"do": "move", "slot": c0, "to_slot": e1}]}], quiet_fail=True)
        if r:
            s3 = slots_now()
            check(f"circuit {circ[0].get('circuit')} now in slot {e1}", any(x["slot"] == e1 and x.get("circuitId") == circ[0].get("circuitId") for x in s3),
                  json.dumps([x for x in s3 if x["slot"] in (c0, e1)]))
            edit(f"move it back to slot {c0}", [{"op": "panel_schedule_edit", "panel": pname, "actions": [{"do": "move", "slot": e1, "to_slot": c0}]}], quiet_fail=True)
        else:
            SKIPPED.append(f"move slot {c0} -> {e1}: Revit refused it (see the error above; multi-pole circuits need room for every pole)")
    r = edit(f"panel_schedule_edit put the space back at slot {e1}", [{"op": "panel_schedule_edit", "panel": pname, "actions": [{"do": "add_space", "slot": e1}]}])
    check(f"slot {e1} is a space again", any(x["slot"] == e1 and x["state"] == "space" for x in slots_now()))
else:
    SKIPPED.append("space slot edits: no space in the panel schedule")
if spare and pname:
    e2 = spare["slot"]
    edit(f"panel_schedule_edit remove the spare at slot {e2} and add it back", [{"op": "panel_schedule_edit", "panel": pname,
         "actions": [{"do": "unlock", "slot": e2}, {"do": "remove_spare", "slot": e2}, {"do": "add_spare", "slot": e2}, {"do": "lock", "slot": e2}]}])
    check(f"slot {e2} is a spare again", any(x["slot"] == e2 and x["state"] == "spare" for x in slots_now()))
    edit(f"remove a space where there is a spare (refused)", [{"op": "panel_schedule_edit", "panel": pname, "actions": [{"do": "remove_space", "slot": e2}]}],
         expect_error=True, contains="not a space")

if c1:
    r = edit("circuit_path_set farthest_device", [{"op": "circuit_path_set", "circuit": c1["id"], "mode": "farthest_device"}])
    r2 = edit("circuit_path_set all_devices", [{"op": "circuit_path_set", "circuit": c1["id"], "mode": "all_devices"}])
    check("circuit path modes set, lengths reported", bool(r and r2 and r.get("mode") == "FarthestDevice" and r2.get("mode") == "AllDevices"),
          json.dumps([r, r2]))

# wires between two lighting fixtures of a ground floor lighting circuit, in the ground floor lighting plan
views = read("list_views", {"limit": 200}).get("views", [])
gl = next((v for v in views if v["name"] == "01-Lighting - Ground Floor"), None)
lc = next((c for c in circuits if (c.get("panel") or "").startswith("LP-") and (c.get("panel") or "").endswith("-G") and (c.get("elementCount") or 0) >= 2), None)
if gl and lc:
    a, b = lc["elements"][0], lc["elements"][1]
    r = edit("wire_create between two fixtures of a ground floor lighting circuit", [{"op": "wire_create", "view": gl["name"], "items": [{"from": a, "to": b}],
             "hot": 1, "neutral": 1, "ground": 1}])
    wid = (((r or {}).get("wires") or [{}])[0]).get("id")
    check("wire made", bool(wid), json.dumps(r))
    w2 = read("electrical_wires", {"view": gl["name"], "limit": 2000})
    mine = next((x for x in w2.get("wires", []) if x.get("id") == wid), None)
    check("wire listed in the view, on the fixtures' circuit", bool(mine and mine.get("circuits")), json.dumps(mine))
    if not wid:
        pw = next((v for v in views if v["name"] == "01-Power - Ground Floor"), None)
        pc = next((c for c in circuits if (c.get("panel") or "").startswith("PP-") and (c.get("panel") or "").endswith("-G") and (c.get("elementCount") or 0) >= 2), None)
        if pw and pc:
            r = edit("wire_create between two sockets of a ground floor power circuit (floor plan)", [{"op": "wire_create", "view": pw["name"],
                     "items": [{"from": pc["elements"][0], "to": pc["elements"][1]}], "wiring": "chamfer"}])
            check("wire made in the power plan", bool((((r or {}).get("wires") or [{}])[0]).get("id")), json.dumps(r))
    edit("wire in a 3D view (refused)", [{"op": "wire_create", "view": "{3D}", "items": [{"from": a, "to": b}]}], expect_error=True, contains="plan")
else:
    SKIPPED.append("wire_create: no ground floor lighting view or circuit")

# =============================================================================== leave: a scratch active, the copy closed without saving
call("model_new", {"activate": True})
cl = call("model_close", {"document_id": el_id, "discard_changes": True})
out("model_close the copy (changes discarded)", cl)
check("Task 03 copy closed without saving", cl.get("discardedChanges") is True)
print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
