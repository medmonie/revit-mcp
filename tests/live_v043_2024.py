r"""0.43.0 on Revit 2024: link_set room_bounding and spaces_from_rooms in a link with no rooms (regions fallback).
Opens the detached HV (Task 05), links the block B architecture model, all in memory: HV is NEVER saved.
Output tests\results\live_v043_2024.txt.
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


check("bridge 0.43.x", str(P.get("bridgeVersion", "")).startswith("0.43."), P.get("bridgeVersion"))
o = call("model_open", {"path": HV, "activate": True})
doc = o["documentId"]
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


def edit(title, ops, dry=False):
    try:
        res = call("edit", {"document_id": doc, "dry_run": dry, "operations": ops})
    except Exception as exc:
        res = {"applied": False, "error": str(exc)}
    out(title, res)
    return res


def first(r):
    return ((r.get("results") or [{}])[0].get("result")) or {}


links = call("list_links").get("revitLinks") or []
la = next((l for l in links if "-B-A-GN-MDL" in l["file"]), None)
if not la:
    edit("revit_link the architecture model", [{"op": "revit_link", "path": ARCH}])
    la = next((l for l in call("list_links").get("revitLinks") or [] if "-B-A-GN-MDL" in l["file"]), None)
check("architecture link present", la is not None)

# ------------------------------------------------------------ link_set room_bounding
r = edit("link_set room_bounding: false", [{"op": "link_set", "link": la["id"], "room_bounding": False}])
r = edit("link_set room_bounding: true", [{"op": "link_set", "link": la["id"], "room_bounding": True}])
check("link_set switched the link to room-bounding", r.get("applied") and first(r).get("changed", {}).get("roomBounding") is True, first(r))
r = edit("link_set room_bounding: true again (already)", [{"op": "link_set", "link": la["id"], "room_bounding": True}])
check("asking again changes nothing", r.get("applied") and not first(r).get("changed"), first(r))

# ------------------------------------------------------------ spaces_from_rooms with no rooms: regions fallback (dry run)
r = edit("DRY spaces_from_rooms, ground floor (no rooms in the link: regions)", [{"op": "spaces_from_rooms", "link": la["id"], "levels": ["03- GROUND FLOOR  F.F.L"]}], dry=True)
res = first(r)
check("regions fallback made enclosed spaces", r.get("previewSucceeded") and res.get("mode") == "regions" and (res.get("created") or 0) > 0
      and (res.get("notEnclosed") or 0) < (res.get("created") or 1), {k: res.get(k) for k in ("mode", "created", "notEnclosed", "byLevel")})
items = res.get("items") or []
print("areas m2 (first 10):", [i.get("areaM2") for i in items[:10]], flush=True)
r = edit("DRY spaces_from_rooms with regions_if_no_rooms: false (refused)", [{"op": "spaces_from_rooms", "link": la["id"], "regions_if_no_rooms": False}], dry=True)
check("without the fallback it is refused as before", "no placed, enclosed rooms" in json.dumps(r), str(r.get("error"))[:200])

print("HV has unsaved changes (link): close it WITHOUT saving.", flush=True)
print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
