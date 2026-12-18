## Install (no Python, no build)

1. Close Revit, and quit Claude Desktop and the ChatGPT desktop app (tray icon > Quit): the installer replaces the
   server exe they run.
2. Download **RevitMcp.zip** below, unzip it and double-click **install.bat** as the Windows user who runs Revit
   (not *Run as administrator*: it installs into the current user's profile and stops if it runs as another account).
   It installs the add-in for Revit 2024 and/or 2027, the MCP server (one exe), and adds `revit` to Claude Desktop
   (all its settings files, 6.x included), to Codex, and to Gemini CLI and Google Antigravity when they are installed.
   Your other servers and your own `revit` settings are kept; each settings file is backed up first.
3. Start Claude Desktop, start Revit, choose **Always Load** when asked, open a model and ask
   *"Ping Revit and tell me which model is open."* (it shows 0.67.1).

ChatGPT desktop shares the Codex settings (`~/.codex/config.toml`), so it gets the `revit` server from the same install
(tool timeout 3600 s, startup 30 s). Gemini CLI (`~/.gemini/settings.json`) and Antigravity
(`~/.gemini/config/mcp_config.json`) get the same one-hour tool timeout in their own keys. Uninstall: `uninstall.bat`
from the same zip.
Full guide: [README](https://github.com/medmonie/revit-mcp#readme).

## New in 0.67.1 (121 read actions, 348 edit operations)

Fixes from a strict code audit: out-of-range numbers in edits are refused instead of silently clamped (a panel slot 0
no longer becomes slot 1), invalid JSON-RPC requests get an answer, MCP resources report errors properly, stricter
input schemas, toposolid import checks allowed folders, model_new is no longer blocked by the save guard.

## New since 0.44.0 (0.45.0 to 0.67.0)

The gap report builds against the Revit API, each live tested on Revit 2024 and 2027:
- **Annotation and Modify (0.45):** dimensions between named references, text notes with leaders and formatting,
  find / replace text, offset, trim / extend, split, scale, paint, cut geometry, copy to levels and views.
- **Gap builds 1 to 3 (0.46 to 0.67):** analysis results, views and graphics, site and toposolids, stairs editing
  (0.59), wires with home runs and tick marks, MEP size transitions (0.60), fabrication parts, viewport and annotation
  alignment, seven MCP resources and eight MCP prompts (0.61 to 0.67), and more. See the CHANGELOG for every version.

## New in 0.41.0 (89 read actions, 233 edit operations)

**Architecture:** building pads, property lines (Revit 2027), toposolid sub-divisions, fascias and gutters on roof eaves,
extrusion roofs, curtain systems on mass faces, editing an existing floor / roof / ceiling sketch, scope boxes on views and
grids, paths of travel (egress routes) and fill patterns; stacked walls from stacked wall types.
**Steel connections:** place connections of the types you choose between members, change their type, approval and members.
**Navisworks (Revit 2027):** link NWC / NWD files, reload or unload them, and colour, hide or fade them per view.

## New in 0.40.0 (87 read actions, 218 edit operations)

Electrical work, from a review of a real electrical model; tested live on Revit 2024 and 2027.

**Read:** wires (`electrical_wires`), panel schedule slots, spares / spaces and phase totals (`panel_schedule_data`), voltages,
distribution systems, wire types, load classifications and demand factors (`electrical_settings`); `electrical_circuits` now
gives per-phase loads and which panel feeds which; `list_sheets` shows the schedules and panel schedules on each sheet.
**Edit:** wires between devices (`wire_create`), panel schedule spares / spaces / locks / moves (`panel_schedule_edit`),
load classifications and demand factors with the engineer's values, circuit path modes, voltage types and distribution systems.

## New in 0.39.0 (84 read actions, 212 edit operations)

Roadmap phase 23 (MEP part), tested live on Revit 2024 and 2027.

**Flex runs:** `mep_flex_create` draws flex ducts and flex pipes through points, connected to a terminal or an open run end.
**Placeholders:** `mep_placeholder_create` lays out single-line duct / pipe placeholders; `mep_placeholder_convert` turns them
into real runs with the fittings of the type's routing preferences.
**Panel schedules:** `panel_schedule_create` makes a schedule per panel from a template and can place them on a sheet.

## New in 0.38.0 (84 read actions, 208 edit operations)

Roadmap phase 20 complete, tested live on Revit 2024 and 2027.

**Dimensions:** `string_type: ordinate` (or baseline) on `dimension_elements` and `dimension_rotated` makes ordinate and
baseline strings, creating the dimension type copy when the model has none. `dimension_arc_length` (Revit 2027) dimensions arcs
and curved walls.
**Coordinates:** acquire and publish now tested on a real linked model; publish reports where the link's location moved.

## New in 0.37.0 (84 read actions, 207 edit operations)

Roadmap phase 22 (family creation) complete, tested live on Revit 2024 and 2027.

**More family geometry:** `family_create` adds sweeps along a sketched path, solids shown or hidden by a yes / no parameter,
nested families with linked parameters, size tables from CSV files, and wall- or face-based templates with openings that cut
the wall or floor the family is placed on. `family_place` places hosted families on a wall or on a face (`host`, `side`).

## New in 0.36.0 (84 read actions, 207 edit operations)

Roadmap phase 22 (family creation) complete for parametric solids, tested live on Revit 2024 and 2027.

**Families from a spec:** `family_create` builds a family the way a modeller would: your template, named reference planes,
parameters and formulas, dimensions labelled with parameters (or equal), extrusions, revolutions and blends (solid or void)
locked to the planes, material parameters and types. Every type is flexed before the family is saved and loaded; a type that
does not follow its values stops the load.

## New in 0.35.0 (84 read actions, 206 edit operations)

Roadmap phase 20 (deliverables and ISO 19650 information) complete, tested live on Revit 2024 and 2027.

**Registers:** `register_schedule_create` makes sheet lists, view lists, keynote legends and note blocks with your fields.
**Sheets and revisions:** placeholder sheets for the register (`sheet_placeholder_create`, then `sheet_placeholder_convert`
with a title block) and revision numbering sequences. **Data files:** `keynote_table_load` loads or reloads the keynote or
classification file. **Coordinates:** `shared_coordinates` acquires, publishes or sets the project position, each confirmed
by repeating the action. **IFC (Revit 2027):** `ifc_template_set` maps categories to IFC entities and switches property sets.

## New in 0.34.0 (84 read actions, 199 edit operations)

Roadmap phase 19 (rebar shop drawings) complete, tested live on Revit 2024 and 2027.

**Bars from shapes:** `rebar_from_shape` places a named rebar shape fitted to a box you give, as single bars or sets.
**Editable sets:** `reinforcement_to_bars` turns area / path reinforcement into ordinary sets; `rebar_split` cuts a set
(Revit 2027). **Drawings:** `bending_detail_place` puts bending details of bars in a section or plan; `tag_edit` moves tag
heads and sets leaders and elbows; `tag_by_example` copies a tag to other elements (Revit 2027).

## New in 0.33.0 (84 read actions, 193 edit operations)

Roadmap phase 11 complete, tested live on Revit 2024 and 2027.

**Pile caps:** `pile_cap_create` places caps and the piles under them from your layout (pile top at the cap's bottom face
plus your embedment; column-type piles with a length). **Attachment:** `column_attach` (tops / bases to beams, floors,
roofs; detach) and `wall_attach` (Revit 2027). **Sections:** `section_properties` reads section shapes, dimensions and
properties. **Trusses:** `truss_create`. **Markers:** `marker_create` puts DirectShape spheres at a clash list, boxes or a
mesh in the model, named so they can be replaced.

## New in 0.32.0 (83 read actions, 188 edit operations)

Roadmap phase 7 (reinforcement) complete, tested live on Revit 2024 and 2027.

**Sloped, curved and slanted members:** beam bars and stirrups follow a sloped beam's axis; curved beams get arc bars and
stirrups along the arc; slanted columns are reinforced along their axis (and can be placed with column_create).
**Irregular members:** `rebar_from_curves` puts bars along your own centrelines: planar sets or free-form bars.
**Revit 2027:** crank types and cranks on bar ends (refused, with the reason, where Revit cannot form them) and numbering
schemas. Fixed: a face with a single middle bar no longer fails.

## New in 0.31.0 (83 read actions, 184 edit operations)

Roadmap phase 17 (architecture) complete, tested live on Revit 2024 and 2027.

**Areas, ceilings and roofs:** area plans, boundaries on the walls' outside faces and areas; ceilings at a height; footprint
roofs with a slope per edge and overhang.
**Curtain walls:** grid lines, mullions and panel types. **Stairs and railings:** stairs from the architect's risers,
tread, width and runs with landings and railings; railings along a path. **Edges and site:** slab edges, wall sweeps and
reveals, toposolids from survey points.

**Doors and windows** in walls at a distance along the wall or at a point (the wall is found from the point and level),
with sill or head height, flips and mark; the rooms on either side are reported.
**Layered types:** wall, floor, roof and ceiling types from the architect's layers (function, material, thickness, core),
read back with `type_layers`.
**Rooms:** `room_finishes` measures floor, ceiling and wall areas per room at the finish faces, net of its doors and
windows; `room_report` writes a room data and finishes workbook with totals per finish. Room, area and space tags.
**Schedules and QA:** door, window, room and finish schedule presets; `arch_qa` for rooms, door and window marks and tags.

## New in 0.30.1

Roadmap phases 5, 6, 8, 9 and 13 closed, each re-tested live on Revit 2024 and 2027.

**Opening families at crossings:** `sleeve_place` now takes wall-hosted opening families (placed in the crossed wall)
and face-based ones (placed on the wall's face, square to it). Their voids cut the wall, and the result reports the
volume taken out. `family_inspect` shows how a family is hosted (host, work-plane-based, always vertical, cut with voids).

**Closed phases:** shared parameters added and removed for real; coordination and links, modify / documentation depth
and standards / data suites re-run on 0.30 on both releases; radial dimensions confirmed on Revit 2027.

## New in 0.30.0 (80 read actions, 171 edit operations)

Roadmap phases 15, 16 and 18 closed, and the open items of the 0.26.3 audit fixed. Tested live on Revit 2024 and 2027.

**Analytical model:** end releases (fixed, pinned, bending moment or user directions) and supports (point, line, area;
fixed, pinned, roller or user) as the engineer gives them; supports read back with their direction states.
`revit_addins` lists what Revit has loaded (structural analysis and steel connection add-ins, exporters).

**Model QA and query depth (phase 15):** parts (create, divide along lines or datums, merge); linear and radial arrays;
reference planes and alignment locks; Revit's Performance Adviser; picking in Revit while Claude waits; watching what
changes in a model; temporary preview lines and boxes (never in the model).

**Documents (phase 16):** key schedules and key assignment; schedule cell styles and splitting; family parameters,
types, formulas and type values inside loaded families; colour fill schemes with legends; dimension types (ordinate);
Revit 2027 sheet collections and STEP export; parameters from the Autodesk (ACC) parameters service.

**MEP (phase 18):** HVAC zones on Revit 2027 (system zones).

**Safety and robustness:** staged exports that never half-replace a file; a document id per open (a reopened model gets
a new one); unsaved work is discarded only on request with edit permission; a bounded queue to Revit with a clear
"busy" answer; size and cell budgets for input workbooks; the audit log safe across Revit sessions with its health
reported; the package build probes the new server before replacing the old one; CAD link reload, gbXML (2024 and 2027)
and DGN (seed fallback) export fixed.

## Since 0.17

**MEP and HVAC (phase 18, complete in 0.29)**
- Connected duct / pipe / cable tray / conduit runs with elbows, taps and tees from the type's routing preferences;
  runs that start on an equipment, terminal or panel connector and end on a main; sanitary runs at the engineer's slope.
- Duct and piping systems; spaces from rooms, HVAC zones, design airflow; air terminals with their flow, connected.
- Dampers, fire dampers and valves inserted in runs at points or where they cross walls / slabs (also in a link);
  sleeves at crossings sized from the engineer's values or measured lengths plus clearance; insulation and lining.
- Plumbing fixtures, sprinklers, electrical / lighting / low-voltage devices on the level, a ceiling or floor plane or a
  wall face (also a linked wall), each optionally connected to a main.
- Electrical: panels, circuits and loads read as Revit computes them; circuits from the engineer's list (loads, panel,
  rating, load name), edited; panel distribution system and name.
- Reads: computed flow / velocity / pressure drop, connectivity, connectors, MEP quantities, insulation; the
  **mep_report** workbook (runs by system / size / type / level, fittings, insulation, panels, circuits).

**Coordination, reinforcement, documentation, worksharing (0.18 - 0.24)**
- Coordination and links: clashes with links, crossings, clearances, coordinates, federated reads.
- Reinforcement completion (most of phase 7): numbering, rebar containers, Revit 2027 splices and cranks.
- Analytical model and loads, architectural and site modelling, model QA and query depth, steel connections read
  (phases 10, 11, 15 and 14), with edits that take the engineer's values.
- Worksharing: status, sync, relinquish (on a central model Revit asks you Yes / No first); models as documents:
  open in the background, batch reads over a folder, close without saving.

**Safety and robustness**
- Protocol and code audits: operation journal and receipts, a 4 MB request guard, `allowed_roots.txt` to limit the
  folders Claude may read and write, unknown parameters reported (`ignoredParams`), grouped help.
- Nothing designs: sizes, spacings, ratings, positions and types always come from the engineer.

Known limits: radial dimensions need Revit 2027; spot slopes, schedule calculated fields (formula or percentage) and
arc-length dimensions in projects cannot be created by Revit's API; DGN export needs a DGN setup or seed file when none is
installed with Revit; a joint that the pipe type's routing preferences cannot make (e.g. a missing reducing tee) is
reported, not forced.

Details: [CHANGELOG](https://github.com/medmonie/revit-mcp/blob/main/CHANGELOG.md).

**RevitMcp-source.zip** is the clean source for building on another PC (needs the .NET 10 SDK and Python 3.10+).

Licence: PolyForm Noncommercial 1.0.0 - free for non-commercial use; commercial use needs written permission.
