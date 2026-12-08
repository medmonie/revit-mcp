r"""0.42.1 Windows checks on a scratch project (model_new; closed without saving). Run by run_live_v0421_win.bat, which
creates tests\results\win_checks\real and a junction win_checks\link -> real, writes a temporary allowed_roots.txt that
allows only win_checks (backing up any existing one) and restores it afterwards.

  - family_create twice with the same name: the second is refused without overwrite; overwrite: true replaces it
  - export_image into a folder that already holds the file: refused, nothing published, no staging folder left
  - allowed folders: inside win_checks accepted; through the junction refused; outside refused
  - watch_changes with a small limit returns the rest on the next calls (nothing lost)
Output tests\results\live_v0421_win.txt.
"""
import json
import os
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

FAILED = []
WIN = HERE / "results" / "win_checks"
REAL, LINK = WIN / "real", WIN / "link"
conn = bridge_client.pin()
P = bridge_client.call("ping", connection=conn)
print("Revit", P.get("revitVersion"), "bridge", P.get("bridgeVersion"), flush=True)


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=2500):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:400]}", flush=True)
    if not ok:
        FAILED.append(title)


check("junction exists and allowed_roots.txt is in place", LINK.exists() and os.environ.get("MCP_ROOTS_SET") == "1", os.environ.get("MCP_ROOTS_SET"))

new = call("model_new", {"activate": True})
doc = new["documentId"]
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


def edit(title, ops):
    try:
        res = call("edit", {"document_id": doc, "dry_run": False, "operations": ops})
    except Exception as exc:
        res = {"applied": False, "error": str(exc)}
    out(title, res)
    return res


def text(r):
    return json.dumps(r, default=str).lower()


try:
    # ------------------------------------------------------------ family_create overwrite
    spec = {"op": "family_create", "name": "MCP Overwrite Check " + time.strftime("%H%M%S"), "template": "Metric Generic Model",
            "solids": [{"profile": [[-100, -100], [100, -100], [100, 100], [-100, 100]], "from": 0, "to": 200}]}
    r1 = edit("family_create (first)", [spec])
    check("first family_create builds and saves", "built, flexed, saved and loaded" in text(r1), str(r1.get("error", ""))[:200])
    r2 = edit("family_create again, same name, replace: true but no overwrite (the .rfa exists)", [{**spec, "replace": True}])
    check("second family_create refused: the .rfa exists and overwrite is not given", "overwrite" in text(r2) and "built, flexed, saved and loaded" not in text(r2)
          and "replace: true reloads" not in text(r2), str(r2.get("error") or r2)[:300])
    r3 = edit("family_create again with replace and overwrite: true", [{**spec, "replace": True, "overwrite": True}])
    check("family_create with overwrite: true replaces it", "built, flexed, saved and loaded" in text(r3), str(r3.get("error", ""))[:200])

    # ------------------------------------------------------------ export into an existing target
    views = call("list_views", {"type": "FloorPlan"}).get("views") or call("list_views").get("views") or []
    view = views[0]["name"] if views else None
    print("view for export:", view, flush=True)
    exp = REAL / "export"
    e1 = edit("export_image into an empty folder", [{"op": "export_image", "folder": str(exp), "name": "img", "views": [view], "width_px": 600}])
    files1 = sorted(p.name for p in exp.glob("*") if p.is_file()) if exp.exists() else []
    stamp1 = {p.name: p.stat().st_mtime for p in exp.glob("*") if p.is_file()} if exp.exists() else {}
    check("first export published its file(s)", e1.get("applied") and len(files1) > 0, files1)
    e2 = edit("export_image again, same folder, no overwrite", [{"op": "export_image", "folder": str(exp), "name": "img", "views": [view], "width_px": 600}])
    stamp2 = {p.name: p.stat().st_mtime for p in exp.glob("*") if p.is_file()}
    stages = [p.name for p in exp.glob(".revit-mcp-stage-*")]
    check("second export refused: nothing published", "already exists" in text(e2) and not e2.get("applied") and stamp2 == stamp1, str(e2.get("error") or e2.get("warnings"))[:300])
    check("no staging folder left behind", not stages, stages)
    e3 = edit("export_image with overwrite: true", [{"op": "export_image", "folder": str(exp), "name": "img", "views": [view], "width_px": 600, "overwrite": True}])
    stamp3 = {p.name: p.stat().st_mtime for p in exp.glob("*") if p.is_file()}
    check("export with overwrite replaced the file", e3.get("applied") and all(stamp3.get(k, 0) > v for k, v in stamp1.items()), stamp3)

    # ------------------------------------------------------------ allowed folders and the junction
    e4 = edit("export_image through the junction (refused)", [{"op": "export_image", "folder": str(LINK / "export2"), "name": "img", "views": [view], "width_px": 600}])
    check("a path through a junction is refused", "passes through a link" in text(e4), str(e4.get("error"))[:300])
    outside = Path(os.environ.get("USERPROFILE", "C:\\Users\\Public")) / "Desktop" / "mcp_outside_check"
    e5 = edit("export_image outside the allowed folders (refused)", [{"op": "export_image", "folder": str(outside), "name": "img", "views": [view], "width_px": 600}])
    check("a path outside the allowed folders is refused", "outside the folders" in text(e5) and not outside.exists(), str(e5.get("error"))[:300])

    # ------------------------------------------------------------ watch_changes with a small limit
    call("watch_start", {})
    lv = call("list_levels")["levels"][0]["name"]
    wt = (call("list_types", {"category": "Walls"}).get("types") or [{}])[0]
    walls = [{"start": [i * 2000, 0], "end": [i * 2000 + 1500, 0]} for i in range(6)]
    w = edit("six walls (to watch)", [{"op": "wall_create", "type": str(wt.get("id")), "level": lv, "height": 3000, "structural": False, "walls": walls}])
    made = set((((w.get("results") or [{}])[0].get("result")) or {}).get("ids") or [])
    seen, calls_ = set(), 0
    while calls_ < 20:
        wc = call("watch_changes", {"limit": 2})
        calls_ += 1
        ids = [i["id"] for i in wc.get("items") or []]
        seen.update(ids)
        if not ids:
            break
    print(f"watch_changes calls: {calls_}, ids seen: {len(seen)}, walls made: {len(made)}", flush=True)
    check("watch_changes with limit 2 loses nothing (every new wall reported across calls)", made and made <= seen, f"{len(made & seen)} of {len(made)}")
    check("it took several calls (limit honoured)", calls_ >= 3, calls_)
    call("watch_stop", {})
finally:
    try:
        c = call("model_close", {"document_id": doc, "discard_changes": True})
        print("scratch closed:", c, flush=True)
    except Exception as exc:
        print("scratch close:", exc, "(it stays open, unsaved; close it without saving)", flush=True)

print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
