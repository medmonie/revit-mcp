r"""0.49.0 in Revit (2024 or 2027): phase 24 gaps G25 to G28. Sheet sets, a PDF and a DWG export setup, a PDF export with
the setup, a print setting, the print refusals for a virtual PDF printer, an image on a sheet, detail draw order; on
Revit 2027 viewport anchors, annotation alignment and tag leader start (refused with the reason on 2024). Everything
runs in a new scratch project (model_new) that is left open and never saved; files go to tests\results\v049_out.
Output tests\results\live_v049.txt.
"""
import json
import math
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


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=1800):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:500]}", flush=True)
    if not ok:
        FAILED.append(title)


def edit(title, ops, dry=False):
    try:
        r = call("edit", {"document_id": doc, "operations": ops, "dry_run": dry})
    except Exception as exc:
        r = {"applied": False, "error": str(exc)}
    out(title, r)
    return r


def res(r, i=0):
    return (((r.get("results") or [{}])[i]).get("result")) or {}


def err(r):
    return json.dumps(r, default=str)


def loc(eid):
    els = call("get_elements", {"ids": [eid]}).get("elements") or [{}]
    return els[0]


def length(eid):
    return (loc(eid).get("location") or {}).get("length")


def near(a, b, tol=2.0):
    return a is not None and b is not None and abs(a - b) <= tol


check("bridge 0.49.x", str(P.get("bridgeVersion")).startswith("0.49"), P.get("bridgeVersion"))
REV = str(P.get("revitVersion") or "")
IS2027 = REV.startswith("2027")
OUT = HERE / "results" / "v049_out"
OUT.mkdir(parents=True, exist_ok=True)
for f in OUT.iterdir():
    try:
        f.unlink()
    except OSError:
        pass
new = call("model_new", {"activate": True})
doc = new["documentId"]
print("scratch:", new.get("title"), flush=True)
for i in range(150):
    try:
        if call("get_edit_permission", timeout=60).get("editingAllowed"):
            break
    except Exception as exc:
        print("waiting for Revit:", str(exc)[:120], flush=True)
    if i == 0:
        print("Asking for edit permission: answer the dialog in Revit ...", flush=True)
        try:
            call("edit", {"document_id": doc, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "probe"}]}, timeout=60)
        except Exception as exc:
            print("probe:", exc, flush=True)
    time.sleep(2)

views = call("list_views", {"limit": 500}).get("views") or []
plans = [v for v in views if v.get("type") in ("EngineeringPlan", "FloorPlan")]
check("the scratch has a plan view", bool(plans), [v.get("name") for v in views][:10])
plan = plans[0]["name"]
levels = call("list_levels")["levels"]
L0 = levels[0]["name"]
wtypes = call("list_types", {"category": "walls", "limit": 200}).get("types") or []
wtype = next((t for t in wtypes if "basic" in (t.get("family") or "").lower()), wtypes[0])["type"]
ftypes = call("list_types", {"category": "floors", "limit": 200}).get("types") or []
ftype = ftypes[0]["type"] if ftypes else None

L0 = levels[0]["name"]
pnames = [v["name"] for v in plans if "analytical" not in v["name"].lower()]
print("plans:", pnames, flush=True)

# ---------------------------------------------------------------- set-up: two sheets with a view each
r = edit("two sheets", [{"op": "sheet_create", "number": "MCP-101", "name": "Plan A"}, {"op": "sheet_create", "number": "MCP-102", "name": "Plan B"}])
check("sheets made", r.get("applied"), err(r)[:400])
r = edit("viewport on an analytical plan (refused clearly, not a crash)", [{"op": "viewport_place", "sheet": "MCP-102", "view": next((v["name"] for v in plans if "analytical" in v["name"].lower()), pnames[0])}])
check("analytical plan refused or placed without a crash", r.get("applied") or "NullReference" not in err(r), err(r)[:300])
r = edit("views on the sheets", [{"op": "viewport_place", "sheet": "MCP-101", "view": pnames[0], "position": [200, 150]},
                                 {"op": "viewport_place", "sheet": "MCP-101", "view": pnames[1], "position": [500, 300]}])
vp1, vp2 = res(r, 0).get("id"), res(r, 1).get("id")
check("viewports placed", r.get("applied") and vp1 and vp2, err(r)[:400])

# ---------------------------------------------------------------- G25 sheet sets
r = edit("sheet_create set of two", [{"op": "sheet_set_create", "name": "MCP 049 Set", "sheets": "MCP-1*"}])
check("set with 2 sheets", r.get("applied") and len(res(r).get("views") or []) == 2, err(r)[:400])
r = edit("same name again (refused)", [{"op": "sheet_set_create", "name": "MCP 049 Set", "sheets": ["MCP-101"]}])
check("existing set refused", not r.get("applied") and "replace" in err(r), err(r)[:300])
r = edit("replace with one sheet", [{"op": "sheet_set_create", "name": "MCP 049 Set", "sheets": ["MCP-101"], "if_exists": "replace"}])
check("set replaced", r.get("applied") and res(r).get("replaced") and len(res(r).get("views") or []) == 1, err(r)[:400])
os_ = call("output_setups")
out("output_setups", os_, 3000)
st = next((s for s in os_.get("sheetSets") or [] if s.get("name") == "MCP 049 Set"), {})
check("output_setups lists the set with 1 sheet", st.get("views") == ["MCP-101 - Plan A"], st)

# ---------------------------------------------------------------- G25 export setups
r = edit("PDF setup", [{"op": "export_setup_create", "kind": "pdf", "name": "MCP 049 PDF", "paper": "iso_a3", "orientation": "landscape",
                        "color": "grayscale", "zoom": 100, "hide_crop_boundaries": True, "raster_quality": "high"}])
o = res(r).get("options") or {}
check("PDF setup made", r.get("applied") and o.get("paper") == "ISO_A3" and o.get("color") == "GrayScale" and o.get("zoom") == 100, err(r)[:500])
r = edit("DWG setup with a version (refused: the setup cannot keep it)", [{"op": "export_setup_create", "kind": "dwg", "name": "MCP 049 DWG", "version": "2018"}])
check("version in a DWG setup refused", not r.get("applied") and "version" in err(r), err(r)[:300])
r = edit("DWG setup", [{"op": "export_setup_create", "kind": "dwg", "name": "MCP 049 DWG", "shared_coordinates": True,
                        "colors": "true_color", "units": "mm"}])
o = res(r).get("options") or {}
check("DWG setup made", r.get("applied") and o.get("sharedCoordinates") is True and o.get("colors") == "TrueColor", err(r)[:500])
r = edit("DWG setup layer standard", [{"op": "export_setup_create", "kind": "dwg", "name": "MCP 049 DWG", "if_exists": "replace", "shared_coordinates": True, "colors": "true_color", "layer_standard": "iso13567"}])
check("DWG layer standard accepted or refused clearly", r.get("applied") or "layer" in err(r).lower(), err(r)[:400])
os_ = call("output_setups")
check("output_setups lists both setups", any(x.get("name") == "MCP 049 PDF" and x.get("paper") == "ISO_A3" for x in os_.get("pdfSetups") or [])
      and any(x.get("name") == "MCP 049 DWG" for x in os_.get("dwgSetups") or []), json.dumps({k: os_.get(k) for k in ("pdfSetups", "dwgSetups")})[:600])
r = edit("export_pdf with the setup", [{"op": "export_pdf", "folder": str(OUT), "name": "mcp049", "sheets": ["MCP-101"], "setup": "MCP 049 PDF"}])
check("PDF written with the setup", r.get("applied") and (OUT / "mcp049.pdf").exists(), err(r)[:500])
r = edit("export_dwg with the setup", [{"op": "export_dwg", "folder": str(OUT), "sheets": ["MCP-101"], "setup": "MCP 049 DWG", "version": "2018"}])
check("DWG written with the setup", r.get("applied") and any(f.suffix.lower() == ".dwg" for f in OUT.iterdir()), err(r)[:500])
r = edit("unknown setup (refused)", [{"op": "export_pdf", "folder": str(OUT), "name": "x", "setup": "Nope"}])
check("unknown setup refused", not r.get("applied") and "No PDF export setup" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G25 print setting and print to file
PRN = "Microsoft Print to PDF"
r = edit("print setting", [{"op": "print_setting_create", "name": "MCP 049 A3", "printer": PRN, "paper": "A3", "orientation": "landscape", "zoom": 100, "color": "black_white"}])
check("print setting made", r.get("applied") and res(r).get("paper") == "A3" and res(r).get("zoom") == 100, err(r)[:500])
# Microsoft Print to PDF is a virtual printer: Revit cannot send it to paper, and to a file it opens its own Save dialog
# (that hung the first 0.49.0 run). 'print' refuses virtual printers before Revit is asked to print, in both modes.
r = edit("print the set to a file on a PDF driver (refused)", [{"op": "print", "printer": PRN, "sheet_set": "MCP 049 Set", "setting": "MCP 049 A3", "folder": str(OUT), "name": "mcp049_print"}])
check("print to file on a virtual printer refused", not r.get("applied") and "virtual" in err(r) and "export_pdf" in err(r) and not (OUT / "mcp049_print.pdf").exists(), err(r)[:600])
r = edit("print a PDF driver on paper, dry run (refused)", [{"op": "print", "printer": PRN, "sheet_set": "MCP 049 Set", "setting": "MCP 049 A3", "confirm": True}], dry=True)
check("paper print on a virtual printer refused", not r.get("applied") and "virtual" in err(r), err(r)[:600])
r = edit("print with an unknown set (refused)", [{"op": "print", "printer": PRN, "sheet_set": "Nope", "confirm": True}], dry=True)
check("unknown sheet set refused", not r.get("applied") and "No sheet set" in err(r), err(r)[:300])
r = edit("print with an unknown printer (refused)", [{"op": "print", "printer": "No Such Printer 049", "sheets": ["MCP-101"], "confirm": True}], dry=True)
check("unknown printer refused", not r.get("applied") and "No Such Printer 049" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G26 image on a sheet
img = OUT / "mcp049_logo.bmp"
w, h = 40, 20
row = bytes([0, 0, 255] * w) + bytes((4 - (w * 3) % 4) % 4)
data = row * h
img.write_bytes(b"BM" + (54 + len(data)).to_bytes(4, "little") + b"\0\0\0\0" + (54).to_bytes(4, "little") + (40).to_bytes(4, "little")
                + w.to_bytes(4, "little") + h.to_bytes(4, "little") + (1).to_bytes(2, "little") + (24).to_bytes(2, "little")
                + b"\0" * 4 + len(data).to_bytes(4, "little") + (2835).to_bytes(4, "little") * 2 + b"\0" * 8 + data)
r = edit("image on the sheet, 60 wide", [{"op": "image_place", "path": str(img), "view": "MCP-101", "point": [60, 40], "width": 60}])
im = res(r)
check("image placed 60 x 30", r.get("applied") and near(im.get("width"), 60, 0.5) and near(im.get("height"), 30, 0.5), err(r)[:400])
r = edit("same image again reuses the type", [{"op": "image_place", "path": str(img), "view": "MCP-102", "point": [60, 40]}])
check("image type reused", r.get("applied") and res(r).get("typeReused"), err(r)[:300])
r = edit("missing file (refused)", [{"op": "image_place", "path": str(OUT / "none.png"), "view": "MCP-101", "point": [0, 0]}])
check("missing image refused", not r.get("applied") and "No file" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G27 draw order
r = edit("two detail lines", [{"op": "detail_lines_create", "view": pnames[0], "lines": [{"start": [0, 0], "end": [3000, 0]}, {"start": [0, 100], "end": [3000, 100]}]}])
dl = res(r).get("ids") or []
check("detail lines made", len(dl) == 2, err(r)[:300])
if len(dl) == 2:
    r = edit("first line to front", [{"op": "draw_order", "view": pnames[0], "ids": [dl[0]], "to": "front"}])
    check("draw order applied", r.get("applied"), err(r)[:300])
    r = edit("second line to front", [{"op": "draw_order", "view": pnames[0], "ids": [dl[1]], "to": "front"}])
    r2 = edit("read order (both, no change: forward of the front one)", [{"op": "draw_order", "view": pnames[0], "ids": dl, "to": "forward"}])
    order = res(r2).get("order") or []
    check("second line drawn on top", order[-1:] == [dl[1]], order)
r = edit("draw order on a model element (refused)", [{"op": "draw_order", "view": pnames[0], "ids": [vp1], "to": "front"}])
check("non-detail refused", not r.get("applied") and "not a detail element" in err(r), err(r)[:300])

# ---------------------------------------------------------------- G27 viewport anchors, annotation alignment; G28 leader start
if IS2027:
    r = edit("top-left anchor with the crop region off (refused)", [{"op": "viewport_align", "viewports": [vp2], "anchor": "top_left", "match": vp1}])
    check("crop-region anchor needs the crop on", not r.get("applied") and "crop region" in err(r), err(r)[:400])
    r = edit("view origin anchor works without a crop", [{"op": "viewport_align", "viewports": [vp2], "anchor": "view_origin", "position": [450, 250]}])
    at0 = ((res(r).get("viewports") or [{}])[0]).get("at")
    check("viewport 2 view origin at 450, 250", r.get("applied") and at0 and near(at0[0], 450, 0.5) and near(at0[1], 250, 0.5), err(r)[:400] or at0)
    r = edit("crop regions on", [{"op": "view_set", "view": pnames[0], "crop_active": True}, {"op": "view_set", "view": pnames[1], "crop_active": True}])
    check("crop regions on", r.get("applied"), err(r)[:400])
    r = edit("align viewport 2 top-left to viewport 1", [{"op": "viewport_align", "viewports": [vp2], "anchor": "top_left", "match": vp1}])
    check("viewport aligned", r.get("applied") and r.get("results"), err(r)[:400])
    r = edit("viewport 1 centre at [300, 200]", [{"op": "viewport_align", "viewports": [vp1], "position": [300, 200]}])
    at = ((res(r).get("viewports") or [{}])[0]).get("at")
    check("viewport centre at 300, 200", at and near(at[0], 300, 0.5) and near(at[1], 200, 0.5), at)
    r = edit("two text notes", [{"op": "text_note_create", "view": pnames[0], "text": "MCP A", "position": [0, 2000]},
                                {"op": "text_note_create", "view": pnames[0], "text": "MCP B", "position": [1500, 3000]}])
    t1, t2 = res(r, 0).get("id"), res(r, 1).get("id")
    r = edit("align notes on their left edge", [{"op": "annotation_align", "ids": [t1, t2], "edge": "left"}])
    items = res(r).get("items") or []
    check("one note moved, one stayed", r.get("applied") and sorted(abs(i.get("moved") or 0) > 1 for i in items) == [False, True], err(r)[:400])
else:
    r = edit("viewport_align on 2024 (refused)", [{"op": "viewport_align", "viewports": [vp2], "position": [100, 100]}])
    check("viewport_align needs 2027", not r.get("applied") and "2027" in err(r), err(r)[:300])
    r = edit("annotation_align on 2024 (refused)", [{"op": "annotation_align", "ids": [vp1], "edge": "left"}])
    check("annotation_align needs 2027", not r.get("applied") and "2027" in err(r), err(r)[:300])
fr = call("list_types", {"category": "framing", "limit": 200}).get("types") or []
r = edit("a beam to tag", [{"op": "beam_create", "type": str(fr[0]["id"]), "level": L0, "beams": [{"start": [0, 5000], "end": [4000, 5000]}]}]) if fr else {}
beams = res(r).get("ids") or []
tg = edit("tag it with a leader", [{"op": "tag_elements", "view": pnames[0], "ids": beams[:1], "leader": True}]) if beams else {}
tags = res(tg).get("ids") or []
if tags:
    r = edit("leader start free", [{"op": "tag_edit", "ids": tags[:1], "leader_start": "free"}])
    if IS2027:
        check("leader start set (2027)", r.get("applied") or "cannot have" in err(r), err(r)[:400])
    else:
        check("leader_start needs 2027", not r.get("applied") and "2027" in err(r), err(r)[:300])
else:
    check("a beam tag was made", False, err(tg)[:300])

print("\nSUMMARY:", "ALL CHECKS OK" if not FAILED else f"{len(FAILED)} NOT AS EXPECTED: {FAILED}", flush=True)
print("The scratch project is left open and unsaved: close it without saving.", flush=True)
