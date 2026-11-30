r"""0.41.0 steel connection test on the model Mohamed has open in Revit 2024 (Task 02, Marbel Factory): every edit is a
DRY RUN (run and rolled back; the model is not changed). Output tests\results\live_v041_steel.txt.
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


info = call("get_project_info")
doc = info["documentId"]
print("model:", info["title"], flush=True)
wait_edit(doc)
sc = read("steel_connections", {"limit": 2000})
items = sc.get("items") or []
out("steel_connections", {k: sc.get(k) for k in ("count", "byType", "approvalTypes")})
knee = next(i for i in items if i["type"] == "Knee of frame bolted, with haunch")
base = next(i for i in items if i["type"] == "Base plate")

r = edit("DRY edit: approval Approved and code check ok on a knee connection", [{"op": "steel_connection_edit", "ids": [knee["id"]], "approval": "Approved", "code_checking": "ok"}], dry=True)
c = (first(r).get("connections") or [{}])[0]
check("approval and code check set (dry run)", c.get("approval") == "Approved" and "code checking status" in (c.get("changed") or []), json.dumps(c))
r = edit("DRY edit: base plate type -> Base plate cut", [{"op": "steel_connection_edit", "ids": [base["id"]], "type": "Base plate cut"}], dry=True)
c = (first(r).get("connections") or [{}])[0]
check("type changed (dry run)", c.get("type") == "Base plate cut", json.dumps(c))
r = edit("DRY create: generic connection on a knee's two members", [{"op": "steel_connection_create", "connections": [{"members": knee["members"], "generic": True}]}], dry=True)
c = (first(r).get("connections") or [{}])[0]
check("generic connection made (dry run)", bool(c.get("id")) and len(c.get("members") or []) == 2, json.dumps(c))
r = edit("DRY create: 'Base plate with traverse, bolted' on a base plate's members, approval Comment", [{"op": "steel_connection_create",
         "connections": [{"members": base["members"], "type": "Base plate with traverse, bolted", "approval": "Comment"}]}], dry=True)
c = (first(r).get("connections") or [{}])[0]
check("typed connection made (dry run)", bool(c.get("id")) and c.get("type") == "Base plate with traverse, bolted", json.dumps(c))
edit("DRY create: unknown type (refused)", [{"op": "steel_connection_create", "connections": [{"members": base["members"], "type": "No Such Connection"}]}],
     expect_error="No steel connection type", dry=True)
edit("DRY create: misspelt type (closest names offered)", [{"op": "steel_connection_create", "connections": [{"members": base["members"], "type": "Base plate traverse bolt"}]}],
     expect_error="Base plate with traverse, bolted", dry=True)
edit("DRY edit: unknown approval (refused)", [{"op": "steel_connection_edit", "ids": [knee["id"]], "approval": "Maybe"}], expect_error="No approval type", dry=True)
sc2 = read("steel_connections", {"limit": 2000})
check("model unchanged after the dry runs (same connection count)", sc2.get("count") == sc.get("count"), f"{sc.get('count')} -> {sc2.get('count')}")
info2 = call("get_project_info")
check("model has no unsaved changes", info2.get("hasUnsavedChanges") is False, str(info2.get("hasUnsavedChanges")))
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
