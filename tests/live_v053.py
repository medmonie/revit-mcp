r"""0.53.0 in Revit (2024 or 2027): phase 25 gaps G16, G17.

Part 1, a new scratch project (model_new, never saved): circuit naming schemes (create from parts, read back, refusals,
update, project default) and, on Revit 2027, cable standards (conductor materials, insulation, temperature ratings,
conductor sizes, cable sizes, cable types; read back; if_exists; refusals). On Revit 2024 the 2027-only actions must
be refused with the reason.

Part 2, a COPY of the Task 03 electrical model (copied to tests\results, closed WITHOUT saving): a naming scheme on a
real panel, and on Revit 2027 cable type / size on real circuits (a size the type may not use is refused).

Edit permission: Mohamed answers Revit's dialog himself; the test waits up to 30 minutes for it.
Output tests\results\live_v053.txt.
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


check("bridge 0.53.x", str(P.get("bridgeVersion")).startswith("0.53"), P.get("bridgeVersion"))

# =============================================================================== part 1: scratch project
new = call("model_new", {"activate": True})
doc = new["documentId"]
scratch = doc
print("scratch:", new.get("title"), flush=True)
ensure_permission()

ns = read("circuit_naming_schemes", {"parameters": True})
out("circuit_naming_schemes (parameters)", {k: ns.get(k) for k in ("defaultScheme", "schemes")} | {"parameters": (ns.get("parameters") or [])[:40]})
names = {(x.get("name") or "").lower(): x for x in ns.get("parameters") or []}
check("naming parameters listed (Panel and Circuit Naming Index among them)",
      any("panel" in n for n in names) and "circuit naming index" in names, list(names)[:30])
panel_p = next((x["name"] for n, x in names.items() if n in ("panel", "panel name")), None)
num_p = next((x["name"] for n, x in names.items() if n == "circuit naming index"), None)
load_p = next((x["name"] for n, x in names.items() if n == "load name"), None)
print("parts:", panel_p, num_p, load_p, flush=True)

parts = [{"parameter": panel_p, "separator": "-"}, {"parameter": num_p, "prefix": "C"}]
r = edit("circuit_naming_scheme_set create MCP 053 Panel-Cn", [{"op": "circuit_naming_scheme_set", "name": "MCP 053 Panel-Cn", "parts": parts}])
sch = res(r).get("scheme") or {}
check("scheme created with 2 parts, prefix and separator kept",
      r.get("applied") and len(sch.get("parts") or []) == 2 and (sch["parts"][1].get("prefix") == "C") and sch["parts"][0].get("separator") == "-", err(sch))
r = edit("same name again (refused)", [{"op": "circuit_naming_scheme_set", "name": "MCP 053 Panel-Cn", "parts": parts}])
check("existing name refused without if_exists", not r.get("applied") and "if_exists" in err(r), r.get("error"))
r = edit("unknown parameter (refused with the list)", [{"op": "circuit_naming_scheme_set", "name": "MCP 053 Bad", "parts": [{"parameter": "No Such Parameter"}]}])
check("unknown parameter refused with the available names", not r.get("applied") and "Parameters:" in err(r), str(r.get("error"))[:300])
r = edit("Circuit Number in its own scheme (refused, named)", [{"op": "circuit_naming_scheme_set", "name": "MCP 053 Circular", "parts": [{"parameter": "Circuit Number"}]}])
check("a part Revit rejects is refused and named", not r.get("applied") and "Circuit Number" in err(r), r.get("error"))
r = edit("no parts for a new scheme (refused)", [{"op": "circuit_naming_scheme_set", "name": "MCP 053 Empty"}])
check("new scheme without parts refused", not r.get("applied"), r.get("error"))
upd = [{"parameter": panel_p, "separator": "/"}, {"parameter": num_p}] + ([{"parameter": load_p, "prefix": " "}] if load_p else [])
r = edit("if_exists update: 3 parts, make default", [{"op": "circuit_naming_scheme_set", "name": "MCP 053 Panel-Cn", "parts": upd,
                                                       "if_exists": "update", "make_default": True}])
sch = res(r).get("scheme") or {}
check("scheme updated and made the project default", r.get("applied") and res(r).get("action") == "updated"
      and len(sch.get("parts") or []) == len(upd) and sch.get("isDefault") is True, err(sch))
r = edit("if_exists skip", [{"op": "circuit_naming_scheme_set", "name": "MCP 053 Panel-Cn", "if_exists": "skip"}])
check("skip leaves it", r.get("applied") and res(r).get("action") == "skipped", err(res(r)))
ns = read("circuit_naming_schemes")
check("read back: default is MCP 053 Panel-Cn", ns.get("defaultScheme") == "MCP 053 Panel-Cn"
      and any(s.get("name") == "MCP 053 Panel-Cn" for s in ns.get("schemes") or []), ns.get("defaultScheme"))
es = read("electrical_settings")
check("electrical_settings shows the default scheme", ((es.get("circuits") or {}).get("namingScheme")) == "MCP 053 Panel-Cn", (es.get("circuits") or {}).get("namingScheme"))

STD = {"op": "cable_standards_create",
       "conductor_materials": ["MCP Cu"], "insulation_materials": ["MCP XLPE"], "temperature_ratings": ["MCP 90C"],
       "conductor_sizes": [{"name": "MCP 2.5", "diameter": 1.78}, {"name": "MCP 4", "diameter": 2.26}, {"name": "MCP 6", "diameter": 2.76}],
       "cable_sizes": [{"name": "MCP 3x2.5+E2.5", "hot_size": "MCP 2.5", "hot_count": 2, "neutral_size": "MCP 2.5", "neutral_count": 1,
                        "ground_size": "MCP 2.5", "ground_count": 1, "comments": "office standard row 1"},
                       {"name": "MCP 3x4+E4", "hot_size": "MCP 4", "hot_count": 2, "neutral_size": "MCP 4", "neutral_count": 1,
                        "ground_size": "MCP 4", "ground_count": 1},
                       {"name": "MCP 3x6+E6", "hot_size": "MCP 6", "hot_count": 2, "neutral_size": "MCP 6", "neutral_count": 1,
                        "ground_size": "MCP 6", "ground_count": 1}],
       "cable_types": [{"name": "MCP XLPE Cu", "conductor_material": "MCP Cu", "insulation": "MCP XLPE", "temperature_rating": "MCP 90C",
                        "core": "multi", "sizes": ["MCP 3x2.5+E2.5", "MCP 3x4+E4"]}]}
if IS2027:
    r = edit("cable_standards_create (office standard)", [STD])
    st = res(r).get("standards") or {}
    ct = next((t for t in st.get("cableTypes") or [] if t.get("name") == "MCP XLPE Cu"), {})
    cs = next((s for s in st.get("cableSizes") or [] if s.get("name") == "MCP 3x2.5+E2.5"), {})
    cz = next((s for s in st.get("conductorSizes") or [] if s.get("name") == "MCP 4"), {})
    check("all made (3 lists, 3 conductor sizes, 3 cable sizes, 1 type)", r.get("applied") and len(res(r).get("results") or []) == 10, err(res(r).get("results")))
    check("conductor size diameter kept (2.26 mm)", abs((cz.get("diameterMm") or 0) - 2.26) < 0.01, err(cz))
    check("cable size conductors and counts kept", cs.get("hot") == "MCP 2.5" and cs.get("hotCount") == 2 and cs.get("neutralCount") == 1
          and cs.get("groundCount") == 1 and cs.get("comments") == "office standard row 1", err(cs))
    check("cable type materials, rating, core, 2 usable sizes", ct.get("conductorMaterial") == "MCP Cu" and ct.get("insulation") == "MCP XLPE"
          and ct.get("temperatureRating") == "MCP 90C" and ct.get("core") == "MultiCore"
          and sorted(ct.get("sizes") or []) == ["MCP 3x2.5+E2.5", "MCP 3x4+E4"], err(ct))
    r = edit("same standards again (refused)", [STD])
    check("existing names refused without if_exists", not r.get("applied") and "if_exists" in err(r), r.get("error"))
    r = edit("if_exists update: conductor 4 diameter 2.3, type sizes all three, single core",
             [{"op": "cable_standards_create", "if_exists": "update", "conductor_sizes": [{"name": "MCP 4", "diameter": 2.3}],
               "cable_types": [{"name": "MCP XLPE Cu", "core": "single", "sizes": ["MCP 3x2.5+E2.5", "MCP 3x4+E4", "MCP 3x6+E6"]}]}])
    st = read("cable_standards")
    ct = next((t for t in st.get("cableTypes") or [] if t.get("name") == "MCP XLPE Cu"), {})
    cz = next((s for s in st.get("conductorSizes") or [] if s.get("name") == "MCP 4"), {})
    check("update applied and read back", r.get("applied") and abs((cz.get("diameterMm") or 0) - 2.3) < 0.01 and ct.get("core") == "SingleCore"
          and len(ct.get("sizes") or []) == 3, err({"ct": ct, "cz": cz}))
    r = edit("cable size with an unknown conductor size (refused)", [{"op": "cable_standards_create", "cable_sizes": [{"name": "MCP bad", "hot_size": "nope"}]}])
    check("unknown conductor size refused", not r.get("applied") and "conductor size" in err(r), r.get("error"))
    r = edit("cable type with core 'triple' (refused)", [{"op": "cable_standards_create", "cable_types": [{"name": "MCP bad type", "core": "triple"}]}])
    check("bad core refused", not r.get("applied") and "single or multi" in err(r), r.get("error"))
    r = edit("nothing given (refused)", [{"op": "cable_standards_create"}])
    check("empty request refused", not r.get("applied"), r.get("error"))
    r = edit("dry run of a new cable type", [{"op": "cable_standards_create", "cable_types": [{"name": "MCP dry type", "sizes": ["MCP 3x6+E6"]}]}], dry=True)
    st = read("cable_standards")
    check("dry run leaves no cable type", not any(t.get("name") == "MCP dry type" for t in st.get("cableTypes") or []), [t.get("name") for t in st.get("cableTypes") or []])
else:
    r = edit("cable_standards_create on 2024 (refused)", [STD])
    check("2024: cable_standards_create refused with the reason", not r.get("applied") and "2027" in err(r), r.get("error"))
    try:
        call("cable_standards", {"document_id": doc})
        check("2024: cable_standards read refused", False)
    except Exception as exc:
        check("2024: cable_standards read refused with the reason", "2027" in str(exc), exc)
    r = edit("circuit_cable_set on 2024 (refused)", [{"op": "circuit_cable_set", "circuits": [1], "cable_type": "x"}])
    check("2024: circuit_cable_set refused with the reason", not r.get("applied") and "2027" in err(r), r.get("error"))

# =============================================================================== part 2: Task 03 copy
if SOURCE.exists():
    COPY = RES / f"task03_copy_v053_{REV[:4]}.rvt"
    shutil.copyfile(SOURCE, COPY)
    o = call("model_open", {"path": str(COPY), "activate": True}, timeout=1800)
    out("model_open Task 03 copy", {k: o.get(k) for k in ("title", "documentId", "active", "alreadyOpen")})
    if not o.get("documentId") or o.get("alreadyOpen") or not o.get("active"):
        raise SystemExit("The test needs a newly opened, active copy of Task 03. No test edits were sent to it.")
    doc = o["documentId"]
    ensure_permission()
    ec = read("electrical_circuits", {"limit": 400})
    circuits = [c for c in ec.get("circuits") or [] if c.get("panel")]
    panel = next((c["panel"] for c in circuits), None)
    print("panel:", panel, "circuits on panels:", len(circuits), flush=True)
    if panel:
        r = edit("naming scheme on a real panel", [{"op": "circuit_naming_scheme_set", "name": "MCP 053 Panel-Cn", "parts": parts, "panels": [panel]}])
        check("scheme made and set on the panel", r.get("applied") and len(res(r).get("panels") or []) == 1, err(res(r)))
        ns = read("circuit_naming_schemes")
        pr = next((x for x in ns.get("panels") or [] if x.get("panel") == panel), {})
        check("read back: the panel uses MCP 053 Panel-Cn", pr.get("scheme") == "MCP 053 Panel-Cn", err(pr))
    else:
        SKIPPED.append("panel naming: no circuit on a panel in the copy")
    if IS2027 and circuits:
        two = [c["id"] for c in circuits[:2]]
        edit("cable standards in the copy", [STD])
        r = edit("circuit_cable_set type + size on 2 circuits", [{"op": "circuit_cable_set", "circuits": two, "cable_type": "MCP XLPE Cu", "cable_size": "MCP 3x4+E4"}])
        rows = res(r).get("circuits") or []
        check("2 circuits carry the cable type and size (conductors from the size)", r.get("applied") and len(rows) == 2
              and all(x.get("cableType") == "MCP XLPE Cu" and x.get("cableSize") == "MCP 3x4+E4" for x in rows), err(rows))
        r = edit("size the type may not use (refused)", [{"op": "circuit_cable_set", "circuits": two[:1], "cable_size": "MCP 3x6+E6"}])
        check("unusable size refused with the usable list", not r.get("applied") and "Usable" in err(r), r.get("error"))
        ec2 = read("electrical_circuits", {"limit": 400})
        row = next((c for c in ec2.get("circuits") or [] if c.get("id") == two[0]), {})
        check("electrical_circuits shows cableType / cableSize", row.get("cableType") == "MCP XLPE Cu" and row.get("cableSize") == "MCP 3x4+E4", err({k: row.get(k) for k in ("cableType", "cableSize")}))
        r = edit("not a circuit (refused)", [{"op": "circuit_cable_set", "circuits": [ (ec.get("panels") or [{}])[0].get("id") or 1 ], "cable_type": "MCP XLPE Cu"}])
        check("non-circuit id refused", not r.get("applied"), r.get("error"))
    elif IS2027:
        SKIPPED.append("circuit_cable_set: no circuit on a panel in the copy")
    call("model_new", {"activate": True})
    cl = call("model_close", {"document_id": o["documentId"], "discard_changes": True})
    out("model_close the copy (changes discarded)", cl)
    check("Task 03 copy closed without saving", "closed" in cl and cl.get("discardedChanges") in (True, False), err(cl))
else:
    SKIPPED.append("part 2: Task 03 model not found")

print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("SUMMARY: ALL CHECKS OK" if not FAILED else "SUMMARY: NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
