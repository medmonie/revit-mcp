r"""0.43.0 on Revit 2027: mep_slope_set on connected runs, as DRY RUNS on Autodesk's Snowdon
Towers Sample Plumbing (opened from Revit's samples, never saved). Output tests\results\live_v043_2027.txt.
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
P = bridge_client.call("ping", connection=conn)
print("Revit", P.get("revitVersion"), "bridge", P.get("bridgeVersion"), flush=True)


def call(m, p=None, timeout=1500):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=2500):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:400]}", flush=True)
    if not ok:
        FAILED.append(title)


if str(P.get("revitVersion")) != "2027":
    raise SystemExit("This test is for Revit 2027.")
files = call("model_files", {"folder": r"C:\Program Files\Autodesk\Revit 2027\Samples", "pattern": "*Plumbing*"}).get("files") or []
if not files:
    raise SystemExit("Snowdon Towers Sample Plumbing not found under Revit 2027\\Samples.")
o = call("model_open", {"path": files[0]["path"], "activate": True})
doc = o["documentId"]
print("opened", o.get("title"), flush=True)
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
        res = call("edit", {"document_id": doc, "dry_run": True, "operations": ops})
    except Exception as exc:
        res = {"applied": False, "error": str(exc)}
    out(title, res)
    return res


pipes = call("get_elements", {"category": "Pipes", "limit": 5000, "params": ["System Type"]}).get("elements") or []
byid = {e["id"]: e for e in pipes}


def gentle(eid):
    sp = ((byid.get(eid) or {}).get("location") or {}).get("slopePercent")
    return sp is not None and 0.3 <= sp <= 5


cand = [e for e in pipes if gentle(e["id"]) and (e["location"].get("length") or 0) > 400]
print("sloped pipes:", len(cand), "of", len(pipes), flush=True)


def neighbours(eid):
    r = call("mep_connectors", {"ids": [eid]})
    return [t["id"] for it in r.get("items") or [] for c in it.get("connectors") or [] for t in c.get("connectedTo") or []]


def find_chain(c0):
    ch, cur, seen = [c0], c0, {c0}
    for _ in range(2):
        nxt = None
        for f in neighbours(cur):
            if f in seen or f in byid:
                continue
            seen.add(f)
            for p2 in neighbours(f):
                if p2 not in seen and gentle(p2):
                    nxt = p2
                    break
            if nxt:
                break
        if not nxt:
            break
        ch.append(nxt)
        seen.add(nxt)
        cur = nxt
    return ch if len(ch) >= 2 else None


def items(r):
    return (((r.get("results") or [{}])[0].get("result")) or {}).get("items") or []


ok_chain, tried, single_ok, errs = None, 0, False, []
for c0 in cand[:80]:
    ch = find_chain(c0["id"])
    if not ch:
        continue
    tried += 1
    r = edit(f"DRY mep_slope_set 1.5 % on chain {ch}", [{"op": "mep_slope_set", "ids": ch, "slope": 1.5}])
    it = items(r)
    errs += r.get("revitErrors") or []
    if r.get("previewSucceeded") and it and all(abs(i["slopeAfterPercent"] - 1.5) < 0.01 for i in it):
        ok_chain = (ch, [(i["slopeBeforePercent"], i["slopeAfterPercent"], i["lostConnections"]) for i in it])
        break
    if tried >= 8:
        break
print("chains tried:", tried, "Revit errors seen:", sorted(set(errs)), flush=True)
check("a connected chain re-sloped from about 2.08 % to 1.5 % in Revit 2027, connections kept (dry run)",
      ok_chain is not None and all(x[2] == 0 for x in ok_chain[1]), ok_chain)
for c0 in cand[:10]:
    r = edit(f"DRY single run {c0['id']} to 1.5 %", [{"op": "mep_slope_set", "ids": [c0["id"]], "slope": 1.5}])
    it = items(r)
    if r.get("previewSucceeded") and it and abs(it[0]["slopeAfterPercent"] - 1.5) < 0.01:
        single_ok = (c0["id"], it[0]["slopeBeforePercent"], it[0]["slopeAfterPercent"], it[0]["lostConnections"])
        break
check("a single connected run re-sloped to 1.5 % in Revit 2027 (dry run)", bool(single_ok), single_ok)
docs = call("list_documents")["documents"]
check("the sample stays unchanged", all(not d.get("unsaved") for d in docs if d["documentId"] == doc), [(d["title"], d["unsaved"]) for d in docs])
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
