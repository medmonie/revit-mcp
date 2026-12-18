"""MCP resources and prompts (0.67, gap G48).

Resources: read-only views of the active Revit model that an MCP client can attach to a conversation without a tool
call (project info, levels, active view and selection, warnings, sheets, worksets, MCP activity and quality gates).
Each reads the add-in live when the client asks for it.

Prompts: the department workflows of the office as ready-made starting points. A prompt only writes the request
text: every value (sizes, levels, spacing, limits) still comes from the engineer, and edits start as dry runs.
"""
from __future__ import annotations

import inspect
import json
from functools import partial
from typing import Any

import anyio

from bridge_client import BridgeError, call

RESOURCES: list[tuple[str, str, str, str, dict[str, Any] | None]] = [
    # (uri, name, description, read action, params)
    ("revit://model/info", "Project information", "Active model: title, path, project information and the Revit session (ping).",
     "get_project_info", None),
    ("revit://model/levels", "Levels", "Levels of the active model with elevations.", "list_levels", None),
    ("revit://view/active", "Active view and selection", "The Revit session (active model and view) and the elements selected now.",
     "get_selection", None),
    ("revit://model/warnings", "Warnings", "Revit's warnings in the active model, grouped (first 200).", "list_warnings", {"limit": 200}),
    ("revit://model/sheets", "Sheets", "Sheets of the active model with their views.", "list_sheets", None),
    ("revit://model/worksets", "Worksets", "Worksets of the active model (workshared models).", "list_worksets", None),
    ("revit://session/activity", "MCP activity and quality gates",
     "What the AI assistant did in this Revit session, newest first, and the sync / save quality gate settings and results.",
     "guard_status", None),
]


def _read(action: str, params: dict[str, Any] | None) -> str:
    """A failure raises: the server answers resources/read with a JSON-RPC error (-32603) instead of attaching an
    error text to the conversation as if it were the model's data."""
    try:
        result = call(action, dict(params or {}))
    except BridgeError as exc:
        raise RuntimeError(f"{exc} Open Revit with the MCP bridge add-in and a model.") from None
    if action == "get_project_info":
        try:
            result = {"session": call("ping"), "project": result}
        except BridgeError:
            pass
    return json.dumps(result, ensure_ascii=False, indent=1, default=str)


PROMPTS: dict[str, tuple[str, str, list[str]]] = {
    # name: (title, description, arguments); the text is built in _prompt_text
    "clash_review": ("Clash review with a linked model",
                     "Find clashes between this model and a link, group them by level and category, and mark them in a view.",
                     ["link", "categories"]),
    "rebar_beam_schedule": ("Reinforce beams from a schedule",
                            "Read a beam reinforcement schedule (Excel or Revit schedule) and place the bars it gives, beam by beam.",
                            ["schedule", "beams"]),
    "hvac_route_from_ahu": ("HVAC duct route from an AHU",
                            "Lay out a supply duct route from an air handling unit to the terminals, sized by the engineer's flow and friction.",
                            ["ahu", "system", "friction_pa_per_m"]),
    "room_data_round_trip": ("Room data round trip with Excel",
                             "Export room data to Excel, let the architect fill it in, and write the values back to the rooms.",
                             ["workbook", "parameters"]),
    "sheet_publish": ("Publish a sheet set",
                      "Check a set of sheets (titles, revisions, empty viewports) and export them to PDF and DWG.",
                      ["sheets", "folder"]),
    "model_health_review": ("Model health review before issue",
                            "Run the model checks (warnings, unplaced rooms, CAD imports, in-place families, naming) and report what to fix.",
                            []),
    "electrical_circuit_drafting": ("Electrical circuit drafting",
                                    "Draw wiring with home runs and tick marks for a panel's circuits, and check the panel schedule.",
                                    ["panel", "view"]),
    "site_from_survey": ("Site toposolid from a survey",
                         "Build the site toposolid from a LandXML or points file in shared coordinates, then set contours.",
                         ["file", "level"]),
}

_COMMON = ("Work in the active Revit model through the Revit MCP tools. Values (sizes, levels, spacing, limits, names) come "
           "from me, the engineer: ask for any that are missing, never invent design values. Read first, then send "
           "edits as a dry run, show me the result and wait for my go before the real run. Never sync or save unless I say so.")


def _prompt_text(name: str, args: dict[str, str]) -> str:
    a = {k: (v or "").strip() for k, v in args.items()}
    if name == "clash_review":
        return (f"{_COMMON}\n\nClash review against the link '{a.get('link') or '(ask me which link)'}'"
                f"{' for ' + a['categories'] if a.get('categories') else ''}. Use list_links to find it, link_clashes for the clashes, "
                "group them by level and category, list the worst ten with element ids, and mark them with canvas_markers in a 3D view.")
    if name == "rebar_beam_schedule":
        return (f"{_COMMON}\n\nReinforce beams from the schedule '{a.get('schedule') or '(ask me for the file or Revit schedule)'}'"
                f"{' for beams ' + a['beams'] if a.get('beams') else ''}. Read the schedule, match each row to a beam (mark or id), "
                "show me the bars per beam (top, bottom, stirrups, cover) as a table, then place them with the rebar operations as a dry run.")
    if name == "hvac_route_from_ahu":
        return (f"{_COMMON}\n\nRoute supply ductwork from the AHU '{a.get('ahu') or '(ask me which unit)'}'"
                f"{' on system ' + a['system'] if a.get('system') else ''}. Read the AHU connectors and the air terminals (air_terminals), "
                f"propose a route for my approval, size each run with mep_size_calc at {a.get('friction_pa_per_m') or '(ask me) '} Pa/m "
                "(Revit 2027) and lay it out with mep_route as a dry run.")
    if name == "room_data_round_trip":
        return (f"{_COMMON}\n\nRoom data round trip with the workbook '{a.get('workbook') or '(ask me where to save it)'}'"
                f"{' for parameters ' + a['parameters'] if a.get('parameters') else ''}. Export the rooms with their parameters to Excel, "
                "tell me when to fill it in, then read it back and write the changed values to the rooms (dry run first, then a summary of changes).")
    if name == "sheet_publish":
        return (f"{_COMMON}\n\nPublish the sheets '{a.get('sheets') or '(ask me which sheets)'}' to '{a.get('folder') or '(ask me for the folder)'}'. "
                "Check each sheet first (title block, current revision, viewports with nothing visible), report problems, then export PDF and DWG "
                "with the saved export setups (output_setups) after my go.")
    if name == "model_health_review":
        return (f"{_COMMON}\n\nModel health review before issue: run model_health, arch_qa, list_warnings and check_names; set out the findings "
                "by severity with counts and element ids, and say which can be fixed by the MCP and which need a person. Change nothing.")
    if name == "electrical_circuit_drafting":
        return (f"{_COMMON}\n\nDraft the circuits of panel '{a.get('panel') or '(ask me which panel)'}'"
                f"{' in view ' + a['view'] if a.get('view') else ''}. Read electrical_circuits and panel_schedule_data, then draw wires between "
                "the devices with wire_create (home runs to the panel, tick marks as I choose), and list circuits that have no path.")
    if name == "site_from_survey":
        return (f"{_COMMON}\n\nBuild the site toposolid from the survey file '{a.get('file') or '(ask me for the file)'}' on level "
                f"'{a.get('level') or '(ask me)'}' with toposolid_import (shared coordinates unless I say otherwise), report its extent, "
                "then set the contour interval I give with toposolid_contours_set.")
    raise ValueError(f"Unknown prompt '{name}'.")


def _make_prompt(name: str):
    def prompt(**values: str) -> str:
        return _prompt_text(name, values)
    return prompt


def register(mcp) -> None:
    def make_reader(action: str, params: dict[str, Any] | None):
        async def reader() -> str:
            return await anyio.to_thread.run_sync(partial(_read, action, params))
        return reader

    for uri, title, description, action, params in RESOURCES:
        reader = make_reader(action, params)
        reader.__name__ = "resource_" + uri.split("://", 1)[1].replace("/", "_")
        mcp.resource(uri, name=reader.__name__, title=title, description=description, mime_type="application/json")(reader)

    for name, (title, description, arguments) in PROMPTS.items():
        prompt = _make_prompt(name)
        # The client sees the prompt's own arguments (all optional text): the signature lists them.
        prompt.__signature__ = inspect.Signature(
            [inspect.Parameter(arg, inspect.Parameter.KEYWORD_ONLY, default="", annotation=str) for arg in arguments],
            return_annotation=str)
        prompt.__annotations__ = {**{arg: str for arg in arguments}, "return": str}
        prompt.__name__ = name
        prompt.__doc__ = description
        mcp.prompt(name=name, title=title, description=description)(prompt)
