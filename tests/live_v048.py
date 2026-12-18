r"""0.48.0 in Revit (2024 or 2027): phase 24 gaps G8 to G10. A bar in a structural floor constrained to a host face at a
given distance and released again; analytical nodes and a link type with given fixity, an analytical link between two
members' nodes; an opening in an analytical panel; load usages and natures, a combination tagged with usages; a steel
beam coped around another (when the template has a steel framing type). Everything runs in a new scratch project
(model_new) that is left open and never saved. Test values only. Output tests\results\live_v048.txt.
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


check("bridge 0.48.x", str(P.get("bridgeVersion")).startswith("0.48"), P.get("bridgeVersion"))
REV = str(P.get("revitVersion") or "")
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

views = call("list_views", {"limit": 500}).get("views") or []
plans = [v for v in views if v.get("type") in ("EngineeringPlan", "FloorPlan")]
check("the scratch has a plan view", bool(plans), [v.get("name") for v in views][:10])
plan = plans[0]["name"]
levels = call("list_levels")["levels"]
L0 = levels[0]["name"]
wtypes = call("list_types", {"category": "walls", "limit": 200}).get("types") or []
wtype = next((t for t in wtypes if "basic" in (t.get("family") or "").lower()), wtypes[0])["type"]
ftypes = call("list_types", {"category": "floors", "limit": 200}).get("types") or []
ftype = ftypes[0]["type"] if ftypes else None

L0 = levels[0]["name"]
ftypes = call("list_types", {"category": "floors", "limit": 200}).get("types") or []
ftype = ftypes[0]["type"] if ftypes else None

# ---------------------------------------------------------------- G8 rebar constraints
r = edit("structural floor", [{"op": "floor_create", "type": ftype, "level": L0, "structural": True,
                               "boundary": [[0, 0], [6000, 0], [6000, 4000], [0, 4000]]}])
fl = res(r).get("id")
check("floor made", bool(fl), err(r)[:400])
lr = call("list_reinforcement_types", {"limit": 500})
bars = sorted(lr.get("barTypes") or [], key=lambda b: abs((b.get("diameterMm") or 99) - 12))
bar = bars[0]["name"] if bars else None
print("bar type:", bar, flush=True)
r = edit("a straight bar in the floor", [{"op": "rebar_from_curves", "host": fl, "bar": bar,
                                          "bars": [{"points": [[500, 2000, -50], [5500, 2000, -50]]}]}])
rb = ((res(r).get("items") or [{}])[0]).get("id")
check("bar made", bool(rb), err(r)[:400])
rc = call("rebar_constraints", {"ids": [rb], "candidates": True})
out("rebar_constraints", rc, 6000)
handles = ((rc.get("rebars") or [{}])[0]).get("handles") or []
check("handles listed", len(handles) >= 2, [h.get("handle") for h in handles])
pick = None
for h in handles:
    cands = h.get("candidates") if isinstance(h.get("candidates"), list) else []
    hf = [c for c in cands if c and c.get("target") == "host_face" and c.get("normal")]
    for cand in hf:
        if sum(1 for o in hf if o.get("normal") == cand.get("normal")) == 1:
            pick = (h["handle"], cand["normal"], cand["index"], hf)
            break
    if pick:
        break
check("a host face candidate with a distinct normal exists", bool(pick), pick and pick[:3])
if pick:
    hname, normal, idx, hf = pick
    r = edit(f"constrain {hname} to the host face with normal {normal} at 60", [{"op": "rebar_constraint_set", "rebar": rb, "handle": hname, "target": "host_face", "normal": normal, "distance": 60}])
    pref = res(r).get("preferred") or {}
    check("preferred is that host face", r.get("applied") and pref.get("target") == "host_face" and pref.get("normal") == normal, err(r)[:600])
    check("distance 60 kept", near(abs(pref.get("distance") or 0), 60, 0.5), pref)
    rc2 = call("rebar_constraints", {"ids": [rb]})
    h2 = next((h for h in ((rc2.get("rebars") or [{}])[0]).get("handles") or [] if h.get("handle") == hname), {})
    check("read back the preferred constraint", (h2.get("preferred") or {}).get("normal") == normal, h2)
    if len(hf) > 1:
        r = edit("two host faces match without normal (refused with the list)", [{"op": "rebar_constraint_set", "rebar": rb, "handle": hname, "target": "host_face"}])
        check("ambiguous refused", not r.get("applied") and "normal" in err(r), err(r)[:400])
    r = edit(f"same by candidate index {idx}", [{"op": "rebar_constraint_set", "rebar": rb, "handle": hname, "target": "host_face", "candidate": idx}])
    check("candidate index accepted", r.get("applied") and (res(r).get("preferred") or {}).get("normal") == normal, err(r)[:400])
    r = edit("remove the preferred constraint", [{"op": "rebar_constraint_set", "rebar": rb, "handle": hname, "remove": True}])
    check("removed", r.get("applied") and res(r).get("removed"), err(r)[:300])
    rc3 = call("rebar_constraints", {"ids": [rb]})
    h3 = next((h for h in ((rc3.get("rebars") or [{}])[0]).get("handles") or [] if h.get("handle") == hname), {})
    check("no preferred constraint after remove", not h3.get("preferred"), h3)
    r = edit("other_rebar without target_element (refused)", [{"op": "rebar_constraint_set", "rebar": rb, "handle": hname, "target": "other_rebar"}])
    check("other_rebar needs target_element", not r.get("applied") and "target_element" in err(r), err(r)[:300])
r = edit("unknown handle (refused)", [{"op": "rebar_constraint_set", "rebar": rb, "handle": "No Such Handle", "target": "host_face"}])
check("unknown handle refused with the list", not r.get("applied") and "Handles:" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G9 analytical links, link types, openings
Z = 3000
r = edit("two analytical members and a panel", [
    {"op": "analytical_member_create", "start": [0, 0, Z], "end": [5000, 0, Z]},
    {"op": "analytical_member_create", "start": [5000, 500, Z], "end": [9000, 500, Z]},
    {"op": "analytical_panel_create", "points": [[0, 2000, Z], [6000, 2000, Z], [6000, 6000, Z], [0, 6000, Z]], "thickness": 200}])
check("analytical elements made", r.get("applied"), err(r)[:400])
pan = res(r, 2).get("id")
al = call("analytical_links")
out("analytical_links", al, 4000)
nodes = (al.get("nodes") or {}).get("items") or []
check("analytical nodes listed", len(nodes) >= 4, (al.get("nodes") or {}).get("count"))
ltypes = al.get("linkTypes") or []
print("link types:", [t.get("name") for t in ltypes], flush=True)
if ltypes:
    r = edit("link type (duplicate, rotations released)", [{"op": "analytical_link_type_set", "name": "MCP 048 Link", "duplicate_from": ltypes[0]["name"],
                                                            "tx": "fixed", "ty": "fixed", "tz": "fixed", "rx": "released", "ry": "released", "rz": "released"}])
    fx = res(r).get("fixity") or {}
    check("link type made with the fixity", r.get("applied") and res(r).get("created") and fx.get("rx") == "Released" and fx.get("tx") == "Fixed", err(r)[:400])
    r = edit("analytical link between the members' nodes", [{"op": "analytical_link_create", "type": "MCP 048 Link",
                                                              "links": [{"start": [5000, 0, Z], "end": [5000, 500, Z]}]}])
    lk = (res(r).get("links") or [{}])[0]
    check("link made", r.get("applied") and lk.get("id"), err(r)[:500])
    al2 = call("analytical_links")
    check("analytical_links shows it", any(x.get("id") == lk.get("id") and x.get("type") == "MCP 048 Link" for x in al2.get("links") or []), json.dumps(al2.get("links"))[:400])
    r = edit("same node twice (refused)", [{"op": "analytical_link_create", "type": "MCP 048 Link", "links": [{"start": [5000, 0, Z], "end": [5000, 0, Z]}]}])
    check("same node refused", not r.get("applied") and "same node" in err(r), err(r)[:300])
else:
    check("the template has an analytical link type", False, "none: link type and link not tested")
r = edit("no node near the point (refused)", [{"op": "analytical_link_create", "links": [{"start": [20000, 20000, Z], "end": [5000, 0, Z]}]}])
check("far point refused", not r.get("applied") and "no analytical node" in err(r), err(r)[:300])
r = edit("opening in the panel", [{"op": "analytical_opening_create", "panel": pan, "points": [[1000, 3000, Z], [2000, 3000, Z], [2000, 4000, Z], [1000, 4000, Z]]}])
check("opening made", r.get("applied") and res(r).get("panelOpenings") == 1, err(r)[:400])
am = call("analytical_model")
pp = next((x for x in (am.get("panels") or {}).get("items") or [] if x.get("id") == pan), {})
check("analytical_model counts 1 opening", pp.get("openings") == 1, pp)
r = edit("opening outside the panel (refused)", [{"op": "analytical_opening_create", "panel": pan, "points": [[10000, 3000, Z], [11000, 3000, Z], [11000, 4000, Z]]}])
check("outside opening refused", not r.get("applied") and "not valid" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G9 load usages and natures
r = edit("usages and a nature", [{"op": "load_usage_create", "names": ["MCP 048 Usage A", "MCP 048 Usage B"]},
                                 {"op": "load_nature_create", "names": ["MCP 048 Nature"]}])
check("usages and nature made", r.get("applied") and len(res(r).get("items") or []) == 2, err(r)[:400])
r = edit("case with the nature, combination with usages", [
    {"op": "load_case_create", "name": "MCP 048 Case", "category": "dead", "nature": "MCP 048 Nature"},
    {"op": "load_combination_create", "name": "MCP 048 Combo", "components": [{"case": "MCP 048 Case", "factor": 1.4}], "usages": ["MCP 048 Usage A", "MCP 048 Usage B"]}])
check("combination carries 2 usages", r.get("applied") and sorted(res(r, 1).get("usages") or []) == ["MCP 048 Usage A", "MCP 048 Usage B"], err(r)[:500])
ll = call("list_loads")
check("list_loads lists the usages and the nature", "MCP 048 Usage B" in (ll.get("usages") or []) and "MCP 048 Nature" in (ll.get("natures") or []), json.dumps({k: ll.get(k) for k in ("usages", "natures")}))
r = edit("same usage again (refused)", [{"op": "load_usage_create", "names": ["MCP 048 Usage A"]}])
check("existing usage refused", not r.get("applied") and "already exists" in err(r), err(r)[:300])
r = edit("same usage with skip", [{"op": "load_usage_create", "names": ["MCP 048 Usage A"], "if_exists": "skip"}])
check("skip accepted", r.get("applied") and (res(r).get("items") or [{}])[0].get("skipped"), err(r)[:300])
r = edit("unknown usage on a combination (refused)", [{"op": "load_combination_create", "name": "MCP 048 Bad", "components": [{"case": "MCP 048 Case", "factor": 1}], "usages": ["Nope"]}])
check("unknown usage refused", not r.get("applied") and "No load usage" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G10 steel copes
fr = call("list_types", {"category": "framing", "limit": 500}).get("types") or []
STEEL = ("w-", "wide flange", "ub", "universal", "hea", "heb", "ipe", "hss", "channel", "steel", "w ", "w1", "w2")
steel = [t for t in fr if "concrete" not in (t.get("family", "") + t.get("type", "")).lower()
         and any(k in (t.get("family", "") + " " + t.get("type", "")).lower() for k in STEEL)]
print("framing types:", [(t.get("family"), t.get("type")) for t in fr][:20], flush=True)
if steel:
    st = steel[0]
    r = edit("two steel beams (main and secondary)", [{"op": "beam_create", "type": str(st["id"]), "level": L0, "z_offset": 3000,
                                                        "beams": [{"start": [0, 10000], "end": [8000, 10000]}, {"start": [4000, 6000], "end": [4000, 10000]}]}])
    ids = res(r).get("ids") or []
    check("steel beams made", r.get("applied") and len(ids) == 2, err(r)[:400])
    if len(ids) == 2:
        main, sec = ids
        r = edit("cope the secondary around the main, distance 15", [{"op": "steel_coping_set", "ids": [sec], "cutters": [main], "distance": 15}])
        it = (res(r).get("items") or [{}])[0]
        check("secondary coped by the main", r.get("applied") and it.get("copedBy") == [main], err(r)[:400])
        check("coping distance 15", near(it.get("copingDistance"), 15, 0.5), it)
        r = edit("remove a cope that is not there (refused)", [{"op": "steel_coping_set", "ids": [main], "cutters": [sec], "mode": "remove"}])
        check("missing cope refused", not r.get("applied") and "no cope" in err(r), err(r)[:300])
        r = edit("set [] clears the copes", [{"op": "steel_coping_set", "ids": [sec], "mode": "set", "cutters": []}])
        check("copes cleared", r.get("applied") and ((res(r).get("items") or [{}])[0]).get("copedBy") == [], err(r)[:300])
else:
    print("No steel framing type in this template: copes not tested live.", flush=True)
r = edit("cope a floor (refused)", [{"op": "steel_coping_set", "ids": [fl], "cutters": [fl]}])
check("non-framing refused", not r.get("applied") and "not a beam or column" in err(r), err(r)[:300])

print("\nSUMMARY:", "ALL CHECKS OK" if not FAILED else f"{len(FAILED)} NOT AS EXPECTED: {FAILED}", flush=True)
print("The scratch project is left open and unsaved: close it without saving.", flush=True)
