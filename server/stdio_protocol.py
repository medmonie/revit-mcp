"""Ingress checks around the pinned MCP SDK's stdio session."""
import sys
from typing import get_args

from anyio.abc import ObjectReceiveStream
from mcp import types
from mcp.shared.message import SessionMessage
from pydantic import ValidationError


class RequestStream(ObjectReceiveStream):
    methods = frozenset(t.model_fields["method"].default for t in get_args(types.ClientRequestType))

    def __init__(self, incoming, outgoing):
        self.incoming = incoming
        self.outgoing = outgoing
        self.initializing = False
        self.ready = False

    async def receive(self):
        while True:
            item = await self.incoming.receive()
            if isinstance(item, Exception):
                # A line that is not JSON-RPC. The SDK would answer it with a notifications/message log notification,
                # and this server does not declare the logging capability: note it on stderr and read on.
                print(f"revit-mcp: ignored an unreadable input line ({type(item).__name__}: {str(item)[:200]})",
                      file=sys.stderr, flush=True)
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
            error = types.JSONRPCError(jsonrpc="2.0", id=msg.id, error=types.ErrorData(code=code, message=reason))
            await self.outgoing.send(SessionMessage(types.JSONRPCMessage(error)))

    async def aclose(self):
        await self.incoming.aclose()
