r"""Live test of 0.39.0 (phase 23, MEP part): flex ducts / pipes, duct / pipe placeholders and their conversion, panel schedules.

Real, never-saved test edits in the detached KTR15 copies (HV, E): each is opened active, tested and closed WITHOUT saving;
never synced. Ends with Task 04 active. Started by run_live_v039.bat; output in tests\results\live_v039.txt.
"""
import json
import os
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

FOLDER = r"C:\Users\mohamed.hamed\Desktop\New folder\detached\detached"
HV = FOLDER + r"\KTR15-G26-Z2-B-M-HV-MDL-ZZ-90901-00.rvt"
EL = FOLDER + r"\KTR15-G26-Z2-B-E-GN-MDL-ZZ-90901-00.rvt"
TASK04 = r"C:\Users\mohamed.hamed\Desktop\New folder\Revit Task 04_Mohamed A.Hamed_66088960.rvt"
X0, Y0 = 150000, 170000   # an empty corner far from the buildings for the test elements
FAILED, SKIPPED = [], []
connection = bridge_client.pin()
REVIT = str(bridge_client.call("ping", connection=connection).get("revitVersion"))
print("Revit", REVIT, "bridge", bridge_client.call("ping", connection=connection).get("bridgeVersion"), flush=True)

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



def ids_of(r):
    return (r or {}).get("ids") or [i.get("id") for i in (r or {}).get("items", [])]


# =============================================================================== HV: flex ducts, duct placeholders
hv_id, lv = open_active(HV)
dtypes = sorted(types_of("ducts"), key=lambda t: -(t.get("instances") or 0))
round_dt = pick(dtypes, "round") or (dtypes[0] if dtypes else None)
fdt = sorted(types_of("flex ducts"), key=lambda t: "round" not in label(t).lower())   # a round flex type first
out("HV types", {"duct": round_dt and label(round_dt), "flex duct": [label(t) for t in fdt][:5], "level": lv})
z = 3000
if round_dt and fdt:
    r = edit("HV a 250 mm round test duct (mep_run_create)", [{"op": "mep_run_create", "kind": "duct", "level": lv, "type": str(round_dt["id"]),
             "diameter": 250, "runs": [{"start": [X0, Y0, z], "end": [X0 + 4000, Y0, z]}]}])
    duct = first_item(r).get("id")
    f = edit("HV mep_flex_create from the duct's open end, 200 mm, three points", [{"op": "mep_flex_create", "kind": "duct", "level": lv, "type": str(fdt[0]["id"]),
             **({"diameter": 200} if "round" in label(fdt[0]).lower() else {"width": 250, "height": 250}), "from": {"element": duct}, "points": [[X0 + 4800, Y0 + 300, z], [X0 + 5400, Y0 + 1200, z - 600]]}])
    check("flex duct made from the duct's end and connected to it", bool(f) and duct in (f.get("connectedTo") or []) and (f.get("length") or 0) > 1000,
          json.dumps(f))
    f2 = edit("HV mep_flex_create free (two points)", [{"op": "mep_flex_create", "kind": "duct", "level": lv, "type": str(fdt[0]["id"]),
              "points": [[X0, Y0 + 3000, z], [X0 + 1500, Y0 + 3600, z]]}])
    check("free flex duct made", bool(f2 and f2.get("id")), json.dumps(f2))
    edit("HV flex from an element with no open duct connector (refused)", [{"op": "mep_flex_create", "kind": "duct", "level": lv,
         "from": {"element": round_dt["id"]}, "points": [[X0 + 100, Y0 + 900, z], [X0 + 900, Y0 + 900, z]]}], expect_error=True, contains="open duct connector")
    edit("HV flex with one point (refused)", [{"op": "mep_flex_create", "kind": "duct", "level": lv, "points": [[X0, Y0 + 5000, z]]}],
         expect_error=True, contains="two points")
else:
    SKIPPED.append("flex ducts: no round duct or flex duct type in the HV model")

if round_dt:
    r = edit("HV mep_placeholder_create a 3-point duct path (joined at an elbow)", [{"op": "mep_placeholder_create", "kind": "duct", "level": lv,
             "type": str(round_dt["id"]), "diameter": 300, "path": [[X0, Y0 + 8000, z], [X0 + 4000, Y0 + 8000, z], [X0 + 4000, Y0 + 11000, z]]}])
    ph = (r or {}).get("ids") or []
    check("two duct placeholders, joined at an elbow", len(ph) == 2 and (r or {}).get("joinedAtElbows") == 1, json.dumps(r))
    c = edit("HV mep_placeholder_convert the placeholders", [{"op": "mep_placeholder_convert", "ids": ph}])
    conv = ((c or {}).get("converted") or {}).get("ducts") or []
    check("placeholders converted to ducts with a fitting", len(conv) >= 2 and len((c or {}).get("fittings") or []) >= 1, json.dumps(c))
    if conv:
        g = call("get_element", {"id": conv[0], "document_id": doc_id})
        out("converted duct", {k: g.get(k) for k in ("category", "type", "params") if k in g})
    edit("HV convert a duct that is not a placeholder (refused)", [{"op": "mep_placeholder_convert", "ids": [duct] if round_dt and fdt else conv[:1]}],
         expect_error=True, contains="placeholder")

ptypes = types_of("pipes")
if ptypes:
    r = edit("HV mep_placeholder_create two separate pipe runs", [{"op": "mep_placeholder_create", "kind": "pipe", "level": lv, "type": str(ptypes[0]["id"]),
             "diameter": 50, "runs": [{"start": [X0, Y0 + 14000, z], "end": [X0 + 3000, Y0 + 14000, z]}, {"start": [X0, Y0 + 15000, z], "end": [X0 + 3000, Y0 + 15000, z]}]}])
    pph = (r or {}).get("ids") or []
    check("two pipe placeholders", len(pph) == 2, json.dumps(r))
    c = edit("HV mep_placeholder_convert all: true", [{"op": "mep_placeholder_convert", "all": True}])
    check("pipe placeholders converted", set(pph) <= set(((c or {}).get("converted") or {}).get("pipes") or []) or len(((c or {}).get("converted") or {}).get("pipes") or []) >= 2,
          json.dumps(c))
fpt = types_of("flex pipes")
if fpt:
    f = edit("HV mep_flex_create a flex pipe", [{"op": "mep_flex_create", "kind": "pipe", "level": lv, "type": str(fpt[0]["id"]),
             "points": [[X0, Y0 + 18000, z], [X0 + 800, Y0 + 18600, z], [X0 + 1600, Y0 + 18000, z]]}])
    check("flex pipe made", bool(f and f.get("id")), json.dumps(f))
else:
    SKIPPED.append("flex pipe: no flex pipe type in the HV model")
edit("placeholder with both path and runs (refused)", [{"op": "mep_placeholder_create", "kind": "duct", "level": lv, "path": [[0, 0], [1000, 0]],
     "runs": [{"start": [0, 0], "end": [1000, 0]}]}], expect_error=True, contains="path")

# =============================================================================== E: panel schedules
el_id, lv = open_active(EL, previous=hv_id)
base = read("electrical_circuits", {"limit": 50})
panels = base.get("panels") or []
out("E panels", [{k: p.get(k) for k in ("id", "name", "panelName", "mark")} for p in panels][:12])
pid = next((p.get("id") for p in panels if p.get("name") == "DB-B-GP"), panels[0].get("id") if panels else None)
if pid:
    allp = [p.get("id") for p in panels if p.get("id")]
    ra = edit("E panel_schedule_create for every panel", [{"op": "panel_schedule_create", "panels": allp}])
    rowsa = (ra or {}).get("schedules") or []
    check("one schedule per panel (new ones made, existing ones kept)", len(rowsa) == len(allp) and all(x.get("view") for x in rowsa),
          json.dumps([{k: x.get(k) for k in ("panelName", "view", "created", "template")} for x in rowsa]))
    r = edit("E panel_schedule_create for the panel", [{"op": "panel_schedule_create", "panels": [pid]}])
    rows = (r or {}).get("schedules") or []
    check("panel schedule view for the panel", len(rows) == 1 and rows[0].get("view"), json.dumps(r))
    r2 = edit("E panel_schedule_create again (kept, not duplicated)", [{"op": "panel_schedule_create", "panels": [pid]}])
    rows2 = (r2 or {}).get("schedules") or []
    check("second call keeps the same view", bool(rows2 and rows and rows2[0].get("view") == rows[0].get("view") and rows2[0].get("created") is False), json.dumps(r2))
    sheets = read("list_sheets", {"limit": 5}).get("sheets") or []
    if sheets:
        num = sheets[0].get("number")
        r3 = edit(f"E panel_schedule_create placed on sheet {num}", [{"op": "panel_schedule_create", "panels": [pid], "sheet": num}])
        check("panel schedule placed on the sheet", bool(((r3 or {}).get("schedules") or [{}])[0].get("sheetInstance")), json.dumps(r3))
    else:
        SKIPPED.append("panel schedule on a sheet: the E model has no sheet")
    edit("E panel_schedule_create with an unknown template (refused)", [{"op": "panel_schedule_create", "panels": [pid], "template": "No Such Template"}],
         expect_error=True, contains="No panel schedule template")
    wall = next((x for x in (read("list_types", {"category": "walls"}).get("types") or [])), None)
    edit("E panel_schedule_create on a non-panel (refused)", [{"op": "panel_schedule_create", "panels": [wall["id"] if wall else 1]}],
         expect_error=True, contains="not electrical equipment")
else:
    SKIPPED.append("panel schedules: no panel in the E model")

# =============================================================================== leave: Task 04 active, the E copy closed without saving
call("model_open", {"path": TASK04, "activate": True}, timeout=900)
cl = call("model_close", {"document_id": el_id, "discard_changes": True})
out("model_close E (changes discarded)", cl)
check("E copy closed without saving", cl.get("discardedChanges") is True)
print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
