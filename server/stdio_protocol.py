"""Ingress checks around the pinned MCP SDK's stdio session."""
import json
import sys
from contextlib import asynccontextmanager
from io import TextIOWrapper
from typing import get_args

import anyio
import anyio.lowlevel
from anyio.abc import ObjectReceiveStream
from mcp import types
from mcp.shared.message import SessionMessage
from pydantic import ValidationError


class UnreadableLine(Exception):
    """A stdin line that is not a valid JSON-RPC message, with the raw text kept so a request id can be recovered."""

    def __init__(self, line: str, cause: Exception):
        super().__init__(str(cause))
        self.line = line
        self.cause = cause


def request_id(line: str):
    """The id of a line that looks like a JSON-RPC request (has a method) but failed validation; None otherwise.

    Responses and notifications are never answered, and an id MCP cannot express (null, bool, float) gets no reply.
    """
    try:
        obj = json.loads(line)
    except (ValueError, RecursionError):
        return None
    if not isinstance(obj, dict) or "method" not in obj or "id" not in obj:
        return None
    rid = obj["id"]
    return rid if type(rid) in (int, str) else None


@asynccontextmanager
async def stdio_transport():
    """The SDK 1.30 stdio_server, except that a line failing validation travels on as UnreadableLine (raw text kept).

    The SDK hands on the bare exception, so the request id is lost and a structurally invalid request (params as a
    string, jsonrpc "1.0") was never answered: the client waited for that id until its own timeout.
    """
    stdin = anyio.wrap_file(TextIOWrapper(sys.stdin.buffer, encoding="utf-8", errors="replace"))
    stdout = anyio.wrap_file(TextIOWrapper(sys.stdout.buffer, encoding="utf-8"))
    read_writer, read_stream = anyio.create_memory_object_stream(0)
    write_stream, write_reader = anyio.create_memory_object_stream(0)

    async def stdin_reader():
        try:
            async with read_writer:
                async for line in stdin:
                    try:
                        message = types.JSONRPCMessage.model_validate_json(line)
                    except Exception as exc:  # noqa: BLE001 - every unreadable line is reported, none ends the session
                        await read_writer.send(UnreadableLine(line, exc))
                        continue
                    await read_writer.send(SessionMessage(message))
        except anyio.ClosedResourceError:
            await anyio.lowlevel.checkpoint()

    async def stdout_writer():
        try:
            async with write_reader:
                async for session_message in write_reader:
                    await stdout.write(session_message.message.model_dump_json(by_alias=True, exclude_none=True) + "\n")
                    await stdout.flush()
        except anyio.ClosedResourceError:
            await anyio.lowlevel.checkpoint()

    async with anyio.create_task_group() as tg:
        tg.start_soon(stdin_reader)
        tg.start_soon(stdout_writer)
        yield read_stream, write_stream


class RequestStream(ObjectReceiveStream):
    methods = frozenset(t.model_fields["method"].default for t in get_args(types.ClientRequestType))

    def __init__(self, incoming, outgoing):
        self.incoming = incoming
        self.outgoing = outgoing
        self.initializing = False
        self.ready = False

    async def _reply_error(self, rid, code: int, reason: str) -> None:
        error = types.JSONRPCError(jsonrpc="2.0", id=rid, error=types.ErrorData(code=code, message=reason))
        await self.outgoing.send(SessionMessage(types.JSONRPCMessage(error)))

    async def receive(self):
        while True:
            item = await self.incoming.receive()
            if isinstance(item, Exception):
                # A line that is not JSON-RPC. The SDK would answer it with a notifications/message log notification,
                # and this server does not declare the logging capability: note it on stderr. A request whose id can
                # still be read is answered with Invalid Request (JSON-RPC 2.0, section 5.1) so the client does not wait.
                cause = item.cause if isinstance(item, UnreadableLine) else item
                print(f"revit-mcp: ignored an unreadable input line ({type(cause).__name__}: {str(cause)[:200]})",
                      file=sys.stderr, flush=True)
                rid = request_id(item.line) if isinstance(item, UnreadableLine) else None
                if rid is not None:
                    await self._reply_error(rid, types.INVALID_REQUEST, "Invalid Request: not a valid JSON-RPC 2.0 request.")
                continue
            msg = item.message.root
            if isinstance(msg, types.JSONRPCNotification) and msg.method == "notifications/initialized":
                if not self.initializing or self.ready:
                    continue
                try:
                    types.InitializedNotification.model_validate(msg.model_dump(exclude_none=True))
                except ValidationError:
                    return item  # let the SDK handle an invalid notification
                self.ready = True
            if not isinstance(msg, types.JSONRPCRequest):
                return item
            if msg.method not in self.methods:
                code, reason = types.METHOD_NOT_FOUND, "Method not found."
            elif msg.method == "initialize" and not self.initializing:
                try:
                    types.InitializeRequest.model_validate(msg.model_dump(by_alias=True, exclude_none=True))
                except ValidationError:
                    return item  # SDK supplies the invalid-params response
                # SDK 1.30 processes initialize and sends its response before receiving the next item.
                self.initializing = True
                return item
            elif msg.method == "initialize":
                code, reason = types.INVALID_REQUEST, "This session already received initialize."
            elif self.ready or msg.method == "ping":
                return item
            else:
                code, reason = types.INVALID_REQUEST, "Complete MCP initialization before calling this method."
            await self._reply_error(msg.id, code, reason)

    async def aclose(self):
        await self.incoming.aclose()
