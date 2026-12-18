r"""0.57.0 in Revit (2024 or 2027): phase 25 gaps G21 and G22, in a new scratch project (model_new, never saved):
a curtain wall with grid lines and mullions, curtain_layout read, a panel changed to a wall type, mullions retyped /
joined / unlocked, a three-layer wall type with wrapping at inserts and ends, per-layer wrapping and (2027) a layer
priority, wall_layers read, walls by face on a generic model box, refusals and a dry run. Edit permission: Mohamed
answers Revit's dialog; the test waits up to 30 minutes. Output tests\results\live_v057.txt.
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



check("bridge 0.57 or later", tuple(int(x) for x in str(P.get("bridgeVersion") or "0.0").split(".")[:2]) >= (0, 57), P.get("bridgeVersion"))
new = call("model_new", {"activate": True})
doc = new["documentId"]
print("scratch:", new.get("title"), flush=True)
ensure_permission()



def types(cat):
    try:
        return read("list_types", {"category": cat}).get("types") or []
    except Exception as exc:
        print(f"list_types {cat}: {exc}", flush=True)
        return []


levels = read("list_levels").get("levels", [])
L1 = levels[0]["name"]
walls = types("walls")
basic = next(t for t in walls if "generic" in t["type"].lower() and "curtain" not in t["family"].lower())
curtain = next((t for t in walls if "curtain" in (t["family"] + t["type"]).lower()), None)
mullions = types("mullions")
print("basic", basic, "curtain", curtain, "mullions", mullions[:3], flush=True)

if curtain and mullions:
    r = edit("curtain wall 6 x 3 m", [{"op": "wall_create", "type": str(curtain["id"]), "level": L1, "height": 3000, "structural": False,
                                       "walls": [{"start": [0, -3000], "end": [6000, -3000]}]}])
    cw = (res(r).get("ids") or [res(r).get("id")])[0]
    r = edit("grid 3 x 1 with mullions", [{"op": "curtain_grid_set", "wall": cw, "u": [1500, 3000, 4500], "v": [1500], "mullion_type": str(mullions[0]["id"])}])
    check("grid made", r.get("applied"), r.get("error"))
    lay = read("curtain_layout", {"host": cw})
    out("curtain_layout", {k: lay.get(k) for k in ("panelCount", "mullionCount")})
    check("curtain_layout: 8 panels and mullions", lay.get("panelCount") == 8 and (lay.get("mullionCount") or 0) >= 5, err({k: lay.get(k) for k in ("panelCount", "mullionCount")}))
    p1 = lay["panels"][0]["id"]
    r = edit("one panel made a wall (generic type)", [{"op": "curtain_panel_set", "panels": [p1], "type": basic["type"], "unpin": True}])
    check("panel changed to the wall type", r.get("applied") and res(r).get("changed") == 1, err(res(r)))
    lay2 = read("curtain_layout", {"host": cw})
    check("layout shows one wall panel", sum(1 for x in lay2.get("panels") or [] if x.get("kind") == "wall") == 1, err([x.get("kind") for x in lay2.get("panels") or []]))
    r = edit("panel type that is not a panel (refused)", [{"op": "curtain_panel_set", "panels": [p1], "type": str(mullions[0]["id"])}])
    check("mullion type as a panel type refused", not r.get("applied"), r.get("error"))
    straight = [m for m in mullions if "corner" not in (m["family"] + m["type"]).lower()]
    mt = straight[1] if len(straight) > 1 else (straight or mullions)[0]
    corner = next((m for m in mullions if "corner" in (m["family"] + m["type"]).lower()), None)
    if corner:
        r = edit("corner mullion type on grid mullions (refused)", [{"op": "mullion_set", "host": cw, "type": str(corner["id"]), "unpin": True}])
        check("corner mullion type refused with the reason", not r.get("applied") and "corner" in err(r), r.get("error"))
    r = edit("all mullions retyped, unpinned", [{"op": "mullion_set", "host": cw, "type": str(mt["id"]), "unpin": True}])
    check("mullions retyped", r.get("applied") and (res(r).get("changed") or 0) >= 5 and all(x.get("type") == mt["type"] for x in res(r).get("mullions") or []), err(res(r)))
    lockable = [x["id"] for x in read("curtain_layout", {"host": cw}).get("mullions") or [] if x.get("lockable")]
    if lockable:
        r = edit("join one mullion, unlock it", [{"op": "mullion_set", "mullions": [lockable[0]], "join": "join", "lock": False, "unpin": True}])
        row = (res(r).get("mullions") or [{}])[0]
        check("mullion joined and unlocked", r.get("applied") and row.get("locked") is False, err(res(r)))
    else:
        SKIPPED.append("mullion lock: no lockable mullion")
    r = edit("mullion_set with nothing to do (refused)", [{"op": "mullion_set", "host": cw}])
    check("empty mullion_set refused", not r.get("applied") and "Give type" in err(r), r.get("error"))
else:
    SKIPPED.append("curtain wall: no curtain wall or mullion type in the template")

r = edit("three-layer wall type", [{"op": "layered_type_create", "kind": "wall", "name": "MCP 3L", "layers": [
    {"function": "finish1", "thickness": 20}, {"function": "structure", "thickness": 200}, {"function": "finish2", "thickness": 15}]}])
check("layered type made", r.get("applied"), r.get("error"))
lops = [{"layer": 1, "wrap": True}, {"layer": 3, "wrap": False}]
if IS2027:
    lops[0]["priority"] = 5
r = edit("wrap at inserts both, at ends exterior, layer 1 wraps, layer 3 not", [{"op": "wall_layers_set", "type": "MCP 3L", "at_inserts": "both", "at_ends": "exterior", "layers": lops}])
t = res(r).get("type") or {}
L = t.get("layers") or [{}, {}, {}]
check("wrapping set", r.get("applied") and t.get("atInserts") == "both" and t.get("atEnds") == "exterior" and L[0].get("wraps") is True and L[2].get("wraps") is False, err(t))
if IS2027:
    check("2027: layer 1 priority 5", L[0].get("priority") == 5, err(L[0]))
else:
    r = edit("2024: layer priority (refused)", [{"op": "wall_layers_set", "type": "MCP 3L", "layers": [{"layer": 1, "priority": 5}]}])
    check("2024: layer priority refused with the reason", not r.get("applied") and "2027" in err(r), r.get("error"))
r = edit("layer 9 (refused)", [{"op": "wall_layers_set", "type": "MCP 3L", "layers": [{"layer": 9, "wrap": True}]}])
check("layer out of range refused", not r.get("applied") and "give 1 to 3" in err(r), r.get("error"))
wl = read("wall_layers", {"types": ["MCP 3L"]})
row = (wl.get("types") or [{}])[0]
check("wall_layers read back", row.get("atInserts") == "both" and len(row.get("layers") or []) == 3 and (row.get("layers") or [{}])[1].get("core") is True, err(row))
r = edit("dry run: copy with no wrap", [{"op": "wall_layers_set", "type": "MCP 3L", "duplicate_as": "MCP 3L dry", "at_inserts": "do_not_wrap"}], dry=True)
check("dry run leaves no copy", not any(x.get("name") == "MCP 3L dry" for x in read("wall_layers").get("types") or []), "")

r = edit("generic model box 4 x 3 x 3 m (family)", [{"op": "family_create", "name": "MCP FW Box", "template": "Metric Generic Model",
                                                       "solids": [{"profile": [[0, 0], [4000, 0], [4000, 3000], [0, 3000]], "from": 0, "to": 3000}]}])
if r.get("applied"):
    r = edit("place the box", [{"op": "family_place", "category": "generic_models", "type": "MCP FW Box", "level": L1, "points": [[0, 15000]]}])
    box = (res(r).get("ids") or [res(r).get("id")])[0]
    r = edit("walls by face on the box", [{"op": "face_wall_create", "element": box, "type": "MCP 3L", "location_line": "finish_exterior"}])
    fw = res(r)
    if r.get("applied"):
        check("4 face walls, 12 + 9 m2 faces", fw.get("created") == 4 and sorted(round(w.get("areaM2") or 0) for w in fw.get("walls") or []) == [9, 9, 12, 12], err(fw))
    else:
        check("face walls on a loadable generic model refused with a reason", "face" in err(r), r.get("error"))
        SKIPPED.append("face_wall_create: Revit refused the loadable generic model's faces: " + str(r.get("error"))[:200])
else:
    SKIPPED.append("face_wall_create: could not build the box family")
r = edit("face wall on a level (refused)", [{"op": "face_wall_create", "element": levels[0]["id"], "type": "MCP 3L"}])
check("face wall on a non-mass refused", not r.get("applied"), r.get("error"))

print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("SUMMARY: ALL CHECKS OK" if not FAILED else "SUMMARY: NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
