r"""0.43.3 (add-in changes taken from the Gemini review of 0.43.2) in Revit, any year. Reads only; nothing is changed.

performance_adviser: max_seconds outside 0 < x <= 600 is refused; run: false still lists the rules.
batch_read: units given on batch_read itself reach a step that names none (it used to answer in mm). Run on the
    active model's own file, which is read as it is, open. Skipped when the active model has no file on this disk.
Oversized request: a line over the add-in's 4 MB limit is answered with "request too large" (the reply used to be
    lost to a connection reset on some runs). Sent straight to the bridge; the MCP server refuses such a request itself.
Not checked here (no way to provoke them in Revit): the receipt of an edit whose result cannot be written as JSON,
and a failure to update bridge.json at startup.
Output tests\results\live_v0433.txt.
"""
import json
import socket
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


check("bridge 0.43.3", str(P.get("bridgeVersion")).startswith("0.43.3"), P.get("bridgeVersion"))

# ---------------------------------------------------------------- performance_adviser budget
for budget in (0, -5, 601):
    try:
        run("performance_adviser", {"run": False, "max_seconds": budget})
        check(f"performance_adviser max_seconds {budget} refused", False, "it ran")
    except bridge_client.BridgeError as exc:
        check(f"performance_adviser max_seconds {budget} refused", "max_seconds" in str(exc), exc)
listed = run("performance_adviser", {"run": False, "max_seconds": 600})
check("performance_adviser lists its rules with max_seconds 600", listed.get("rules", 0) > 0 and listed.get("stoppedAtBudget") is False,
      {k: listed.get(k) for k in ("rules", "seconds", "stoppedAtBudget")})

# ---------------------------------------------------------------- batch_read units
active = next((d for d in run("list_documents")["documents"] if d.get("active")), None)
path = (active or {}).get("path")
if not path or not Path(path).is_file():
    print("batch_read units: skipped, the active model has no file on this disk (open a saved local model to check it).")
else:
    mm = run("list_levels")
    elevations = {level["name"]: level["elevation"] for level in mm["levels"]}
    inherited = run("batch_read", {"paths": [path], "action": "list_levels", "units": "m", "max_seconds": 120})
    out("batch_read list_levels, units m on batch_read", inherited, 1200)
    first = (inherited.get("results") or [{}])[0]
    result = first.get("result") or {}
    check("batch_read read the active model's file", first.get("ok") is True, first.get("error"))
    check("the step answered in the batch's units", result.get("units") == "m", result.get("units"))
    check("its elevations are metres", all(abs(level["elevation"] * 1000 - elevations.get(level["name"], float("nan"))) < 0.01
                                           for level in result.get("levels", [])) and bool(result.get("levels")),
          [(level["name"], level["elevation"], elevations.get(level["name"])) for level in result.get("levels", [])][:5])
    own = run("batch_read", {"paths": [path], "action": "list_levels", "params": {"units": "cm"}, "units": "m", "max_seconds": 120})
    check("a step's own units win", ((own.get("results") or [{}])[0].get("result") or {}).get("units") == "cm", own.get("results"))
    check("the next read is back in mm", run("list_levels").get("units") == "mm")

# ---------------------------------------------------------------- oversized request line
target = bridge_client.pin()
line = json.dumps({"id": "big", "token": target.token, "method": "ping", "params": {"pad": "x" * (bridge_client.MAX_REQUEST_CHARS + 200_000)}})
reply, problem = b"", None
try:
    with socket.create_connection(("127.0.0.1", target.port), timeout=5) as sock:
        sock.settimeout(15)
        sock.sendall((line + "\n").encode("utf-8"))
        while b"\n" not in reply:
            chunk = sock.recv(65536)
            if not chunk:
                break
            reply += chunk
except OSError as exc:
    problem = exc
check("an oversized request is answered, not reset", b"request too large" in reply, problem or reply[:200])
check("Revit still answers afterwards", bridge_client.call("ping").get("bridgeVersion") == P.get("bridgeVersion"))

print("\nFAILED: " + ", ".join(FAILED) if FAILED else "\nALL CHECKS OK", flush=True)
sys.exit(1 if FAILED else 0)
