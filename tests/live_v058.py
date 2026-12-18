r"""0.58.0 in Revit (2024 or 2027): phase 25 gap G23, in a new scratch project (model_new, never saved): a toposolid
from survey points, site_topography read, contour settings on a type copy, simplify, split by a loop; on Revit 2027
excavation by a floor and the project toposolid settings, on Revit 2024 their refusals; topography link reload refused
(no link); refusals and a dry run. Edit permission: Mohamed answers Revit's dialog; the test waits up to 30 minutes.
Output tests\results\live_v058.txt.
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



check("bridge 0.58 or later", tuple(int(x) for x in str(P.get("bridgeVersion") or "0.0").split(".")[:2]) >= (0, 58), P.get("bridgeVersion"))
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


def site():
    s = read("site_topography")
    out("site_topography", {k: s.get(k) for k in ("toposolids", "toposolidTypes", "settings")}, 3000)
    return s


levels = read("list_levels").get("levels", [])
L1 = levels[0]["name"]
s0 = site()
ttypes = s0.get("toposolidTypes") or []
check("read lists toposolid types", len(ttypes) >= 1, err(ttypes))
T0 = ttypes[0]["name"] if ttypes else None

# 20 x 20 m site, 5 x 5 survey grid, top between 1000 and 2600 mm
pts = [[x * 5000, y * 5000, 1000 + 100 * x + 300 * y] for x in range(5) for y in range(5)]
r = edit("toposolid from 25 survey points", [{"op": "toposolid_create", "level": L1, "points": pts}])
topo = res(r).get("id")
check("toposolid made", r.get("applied") and topo, r.get("error"))

if T0:
    r = edit("contours on a type copy: one at 1500, range 0..3000 step 250", [{"op": "toposolid_contours_set", "type": T0, "duplicate_as": "MCP Topo",
                                                                               "clear": True, "contours": [{"elevation": 1500}, {"start": 0, "stop": 3000, "step": 250}]}])
    t = res(r).get("type") or {}
    cs = t.get("contours") or []
    check("type copy with 2 contour items", r.get("applied") and t.get("name") == "MCP Topo" and len(cs) == 2, err(res(r)))
    check("range 0..3000 step 250 read back", any(abs((c.get("step") or 0) - 250) < 0.5 and abs((c.get("stop") or 0) - 3000) < 0.5 for c in cs), err(cs))
    r = edit("range -1000..5000 step 1000 primary (added)", [{"op": "toposolid_contours_set", "type": "MCP Topo", "contours": [{"start": -1000, "stop": 5000, "step": 1000, "subcategory": "Primary Contours"}]}])
    cs = (res(r).get("type") or {}).get("contours") or []
    check("primary range added (3 items)", r.get("applied") and len(cs) == 3 and any(c.get("subcategory") == "Primary Contours" for c in cs), err(cs) if r.get("applied") else r.get("error"))
    r = edit("range with no stop (refused)", [{"op": "toposolid_contours_set", "type": "MCP Topo", "contours": [{"start": 0, "step": 1000}]}])
    check("open-ended range refused", not r.get("applied") and "stop" in err(r), r.get("error"))
    r = edit("contour step 0 (refused)", [{"op": "toposolid_contours_set", "type": "MCP Topo", "contours": [{"start": 0, "step": 0}]}])
    check("step 0 refused", not r.get("applied") and "step" in err(r), r.get("error"))
    r = edit("unknown subcategory (refused)", [{"op": "toposolid_contours_set", "type": "MCP Topo", "contours": [{"elevation": 100, "subcategory": "No Such Lines"}]}])
    check("unknown subcategory refused with the list", not r.get("applied") and "Available" in err(r), r.get("error"))
    r = edit("dry run: another copy", [{"op": "toposolid_contours_set", "type": T0, "duplicate_as": "MCP Topo dry", "clear": True}], dry=True)
    check("dry run leaves no copy", not any(x.get("name") == "MCP Topo dry" for x in site().get("toposolidTypes") or []), "")

if topo:
    r = edit("simplify keeping 50 %", [{"op": "toposolid_simplify", "toposolid": topo, "keep": 0.5}])
    sr = res(r)
    check("simplify ran (points not more than before)", r.get("applied") and (sr.get("pointsAfter") or 0) <= (sr.get("pointsBefore") or 0), err(sr) if r.get("applied") else r.get("error"))
    r = edit("simplify keep 1.5 (refused)", [{"op": "toposolid_simplify", "toposolid": topo, "keep": 1.5}])
    check("keep out of range refused", not r.get("applied") and "keep" in err(r), r.get("error"))
    r = edit("split by a 6 x 6 m loop", [{"op": "toposolid_split", "toposolid": topo, "loops": [[2000, 2000], [8000, 2000], [8000, 8000], [2000, 8000]]}])
    check("split made a new toposolid", r.get("applied") and (res(r).get("created") or 0) >= 1, err(res(r)) if r.get("applied") else r.get("error"))
    after = site().get("toposolids") or []
    check("read shows 2 or more toposolids", len(after) >= 2, len(after))

    floors = [t for t in types("floors") if "foundation" not in (t["family"] + t["type"]).lower()]
    ex = edit("floor 4 x 4 m at +500 inside the toposolid", [{"op": "floor_create", "type": floors[0]["type"], "level": L1, "offset": 500,
                                                             "boundary": [[12000, 12000], [16000, 12000], [16000, 16000], [12000, 16000]]}]) if floors else {}
    fl = res(ex).get("id") or (res(ex).get("ids") or [None])[0]
    if IS2027:
        if fl:
            r = edit("excavate the toposolid by the floor", [{"op": "toposolid_excavate", "toposolid": topo, "by": [fl]}])
            if r.get("applied"):
                check("excavated", res(r).get("action") == "excavated" and fl in (res(r).get("by") or []), err(res(r)))
                inter = res(r).get("intersections") or []
                check("intersections list the floor", any(i.get("element") == fl for i in inter), err(inter))
                r = edit("remove the excavation", [{"op": "toposolid_excavate", "toposolid": topo, "by": [fl], "remove": True}])
                check("excavation removed", r.get("applied") and res(r).get("action") == "excavation removed", r.get("error"))
            else:
                check("excavate refused with a reason", "excavate" in err(r), r.get("error"))
                SKIPPED.append("excavate: Revit refused this floor: " + str(r.get("error"))[:200])
        else:
            SKIPPED.append("excavate: no floor made " + str(ex.get("error"))[:200])
        r = edit("settings: smoothed surface on, cut void stability on", [{"op": "toposolid_settings_set", "smoothed_surface": True, "cut_void_stability": True}])
        check("settings set", r.get("applied") and res(r).get("smoothedSurface") is True and res(r).get("cutVoidStability") is True, err(res(r)) if r.get("applied") else r.get("error"))
        st = site().get("settings") or {}
        check("read shows the settings", st.get("smoothedSurface") is True, err(st))
        edit("settings back off", [{"op": "toposolid_settings_set", "smoothed_surface": False, "cut_void_stability": False}])
        r = edit("settings with nothing (refused)", [{"op": "toposolid_settings_set"}])
        check("empty settings refused", not r.get("applied"), r.get("error"))
    else:
        r = edit("2024: excavate (refused)", [{"op": "toposolid_excavate", "toposolid": topo, "by": [fl or topo]}])
        check("2024: excavate refused with the reason", not r.get("applied") and "2027" in err(r), r.get("error"))
        r = edit("2024: settings (refused)", [{"op": "toposolid_settings_set", "smoothed_surface": True}])
        check("2024: settings refused with the reason", not r.get("applied") and "2027" in err(r), r.get("error"))
    r = edit("split a level (refused)", [{"op": "toposolid_split", "toposolid": levels[0]["id"], "loops": [[0, 0], [1000, 0], [1000, 1000]]}])
    check("non-toposolid refused", not r.get("applied") and "toposolid" in err(r), r.get("error"))
r = edit("topography link reload with no link (refused)", [{"op": "topography_link_reload"}])
check("link reload refused: no link, cannot create one", not r.get("applied") and "no topography link" in err(r), r.get("error"))
r = edit("from surface with a level id (refused)", [{"op": "toposolid_from_surface", "surface": levels[0]["id"], "level": L1}])
check("from_surface needs a topography surface", not r.get("applied") and "topography surface" in err(r), r.get("error"))

print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("SUMMARY: ALL CHECKS OK" if not FAILED else "SUMMARY: NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
