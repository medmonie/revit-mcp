r"""0.43.2 (audit M2, M4) in Revit, any year. Dry runs and reads only; nothing is changed, saved or written.

Goes through the server's own dispatch (server._dispatch), so the checks added in 0.43.2 run as they do for Claude.
M4: an edit operation with a misspelled parameter is refused before Revit sees it; the same batch spelled right is
    accepted as a dry run.
Catalogue: the parameters documented in 0.43.2 (view on the exports, opening_gap needs a CAD file and is not tried
    here) are read by the add-in: a dry-run export_image with 'view' comes back without ignoredParams.
M2: help without a topic is the short index and agrees with the installed add-in.
A dry run asks for the edit permission once per Revit session: answer Yes in Revit, then run this again.
Output tests\results\live_v0432.txt.
"""
import json
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402
import server  # noqa: E402

FAILED = []
P = bridge_client.call("ping")
print("Revit", P.get("revitVersion"), "bridge", P.get("bridgeVersion"), "active", P.get("activeModel"), flush=True)


def run(action, params=None):
    return server._dispatch(action, dict(params or {}), True, True)


def out(title, v, limit=2000):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:400]}", flush=True)
    if not ok:
        FAILED.append(title)


check("bridge 0.43.2 or later", tuple(int(n) for n in str(P.get("bridgeVersion")).split(".")[:3]) >= (0, 43, 2), P.get("bridgeVersion"))

index = run("help")
check("help index agrees with the add-in", index["plugin"].get("missingInPlugin") == [] and index["plugin"].get("undocumentedInCatalogue") == [],
      index["plugin"])
check("help index holds summaries, not parameters", isinstance(index["editOperations"]["Export and save"]["export_image"], str))

before = bridge_client.recent_operations()
try:
    run("edit", {"dry_run": True, "operations": [{"op": "level_create", "name": "MCP 0432 check", "elevation": 123456, "if_exist": "skip"}]})
    check("misspelled edit parameter refused", False, "the edit was sent")
except ValueError as exc:
    check("misspelled edit parameter refused", "did you mean 'if_exists'" in str(exc) and "Nothing was sent" in str(exc), exc)
check("nothing was dispatched for it", bridge_client.recent_operations() == before)

right = run("edit", {"dry_run": True, "operations": [{"op": "level_create", "name": "MCP 0432 check", "elevation": 123456, "if_exists": "skip"}]})
out("dry run, spelled right", right)
if right.get("permission") == "not granted":
    print("Edit permission was asked in Revit: answer Yes there and run this again for the remaining checks.")
else:
    check("dry run accepted and not applied", right.get("dryRun") is True and right.get("applied") is not True and "ignoredParams" not in right, right)
    args = {"op": "export_image", "folder": str(HERE / "results" / "live_v0432"), "name": "check", "view": P.get("activeView")}
    if not args["view"]:
        raise SystemExit("Open a view in Revit and run this again.")
    # Asked of the bridge directly: the server reports an unread key only when the catalogue does not list it either,
    # and 'view' is listed now. unreadParams is the add-in's own account of what its handler never read.
    image = bridge_client.call("edit", {"dry_run": True, "operations": [args]}, timeout=bridge_client.EDIT_TIMEOUT, report_unread=True)
    out("dry-run export_image with 'view'", image)
    unread = (image.get("unreadParams") or {}).get("operations") or {}
    check("'view' on export_image is read by the add-in", "view" not in (unread.get("1") or []), unread)
    check("the dry run wrote no file", not (HERE / "results" / "live_v0432" / "check.png").exists())

print("\nFAILED: " + ", ".join(FAILED) if FAILED else "\nALL CHECKS OK", flush=True)
sys.exit(1 if FAILED else 0)
