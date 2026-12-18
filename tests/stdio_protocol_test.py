"""Wire regression for the source server or an optional packaged executable path."""
import json
import os
from pathlib import Path
from queue import Queue
import subprocess
import sys
import tempfile
import threading


def main():
    root = Path(__file__).resolve().parents[1]
    command = [str(Path(sys.argv[1]).resolve())] if len(sys.argv) == 2 else [sys.executable, "-B", "server/server.py"]
    with tempfile.TemporaryFile() as stderr:
        proc = subprocess.Popen(command, cwd=root, stdin=subprocess.PIPE,
                                stdout=subprocess.PIPE, stderr=stderr, env={**os.environ, "REVIT_MCP_SPLIT": "0"})
        output = Queue()

        def consume():
            for line in proc.stdout:
                output.put(line)

        reader = threading.Thread(target=consume, daemon=True)
        reader.start()

        def send(method, **fields):
            proc.stdin.write((json.dumps(dict(jsonrpc="2.0", method=method, **fields)) + "\n").encode())
            proc.stdin.flush()
            if "id" in fields:
                response = json.loads(output.get(timeout=15))
                assert response["jsonrpc"] == "2.0" and response["id"] == fields["id"], response
                return response

        try:
            send("notifications/initialized")
            assert send("tools/list", id=1)["error"]["code"] == -32600
            assert send("initialize", id=2, params={})["error"]["code"] == -32602
            assert send("ping", id="early-ping")["result"] == {}
            init = send("initialize", id="init", params={"protocolVersion": "unsupported-version", "capabilities": {},
                        "clientInfo": {"name": "audit", "version": "1"}})["result"]
            assert init["protocolVersion"] == "2025-11-25" and "tools" in init["capabilities"]
            assert send("tools/list", id=3)["error"]["code"] == -32600
            send("notifications/initialized")
            tool = send("tools/list", id=4)["result"]["tools"][0]
            assert tool["name"] == "revit" and set(tool["inputSchema"]["properties"]) == {"action", "params"}
            assert send("unknown_method", id=5)["error"]["code"] == -32601
            assert send("tools/call", id=6, params={"name": "unknown", "arguments": {}})["error"]["code"] == -32602
            bad = send("tools/call", id=7, params={"name": "revit", "arguments": {"action": "ping", "extra": 1}})
            assert bad["result"]["isError"]
            prompts = {p["name"]: p for p in send("prompts/list", id=8)["result"]["prompts"]}
            assert len(prompts) == 8 and "hvac_route_from_ahu" in prompts, prompts.keys()
            assert {a["name"] for a in prompts["site_from_survey"]["arguments"]} == {"file", "level"}
            text = send("prompts/get", id=10, params={"name": "site_from_survey", "arguments": {"file": "C:/s.xml"}})["result"]
            assert "toposolid_import" in text["messages"][0]["content"]["text"] and "C:/s.xml" in text["messages"][0]["content"]["text"]
            resources = {r["uri"] for r in send("resources/list", id=9)["result"]["resources"]}
            assert len(resources) == 7 and "revit://session/activity" in resources, resources
            assert "prompts" in init["capabilities"] and "resources" in init["capabilities"]
            proc.stdin.close()
            assert proc.wait(timeout=15) == 0
            reader.join(3)
            stderr.seek(0)
            assert not reader.is_alive() and output.empty() and b"Traceback" not in stderr.read()
        finally:
            if proc.poll() is None:
                proc.kill()
                proc.wait()
            proc.stdout.close()
            proc.stdin.close()
    print("Handshake order, version fallback, discovery, IDs, errors, stdout and EOF passed.")


if __name__ == "__main__":
    main()
