r"""Live test of 0.38.0 (phase 20 leftovers) in scratch projects made by model_new (closed discarding changes):
ordinate / baseline dimension strings, arc length dimensions (Revit 2027; refused on 2024), and acquire / publish
coordinates with a linked model. The link source is a scratch saved once to tests\results\mcp_link_src_<year>.rvt
(a throwaway file made by this test). Output tests\results\live_v038.txt.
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



def wait_edit(d):
    for i in range(150):
        try:   # Revit stays busy while its 'allow editing' dialog is open: keep waiting
            if call("get_edit_permission", timeout=60).get("editingAllowed"):
                return
        except Exception as exc:
            print("waiting for Revit:", str(exc)[:120], flush=True)
        if i == 0:
            print("Asking for edit permission: click Yes in Revit ...", flush=True)
            try:
                call("edit", {"document_id": d, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "probe"}]}, timeout=60)
            except Exception as exc:
                print("probe:", exc, flush=True)
        time.sleep(2)


RES = HERE / "results"
RES.mkdir(exist_ok=True)
LINK_FILE = str(RES / f"mcp_link_src_{REVIT}.rvt")

# ------------------------------------------------------------------ link source: a scratch at east 5000, north 3000
src = call("model_new", {"activate": True})
for d in call("list_documents").get("documents", []):   # a link source left open by an earlier run
    if "mcp_link_src" in str(d.get("path", "")) and not d.get("active"):
        try:
            call("model_close", {"document_id": d["documentId"], "discard_changes": True})
        except Exception as exc:
            print("could not close an earlier link source:", exc, flush=True)
doc = src["documentId"]
wait_edit(doc)
edit("link source: project position east 5000, north 3000", [{"op": "shared_coordinates", "action": "set_position", "confirm": "set_position",
     "east": 5000, "north": 3000, "elevation": 0, "angle": 0}])
edit("link source: save_as to tests/results", [{"op": "save_as", "path": LINK_FILE, "overwrite": True}])
check("link source saved", Path(LINK_FILE).exists(), LINK_FILE)
src_doc = doc

# ------------------------------------------------------------------ host scratch
new = call("model_new", {"activate": True})
doc = new["documentId"]
wait_edit(doc)
# save_as gives the model a new path, so its documentId changes: find it again by title
docs = call("list_documents").get("documents", [])
src_doc = next((d["documentId"] for d in docs if "mcp_link_src" in str(d.get("title", "")) or "mcp_link_src" in str(d.get("path", ""))), src_doc)
cl = call("model_close", {"document_id": src_doc})
check("link source closed", bool(cl.get("closed")), json.dumps(cl))
lv = read("list_levels")["levels"][0]["name"]
wt = next((t for t in read("list_types", {"category": "walls"}).get("types", []) if t.get("family") == "Basic Wall"), None)

# ------------------------------------------------------------------ ordinate and baseline strings
r = edit("three walls along x", [{"op": "wall_create", "type": str(wt["id"]), "level": lv, "height": 3000,
         "walls": [{"start": [0, 0], "end": [0, 3000]}, {"start": [2000, 0], "end": [2000, 3000]}, {"start": [5000, 0], "end": [5000, 3000]}]}])
walls = first(r).get("ids") or []
r = edit("dimension_elements x with string_type ordinate", [{"op": "dimension_elements", "ids": walls, "direction": "x", "include_grids": False,
         "string_type": "ordinate"}])
d1 = ((first(r).get("created") or [{}])[0]).get("id")
t1 = read("get_element", {"id": d1}) if d1 else {}
tn = json.dumps(t1.get("type") or t1.get("typeName") or "")
check("ordinate dimension made with an Ordinate copy of the type", bool(d1) and "Ordinate" in tn, tn)
r = edit("dimension_rotated 0 deg with string_type ordinate again (reuses the copy)", [{"op": "dimension_rotated", "ids": walls, "angle": 0,
         "include_grids": False, "string_type": "ordinate", "offset": 3000}])
d2 = first(r).get("id")
t2 = read("get_element", {"id": d2}) if d2 else {}
check("second ordinate dimension uses the same type", bool(d2) and json.dumps(t2.get("type") or t2.get("typeName") or "") == tn, json.dumps(t2.get("type") or t2.get("typeName")))
r = edit("dimension_elements x with string_type baseline", [{"op": "dimension_elements", "ids": walls, "direction": "x", "include_grids": False,
         "string_type": "baseline", "offset": 4500}])
d3 = ((first(r).get("created") or [{}])[0]).get("id")
t3 = read("get_element", {"id": d3}) if d3 else {}
check("baseline dimension made", bool(d3) and "Baseline" in json.dumps(t3.get("type") or t3.get("typeName") or ""), json.dumps(t3.get("type") or t3.get("typeName")))
edit("string_type wrong (refused)", [{"op": "dimension_elements", "ids": walls, "direction": "x", "string_type": "chain"}], expect_error="string_type")

# ------------------------------------------------------------------ arc length
r = edit("an arc detail line (chord 4000, rise 1500)", [{"op": "detail_lines_create", "lines": [{"start": [0, 8000], "end": [4000, 8000], "mid": [2000, 9500]}]}])
arc = (first(r).get("ids") or [None])[0]
r = edit("a curved wall", [{"op": "wall_create", "type": str(wt["id"]), "level": lv, "height": 3000,
         "walls": [{"start": [8000, 8000], "end": [14000, 8000], "mid": [11000, 10000]}]}])
cwall = (first(r).get("ids") or [None])[0]
if REVIT.startswith("2027"):
    r = edit("dimension_arc_length on the arc line", [{"op": "dimension_arc_length", "arc": arc}])
    a = first(r)
    check("arc length dimension equals the arc's length", near(a.get("value"), a.get("arcLength"), 1) and (a.get("arcLength") or 0) > 4000, json.dumps(a))
    r = edit("dimension_arc_length on the curved wall", [{"op": "dimension_arc_length", "arc": cwall, "offset": 1500}])
    a = first(r)
    check("arc length dimension on the curved wall", bool(a.get("id")) and (a.get("value") or 0) > 6000, json.dumps(a))
    edit("dimension_arc_length on a straight wall (refused)", [{"op": "dimension_arc_length", "arc": walls[0]}], expect_error="arc")
else:
    edit("dimension_arc_length on 2024 (refused)", [{"op": "dimension_arc_length", "arc": arc}], expect_error="2027")

# ------------------------------------------------------------------ acquire / publish with a link
r = edit("revit_link the source at origin", [{"op": "revit_link", "path": LINK_FILE, "placement": "origin", "pin": False}])
link = first(r).get("id")
check("link placed", bool(link), json.dumps(first(r)))
r = edit("acquire coordinates from the link", [{"op": "shared_coordinates", "action": "acquire", "confirm": "acquire", "link": link}])
a = first(r).get("after") or {}
check("host takes the link's position (east 5000, north 3000)", near(a.get("east"), 5000, 1) and near(a.get("north"), 3000, 1), json.dumps(first(r)))
gc = read("get_coordinates", {"link": link})
check("after acquire, host and link agree", gc.get("sharedCoordinatesAgree") is True, json.dumps(gc.get("alignment")))
# publish: a second host scratch at 0, 0 with the same file linked at its origin (not by shared coordinates). The two
# disagree until this host's coordinates are published to the link. (A link already sharing coordinates follows moves.)
call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
check("first host closed, nothing saved", cl.get("discardedChanges") is True, json.dumps(cl))
new = call("model_new", {"activate": True})
doc = new["documentId"]
wait_edit(doc)
r = edit("revit_link the source at origin (second host)", [{"op": "revit_link", "path": LINK_FILE, "placement": "origin"}])
link = first(r).get("id")
gc = read("get_coordinates", {"link": link})
check("before publish: host (0, 0) and link (5000, 3000) disagree", gc.get("sharedCoordinatesAgree") is False, json.dumps(gc.get("alignment")))
r = edit("publish coordinates to the link", [{"op": "shared_coordinates", "action": "publish", "confirm": "publish", "link": link}])
ll = (first(r).get("linkLocation") or {})
out("publish: link location before / after", ll)
check("link location moved from east 5000 to the host's 0", near((ll.get("before") or {}).get("east"), 5000, 1) and near((ll.get("after") or {}).get("east"), 0, 1), json.dumps(ll))
gc = read("get_coordinates", {"link": link})
check("after publish, host and link agree on shared coordinates", gc.get("sharedCoordinatesAgree") is True, json.dumps(gc.get("alignment")))
edit("publish without confirm (refused)", [{"op": "shared_coordinates", "action": "publish", "link": link}], expect_error="confirm")

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
check("scratch closed, nothing saved", cl.get("discardedChanges") is True, json.dumps(cl))
print("\nALL CHECKS AS EXPECTED" if not FAILED else "\nNOT AS EXPECTED: " + "; ".join(FAILED))
sys.exit(1 if FAILED else 0)
