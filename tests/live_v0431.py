r"""0.43.1 (audit fixes) in Revit, any year. Reads, in-memory models and detached opens only; nothing is saved.

H1: two open documents of one model must get different document_ids:
  a) two new in-memory projects from the same template (model_new activate: false), and
  b) when a workshared central and a local of it are found under the folders below, both opened detached in the
     background (model_open), which gives two documents with no path and the same creation GUID.
  Each id must read its own document (get_project_info title) and model_close of one must leave the other readable.
L5: watch_start with an unknown category is refused, and a following watch_start on the same model still works.
L11: (offline) covered by the smoke test.
Output tests\results\live_v0431.txt.
"""
import json
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

FOLDERS = [arg for arg in sys.argv[1:]] or [
    r"E:\Kaitech\Kaitech structural BIM R15\000-Project",
    str(HERE / "results"),
]
FAILED = []
conn = bridge_client.pin()
P = bridge_client.call("ping", connection=conn)
print("Revit", P.get("revitVersion"), "bridge", P.get("bridgeVersion"), "active", P.get("activeModel"), flush=True)


def call(m, p=None, timeout=1500):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=2000):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:400]}", flush=True)
    if not ok:
        FAILED.append(title)


def title_of(doc_id):
    return call("get_project_info", {"document_id": doc_id}).get("title")


check("bridge 0.43.1", str(P.get("bridgeVersion")).startswith("0.43.1"), P.get("bridgeVersion"))
active_id = P.get("documentId")

# a) two in-memory projects from the default template
a = call("model_new", {"activate": False})
b = call("model_new", {"activate": False})
out("two model_new (in memory)", [a, b])
check("two new projects from one template get different document_ids", a["documentId"] != b["documentId"], [a["documentId"], b["documentId"]])
docs = {d["documentId"]: d for d in call("list_documents")["documents"]}
check("list_documents shows both ids", a["documentId"] in docs and b["documentId"] in docs, list(docs))
call("model_close", {"document_id": a["documentId"]})
docs = {d["documentId"]: d for d in call("list_documents")["documents"]}
check("closing the first leaves the second open and readable",
      a["documentId"] not in docs and b["documentId"] in docs and title_of(b["documentId"]) == b["title"], list(docs))
call("model_close", {"document_id": b["documentId"]})

# b) a central and a local of it, both opened detached
pair = None
for folder in FOLDERS:
    try:
        files = call("model_files", {"folder": folder, "recursive": True, "limit": 400}, timeout=600).get("files") or []
    except Exception as exc:
        print("model_files", folder, "->", str(exc)[:200], flush=True)
        continue
    print(folder, ":", len(files), "files,", sum(1 for f in files if f.get("workshared")), "workshared", flush=True)
    year = str(P.get("revitVersion"))
    files = [f for f in files if year in str(f.get("revitVersion")) and not f.get("savedInLaterVersion")]   # no upgrade dialogs
    centrals = {str(f["path"]).lower(): f for f in files if f.get("workshared") and f.get("central")}
    for f in files:
        cp = str(f.get("centralPath") or "").lower()
        if f.get("workshared") and not f.get("central") and cp in centrals and str(f["path"]).lower() != cp:
            pair = (centrals[cp]["path"], f["path"])
            break
    if pair:
        break
if not pair:
    print("No central + local pair found under", FOLDERS, ": part b skipped (pass folders as arguments).", flush=True)
else:
    print("pair:", pair, flush=True)
    opened = []
    try:
        for path in pair:
            o = call("model_open", {"path": path, "activate": False})
            out(f"model_open {path}", o)
            opened.append(o)
        ids = [o["documentId"] for o in opened]
        check("central and local opened detached get different document_ids", len(set(ids)) == 2, ids)
        check("each id reads its own document", [title_of(i) for i in ids] == [o["title"] for o in opened],
              [(title_of(i), o["title"]) for i, o in zip(ids, opened)])
        call("model_close", {"document_id": ids[0]})
        docs = {d["documentId"]: d for d in call("list_documents")["documents"]}
        check("closing one leaves the other", ids[0] not in docs and ids[1] in docs, list(docs))
    finally:
        for o in opened:
            try:
                call("model_close", {"document_id": o["documentId"]})
            except Exception:
                pass

# L5: a bad category must not leave an updater behind
if P.get("documentId"):
    try:
        call("watch_start", {"category": "no such category"})
        check("watch_start with an unknown category is refused", False)
    except Exception as exc:
        check("watch_start with an unknown category is refused", True, str(exc)[:200])
    try:
        w = call("watch_start", {})
        check("a watch can still start on the same model afterwards", bool(w.get("watching")), w)
    except Exception as exc:
        check("a watch can still start on the same model afterwards", False, str(exc)[:300])
    finally:
        try:
            call("watch_stop", {})
        except Exception:
            pass
check("the active model id is unchanged", call("ping").get("documentId") == active_id)
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
