r"""0.59.0 in Revit (2024 or 2027): stairs editing, in a new scratch project (model_new, never saved): stairs with two
runs and a landing, read in detail (stairs_detail); stairs_set (dry run, tread depth, run width, begins / ends with a
riser, desired risers, base offset, landing height, type); stairs_type_set (limits, calculation rules, run and landing
types), stairs_run_type_set (treads, risers, nosing, materials, monolithic values or their refusal) and
stairs_landing_type_set on copies; refusals. Edit permission: Mohamed answers Revit's dialog; the test waits up to 30
minutes. Output tests\results\live_v059.txt.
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





def info(title, v):
    print(f"----- INFO {title}: {str(v)[:600]}", flush=True)


def near(a, b, tol=0.6):
    return a is not None and b is not None and abs(a - b) < tol


check("bridge 0.59 or later", tuple(int(x) for x in str(P.get("bridgeVersion") or "0.0").split(".")[:2]) >= (0, 59), P.get("bridgeVersion"))
new = call("model_new", {"activate": True})
doc = new["documentId"]
print("scratch:", new.get("title"), flush=True)
ensure_permission()

levels = read("list_levels").get("levels", [])
L1, L2 = levels[0]["name"], levels[1]["name"]
rise = levels[1]["elevation"] - levels[0]["elevation"]
n = max(4, round(rise / 175))
n1 = n // 2
n2 = n - n1
x2 = (n1 - 1) * 280 + 1500
print("levels", L1, L2, "rise", rise, "risers", n, flush=True)
r = edit("stairs L1 -> L2: two straight runs in line with a landing", [{"op": "stairs_create", "base_level": L1, "top_level": L2, "risers": n, "tread_depth": 280, "width": 1200,
                                                                     "runs": [{"start": [0, -8000], "toward": [1000, -8000], "risers": n1},
                                                                              {"start": [x2, -8000], "toward": [x2 + 1000, -8000], "risers": n2}]}])
st = res(r)
sid = st.get("id")
check("stairs built", r.get("applied") and st.get("status") == "built" and sid, err(st))
if not sid:
    raise SystemExit("no stairs: stopping")

d = read("stairs_detail", {"stairs": [sid]})
row = (d.get("stairs") or [{}])[0]
out("stairs_detail row", row)
runs = row.get("runs") or []
lands = row.get("landings") or []
check("detail: 2 runs, 1 landing, risers and tread depth as built", len(runs) == 2 and len(lands) >= 1 and row.get("actualRisers") == n and near(row.get("treadDepth"), 280),
      err({k: row.get(k) for k in ("actualRisers", "treadDepth")}) + f" runs {len(runs)} landings {len(lands)}")
check("detail: stairs, run and landing types listed", all(len(d.get(k) or []) > 0 for k in ("stairsTypes", "runTypes", "landingTypes")),
      err({k: len(d.get(k) or []) for k in ("stairsTypes", "runTypes", "landingTypes")}))
out("types", {k: d.get(k) for k in ("stairsTypes", "runTypes", "landingTypes")}, 6000)
r1, r2 = runs[0]["id"], runs[1]["id"]

r = edit("dry run: tread depth 300", [{"op": "stairs_set", "stairs": sid, "tread_depth": 300}], dry=True)
row2 = (read("stairs_detail", {"stairs": [sid]}).get("stairs") or [{}])[0]
check("dry run returns the plan and leaves the stairs", "dry run" in str(res(r).get("status")) and near(row2.get("treadDepth"), 280), err(res(r)) + " tread " + str(row2.get("treadDepth")))

r = edit("tread depth 300, run 1 width 1400, run 2 width 1400", [{"op": "stairs_set", "stairs": sid, "tread_depth": 300,
                                                                  "runs": [{"id": r1, "width": 1400}, {"id": r2, "width": 1400}]}])
a = res(r).get("after") or {}
check("tread depth 300 and run widths 1400", r.get("applied") and res(r).get("status") == "edited" and near(a.get("treadDepth"), 300)
      and all(near(x.get("width"), 1400) for x in a.get("runs") or [{}]), err(res(r)))

r = edit("run 2 ends without a riser", [{"op": "stairs_set", "stairs": sid, "runs": [{"id": r2, "ends_with_riser": False}]}])
a = res(r).get("after") or {}
rr2 = next((x for x in a.get("runs") or [] if x.get("id") == r2), {})
check("run 2 endsWithRiser false", r.get("applied") and res(r).get("status") == "edited" and rr2.get("endsWithRiser") is False, err(res(r)))
info("treads after ends_with_riser false", {"risers": rr2.get("risers"), "treads": rr2.get("treads"), "warnings": res(r).get("revitWarnings")})
r = edit("run 2 ends with a riser again", [{"op": "stairs_set", "stairs": sid, "runs": [{"id": r2, "ends_with_riser": True}]}])
check("run 2 endsWithRiser true", r.get("applied") and any(x.get("id") == r2 and x.get("endsWithRiser") is True for x in (res(r).get("after") or {}).get("runs") or []), err(res(r)))

r = edit(f"desired risers {n + 2}", [{"op": "stairs_set", "stairs": sid, "risers": n + 2}])
a = res(r).get("after") or {}
check("desired risers set", r.get("applied") and a.get("desiredRisers") == n + 2, err(res(r)))
info("actual risers / riser height / warnings after the change", {"actual": a.get("actualRisers"), "riserHeight": a.get("riserHeight"), "warnings": res(r).get("revitWarnings")})
r = edit(f"desired risers back to {n}", [{"op": "stairs_set", "stairs": sid, "risers": n}])
check("desired risers back", r.get("applied") and (res(r).get("after") or {}).get("desiredRisers") == n, err(res(r)))

r = edit("base offset 150", [{"op": "stairs_set", "stairs": sid, "base_offset": 150}])
a = res(r).get("after") or {}
check("base offset 150", r.get("applied") and near(a.get("baseOffset"), 150), err(res(r)))
info("height after base offset", a.get("height"))
edit("base offset back to 0", [{"op": "stairs_set", "stairs": sid, "base_offset": 0}])

lid = lands[0]["id"]
r = edit("landing base elevation (relative) 100 mm higher", [{"op": "stairs_set", "stairs": sid, "landings": [{"id": lid, "base_elevation": (lands[0].get("baseElevation") or 0) + 100}]}])
la = ((res(r).get("after") or {}).get("landings") or [{}])[0]
lb = (res(r).get("before") or {}).get("landings") or [{}]
lb = lb[0].get("baseElevation")
rh = (res(r).get("after") or {}).get("riserHeight") or 1
k = (la.get("baseElevation") or 0) / rh
check("landing moved up and kept at a whole number of risers", r.get("applied") and res(r).get("status") == "edited" and (la.get("baseElevation") or 0) > (lb or 0) + 1
      and abs(k - round(k)) < 0.01 and "whole number of risers" in str(res(r).get("note")), err({"before": lb, "after": la, "note": res(r).get("note")}))
r = edit("run of another element (refused)", [{"op": "stairs_set", "stairs": sid, "runs": [{"id": lid, "width": 1000}]}])
check("foreign run refused", not r.get("applied") and "is not a run of stairs" in err(r), r.get("error"))
r = edit("risers 1 (refused)", [{"op": "stairs_set", "stairs": sid, "risers": 1}])
check("risers 1 refused", not r.get("applied") and "2..200" in err(r), r.get("error"))
r = edit("nothing to set (refused)", [{"op": "stairs_set", "stairs": sid}])
check("empty stairs_set refused", not r.get("applied") and "Nothing to set" in err(r), r.get("error"))
r = edit("run with no values (refused)", [{"op": "stairs_set", "stairs": sid, "runs": [{"id": r1}]}])
check("run with no values refused", not r.get("applied") and "give width" in err(r), r.get("error"))

# ---------------------------------------------------------------- types
stype = row.get("type")
stype_row = next((t for t in d.get("stairsTypes") or [] if t.get("label") == stype), (d.get("stairsTypes") or [{}])[0])
run_type = stype_row.get("runType")
land_type = stype_row.get("landingType")
info("stairs type, run type, landing type", [stype, run_type, land_type])

r = edit("stairs type copy MCP Stair 190: limits", [{"op": "stairs_type_set", "type": stype, "duplicate_as": "MCP Stair 190",
                                                      "max_riser_height": 190, "min_tread_depth": 260, "min_run_width": 1100}])
t = res(r).get("type") or {}
check("stairs type limits 190 / 260 / 1100", r.get("applied") and near(t.get("maxRiserHeight"), 190) and near(t.get("minTreadDepth"), 260) and near(t.get("minRunWidth"), 1100), err(t))
r = edit("calculation rules on MCP Stair 190: values", [{"op": "stairs_type_set", "type": "MCP Stair 190",
                                                          "calculation_rules": {"target": 620, "min": 600, "max": 650, "riser_multiplier": 2, "tread_multiplier": 1}}])
cr = (res(r).get("type") or {}).get("calculationRules") or {}
check("calculation rule values set", r.get("applied") and near(cr.get("target"), 620) and near(cr.get("min"), 600) and near(cr.get("max"), 650)
      and cr.get("riserMultiplier") in (2, 2.0) and cr.get("treadMultiplier") in (1, 1.0), err(r if not r.get("applied") else cr))
r = edit("calculation rules on MCP Stair 190: enabled", [{"op": "stairs_type_set", "type": "MCP Stair 190", "calculation_rules": {"enabled": True}}])
cr = (res(r).get("type") or {}).get("calculationRules") or {}
if r.get("applied"):
    check("calculator enabled", cr.get("enabled") == 1, err(cr))
else:
    check("calculator flag refused with the reason", "no such parameter" in err(r) or "read-only" in err(r) or "Revit refused" in err(r), r.get("error"))
r = edit("end connection notch (Revit decides)", [{"op": "stairs_type_set", "type": "MCP Stair 190", "end_connection": "notch"}])
info("end connection", {"applied": r.get("applied"), "value": (res(r).get("type") or {}).get("endConnection"), "error": r.get("error")})

mats = [m.get("name") for m in call("list_materials", {"limit": 500}).get("materials") or []]
mat = next((m for m in mats if "concrete" in (m or "").lower()), mats[0] if mats else None)
r = edit("run type copy MCP Run 50: treads, risers, nosing, materials", [{"op": "stairs_run_type_set", "type": run_type, "duplicate_as": "MCP Run 50",
                                                                          "has_treads": True, "tread_thickness": 50, "nosing_length": 25, "nosing_position": "front_and_left",
                                                                          "nosing_profile": "none", "has_risers": True, "riser_thickness": 20, "slanted": True,
                                                                          "riser_to_tread": "riser_behind_tread", **({"tread_material": mat, "riser_material": mat} if mat else {})}])
t = res(r).get("type") or {}
check("run type: tread 50, nosing 25 front and left, no nosing profile, riser 20 slanted behind tread",
      r.get("applied") and near(t.get("treadThickness"), 50) and near(t.get("nosingLength"), 25) and t.get("nosingPosition") == "FrontAndLeft" and t.get("nosingProfile") is None
      and t.get("hasRisers") is True and near(t.get("riserThickness"), 20) and t.get("slanted") is True and t.get("riserToTread") == "RiserBehindTread", err(t))
if mat:
    check("tread / riser material", t.get("treadMaterial") == mat and t.get("riserMaterial") == mat, err({k: t.get(k) for k in ("treadMaterial", "riserMaterial")}))
if t.get("monolithic"):
    r = edit("monolithic run: structural depth 180, stepped underside", [{"op": "stairs_run_type_set", "type": "MCP Run 50", "structural_depth": 180, "underside": "stepped"}])
    t2 = res(r).get("type") or {}
    check("structural depth 180, stepped", r.get("applied") and near(t2.get("structuralDepth"), 180) and t2.get("underside") == "Stepped", err(t2))
else:
    r = edit("structural depth on an assembled run type (refused)", [{"op": "stairs_run_type_set", "type": "MCP Run 50", "structural_depth": 180}])
    check("monolithic value on a non-monolithic run type refused", not r.get("applied") and "not monolithic" in err(r), r.get("error"))
r = edit("tread thickness 0 (refused)", [{"op": "stairs_run_type_set", "type": "MCP Run 50", "tread_thickness": 0}])
check("tread thickness 0 refused", not r.get("applied") and "above zero" in err(r), r.get("error"))

r = edit("landing type copy MCP Landing 250: thickness 250", [{"op": "stairs_landing_type_set", "type": land_type, "duplicate_as": "MCP Landing 250", "thickness": 250,
                                                                **({"material": mat} if mat else {})}])
t = res(r).get("type") or {}
if r.get("applied"):
    check("landing type thickness 250", near(t.get("thickness"), 250), err(t))
else:
    check("landing thickness refused with Revit's reason", "Revit refused" in err(r) or "no such parameter" in err(r), r.get("error"))
    r = edit("landing type copy MCP Landing 250 (copy only)", [{"op": "stairs_landing_type_set", "type": land_type, "duplicate_as": "MCP Landing 250"}])
info("landing type", res(r).get("type"))

r = edit("MCP Stair 190 uses MCP Run 50 and MCP Landing 250", [{"op": "stairs_type_set", "type": "MCP Stair 190", "run_type": "MCP Run 50", "landing_type": "MCP Landing 250"}])
t = res(r).get("type") or {}
check("stairs type parts", r.get("applied") and t.get("runType") == "MCP Run 50" and t.get("landingType") == "MCP Landing 250", err(t))
r = edit("stairs to type MCP Stair 190", [{"op": "stairs_set", "stairs": sid, "type": "MCP Stair 190"}])
a = res(r).get("after") or {}
check("stairs now MCP Stair 190 with its run type", r.get("applied") and "MCP Stair 190" in str(a.get("type")) and all(x.get("type") == "MCP Run 50" for x in a.get("runs") or [{}]), err(a))
info("warnings after the type change", res(r).get("revitWarnings"))

r = edit("dry run: another stairs type copy", [{"op": "stairs_type_set", "type": "MCP Stair 190", "duplicate_as": "MCP Stair dry", "max_riser_height": 170}], dry=True)
names = [x.get("name") for x in read("stairs_detail").get("stairsTypes") or []]
check("dry run leaves no type", "MCP Stair dry" not in names, names)
r = edit("unknown key (refused by the server)", [{"op": "stairs_run_type_set", "type": "MCP Run 50", "total_depth": 300}])
check("unknown key refused", not r.get("applied"), r.get("error"))

print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("SUMMARY: ALL CHECKS OK" if not FAILED else "SUMMARY: NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
