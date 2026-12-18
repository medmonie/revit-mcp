r"""0.52.0 in Revit (2024 or 2027): phase 24 gap G46, the three-tool surface. Starts the real MCP server over stdio
with REVIT_MCP_TOOLS=three against the running Revit and checks: three tools with honest hints (revit_read
readOnlyHint, revit_session and revit_edit not read-only and destructive), each tool refuses the others' actions,
revit_session creates the scratch project (model_new), selects and writes a QS workbook, revit_edit makes a level,
revit_read reads it back; then the default server still shows the single revit tool. The scratch project is left
open and never saved; files go to tests\results\v052_out. Output tests\results\live_v052.txt.
"""
import asyncio
import json
import os
import sys
import time
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

HERE = Path(__file__).resolve().parent
SERVER = HERE.parent / "server" / "server.py"
OUT = HERE / "results" / "v052_out"
OUT.mkdir(parents=True, exist_ok=True)
for f in OUT.iterdir():
    try:
        f.unlink()
    except OSError:
        pass
FAILED = []


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:500]}", flush=True)
    if not ok:
        FAILED.append(title)


def params(**env):
    clean = {k: v for k, v in os.environ.items() if k not in ("REVIT_MCP_TOOLS", "REVIT_MCP_SPLIT", "REVIT_BRIDGE_FILE")}
    return StdioServerParameters(command=sys.executable, args=[str(SERVER)], env={**clean, **env})


async def call(session, tool, args):
    r = await session.call_tool(tool, args)
    text = r.content[0].text if r.content else ""
    try:
        body = json.loads(text)
    except ValueError:
        body = text
    return r.isError, body


async def three():
    async with stdio_client(params(REVIT_MCP_TOOLS="three")) as (rd, wr):
        async with ClientSession(rd, wr) as s:
            await s.initialize()
            tools = {t.name: t for t in (await s.list_tools()).tools}
            print("tools:", sorted(tools), flush=True)
            check("three tools listed", sorted(tools) == ["revit_edit", "revit_read", "revit_session"], sorted(tools))
            ra, sa, ea = (tools[n].annotations for n in ("revit_read", "revit_session", "revit_edit"))
            check("revit_read is read-only", ra.readOnlyHint is True and ra.destructiveHint is False, ra)
            check("revit_session and revit_edit are not", sa.readOnlyHint is False and sa.destructiveHint is True
                  and ea.readOnlyHint is False and ea.destructiveHint is True, (sa, ea))
            err, ping = await call(s, "revit_read", {"action": "ping"})
            print("ping:", ping, flush=True)
            check("revit_read ping answers", not err and str(ping.get("bridgeVersion", "")).startswith("0.52"), ping)
            err, msg = await call(s, "revit_read", {"action": "model_new", "params": {"activate": True}})
            check("revit_read refuses model_new", err and "revit_session" in str(msg), msg)
            err, new = await call(s, "revit_session", {"action": "model_new", "params": {"activate": True}})
            check("revit_session makes the scratch project", not err and new.get("documentId"), new)
            doc = new.get("documentId")
            print("scratch:", new.get("title"), flush=True)
            err, msg = await call(s, "revit_session", {"action": "list_levels"})
            check("revit_session refuses a pure read", err and "not a session action" in str(msg), msg)
            err, msg = await call(s, "revit_session", {"action": "edit", "params": {"operations": [{"op": "level_create", "elevation": 7000}]}})
            check("revit_session refuses edit", err and "revit_edit" in str(msg), msg)
            err, msg = await call(s, "revit_read", {"action": "edit", "params": {"operations": [{"op": "level_create", "elevation": 7000}]}})
            check("revit_read refuses edit", err, msg)
            ops = [{"op": "level_create", "elevation": 7000, "name": "MCP 052 L"}]
            err, perm = await call(s, "revit_read", {"action": "get_edit_permission"})
            if not (isinstance(perm, dict) and perm.get("editingAllowed")):
                print("Asking for edit permission: answer the dialog in Revit ...", flush=True)
                await call(s, "revit_edit", {"operations": [{"op": "view_3d_create", "name": "probe"}], "dry_run": True, "document_id": doc})
                for _ in range(150):
                    err, perm = await call(s, "revit_read", {"action": "get_edit_permission"})
                    if isinstance(perm, dict) and perm.get("editingAllowed"):
                        break
                    time.sleep(2)
            err, res = await call(s, "revit_edit", {"operations": ops, "document_id": doc})
            check("revit_edit makes the level", isinstance(res, dict) and res.get("applied"), res)
            err, lv = await call(s, "revit_read", {"action": "list_levels"})
            hit = [l for l in (lv.get("levels") or []) if l.get("name") == "MCP 052 L"] if isinstance(lv, dict) else []
            check("revit_read reads it back", not err and hit and abs(hit[0].get("elevation", 0) - 7000) < 1, hit)
            if hit:
                err, sel = await call(s, "revit_session", {"action": "show_elements", "params": {"ids": [hit[0]["id"]], "zoom": False}})
                check("revit_session selects it", not err, sel)
                err, msg = await call(s, "revit_read", {"action": "show_elements", "params": {"ids": [hit[0]["id"]]}})
                check("revit_read refuses show_elements", err and "revit_session" in str(msg), msg)
            path = str(OUT / "mcp052_qs.xlsx")
            err, qs = await call(s, "revit_session", {"action": "qs_report", "params": {"path": path, "check_overlaps": False}})
            check("revit_session writes the QS workbook", not err and Path(path).exists(), qs if err else path)
            err, msg = await call(s, "revit_read", {"action": "qs_report", "params": {"path": path, "overwrite": True}})
            check("revit_read refuses a report", err and "revit_session" in str(msg), msg)
            err, msg = await call(s, "revit_session", {"action": "model_close", "params": {"document_id": doc, "discard_changes": True}})
            check("revit_session refuses discarding changes", err and "revit_edit" in str(msg), msg)


async def one():
    async with stdio_client(params()) as (rd, wr):
        async with ClientSession(rd, wr) as s:
            await s.initialize()
            names = sorted(t.name for t in (await s.list_tools()).tools)
            check("default server: one revit tool", names == ["revit"], names)
    async with stdio_client(params(REVIT_MCP_SPLIT="1")) as (rd, wr):
        async with ClientSession(rd, wr) as s:
            await s.initialize()
            names = sorted(t.name for t in (await s.list_tools()).tools)
            check("REVIT_MCP_SPLIT=1: two tools", names == ["revit_edit", "revit_read"], names)


asyncio.run(three())
asyncio.run(one())
print("\nSUMMARY:", "ALL CHECKS OK" if not FAILED else f"{len(FAILED)} NOT AS EXPECTED: {FAILED}", flush=True)
