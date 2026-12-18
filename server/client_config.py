"""Add or remove the "revit" server in the MCP clients on this PC (run by install.bat / uninstall.bat).

    revit-mcp-server.exe --configure-clients <path of the installed exe>
    revit-mcp-server.exe --remove-clients

Done in Python (inside the exe) rather than PowerShell: company Group Policy often blocks PowerShell scripts, which
used to leave Claude Desktop without the entry and no message. Every file is backed up, merged (other servers and
settings kept), written, then read back to confirm. Exit code 0 when every client found was handled.

Claude Desktop: %APPDATA%\\Claude\\claude_desktop_config.json, for the Microsoft Store (MSIX) app also
%LOCALAPPDATA%\\Packages\\Claude_*\\LocalCache\\Roaming\\Claude\\claude_desktop_config.json when that folder exists, and
for Claude Desktop 6.x %LOCALAPPDATA%\\Claude-Data\\claude_*\\claude_desktop_config.json (the file 6.x reads; it holds other
settings too, which are kept). The file is created when Claude Desktop is installed but has never been started.
Claude Desktop's entry gets REVIT_MCP_TOOLS = "three" (revit_read marked read-only, revit_session, revit_edit) unless
the entry already chooses a tool surface (REVIT_MCP_TOOLS or REVIT_MCP_SPLIT); set REVIT_MCP_TOOLS = "one" to go back.
Codex: %CODEX_HOME%\\config.toml, else ~/.codex/config.toml; the result is checked as TOML before it is kept. The ChatGPT
desktop app reads the same file (OpenAI: "The ChatGPT desktop app, Codex CLI, and IDE extension share this
configuration"), so this one entry serves both. It sets tool_timeout_sec: Codex / ChatGPT stop a tool call after 60 s by
default, shorter than a long edit or batch read.
Gemini CLI: %GEMINI_CLI_HOME%\\.gemini\\settings.json, else ~/.gemini/settings.json. The entry sets timeout (ms): Gemini
CLI stops an MCP request after 10 minutes by default, shorter than a long edit or batch read. Like Codex it gets
REVIT_MCP_SPLIT = "1" (separate read and edit tools) unless the entry already sets that variable.
Google Antigravity: ~/.gemini/config/mcp_config.json (current releases) and ~/.gemini/antigravity/mcp_config.json (earlier
ones), each when its folder exists. Its key is timeoutSeconds: Antigravity stops a tool call after 180 s by default.
"""
from __future__ import annotations

import json
import os
import re
import time
import uuid
from pathlib import Path

NAME = "revit"
CODEX_STARTUP_TIMEOUT = 30     # s; the one-file exe unpacks itself before it answers (Codex default 10)
CODEX_TOOL_TIMEOUT = 3600      # s; edits may run 10 min and batch_read up to 3000 s (Codex / ChatGPT default 60)
# The same hour in each client's own key and unit. A value the user set is kept when it is longer.
GEMINI_TIMEOUT = ("timeout", CODEX_TOOL_TIMEOUT * 1000)        # ms; Gemini CLI's default is 600,000 (10 min)
ANTIGRAVITY_TIMEOUT = ("timeoutSeconds", CODEX_TOOL_TIMEOUT)   # s; Antigravity's default is 180 per tool call; negative = no limit


def _env(name: str) -> Path | None:
    value = os.environ.get(name)
    return Path(value) if value else None


def _home() -> Path:
    return _env("USERPROFILE") or Path.home()


def claude_files() -> list[Path]:
    appdata, local = _env("APPDATA"), _env("LOCALAPPDATA")
    files: list[Path] = []
    packages = sorted((local / "Packages").glob("Claude_*")) if local and (local / "Packages").is_dir() else []
    installed = bool(packages) or bool(local and (local / "AnthropicClaude").is_dir())
    if appdata and ((appdata / "Claude").is_dir() or installed):
        files.append(appdata / "Claude" / "claude_desktop_config.json")
    for package in packages:
        store = package / "LocalCache" / "Roaming" / "Claude"
        if store.is_dir():
            files.append(store / "claude_desktop_config.json")
    # Claude Desktop 6.x reads its MCP servers from Claude-Data\claude_<profile>\claude_desktop_config.json.
    data = local / "Claude-Data" if local else None
    if data and data.is_dir():
        for profile in sorted(data.glob("claude_*")):
            if profile.is_dir():
                files.append(profile / "claude_desktop_config.json")
    return files


def gemini_files(configuring: bool) -> list[tuple[str, Path, tuple[str, int]]]:
    """(label, file, (timeout key, value)) for Gemini CLI and Google Antigravity, where this user has them.

    Removing touches only files that exist. Configuring also creates a missing file when its application is there:
    Antigravity when its folder exists; Gemini CLI when GEMINI_CLI_HOME is set, or ~/.gemini exists and holds no
    Antigravity folder (Antigravity keeps its own folders under ~/.gemini, so that folder alone does not mean the CLI
    is installed).
    """
    home = _home()
    cli_home = _env("GEMINI_CLI_HOME")
    settings = (cli_home or home) / ".gemini" / "settings.json"
    antigravity = [home / ".gemini" / "config", home / ".gemini" / "antigravity"]
    found: list[tuple[str, Path, tuple[str, int]]] = []
    cli_installed = cli_home is not None or (settings.parent.is_dir() and not any(d.is_dir() for d in antigravity))
    if settings.exists() or (configuring and cli_installed):
        found.append(("Gemini CLI", settings, GEMINI_TIMEOUT))
    for folder in antigravity:
        config = folder / "mcp_config.json"
        if config.exists() or (configuring and folder.is_dir()):
            found.append(("Antigravity", config, ANTIGRAVITY_TIMEOUT))
    return found


def _backup(path: Path) -> None:
    if path.exists():
        # unique: two installs in the same second must not overwrite each other's backup
        backup = path.with_name(path.name + ".bak-" + time.strftime("%Y%m%d-%H%M%S") + "-" + uuid.uuid4().hex[:6])
        backup.write_bytes(path.read_bytes())


def _atomic_write(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(f"{path.name}.{uuid.uuid4().hex[:8]}.tmp")
    try:
        temporary.write_text(text, encoding="utf-8")
        os.replace(temporary, path)
    finally:
        temporary.unlink(missing_ok=True)


def _json_client(path: Path, exe: str | None, *, timeout: tuple[str, int] | None = None, default_split: bool = False,
                 default_tools: str | None = None) -> str:
    """Add, update or remove mcpServers.revit in a JSON settings file (Claude Desktop, Gemini CLI, Antigravity).

    timeout: (key, value) the entry is given; a longer value the user set is kept, and for timeoutSeconds a negative
    one too (Antigravity reads it as no limit). default_split: the entry's env gets REVIT_MCP_SPLIT = "1" unless it
    already sets that variable. default_tools: the entry's env gets REVIT_MCP_TOOLS = default_tools unless it already
    chooses a tool surface (REVIT_MCP_TOOLS or REVIT_MCP_SPLIT).
    """
    text = path.read_text(encoding="utf-8-sig") if path.exists() else ""
    try:
        config = json.loads(text) if text.strip() else {}
    except ValueError as exc:
        raise RuntimeError(f"not valid JSON ({exc}); fix it or add the entry by hand") from None
    if not isinstance(config, dict):
        raise RuntimeError("the file is not a JSON object; add the entry by hand")
    servers = config.get("mcpServers")
    if servers is None:
        servers = {}
    if not isinstance(servers, dict):
        raise RuntimeError('"mcpServers" is not an object; add the entry by hand')
    if exe is None:
        if NAME not in servers:
            return "no revit entry"
        _backup(path)
        del servers[NAME]
    else:
        previous = servers.get(NAME)
        if previous is not None and not isinstance(previous, dict):
            raise RuntimeError('the existing "revit" entry is not an object; fix it or add the entry by hand')
        # Keep what the user added to the entry (env ...); the exe takes no arguments, so old python + server.py args go.
        updated = {**(previous or {}), "command": exe}
        updated.pop("args", None)
        if timeout is not None:
            key, value = timeout
            current = updated.get(key)
            longer = (isinstance(current, (int, float)) and not isinstance(current, bool)
                      and (current >= value or (key == "timeoutSeconds" and current < 0)))
            if not longer:
                updated[key] = value
        if default_split or default_tools:
            prev_env = updated.get("env")
            if prev_env is not None and not isinstance(prev_env, dict):
                raise RuntimeError('the existing "revit.env" entry is not an object; fix it or add the entry by hand')
            env_map = dict(prev_env or {})
            if default_split:
                env_map.setdefault("REVIT_MCP_SPLIT", "1")
            if default_tools and "REVIT_MCP_TOOLS" not in env_map and "REVIT_MCP_SPLIT" not in env_map:
                env_map["REVIT_MCP_TOOLS"] = default_tools
            updated["env"] = env_map
        if previous == updated:
            return "already configured"
        _backup(path)
        servers[NAME] = updated
    config["mcpServers"] = servers
    _atomic_write(path, json.dumps(config, indent=2, ensure_ascii=False) + "\n")
    check = json.loads(path.read_text(encoding="utf-8")).get("mcpServers", {})
    if (exe is None) == (NAME in check) or (exe is not None and check[NAME].get("command") != exe):
        raise RuntimeError("written but not found when read back")
    return "removed" if exe is None else "configured"


def _claude(path: Path, exe: str | None) -> str:
    return _json_client(path, exe, default_tools="three")


def codex_entry(exe: str, env_vars: dict[str, str] | None = None) -> list[str]:
    """The [mcp_servers.revit] table for Codex and the ChatGPT desktop app (they share ~/.codex/config.toml)."""
    merged_env = {"REVIT_MCP_SPLIT": "1", **(env_vars or {})}     # what the user set in env wins, the rest is kept
    lines = ["[mcp_servers.revit]", "command = " + json.dumps(exe),
             f"startup_timeout_sec = {CODEX_STARTUP_TIMEOUT}", f"tool_timeout_sec = {CODEX_TOOL_TIMEOUT}",
             "", "[mcp_servers.revit.env]"]
    for key, value in merged_env.items():
        # a JSON string is a valid TOML basic string; a key with anything but letters, digits, _ and - must be quoted
        name = key if re.fullmatch(r"[A-Za-z0-9_-]+", key) else json.dumps(key)
        lines.append(f"{name} = {json.dumps(str(value))}")
    return lines


def _codex_table(line: str) -> str | None:
    """The table a TOML header line names, without quotes or spaces; None for any other line."""
    t = line.strip()
    if not t.startswith("[") or t.startswith("[[") or "]" not in t:
        return None
    header = t[1:t.index("]")]
    # Ignore trailing comments after ']' while rejecting non-header lines like array literals `[1, 2]`.
    rest = t[t.index("]") + 1:].strip()
    if rest and not rest.startswith("#"):
        return None
    return header.replace('"', "").replace("'", "").replace(" ", "")


def _existing_codex_env(original: str) -> dict[str, str]:
    """The variables the user added under [mcp_servers.revit.env] (REVIT_MCP_DESCRIPTION, REVIT_MCP_MAX_RESULT_CHARS
    ...): the tables are rewritten, and a reinstall used to drop them. Empty when the file cannot be parsed."""
    try:
        import tomllib
        parsed = tomllib.loads(original)
    except Exception:  # noqa: BLE001
        return {}
    env = parsed.get("mcp_servers", {}).get(NAME, {}).get("env")
    if not isinstance(env, dict):
        return {}
    return {str(k): str(v) for k, v in env.items()}


def _codex(path: Path, exe: str | None) -> str:
    original = path.read_text(encoding="utf-8-sig")
    prev_env = _existing_codex_env(original) if exe is not None else {}
    kept, in_revit, had = [], False, False
    for line in original.splitlines():
        table = _codex_table(line)
        if table is not None:
            # also [mcp_servers."revit"]: a second table for the same server would make the file invalid TOML
            in_revit = table == "mcp_servers.revit" or table.startswith("mcp_servers.revit.")
            had = had or in_revit
        elif line.strip().startswith("[["):
            in_revit = False
        if not in_revit:
            kept.append(line)
    if exe is None and not had:
        return "no revit entry"
    while kept and not kept[-1].strip():
        kept.pop()
    if exe is not None:
        kept += [""] + codex_entry(exe, prev_env)
    text = "\n".join(kept) + "\n"
    if exe is not None and text.strip() == original.replace("\r\n", "\n").strip():
        return "already configured"
    try:  # never leave Codex with a file it cannot read
        import tomllib
        parsed = tomllib.loads(text)
    except ModuleNotFoundError:
        parsed = None
    except ValueError as exc:
        raise RuntimeError(f"the result would not be valid TOML ({exc}); the file was left as it was") from None
    if parsed is not None and exe is not None and parsed.get("mcp_servers", {}).get(NAME, {}).get("command") != exe:
        raise RuntimeError("the revit entry was not found in the result; the file was left as it was")
    _backup(path)
    _atomic_write(path, text)
    if path.read_text(encoding="utf-8") != text:
        raise RuntimeError("written but different when read back")
    return "removed" if exe is None else "configured"


def run(exe: str | None) -> int:
    """exe: the installed server path to add, or None to remove. Prints one line per client."""
    failed = 0
    files = claude_files()
    if not files:
        print("Claude Desktop: not installed for this user (no Claude folder or app found)")
    for path in files:
        try:
            print(f"Claude Desktop: {_claude(path, exe)}: {path}")
        except Exception as exc:  # noqa: BLE001 - report every client, then fail at the end
            failed += 1
            print(f"Claude Desktop: FAILED: {path}: {exc}")
    home = _home()
    codex = (_env("CODEX_HOME") or home / ".codex") / "config.toml"
    if codex.exists():
        try:
            print(f"Codex: {_codex(codex, exe)}: {codex}")
        except Exception as exc:  # noqa: BLE001
            failed += 1
            print(f"Codex: FAILED: {codex}: {exc}")
    for label, path, timeout in gemini_files(configuring=exe is not None):
        try:
            print(f"{label}: {_json_client(path, exe, timeout=timeout, default_split=True)}: {path}")
        except Exception as exc:  # noqa: BLE001
            failed += 1
            print(f"{label}: FAILED: {path}: {exc}")
    if failed:
        print("Add the entry by hand (Claude Desktop: Settings > Developer > Edit Config; Gemini CLI and Antigravity: the "
              "file named above), inside \"mcpServers\": " + json.dumps({NAME: {"command": exe or "<path of revit-mcp-server.exe>"}}))
    return 1 if failed else 0
