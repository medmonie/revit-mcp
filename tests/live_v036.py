r"""Live test of 0.36.0 (phase 22, family creation) in a scratch project made by model_new (real edits, closed with its
changes discarded): a parametric embed plate (planes, labelled and equal dimensions, a solid and a void locked to the
planes, a material parameter, two types flexed), placed in the model and measured; replace; a revolution sleeve; refusals.
Family files are saved to %TEMP%\RevitMcpFamilies. Output tests\results\live_v036.txt.
"""
import json
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

FAILED = []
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


def edit(title, ops, expect_error=None, dry=False):
    try:
        res = call("edit", {"document_id": doc, "dry_run": dry, "operations": ops})
    except Exception as exc:
        res = {"applied": False, "error": str(exc)}
    out(title, res)
    err = res.get("error") if not (res.get("applied") or (dry and res.get("succeeded"))) else None
    if expect_error:
        check(f"{title} refused", bool(err) and expect_error.lower() in str(err).lower(), str(err)[:250])
        return None
    if err:
        FAILED.append(title)
        return None
    return [r.get("result") for r in res.get("results") or []]


def first(r):
    return (r or [{}])[0] or {}


def near(a, b, tol):
    return a is not None and b is not None and abs(a - b) <= tol


new = call("model_new", {"activate": True})
doc = new["documentId"]
for i in range(150):
    try:   # Revit stays busy while its 'allow editing' dialog is open: keep waiting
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





lv = read("list_levels")["levels"][0]["name"]
template = None
for cand in ("Metric Generic Model", "Generic Model"):
    try:
        res = call("edit", {"document_id": doc, "dry_run": True, "operations": [{"op": "family_create", "name": "MCP probe", "template": cand,
                    "solids": [{"profile": [[0, 0], [100, 0], [100, 100]], "to": 10}]}]})
        if res.get("succeeded") or res.get("applied") or not res.get("error"):
            template = cand
            break
    except Exception as exc:
        print("template", cand, ":", str(exc)[:200], flush=True)
print("template:", template, flush=True)

plate = {"op": "family_create", "name": "MCP Embed Plate", "template": template,
         "parameters": [{"name": "W", "type": "length", "value": 300}, {"name": "H", "type": "length", "value": 300},
                        {"name": "T", "type": "length", "value": 20}, {"name": "Plate Material", "type": "material", "group": "materials"}],
         "planes": [{"name": "Left", "axis": "x", "offset": -150}, {"name": "Right", "axis": "x", "offset": 150},
                    {"name": "Front", "axis": "y", "offset": -150}, {"name": "Back", "axis": "y", "offset": 150},
                    {"name": "Bottom", "axis": "z", "offset": 0}, {"name": "Top", "axis": "z", "offset": 20}],
         "dimensions": [{"planes": ["Left", "Right"], "parameter": "W"}, {"planes": ["Front", "Back"], "parameter": "H"},
                        {"planes": ["Bottom", "Top"], "parameter": "T"},
                        {"planes": ["Left", "Center (Left/Right)", "Right"], "equal": True, "at": -900},
                        {"planes": ["Front", "Center (Front/Back)", "Back"], "equal": True, "at": -900}],
         "solids": [{"kind": "extrusion", "profile": [[-150, -150], [150, -150], [150, 150], [-150, 150]], "from": 0, "to": 20,
                     "material": "Plate Material", "label": "plate"},
                    {"kind": "extrusion", "void": True, "profile": [[-20, -20], [20, -20], [20, 20], [-20, 20]], "from": -10, "to": 40, "label": "hole"}],
         "types": [{"name": "PL 300x300x20", "values": {"W": 300, "H": 300, "T": 20}}, {"name": "PL 400x250x25", "values": {"W": 400, "H": 250, "T": 25}}]}
if template:
    r = edit("family_create: embed plate, 2 types", [plate], dry=False)
    res = first(r)
    out("family_create result", res, 6000)
    flex = {f["type"]: f for f in res.get("flex") or []}
    check("built, flexed, saved and loaded", res.get("status") == "built, flexed, saved and loaded" and res.get("loaded") is True, str(res.get("status")))
    check("faces locked to the planes", (res.get("faceLocks") or 0) >= 6, str(res.get("faceLocks")))
    big = flex.get("PL 400x250x25") or {}
    check("type 400x250x25 flexes to 400 x 250 x 25", big.get("ok") is True and big.get("size") and near(big["size"][0], 400, 0.5)
          and near(big["size"][1], 250, 0.5) and near(big["size"][2], 25, 0.5), json.dumps(big))
    check("every type passed", all(f.get("ok") for f in flex.values()) and len(flex) == 2, json.dumps(list(flex.keys())))
    fp = edit("family_place the 400x250x25 plate", [{"op": "family_place", "category": "generic_models", "type": "MCP Embed Plate : PL 400x250x25", "level": lv, "points": [[5000, 5000]]}])
    pid = (first(fp).get("ids") or [None])[0]
    if pid:
        b = read("get_element", {"id": pid, "include_type": False}).get("box") or {}
        check("placed plate is 400 x 250 x 25 in the model", near(b["max"][0] - b["min"][0], 400, 0.5) and near(b["max"][1] - b["min"][1], 250, 0.5)
              and near(b["max"][2] - b["min"][2], 25, 0.5), str(b))
    edit("family_create same name (refused)", [{**plate}], expect_error="already has a family")
    r = edit("family_create replace: types 500x500x30 only", [{**plate, "replace": True, "types": [{"name": "PL 500x500x30", "values": {"W": 500, "H": 500, "T": 30}}]}])
    check("replaced and loaded", first(r).get("loaded") is True and [f["type"] for f in first(r).get("flex") or []] == ["PL 500x500x30"], json.dumps(first(r).get("flex")))
    r = edit("family_create: revolution (a 100 OD, 80 ID sleeve, 200 long)", [{"op": "family_create", "name": "MCP Sleeve", "template": template,
             "solids": [{"kind": "revolution", "plane": "front", "profile": [[40, 0], [50, 0], [50, 200], [40, 200]], "axis": [[0, 0], [0, 100]]}]}])
    res = first(r)
    sz = ((res.get("flex") or [{}])[0]).get("size")
    check("sleeve built: 100 x 100 x 200", res.get("loaded") is True and sz and near(sz[0], 100, 0.5) and near(sz[2], 200, 0.5), json.dumps(res.get("flex")))
    try:
        bad = call("edit", {"document_id": doc, "operations": [{**plate, "name": "MCP Bad", "dimensions": [{"planes": ["Left", "Nowhere"], "parameter": "W"}]}]})
    except Exception as exc:
        bad = {"error": str(exc)}
    out("family_create unknown plane (fails after the commit, nothing loaded)", bad, 1500)
    br = ((bad.get("results") or [{}])[0] or {}).get("result") or {}
    check("unknown plane: family not built or loaded, reason given", "unknown plane" in json.dumps(bad).lower() and br.get("loaded") is not True, str(br.get("error") or bad.get("error"))[:200])
    edit("family_create bad template (refused)", [{**plate, "name": "MCP Bad2", "template": "No Such Template"}], expect_error="no family template")
    fi = read("family_inspect", {"family": "MCP Embed Plate"})
    out("family_inspect MCP Embed Plate", fi, 3000)
else:
    FAILED.append("no generic model family template found")

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
check("scratch closed, nothing saved", cl.get("discardedChanges") is True, json.dumps(cl))
print("\nALL CHECKS AS EXPECTED" if not FAILED else "\nNOT AS EXPECTED: " + "; ".join(FAILED))
sys.exit(1 if FAILED else 0)
