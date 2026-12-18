r"""0.56.0 in Revit (2024 or 2027): phase 25 gap G20, in a new scratch project (model_new, never saved):
stairs with railings, a third level, multistorey stairs (create, unpin / pin a storey), stairs path and path type,
railing type (top rail height, handrail side, baluster per tread), handrail type (height, clearance, extension,
supports), a sketched railing edited (path, flip), refusals and the stairs_railings read. Edit permission: Mohamed
answers Revit's dialog; the test waits up to 30 minutes. Output tests\results\live_v056.txt.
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



check("bridge 0.56 or later", tuple(int(x) for x in str(P.get("bridgeVersion") or "0.0").split(".")[:2]) >= (0, 56), P.get("bridgeVersion"))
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
L1, L2 = levels[0]["name"], levels[1]["name"]
rise = levels[1]["elevation"] - levels[0]["elevation"]
print("levels", L1, L2, "rise", rise, flush=True)
r = edit("level MCP L3 one storey above L2, with a floor plan", [{"op": "level_create", "elevation": levels[1]["elevation"] + rise, "name": "MCP L3", "plan": "floor"},
                                                                  {"op": "view_plan_create", "level": L1, "kind": "floor", "name": "MCP L1 Plan"}])
check("level and plan made", r.get("applied"), r.get("error"))
n = max(2, round(rise / 175))
rails = types("railings")
r = edit("stairs L1 -> L2, one straight run, with railings", [{"op": "stairs_create", "base_level": L1, "top_level": L2, "risers": n, "tread_depth": 280, "width": 1200,
                                                               "runs": [{"start": [0, -8000], "toward": [20000, -8000], "risers": n}],
                                                               **({"railing_type": str(rails[0]["id"])} if rails else {})}])
st = res(r)
sid = st.get("id")
check("stairs built", r.get("applied") and st.get("status") == "built" and sid, err(st))

sr = read("stairs_railings")
srow = next((s for s in sr.get("stairs") or [] if s.get("id") == sid), {})
check("stairs_railings lists the stairs with its risers", srow.get("risers") == n and srow.get("multistory") is None, err(srow))
r = edit("multistorey stairs up to MCP L3", [{"op": "multistory_stairs_create", "stairs": sid, "levels": ["MCP L3"]}])
ms = res(r)
check("multistorey stairs made, MCP L3 connected", r.get("applied") and "MCP L3" in (ms.get("levels") or []) and len(ms.get("levels") or []) >= 2, err(ms))
r = edit("multistorey stairs again (refused)", [{"op": "multistory_stairs_create", "stairs": sid}])
check("stairs already in a group refused", not r.get("applied") and "already" in err(r), r.get("error"))
r = edit("connect a level twice (refused)", [{"op": "multistory_stairs_set", "stairs": sid, "connect": ["MCP L3"]}])
check("connecting a connected level refused", not r.get("applied") and "cannot connect" in err(r), r.get("error"))
member_levels = sorted({lv for s in ms.get("stairs") or [] for lv in s.get("levels") or []} - {L1})
if member_levels:
    up = member_levels[0]
    r = edit(f"unpin the storey on {up}", [{"op": "multistory_stairs_set", "stairs": sid, "unpin": [up]}])
    check("storey unpinned (its own stairs)", r.get("applied") and len(res(r).get("unpinned") or []) == 1, err(res(r)))
    r = edit(f"pin it back", [{"op": "multistory_stairs_set", "stairs": sid, "pin": [up]}])
    check("storey pinned back", r.get("applied"), r.get("error"))
else:
    SKIPPED.append("unpin / pin: no member storey above the base level reported")

ptypes = sr.get("stairsPathTypes") or [{}]
ptype = next((x for x in ptypes if x.get("direction") == "AutomaticUpDown"), ptypes[0]).get("label")
fixed = next((x for x in ptypes if x.get("direction") != "AutomaticUpDown"), None)
PATH = {"op": "stairs_path_create", "stairs": sid, "view": "MCP L1 Plan", "type": ptype, "up_text": "UP", "down_text": "DN", "show_up_text": True}
r = edit("stairs path in MCP L1 Plan", [PATH])
if not r.get("applied"):
    # Revit 2024 can add a path to new stairs in a plan on its own: the op refuses and names it, if_exists: update edits it
    check("existing path refused with its id", "already has a stairs path" in err(r), r.get("error"))
    r = edit("stairs path: update the existing one", [{**PATH, "if_exists": "update"}])
pth = (res(r).get("paths") or [{}])[0]
check("stairs path made with UP / DN", r.get("applied") and pth.get("upText") == "UP" and pth.get("downText") == "DN" and pth.get("stairs") == sid, err(res(r)))
if fixed:
    r = edit("down text on a fixed up direction path (refused)", [{**PATH, "type": fixed.get("label"), "if_exists": "update"}])
    check("down text needs automatic up / down, refused with the reason", not r.get("applied") and "automatic up / down" in err(r), r.get("error"))
r = edit("stairs path in a 3D view (refused)", [{"op": "view_3d_create", "name": "MCP 3D"}, {"op": "stairs_path_create", "stairs": sid, "view": "MCP 3D"}])
check("stairs path outside a plan refused", not r.get("applied") and "plan view" in err(r), r.get("error"))
r = edit("stairs path type copy: full step arrow, curved, 100 extension", [{"op": "stairs_path_type_set", "type": ptype, "duplicate_as": "MCP Path",
                                                                          "full_step_arrow": True, "line_shape_at_corner": "curved", "start_extension": 100}])
t = res(r).get("type") or {}
check("path type copy set", r.get("applied") and t.get("name") == "MCP Path" and t.get("fullStepArrow") is True and t.get("lineShapeAtCorner") == "Curved"
      and abs((t.get("startExtension") or 0) - 100) < 0.5, err(t))

rt = (sr.get("railingTypes") or [{}])[0]
hr = next((x for x in sr.get("railTypes") or [] if x.get("kind") == "handrail"), None)
top = next((x for x in sr.get("railTypes") or [] if x.get("kind") == "top_rail"), None)
ops = {"op": "railing_type_set", "type": rt.get("name"), "duplicate_as": "MCP Railing 1100", "top_rail_height": 1100, "baluster_per_tread": {"use": True, "number": 2}}
if hr:
    ops.update({"primary_handrail_type": hr["name"], "primary_handrail_position": "left_and_right"})
r = edit("railing type copy: top rail 1100, handrails both sides, 2 balusters per tread", [ops])
t = res(r).get("type") or {}
check("railing type copy set", r.get("applied") and t.get("name") == "MCP Railing 1100" and abs((t.get("topRailHeight") or 0) - 1100) < 0.5
      and (t.get("baluster") or {}).get("perTreadNumber") == 2 and (t.get("baluster") or {}).get("perTreadOnStairs") is True
      and (not hr or t.get("primaryHandrailPosition") == "LeftAndRight"), err(t))
if hr:
    r = edit("handrail type copy: 900 high, 50 clearance, wall extension 300, supports every 1200", [{"op": "rail_type_set", "type": hr["name"], "duplicate_as": "MCP HR 900",
          "height": 900, "hand_clearance": 50, "end_extension": {"style": "wall", "length": 300}}])
    t = res(r).get("type") or {}
    check("handrail type copy set", r.get("applied") and t.get("kind") == "handrail" and abs((t.get("height") or 0) - 900) < 0.5 and abs((t.get("handClearance") or 0) - 50) < 0.5
          and (t.get("endExtension") or {}).get("style") == "Wall" and abs(((t.get("endExtension") or {}).get("length") or 0) - 300) < 0.5
          , err(t))
    if (t.get("supports") or {}).get("type"):
        r = edit("handrail supports every 1200", [{"op": "rail_type_set", "type": "MCP HR 900", "supports": {"layout": "fixed_distance", "spacing": 1200}}])
        s2 = (res(r).get("type") or {}).get("supports") or {}
        check("supports every 1200", r.get("applied") and s2.get("layout") == "FixedDistance" and abs((s2.get("spacing") or 0) - 1200) < 0.5, err(s2))
    else:
        r = edit("supports on a handrail type with no support family (refused)", [{"op": "rail_type_set", "type": "MCP HR 900", "supports": {"layout": "fixed_distance", "spacing": 1200}}])
        check("supports without a support family refused with the reason", not r.get("applied") and "no support family" in err(r), r.get("error"))
else:
    SKIPPED.append("rail_type_set handrail: no handrail type in the template")
if top:
    r = edit("height on a top rail type (refused)", [{"op": "rail_type_set", "type": top["name"], "height": 900}])
    check("top rail height refused with the reason", not r.get("applied") and "railing type" in err(r), r.get("error"))

r = edit("sketched railing 6 m on L1", [{"op": "railing_create", "level": L1, "path": [[0, 0], [6000, 0]]}])
rid = res(r).get("id")
r = edit("railing_set: new L-shaped path 6 m + 3 m, flipped", [{"op": "railing_set", "railing": rid, "path": [[0, 0], [6000, 0], [6000, 3000]], "flip": True}])
row = res(r).get("railing") or {}
check("railing path 9 m and flipped", r.get("applied") and abs((row.get("pathLength") or 0) - 9000) < 1 and row.get("flipped") is True, err(row))
r = edit("reset a sketched railing (follows Revit's CanReset)", [{"op": "railing_set", "railing": rid, "reset": True}])
if row.get("canReset"):
    check("reset applied where Revit allows it", r.get("applied") and "reset" in (res(r).get("changed") or []), err(res(r)))
else:
    check("reset refused where Revit does not allow it", not r.get("applied") and "cannot reset" in err(r), r.get("error"))
srail = (srow.get("railings") or [None])[0]
if srail:
    r = edit("new path on a stairs railing (refused)", [{"op": "railing_set", "railing": srail, "path": [[0, 0], [1000, 0]]}])
    check("hosted railing path refused", not r.get("applied") and "host" in err(r), r.get("error"))
else:
    SKIPPED.append("hosted railing refusal: the stairs had no railing")

sr2 = read("stairs_railings")
check("read back: a multistorey stairs, the path, the sketched railing", len(sr2.get("multistoryStairs") or []) == 1 and len(sr2.get("stairsPaths") or []) >= 1
      and any(x.get("id") == rid for x in sr2.get("railings") or []), err({k: len(sr2.get(k) or []) for k in ("multistoryStairs", "stairsPaths", "railings")}))
r = edit("dry run: another path type copy", [{"op": "stairs_path_type_set", "type": ptype, "duplicate_as": "MCP Path dry", "end_at_riser": True}], dry=True)
names = [x.get("name") for x in read("stairs_railings").get("stairsPathTypes") or []]
check("dry run leaves no type", "MCP Path dry" not in names, names)

print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("SUMMARY: ALL CHECKS OK" if not FAILED else "SUMMARY: NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
