r"""Live test of 0.32.0 (phase 7 rest): rebar in a sloped beam, a curved beam and a slanted column; bars along given
centrelines (planar set and free form); on Revit 2027 crank types, cranks and a numbering schema (refused on 2024).

Real edits only on a detached copy from Desktop\New folder\detached\detached (opened by the bridge, edited far from the
existing model, closed WITHOUT saving). Output tests\results\live_v032_<revit>.txt.
"""
import json
import math
import re
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

FOLDER = r"C:\Users\mohamed.hamed\Desktop\New folder\detached\detached"
FAILED, SKIPPED = [], []
conn = bridge_client.pin()
REVIT = str(bridge_client.call("ping", connection=conn).get("revitVersion"))
print("Revit", REVIT, flush=True)
doc = None


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def read(m, p=None, timeout=900):
    return call(m, {**(p or {}), "document_id": doc}, timeout=timeout)


def out(title, v, limit=3000):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {detail}", flush=True)
    if not ok:
        FAILED.append(title)


def edit(title, ops, expect_error=None):
    try:
        res = call("edit", {"document_id": doc, "dry_run": False, "operations": ops})
    except Exception as exc:
        res = {"applied": False, "error": str(exc)}
    out(title, res)
    err = res.get("error") if not res.get("applied") else None
    if expect_error:
        check(f"{title} refused", bool(err) and expect_error.lower() in str(err).lower(), str(err)[:300])
        return None
    if err:
        FAILED.append(title)
        return None
    return [r.get("result") for r in res.get("results") or []]


def first(r):
    return (r or [{}])[0] or {}


# ------------------------------------------------------------------ open a structural detached copy
files = call("model_files", {"folder": FOLDER}).get("files") or []
print("detached copies:", [(f.get("file"), f.get("revitVersion"), f.get("savedInLaterVersion")) for f in files], flush=True)
files = [f for f in files if not f.get("savedInLaterVersion")]
pick = next((f for f in files if "-S-" in (f.get("file") or "")), files[0] if files else None)
if not pick:
    raise SystemExit("No model in the detached folder.")
opened = call("model_open", {"path": pick["path"], "activate": True}, timeout=1800)
out("model_open", opened)
doc = opened["documentId"]
if not opened.get("active") or opened.get("alreadyOpen"):
    raise SystemExit("The detached copy did not open as a new, active model; nothing edited.")
for i in range(150):
    try:
        if call("get_edit_permission", timeout=60).get("editingAllowed"):
            break
    except Exception as exc:
        print("waiting for Revit:", str(exc)[:120], flush=True)
    if i == 0:
        print("Asking for edit permission: click Yes in Revit ...", flush=True)
        try:
            call("edit", {"document_id": doc, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "probe"}]}, timeout=60)
        except Exception as exc:
            print("probe:", exc, flush=True)
    time.sleep(2)

lv = sorted(read("list_levels")["levels"], key=lambda l: l.get("elevation", 0))[0]
E = lv["elevation"]
conc = lambda ts: [t for t in ts if "concrete" in (t["family"] + " " + t["type"]).lower()]
beams = conc(read("list_types", {"category": "framing"}).get("types") or [])
cols = conc(read("list_types", {"category": "columns"}).get("types") or [])
bars = (read("list_reinforcement_types").get("barTypes") or [])
print("concrete beam types:", beams[:3], "column types:", cols[:3], flush=True)
print("bar types:", [(b.get("name"), b.get("diameterMm") or b.get("diameter")) for b in bars][:12], flush=True)
dia = lambda b: b.get("diameterMm") or b.get("diameter") or 0
def bar_near(mm):
    return min(bars, key=lambda b: abs(dia(b) - mm))["name"] if bars else None
B16, B10 = bar_near(16), bar_near(10)
if not beams or not cols or not B16:
    raise SystemExit("This copy lacks concrete beam / column types or bar types; nothing to test.")

X, Y = 200000, 200000
mk = edit("a sloped beam, a curved beam and a slanted column far from the model", [
    {"op": "beam_create", "type": str(beams[0]["id"]), "level": lv["name"], "z_justification": "center",
     "beams": [{"start": [X, Y, E + 3000], "end": [X + 6000, Y, E + 4500]}, {"start": [X, Y + 8000, E + 3000], "end": [X + 6000, Y + 8000, E + 3000], "mid": [X + 3000, Y + 9500, E + 3000]}]},
    {"op": "column_create", "type": str(cols[0]["id"]), "level": lv["name"], "slanted": [{"base": [X + 12000, Y, E], "top": [X + 13500, Y, E + 3500]}]}])
ids_b = (mk[0] or {}).get("ids") or [] if mk else []
col = ((mk[1] or {}).get("ids") or [None])[0] if mk else None
sloped, curved = (ids_b + [None, None])[:2]
check("both beams and the slanted column made", sloped and curved and col, json.dumps(mk)[:300] if mk else "")

common = {"bottom_bar": B16, "bottom_count": 3, "top_bar": B16, "top_count": 2, "stirrup": B10, "stirrup_spacing": 150, "cover": 40, "ends": "none"}
if sloped:
    r = edit("rebar_beam on the sloped beam", [{"op": "rebar_beam", "ids": [sloped], **common}])
    it = (first(r).get("items") or [{}])[0]
    check("sloped beam: bars and stirrups along its 14.04 degree axis", abs((it.get("slopeDeg") or 0) - math.degrees(math.atan(1500 / 6000))) < 0.2 and len(it.get("rebarIds") or []) == 3, json.dumps(it)[:400])
if curved:
    r = edit("rebar_beam on the curved beam", [{"op": "rebar_beam", "ids": [curved], **common, "end_zone": 900, "end_spacing": 100}])
    it = (first(r).get("items") or [{}])[0]
    n_st = len(it.get("rebarIds") or []) - 5
    check("curved beam: 5 arc bars and stirrups along the arc", it.get("curved") is True and n_st > 30, json.dumps({k: it.get(k) for k in ("radius", "stirrups", "centrelineLengthMm")}))
    edit("curved beam with ends anchor (refused)", [{"op": "rebar_beam", "ids": [curved], **{**common, "ends": "anchor", "anchorage_d": 40, "bend_leg": 300, "lap_d": 50}}], expect_error="curved")
if col:
    r = edit("rebar_column on the slanted column", [{"op": "rebar_column", "ids": [col], "bar": B16, "tie": B10, "bars_x": 3, "bars_y": 3,
              "tie_spacing": 200, "cover": 40, "top": "none", "bottom": "none"}])
    check("slanted column reinforced", bool(first(r).get("items") or first(r).get("columns")), json.dumps(first(r))[:300])

# ------------------------------------------------------------------ bars along given centrelines
planar_id = None
if sloped:
    r = edit("rebar_from_curves: a U bar in the sloped beam, 4 of them over 300", [{"op": "rebar_from_curves", "host": sloped, "bar": B10,
              "bars": [{"points": [[X + 1000, Y - 80, E + 3250 - 150], [X + 1000, Y - 80, E + 3250 + 150], [X + 1000, Y + 80, E + 3250 + 150], [X + 1000, Y + 80, E + 3250 - 150]],
                        "count": 4, "length": 300}]}])
    it = (first(r).get("items") or [{}])[0]
    planar_id = it.get("id")
    check("planar set of 4", it.get("kind") == "planar set" and it.get("bars") == 4, json.dumps(it))
if col:
    pts = []
    for k in range(25):
        t = k / 24
        a = k * math.pi / 3
        pts.append([X + 12000 + 1500 * t + 100 * math.cos(a), Y + 100 * math.sin(a), E + 300 + 2900 * t])
    r = edit("rebar_from_curves: a spiral inside the slanted column (not planar)", [{"op": "rebar_from_curves", "host": col, "bar": B10, "bars": [{"points": pts}]}])
    it = (first(r).get("items") or [{}])[0]
    check("free-form bar", it.get("kind") == "free form", json.dumps(it))
    edit("count on a non-planar bar (refused)", [{"op": "rebar_from_curves", "host": col, "bar": B10, "bars": [{"points": pts, "count": 3, "length": 300}]}], expect_error="free-form")

# ------------------------------------------------------------------ Revit 2027: cranks, numbering schema
if REVIT == "2027":
    ct = edit("crank type 1:10, length 20 d, offset 2 d", [{"op": "crank_type_create", "name": "MCP Crank 1-10", "ratio": 10, "length_multiplier": 20, "offset_multiplier": 2}])
    check("crank type with ratio 10", first(ct).get("ratio") == 10, json.dumps(first(ct)))
    edit("crank type 1:6, offset 1 d (Revit cannot form it on a T16)", [{"op": "crank_type_create", "name": "MCP Crank 1-6 tight", "ratio": 6, "length_multiplier": 10, "offset_multiplier": 1}])
    straight = edit("a long straight bar in the sloped beam for cranks", [{"op": "rebar_from_curves", "host": sloped, "bar": B16,
                    "bars": [{"points": [[X + 300, Y, E + 3000 + 75], [X + 5700, Y, E + 3000 + 1425]]}]}]) if sloped else None
    straight_id = ((first(straight).get("items") or [{}])[0]).get("id")
    if straight_id:
        edit("a crank Revit cannot form (refused)", [{"op": "rebar_crank_set", "ids": [straight_id], "end": "start", "crank_type": "MCP Crank 1-6 tight"}], expect_error="cannot form")
        cs = edit("crank at both ends of the straight bar, straight part 200", [{"op": "rebar_crank_set", "ids": [straight_id], "end": "both", "crank_type": "MCP Crank 1-10", "straight_length": 200}])
        ends = ((first(cs).get("items") or [{}])[0]).get("ends") or []
        check("cranks on both ends with a 200 straight part", len(ends) == 2 and all(e.get("crankType") == "MCP Crank 1-10" and abs((e.get("straightLength") or 0) - 200) < 1 for e in ends), json.dumps(ends))
    edit("rebar filter for numbering", [{"op": "filter_create", "name": "MCP Rebar Numbering", "categories": ["rebar"]}])
    try:
        pr = call("edit", {"document_id": doc, "dry_run": True, "operations": [{"op": "numbering_schema_create", "name": "probe", "parameter": "?", "filter": "MCP Rebar Numbering"}]})
        probe = pr.get("error") or ""
    except Exception as exc:
        probe = str(exc)
    print("numbering probe:", probe[:400], flush=True)
    names = re.findall(r"Parameters: (.*?)\.\s*$", probe or "", re.S)
    choices = [x.strip() for x in names[0].split(",")] if names else []
    print("numbering parameters compatible with the filter:", choices, flush=True)
    pick = next((c for c in choices if c in ("Schedule Mark", "Rebar Number", "Mark")), choices[0] if choices else None)
    if pick:
        ns = edit(f"numbering schema into '{pick}'", [{"op": "numbering_schema_create", "name": "MCP Schema", "parameter": pick, "filter": "MCP Rebar Numbering", "priority": 5}])
        check("numbering schema made", first(ns).get("name") == "MCP Schema", json.dumps(first(ns)))
    else:
        SKIPPED.append("numbering schema: no parameter compatible with the rebar filter (" + (probe or "")[:200] + ")")
else:
    edit("crank type on Revit 2024 (refused)", [{"op": "crank_type_create", "name": "x", "ratio": 6}], expect_error="2027")
    edit("numbering schema on Revit 2024 (refused)", [{"op": "numbering_schema_create", "name": "x", "parameter": "y", "filter": "z"}], expect_error="2027")

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
check("detached copy closed, nothing saved", cl.get("discardedChanges") is True, json.dumps(cl))
print("\nSKIPPED:", "; ".join(SKIPPED) if SKIPPED else "none")
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED))
sys.exit(1 if FAILED else 0)
