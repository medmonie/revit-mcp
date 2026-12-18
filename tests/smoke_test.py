"""End-to-end test of the MCP server WITHOUT Revit.

Starts fake_bridge.py, launches server.py over stdio exactly like Claude does, and exercises the single
`revit` tool: reads, help, the edit path, the declined-permission path and error handling.
Also checks that the catalogue matches the add-in sources (names AND parameter names), that the version
numbers agree and that docs/ACTIONS.md is current.

    python tests/smoke_test.py
"""
from __future__ import annotations

import asyncio
import json
import os
import re
import socket
import subprocess
import sys
import tempfile
import threading
import time
import uuid
from contextlib import contextmanager
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

ROOT = Path(__file__).resolve().parent.parent
SERVER = ROOT / "server" / "server.py"
sys.path.insert(0, str(ROOT / "server"))
import bridge_client  # noqa: E402
import catalog  # noqa: E402
from fake_bridge import DOCUMENT_ID


@contextmanager
def own_bridge_folder(folder):
    """The workbook modules read allowed_roots.txt next to bridge.json. Point them at the test's own folder, so a
    list on this PC (%LOCALAPPDATA%\\RevitMcpBridge) cannot refuse the test's temporary files."""
    before = os.environ.get("REVIT_BRIDGE_FILE")
    os.environ["REVIT_BRIDGE_FILE"] = str(Path(folder) / "bridge.json")
    try:
        yield
    finally:
        if before is None:
            os.environ.pop("REVIT_BRIDGE_FILE", None)
        else:
            os.environ["REVIT_BRIDGE_FILE"] = before


def parse(result):
    if result.isError:
        raise AssertionError(result.content[0].text)
    return json.loads(result.content[0].text)


async def run(session, action, params=None):
    args = params or {}
    if action in ("edit", "excel_to_model"):
        args = edit_request(args)
    return parse(await session.call_tool("revit", {"action": action, "params": args}))


def edit_request(params):
    return {"document_id": DOCUMENT_ID, "operation_id": uuid.uuid4().hex, **params}


async def expect_error(session, action, params, needle):
    res = await session.call_tool("revit", {"action": action, "params": params})
    assert res.isError, f"{action} should have failed"
    assert needle.lower() in res.content[0].text.lower(), res.content[0].text
    return res.content[0].text


def server_params(bridge_file: Path, **extra) -> StdioServerParameters:
    return StdioServerParameters(command=sys.executable, args=[str(SERVER)],
                                 env={**os.environ, "REVIT_BRIDGE_FILE": str(bridge_file), **extra})


async def single_tool(bridge_file: Path) -> None:
    async with stdio_client(server_params(bridge_file)) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            tools = (await session.list_tools()).tools
            await expect_error(session, "select_revit", {"pid": 1.5}, "process ID")
            await expect_error(session, "edit", {"dry_run": None, "operations": [{"op": "save"}]}, "dry_run")
            await expect_error(session, "edit", {"dryRun": True, "operations": [{"op": "save"}]}, "Unknown edit")
            assert [t.name for t in tools] == ["revit"], [t.name for t in tools]
            desc = tools[0].description
            for name in list(catalog.READ_ACTIONS) + list(catalog.EDIT_OPS) + list(catalog.LOCAL_ACTIONS):
                assert name in desc, f"{name} missing from the tool description"
            # compact by default: names and parameter names, no summaries (REVIT_MCP_DESCRIPTION=full adds them).
            # Budget raised 35000 -> 40000 in 0.55.0: the default since 0.52.0 is three tools (edit about 27,000 chars); this is
            # the REVIT_MCP_TOOLS=one fallback.
            assert len(desc) < 40000 and catalog.READ_ACTIONS["takeoff"][0] not in desc and "topic=<name>" in desc, len(desc)
            print(f"one tool 'revit', description {len(desc)} chars, "
                  f"{len(catalog.READ_ACTIONS)} read actions, {len(catalog.EDIT_OPS)} edit operations")

            levels = await run(session, "list_levels")
            assert [lv["name"] for lv in levels["levels"]] == ["Level 1", "Level 2"], levels
            cols = await run(session, "get_elements", {"category": "columns"})
            assert cols["count"] == 2, cols
            page = await run(session, "get_elements", {"category": "columns", "limit": 1})
            next_page = await run(session, "get_elements", {"category": "columns", "limit": 1, "after_id": page["nextAfterId"]})
            assert page["elements"][0]["id"] == 1001 and next_page["elements"][0]["id"] == 1002
            qty = await run(session, "takeoff", {"category": "columns"})
            assert qty["rows"][0]["volume_m3"] == 1.12, qty
            print("read actions ok")

            h = await run(session, "help")
            assert h["plugin"]["missingInPlugin"] == [] and h["plugin"]["undocumentedInCatalogue"] == [], h["plugin"]
            # without a topic: names and summaries by group; parameters come with a topic, or all of it with 'all'
            assert h["readActions"]["Quantities"]["takeoff"] == catalog.READ_ACTIONS["takeoff"][0], h["readActions"]["Quantities"]
            assert sum(len(g) for g in h["editOperations"].values()) == len(catalog.EDIT_OPS) and "topic" in h["how"], h["how"]
            everything = await run(session, "help", {"topic": "all"})
            assert "top_level?" in everything["editOperations"]["column_create"]["params"] and "plugin" in everything
            assert len(json.dumps(h)) * 2 < len(json.dumps(everything)), (len(json.dumps(h)), len(json.dumps(everything)))
            one = await run(session, "help", {"topic": "column_create"})
            assert "top_level?" in one["column_create"]["params"], one
            print("help ok")

            assert (await run(session, "ping"))["editingAllowed"] is False
            await expect_error(session, "edit", edit_request({"document_id": "wrong", "operations": [{"op": "save"}]}),
                               "does not match")
            await expect_error(session, "edit", {"document_id": "", "operations": [{"op": "save"}]}, "document_id")
            # no document_id / operation_id: still accepted (the server generates the operation id)
            first = parse(await session.call_tool("revit", {"action": "edit", "params": {"operations": [{"op": "save"}]}}))
            assert first["applied"] is False and first["permission"] == "not granted" and first["operationId"], first
            dry = await run(session, "edit", {"dry_run": True, "operations": [{"op": "level_create", "name": "L3", "elevation": 7000}]})
            assert dry["applied"] is False and dry["dryRun"] is True, dry
            batch = edit_request({"operations": [
                {"op": "grid_layout", "x": [0, 6000, 12000], "y": [0, 5000]},
                {"op": "column_create", "type": "400 x 400mm", "level": "Level 1", "top_level": "Level 2",
                 "points": [[0, 0], [6000, 0], [12000, 0]]}]})
            done = await run(session, "edit", batch)
            assert done["applied"] is True and done["operations"] == 2, done
            assert (await run(session, "edit", batch)) == done
            receipt = await run(session, "get_operation_status", {"operation_id": batch["operation_id"], "pid": done["pid"]})
            assert receipt["state"] == "completed" and receipt["result"]["modelEditCount"] == 1, receipt
            await expect_error(session, "edit", {**batch, "operations": [{"op": "save"}]}, "different request")
            assert (await run(session, "ping"))["editingAllowed"] is True   # granted once, stays granted
            # without an id: the writes this server dispatched, so a client that lost a reply can find its edit
            recent = (await run(session, "get_operation_status"))["operations"]
            mine = [o for o in recent if o["operationId"] == batch["operation_id"]]
            assert [o["state"] for o in mine] == ["rejected", "answered", "answered"], mine   # newest first: reuse refused, replay, edit
            assert mine[-1]["applied"] is True and mine[-1]["replyDelivered"] is True and "revit" not in mine[0], mine
            # a misspelled read option is reported, a documented one is not (the fake bridge lists every key as unread)
            levels = await run(session, "list_levels", {"units": "m", "limt": 5})
            assert levels["ignoredParams"]["params"] == ["limt"], levels
            assert "ignoredParams" not in await run(session, "list_levels", {"units": "m"})
            # a misspelled option of an edit operation is refused before anything reaches Revit, dry run or not
            typo_ops = [{"op": "level_create", "name": "T1", "elevation": 1000},
                        {"op": "level_create", "name": "T2", "elevation": 2000, "if_exist": "skip"}]
            sent = bridge_client.call("last_ops", connection=bridge_file)
            for dry in (True, False):
                text = await expect_error(session, "edit", {"dry_run": dry, "operations": typo_ops}, "Operation 2 (level_create)")
                assert "did you mean 'if_exists'" in text and "Nothing was sent" in text and "elevation, name?" in text, text
            assert bridge_client.call("last_ops", connection=bridge_file) == sent, "an edit with an unknown parameter reached the bridge"
            await run(session, "edit", {"dry_run": True, "operations": [
                {"op": "level_create", "name": "T2", "elevation": 2000, "if_exists": "skip"}]})   # spelled right: accepted
            grouped = await run(session, "help", {"topic": "Quantities"})
            assert "takeoff" in grouped["Quantities"]["entries"], grouped
            several = await run(session, "help", {"topic": ["takeoff", "column_create"]})
            assert set(several) == {"takeoff", "column_create"}, several
            big = {"operations": [{"op": "column_create", "points": [[1.0, 2.0]] * 500000}]}
            assert "Nothing was sent" in await expect_error(session, "edit", edit_request(big), "4 MB")
            print("edit path ok (permission granted once, then reused)")

            with tempfile.TemporaryDirectory() as out:
                xlsx = Path(out) / "QS.xlsx"
                rep = await run(session, "qs_report", {"path": str(xlsx)})
                assert xlsx.exists() and rep["totals"]["concrete_m3"] == 12.75, rep
                assert rep["sheets"] == ["Summary", "Concrete", "Other Materials", "Elements", "Steel", "Rebar", "Formwork", "QA", "Notes"], rep["sheets"]
                assert any("material problems" in w for w in rep["warnings"]), rep["warnings"]
                assert any("overlap pair(s) need review" in w for w in rep["warnings"]), rep["warnings"]
                from openpyxl import load_workbook
                wb = load_workbook(xlsx)
                assert wb["Concrete"]["E4"].value == "=SUM(E2:E3)", wb["Concrete"]["E4"].value   # totals are live formulas
                qa_text = [c.value for row in wb["QA"].iter_rows() for c in row if c.value is not None]
                assert "coincident_geometry" in qa_text and 1.15 in qa_text
                assert wb["Other Materials"]["C2"].value == "Brick"
                await expect_error(session, "qs_report", {"path": str(xlsx)}, "already exists")
                await expect_error(session, "qs_report", {"path": "relative.xlsx"}, "full path")
            print("qs_report ok: concrete classification, formulas, overlap review and overwrite protection")

            with tempfile.TemporaryDirectory() as out:
                xlsx = Path(out) / "MEP.xlsx"
                rep = await run(session, "mep_report", {"path": str(xlsx)})
                assert xlsx.exists() and rep["totalsByCategoryM"] == {"Ducts": 12.5, "Pipes": 4.0}, rep
                assert rep["sheets"] == ["Summary", "By system", "By size", "By type", "By level", "Fittings and devices", "Insulation",
                                         "Panels", "Circuits", "Not on a circuit", "Notes"], rep["sheets"]
                assert any("neither insulation nor lining" in w for w in rep["warnings"]) and any("on no circuit" in w for w in rep["warnings"]), rep
                from openpyxl import load_workbook
                wb = load_workbook(xlsx)
                assert wb["Summary"]["B11"].value.startswith("=SUMIF('By system'!A2:A3,A11"), wb["Summary"]["B11"].value   # live formulas
                assert wb["By system"]["D4"].value == "=SUM(D2:D3)", wb["By system"]["D4"].value
                assert wb["Fittings and devices"]["B2"].value == "Fire Damper : Std"
                assert wb["Circuits"]["E2"].value == "Sockets"
                lean = await run(session, "mep_report", {"path": str(Path(out) / "MEP2.xlsx"), "insulation": False, "electrical": False})
                assert "Insulation" not in lean["sheets"] and "Panels" not in lean["sheets"], lean["sheets"]
                await expect_error(session, "mep_report", {"path": str(xlsx)}, "already exists")
            print("mep_report ok: runs by system / size / type / level, counts, insulation, electrical, formulas, overwrite protection")

            with tempfile.TemporaryDirectory() as out:
                xlsx = Path(out) / "Rooms.xlsx"
                rep = await run(session, "room_report", {"path": str(xlsx)})
                assert rep["sheets"] == ["Summary", "Rooms", "Finishes", "By finish", "Wall faces by type", "Openings", "QA", "Notes"], rep["sheets"]
                assert rep["rooms"] == 2 and rep["skipped"] == 1 and any("no mark" in w for w in rep["warnings"]), rep
                from openpyxl import load_workbook
                wb = load_workbook(xlsx)
                assert wb["Finishes"]["E4"].value == "=SUM(E2:E3)", wb["Finishes"]["E4"].value
                assert wb["By finish"]["B3"].value == "=SUMPRODUCT(--EXACT(Finishes!D2:D3,A3),Finishes!E2:E3)", wb["By finish"]["B3"].value
                assert wb["Wall faces by type"]["C2"].value == 90.0
                await expect_error(session, "room_report", {"path": str(xlsx)}, "already exists")
            print("room_report ok: rooms, finishes with measured areas, totals per finish (formulas), wall faces, openings, QA")

            with tempfile.TemporaryDirectory() as out:
                from openpyxl import load_workbook
                px = Path(out) / "params.xlsx"
                exp = await run(session, "params_to_excel", {"path": str(px), "category": "columns", "params": ["Mark", "Comments"]})
                assert exp["elements"] == 2, exp
                wb = load_workbook(px)
                ws = wb["Parameters"]
                assert [c.value for c in ws[1]] == ["id", "category", "family", "type", "level", "Mark", "Comments"]
                ws["F2"] = "C1"                                   # edit one cell
                wb.save(px)
                dry = await run(session, "params_from_excel", {"path": str(px), "dry_run": True})
                assert dry["elementsPlanned"] == 1 and dry["elementsChanged"] == 0, dry
                assert dry["sample"][0]["changes"]["Mark"]["excel"] == "C1", dry
                done = await run(session, "params_from_excel", {"path": str(px)})
                assert done["batches"][0]["applied"] is True and done["elementsChanged"] == 1, done
                again = await run(session, "params_from_excel", {"path": str(px)})
                assert again["changes"] == 0, again               # written once, nothing left to change
                wb["_RevitBridge"]["B1"] = "another-model"
                wb.save(px)
                await expect_error(session, "params_from_excel", {"path": str(px)}, "different Revit model")

                tx = Path(out) / "model.xlsx"
                tpl = await run(session, "excel_template", {"path": str(tx)})
                assert "Columns" in tpl["sheets"], tpl
                wb = load_workbook(tx)
                wb["Levels"].append(["L1", 4000, "structural"])
                wb["Grids"].append(["A", 0, -2000, 0, 8000])
                wb["Grids"].append(["1", -2000, 0, 8000, 0])
                for x, y in ((0, 0), (6000, 0)):
                    wb["Columns"].append(["C9", "L0", "L1", x, y])
                wb["Beams"].append(["B1", "L1", 0, 0, 6000, 0])
                wb["Slabs"].append(["S200", "L1", "0,0; 6000,0; 6000,6000; 0,6000"])
                wb.save(tx)
                built = await run(session, "excel_to_model", {"path": str(tx), "dry_run": True})
                assert built["elementsByOperation"] == {"level_create": 1, "grid_create": 2, "column_create": 2,
                                                        "beam_create": 1, "floor_create": 1}, built
                assert built["result"]["dryRun"] is True, built
                wb = load_workbook(tx)
                wb["Columns"].append(["C9", "L0", "L1", "abc", 0])
                wb.save(tx)
                await expect_error(session, "excel_to_model", edit_request({"path": str(tx)}), "Columns row 4: 'x' must be a number")
            print("Excel round trip and Excel-to-model ok")

            sessions = (await run(session, "list_revit_sessions"))["sessions"]
            assert len(sessions) == 1 and sessions[0]["reachable"] and sessions[0]["revit"] == "2027", sessions
            chosen = await run(session, "select_revit", {"revit": "2027"})
            assert chosen["selected"]["pid"] == sessions[0]["pid"], chosen
            assert (await run(session, "list_levels"))["levels"], "calls must still work after select_revit"
            assert (await run(session, "select_revit", {"pid": "auto"}))["selected"] == "auto"
            await expect_error(session, "select_revit", {"pid": 1}, "no reachable revit")
            print("session listing and selection ok")

            await expect_error(session, "edit", edit_request({"operations": [{"op": "no_such_op"}]}), "unknown edit operation")
            await expect_error(session, "edit", {}, "non-empty list")
            await expect_error(session, "column_create", {"type": "X"}, "is an edit operation")
            await expect_error(session, "no_such_action", {}, "unknown action")
            print("error paths ok")


async def declined(bridge_file: Path) -> None:
    async with stdio_client(server_params(bridge_file)) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            res = await run(session, "edit", {"operations": [{"op": "level_create", "elevation": 1}]})
            assert res["applied"] is False and res["permission"] == "not granted", res
            print("declined permission ok: nothing applied")


async def split_tools(bridge_file: Path) -> None:
    async with stdio_client(server_params(bridge_file, REVIT_MCP_SPLIT="1")) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            listed = (await session.list_tools()).tools
            tools = sorted(t.name for t in listed)
            assert tools == ["revit_edit", "revit_read"], tools
            assert all(t.annotations.idempotentHint is False for t in listed), [t.annotations for t in listed]
            close = {"document_id": "fake-session:fake-model", "discard_changes": True}
            bad = await session.call_tool("revit_read", {"action": "model_close", "params": close})
            assert bad.isError and "requires revit_edit" in bad.content[0].text
            bad = await session.call_tool("revit_edit", {**close, "dry_run": True})
            assert bad.isError and "only document_id" in bad.content[0].text
            assert parse(await session.call_tool("revit_edit", close))["discardedChanges"] is True
            bad = await session.call_tool("revit_edit", {"worksharing_action": "reload_latest", "dry_run": True})
            assert bad.isError and "no dry run" in bad.content[0].text
            for action in catalog.WORKSHARE_ACTIONS:
                args = {"worksharing_action": action, "worksharing_params": {"confirm": True} if action in
                        ("sync_with_central", "relinquish") else ({"ids": [1001]} if action == "checkout" else {})}
                result = parse(await session.call_tool("revit_edit", args))
                assert result["method"] == action and result["operationId"]
            bad = await session.call_tool("revit_edit", {"dryRun": True, "operations": [{"op": "save"}]})
            assert bad.isError and "additionalProperties" in bad.content[0].text
            bad = await session.call_tool("revit_edit", {"excel_action": "excel_to_model", "path": "x.xlsx",
                                                        "operations": [{"op": "save"}]})
            assert bad.isError and "Choose one" in bad.content[0].text
            res = await session.call_tool("revit_read", {"action": "edit", "params": {"operations": [{"op": "save"}]}})
            assert res.isError, "the read tool must refuse edits"
            res = await session.call_tool("revit_read", {"action": "excel_to_model", "params": {"path": "C:/x.xlsx"}})
            assert res.isError and "revit_edit" in res.content[0].text, "the read tool must refuse excel_to_model"
            first = parse(await session.call_tool("revit_edit", edit_request({"operations": [{"op": "save"}]})))
            assert first["permission"] == "not granted", first   # the first edit only asks
            ok = parse(await session.call_tool("revit_edit", edit_request({"operations": [{"op": "save"}]})))
            assert ok["applied"] is True, ok
            print("split mode ok: revit_read refuses edits, revit_edit applies them")


async def three_tools(bridge_file: Path) -> None:
    """REVIT_MCP_TOOLS=three (G46): revit_read changes nothing and says so (readOnlyHint), revit_session takes the
    actions with effects outside the model, revit_edit the model changes; each refuses the others' actions."""
    async with stdio_client(server_params(bridge_file, REVIT_MCP_TOOLS="three")) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            listed = {t.name: t for t in (await session.list_tools()).tools}
            assert sorted(listed) == ["revit_edit", "revit_read", "revit_session"], sorted(listed)
            ra, sa, ea = (listed[n].annotations for n in ("revit_read", "revit_session", "revit_edit"))
            assert ra.readOnlyHint is True and ra.destructiveHint is False, ra
            assert sa.readOnlyHint is False and sa.destructiveHint is True, sa
            assert ea.readOnlyHint is False and ea.destructiveHint is True, ea
            rd, sd = listed["revit_read"].description, listed["revit_session"].description
            assert "- takeoff(" in rd and "- show_elements(" not in rd and "- qs_report(" not in rd, "pure read description"
            assert "- show_elements(" in sd and "- qs_report(" in sd and "- takeoff(" not in sd, "session description"
            assert parse(await session.call_tool("revit_read", {"action": "ping"}))["bridgeVersion"] == catalog.BRIDGE_VERSION
            for name in catalog.SESSION_ACTIONS:
                bad = await session.call_tool("revit_read", {"action": name, "params": {}})
                assert bad.isError and "revit_session" in bad.content[0].text, (name, bad.content[0].text)
            bad = await session.call_tool("revit_read", {"action": "edit", "params": {"operations": [{"op": "save"}]}})
            assert bad.isError, "revit_read must refuse edits"
            bad = await session.call_tool("revit_session", {"action": "ping"})
            assert bad.isError and "not a session action" in bad.content[0].text, bad.content[0].text
            for name, params in (("edit", {"operations": [{"op": "save"}]}), ("excel_to_model", {"path": "C:/x.xlsx"}),
                                 ("reload_latest", {}), ("level_create", {"elevation": 1})):
                bad = await session.call_tool("revit_session", {"action": name, "params": params})
                assert bad.isError and "revit_edit" in bad.content[0].text, (name, bad.content[0].text)
            close = {"document_id": "fake-session:fake-model", "discard_changes": True}
            bad = await session.call_tool("revit_session", {"action": "model_close", "params": close})
            assert bad.isError and "requires revit_edit" in bad.content[0].text, bad.content[0].text
            assert "sessions" in parse(await session.call_tool("revit_read", {"action": "list_revit_sessions"}))
            res = await session.call_tool("revit_session", {"action": "cancel", "params": {}})
            assert not res.isError, res.content[0].text
            assert parse(await session.call_tool("revit_edit", close))["discardedChanges"] is True
            print("three tools ok: revit_read read-only, revit_session for session actions, revit_edit for changes")


async def lenient_full(bridge_file: Path) -> None:
    """REVIT_MCP_LENIENT_PARAMS=1: an unknown edit parameter is sent and reported afterwards, as before 0.43.2.
    REVIT_MCP_DESCRIPTION=full: the description carries every summary and parameter description."""
    env = {"REVIT_MCP_LENIENT_PARAMS": "1", "REVIT_MCP_DESCRIPTION": "full"}
    async with stdio_client(server_params(bridge_file, **env)) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            desc = (await session.list_tools()).tools[0].description
            assert catalog.READ_ACTIONS["takeoff"][0] in desc and len(desc) > 60000, len(desc)
            typo = await run(session, "edit", {"dry_run": True, "operations": [
                {"op": "level_create", "name": "T1", "elevation": 1000}, {"op": "level_create", "name": "T2", "elevation": 2000, "if_exist": "skip"}]})
            assert typo["ignoredParams"]["operations"] == [{"operation": 2, "op": "level_create", "params": ["if_exist"]}], typo
    print("lenient parameters and full description ok")


async def old_addin(bridge_file: Path) -> None:
    async with stdio_client(server_params(bridge_file)) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            await expect_error(session, "edit", edit_request({"operations": [{"op": "save"}]}), "incompatible add-in")
            assert (await run(session, "ping"))["editingAllowed"] is False


async def switched_document(bridge_file: Path) -> None:
    async with stdio_client(server_params(bridge_file)) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            await expect_error(session, "edit", {"operations": [{"op": "save"}]}, "does not match document_id")
            assert (await run(session, "get_edit_permission"))["editingAllowed"] is False


async def rollback(bridge_file: Path) -> None:
    async with stdio_client(server_params(bridge_file)) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            args = edit_request({"operations": [{"op": "save"}]})
            message = await expect_error(session, "edit", args, "fixture rollback")
            assert args["operation_id"] in message


async def postcommit(bridge_file: Path) -> None:
    async with stdio_client(server_params(bridge_file)) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            message = await expect_error(session, "edit", edit_request({"operations": [{"op": "save"}]}), "were committed")
            assert "do not send this edit again" in message.lower() and "fixture save failed" in message


def client_config_regression() -> None:
    """install.bat's --configure-clients / uninstall.bat's --remove-clients: merge, keep other servers, refuse bad JSON."""
    with tempfile.TemporaryDirectory() as tmp:
        t = Path(tmp)
        roaming, store = t / "Roaming" / "Claude", t / "Local" / "Packages" / "Claude_x" / "LocalCache" / "Roaming" / "Claude"
        v6 = t / "Local" / "Claude-Data" / "claude_abc"
        gemini, antigravity = t / "cli" / ".gemini", t / "home" / ".gemini" / "config"
        roaming.mkdir(parents=True); store.mkdir(parents=True); v6.mkdir(parents=True); (t / "home" / ".codex").mkdir(parents=True)
        gemini.mkdir(parents=True); antigravity.mkdir(parents=True)
        (v6 / "claude_desktop_config.json").write_text('{"preferences": {"k": 2}, "mcpServers": {"sap2000": {"command": "s.exe"}, '
                                                       '"revit": {"command": "python.exe", "args": ["server.py"], "env": {"A": "1"}}}}',
                                                       encoding="utf-8")
        (roaming / "claude_desktop_config.json").write_text('{"mcpServers": {"civil3d": {"command": "c.exe"}}, "x": 1}',
                                                            encoding="utf-8-sig")
        # Codex: variables the user added to the revit entry (one with a name TOML must quote) survive the rewrite
        (t / "home" / ".codex" / "config.toml").write_text(
            '[mcp_servers.civil3d]\ncommand = "c"\n\n[mcp_servers.revit]\ncommand = "old.exe"\n\n'
            '[mcp_servers.revit.env]\nREVIT_MCP_DESCRIPTION = "full"\n"my.var" = "x"\n\n[[profiles]]\nname = "p"\n', encoding="utf-8")
        # Gemini CLI: a settings file with a BOM, another server, an old python entry with the user's own env
        (gemini / "settings.json").write_text(
            '{"ui": {"theme": "dark"}, "mcpServers": {"civil3d": {"command": "c.exe"}, '
            '"revit": {"command": "python.exe", "args": ["server.py"], "timeout": 5000, "env": {"KEEP": "1"}}}}', encoding="utf-8-sig")
        # Antigravity: the folder exists, the file does not; the other Antigravity folder does not exist
        env = {k: v for k, v in os.environ.items() if k != "CODEX_HOME"}     # this PC's own settings stay out of it
        env.update({"APPDATA": str(t / "Roaming"), "LOCALAPPDATA": str(t / "Local"), "USERPROFILE": str(t / "home"),
                    "GEMINI_CLI_HOME": str(t / "cli")})
        def run(*args):
            return subprocess.run([sys.executable, str(SERVER), *args], env=env, capture_output=True, text=True, timeout=60)
        r = run("--configure-clients", r"C:\x\revit-mcp-server.exe")
        assert r.returncode == 0, r.stdout + r.stderr
        for f in (roaming, store):
            cfg = json.loads((f / "claude_desktop_config.json").read_text(encoding="utf-8"))
            assert cfg["mcpServers"]["revit"] == {"command": r"C:\x\revit-mcp-server.exe", "env": {"REVIT_MCP_TOOLS": "three"}}, cfg
        # an existing entry keeps what the user added (env); the old python + server.py arguments go
        cfg = json.loads((v6 / "claude_desktop_config.json").read_text(encoding="utf-8"))
        assert cfg["mcpServers"]["revit"] == {"command": r"C:\x\revit-mcp-server.exe", "env": {"A": "1", "REVIT_MCP_TOOLS": "three"}}, cfg
        cfg = json.loads((v6 / "claude_desktop_config.json").read_text(encoding="utf-8"))
        assert cfg["preferences"] == {"k": 2} and cfg["mcpServers"]["sap2000"] == {"command": "s.exe"}, cfg
        import tomllib
        codex = tomllib.loads((t / "home" / ".codex" / "config.toml").read_text(encoding="utf-8"))
        entry = codex["mcp_servers"]["revit"]
        assert entry["command"] == r"C:\x\revit-mcp-server.exe" and "civil3d" in codex["mcp_servers"], codex
        assert entry["tool_timeout_sec"] >= 3000 and entry["startup_timeout_sec"] >= 30, entry
        assert entry["env"] == {"REVIT_MCP_SPLIT": "1", "REVIT_MCP_DESCRIPTION": "full", "my.var": "x"}, entry
        assert codex["profiles"] == [{"name": "p"}], codex      # a [[table array]] after the revit tables is kept
        raw = (gemini / "settings.json").read_bytes()
        assert not raw.startswith(b"\xef\xbb\xbf"), "Gemini CLI settings must be written without a BOM"
        cfg = json.loads(raw.decode("utf-8"))
        assert cfg["ui"] == {"theme": "dark"} and cfg["mcpServers"]["civil3d"] == {"command": "c.exe"}, cfg
        assert cfg["mcpServers"]["revit"] == {"command": r"C:\x\revit-mcp-server.exe", "timeout": 3600000,
                                              "env": {"KEEP": "1", "REVIT_MCP_SPLIT": "1"}}, cfg
        cfg = json.loads((antigravity / "mcp_config.json").read_text(encoding="utf-8"))     # its own key, in seconds
        assert cfg == {"mcpServers": {"revit": {"command": r"C:\x\revit-mcp-server.exe", "timeoutSeconds": 3600,
                                                "env": {"REVIT_MCP_SPLIT": "1"}}}}, cfg
        assert not (t / "home" / ".gemini" / "antigravity").exists() and not (t / "home" / ".gemini" / "settings.json").exists()
        cfg = json.loads((roaming / "claude_desktop_config.json").read_text(encoding="utf-8"))
        assert cfg["mcpServers"]["civil3d"] == {"command": "c.exe"} and cfg["x"] == 1, cfg
        assert "[mcp_servers.revit]" in (t / "home" / ".codex" / "config.toml").read_text()
        again = run("--configure-clients", r"C:\x\revit-mcp-server.exe").stdout
        assert again.count("already configured") == 6, again  # three Claude files, Codex, Gemini CLI, Antigravity: nothing rewritten
        # what the user chose is kept: one tool instead of two, a longer timeout, no limit at all in Antigravity
        (gemini / "settings.json").write_text(json.dumps({"mcpServers": {"revit": {
            "command": r"C:\x\revit-mcp-server.exe", "timeout": 7200000, "env": {"REVIT_MCP_SPLIT": "0"}}}}), encoding="utf-8")
        (antigravity / "mcp_config.json").write_text(json.dumps({"mcpServers": {"revit": {
            "command": r"C:\x\revit-mcp-server.exe", "timeoutSeconds": -1, "env": {"REVIT_MCP_SPLIT": "1"}}}}), encoding="utf-8")
        again = run("--configure-clients", r"C:\x\revit-mcp-server.exe").stdout
        assert again.count("already configured") == 6, again
        r = run("--remove-clients")
        assert r.returncode == 0 and "revit" not in json.loads((roaming / "claude_desktop_config.json").read_text())["mcpServers"]
        assert json.loads((gemini / "settings.json").read_text()) == {"mcpServers": {}}, (gemini / "settings.json").read_text()
        assert json.loads((antigravity / "mcp_config.json").read_text()) == {"mcpServers": {}}
        codex = tomllib.loads((t / "home" / ".codex" / "config.toml").read_text(encoding="utf-8"))
        assert "revit" not in codex["mcp_servers"] and codex["profiles"] == [{"name": "p"}], codex
        assert not list(t.rglob("*.tmp")), "a temporary settings file was left behind"
        (roaming / "claude_desktop_config.json").write_text('{"mcpServers": {,}', encoding="utf-8")
        r = run("--configure-clients", r"C:\x.exe")
        assert r.returncode == 1 and "not valid JSON" in r.stdout, r.stdout
        assert (roaming / "claude_desktop_config.json").read_text() == '{"mcpServers": {,}', "a broken file must not be overwritten"
    print("client configuration ok: merged, kept other servers and entry settings, store app, Claude Desktop 6.x, Codex / ChatGPT, "
          "Gemini CLI and Antigravity with their timeouts, removal, broken JSON left alone")


def bbs_regression() -> None:
    import bbs_report
    with tempfile.TemporaryDirectory() as tmp, own_bridge_folder(tmp):
        path = Path(tmp) / "schedule.xlsx"
        path.write_bytes(b"original workbook")
        for truncated in (True, False):
            data = {"truncated": truncated, "count": 2, "bars": [{"id": 1}], "totalWeightKg": 20}
            try:
                bbs_report.build(lambda *args: data, {"path": str(path), "overwrite": True})
            except ValueError as exc:
                assert "incomplete" in str(exc)
            else:
                raise AssertionError("Incomplete reinforcement schedule accepted")
            assert path.read_bytes() == b"original workbook"


def workbook_regressions() -> None:
    import zipfile
    from openpyxl import Workbook, load_workbook
    import excel_io
    import mep_report
    import room_report
    import xlsx_util
    from excel_io import FIXED, MODEL_SHEET, SCHEMA, _same, params_from_excel

    assert not _same("001", "1", "String") and not _same("A ", "A", "String")
    assert not _same("FALSE", True, "Boolean") and _same("FALSE", False, "Boolean")
    detail = {"key": "bip:ALL_MODEL_MARK", "kind": "String", "readOnly": False, "target": "instance"}
    planned = []

    def call(method, params, **_):
        if method == "get_elements":
            return {"elements": [{"id": int(eid), "category": "Columns", "family": "F", "type": "C1", "level": "L1",
                                  "params": {"Mark": "001"}, "parameterInfo": {"Mark": detail}} for eid in params["ids"]]}
        planned.append(len(params["operations"]))
        return {"applied": len(planned) == 1, "dryRun": False}

    with tempfile.TemporaryDirectory() as tmp, own_bridge_folder(tmp):
        path = Path(tmp).resolve() / "legacy.xlsx"
        wb = Workbook()
        ws = wb.active
        ws.title = "Parameters"
        ws.append(FIXED + ["Mark"])
        for i in range(1, 502):
            ws.append([i, "Columns", "F", "C1", "L1", "1"])
        wb.save(path)
        args = {"path": str(path), "document_id": DOCUMENT_ID}
        result = params_from_excel(call, args, {"documentId": DOCUMENT_ID})
        assert planned == [500, 1] and result["elementsPlanned"] == 501 and result["elementsChanged"] == 500, result
        ws["F2"] = "=1+1"
        wb.save(path)
        try:
            params_from_excel(call, args, {"documentId": DOCUMENT_ID})
        except ValueError as exc:
            assert "formula" in str(exc)
        else:
            raise AssertionError("formula cell was accepted as an edit")
        ws.title = "Sheet1"                       # not a params_to_excel workbook: say so, by sheet name
        wb.save(path)
        try:
            params_from_excel(call, args, {"documentId": DOCUMENT_ID})
        except ValueError as exc:
            assert "no 'Parameters' sheet" in str(exc) and "Sheet1" in str(exc), exc
        else:
            raise AssertionError("a workbook without a Parameters sheet was accepted")

        # ---- 0.43.3 (from the Gemini review of 0.43.2)
        t = Path(tmp).resolve()
        for bad in (str(t / "book:stream.xlsx"), str(t / "book.xlsx") + ":s.xlsx"):      # NTFS alternate data streams
            try:
                xlsx_util.xlsx_path({"path": bad}, must_exist=False)
            except ValueError as exc:
                assert "':'" in str(exc), exc
            else:
                raise AssertionError("a path naming an alternate data stream was accepted")
        for value, expected in ((None, 7), (25, 25), (25.0, 25)):
            assert xlsx_util.whole_number({"limit": value}, "limit", 7) == expected
        assert xlsx_util.whole_number({}, "limit", 7) == 7
        for value in (True, 0, -3, 2.5, "25"):
            try:
                xlsx_util.whole_number({"limit": value}, "limit", 7)
            except ValueError as exc:
                assert "whole number" in str(exc)
            else:
                raise AssertionError(f"limit {value!r} was accepted")

        # A workbook saved by a tool that writes no <dimension> gives short rows. Clearing the last parameter cell
        # must still clear the parameter, and an empty last baseline must not raise.
        detail_c = {"key": "bip:ALL_MODEL_INSTANCE_COMMENTS", "kind": "String", "readOnly": False, "target": "instance"}

        def modern(name, row, baseline):
            book = Workbook()
            sheet = book.active
            sheet.title = "Parameters"
            sheet.append(FIXED + ["Mark", "Comments"])
            sheet.append([1, "Columns", "F", "C1", "L1", *row])
            meta = book.create_sheet(MODEL_SHEET)
            meta.append([SCHEMA, "mk1"])
            meta.append(["id", "uniqueId", "Mark", "Mark baseline", "Comments", "Comments baseline"])
            meta.append(["1", "uid-1", json.dumps(detail), "001", json.dumps(detail_c), *baseline])
            book.save(t / "full.xlsx")
            with zipfile.ZipFile(t / "full.xlsx") as zin, zipfile.ZipFile(t / name, "w", zipfile.ZIP_DEFLATED) as zout:
                for item in zin.infolist():
                    data = zin.read(item.filename)
                    if item.filename.startswith("xl/worksheets/"):
                        data, found = re.subn(rb"<dimension[^>]*/>", b"", data)
                        assert found == 1, item.filename
                    zout.writestr(item, data)
            sent = []

            def modern_call(method, p, **_):
                if method == "get_elements":
                    return {"elements": [{"id": 1, "uniqueId": "uid-1", "category": "Columns", "family": "F", "type": "C1", "level": "L1",
                                          "params": {detail["key"]: "001", detail_c["key"]: "old"},
                                          "parameterInfo": {detail["key"]: detail, detail_c["key"]: detail_c}}]}
                sent.append(p)
                return {"applied": True, "dryRun": False}
            return params_from_excel(modern_call, {"path": str(t / name)}, {"documentId": DOCUMENT_ID, "modelKey": "mk1"}), sent

        result, sent = modern("cleared.xlsx", ["001"], ["old"])                 # Comments cell emptied by the user
        assert result["elementsChanged"] == 1 and sent[0]["operations"][0]["values"] == {detail_c["key"]: ""}, (result, sent)
        result, sent = modern("no_baseline.xlsx", ["001", "new"], [])            # Comments had no value at export
        assert len(result["conflicts"]) == 1 and not sent, (result, sent)

        # excel_to_model: a top level given as the number 0 is its own wall group; 'nan' is not a coordinate
        walls = [{"type": "W", "level": "L1", "top_level": 0, "x1": 0, "y1": 0, "x2": 1000, "y2": 0},
                 {"type": "W", "level": "L1", "height": 3000, "x1": 0, "y1": 0, "x2": 0, "y2": 1000}]
        book = Workbook()
        book.remove(book.active)
        sheet = book.create_sheet("Walls")
        sheet.append(list(walls[0]) + ["height"])
        sheet.append([walls[0][k] for k in walls[0]] + [None])
        sheet.append(["W", "L1", None, 0, 0, 0, 1000, 3000])
        slabs = book.create_sheet("Slabs")
        slabs.append(["type", "level", "boundary"])
        slabs.append(["S", "L1", "0,0; 1000,0; nan,1000"])
        book.save(t / "model.xlsx")
        try:
            excel_io.excel_to_model(lambda *a, **k: {"applied": True, "dryRun": True}, {"path": str(t / "model.xlsx"), "dry_run": True},
                                    {"documentId": DOCUMENT_ID})
        except ValueError as exc:
            assert "nan,1000" in str(exc) and "not two numbers" in str(exc), exc
        else:
            raise AssertionError("a slab corner 'nan' was accepted")
        del book["Slabs"]
        book.save(t / "model.xlsx")
        batches = []
        excel_io.excel_to_model(lambda method, p=None, **k: batches.append(p) or {"applied": True, "dryRun": True},
                                {"path": str(t / "model.xlsx"), "dry_run": True}, {"documentId": DOCUMENT_ID})
        groups = [op for batch in batches for op in batch.get("operations", []) if op.get("op") == "wall_create"]
        assert len(groups) == 2 and sorted(g.get("top_level", "-") for g in groups) == ["-", "0"], groups

        # room_report: a finish is matched through its cell (quotes, * and > in a name; 'Tile' is not 'tile'), and a
        # model without rooms gives 0, not ranges that run backwards over the header
        def rooms_call(rooms):
            def call(method, p=None, **_):
                return ({"title": "T", "project": {}} if method == "get_project_info"
                        else {"rooms": rooms} if method == "room_finishes" else {"items": []})
            return call
        room = lambda i, floor, ceiling, wall: {"id": i, "number": str(100 + i), "name": "R", "level": "L1", "areaM2": 10.0,  # noqa: E731
                                                "finishes": {"floor": floor, "ceiling": ceiling, "wall": wall},
                                                "measured": {"floorM2": 10.0, "ceilingM2": 10.0, "wallNetM2": 20.0}}
        room_report.build(rooms_call([room(1, '12"x12" Tile', "*", ">50 screed"), room(2, "tile", "", "=1+1")]),
                          {"path": str(t / "rooms.xlsx")})
        by_finish = load_workbook(t / "rooms.xlsx")["By finish"]
        names = [c.value for c in by_finish["A"] if c.value]
        assert '12"x12" Tile' in names and "=1+1" in names and "(none given)" in names, names
        for row in by_finish.iter_rows(min_row=1):
            for cell in row[1:3]:
                if isinstance(cell.value, str) and cell.value.startswith("="):
                    assert re.fullmatch(r'=SUMPRODUCT\(--(EXACT\(Finishes![A-Z]2:[A-Z]3,A\d+\)|\(Finishes![A-Z]2:[A-Z]3=""\))(,Finishes![A-Z]2:[A-Z]3)?\)',
                                        cell.value), cell.value
            assert row[0].data_type != "f", row[0].value         # a finish named like a formula stays text
        room_report.build(rooms_call([]), {"path": str(t / "no_rooms.xlsx")})
        summary = load_workbook(t / "no_rooms.xlsx")["Summary"]
        totals = {row[0].value: row[1].value for row in summary.iter_rows() if row[0].value in ("Rooms", "Room area m2", "Wall net m2")}
        assert totals == {"Rooms": 0, "Room area m2": 0, "Wall net m2": 0}, totals
        try:
            room_report.build(rooms_call([]), {"path": str(t / "limit.xlsx"), "limit": 0})
        except ValueError as exc:
            assert "limit must be a whole number" in str(exc), exc
        else:
            raise AssertionError("room_report limit 0 was read as the default")
    print("typed comparisons, partial Excel apply, stream paths, short rows, wall groups and room formulas verified")


def workbook_budget_checks() -> None:
    """Input workbooks: size, expansion and cell budgets apply before anything is opened or sent."""
    import zipfile
    import xlsx_util
    from openpyxl import Workbook
    with tempfile.TemporaryDirectory() as tmp:
        bomb = Path(tmp) / "bomb.xlsx"
        with zipfile.ZipFile(bomb, "w", zipfile.ZIP_DEFLATED) as z:
            z.writestr("xl/worksheets/sheet1.xml", "0" * (8 * 1024 * 1024))
        try:
            xlsx_util.check_input_size(bomb)
            raise AssertionError("a highly compressed part must be refused")
        except ValueError as e:
            assert "unsafe" in str(e), e
        notzip = Path(tmp) / "text.xlsx"
        notzip.write_text("not a workbook")
        try:
            xlsx_util.check_input_size(notzip)
            raise AssertionError("a non-zip .xlsx must be refused")
        except ValueError as e:
            assert "not a valid" in str(e), e
        big = Path(tmp) / "rows.xlsx"
        wb = Workbook()
        ws = wb.active
        ws.title = "Levels"
        ws.append(["name", "elevation"])
        for i in range(60):
            ws.append([f"L{i}", i * 1000])
        wb.save(big)
        xlsx_util.check_input_size(big)   # small file: accepted
        budget = xlsx_util.CellBudget(max_cells=100, max_rows=1000)
        try:
            for i in range(2, 62):
                budget.row("Levels", i, 2)
            raise AssertionError("the cell budget must stop the read")
        except ValueError as e:
            assert "Nothing was sent" in str(e), e
    print("workbook budgets ok: bombs, non-zip files and too many cells are refused before reading")


def static_checks() -> None:
    cs = (ROOT / "plugin" / "BridgeInfo.cs").read_text(encoding="utf-8")
    version = re.search(r'Version = "([\d.]+)"', cs).group(1)
    assert version == catalog.BRIDGE_VERSION, "server/catalog.py BRIDGE_VERSION differs from plugin/BridgeInfo.cs"

    # every catalogue name must be registered in the add-in sources, and the other way round
    files = {p.name: p.read_text(encoding="utf-8") for p in (ROOT / "plugin").rglob("*.cs")
             if "obj" not in p.parts and "bin" not in p.parts}
    src = "\n".join(files.values())
    reads = set(re.findall(r'Read\("([a-z_0-9]+)"', src))
    ops = set(re.findall(r'ops\["([a-z_0-9]+)"\]', src))
    assert reads == set(catalog.READ_ACTIONS), sorted(reads ^ set(catalog.READ_ACTIONS))
    assert ops == set(catalog.EDIT_OPS), sorted(ops ^ set(catalog.EDIT_OPS))
    writes = set(re.findall(r'(?<![.\w])Write\("([a-z_0-9]+)"', src))
    assert writes == set(catalog.WORKSHARE_ACTIONS), sorted(writes ^ set(catalog.WORKSHARE_ACTIONS))
    import bridge_client
    assert bridge_client.WRITE_METHODS == {"edit"} | set(catalog.WORKSHARE_ACTIONS), "bridge_client.WRITE_METHODS differs from the catalogue"

    # the server's own actions: the catalogue and the dispatch tables list the same names
    import server as srv
    local = set(srv.LOCAL_READ) | set(srv.LOCAL_EDIT)
    assert local == set(catalog.LOCAL_ACTIONS), sorted(local ^ set(catalog.LOCAL_ACTIONS))
    assert not set(srv.LOCAL_READ) & set(srv.LOCAL_EDIT)

    # every documented parameter must be read somewhere in the add-in (as a quoted name)
    quoted = set(re.findall(r'"([a-z_0-9]+)"', src))
    missing = sorted({f"{name}.{p.rstrip('?')}" for name, (_, params) in {**catalog.READ_ACTIONS, **catalog.EDIT_OPS, **catalog.WORKSHARE_ACTIONS}.items()
                      for p in params if p.rstrip("?") not in quoted})
    assert not missing, f"documented but never read by the add-in: {missing}"

    # the README quotes the version and the number of actions
    readme = (ROOT / "README.md").read_text(encoding="utf-8")
    short = ".".join(version.split(".")[:2])
    for needle in (f"Version {short}", f"{len(catalog.READ_ACTIONS)} read actions", f"{len(catalog.EDIT_OPS)} edit operations"):
        assert needle in readme, f"README.md does not say '{needle}'"
    docs = subprocess.run([sys.executable, str(ROOT / "tools" / "gen_docs.py"), "--check"], capture_output=True, text=True)
    assert docs.returncode == 0, docs.stderr or docs.stdout

    # the server refuses an edit parameter the catalogue does not list, so every parameter a handler reads must be in it
    keys = subprocess.run([sys.executable, str(ROOT / "tools" / "op_keys_check.py")], capture_output=True, text=True)
    assert keys.returncode == 0, keys.stdout or keys.stderr
    print(f"static checks ok: version {version}, catalogue matches the add-in sources, docs/ACTIONS.md is current")


async def audit_fixes(bridge_file: Path) -> None:
    """0.43.1 (audit H2, M3): a write without document_id after the user switched models is refused once; results are
    compact JSON; a read over REVIT_MCP_MAX_RESULT_CHARS is refused with an outline, a write result never."""
    async with stdio_client(server_params(bridge_file, REVIT_MCP_MAX_RESULT_CHARS="20000")) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            raw = await session.call_tool("revit", {"action": "ping"})
            assert not raw.isError and "\n" not in raw.content[0].text and '": ' not in raw.content[0].text, raw.content[0].text[:200]
            await expect_error(session, "get_elements", {"category": "columns", "limit": 500, "fake_pad": 200}, "over the 20,000 limit")
            small = await run(session, "get_elements", {"category": "columns", "limit": 5, "fake_pad": 10})
            assert small["count"] == 5, small
            async def bare_edit():   # as Claude usually sends it: no document_id
                return parse(await session.call_tool("revit", {"action": "edit", "params": {"operations": [{"op": "save"}], "dry_run": True}}))
            assert (await bare_edit())["documentId"] == DOCUMENT_ID
            bridge_client.call("fake_switch", {"document_id": "fake-session:other", "model": "Other.rvt"}, connection=bridge_file)
            try:
                text = await expect_error(session, "edit", {"operations": [{"op": "save"}], "dry_run": True}, "changed from")
                assert "'Fake.rvt' to 'Other.rvt'" in text, text
                assert (await bare_edit())["documentId"] == "fake-session:other"   # refused once only
            finally:
                bridge_client.call("fake_switch", {"document_id": DOCUMENT_ID, "model": "Fake.rvt"}, connection=bridge_file)
            await run(session, "ping")   # an explicit ping takes the active model as seen
            assert (await bare_edit())["documentId"] == DOCUMENT_ID
    print("audit fixes ok: switched model refused once, compact results, oversized read refused with an outline")


def bridge_regressions() -> None:
    """0.43.3 (from the Gemini review of 0.43.2): answers and waits the server used to mishandle, against a scripted
    stand-in for the add-in: a repeated operation_id that is still running or expired, a read nobody waits for any
    more, the model title after an edit with document_id, an unread key on a discarding model_close."""
    import request_lifetime
    import server
    from bridge_client import BridgeError

    mode = {"state": None, "delay": 0.0, "unread": None, "document": "session:a:1", "title": "A.rvt"}

    def serve(conn):
        with conn, conn.makefile("rwb") as stream:
            try:
                for line in stream:
                    request = json.loads(line)
                    method, params = request["method"], request.get("params") or {}
                    reply = {"id": request["id"], "ok": True}
                    if method == "ping":
                        reply["result"] = {"documentId": mode["document"], "activeModel": mode["title"]}
                    elif method == "edit" and mode["state"]:        # what EditReceipts.Run returns for a held id
                        reply["result"] = {"operationId": params["operation_id"], "state": mode["state"], "result": None, "error": None}
                    else:
                        time.sleep(mode["delay"])
                        reply["result"] = {"applied": True, "dryRun": False} if method == "edit" else {"closed": "x"}
                        if mode["unread"]:
                            reply["unread"] = mode["unread"]
                    stream.write((json.dumps(reply) + "\n").encode("utf-8"))
                    stream.flush()
            except OSError:
                pass        # the server stopped waiting and closed the connection

    listener = socket.socket()
    listener.bind(("127.0.0.1", 0))
    listener.listen(8)

    def accept():
        while True:
            try:
                conn, _ = listener.accept()
            except OSError:
                return
            threading.Thread(target=serve, args=(conn,), daemon=True).start()
    threading.Thread(target=accept, daemon=True).start()

    def refused(fn, needle):
        try:
            fn()
        except (BridgeError, ValueError, RuntimeError) as exc:
            assert needle in str(exc), str(exc)
            return str(exc)
        raise AssertionError(f"expected an error containing {needle!r}")

    def abandoned(method, params, timeout):
        """Run a bridge call whose MCP request ends 0.5 s after it started: (seconds it kept waiting, outcome)."""
        signal, outcome = threading.Event(), {}

        def work():
            request_lifetime.cancelled.set(signal)
            started = time.monotonic()
            try:
                outcome["result"] = bridge_client.call(method, params, timeout=timeout)
            except Exception as exc:  # noqa: BLE001
                outcome["error"] = str(exc)
            outcome["seconds"] = time.monotonic() - started
        worker = threading.Thread(target=work)
        worker.start()
        time.sleep(0.5)
        signal.set()
        worker.join(15)
        assert not worker.is_alive(), "the bridge call never returned"
        return outcome

    edit = {"operations": [{"op": "delete", "ids": [1]}]}
    with tempfile.TemporaryDirectory() as tmp, own_bridge_folder(tmp):
        (Path(tmp) / "bridge.json").write_text(json.dumps(
            {"port": listener.getsockname()[1], "token": "t", "pid": os.getpid(), "protocol": bridge_client.BRIDGE_PROTOCOL}), encoding="utf-8")
        try:
            # a repeated operation_id the add-in has not finished, or whose result it no longer keeps, is not a result
            for state, meaning in (("queued", "already waiting"), ("running", "still running"), ("result_expired", "no longer kept")):
                mode["state"] = state
                text = refused(lambda: server._dispatch("edit", {**edit, "document_id": mode["document"], "operation_id": "op-" + state},
                                                        True, True), meaning)
                assert "get_operation_status" in text and "Nothing was run again" in text, text
                newest = bridge_client.recent_operations()[0]
                assert newest["operationId"] == "op-" + state and newest["state"] == state, newest
            mode["state"] = None
            done = server._dispatch("edit", {**edit, "document_id": mode["document"], "operation_id": "op-done"}, True, True)
            assert done["applied"] is True and bridge_client.recent_operations()[0]["state"] == "answered", done

            # a read nobody waits for any more stops within about a second; an edit is waited for, and its outcome kept
            mode["delay"] = 4.0
            read = abandoned("list_levels", {}, 30)
            assert "request ended" in read.get("error", "") and read["seconds"] < 2.5, read
            mode["delay"] = 2.0
            write = abandoned("edit", {**edit, "document_id": mode["document"], "operation_id": "op-late"}, 30)
            assert write.get("result", {}).get("applied") is True and write["seconds"] >= 1.9, write
            late = bridge_client.recent_operations()[0]
            assert late["operationId"] == "op-late" and late["replyDelivered"] is False and late["applied"] is True, late
            # the deadline of a read still holds, whether shorter or longer than one waiting slice
            mode["delay"] = 4.0
            for timeout in (0.4, 1.6):
                started = time.monotonic()
                refused(lambda: bridge_client.call("list_levels", {}, timeout=timeout), "did not answer")
                assert timeout - 0.1 <= time.monotonic() - started < timeout + 1.0, (timeout, time.monotonic() - started)
            mode["delay"] = 0.0

            # an edit with document_id keeps the title a ping recorded: the 'model changed' refusal names the model
            assert bridge_client.call("ping")["activeModel"] == "A.rvt"
            server._dispatch("edit", {**edit, "document_id": mode["document"], "operation_id": "op-title"}, True, True)
            mode.update(document="session:b:2", title="B.rvt")
            refused(lambda: server._dispatch("edit", dict(edit), True, True), "changed from 'A.rvt' to 'B.rvt'")

            # model_close with discard_changes reports a key nobody read, like every other action
            mode["unread"] = {"params": ["discard_changes", "document_id", "force"]}
            closed = server._dispatch("model_close", {"document_id": mode["document"], "discard_changes": True, "force": True}, False, True)
            assert closed["ignoredParams"]["params"] == ["force"], closed
            mode["unread"] = None

            # workbook edits check their ids like edit and the worksharing actions do
            for name, extra in (("params_from_excel", {"document_id": ""}), ("excel_to_model", {"operation_id": 5})):
                refused(lambda: server._dispatch(name, {"path": str(Path(tmp) / "x.xlsx"), **extra}, False, True), "must be a non-empty text")
        finally:
            listener.close()
            bridge_client._active_seen.clear()
    print("bridge answers ok: held operation ids refused with their state, abandoned reads released, deadlines kept, "
          "model title kept, discard close reports unread keys")


async def cancel_reaches_revit(bridge_file: Path) -> None:
    """0.44.0 (audit M7): when a batch_read call ends early, the server tells the add-in to stop it (cancel)."""
    import threading
    import request_lifetime
    signal = threading.Event()
    token = request_lifetime.cancelled.set(signal)
    threading.Timer(1.0, signal.set).start()
    started = time.monotonic()
    try:
        bridge_client.call("batch_read", {"seconds": 20}, connection=bridge_file, timeout=60)
        raise AssertionError("batch_read should have stopped when its request ended")
    except RuntimeError as exc:
        assert "ended while waiting" in str(exc), exc
    finally:
        request_lifetime.cancelled.reset(token)
    assert time.monotonic() - started < 5, "the server kept waiting after the request ended"
    state = bridge_client.call("fake_state", connection=bridge_file)
    assert state.get("cancels", 0) >= 1, state
    print("cancel reaches revit ok: an ended batch_read sends cancel to the add-in")


def two_revits() -> None:
    """Two Revit sessions open: reads go to the default one with a warning, edits need select_revit, and a crashed
    default (stale files) or a closed second Revit never leaves Claude without the one still open."""
    def start(bridge_file: Path, **env) -> subprocess.Popen:
        before = set((bridge_file.parent / "sessions").glob("*.json"))
        fake = subprocess.Popen([sys._base_executable, str(ROOT / "tests" / "fake_bridge.py"), str(bridge_file)],
                                env={**os.environ, **env}, stdout=subprocess.DEVNULL)
        for _ in range(50):
            if set((bridge_file.parent / "sessions").glob("*.json")) - before:
                return fake
            time.sleep(0.1)
        raise SystemExit("fake bridge did not start")

    async def both_open(bridge_file: Path, a: int, b: int) -> None:
        async with stdio_client(server_params(bridge_file)) as (read, write):
            async with ClientSession(read, write) as session:
                await session.initialize()
                ping = await run(session, "ping")
                assert ping["activeModel"] == "A.rvt" and [o["pid"] for o in ping["otherRevitSessions"]] == [b], ping
                assert "select_revit" in ping["note"], ping
                await expect_error(session, "edit", {"operations": [{"op": "save"}]}, "2 revit sessions are open")
                tx = bridge_file.parent / "model.xlsx"
                await run(session, "excel_template", {"path": str(tx)})
                from openpyxl import load_workbook
                wb = load_workbook(tx)
                wb["Levels"].append(["L1", 4000, "structural"])
                wb.save(tx)
                await expect_error(session, "excel_to_model", {"path": str(tx), "dry_run": True}, "2 revit sessions are open")
                listed = {s["pid"]: s for s in (await run(session, "list_revit_sessions"))["sessions"]}
                assert listed[a]["activeModel"] == "A.rvt" and listed[b]["activeModel"] == "B.rvt", listed
                await run(session, "select_revit", {"pid": b})
                ping = await run(session, "ping")
                assert ping["activeModel"] == "B.rvt" and "otherRevitSessions" not in ping, ping
                first = await run(session, "edit", {"operations": [{"op": "save"}]})
                assert first["pid"] == b and first["permission"] == "not granted", first   # reaches B only
                await run(session, "select_revit", {"pid": "auto"})
                assert (await run(session, "ping"))["activeModel"] == "A.rvt"

    async def only(bridge_file: Path, model: str) -> None:
        async with stdio_client(server_params(bridge_file)) as (read, write):
            async with ClientSession(read, write) as session:
                await session.initialize()
                ping = await run(session, "ping")
                assert ping["activeModel"] == model and "otherRevitSessions" not in ping, ping
                first = await run(session, "edit", {"operations": [{"op": "save"}]})
                assert first["permission"] == "not granted", first   # edits allowed again: one Revit open

    with tempfile.TemporaryDirectory() as tmp:
        bridge_file = Path(tmp) / "bridge.json"
        fa = start(bridge_file, FAKE_MODEL="A.rvt", FAKE_REVIT="2024")
        fb = start(bridge_file, FAKE_MODEL="B.rvt", FAKE_REVIT="2024", FAKE_DEFAULT="0")
        try:
            asyncio.run(both_open(bridge_file, fa.pid, fb.pid))
            fb.kill(); fb.wait(timeout=5)                     # B crashes: its session file stays behind
            asyncio.run(only(bridge_file, "A.rvt"))
            fb = start(bridge_file, FAKE_MODEL="B.rvt", FAKE_REVIT="2024", FAKE_DEFAULT="0")
            fa.kill(); fa.wait(timeout=5)                     # the default crashes: bridge.json names a dead Revit
            asyncio.run(only(bridge_file, "B.rvt"))
        finally:
            for f in (fa, fb):
                f.kill(); f.wait(timeout=5)
    print("two Revit sessions ok: no silent switch, edits need select_revit, a closed or crashed one never strands the other")


def with_fake(coro, **env) -> None:
    with tempfile.TemporaryDirectory() as tmp:
        bridge_file = Path(tmp) / "bridge.json"
        fake = subprocess.Popen([sys._base_executable, str(ROOT / "tests" / "fake_bridge.py"), str(bridge_file)],
                                env={**os.environ, **env}, stdout=subprocess.DEVNULL)
        try:
            for _ in range(50):
                if bridge_file.exists():
                    break
                time.sleep(0.1)
            else:
                raise SystemExit("fake bridge did not start")
            asyncio.run(coro(bridge_file))
        finally:
            fake.terminate()
            fake.wait(timeout=5)


if __name__ == "__main__":
    static_checks()
    workbook_budget_checks()
    workbook_regressions()
    bbs_regression()
    client_config_regression()
    bridge_regressions()
    with_fake(cancel_reaches_revit)
    with_fake(audit_fixes)
    with_fake(single_tool)
    with_fake(lenient_full)
    with_fake(declined, FAKE_EDIT="decline")
    with_fake(rollback, FAKE_EDIT="rollback")
    with_fake(postcommit, FAKE_EDIT="postcommit")
    with_fake(split_tools)
    with_fake(three_tools)
    with_fake(old_addin, FAKE_PROTOCOL="2")
    with_fake(old_addin, FAKE_PROTOCOL="3")
    with_fake(switched_document, FAKE_EDIT_DOCUMENT="other-model")
    two_revits()
    print("\nALL OK")
