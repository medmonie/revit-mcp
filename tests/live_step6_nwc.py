r"""Step 6 (Revit 2027): a real Navisworks file as a coordination model. Uses the active scratch project (it is never
saved): builds four walls if it has none, exports it to tests\results\nwc\mcp_walls.nwc, starts a second scratch,
links that NWC into it, reads coordination_models, overrides its colour / transparency / visibility in a 3D view,
reloads it and unloads it. Output tests\results\live_step6_nwc.txt.
"""
import json
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

NWC = HERE / "results" / "nwc"
FAILED = []
conn = bridge_client.pin()
P = bridge_client.call("ping", connection=conn)
print("Revit", P.get("revitVersion"), "bridge", P.get("bridgeVersion"), "active", P.get("activeModel"), flush=True)


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=3000):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:400]}", flush=True)
    if not ok:
        FAILED.append(title)


def wait_edit(doc):
    for i in range(150):
        try:
            if call("get_edit_permission", timeout=60).get("editingAllowed"):
                return
        except Exception as exc:
            print("waiting for Revit:", str(exc)[:120], flush=True)
        if i == 0:
            try:
                call("edit", {"document_id": doc, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "probe"}]}, timeout=60)
            except Exception as exc:
                print("probe:", exc, flush=True)
        time.sleep(2)


def edit(doc, title, ops):
    try:
        res = call("edit", {"document_id": doc, "dry_run": False, "operations": ops})
    except Exception as exc:
        res = {"applied": False, "error": str(exc)}
    out(title, res)
    return res


if str(P.get("revitVersion")) != "2027":
    raise SystemExit("Coordination models need Revit 2027.")
src = call("model_new", {"activate": True})["documentId"]
wait_edit(src)

lv = call("list_levels")["levels"][0]["name"]
wt = (call("list_types", {"category": "Walls"}).get("types") or [{}])[0]
loop = [{"start": [0, 0], "end": [8000, 0]}, {"start": [8000, 0], "end": [8000, 6000]},
        {"start": [8000, 6000], "end": [0, 6000]}, {"start": [0, 6000], "end": [0, 0]}]
edit(src, "four NON-structural walls", [{"op": "wall_create", "type": str(wt.get("id")), "level": lv, "height": 3000, "structural": False, "walls": loop}])
edit(src, "3D view for the export", [{"op": "view_3d_create", "name": "MCP NWC export"}])
vinfo = [v for v in call("list_views", {"type": "ThreeD"}).get("views") or [] if v.get("name") == "MCP NWC export"]
print("export view:", vinfo, flush=True)
cbc = call("count_by_category", {"view": "MCP NWC export"}).get("categories") or {}
cbc = {k: v for k, v in cbc.items() if k not in ("Cameras", "Section Box")}
print("model elements the export view shows with only non-structural walls:", cbc, flush=True)
if not cbc:
    e0 = edit(src, "export_nwc of a view that shows no model elements (refused, no empty file)",
              [{"op": "export_nwc", "folder": str(NWC), "name": "mcp_empty", "view": "MCP NWC export", "overwrite": True}])
    check("an export of a view showing nothing is refused", "shows no model elements" in json.dumps(e0) and not (NWC / "mcp_empty.nwc").exists(), str(e0.get("error"))[:300])
edit(src, "four STRUCTURAL walls (shown in a structural template's 3D view)", [{"op": "wall_create", "type": str(wt.get("id")), "level": lv, "height": 3000,
                                                                              "structural": True, "walls": [{"start": [x + 20000, y], "end": [ex + 20000, ey]} for (x, y), (ex, ey) in [(w["start"], w["end"]) for w in loop]]}])
cbc = call("count_by_category", {"view": "MCP NWC export"}).get("categories") or {}
print("model elements in the export view:", cbc, flush=True)
e = edit(src, "export_nwc", [{"op": "export_nwc", "folder": str(NWC), "name": "mcp_walls", "view": "MCP NWC export", "overwrite": True}])
f = NWC / "mcp_walls.nwc"
me = (((e.get("results") or [{}])[0].get("result")) or {}).get("modelElements")
check("NWC written with model elements", e.get("applied") and not e.get("postCommitFailed") and f.exists() and time.time() - f.stat().st_mtime < 300 and (me or 0) > 0, f"{f} {f.stat().st_size if f.exists() else 'missing'} bytes, modelElements {me}; postCommit {e.get('postCommit')} (close the .nwc in Navisworks before the run)")
new = call("model_new", {"activate": True})
host = new["documentId"]
wait_edit(host)
l = edit(host, "coordination_model_link (origin)", [{"op": "coordination_model_link", "path": str(f), "positioning": "origin"}])
check("NWC linked as a coordination model", l.get("applied"), l.get("error"))
v = edit(host, "3D view", [{"op": "view_3d_create", "name": "MCP coord view"}])
cm = call("coordination_models", {"view": "MCP coord view"})
out("coordination_models", cm)
models = cm.get("models") or cm.get("coordinationModels") or []
check("coordination_models lists it", any("mcp_walls" in json.dumps(m) for m in models), [m.get("name") for m in models])
name = next((m.get("name") for m in models if "mcp_walls" in json.dumps(m)), "mcp_walls")
cats = next((m.get("categories") for m in models if "mcp_walls" in json.dumps(m)), None)
print("categories inside the NWC:", cats, flush=True)
o = edit(host, "override colour + transparency", [{"op": "coordination_model_override", "model": name, "view": "MCP coord view", "color": [255, 0, 0], "transparency": 40}])
check("colour / transparency override applied", o.get("applied"), o.get("error"))
cm2 = call("coordination_models", {"view": "MCP coord view"})
check("override reads back", "40" in json.dumps(cm2) and ("255" in json.dumps(cm2) or "ff0000" in json.dumps(cm2).lower()), json.dumps(cm2)[:400])
h = edit(host, "hide it in the view", [{"op": "coordination_model_override", "model": name, "view": "MCP coord view", "visible": False}])
check("hidden in the view", h.get("applied"), h.get("error"))
r = edit(host, "reload", [{"op": "coordination_model_manage", "model": name, "action": "reload"}])
check("reloaded", r.get("applied"), r.get("error"))
u = edit(host, "unload", [{"op": "coordination_model_manage", "model": name, "action": "unload"}])
check("unloaded", u.get("applied"), u.get("error"))
print("Both scratch projects are unsaved: close them without saving.", flush=True)
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
