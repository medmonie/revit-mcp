r"""0.55.0 in Revit (2024 or 2027): phase 25 gaps G19 and G24.
Part 1, a new scratch project (model_new, never saved): area_volume_settings read / set (compute volumes, room boundary
finish -> center changes the room area), spatial_recenter (2027; refused on 2024), lighting read on an empty model.
Part 2, a COPY of the Task 03 electrical model (copied to tests\results, closed WITHOUT saving): photometric data of a
lighting fixture type (wattage / flux intensity, colour, basic and advanced loss factor, same-kind distribution and
shape), refusals, light groups (create, rename, add / remove, delete) and per-view group / light on, off and dimmer.
Edit permission: Mohamed answers Revit's dialog; the test waits up to 30 minutes. Output tests\results\live_v055.txt.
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



check("bridge 0.55 or later", tuple(int(x) for x in str(P.get("bridgeVersion") or "0.0").split(".")[:2]) >= (0, 55), P.get("bridgeVersion"))
new = call("model_new", {"activate": True})
doc = new["documentId"]
print("scratch:", new.get("title"), flush=True)
ensure_permission()


def items_of(v):
    for k in ("items", "spaces", "rooms", "elements"):
        if isinstance(v.get(k), list):
            return v[k]
    return []


# =============================================================================== part 1: scratch
av = read("area_volume_settings")
out("area_volume_settings", av)
check("area_volume_settings read has computeVolumes and roomBoundary", "computeVolumes" in av and av.get("roomBoundary") in ("finish", "center", "core_boundary", "core_center"), err(av))
lg0 = read("lighting")
check("lighting read on an empty model", lg0.get("groups") == [] and isinstance(lg0.get("types"), list), err({k: lg0.get(k) for k in ("groups",)}))

levels = read("list_levels").get("levels", [])
lv, top = levels[0]["name"], levels[1]["name"]
walls = read("list_types", {"category": "walls", "limit": 50}).get("types", [])
wt = next((w for w in walls if "generic" in (w.get("type", "") + w.get("family", "")).lower()), walls[0])
r = edit("8 x 5 m box and a room placed near a corner", [
    {"op": "wall_create", "type": wt["type"], "level": lv, "top_level": top, "structural": False, "walls": [
        {"start": [0, 0], "end": [8000, 0]}, {"start": [8000, 0], "end": [8000, 5000]}, {"start": [8000, 5000], "end": [0, 5000]}, {"start": [0, 5000], "end": [0, 0]}]},
    {"op": "room_create", "kind": "rooms", "level": lv, "points": [[1000, 1000]], "names": ["MCP Room"], "numbers": ["R1"]}])
room = (res(r, 1).get("items") or [{}])[0]
rid = room.get("id")
check("room made, enclosed", r.get("applied") and room.get("status") == "ok", err(room))

r = edit("room boundary center", [{"op": "area_volume_settings_set", "room_boundary": "center"}])
st = res(r).get("settings") or {}
check("settings set: center", r.get("applied") and st.get("roomBoundary") == "center", err(res(r)))
ls = read("list_spaces", {"kind": "rooms"})
row = next((x for x in items_of(ls) if x.get("id") == rid), {})
check("boundary change result carries the note on placed rooms", "placed ones" in str(res(r).get("note")), res(r).get("note"))
print("INFO existing room after center (Revit keeps the old area):", err(row), flush=True)
r = edit("compute volumes on", [{"op": "area_volume_settings_set", "compute_volumes": True}])
check("settings set: volumes on", r.get("applied") and (res(r).get("settings") or {}).get("computeVolumes") is True, err(res(r)))
ls = read("list_spaces", {"kind": "rooms"})
rowv = next((x for x in items_of(ls) if x.get("id") == rid), {})
print("INFO with volumes on, existing room:", err(rowv), flush=True)
r2 = edit("second 6 x 4 m box and a room made after the change", [
    {"op": "wall_create", "type": wt["type"], "level": lv, "top_level": top, "structural": False, "walls": [
        {"start": [20000, 0], "end": [26000, 0]}, {"start": [26000, 0], "end": [26000, 4000]}, {"start": [26000, 4000], "end": [20000, 4000]}, {"start": [20000, 4000], "end": [20000, 0]}]},
    {"op": "room_create", "kind": "rooms", "level": lv, "points": [[23000, 2000]], "names": ["MCP Room 2"], "numbers": ["R2"]}])
new_room = (res(r2, 1).get("items") or [{}])[0]
check("room made after the change is 6 x 4 = 24 m2 at wall centres", abs((new_room.get("areaM2") or 0) - 24) < 0.05, err(new_room))
r = edit("room boundary finish, volumes off", [{"op": "area_volume_settings_set", "room_boundary": "finish", "compute_volumes": False}])
ls = read("list_spaces", {"kind": "rooms"})
row2 = next((x for x in items_of(ls) if x.get("id") == rid), {})
check("boundary finish, volumes off applied", r.get("applied") and (res(r).get("settings") or {}).get("roomBoundary") == "finish", err(res(r)))
print("INFO existing room after finish:", err(row2), flush=True)
r = edit("bad boundary value (refused)", [{"op": "area_volume_settings_set", "room_boundary": "outside"}])
check("bad boundary refused", not r.get("applied") and "room_boundary" in err(r), r.get("error"))
r = edit("nothing to set (refused)", [{"op": "area_volume_settings_set"}])
check("empty settings refused", not r.get("applied") and "Nothing to set" in err(r), r.get("error"))

r = edit("spatial_recenter the room", [{"op": "spatial_recenter", "ids": [rid]}])
if IS2027:
    rc = (res(r).get("recentered") or [{}])[0]
    to = rc.get("to") or [0, 0]
    check("2027: room point moved to the middle (4000, 2500)", r.get("applied") and rc.get("moved") and abs(to[0] - 4000) < 50 and abs(to[1] - 2500) < 50, err(rc))
    r = edit("recenter a level (refused)", [{"op": "spatial_recenter", "ids": [levels[0].get("id")]}])
    check("2027: non-room refused", not r.get("applied"), r.get("error"))
else:
    check("2024: spatial_recenter refused with the reason", not r.get("applied") and "2027" in err(r), r.get("error"))

# =============================================================================== part 2: Task 03 copy
if SOURCE.exists():
    COPY = RES / f"task03_copy_v055_{REV[:4]}.rvt"
    shutil.copyfile(SOURCE, COPY)
    o = call("model_open", {"path": str(COPY), "activate": True}, timeout=1800)
    out("model_open Task 03 copy", {k: o.get(k) for k in ("title", "documentId", "active", "alreadyOpen")})
    if not o.get("documentId") or o.get("alreadyOpen") or not o.get("active"):
        raise SystemExit("The test needs a newly opened, active copy of Task 03. No test edits were sent to it.")
    doc = o["documentId"]
    ensure_permission()
    lg = read("lighting")
    lit = [t for t in lg.get("types") or [] if (t.get("light") or {}).get("hasLightSource")]
    out("lighting types with a light source", lit[:6])
    check("lighting read lists fixture types with photometric data", len(lit) >= 1, err([t.get("type") for t in (lg.get("types") or [])][:20]))
    if lit:
        T = lit[0]["type"]
        cur = lit[0]["light"]
        r = edit("light_type_set wattage 40 W x 100 lm/W, 4000 K, loss 0.8", [{"op": "light_type_set", "type": T,
              "intensity": {"kind": "wattage", "watts": 40, "efficacy": 100}, "color": {"temperature": 4000}, "loss_factor": 0.8}])
        L = res(r).get("light") or {}
        i = L.get("intensity") or {}
        check("wattage intensity, colour and loss factor kept", r.get("applied") and i.get("kind") == "wattage" and abs((i.get("watts") or 0) - 40) < 0.01
              and abs((i.get("efficacy") or 0) - 100) < 0.01 and abs(((L.get("color") or {}).get("temperatureK") or 0) - 4000) < 1
              and abs(((L.get("lossFactor") or {}).get("value") or 0) - 0.8) < 0.001, err(L))
        r = edit("light_type_set flux 3600 lm, preset FluorescentCool, advanced loss 0.9 x 0.9", [{"op": "light_type_set", "type": T,
              "intensity": {"kind": "flux", "lumens": 3600}, "color": {"preset": "FluorescentCool"},
              "loss_factor": {"lamp_lumen_depreciation": 0.9, "luminaire_dirt_depreciation": 0.9}}])
        L = res(r).get("light") or {}
        check("flux intensity, preset colour, advanced loss 0.81", r.get("applied") and (L.get("intensity") or {}).get("kind") == "flux"
              and abs(((L.get("intensity") or {}).get("lumens") or 0) - 3600) < 0.5 and (L.get("color") or {}).get("preset") == "FluorescentCool"
              and (L.get("lossFactor") or {}).get("kind") == "advanced" and abs(((L.get("lossFactor") or {}).get("value") or 0) - 0.81) < 0.001, err(L))
        dk = (cur.get("distribution") or {}).get("kind")
        if dk == "spot":
            r = edit("spot distribution 50 / 80 degrees", [{"op": "light_type_set", "type": T, "distribution": {"kind": "spot", "beam_angle": 50, "field_angle": 80, "tilt": 0}}])
            D = (res(r).get("light") or {}).get("distribution") or {}
            check("spot angles kept", r.get("applied") and abs((D.get("beamAngle") or 0) - 50) < 0.01 and abs((D.get("fieldAngle") or 0) - 80) < 0.01, err(D))
        elif dk in ("spherical", "hemispherical"):
            r = edit(f"{dk} distribution set again", [{"op": "light_type_set", "type": T, "distribution": {"kind": dk}}])
            check(f"{dk} distribution accepted", r.get("applied") and ((res(r).get("light") or {}).get("distribution") or {}).get("kind") == dk, err(res(r)))
        else:
            SKIPPED.append(f"distribution: the type uses {dk} (an IES file is needed to set it)")
        sk = (cur.get("shape") or {}).get("kind")
        shape = {"point": {"kind": "point"}, "line": {"kind": "line", "length": 1200}, "rectangle": {"kind": "rectangle", "length": 600, "width": 300},
                 "circle": {"kind": "circle", "diameter": 150}}.get(sk)
        if shape:
            r = edit(f"{sk} emit shape", [{"op": "light_type_set", "type": T, "shape": shape}])
            S = (res(r).get("light") or {}).get("shape") or {}
            check(f"{sk} shape kept", r.get("applied") and S.get("kind") == sk and all(abs((S.get(k) or 0) - v) < 0.5 for k, v in shape.items() if k != "kind"), err(S))
        r = edit("dimming colour and colour filter", [{"op": "light_type_set", "type": T, "dimming_color": "incandescent", "color_filter": [255, 240, 220]}])
        L = res(r).get("light") or {}
        check("dimming colour incandescent, filter kept", r.get("applied") and L.get("dimmingColor") == "incandescent" and L.get("colorFilter") == [255, 240, 220], err(L))
        r = edit("loss factor 1.5 (refused)", [{"op": "light_type_set", "type": T, "loss_factor": 1.5}])
        check("loss factor out of range refused", not r.get("applied") and "loss_factor" in err(r), r.get("error"))
        r = edit("nothing to set (refused)", [{"op": "light_type_set", "type": T}])
        check("empty light_type_set refused", not r.get("applied") and "Nothing to set" in err(r), r.get("error"))

        edit("3D view for light state", [{"op": "view_3d_create", "name": "MCP Lights 3D"}])
        lv3 = read("lighting", {"view": "MCP Lights 3D", "max_types": 1})
        ids = [x["id"] for x in ((lv3.get("viewState") or {}).get("lights") or [])][:2]
        print("lights:", ids, flush=True)
        if len(ids) == 2:
            a, b = ids
            r = edit("light group: create with 2 lights", [{"op": "light_group_set", "name": "MCP Group A", "add": [a, b]}])
            g = res(r).get("group") or {}
            check("group created with 2 lights", r.get("applied") and res(r).get("action") == "created" and g.get("count") == 2, err(res(r)))
            r = edit("rename and remove one", [{"op": "light_group_set", "name": "MCP Group A", "rename": "MCP Group B", "remove": [b]}])
            g = res(r).get("group") or {}
            check("renamed MCP Group B with 1 light", r.get("applied") and g.get("name") == "MCP Group B" and g.get("count") == 1, err(g))
            r = edit("group off, light dimmer 0.5 in the 3D view", [{"op": "light_view_set", "view": "MCP Lights 3D", "group": "MCP Group B", "on": False},
                                                                   {"op": "light_view_set", "view": "MCP Lights 3D", "lights": [b], "dimmer": 0.5}])
            check("group off in the view", r.get("applied") and (res(r).get("groups") or [{}])[0].get("on") is False, err(res(r)))
            check("light dimmer 0.5", abs(((res(r, 1).get("lights") or [{}])[0].get("dimmer") or 0) - 0.5) < 0.001, err(res(r, 1)))
            lv4 = read("lighting", {"view": "MCP Lights 3D", "max_types": 1})
            gs = next((x for x in (lv4.get("viewState") or {}).get("groups") or [] if x.get("group") == "MCP Group B"), {})
            check("read back: group off in the view", gs.get("on") is False, err(gs))
            r = edit("add a non-fixture (refused)", [{"op": "light_group_set", "name": "MCP Group B", "add": [read("list_levels").get("levels", [{}])[0].get("id")]}])
            check("non-fixture refused", not r.get("applied"), r.get("error"))
            r = edit("dimmer on a group (refused)", [{"op": "light_view_set", "view": "MCP Lights 3D", "group": "MCP Group B", "dimmer": 0.3}])
            check("group dimmer refused (per light)", not r.get("applied") and "per light" in err(r), r.get("error"))
            r = edit("delete the group", [{"op": "light_group_set", "name": "MCP Group B", "delete": True}])
            check("group deleted", r.get("applied") and res(r).get("action") == "deleted" and not read("lighting", {"max_types": 1}).get("groups"), err(res(r)))
        else:
            SKIPPED.append("light groups: fewer than 2 lights with a light source in the copy")
    else:
        SKIPPED.append("lighting: no fixture type with a light source in the copy")
    call("model_new", {"activate": True})
    cl = call("model_close", {"document_id": o["documentId"], "discard_changes": True})
    out("model_close the copy (changes discarded)", cl)
    check("Task 03 copy closed without saving", "closed" in cl and cl.get("discardedChanges") in (True, False), err(cl))
else:
    SKIPPED.append("part 2: Task 03 model not found")

print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("SUMMARY: ALL CHECKS OK" if not FAILED else "SUMMARY: NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
