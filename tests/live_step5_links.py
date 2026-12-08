r"""Step 5: MEP with the real architecture and structure models linked. Revit 2024.
Opens the detached HV model (Task 05 deliverables) as the active model, links the block B architecture and structure
models into it, creates spaces from the linked rooms, then reads air terminals per space, duct clearances to the linked
ceilings and beams, duct / pipe crossings through the linked structure and clashes. All edits stay in memory: HV is
NEVER saved (close it without saving afterwards). Output tests\results\live_step5_links.txt.
"""
import json
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

DET = next((d for d in (r"E:\Kaitech\Kaitech structural BIM R15\000-Project\01- Tasks\Task 05 50% Modelling\Deliverables\Detached",
                        r"F:\Courses\Kaitech\Kaitech structural BIM R15\000-Project\01- Tasks\Task 05 50% Modelling\Deliverables\Detached")
            if Path(d).exists()), None) or sys.exit("The Task 05 Detached folder is not on E: or F:")
HV = DET + r"\KTR15-G26-Z2-B-M-HV-MDL-ZZ-90901-00.rvt"
ARCH = DET + r"\KTR15-G26-Z2-B-A-GN-MDL-ZZ-90901-00.rvt"
STR = DET + r"\KTR15-G26-Z2-B-S-RC-MDL-ZZ-90901-00.rvt"
FAILED = []
conn = bridge_client.pin()
P = bridge_client.call("ping", connection=conn)
print("Revit", P.get("revitVersion"), "bridge", P.get("bridgeVersion"), flush=True)


def call(m, p=None, timeout=1500):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=3000):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:400]}", flush=True)
    if not ok:
        FAILED.append(title)


o = call("model_open", {"path": HV, "activate": True})
out("open HV", o)
doc = o["documentId"]
check("HV is the active model", call("ping").get("documentId") == doc)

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


def read(m, p=None):
    try:
        r = call(m, {**(p or {}), "document_id": doc})
    except Exception as exc:
        r = {"error": str(exc)}
    return r


# ------------------------------------------------------------ links
before = {l["file"] for l in read("list_links").get("revitLinks") or []}
print("links already in HV:", before, flush=True)
for path in (ARCH, STR):
    if Path(path).name not in before:
        r = edit(f"revit_link {Path(path).name}", [{"op": "revit_link", "path": path}])
        check(f"linked {Path(path).name}", r.get("applied"), r.get("error"))
links = read("list_links").get("revitLinks") or []
la = next((l for l in links if "-B-A-GN-MDL" in l["file"] and l.get("loaded")), None)
ls = next((l for l in links if "-B-S-RC-MDL" in l["file"] and l.get("loaded")), None)
out("links", [{k: l.get(k) for k in ("id", "file", "status", "transform")} for l in links])
check("architecture and structure links loaded", la is not None and ls is not None)
if not (la and ls):
    print("NOT AS EXPECTED: links missing", flush=True)
    sys.exit(0)

ca = read("count_by_category", {"link": la["id"]}).get("categories") or {}
cs = read("count_by_category", {"link": ls["id"]}).get("categories") or {}
print("arch link:", {k: ca.get(k) for k in ("Rooms", "Walls", "Ceilings", "Floors", "Doors")}, flush=True)
print("structure link:", {k: cs.get(k) for k in ("Structural Framing", "Structural Columns", "Floors", "Walls", "Structural Foundations")}, flush=True)

# ------------------------------------------------------------ spaces from the linked rooms
r = edit("spaces_from_rooms (arch link)", [{"op": "spaces_from_rooms", "link": la["id"]}])
res = ((r.get("results") or [{}])[0].get("result")) or {}
check("spaces created from the linked rooms", r.get("applied") and (res.get("created") or 0) > 0,
      {k: res.get(k) for k in ("link", "rooms", "created", "skippedCount", "notEnclosed")})

at = read("air_terminals", {"limit": 10})
spaces = at.get("spaces") or []
rows = at.get("rows") or []
out("air_terminals (after spaces)", {k: at.get(k) for k in ("terminals", "withoutSpace", "note")} | {"spaces": spaces[:8], "rows": rows[:5]})
check("air terminals now fall in spaces", spaces and (at.get("withoutSpace") or 0) < (at.get("terminals") or 1), f"{at.get('withoutSpace')} of {at.get('terminals')} without a space")

# ------------------------------------------------------------ clearances to the linked ceilings and beams
c1 = read("clearances", {"category": "Ducts", "direction": "down", "target_category": "Ceilings", "max_seconds": 90, "limit": 10})
out("ducts down to the linked ceilings", {k: c1.get(k) for k in ("scanned", "inScope", "noHit", "count", "complete")} | {"items": (c1.get("items") or [])[:5]})
check("duct-to-ceiling clearances measured through the arch link", (c1.get("count") or 0) > 0 or (c1.get("scanned") or 0) > 0, c1.get("error") or c1.get("count"))
c2 = read("clearances", {"category": "Ducts", "direction": "up", "target_category": "Structural Framing", "max_seconds": 90, "limit": 10})
out("ducts up to the linked beams", {k: c2.get(k) for k in ("scanned", "inScope", "noHit", "count", "complete")} | {"items": (c2.get("items") or [])[:5]})
check("duct-to-beam clearances measured through the structure link", (c2.get("count") or 0) > 0, c2.get("error") or c2.get("count"))

# ------------------------------------------------------------ crossings and clashes with the structure
mc = read("mep_crossings", {"structure_link": ls["id"], "max_seconds": 120, "limit": 20})
out("mep_crossings through the structure link", {k: mc.get(k) for k in ("runsInScope", "scanned", "crossings", "byPair", "complete", "resumeAfter", "intersectionErrors")} | {"items": (mc.get("items") or [])[:5]})
check("duct / pipe crossings through the linked structure found", not mc.get("error") and (mc.get("crossings") or 0) > 0, mc.get("error") or mc.get("crossings"))
lc = read("link_clashes", {"link": ls["id"], "max_seconds": 120, "limit": 20})
out("link_clashes with the structure link", {k: lc.get(k) for k in ("hostElementsInScope", "scanned", "clashCount", "byCategories", "complete", "resumeAfter")})
check("clash check against the structure ran", not lc.get("error") and (lc.get("scanned") or 0) > 0, lc.get("error"))

# ------------------------------------------------------------ stacked walls and building pads (dry runs on the arch model)
wt = read("list_types", {"category": "Walls", "link": la["id"], "limit": 500}).get("types") or []
stacked = [t for t in wt if "stacked" in str(t.get("family", "")).lower()]
pads = read("list_types", {"category": "Pads", "link": la["id"]}).get("types") or []
print("arch model stacked wall types:", [t.get("type") for t in stacked][:5], "pad types:", [t.get("type") for t in pads][:5], flush=True)
if stacked or pads:
    a = call("model_open", {"path": ARCH, "activate": True}, timeout=1500)
    adoc = a["documentId"]
    for i in range(60):
        if call("get_edit_permission", timeout=60).get("editingAllowed"):
            break
        time.sleep(2)
    lv = call("list_levels", {"document_id": adoc})["levels"][0]["name"]

    def dry(title, ops):
        try:
            r = call("edit", {"document_id": adoc, "dry_run": True, "operations": ops})
        except Exception as exc:
            r = {"error": str(exc)}
        out(title, r)
        return r
    if stacked:
        r = dry("DRY stacked wall", [{"op": "wall_create", "type": stacked[0]["type"], "level": lv, "height": 6000, "structural": False,
                                       "walls": [{"start": [-50000, -50000], "end": [-44000, -50000]}]}])
        res = ((r.get("results") or [{}])[0].get("result")) or {}
        check("stacked wall created with its member walls reported (dry run)", r.get("previewSucceeded") and bool(json.dumps(res).count("member")),
              json.dumps(res)[:300])
    else:
        print("no stacked wall type in the arch model", flush=True)
    if pads:
        r = dry("DRY building pad", [{"op": "building_pad_create", "level": lv, "type": pads[0]["type"],
                                      "boundary": [[[-50000, -60000], [-44000, -60000], [-44000, -56000], [-50000, -56000]]]}])
        check("building pad created (dry run)", r.get("previewSucceeded"), r.get("error") or r.get("revitErrors"))
    else:
        print("no building pad type in the arch model", flush=True)
    print("The arch model was only used for dry runs: nothing changed.", flush=True)
else:
    print("The arch model has neither stacked wall nor building pad types: those two stay untested.", flush=True)

print("HV has unsaved changes (links, spaces): close it WITHOUT saving.", flush=True)
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
