r"""Live test of 0.35.0 (phase 20, deliverables and ISO 19650 information) in a scratch project made by model_new (real
edits, closed with its changes discarded): drawing registers, placeholder sheets, revision numbering sequences, keynote and
assembly code files, project position (shared coordinates), IFC templates (2027; refused on 2024).
Output tests\results\live_v035.txt.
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




RES = HERE / "results"
RES.mkdir(exist_ok=True)

# ------------------------------------------------------------------ drawing registers
r = edit("register_schedule_create: sheet list (number, name) sorted by number", [{"op": "register_schedule_create", "kind": "sheet_list",
         "name": "MCP Drawing Register", "fields": ["Sheet Number", "Sheet Name"], "sort_by": "Sheet Number"}])
check("sheet list with the two fields", first(r).get("fields") == ["Sheet Number", "Sheet Name"], json.dumps(first(r)))
r = edit("view list and keynote legend (Revit's default fields)", [
    {"op": "register_schedule_create", "kind": "view_list", "name": "MCP View List"},
    {"op": "register_schedule_create", "kind": "keynote_legend", "name": "MCP Keynote Legend"}])
check("two more registers", r is not None and all((x or {}).get("id") for x in r), json.dumps(r)[:400])
edit("revision schedule in a project (refused: title block family)", [{"op": "register_schedule_create", "kind": "revision_schedule"}], expect_error="title block family")
edit("register with an unknown field (refused with the list)", [{"op": "register_schedule_create", "kind": "sheet_list", "fields": ["No Such Field"]}], expect_error="available")
edit("register name taken (refused)", [{"op": "register_schedule_create", "kind": "sheet_list", "name": "MCP Drawing Register"}], expect_error="already exists")

# ------------------------------------------------------------------ placeholder sheets
r = edit("sheet_placeholder_create: MCP-901, MCP-902", [{"op": "sheet_placeholder_create", "sheets": [{"number": "MCP-901", "name": "Register test 1"}, {"number": "MCP-902", "name": "Register test 2"}]}])
ph = [x["id"] for x in first(r).get("placeholders") or []]
check("two placeholders", len(ph) == 2, json.dumps(first(r)))
edit("placeholder with a used number (refused)", [{"op": "sheet_placeholder_create", "sheets": [{"number": "MCP-901"}]}], expect_error="already used")
tbs = read("list_types", {"category": "title_blocks"}).get("types", [])
if tbs and ph:
    r = edit("sheet_placeholder_convert MCP-901 with a title block", [{"op": "sheet_placeholder_convert", "ids": ph[:1], "title_block": str(tbs[0]["id"])}])
    check("MCP-901 is a real sheet now", ((first(r).get("sheets") or [{}])[0]).get("placeholder") is False, json.dumps(first(r)))
else:
    print("no title block type in the template: convert not run", flush=True)

# ------------------------------------------------------------------ revision numbering
r = edit("revision_numbering_create: numeric P01.. and alphanumeric C1, C2, C3", [
    {"op": "revision_numbering_create", "name": "MCP P", "start": 1, "min_digits": 2, "prefix": "P"},
    {"op": "revision_numbering_create", "name": "MCP C", "kind": "alphanumeric", "sequence": ["C1", "C2", "C3"]}])
check("two sequences", r is not None and [x.get("kind") for x in r] == ["Numeric", "Alphanumeric"], json.dumps(r))
edit("sequence name taken (refused)", [{"op": "revision_numbering_create", "name": "MCP P"}], expect_error="exists")
r = edit("sequence update", [{"op": "revision_numbering_create", "name": "MCP P", "start": 1, "min_digits": 3, "prefix": "P", "if_exists": "update"}])
check("updated", first(r).get("updated") is True, json.dumps(first(r)))

# ------------------------------------------------------------------ keynote / assembly code files
kn = RES / "mcp_keynotes.txt"
kn.write_text("S\tStructure\nS10\tConcrete C40/50\tS\nS20\tReinforcement B500B\tS\n", encoding="utf-8")
r = edit("keynote_table_load from a file", [{"op": "keynote_table_load", "path": str(kn)}])
check("keynote file loaded with 3 entries", first(r).get("entries") == 3 and not first(r).get("syntaxErrors"), json.dumps(first(r)))
r = edit("keynote_table_load reload", [{"op": "keynote_table_load"}])
check("reload answered", first(r).get("status") in ("Success", "ResourceAlreadyCurrent"), json.dumps(first(r)))
ac = RES / "mcp_assembly_codes.txt"
ac.write_text("A\tSubstructure\t1\t\nA10\tFoundations\t2\t\n", encoding="utf-8")
try:
    res = call("edit", {"document_id": doc, "operations": [{"op": "keynote_table_load", "kind": "assembly_code", "path": str(ac)}]})
except Exception as exc:
    res = {"error": str(exc)}
out("keynote_table_load assembly code", res)
check("assembly code file: loaded, or refused with Revit's reason", bool(res.get("applied")) or bool(res.get("error")), str(res)[:200])
edit("keynote_table_load missing file (refused)", [{"op": "keynote_table_load", "path": str(RES / "no_such.txt")}], expect_error="not found")

# ------------------------------------------------------------------ shared coordinates
edit("set_position without confirm (refused)", [{"op": "shared_coordinates", "action": "set_position", "east": 1000}], expect_error="confirm")
r = edit("set_position east 1000, north 2000, angle 10", [{"op": "shared_coordinates", "action": "set_position", "confirm": "set_position",
         "east": 1000, "north": 2000, "elevation": 0, "angle": 10}])
res = first(r)
a = res.get("after") or {}
check("position set", near(a.get("east"), 1000, 0.5) and near(a.get("north"), 2000, 0.5) and near(a.get("angleToTrueNorth"), 10, 0.01), json.dumps(res))
b = res.get("before") or {}
edit("set_position back", [{"op": "shared_coordinates", "action": "set_position", "confirm": "set_position", "east": b.get("east", 0),
     "north": b.get("north", 0), "elevation": b.get("elevation", 0), "angle": b.get("angleToTrueNorth", 0)}])
coords = read("get_coordinates")
out("get_coordinates after", coords, 1500)
edit("acquire without a link (refused)", [{"op": "shared_coordinates", "action": "acquire", "confirm": "acquire"}], expect_error="link")

# ------------------------------------------------------------------ IFC templates (2027)
if REVIT.startswith("2027"):
    r = edit("ifc_template_set: category template, beams to IfcBeam, active, export", [{"op": "ifc_template_set", "name": "MCP IFC", "create": True,
             "mappings": [{"category": "structural_framing", "entity": "IfcBeam", "predefined": "BEAM"}], "activate": True,
             "export": str(RES / "mcp_ifc_categories.txt"), "overwrite": True}])
    res = first(r)
    check("category template made, mapped, active, exported", res.get("active") == "MCP IFC" and "exported" in (res.get("done") or [])
          and (RES / "mcp_ifc_categories.txt").exists(), json.dumps(res)[:300])
    r = edit("ifc_template_set: parameter template with base quantities", [{"op": "ifc_template_set", "kind": "parameter", "name": "MCP PSets", "create": True,
             "base_quantities": True, "activate": True}])
    check("parameter template with base quantities, active", first(r).get("baseQuantities") is True and first(r).get("active") == "MCP PSets", json.dumps(first(r))[:300])
    edit("unknown template (refused)", [{"op": "ifc_template_set", "name": "NO-SUCH"}], expect_error="no ifc category template")
else:
    edit("ifc_template_set on 2024 (refused)", [{"op": "ifc_template_set", "name": "MCP IFC", "create": True}], expect_error="2027")

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
check("scratch closed, nothing saved", cl.get("discardedChanges") is True, json.dumps(cl))
print("\nALL CHECKS AS EXPECTED" if not FAILED else "\nNOT AS EXPECTED: " + "; ".join(FAILED))
sys.exit(1 if FAILED else 0)
