"""Generate configuration snippets from this checkout's location."""
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "server"))
import client_config  # noqa: E402 - the timeouts the installer writes, so the snippets cannot drift from it


def main() -> None:
    command = str(ROOT / "server" / ".venv" / "Scripts" / "python.exe")
    server = str(ROOT / "server" / "server.py")
    claude = {"mcpServers": {"revit": {"command": command, "args": [server], "env": {"REVIT_MCP_TOOLS": "three"}}}}
    (ROOT / "claude_config_snippet.json").write_text(json.dumps(claude, indent=2) + "\n", encoding="utf-8")
    codex = (
        "[mcp_servers.revit]\n"
        f"command = {json.dumps(command, ensure_ascii=False)}\n"
        f"args = [{json.dumps(server, ensure_ascii=False)}]\n"
        f"startup_timeout_sec = {client_config.CODEX_STARTUP_TIMEOUT}\n"
        f"tool_timeout_sec = {client_config.CODEX_TOOL_TIMEOUT}\n"
        "\n[mcp_servers.revit.env]\n"
        'REVIT_MCP_SPLIT = "1"\n'
    )
    (ROOT / "codex_config_snippet.toml").write_text(codex, encoding="utf-8")
    # Gemini CLI (~/.gemini/settings.json) and Antigravity (~/.gemini/config/mcp_config.json) name the timeout differently.
    for name, (key, value) in (("gemini", client_config.GEMINI_TIMEOUT), ("antigravity", client_config.ANTIGRAVITY_TIMEOUT)):
        entry = {"command": command, "args": [server], key: value, "env": {"REVIT_MCP_SPLIT": "1"}}
        (ROOT / f"{name}_config_snippet.json").write_text(json.dumps({"mcpServers": {"revit": entry}}, indent=2) + "\n",
                                                          encoding="utf-8")


if __name__ == "__main__":
    main()
