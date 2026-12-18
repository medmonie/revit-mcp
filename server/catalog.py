"""The catalogue of everything Claude can ask Revit to do.

This file is the single place for the WORDING Claude sees (action names, what they do, their parameters).
The behaviour lives in the add-in; `help` and the tests compare the two so they cannot drift apart silently.
docs/ACTIONS.md is generated from this file (tools/gen_docs.py).

Each entry: name -> (summary, {parameter: description}).  A parameter ending in '?' is optional.
The groups mirror the add-in sources: plugin/Read/<Group>Read.cs and plugin/Edit/<Group>Ops.cs.
"""
from __future__ import annotations

import os

BRIDGE_VERSION = "0.67.1"   # keep plugin/BridgeInfo.cs in step; the tests check it

Entry = tuple[str, dict[str, str]]
Group = dict[str, Entry]

# Parameter descriptions that repeat.
XY = "[x,y]"
LOOPS_DESC = "one loop (list of " + XY + ") or several loops (list of lists)"
XYZ = "[x,y] or [x,y,z]"
IDS = "list of element ids"
CATEGORY = "alias (columns, beams, walls, floors, foundations, rebar, doors, windows, generic_models, ...), UI name ('Structural Columns') or OST_ name"
CATEGORIES = "one category or a list; default: columns, beams, walls, floors, foundations"
TYPE = "'Type name' or 'Family : Type name' (see list_types)"
LEVEL = "level name"
CATEGORY_LIST = "one category or a list (aliases such as columns, beams, floors, walls, foundations, or Revit names)"
VIEW = "view name or id; default: the active view"
VIEWS = "list of view names / sheet numbers / ids; default: the active view"
ONE_VIEW = "one view name / sheet number / id, used when views and sheets are not given"
FOLDER = "full path of the output folder (created if missing)"
OVERWRITE = "default false: an existing file makes the batch fail"
SCOPE = {"view?": "only elements visible in this view", "level?": "only elements on this level"}
CAD_ID = "id of the CAD file from list_links"
LINK = {"link?": "read inside this loaded Revit link: instance id, link type id or file name from list_links",
        "coordinates?": "with link: host (default, the link transform applied) | link (the linked model's own coordinates)"}
OVERRIDES = {"color?": "\"#RRGGBB\", [r, g, b] or a name (red, blue ...)", "fill?": "default false: solid fill in the colour",
             "line_weight?": "1-16", "halftone?": "bool", "transparency?": "0-100"}
COLUMN_LAYER = "the column layer (see get_cad_geometry layers_only), e.g. S-COLS"
STEEL_WORDS = "extra words that mark steel families, e.g. 'STL,SHS'"
SKIP_EXISTING = "default true: skip what is already modelled there"

# --------------------------------------------------------------------------- read actions (never change the model)

READ_GROUPS: dict[str, Group] = {
    "Model": {
        "ping": ("Connection check with Revit version, active model and view, documentId for the edit target, and edit permission.", {}),
        "revit_addins": ("What this Revit has loaded: add-in applications (name, assembly, version, file), optional exporters (Navisworks, IFC, "
                         "DGN, DWG, DXF), the loaded structural analysis and steel connection add-ins by name, and the analytical members, "
                         "panels, load cases, supports and steel connection types in the active model.", {}),
        "get_project_info": ("Active model: title, path, workshared / read-only, project information, phases, "
                             "counts of structural elements, open models.", {}),
        "list_levels": ("Levels with project-relative elevation and Revit's displayElevation, sorted by project elevation; "
                        "with link, the linked model's levels (elevation in the reported coordinates and linkElevation).", {**LINK}),
        "list_grids": ("Grids with their end points (and mid point and radius for arc grids); with link, the linked model's grids.",
                       {"limit?": "default 500", **LINK}),
        "list_views": ("Views (not templates, not sheets): name, type, level, scale.",
                       {"type?": "e.g. FloorPlan, EngineeringPlan, ThreeD, Section, Elevation, Schedule, DraftingView", "limit?": "default 200"}),
        "list_sheets": ("Sheets: number, name, the views, schedules and panel schedules placed on them.", {"limit?": "default 500"}),
        "output_setups": ("Saved sheet sets (their views), PDF and DWG export setups (their options) and print settings, and the printer Revit has selected.", {}),
        "count_by_category": ("Number of model elements per category, largest first.",
                              {"view?": "only elements visible in this view (a host view, also with link)", "include_annotation?": "default false",
                               "link?": LINK["link?"]}),
        "list_types": ("Types of a category (family, type, id) with the number of instances of each. "
                       "Use these names for the 'type' parameter of edit operations.",
                       {"category": CATEGORY, "limit?": "default 300", "link?": LINK["link?"]}),
        "list_materials": ("Materials: name, class.", {"limit?": "default 300"}),
        "list_warnings": ("Revit's own warnings (overlaps, duplicates, joins ...) with the elements involved, and a count per message.",
                          {"limit?": "default 100"}),
    },
    "Elements": {
        "get_elements": ("Elements of one or more categories (or by id): id, family, type, level, location (point or end points) "
                         "and any parameters you name. With link: the elements of a linked Revit model (their own ids, types and levels), "
                         "located in host coordinates through the link transform.",
                         {"category?": "one category or a list (required without element references): " + CATEGORY, "ids?": IDS,
                          "unique_ids?": "list of element UniqueIds instead of ids", "allow_missing?": "default false; true reports missing references",
                          "type?": TYPE, "level?": LEVEL, "view?": "only elements visible in this view (a host view, also with link)",
                          "params?": "names or bip:/guid:/id: selectors (instance first, then type)",
                          "parameter_details?": "include each requested parameter's stable key, type, scope and writability",
                          "location?": "default true", "box?": "bounding box, default false", "limit?": "default 100",
                          "after_id?": "nextAfterId from the previous page, with the same filters", **LINK}),
        "get_element": ("Element geometry and parameter details, including same-name parameters and their stable keys.",
                        {"id": "element id (in the link when link is given)", "include_type?": "default true", **LINK}),
        "get_selection": ("The elements the user has selected in Revit.", {"params?": "parameter names to include", "limit?": "default 200"}),
        "show_elements": ("Select elements in Revit and zoom to them (changes only what the user sees, not the model).",
                          {"ids": IDS, "select?": "default true", "zoom?": "default true",
                           "outline?": "default false: zoom and centre the box around the elements (plus margin) in the active view, instead of zoom",
                           "margin?": "with outline: added on every side of the elements' box"}),
    },
    "Coordination views": {
        "view_3d_info": ("A 3D view's state: section box (on / off, min, max), camera (eye, forward, up), perspective, locked, "
                         "temporary hide / isolate, view template.", {"view?": "3D view name or id; default: the active view"}),
        "view_visibility_info": ("Workset visibility (in this view, the default 'visible in all views', open) and Revit link display "
                                 "(by host view, by linked view, custom; set on the instance or the type) for one view or view template.",
                                 {"view?": "view or view template name or id; default: the active view"}),
        "canvas_markers": ("Put clickable-looking image markers in a view at points (Revit in-canvas controls). Session graphics only: "
                           "not saved, not undoable, not part of the model; gone when the model closes.",
                           {"points": "list of " + XYZ, "view?": VIEW,
                            "image?": "full path of a .bmp / .png marker image; default: a blue dot",
                            "tooltip?": "text shown on hover (Revit 2027)"}),
        "canvas_markers_clear": ("Remove every in-canvas marker from the active model.", {}),
    },
    "Links and CAD": {
        "list_links": ("Revit links (file, status, path, loaded document, fromIfc, transform: origin and plan rotation) and linked / imported "
                       "CAD files (file, linked or imported, view). Read inside a loaded link with the link parameter of get_elements, "
                       "get_element, count_by_category, list_types, list_levels and list_grids.", {}),
        "get_cad_geometry": ("Lines, arcs, circles and polylines inside a linked / imported DWG or DXF, by layer, in model coordinates. "
                             "Call with layers_only first, then read one layer (e.g. the grid or column layer) to model from it.",
                             {"id": CAD_ID, "layer?": "only this layer",
                              "layers_only?": "default false: true returns just the layer names with entity counts", "limit?": "default 2000"}),
        "cad_columns": ("Column outlines on a CAD layer, each fitted with a size and rotation and matched to a column type (size from the type's "
                        "b/h, bf/d, Width/Depth or Diameter, else the first 'AxB' in its name); steel outlines (H / I) match only steel families, rectangles only non-steel; shows what columns_from_cad would place. Reads only.",
                        {"id": CAD_ID, "layer": COLUMN_LAYER,
                          "include?": "concrete (default: plain rectangles and circles) | steel (H / I and other outlines) | all",
                          "types?": "{\"650x1300\": \"Type name\", ...}: type per outline size (width x depth as listed), checked before the automatic match",
                          "tolerance?": "size match tolerance; default 10 mm", "gap?": "curves closer than this belong to one column; default 25 mm",
                          "min_size?": "default 150 mm", "max_size?": "default 4000 mm",
                          "skip_existing?": "default true: skip outlines where a column already stands at the base", "level?": "base level (for the existing-column check); default the drawing's elevation",
                          "limit?": "outlines listed; default 50"}),
        "get_coordinates": ("Project base point, survey point and internal origin (internal and shared coordinates), angle to true north, "
                            "the active and other named locations, and the site (place, latitude / longitude). With link=: the same for the "
                            "linked model, and whether its shared coordinates agree with the host's (offset and rotation if not).",
                            {"link?": "a loaded Revit link (instance id, link type id or file name from list_links)",
                             "coordinates?": "with link: host (default, base points shown in host coordinates) | link"}),
        "link_clashes": ("Hard clashes between this model's elements and a loaded Revit link (an IFC link too): pairs whose solids intersect, "
                         "with volume and a point inside each clash, grouped by category pair. Reads only.",
                         {"link": "the Revit or IFC link (instance id, link type id or file name from list_links)",
                          "category?": "host categories; default: foundations, columns, walls, beams, floors and the MEP runs, fittings, accessories, terminals, sprinklers, fixtures and equipment",
                          "link_category?": "categories in the link; default every model category except rooms, areas, spaces, masses",
                          "level?": "only host elements on this level", "view?": "only host elements visible in this view",
                          "min_volume?": "smallest clash counted, m3; default about 0.03 cm3 (touching faces do not count)",
                          "max_seconds?": "time budget, default 40; then resume with resume_after", "resume_after?": "resumeAfter from the previous call",
                          "limit?": "clashes listed, default 200"}),
        "list_annotations": ("What the drawings say, for QA: dimension values and the text they show (per segment), text overrides, prefixes / "
                             "suffixes, references; spot dimensions; tag texts and the elements tagged; text notes. Flags text_override, "
                             "zero_value, no_references, orphaned, empty_text.",
                             {"view?": "one view", "sheet?": "a sheet (number, name or id): the sheet and every view on it",
                              "kind?": "any of dimensions, spots, tags, text; default all", "only_issues?": "default false: list only flagged items",
                              "limit?": "items listed, default 500"}),
    },
    "Quantities": {
        "takeoff": ("Quantity take-off from the model: count, length, area and volume as Revit computes them, grouped.",
                    {"category?": CATEGORIES, "group_by?": "type (default) | level | type_level | category", **SCOPE}),
        "material_takeoff": ("Volume and area by material and category, with concrete, non_concrete, and unclassified material kinds.",
                             {"category?": CATEGORIES, "group_by?": "category (default) | level | type",
                              "exclude_steel?": "default false: true leaves steel members out (e.g. steel wrongly carrying a concrete material)",
                              "family_contains?": STEEL_WORDS, **SCOPE}),
        "formwork_takeoff": ("Formwork areas from element faces: sides for all, soffits for beams and slabs, never top faces; steel skipped.",
                             {"category?": CATEGORIES, "group_by?": "type (default) | level | type_level | category",
                              "soffit_categories?": "categories whose bottom face is formed; default beams and floors (remove floors for slabs on grade)",
                              "family_contains?": STEEL_WORDS, **SCOPE}),
        "steel_takeoff": ("Steel weight by section: count, length, volume, kg and kg/m (Revit volume x density, independent of the material assigned).",
                          {"category?": "default: columns and beams", "group_by?": "type (default) | level | type_level | category",
                           "density?": "kg/m3, default 7850", "family_contains?": STEEL_WORDS,
                           **SCOPE}),
        "rebar_list": ("Every bar set (rebar and bars of area / path systems, with systemKind) for a bar bending schedule: member, mark, "
                       "bar type, diameter, shape, number, length, dimensions A..J, total length, weight (weightSource); totals by "
                       "diameter; fabric sheets (cut size, kg) and couplers.",
                       {"hosts?": "only bars in these host element ids", "level?": "only bars whose host is on this level",
                        "view?": "only bars visible in this view", "limit?": "default 5000"}),
        "list_reinforcement_types": ("Reinforcement types in the model, by the names the reinforcement edits take: bar types (diameter, "
                                     "hooks allowed), hook types (angle), path / area / fabric area types, fabric sheet types (size, "
                                     "spacing, wires, laps, kg), fabric wire types, coupler types, rebar annotation types; Revit 2027 splice and crank types.",
                                     {"limit?": "default 300 per list"}),
        "list_numbering": ("Revit's numbering of rebar, fabric and couplers: each schema's partitions with the numbers in use (ranges), "
                           "their count and the gaps.", {}),
        "rebar_takeoff": ("Reinforcement: bars, total length (m) and weight (kg, 7850 kg/m3), grouped.",
                          {"group_by?": "diameter (default) | host_category | type | diameter_host_category",
                           "host_category?": "only bars hosted by these categories", **SCOPE}),
        "list_schedules": ("Schedules in the model: name, category, number of fields.", {"limit?": "default 300"}),
        "get_schedule_data": ("The rows of a schedule as displayed (text).", {"schedule": "schedule name or id", "limit?": "default 500 rows"}),
    },
    "Model QA": {
        "check_materials": ("Elements with no material, a Revit default material (Concrete Cast-in-Place gray, Default ...) or a name outside your "
                            "pattern, and steel members carrying a non-metal material; volume and sample ids per problem.",
                            {"category?": CATEGORIES, "pattern?": "regular expression for ACCEPTED material names, e.g. '^KTR15-'",
                             "family_contains?": STEEL_WORDS, "view?": "only elements visible in this view",
                             "level?": "only elements on this level"}),
        "find_overlaps": ("Scan unjoined intersections and sum measured pairs. Reports coincident geometry, containment and near coincidence for review.",
                          {"category?": "default: foundations, columns, walls, beams, floors", "level?": "only elements on this level",
                           "view?": "only elements visible in this view", "volumes?": "default true: compute each overlap volume (slower)",
                           "include_steel?": "default false: pairs with a steel member are skipped", "family_contains?": STEEL_WORDS,
                           "max_seconds?": "time budget, default 40; then resume with resume_after", "resume_after?": "resumeAfter cursor from the previous call",
                           "max_pairs?": "default 20000", "limit?": "pairs listed, default 200"}),
        "check_names": ("Names that do not match a regular expression (naming convention check).",
                        {"kind": "views | sheets | types | levels | grids | materials | families | view_templates",
                         "pattern": "regular expression the names must match, e.g. '^KTR15-S-'",
                         "field?": "sheets only: name (default) | number", "category?": "types only: limit to one category",
                         "limit?": "default 300"}),
    },
    "Model management": {
        "model_health": ("Model health report: file size, warnings (top 10), in-place families, CAD linked / imported, unloaded links, views "
                         "not on sheets, unused view templates and group types, purgeable elements, worksets, design options; plus an "
                         "'attention' list of what stands out.",
                         {"purgeable?": "default true: count purgeable elements (Revit 2024 and later)"}),
        "list_parameters": ("Project and shared parameters bound in the model: name, shared GUID, data type, palette group, instance / type, "
                            "categories; optionally the groups and parameters of a shared parameter file.",
                            {"shared_file?": "full path of a shared parameter file to list", "shared_file_contents?": "default false: list the current shared parameter file"}),
        "list_worksets": ("Worksets (open, editable, owner, active) and, for given elements, their workset, checkout status, owner, "
                          "creator and last changed by.",
                          {"ids?": IDS, "counts?": "default false: elements per workset (slower)"}),
        "list_phases": ("Phases in order, phase filters, and design option sets with their options (primary, element count).", {}),
        "provenance": ("The MCP provenance stamp inside the model: every committed MCP edit stamps the elements it creates or changes "
                       "(operation id, operations, Revit user, UTC time; creator and last change, change count). Without arguments: "
                       "the stamped edits, newest first.",
                       {"ids?": IDS + ": the stamp of these elements", "operation_id?": "the elements one edit created or last changed",
                        "limit?": "default 200, at most 5000"}),
        "material_carbon": ("Revit 2027: materials with their embodied carbon asset (coefficient in kgCO2e per unit, unit, provider, category, source text; coefficient null when not set).",
                            {"materials?": "material names; default every material with a carbon asset",
                             "include_without?": "default false: also list materials without one"}),
        "extended_properties": ("Revit 2027: extended properties links (data linked from Autodesk Data Exchange / cloud datasets) and their parameters.",
                                {"limit?": "default 200"}),
    },
    "Detailing and documentation": {
        "list_documentation": ("What documentation refers to by name: view templates (and how many views use each), filters, revisions, "
                               "scope boxes, title blocks.",
                               {"kind?": "view_templates | filters | revisions | scope_boxes | title_blocks; default all"}),
        "view_template_info": ("View templates: without template, each one with the views using it and the view types that give it to new "
                               "views (and every view type's default). With template: its scale, detail level, discipline, visual style, "
                               "phase filter, view range, the properties it controls and does not, hidden categories, filters with "
                               "overrides, and the views using it.",
                               {"template?": "view template name or id", "limit?": "views listed, default 200"}),
        "list_reference_planes": ("Reference planes: name, ends, length, normal, vertical or not, and how many work planes were made from "
                                  "each (work-plane based elements hosted on it).",
                                  {"name_contains?": "", "limit?": "default 500"}),
        "list_detailing": ("What drafting and detailing can use: line styles, filled region types, detail components (line-based or not), "
                           "detail groups, repeating detail types, drafting views and legends; in this model or another open one "
                           "(the source for views_copy_from).",
                           {"kind?": "line_styles | region_types | detail_components | detail_groups | repeating_details | drafting_views | legends; default all",
                            "model?": "title of another model open in this Revit (e.g. a detail library); default the active model",
                            "limit?": "per kind, default 300"}),
    },
    "Groups, assemblies and geometry": {
        "list_groups": ("Model and detail group types: instances, members and their categories, instance ids.",
                        {"kind?": "all (default) | model | detail", "limit?": "default 200"}),
        "list_assemblies": ("Assemblies: name, naming category, members by category, centre, and the assembly views made for each.",
                            {"limit?": "default 200"}),
        "get_geometry": ("Raw geometry of one element: each solid (volume, surface area, centroid, box, faces with kind, area, normal / axis), "
                         "free curves, meshes; as modelled (after joins and cuts) or the family's original shape.",
                         {"id": "element id (in the link when link is given)", "detail?": "coarse | medium | fine (default)",
                          "original?": "family instances: default false; true = geometry before joins and cuts",
                          "faces?": "default true: list the faces", "edges?": "default false: total edge length per solid",
                          "include_hidden?": "default false", "limit?": "faces listed, default 200", **LINK}),
    },
    "Standards and data": {
        "list_global_parameters": ("Global parameters: name, spec, value (lengths in request units, m2, m3, degrees), formula, reporting, "
                                   "driven by a dimension, number of elements it drives.", {"limit?": "default 300"}),
        "get_material": ("One material in full: identity, graphics (shading colour, patterns), structural asset (density kg/m3, E, G in MPa, "
                         "Poisson, thermal expansion 1/C, concrete f'c or steel yield / tensile in MPa), thermal asset (W/(m K), J/(kg C)), "
                         "appearance asset and its colour, and the other materials sharing each asset.",
                         {"material": "material name or id"}),
        "list_keynotes": ("Keynote file (path and entries) and assembly code table, and the keynote / assembly code of each type in use, "
                          "with the keynote text and the counts of types missing them.",
                          {"category?": CATEGORIES, "used_only?": "default true: only types with instances",
                           "entries_limit?": "keynote entries listed, default 100", "limit?": "types listed, default 300"}),
    },
    "Clearances and crossings": {
        "ray_cast": ("What lies above, below or beside a point or an element (in this model or a link): cast rays through a 3D view, "
                     "into loaded links too; hits nearest first with distance and point.",
                     {"origin?": XYZ + " start point (or give id)", "id?": "start from this element's box (bottom for down, top for up)",
                      "link?": "the element of id is in this link", "direction?": "up | down (default) | east | west | north | south | [x,y,z], or a list",
                      "category?": "only hit these categories", "links?": "default true: search inside links", "max_distance?": "default 50 m",
                      "limit?": "hits per ray, default 5", "view3d?": "3D view to cast in; default {3D}"}),
        "clearances": ("Clear distance from each element of a category (in this model or a link) to the first element below (or above): "
                       "headroom under ducts and beams, gaps to slabs. Smallest first.",
                       {"category": CATEGORY, **LINK, "direction?": "down (default) | up", "target_category?": "only these count as obstacles",
                        "less_than?": "report only clearances below this", "links?": "default true", "max_distance?": "default 50 m",
                        "max_seconds?": "default 40; then resume_after", "resume_after?": "", "limit?": "default 200", "view3d?": "", **SCOPE}),
        "mep_crossings": ("Where ducts, pipes, cable trays and conduits pass through beams, walls, slabs, columns and foundations, each model "
                          "in this model or a link (MEP and structure links): point, length inside, size, system, structural element.",
                          {"mep_link?": "link holding the MEP runs (default this model)", "structure_link?": "link holding the structure (default this model)",
                           "mep_category?": "default ducts, pipes, cable trays, conduits", "structure_category?": "default beams, walls, floors, columns, foundations",
                           "min_size?": "only runs at least this big", "max_seconds?": "default 40; then resume_after", "resume_after?": "", "limit?": "default 300"}),
    },
    "MEP": {
        "mep_systems": ("MEP systems (duct, pipe, electrical): name, type, classification, terminals and equipment, network size, base equipment, well connected.",
                        {**LINK, "kind?": "all (default) | duct | pipe | electrical", "limit?": "default 300"}),
        "mep_quantities": ("MEP run lengths (ducts, pipes, trays, conduits, flex) by size, type, system, level or category (duct surface area too), and counts of fittings, "
                           "accessories, terminals, equipment and fixtures by type (and by level or system with that group_by).",
                           {**LINK, "category?": "default all runs and every counted category; given, only those categories", "group_by?": "size (default) | type | system | level | category",
                            "fittings?": "default true: count fittings and equipment", **SCOPE}),
    },
    "MEP and HVAC checks": {
        "mep_flow": ("Revit's computed flow (L/s), velocity (m/s), friction (Pa/m) and pressure drop (Pa) per duct or pipe, totals per system; "
                     "with max_velocity / max_friction only the runs over those limits (the engineer's limits) are listed.",
                     {"kind?": "duct (default) | pipe", "system?": "system name contains", "max_velocity?": "m/s", "max_friction?": "Pa/m",
                      **LINK, "limit?": "default 200"}),
        "mep_connectivity": ("Open duct / pipe ends (connected to nothing) and terminals, fittings and equipment whose connectors are in no system, "
                             "by category with locations.", {"category?": "one category; default all duct and pipe categories", **LINK, "limit?": "default 100"}),
        "air_terminals": ("Air terminals with flow (L/s), system classification and the MEP space they are in; per space the supply / return / "
                          "exhaust totals against the space's specified supply airflow.", {"level?": LEVEL, **LINK, "limit?": "default 200"}),
        "mep_connectors": ("Every connector of the elements given (or of a category): domain, shape, size, classification, flow "
                           "direction, flow, system, what it is connected to, where it is and which way it points. Use it to pick "
                           "the connector for mep_route 'from' or mep_connect 'classification'.",
                           {"ids?": IDS, "category?": CATEGORY, "open_only?": "default false", "limit?": "default 100 elements", **LINK}),
        "mep_insulation": ("Insulation and lining of ducts, pipes, fittings and accessories: type and thickness per element, totals by type "
                           "and thickness (with run length), and the elements with neither, for QA against the engineer's specification.",
                           {"ids?": IDS, "category?": CATEGORY + "; default ducts, pipes, their fittings, accessories and flex",
                            "system?": "system name contains", "missing_only?": "list only elements without insulation; default false",
                            "limit?": "default 200", **LINK}),
        "sprinklers": ("Sprinklers for fire protection review: count by system, level and type; heads with an open connection, in no system or "
                       "without a flow set; per head its type, level, system, height above level, connected, flow (L/s) and location. Spacing, "
                       "coverage and hydraulics are the engineer's: nothing is checked against a code.",
                       {"system?": "only this system (name)", "problems_only?": "list only open / no-system / no-flow heads; default false",
                        "limit?": "default 200", **LINK, **SCOPE}),
        "hosting_check": ("Hosted families (wall, ceiling, face and work-plane based: lights, sockets, sprinklers, fixtures, doors ...) whose host is "
                          "gone (Revit's Host = Orphaned), by category, level and type, with ids and locations; and the ones hosted on a linked "
                          "model's face, per link, flagging an unloaded link. Re-hosting is done in Revit.",
                          {"category?": CATEGORY + "; default every family instance", "limit?": "default 200", **LINK, **SCOPE}),
        "electrical_circuits": ("Panels (name, distribution system, mains, connected and demand load and current, circuits, which panel and "
                                "circuit feeds each one and which it feeds), the panel feed tree, and circuits (number, panel, kind, load name, "
                                "poles, voltage, apparent / true load, load per phase in VA, current, rating, wire, length, path mode, loads) as "
                                "Revit computes and shows them, and the electrical loads on no circuit.",
                                {"panel?": "panel name or id", "limit?": "default 200", **LINK}),
        "electrical_wires": ("Wires (2D circuit annotation in plan views): type, arc / chamfer, view, the circuits and panel they show, hot / "
                             "neutral / ground conductors, vertices, length, home run (an open end), tick marks; totals by type and view, wires on no circuit.",
                             {"view?": VIEW, "circuit?": "circuit id", "limit?": "default 200", **LINK}),
        "panel_schedule_data": ("Panel schedules as they read: per slot the circuit (number, load name, poles, rating, per-phase VA) or spare / "
                                "space / empty and whether it is locked; counts, per-phase totals, the summary rows; with cells: true every cell "
                                "of the header, circuit table and footer.",
                                {"panel?": "panel name, id or schedule view name; default all", "cells?": "default false", "limit?": "schedules, default 10"}),
        "electrical_settings": ("The model's electrical settings: voltage types, distribution systems, wire types, load classifications (with "
                                "their demand factor), demand factor definitions (rule and table), circuit naming scheme, phase names, default "
                                "rating, path offset, load calculation and sequence.", {}),
        "cable_standards": ("Revit 2027: cable standards: conductor materials, insulation materials, temperature ratings, conductor sizes "
                            "(diameter mm), cable sizes (hot / neutral / ground / other conductor sizes and counts) and cable types (materials, "
                            "rating, core, the sizes each may use).", {}),
        "power_distribution": ("The electrical analytical model: analytical nodes (source, transformer, transfer switch, bus, equipment load) "
                               "with what feeds what, ratings, voltage or distribution system, loads and currents Revit computes; area-based "
                               "load types (density VA/m2, power factor), load areas and area-based loads.", {}),
        "lighting": ("Light groups (with their lights), and the photometric data of lighting fixture types: initial intensity "
                     "(flux lm, luminous cd, illuminance lux at a distance, or wattage W and efficacy lm/W), colour (K or preset), loss "
                     "factor, distribution (spherical, hemispherical, spot angles, IES file), emit shape, dimming colour, colour filter. "
                     "With view: the on / off and dimmer state of each group and light in that view (rendering).",
                     {"view?": "view name or id: adds the per-view state", "types?": "lighting fixture types to report (default all)",
                      "max_types?": "default 200", "max_lights?": "default 500"}),
        "area_volume_settings": ("Area and volume computations: whether volumes are computed, and the boundary location rooms, spaces "
                                 "and areas are measured at (finish, center, core_boundary, core_center).", {}),
        "stairs_railings": ("Stairs (levels, height, risers, multistorey group, railings), multistorey stairs (connected levels, member "
                            "stairs pinned or not), stairs paths, railings (type, host, flipped, path length, top rail, handrails, storeys), "
                            "railing types (top rail type and height, handrails, baluster per tread), top rail / handrail types (height, "
                            "clearance, extensions, supports) and stairs path types.", {"max?": "default 500 per list"}),
        "curtain_layout": ("A curtain wall's or curtain system's panels (id, type, pinned, wall panel or not) and mullions (id, type, "
                           "pinned, lockable, locked).", {"host": "curtain wall or curtain system id"}),
        "wall_layers": ("Basic wall types' layers (function, material, thickness, core, wraps) with wrapping at inserts and at ends, and "
                        "(Revit 2027) each layer's priority.", {"types?": "wall type names (default every basic wall type)", "max?": "default 200"}),
        "site_topography": ("Toposolids (type, level, area, points; on Revit 2027 the elements excavating or meeting them), toposolid "
                            "types with their contour settings, legacy topography surfaces, topography links and the project toposolid "
                            "settings (Revit 2027).", {"max?": "default 500 per list"}),
        "stairs_detail": ("Stairs in detail: type, levels, offsets, desired and actual risers, riser height, tread depth; each run (id, "
                          "type, style, width, risers, treads, begins / ends with a riser, elevations, justification) and landing (id, "
                          "automatic, base elevation, thickness); stairs types (max riser height, min tread depth, min run width, run and "
                          "landing types, construction, end connection, calculation rules), run types (treads, risers, thicknesses, "
                          "nosing length / profile / position, profiles, slanted, riser-to-tread, materials, monolithic depths and "
                          "underside) and landing types (thickness, material, same as run).",
                          {"stairs?": "stairs ids (default every stairs)", "max?": "default 200"}),
        "circuit_naming_schemes": ("Circuit naming schemes with their parts (parameter, prefix, suffix, separator), the project default, each "
                                   "panel's scheme; with parameters: true the circuit parameters a scheme can combine.",
                                   {"parameters?": "default false"}),
        "routing_preferences": ("Routing preferences of pipe and duct types: per group (segments, elbows, junctions, crosses, transitions, unions, "
                                "mechanical joints, rectangular / oval transitions, caps) each rule's part, description and size range, and the "
                                "preferred junction (tee / tap).",
                                {"types?": "pipe / duct type names (default every pipe and duct type)"}),
        "mep_settings": ("MEP size tables and settings of one domain: pipe segments (material, schedule, roughness, sizes with nominal / inner / "
                         "outer, used in lists / sizing), fluids with their temperature table, pipe schedules, slopes, fitting angles; duct "
                         "sizes per shape, air density / viscosity; conduit standards with sizes and bend radius; cable tray sizes.",
                         {"domain": "pipe | duct | conduit | cable_tray", "sizes?": "default true: list every size"}),
        "mep_size_calc": ("Revit 2027: Revit's sizing calculator for the engineer's flow at a friction or velocity target; reports the "
                          "calculated size, the size with one side fixed, the next size of the size list, and friction / velocity at the result. "
                          "Chooses nothing.",
                          {"flow": "L/s", "method": "friction | velocity", "target": "Pa/m (friction) or m/s (velocity)",
                           "like?": "a duct or pipe id: Revit takes domain, shape, roughness, fluid and size range from it",
                           "domain?": "duct | pipe (without like)", "shape?": "round (default) | rectangular | oval", "roughness?": "without like",
                           "density?": "kg/m3, without like", "viscosity?": "Pa.s, without like", "min_size?": "", "max_size?": "",
                           "height?": "rectangular / oval: fixed height, width from the equivalent area", "width?": "or fixed width",
                           "snap?": "default false: also the next size of the duct size list or the pipe's segment"}),
        "mep_network": ("The analytical network Revit computes for a duct or pipe network, from one of its elements: segments (element, "
                        "type, nodes, inner diameter, area, roughness, flow, velocity, pressure drop, loss coefficient, Reynolds number, flow "
                        "state, section, critical path) and nodes. Needs Revit's network-based calculations for that network.",
                        {"element": "a duct, pipe or fitting id in the network", "domain?": "duct | pipe (default from the element)",
                         "max?": "segments, default 500", "critical_path?": "default false; Revit 2025+: the critical path with flow and pressure drop"}),
        "mep_analytical_systems": ("Analytical air systems and water loops with their equipment data, zone equipment (type, behaviour, loops, "
                                   "coils, complete), and systems analysis / HVAC loads report views with their state and content.",
                                   {"report_chars?": "default 4000: characters of each completed report's content"}),
        "fabrication_info": ("Fabrication: configurations installed on this PC (name, version, path, profiles), the model's configuration and "
                             "profile, its services (all and loaded) with palettes and, on request, buttons with their conditions, part "
                             "statuses, and the fabrication parts in the model per service.",
                             {"service?": "only this loaded service (lists its buttons)", "buttons?": "default false (true with service)"}),
        "guard_status": ("Sync / save quality gates of this PC: settings, the last results (model, findings, blocked or warned), the MCP "
                         "activity of this Revit session; run: true runs the gates' checks on the active model now.",
                         {"run?": "default false", "activity?": "lines of MCP activity, default 20"}),
    },
    "Documents and batch reads": {
        "list_documents": ("Models open in this Revit: title, documentId, active, path, workshared, cloud, unsaved changes, and whether Claude opened "
                           "it. Pass a model's documentId as document_id to any read to read that model without activating it.", {}),
        "model_files": ("Revit files in a folder (or given paths) WITHOUT opening them: Revit version saved in, workshared, central / local, "
                        "central path, saved by, size, date. Backups (.0001.rvt) are skipped.",
                        {"folder?": "full folder path", "paths?": "full .rvt paths", "pattern?": "default *.rvt", "recursive?": "default false",
                         "limit?": "default 200"}),
        "model_open": ("Open a model in the background by default. New opens of workshared files detach from central and preserve worksets "
                       "by default. An already open model keeps its current worksharing state. Check alreadyOpen, detached and active. "
                       "Read it with document_id or request activate: true.",
                       {"path": "full .rvt path (cloud models: open them in Revit)", "activate?": "default false",
                        "detach?": "preserve (default: keep worksets) | discard", "worksets?": "all (default) | none (open closed)",
                        "audit?": "default false"}),
        "model_close": ("Close a model that Claude opened (model_open, model_new, batch_read), without saving. Not the active model "
                        "(Revit does not allow it) and never a model the user opened. A model with unsaved changes is closed only with "
                        "discard_changes: true and edit permission (the changes are lost). In split mode use revit_edit for discard.",
                        {"document_id": "from list_documents", "discard_changes?": "default false; true closes a modified model and drops its changes (needs edit permission)"}),
        "model_new": ("Create a new project from a template. activate: true (default) saves it once as a scratch file under "
                      "%TEMP%\\RevitMcpScratch so Revit can make it active. The scratch file remains there after model_close.",
                      {"template?": "full .rte path; default Revit's default project template", "activate?": "default true"}),
        "batch_read": ("Run one read action over several model files: each is opened in the background (workshared files detached), read, "
                       "and closed without saving. Per file: ok, seconds, the action's result or the error. Stops at max_seconds (at most 3600) "
                       "or, after the current file, when the call is cancelled (cancelled: true); continue with resume_after.",
                       {"action?": "a read action, e.g. count_by_category, takeoff, model_health, list_warnings, check_names",
                        "params?": "that action's parameters (units given on batch_read itself apply to an action that names none)",
                        "actions?": "instead of action: list of {action, params} run on each file while it is open (at most 20)", "folder?": "full folder path", "paths?": "full .rvt paths",
                        "pattern?": "default *.rvt", "recursive?": "default false", "max_files?": "default 20, at most 200",
                        "max_seconds?": "default 600", "resume_after?": "resumeAfter from the previous call"}),
    },
    "Worksharing": {
        "worksharing_status": ("Workshared model: central path (server or Autodesk Docs), user, elements and worksets you hold; for given ids their "
                               "checkout status, owner, creator, last changed by, workset and whether they are current with central.",
                               {"ids?": IDS}),
    },
    "Spaces, analysis and connections": {
        "list_spaces": ("Rooms, areas or MEP spaces: number, name, level, area, perimeter, volume; unplaced and not-enclosed ones; totals by level.",
                        {**LINK, "kind?": "rooms (default) | areas | spaces", "level?": "", "limit?": "default 500"}),
        "analytical_model": ("Analytical members and panels: role, section, material, end points, releases, associated physical element; "
                             "boundary conditions by type.", {**LINK, "limit?": "default 500"}),
        "list_loads": ("Load cases, load combinations (factors, usages), load natures and usages, and point / line / area loads with their "
                       "values (kN, kN/m, kN/m2), as entered.",
                       {**LINK, "limit?": "default 500"}),
        "rebar_constraints": ("Rebar handles and their constraints: each handle's current and preferred constraint (host face, cover or "
                              "other rebar; face; distance), and with candidates: true the constraints Revit offers on the host.",
                              {"ids": "rebar ids (up to 50)", "candidates?": "default false"}),
        "analytical_links": ("Analytical nodes (id, point, connected analytical elements), analytical links (type, start and end node) and "
                             "link types with their fixity (tx, ty, tz, rx, ry, rz).", {"limit?": "default 500"}),
        "steel_connections": ("Structural (steel) connections: type, connected members, approval, code checking status; the connection "
                              "types and approval types loaded in the model.",
                              {**LINK, "limit?": "default 500"}),
        "paths_of_travel": ("Paths of travel (egress routes) in plan views: start, end, waypoints and length as Revit calculates them, longest first.",
                            {"view?": VIEW, "limit?": "default 200"}),
        "coordination_models": ("Revit 2027: linked Navisworks coordination models (NWC / NWD): file, path type, version, size, ACC ids, "
                                "instances, categories, and with view the visibility / transparency / colour overrides in that view.",
                                {"view?": VIEW}),
    },
    "Model QA and session": {
        "performance_adviser": ("Run Revit's Performance Adviser rules (Manage > Performance Adviser) on the model: per rule its description and "
                                "findings with the elements involved.", {"rule_contains?": "only rules whose name contains this", "run?": "default true; false lists the rules",
                                                                         "limit?": "elements per rule, default 50", "max_seconds?": "default 60, at most 600"}),
        "pick": ("Ask the user to pick in Revit while you wait: one element, several (they press Finish) or a point (in a view with a work plane). "
                 "Esc cancels (picked: false). Active model only; nothing is changed. Revit accepts no other request until the user "
                 "picks or presses Esc, so tell the user first.",
                 {"kind?": "element (default) | elements | point", "prompt?": "text shown in Revit's status bar", "category?": "only these categories can be picked"}),
        "watch_start": ("Start listing what changes in this model (added, modified, deleted elements, by anyone). Recording stops by itself "
                        "after 'minutes' or at 20,000 changes; reading the last changes of an ended watch removes it.",
                        {"category?": "only these categories; default all", "minutes?": "default 120, at most 1440"}),
        "watch_changes": ("What changed since watch_start (or since the last read): ids, kind of change, category, counts.",
                          {"clear?": "default true: start a new list after reading", "limit?": "default 500"}),
        "watch_stop": ("Stop watching this model.", {}),
        "preview_show": ("Draw temporary lines and boxes in this model's plan, section and 3D views (DirectContext3D) to show where something would go "
                         "before an edit. Not part of the model; gone with preview_clear or when Revit closes.",
                         {"lines?": "list of [" + XYZ + ", " + XYZ + "]", "boxes?": "list of [min " + XYZ + ", max " + XYZ + "]", "color?": "default #FF6600"}),
        "preview_clear": ("Remove previews.", {"preview?": "one preview id; default all"}),
    },
    "Architecture": {
        "section_properties": ("Structural section shape, dimensions and properties (area, inertia, moduli, nominal weight) of framing and "
                               "column types from their Section Shape data. Reads only.",
                               {"types?": "type names or ids", "category?": "default structural framing + structural columns",
                                "used_only?": "only types placed in the model, default false", "limit?": "default 300"}),
        "type_layers": ("Layers of wall, floor, roof or ceiling types: function, material, thickness, core, variable layer, total thickness "
                        "(walls exterior to interior, others top to bottom).",
                        {"types?": "type names or ids", "kind?": "wall (default) | floor | roof | ceiling: every type of that kind", "limit?": "default 200"}),
        "room_finishes": ("Per room: the finish parameters (floor, wall, ceiling, base), department, occupancy, and the areas measured from the room's "
                          "own geometry at the finish faces: floor, ceiling, gross wall area per bounding element (category, type, in a link or not), "
                          "the doors and windows in its walls with their sizes, and the net wall area. Nothing is chosen or priced.",
                          {"ids?": "room ids", "level?": "only rooms on this level", "limit?": "default 500"}),
        "arch_qa": ("Architectural QA: rooms unplaced, not enclosed, without name or number, with a duplicate number or not tagged; doors and "
                    "windows without a mark, with a duplicate mark, not tagged, without a host; doors with a room on neither side.",
                    {"level?": "only this level", "limit?": "items listed per problem, default 50"}),
    },
    "Meta": {
        "family_inspect": ("Look inside a loaded family (opened in memory, never saved): its placement and hosting (host, work-plane-based, "
                           "always vertical, cut with voids when loaded), parameters (instance / type, formula), solids with "
                           "their material and the parameter it is linked to, nested families.", {"family": "family name"}),
        "describe_api": ("Developer aid: public members of a Revit API type as loaded in this Revit.",
                         {"type_name": "e.g. Autodesk.Revit.DB.Wall, or a short name", "contains?": "member name filter", "limit?": "default 300"}),
        "get_edit_permission": ("Whether editing is currently allowed in this Revit session, and how to allow it.", {}),
        "get_operation_status": ("Look up an edit receipt without waiting for the Revit UI. Inspect result for the transaction outcome. "
                                 "Without operation_id: the writes this MCP server dispatched, newest first, with their outcome. "
                                 "Use that after an edit call timed out or was cancelled, before sending the edit again.",
                                 {"operation_id?": "the edit operation ID; omit to list recent writes",
                                  "pid?": "Revit process ID from the receipt or transport error"}),
        "list_actions": ("What the installed add-in supports (names only). Use 'help' for descriptions.", {}),
        "cancel": ("Stop a batch_read that is running in Revit (after the file it is reading). The server sends this itself when a "
                   "batch_read call is cancelled or times out; edits are never interrupted, other reads finish on their own.",
                   {"of?": "what is being cancelled, for the audit log"}),
    },
}

# computed in the MCP server; they never reach the add-in under these names
LOCAL_ACTIONS: Group = {
    "help": ("Without topic: every action and edit operation by group with its summary. With topic: what it does and "
             "every parameter.",
             {"topic?": "an action or edit operation name, a list of names, a group title such as 'Quantities', 'edit' "
                        "(all edit operations) or 'all' (the whole catalogue with every parameter; large)"}),
    "qs_report": ("Write a QS workbook (.xlsx) on this computer: summary, concrete by grade and level, elements by type, steel tonnage, "
                  "rebar, formwork, QA (material problems, unjoined overlaps), notes. Reads only; writes the file.",
                  {"path": "full path of the .xlsx to write", "overwrite?": "default false", "level?": "only this level",
                   "category?": CATEGORIES, "check_overlaps?": "default true (time-limited auto-join check)",
                   "family_contains?": STEEL_WORDS, "density?": "steel kg/m3, default 7850",
                   "view?": VIEW, "document_id?": "documentId to require", "concrete_materials?": "exact additional names to classify as concrete"}),
    "mep_report": ("Write an MEP quantities workbook (.xlsx) on this computer: run lengths (ducts, pipes, trays, conduits, flex) by system, "
                   "size, type and level with duct surface area, fittings / accessories / terminals / equipment / fixtures by type, insulation "
                   "totals and the elements without, panels and circuits, notes; totals are Excel formulas. Reads only; writes the file.",
                   {"path": "full path of the .xlsx to write", "overwrite?": "default false", "level?": "only this level", "view?": VIEW,
                    "category?": "one MEP category or a list; default all runs", "link?": "read a loaded link instead (from list_links)", "insulation?": "default true",
                    "electrical?": "default true", "document_id?": "documentId to require"}),
    "room_report": ("Write a room data and finishes workbook (.xlsx) on this computer: rooms (number, name, level, area, perimeter, height, "
                    "department, occupancy), finishes with the areas measured from each room (floor, ceiling, gross / net wall), totals per "
                    "finish, wall faces by type, doors and windows per room, architectural QA, notes; totals are Excel formulas. Reads only; writes the file.",
                    {"path": "full path of the .xlsx to write", "overwrite?": "default false", "level?": "only this level",
                     "qa?": "default true (arch_qa sheet)", "limit?": "rooms, default 2000", "document_id?": "documentId to require"}),
    "bbs_report": ("Write a bar bending schedule workbook (.xlsx) on this computer from the model's reinforcement: BBS sheet (member, "
                   "mark, type, diameter, shape, number, length, A..J, total length, weight), summary by diameter and member. "
                   "A complete selection of up to 50,000 sets is required. Narrow larger selections by hosts, level or view.",
                   {"path": "full path of the .xlsx to write", "overwrite?": "default false", "hosts?": "only bars in these host ids",
                    "level?": "only bars whose host is on this level", "view?": "only bars visible in this view"}),
    "params_to_excel": ("Write element parameters to an .xlsx (one row per element, id first) to edit in Excel and send back with params_from_excel.",
                        {"path": "full path of the .xlsx", "params": "list of parameter names", "category?": CATEGORY, "ids?": IDS,
                         "type?": TYPE, "level?": LEVEL, "view?": "only elements visible in this view", "limit?": "default 5000",
                         "overwrite?": "default false", "after_id?": "nextAfterId from previous export", "document_id?": "documentId to require"}),
    "params_from_excel": ("CHANGES THE MODEL: write back the cells that differ from the model in a params_to_excel workbook "
                          "(one Undo step per 500 elements).", {"path": "the edited .xlsx", "dry_run?": "default false",
                          "document_id?": "required for legacy workbooks", "operation_id?": "stable prefix for edit batch receipts"}),
    "excel_template": ("Write an empty input workbook for excel_to_model (sheets Levels, Grids, Columns, Beams, Walls, Slabs, Footings).",
                       {"path": "full path of the .xlsx", "overwrite?": "default false"}),
    "excel_to_model": ("CHANGES THE MODEL: create levels, grids, columns, beams, walls, slabs and footings from an excel_template "
                       "workbook, in ONE edit batch.", {"path": "the filled .xlsx", "dry_run?": "default false",
                       "document_id?": "documentId from ping: refuse if another model is active",
                       "operation_id?": "request ID (generated when omitted)"}),
    "list_revit_sessions": ("Every running Revit with the add-in: pid, version, active model, whether it answers, which one is selected and which is the default. With several open, edits need select_revit first.", {}),
    "select_revit": ("Send all following calls to one Revit (e.g. 2027 while 2024 is also open).",
                     {"pid?": "process id from list_revit_sessions, or 'auto' (the only open Revit; with several, the default one for reads, and edits are refused)", "revit?": "version, e.g. '2027', when only one of it runs"}),
}

# --------------------------------------------------------------------------- edit operations (inside action 'edit')

EDIT_ACTION = (
    "Change the model or write files. The server captures the active document before editing. Pass document_id from an earlier ping to require that model. "
    "operation_id (generated when omitted) lets a retry after a lost reply return the first result instead of editing twice "
    "(reuse it only with the identical request), and get_operation_status reports it. "
    "If an edit call times out or is cancelled, the edit may still have been applied: call get_operation_status "
    "(no operation_id lists recent writes) before sending it again. "
    "If an edit call times out or is cancelled, the edit may still have been applied: call get_operation_status "
    "(no operation_id lists recent writes) before sending it again. "
    "Model edits run in one transaction. Dry runs list first-pass purge candidates and roll back simulated model changes. Saving and exporting run after commit "
    "and report their own outcomes in postCommit. "
    "Editing needs a ONE-TIME permission per Revit session: the first edit returns at once with permission 'not granted' "
    "and opens a Yes/No dialog in Revit (or the user presses Add-Ins > MCP Bridge > Allow Editing). Ask the user to click "
    "Yes, confirm with get_edit_permission, then send the edit again as a new request."
)

OFFSETS = {"base_offset?": "from the base level", "top_offset?": "from the top level"}
PLACED = {"type": TYPE, "level": LEVEL, "points": "list of " + XY, "rotation?": "degrees, counter-clockwise"}
SEGMENT = "{start: " + XYZ + ", end: " + XYZ + ", mid?: " + XYZ + " (a point on the arc: makes it curved)}"
DISPLACEMENT = {"dx?": "", "dy?": "", "dz?": ""}
EXPORT = {"folder": FOLDER, "name?": "file name without extension; default: the model name", "overwrite?": OVERWRITE}
SHEETS = "sheets by number or name with * wildcards, e.g. 'S-1*', '*', or a list; overrides views"
NAME_TEMPLATE = ("file name per view: {number} {name} {revision} {project_number} {model} {date}; "
                 "default '{number} - {name}' for sheets, '{name}' for views")
PLACEMENT = "origin (default: internal origin to internal origin) | centered | shared (shared coordinates)"

EDIT_GROUPS: dict[str, Group] = {
    "Levels and grids": {
        "level_create": ("Create a level, optionally with its plan view.",
                         {"elevation": "", "name?": "", "plan?": "none (default) | structural | floor | ceiling",
                          "if_exists?": "'skip' to accept an existing level of that name"}),
        "grid_create": ("Create one grid line: straight, or an arc through start, mid and end.", {"start": XY, "end": XY, "mid?": XY + " point on the arc", "name?": ""}),
        "grid_layout": ("Create an orthogonal grid: one line at every x position (named 1, 2, 3 ...) and one at every y position (A, B, C ...).",
                        {"x": "list of x positions", "y": "list of y positions", "x_names?": "one name per x", "y_names?": "one name per y",
                         "overhang?": "how far the lines run past the outer grids; default 2000 mm"}),
        "grid_extents": ("Stretch grids vertically so they show in the plans of every level (new grids already do); use it when a plan shows no grids.",
                         {"grids?": "grid names; default all grids", "bottom?": "bottom z; default 1 m below the lowest level",
                          "top?": "top z; default 1 m above the highest level"}),
    },
    "Structure": {
        "column_create": ("Place columns at points, from a base level up to a top level or by height; or slanted structural columns from base to top points.",
                          {"type": TYPE, "level": LEVEL, "points?": "list of " + XY + " (vertical columns)", "rotation?": "degrees, counter-clockwise",
                           "top_level?": "top level name (or give height)", "height?": "column height when no top_level",
                           **OFFSETS, "structural?": "default true; false = architectural column", "slanted?": "instead of points: list of {base: [x,y,z], top: [x,y,z]} slanted structural columns"}),
        "beam_create": ("Create beams (structural framing): straight, curved (mid) or sloped (a z per point). z defaults to the level elevation.",
                        {"type": TYPE, "level": "reference level", "beams": "list of " + SEGMENT, "z_offset?": "added to the level elevation when a point has no z",
                         "z_justification?": "top (default: top of beam at the level) | center | origin | bottom | family",
                         "y_justification?": "center (default: centred on the line) | left | origin | right | family"}),
        "wall_create": ("Create walls on a level (straight, or curved with mid), up to a top level or by height; a stacked wall type gives "
                        "stacked walls (their member walls are reported).",
                        {"type": "wall type name", "level": "base level", "walls": "list of {start: [x,y], end: [x,y], mid?: [x,y]}",
                         "top_level?": "(or give height)", "height?": "unconnected height", **OFFSETS,
                         "structural?": "default true", "flip?": "default false"}),
        "floor_create": ("Create a floor, structural slab or foundation slab from a closed boundary (the type decides which).",
                         {"type": "floor / foundation-slab type name", "level": LEVEL, "boundary": "list of " + XY + " corners, in order",
                          "holes?": "list of boundaries to cut out", "offset?": "height offset from the level", "structural?": "default true",
                          "slope_arrow?": "{start: " + XY + ", end: " + XY + "}: from the low side towards the high side",
                          "slope?": "with slope_arrow: percent (2 = 2 %)"}),
        "footing_create": ("Place isolated footings at points.", {**PLACED, "offset?": "height offset from the level"}),
        "wall_foundation_create": ("Add a strip (wall) foundation under walls.", {"type": "wall-foundation type name", "wall_ids": "list of wall ids"}),
        "pile_cap_create": ("Pile caps of a structural-foundation type at points (or caps with their own rotation / mark), and optionally the piles "
                            "under each cap at the offsets given in the cap's own x / y (turned with the cap). Pile top = cap bottom + embedment; "
                            "lengths, embedment and layout are the engineer's. Warns when a pile is outside the cap.",
                            {"type": "pile cap type (structural foundations)", "level": LEVEL, "points?": "list of " + XY + " (cap centres)",
                             "caps?": "list of {at: " + XY + ", rotation?: degrees, mark?}", "rotation?": "degrees for every cap, default 0",
                             "offset?": "cap height offset from the level", "pile_type?": "pile type: structural foundation (default) or structural column",
                             "pile_category?": "foundation (default) | column", "piles?": "list of [dx, dy] from the cap centre, in the cap's axes",
                             "pile_length?": "pile length (needed for column piles; for foundation piles sets the instance Length parameter)",
                             "pile_length_parameter?": "the pile family's length parameter name if not Length / Pile Length",
                             "embedment?": "pile top above the cap bottom, default 0"}),
        "column_attach": ("Attach column tops or bases to beams, floors, roofs, walls or other columns (Revit's Attach Top/Base), or remove it.",
                          {"ids?": IDS + " (columns, with target)", "target?": "the element to attach to", "pairs?": "list of [column id, target id] instead",
                           "end?": "top (default) | base", "cut?": "column (default: cut the column) | target | none",
                           "justification?": "minimum (default) | midpoint | maximum | tangent", "offset?": "attachment offset, default 0",
                           "remove?": "true: remove the attachment at that end (target optional); as in Revit, the column keeps its attached height"}),
        "wall_attach": ("Revit 2027: attach wall tops or bases to a floor, roof, ceiling or other target, or remove it (not in the Revit 2024 API). "
                        "Reports each wall's top / base before and after; warns when Revit attached it but the wall did not move (e.g. a top already above the target).",
                        {"ids": IDS + " (walls)", "target?": "the element to attach to (needed unless remove)", "end?": "top (default) | base",
                         "remove?": "true: remove attachments at that end (all, or only to target)"}),
        "truss_create": ("Trusses of a loaded truss type along lines on a level.",
                         {"type": "truss type", "level": LEVEL, "lines": "list of {start: " + XY + ", end: " + XY + "}",
                          "offset?": "height above the level", "height?": "truss height (instance), if the type allows"}),
        "marker_create": ("DirectShape elements: spheres or cubes at points (e.g. the clash list from link_clashes / find_overlaps), boxes by min / max "
                          "corners, or one triangle mesh (vertices + faces). Named, so replace:true swaps the previous set; delete removes them.",
                          {"points?": "list of " + XYZ + " or {point | where | at, label?} items", "boxes?": "list of {min: " + XYZ + ", max: " + XYZ + ", label?}",
                           "mesh?": "{vertices: [" + XYZ + "...], faces: [[i, j, k]...] (0-based), closed?: default true, label?}",
                           "name?": "set name, default 'MCP marker'", "shape?": "sphere (default) | cube, for points", "size?": "marker size, default 300 mm",
                           "level?": "z of [x, y] points (default z 0)", "category?": "default generic models", "comment?": "Comments value",
                           "replace?": "true: delete earlier shapes of the same name first"}),
        "adaptive_place": ("Place adaptive components (precast panels, girders, kerbs, railings ...) on your points: each instance gets "
                           "exactly as many points as the family has placement points, in placement order.",
                           {"type": "adaptive family type ('Family : Type' or name)", "category?": "limit the type search to one category",
                            "instances": "list of {points: [" + XYZ + " ...] (one per placement point, in order), comment?}",
                            "level?": "z of [x, y] points (default z 0)", "flip?": "true: flip every instance", "comment?": "Comments value"}),
        "directshape_create": ("Native elements with a category from geometry: a SAT / STEP / STL / OBJ / 3DM / SKP file (Revit's ShapeImporter) "
                               "or a triangle mesh; with type_name it becomes a DirectShape type placed at points (several instances share it), "
                               "or place an existing DirectShape type with type.",
                               {"category": CATEGORY, "name": "element name (also the set name)",
                                "source?": "full path of a .sat, .step / .stp / .stpz, .stl, .obj, .3dm or .skp file",
                                "mesh?": "{vertices: [" + XYZ + "...], faces: [[i, j, k]...] (0-based), closed?: default true}",
                                "type?": "an existing DirectShape type (name or id) to place",
                                "type_name?": "make a DirectShape type of this name from source / mesh and place it",
                                "family_name?": "family name shown for the new type", "source_units?": "unitless SAT files: mm | cm | m | ft | in",
                                "scale?": "factor on the file's geometry as Revit reads it (Revit 2024 and 2027 read a test STL's units as cm: give 0.1 for a file in mm); check firstBox",
                                "points?": "list of " + XYZ + " insertion points (default [0, 0, 0]; several need a type)",
                                "rotation?": "degrees about Z for every instance", "level?": "z of [x, y] points", "comment?": "Comments value"}),
        "family_place": ("Place any loadable family (generic model, equipment, furniture ...) at points: level-based on the level; wall-based "
                         "families in a host wall (offset = height above the level); face-based families on the host's face.",
                         {"category": CATEGORY, **PLACED, "offset?": "height above the level", "host?": "host element id (needed for hosted families)",
                          "side?": "face-based: exterior (default) | interior for walls, top (default) | bottom for floors / roofs"}),
    },
    "Modify": {
        "set_parameters": ("Set parameter values on elements (or on their types). Lengths in request units, areas m2, volumes m3, "
                           "angles degrees, yes/no as true/false; text such as '300 mm' is parsed by Revit; levels, materials, phases and types by name or id.",
                           {"ids?": IDS, "unique_ids?": "element UniqueIds instead of ids",
                            "values": "{parameter selector: value, ...}; prefer bip:/guid:/id: keys from get_element",
                            "target?": "instance (default) | type", "expected?": "compare current values for these keys before writing"}),
        "change_type": ("Give elements another type.", {"ids": IDS, "type": TYPE, "category?": "default: the category of the first element"}),
        "move": ("Displace elements.", {"ids": IDS, **DISPLACEMENT}),
        "copy": ("Copy elements with a displacement; count > 1 makes a linear array. Returns the new ids.",
                 {"ids": IDS, **DISPLACEMENT, "count?": "default 1"}),
        "rotate": ("Rotate elements (or rotated copies of them) about a vertical axis through a point.",
                   {"ids": IDS, "center": XY, "angle": "degrees, counter-clockwise", "copy?": "default false; true rotates copies and keeps the originals"}),
        "mirror": ("Mirror elements about a vertical plane: through two points, or along a grid, reference plane or straight line.",
                   {"ids": IDS, "axis?": "grid name, reference plane name, or the id of a grid / plane / line", "axis_start?": XY + " (with axis_end, instead of axis)",
                    "axis_end?": XY, "copy?": "default true (keep the originals)"}),
        "offset": ("Offset line-based elements (walls, beams, pipes, ducts, model / detail lines) sideways by a distance, as copies or moving them. "
                   "Curved model and detail lines get a true concentric offset.",
                   {"ids": IDS, "distance": "mm", "side?": "left | right of the element's drawn direction", "toward?": XY + " a point on the side to go to (instead of side)",
                    "copy?": "default true"}),
        "trim_extend": ("Trim or extend straight line-based elements: corner (two elements to their meeting point, like Trim/Extend to Corner), "
                        "or to a boundary (one or many elements to a grid, reference plane or element, like Trim/Extend Single / Multiple).",
                        {"ids": IDS, "mode?": "to (default) | corner", "boundary?": "mode to: grid name, reference plane name, or element id",
                         "keep?": "list of " + XY + ": for an element the boundary crosses, a point on the part to keep (one point for all, or one per id); "
                                  "default the longer part"}),
        "split": ("Split straight line-based elements (walls, beams, braces, pipes, ducts, lines) into pieces, optionally with a gap "
                  "(Split Element / Split with Gap). Pipes and ducts without a gap use Revit's own break; a wall's doors and windows stay on the piece they stand in.",
                  {"ids": IDS, "points?": "list of " + XY + " where to split (projected onto each element)", "at?": "list of distances from the start, mm",
                   "parts?": "split into this many equal pieces", "gap?": "mm, default 0"}),
        "scale": ("Scale lines and line-based elements in plan about a centre point (Revit's Scale for lines and walls); heights and type sizes are unchanged.",
                  {"ids": IDS, "factor": "e.g. 2 or 0.5", "center": XY}),
        "paint": ("Paint element faces with a material (or remove paint): all faces, top, bottom, sides, or the face nearest a point.",
                  {"ids": IDS, "material?": "material name (not with remove)", "faces?": "all (default) | top | bottom | sides",
                   "near?": XYZ + " only the face nearest this point", "remove?": "default false"}),
        "cut_geometry": ("Cut elements with another element (Cut Geometry), or remove the cut: a family's void cuts elements that can be cut with voids, "
                         "otherwise a solid-solid cut (e.g. an in-place or generic model cutting a wall or floor).",
                         {"cutter": "element id that cuts", "ids": IDS + " (the elements to cut)", "uncut?": "default false"}),
        "copy_to_levels": ("Copy model elements to other levels, re-hosted on those levels with their original offsets (Paste Aligned to Selected Levels).",
                           {"ids": IDS, "levels": "list of level names", "from_level?": "the source level; default the first element's level"}),
        "copy_to_views": ("Copy view-specific elements (text, tags, dimensions, detail lines and components, regions) into other views at the same place "
                          "(Paste Aligned to Selected Views).", {"ids": IDS, "views": "list of view names or ids"}),
        "wall_join_type": ("Set how walls meet at joined ends: butt, miter or square off.",
                           {"ids": IDS + " (walls)", "join": "butt | miter | square_off", "end?": "start | end | both (default)"}),
        "delete": ("Delete elements (and whatever depends on them).", {"ids": IDS}),
        "pin": ("Pin or unpin elements.", {"ids": IDS, "pinned?": "default true"}),
        "rename": ("Rename a level, grid, view, sheet, type or other named element.", {"id": "element id", "name": ""}),
        "join": ("Join geometry of element pairs (e.g. slab with column).", {"pairs": "list of [id, id]"}),
        "unjoin": ("Unjoin geometry of element pairs.", {"pairs": "list of [id, id]"}),
        "switch_join_order": ("Swap which element of a joined pair cuts the other (changes which one keeps the shared volume).",
                              {"pairs": "list of [id, id]"}),
        "types_create": ("Create many types from one base type, e.g. a whole column or beam schedule, setting their parameters.",
                         {"base_type": TYPE, "types": "list of {name, values?: {\"Parameter name\": value}}", "category?": CATEGORY,
                          "if_exists?": "fail (default) | skip | update (sets the values on the existing type)"}),
        "join_overlaps": ("Join measured unjoined intersections in scope using the specified cut priority. Coincidence, "
                          "containment, and unmeasured pairs are left for review. See resolvedByRevit for detach resolutions. When Revit refuses a join at commit "
                          "(can't cut joined element), the batch is run again without those elements and they are listed in skippedCutConflict.",
                          {"priority?": "category order, default foundations, columns, walls, beams, floors", "category?": "default: the same five",
                           "level?": "only elements on this level", "view?": "only elements visible in this view",
                           "include_steel?": "default false", "family_contains?": STEEL_WORDS,
                           "max_pairs?": "per batch, default 1000", "max_seconds?": "time budget, default 40",
                           "resume_after?": "resumeAfter cursor from the previous call"}),
        "type_duplicate": ("Duplicate a type under a new name and optionally set its parameters (e.g. a 300x700 beam from a 300x600 one).",
                           {"type": TYPE, "new_name": "", "category?": CATEGORY, "values?": "{\"Parameter name\": value, ...}"}),
        "family_load": ("Load a family file (.rfa) into the model; returns its types.", {"path": "full path of the .rfa"}),
        "flip": ("Flip family instances (facing, hand or work plane) or walls (orientation), as the family allows; others are listed as skipped.",
                 {"ids": IDS, "what": "facing | hand | work_plane | wall"}),
        "end_join": ("Allow or disallow joins at the start / end of walls and structural framing; framing can also get an end extension "
                     "(the length you give, beyond that end).",
                     {"ids": IDS, "end": "start | end | both", "allow?": "true / false", "extension?": "framing: length beyond the end (request units)"}),
        "family_place_hosted": ("Place face-based or work-plane-based families (other kinds are refused: use family_place): on a face of a host element (the face nearest each point, "
                                "or the top / bottom / side faces) or on a level / named reference plane.",
                                {"type": TYPE, "category": CATEGORY, "points": "list of " + XYZ + " (projected onto the face / plane)",
                                 "host?": "element id whose face carries them", "face?": "nearest (default) | top | bottom | side",
                                 "work_plane?": "level name or named reference plane (instead of host)",
                                 "direction?": XYZ + " the family's reference direction; default x"}),
    },
    "Groups and assemblies": {
        "group_create": ("Make a model or detail group from elements.", {"ids": IDS, "name?": "group type name; default Revit's"}),
        "group_place": ("Place instances of a model group type at points.", {"group": "group type name or id (list_groups)", "points": "list of " + XYZ}),
        "ungroup": ("Ungroup group instances (the members stay; the group type stays until purged).", {"ids": "group instance ids"}),
        "assembly_create": ("Make an assembly from elements. The name is applied right after the commit (Revit creates the assembly type then), "
                            "so a dry run does not show it; make its views with assembly_views in a later edit.",
                            {"ids": IDS, "name?": "assembly type name; default Revit's", "naming_category?": "default the first element's category"}),
        "assembly_views": ("Create assembly views of an existing assembly: 3D, elevations / detail sections, parts list, material take-off, "
                           "and optionally an assembly sheet. The assembly must exist before the batch (create it in an earlier edit).",
                           {"assembly": "assembly name or instance id (list_assemblies)",
                            "views": "list of 3d | top | bottom | left | right | front | back | DetailSectionA | DetailSectionB | "
                                     "HorizontalDetail | parts_list | material_takeoff",
                            "sheet_title_block?": "title-block type: also create an assembly sheet"}),
    },
    "Views, sheets and annotation": {
        "view_plan_create": ("Create a plan view of a level.", {"level": LEVEL, "kind?": "structural (default) | floor | ceiling", "name?": ""}),
        "view_3d_create": ("Create an isometric 3D view.", {"name?": ""}),
        "section_create": ("Create a section view along a line, along a straight grid, or through an element. It looks to the left of start -> end.",
                           {"start?": XY, "end?": XY, "grid?": "grid name (instead of start/end)", "element?": "element id (instead of start/end)",
                            "name?": "", "flip?": "look the other way", "depth?": "far clip depth behind the cut line; default 1000 mm",
                            "bottom?": "z; default 1 m below the lowest level", "top?": "z; default 1 m above the highest level",
                            "extend?": "extra width beyond each end; default 500 mm", "scale?": "e.g. 50"}),
        "elevation_create": ("Create elevation views from one marker placed in a plan view.",
                             {"point": XY + " position of the marker", "plan?": "plan view name; default: the active view",
                              "directions?": "list of north | east | south | west; default all four", "name?": "prefix; views are named '<prefix> - North' ...",
                              "scale?": "default 100"}),
        "tag_elements": ("Tag elements in a plan, section or elevation with their category's loaded tag; already tagged ones are skipped. "
                         "Rooms, areas and spaces get room / area / space tags at their point (plan views; areas in their area plan).",
                         {"category?": "one or a list (or give ids)", "ids?": IDS, "view?": VIEW, "tag_type?": "a specific tag type",
                          "leader?": "default false", "orientation?": "horizontal (default) | vertical", "skip_tagged?": "default true",
                          "mode?": "category (default) | multi_category | material (without tag_type)"}),
        "dimension_create": ("Dimension between references you name, in any plan, section, elevation or drafting view: grids, levels, reference planes, "
                             "lines, or element faces. Aligned (square to the first named reference), horizontal, vertical or at an angle; "
                             "two references make one dimension, more make a chain.",
                             {"references": "list (2+) of {grid: name} | {level: name} | {plane: name} | {line: id} | "
                                            "{element: id, near?: " + XY + " (the face nearest it), face?: min | max | both (default both: the element's two outer faces)}",
                              "style?": "aligned (default) | horizontal | vertical | angle", "angle?": "degrees, with style angle",
                              "at?": XY + " a point the dimension line passes through; default the view's centre", "view?": VIEW,
                              "type?": "dimension type name", "equal?": "true sets EQ on a chain"}),
        "dimension_set": ("Change placed dimensions: text override, prefix, suffix, text above / below (the whole dimension or chosen segments), "
                          "EQ, lock, leader, type, text position, or move the line.",
                          {"ids": IDS + " (dimensions)", "value_override?": "text shown instead of the value; \"\" clears", "prefix?": "", "suffix?": "",
                           "above?": "", "below?": "", "segments?": "list of {index (1-based), value_override?, prefix?, suffix?, above?, below?, locked?, reset_text_position?}",
                           "equal?": "bool (chains)", "locked?": "bool", "leader?": "bool", "type?": "dimension type name",
                           "reset_text_position?": "bool", "dx?": "mm", "dy?": "mm", "dz?": "mm"}),
        "dimension_type_set": ("Change a dimension type, or make a new one from another: text font, size, bold / italic / underline, width factor, colour, "
                               "line weight, prefix / suffix, units and decimals.",
                               {"name": "the type to change, or the new type's name with from", "from?": "type to copy; makes a new type",
                                "font?": "", "size?": "text height on paper, mm", "bold?": "", "italic?": "", "underline?": "", "width_factor?": "",
                                "color?": "[r,g,b] or #rrggbb", "line_weight?": "1-16", "prefix?": "", "suffix?": "", "unit?": "mm | cm | m", "decimals?": "0-6"}),
        "symbol_place": ("Place generic annotation symbols (or other view-based annotation families) at points in a 2D view or sheet.",
                         {"type": "symbol type (Family : Type or name)", "points": "list of " + XY, "view?": VIEW, "rotation?": "degrees"}),
        "dimension_grids": ("Chain dimensions across each set of parallel straight grids in a plan view.",
                            {"view?": VIEW, "grids?": "only these grid names", "offset?": "distance in from the grid start ends, default 1500 mm"}),
        "view_activate": ("Make a view the active one (after the batch).", {"view": "view name or id"}),
        "sheet_create": ("Create a sheet.", {"number?": "", "name?": "", "title_block?": "title-block type; default: the first one; 'none' for an empty sheet"}),
        "viewport_place": ("Place a view, legend or schedule on a sheet.", {"sheet": "sheet number, name or id", "view": "view name or id",
                                                        "position?": XY + " on the sheet; default: the centre"}),
        "schedule_create": ("Create a schedule of a category with the fields you name, or from a preset (doors, windows, rooms, room "
                            "finishes: the usual fields, those the category lacks skipped and listed), sorted by a field.",
                            {"category?": CATEGORY + " (not with preset)", "fields?": "list of field names as in Revit's schedule dialog (e.g. Type, Level, Volume, Count)",
                             "preset?": "doors | windows | rooms | room_finishes", "sort_by?": "a field of the schedule (presets sort by Mark / Number)", "name?": ""}),
        "text_note_create": ("Place a text note in a view, with width (wrapping), alignment, rotation, leaders and formatting.",
                             {"position": XY, "text": "line breaks as \\r", "view?": VIEW, "type?": "text type name", "width?": "mm on paper (wraps the text)",
                              "rotation?": "degrees", "align?": "left | center | right", "valign?": "top | middle | bottom", "keep_readable?": "bool",
                              "leaders?": "list of {end: " + XY + ", elbow?: " + XY + ", side?: left | right, arc?: bool}",
                              "bold?": "", "italic?": "", "underline?": "", "all_caps?": "", "superscript?": "", "subscript?": "",
                              "list?": "none | bullet | numbers | lower_letters | upper_letters",
                              "range?": "apply the formatting only to this piece of the text", "all_matches?": "default true (every occurrence of range)"}),
        "text_note_set": ("Change text notes: text, append a line, type, width, alignment, position, move, rotate, leaders (add / remove), formatting "
                          "of the whole note or part of it.",
                          {"ids": IDS + " (text notes)", "text?": "", "append?": "a new line at the end", "type?": "", "width?": "mm on paper",
                           "align?": "", "valign?": "", "keep_readable?": "", "position?": XY, "dx?": "mm", "dy?": "mm", "rotate?": "degrees",
                           "leaders?": "as text_note_create", "remove_leaders?": "bool", "bold?": "", "italic?": "", "underline?": "", "all_caps?": "",
                           "superscript?": "", "subscript?": "", "list?": "", "range?": "", "all_matches?": ""}),
        "text_find_replace": ("Find and replace text in text notes (whole model, some views, or sheets and the views on them); formatting of the rest is kept.",
                              {"find": "", "replace": "\"\" deletes", "view?": "one view or sheet", "views?": "list of view or sheet names / ids; default the whole model",
                               "match_case?": "default false", "whole_word?": "default false"}),
        "text_type_set": ("Change a text type, or make a new one from another: font, size, bold / italic / underline, width factor, colour, line weight, "
                          "background, border, tab size, leader arrowhead.",
                          {"name": "the type to change, or the new type's name with from", "from?": "type to copy; makes a new type",
                           "font?": "", "size?": "text height on paper, mm", "bold?": "", "italic?": "", "underline?": "", "width_factor?": "",
                           "color?": "[r,g,b] or #rrggbb", "line_weight?": "1-16", "background?": "opaque | transparent", "border?": "bool",
                           "tab_size?": "mm", "arrowhead?": "arrowhead type name or none"}),
        "model_lines_create": ("Draw model lines in 3D.", {"lines": "list of " + SEGMENT}),
    },
    "Drafting and detailing": {
        "drafting_view_create": ("Create a drafting view (for details drawn with lines, regions and detail components).",
                                 {"name?": "", "scale?": "e.g. 10; default 20"}),
        "detail_lines_create": ("Draw detail lines in a view: lines, arcs or polylines, with a line style.",
                                {"lines": "list of {start: " + XY + ", end: " + XY + ", mid?: " + XY + " (makes an arc)} or {points: [" + XY +
                                          ", ...], closed?: bool} (a polyline); each may carry style: a line style name",
                                 "view?": VIEW, "line_style?": "line style for all lines (see list_detailing kind line_styles)"}),
        "region_create": ("Draw a filled region (hatch) or a masking region in a view.",
                          {"boundary?": "list of " + XY + " corners", "boundaries?": "outline first, then holes: list of corner lists",
                           "circle?": "{center: " + XY + ", radius}", "type?": "filled region type (see list_detailing); default the model's default",
                           "masking?": "default false: true makes a masking region", "line_style?": "boundary line style", "view?": VIEW}),
        "detail_component_place": ("Place detail components (detail item families) in a view: at points, repeated along lines at a spacing "
                                   "(like a repeating detail), or stretched along lines for line-based ones.",
                                   {"type": TYPE + " of a detail component", "points?": "list of " + XY + " (point-based)",
                                    "along?": "list of {start: " + XY + ", end: " + XY + ", spacing}: point-based, repeated along each line, turned to it, centred",
                                    "lines?": "list of {start: " + XY + ", end: " + XY + "} (line-based)", "rotation?": "degrees, point-based only",
                                    "view?": VIEW}),
        "detail_group_place": ("Place a loaded detail group at points. Revit places detail groups in the active view only.",
                               {"group": "detail group name (see list_detailing)", "points": "list of " + XY, "view?": VIEW + " (must be the active view)"}),
        "callout_create": ("Create a callout of a plan or section between two corner points.",
                           {"view": "parent view name or id", "min": XYZ + " one corner", "max": XYZ + " the opposite corner", "name?": "",
                            "scale?": "", "type?": "view type name; default the parent's plan type, or a detail type for sections"}),
        "view_duplicate": ("Duplicate a view: plain, with its detailing, or as dependent views (legends too).",
                           {"view": "view name or id", "mode?": "duplicate (default) | detailing | dependent", "count?": "default 1",
                            "names?": "one name per copy"}),
        "view_set": ("Change view settings: name, scale, detail level, discipline, crop region, view range (plans).",
                     {"view": "view name or id", "name?": "", "scale?": "", "detail_level?": "coarse | medium | fine",
                      "discipline?": "architectural | structural | mechanical | electrical | plumbing | coordination",
                      "scope_box?": "scope box name, or 'none'",
                      "crop?": "{min: " + XY + ", max: " + XY + "} in model coordinates; switches the crop on",
                      "crop_active?": "bool", "crop_visible?": "bool",
                      "view_range?": "{top?, cut?, bottom?, depth?}: offsets from each plane's level"}),
        "legend_create": ("Create an empty legend view. Revit can only do this by duplicating an existing legend (copy one in with views_copy_from "
                          "when the model has none).", {"name": "", "scale?": "", "from?": "legend to duplicate; default the first one"}),
        "repeating_detail_place": ("Place repeating details along lines. The API has no create method, so an existing placed repeating detail is "
                                   "copied (from this model, or another open model) and reshaped; detail_component_place with 'along' needs no sample.",
                                   {"lines": "list of {start: " + XY + ", end: " + XY + "}", "type?": "repeating detail type of the sample to copy",
                                    "model?": "another open model that holds the sample", "view?": VIEW}),
        "views_copy_from": ("Copy drafting views and legends (with their content) from another model open in this Revit, e.g. a standard "
                            "detail library. Same-name types keep this model's definition.",
                            {"model": "title of the other open model", "views?": "view names to copy", "name_contains?": "or: copy views whose name contains this",
                             "kind?": "all (default) | drafting | legend", "skip_existing?": "default true: skip views whose name exists here"}),
    },
    "Documentation": {
        "filter_create": ("Create a rule-based view filter (or update one).",
                          {"name": "", "categories": CATEGORY_LIST, "rules?": "list of {parameter, op?: equals | not_equals | contains | not_contains | "
                           "begins_with | ends_with | greater | greater_or_equal | less | less_or_equal | has_value | has_no_value, value}; "
                           "numbers in request units / m2 / m3", "match?": "all (default) | any", "if_exists?": "fail (default) | skip | update"}),
        "filter_apply": ("Add a filter (or a saved selection set) to views or view templates with graphic overrides, or hide what it selects.",
                         {"filter": "filter name", "views?": "view or view template names (default: 'view' or the active view)", "view?": VIEW,
                          "visible?": "default true; false hides what the filter selects", "remove?": "true removes the filter from the views", **OVERRIDES}),
        "color_by_parameter": ("Colour elements in a view by the values of a parameter: one filter per value with a solid colour fill; returns "
                               "the colour legend.",
                               {"categories": CATEGORY_LIST, "parameter": "parameter name, e.g. Type Mark, Structural Material, Comments",
                                "colors?": "{value: colour}: fixed colours for some values", "prefix?": "filter name prefix, default 'MCP - '",
                                "view?": VIEW}),
        "graphics_override": ("Override graphics for elements or categories in a view (colour, line weight, halftone, transparency, fill), "
                              "hide / unhide them, or reset the overrides. A view template's name works as the view: its category "
                              "overrides then apply to every view using it (templates take categories, not ids).",
                              {"ids?": IDS, "categories?": CATEGORY_LIST, "hide?": "true hides, false unhides", "reset?": "true clears overrides",
                               "view?": VIEW + ", or a view template name", **OVERRIDES}),
        "view_template_create": ("Create a view template from a view's settings.", {"view": "view name or id", "name": "template name"}),
        "view_template_apply": ("Apply a view template to views ('none' removes it): named views, and / or every view of some view types, "
                                "narrowed by level and name. Views the template does not fit are listed as refused.",
                                {"views?": "view names", "template": "view template name, or 'none'",
                                 "view_types?": "view type names as in Revit (e.g. Structural Plan, Floor Plan, Building Section, 3D View)",
                                 "view_type?": "one view type name", "level?": "only views of this level", "name_contains?": "only views whose name has this",
                                 "only_without_template?": "default false: true leaves views that already have a template"}),
        "view_template_set": ("Change a view template: its settings (as view_set), visual style, phase filter, categories hidden or shown, "
                              "and which properties it controls (the Include column of Revit's View Templates dialog). Views using it follow.",
                              {"template": "view template name or id", "name?": "new name", "scale?": "", "detail_level?": "coarse | medium | fine",
                               "discipline?": "architectural | structural | mechanical | electrical | plumbing | coordination",
                               "view_range?": "plan templates: {top?, cut?, bottom?, depth?} offsets from each plane's level",
                               "visual_style?": "wireframe | hidden_line | shaded | shaded_with_edges | consistent_colors | realistic | realistic_with_edges",
                               "phase_filter?": "phase filter name", "hide_categories?": CATEGORY_LIST, "show_categories?": CATEGORY_LIST,
                               "include?": "property names the template should control, e.g. View Scale, V/G Overrides Model, View Range (view_template_info lists them)",
                               "exclude?": "property names it should stop controlling (views set them themselves)",
                               "include_all?": "true: control every property", "exclude_all?": "true: control none (then include some)"}),
        "view_template_duplicate": ("Copy a view template under a new name (to make a variant of it).",
                                    {"template": "view template name or id", "name": "name of the copy"}),
        "view_template_default": ("Set the view template that new views of a view type get (Revit's 'View template applied to new views' "
                                  "on the view type), or 'none'. Views made in Revit and through this bridge (view_plan_create, "
                                  "section_create ...) then get it. Existing views are not changed: use view_template_apply. A template "
                                  "of another kind of view (a plan template for a section type) is refused and listed.",
                                  {"template": "view template name, or 'none'", "view_type?": "view type name, e.g. Structural Plan",
                                   "view_types?": "several view type names"}),
        "dimension_elements": ("Dimension elements in a plan: a chain through the outer faces of each element (and grids) along x, y or both, "
                               "placed beyond the elements.",
                               {"ids?": IDS, "categories?": CATEGORY_LIST + " (elements shown in the view)", "direction?": "x | y | both (default)",
                                "offset?": "distance of the dimension line beyond the elements; default 1500 mm",
                                "include_grids?": "default true", "view?": VIEW, "type?": "linear dimension type name; default Revit's",
                                "string_type?": "continuous | baseline | ordinate: uses (or makes, as '<type> - Ordinate') a copy of the type with that Dimension String Type"}),
        "spot_elevation": ("Spot elevations on the top face of elements (slabs, beams, footings ...).",
                           {"ids": IDS, "point?": XY + " where to place it (default the face centre)", "leader?": "default true", "view?": VIEW}),
        "revision_create": ("Create a revision, optionally added to sheets.",
                            {"description": "", "date?": "", "issued_by?": "", "issued_to?": "", "issued?": "bool", "sheets?": "sheet numbers"}),
        "revision_cloud_create": ("Draw a revision cloud in a view.",
                                  {"revision": "revision description, number or sequence", "boundary": "list of " + XY + " corners", "view?": VIEW}),
        "schedule_set": ("Change a schedule: filters, sorting / grouping (headers, footers, blank lines), itemize, grand total, title / headers, "
                         "and per field the heading, hidden, alignment, totals and number format. Filters and sort replace the existing ones.",
                         {"schedule": "schedule name or id",
                          "filters?": "list (max 8) of {field, op?: equals (default) | not_equals | greater | greater_or_equal | less | less_or_equal | "
                                      "contains | not_contains | begins_with | not_begins_with | ends_with | not_ends_with | has_value | has_no_value, "
                                      "value: number (lengths in request units, m2, m3, degrees) or text}; [] clears",
                          "sort?": "list of {field, order?: ascending | descending, header?, footer?, footer_count? (needs footer), blank_line?}; [] clears",
                          "itemize?": "bool", "grand_total?": "bool", "show_title?": "bool", "show_headers?": "bool",
                          "fields?": "{field name: {heading?, hidden?, align?: left | center | right, total?: bool, unit?: mm | cm | m | m2 | m3 | "
                                     "kg | deg ..., decimals?, style?: {bold?, italic?, underline?, color?: '#RRGGBB', background?: '#RRGGBB', "
                                     "font?, size?: points}}}",
                          "percentage?": "list of {of: field, by?: a sort / group field, heading?}: calculated percentage fields",
                          "split?": "number of parts (2 to 20), or list of part heights on the sheet; replaces any split",
                          "unsplit?": "true: join a split schedule back into one",
                          "calculated?": "not possible: Revit's API cannot set a calculated field's formula (refused with the reason)"}),
        "schedule_key_create": ("Create a key schedule of a category with the fields and keys (rows) given: each key's name and values. "
                                "Elements then take a key with schedule_key_assign.",
                                {"category": CATEGORY, "name?": "", "key_parameter?": "name of the key parameter elements get (default Revit's)",
                                 "fields?": "fields of the key schedule (e.g. Comments, a shared parameter)",
                                 "keys?": "list of {key: name, values?: {field: value}}: lengths in request units, areas m2, volumes m3"}),
        "schedule_key_assign": ("Give elements a key of a key schedule (their key parameter), or clear it with key: null.",
                                {"schedule": "key schedule name or id", "key": "key name, or null to clear", "ids": IDS}),
        "dimension_rotated": ("A linear dimension chain along any plan direction: through the outer faces of each element square to it, "
                              "and the grids across it, placed beyond the elements.",
                              {"ids": IDS, "angle": "direction measured along, degrees from x", "view?": VIEW,
                               "offset?": "distance of the dimension line beyond the elements; default 1500 mm", "include_grids?": "default true",
                               "type?": "linear dimension type name; default Revit's",
                                "string_type?": "continuous | baseline | ordinate: uses (or makes, as '<type> - Ordinate') a copy of the type with that Dimension String Type"}),
        "dimension_arc_length": ("Revit 2027: an arc length dimension along an arc model / detail line, an arc grid or a curved wall, between its "
                                 "ends (line or wall end faces) or the straight grids / reference planes / lines named in between "
                                 "(not in the Revit 2024 API).",
                                 {"arc": "id of the arc line, arc grid or curved wall", "between?": "two or more grid names, reference plane names or line ids crossing the arc",
                                  "offset?": "distance of the dimension arc outside the arc; default 1000 mm", "view?": VIEW + " (plan or drafting)"}),
        "dimension_angular": ("An angular dimension between two straight grids, reference planes or model / detail lines, centred on their intersection.",
                              {"between": "two grid names, reference plane names or line ids", "view?": VIEW + " (plan or drafting)",
                               "radius?": "arc radius; default 1000 mm", "type?": "angular dimension type; default the first one"}),
        "dimension_radial": ("Radius or diameter dimensions on arc grids, arc model / detail lines, or the curved face of walls / beams. Revit 2027 "
                             "only (the 2024 API cannot create them).",
                             {"ids": IDS, "diameter?": "default false (radius)", "view?": VIEW}),
        "spot_coordinate": ("Spot coordinates (N / E) on the top face of elements; the values follow the spot type's base (project or survey point). "
                            "Spot slopes cannot be created through the Revit API.",
                            {"ids": IDS, "point?": XY + " where to place it (default the face centre)", "leader?": "default true", "view?": VIEW}),
        "sheet_layout": ("Place several views, legends and schedules on one sheet, arranged in rows inside the sheet area.",
                         {"sheet": "sheet number or name", "views": "view, legend or schedule names, in reading order",
                          "columns?": "items per row; default about the square root of the count",
                          "area?": "{min: [x, y], max: [x, y]} paper mm from the sheet's lower-left corner (leave out the title strip)",
                          "margin?": "paper mm, default 20", "gap?": "paper mm between items, default 15"}),
    },
    "Reinforcement": {
        "rebar_column": ("Reinforce structural columns (vertical or slanted: bars along the column's axis) with the engineer's values: longitudinal bars on all faces (corners included) and closed "
                         "ties. No design and no defaults: counts, spacings, cover, lap and bend lengths are required; the operation only fits "
                         "them to the column's geometry and reports what it had to shorten.",
                         {"ids": IDS, "bar": "bar type name or diameter in mm (e.g. 20)", "tie": "tie bar type or diameter",
                          "bars_x": "bars on each face along the column's local x, corners included",
                          "bars_y": "bars on each face along local y, corners included",
                          "tie_spacing": "tie spacing", "cover": "to the tie's outer face",
                          "top": "lap (bars continue above) | bend (bent inward) | none (stop at cover) | auto (lap where a column is above, else bend)",
                          "bottom": "footing (stand on the footing mesh with feet) | none | auto (footing where a foundation is below)",
                          "lap_d": "lap length in bar diameters; required for top lap / auto",
                          "bend_leg": "length of the inward top bend; required for top bend / auto",
                          "footing_cover": "footing bottom cover; required for bottom footing / auto",
                          "foot_length": "length of the outward feet on the footing mesh; required for bottom footing / auto",
                          "end_zone?": "length of closer tie spacing at each end; leave out for uniform ties",
                          "end_spacing?": "tie spacing in the end zones; required with end_zone",
                          "starter_tie_spacing?": "ties inside the footing at this spacing; leave out for none"}),
        "rebar_beam": ("Reinforce beams with the engineer's values (straight beams, level or sloped: bars and stirrups follow the beam's axis; "
                       "level curved beams: arc bars concentric with the beam, stirrups square to it along the centreline, ends 'none'): bottom and top bars, ends anchored into the supports "
                       "(straight when the anchorage fits, else to the far face with the given 90 degree bend; lapped into the next span in "
                       "line), closed stirrups. No design and no defaults; anchorage that does not fit straight is reported for checking.",
                       {"ids": IDS, "bottom_bar": "bar type or diameter", "bottom_count": "number of bottom bars", "top_bar": "bar type or diameter",
                        "top_count": "number of top bars", "stirrup": "bar type or diameter", "stirrup_spacing": "stirrup spacing",
                        "cover": "to the stirrup's outer face",
                        "ends": "anchor (into the supports) | none (bars stop at cover inside the beam)",
                        "anchorage_d": "anchorage length in bar diameters; required for ends anchor",
                        "bend_leg": "90 degree bend length where the anchorage does not fit straight, and at corners; required for ends anchor",
                        "lap_d": "lap length in bar diameters; required for ends anchor or with stock_length",
                        "end_zone?": "length of closer stirrups at each end; leave out for uniform stirrups",
                        "end_spacing?": "stirrup spacing in the end zones; required with end_zone",
                        "stock_length?": "longest bar before a lap; leave out to model each bar line in one piece"}),
        "rebar_footing": ("Reinforce isolated footings (and pile caps) with the engineer's values: bottom mesh both ways, optional top mesh, "
                          "optional bottom bars turned up at the edges. No design and no defaults.",
                          {"ids": IDS, "bar": "bar type or diameter", "spacing": "bottom mesh spacing", "cover": "cover to the mesh",
                           "top?": "bool; add a top mesh", "top_bar?": "required with top", "top_spacing?": "required with top",
                           "end_bends?": "bool; bottom bars turned up at the edges (U bars)",
                           "bend_leg?": "turned-up leg length; leave out to turn up to under the top mesh or top cover",
                           "stock_length?": "longest bar before a lap; leave out to model each bar in one piece",
                           "lap_d?": "lap length in bar diameters; required with stock_length"}),
        "rebar_area": ("Area reinforcement in slabs with the engineer's values: one bar type at a spacing, both directions, in the given layers.",
                       {"ids": "slab ids", "bar": "bar type or diameter", "spacing": "bar spacing", "layers": "bottom | top | both",
                        "direction?": XY + " major direction; default x", "boundary?": "list of " + XY + " corners; default the slab outline"}),
    },
    "Reinforcement systems": {
        "path_reinforcement": ("Path reinforcement in a wall or slab with the engineer's values: bars perpendicular to a sketched path at a "
                               "spacing, of a length, optional alternating bars and hooks.",
                               {"host": "wall or slab id", "path": "open polyline: list of " + XY + " points (slab: at its top; wall: "
                                "projected on its plane, z default the wall base)", "bar": "bar type or diameter", "spacing": "bar spacing",
                                "length": "primary bar length", "face?": "slab: top | bottom; wall: exterior | interior",
                                "flip?": "bool: bars to the other side of the path", "start_hook?": "hook type or 'none'",
                                "end_hook?": "hook type or 'none'", "additional_offset?": "extra cover offset",
                                "alternating?": "{bar?, length, offset?}: alternating bars", "type?": "path reinforcement type"}),
        "fabric_area": ("Fabric (welded mesh) area over a slab or wall with a given sheet type: the whole host, or a boundary in a slab.",
                        {"host": "slab or wall id", "sheet_type": "fabric sheet type ('default' creates Revit's default type)",
                         "boundary?": "slab only: list of " + XY + " corners", "direction?": XY + " major direction",
                         "origin?": XY + " sheet layout origin (with boundary)", "location?": "top | bottom (slab), exterior | interior (wall)",
                         "cover_offset?": "additional cover", "lap_major?": "lap in the major direction (default: the sheet type's)",
                         "lap_minor?": "lap in the minor direction", "type?": "fabric area type"}),
        "fabric_sheet_place": ("Place one fabric sheet in a slab or wall at a point, rotated in the host plane.",
                               {"host": "slab or wall id", "sheet_type": "fabric sheet type", "point": XY + " sheet origin",
                                "rotation?": "degrees in the host plane", "location?": "top | bottom | exterior | interior",
                                "cover_offset?": "additional cover"}),
        "rebar_hooks": ("Hooks of the model's hook types on existing bar sets, with orientation and rotation. Checks the bar type and "
                        "shape allow the hook.",
                        {"ids": "rebar ids", "start?": "hook type or 'none'", "end?": "hook type or 'none'",
                         "start_orientation?": "left | right", "end_orientation?": "left | right",
                         "start_rotation?": "degrees", "end_rotation?": "degrees"}),
        "coupler_place": ("A coupler of a given type joining two bar ends end to end (or one bar end, as an end treatment).",
                          {"type": "coupler family type", "first": "{rebar: id, end: start | end}",
                           "second?": "{rebar: id, end: start | end}; leave out for a single bar end"}),
        "rebar_annotate": ("Multi-reference annotation (one dimension across the bars plus a tag) for bar sets in a section, plan or "
                           "elevation.",
                           {"ids": "rebar ids", "origin": XYZ + " a point on the dimension line ([x, y] takes z from the first bar)",
                            "view?": VIEW, "direction?": XYZ + " dimension line direction, default the view's right",
                            "tag_head?": XYZ + " tag position, default the origin", "leader?": "default true",
                            "type?": "annotation type (list_reinforcement_types)"}),
        "rebar_constraint_set": ("Constrain a rebar handle (an edge, start or end of a shape-driven bar) to a host face, the cover or another "
                                 "rebar at the distance given, as the preferred constraint; or remove the preferred constraint. "
                                 "rebar_constraints lists handles and candidates.",
                                 {"rebar": "rebar id", "handle": "handle name from rebar_constraints (e.g. Edge 0, StartOfBar)",
                                  "target?": "host_face | cover | other_rebar", "target_element?": "default the rebar's host; other_rebar: the other bar's id",
                                  "normal?": "[x, y, z] outward normal of the target face (picks among candidates; rebar_constraints shows it)",
                                  "face?": "top | bottom | side0 | side1 | end0 | end1 | tagged (Revit's face kind; floor edges are tagged)",
                                  "candidate?": "the candidate's index from rebar_constraints (candidates: true)",
                                  "distance?": "offset from the target", "remove?": "true: remove the preferred constraint"}),
    },
    "Reinforcement numbering and splices": {
        "rebar_numbering": ("Renumber a partition of a numbering schema: remove gaps, shift its numbers to start at a number, or change "
                            "one number. Move bars to another partition with set_parameters (bip:NUMBER_PARTITION_PARAM).",
                            {"action": "remove_gaps | shift | change", "schema?": "rebar (default) | fabric | coupler, or the schema name",
                             "partition?": "partition name; required when the schema has several", "first?": "with shift: the new first number",
                             "from?": "with change", "to?": "with change"}),
        "splice_type_create": ("Revit 2027: a rebar splice type with the engineer's lap (and stagger) in bar diameters.",
                               {"name": "", "lap_d": "lap length in bar diameters", "stagger_d?": "stagger length in bar diameters",
                                "shift?": "bar_plane | none"}),
        "rebar_splice": ("Revit 2027: splice bar sets with a splice type, by rules (no bar longer than max_length) or at a line in a view.",
                         {"ids": "rebar ids", "type": "splice type (list_reinforcement_types)", "position?": "end1 | middle (default) | end2",
                          "rules?": "{max_length, min_length?, run_out?: start | end}", "at?": "{start: " + XYZ + ", end: " + XYZ + ", view?}"}),
        "rebar_from_shape": ("A bar (or set) of a rebar shape by name in a host, fitted into the box you give: origin = the box corner, "
                             "x_vector / y_vector = its sides in the bar's plane (their lengths are the box size). Shape dimensions (A, B ...) "
                             "are set where Revit allows; a set by count or spacing along x_vector x y_vector.",
                             {"host": "host element id", "bar": "bar type", "shape": "rebar shape name (list_reinforcement_types rebarShapeList)",
                              "origin": XYZ, "x_vector": "[dx, dy, dz]", "y_vector": "[dx, dy, dz], square to x_vector",
                              "values?": "{A: length, B: length ...} shape dimensions to set", "count?": "bars in the set (2..500)",
                              "spacing?": "maximum spacing instead of count", "length?": "how far the set spreads (with count / spacing)", "mark?": ""}),
        "rebar_split": ("Revit 2027: split a rebar set into consecutive sets, cutting after the bar positions given (not in the Revit 2024 API).",
                        {"id": "rebar set id", "after": "bar positions 1..n-1: cut between bar k and k+1", "constrain?": "default true",
                         "splice_chain?": "split every set of the splice chain, default false"}),
        "reinforcement_to_bars": ("Turn area or path reinforcement into ordinary rebar sets (the system element goes, the bars stay, "
                                  "so marks, shapes and numbering can be edited per set).", {"ids": "area / path reinforcement ids"}),
        "bending_detail_place": ("Bending details of rebar sets (or bars of area / path systems) in a view: at one point per bar, or stacked "
                                 "from 'at' by 'step' down the view. A bending detail type is made when the model has none.",
                                 {"ids": "rebar ids", "view?": "view name or id; default the active view",
                                  "points?": "one [x, y] per bar: plans model x / y; sections and drafting views along the view's right / up from its origin; [x, y, z] as is",
                                  "at?": "first detail (instead of points)", "step?": "spacing down the view, default 600 mm", "rotation?": "degrees",
                                  "type?": "bending detail type name or id", "kind?": "Revit 2027: schematic (default) | realistic, when no type is given"}),
        "tag_edit": ("Move tag heads and set leaders of existing tags (rebar tags too): show / hide the leader, elbow, free end.",
                     {"ids": "tag ids", "head?": "new head point (view point, as bending_detail_place)", "dx?": "move the head along the view's right",
                      "dy?": "move the head along the view's up", "leader?": "true / false", "elbow?": "leader elbow point",
                      "end?": "free leader end point (sets the end condition to free)", "end_condition?": "attached | free",
                      "leader_start?": "Revit 2027: attached | free (where the leader leaves the tag head)",
                      "reset_to_reference?": "Revit 2027, room / space / area tags: true moves the tag back to its room's reference point"}),
        "tag_by_example": ("Revit 2027: tag elements like an existing tag (its type, orientation and offset) in the same view.",
                           {"example": "the example tag id", "ids": "elements to tag", "view?": "default the example's view",
                            "match_orientation?": "default true", "match_flip?": "default true", "match_rotation?": "default true"}),
        "rebar_from_curves": ("Bars along the engineer's own centrelines in any host (sloped, curved, irregular members): a planar bar becomes a "
                              "rebar set (fixed number or maximum spacing over a length along its plane normal when given); a non-planar bar "
                              "becomes free-form rebar.",
                              {"host": "host element id", "bar": "bar type", "style?": "standard (default) | stirrup_tie",
                               "bars": "list of {points: list of [x, y, z], closed?, normal?: [x, y, z] for a straight bar's set direction, count? or spacing?, length?}"}),
        "crank_type_create": ("Revit 2027: a rebar crank type with the engineer's crank ratio and length / offset multipliers (of the bar diameter).",
                              {"name": "", "ratio?": "", "length_multiplier?": "", "offset_multiplier?": "", "if_exists?": "fail (default) | update"}),
        "rebar_crank_set": ("Revit 2027: a crank of the type given at the start, end or both ends of bar sets, with the engineer's overrides; "
                            "without crank_type the cranks are removed. Reports what Revit computes.",
                            {"ids": IDS, "end?": "start (default) | end | both", "crank_type?": "crank type", "crank_ratio?": "",
                             "offset_length?": "", "straight_length?": "", "crank_length?": ""}),
        "numbering_schema_create": ("Revit 2027: a numbering schema: its name, the parameter it numbers into, the view filter that chooses "
                                    "its elements, and its priority.",
                                    {"name": "", "parameter": "numbering parameter name (the error lists those the filter's elements can take)", "filter": "view filter name (filter_create)",
                                     "priority?": "default 1", "category?": "default rebar"}),
    },
    "Modelling": {
        "slab_shape": ("Shape a slab by points: move an existing corner (within 'tolerance') or add a point, each by an offset from the slab top; "
                       "'reset' makes it flat again. Use floor_create with slope_arrow for a plane slope.",
                       {"id": "slab id", "points?": "list of {at: " + XY + ", offset: height change (+ up)}",
                        "tolerance?": "default 50 mm", "reset?": "bool"}),
        "beam_system_create": ("Create a beam system (joists at a fixed spacing) inside a boundary on a level.",
                               {"level": LEVEL, "type": TYPE + " of framing", "boundary": "list of " + XY + " corners",
                                "direction?": XY + " beam direction; default x", "spacing": "joist spacing (design input, no default)",
                                "justification?": "center (default) | beginning | end | directionline"}),
        "brace_create": ("Create braces (structural framing set as brace) between 3D points.",
                         {"type": TYPE + " of framing", "level": LEVEL + " (reference level)",
                          "braces": "list of {start: " + XYZ + ", end: " + XYZ + "}: points without z sit on the level"}),
    },
    "Parts, arrays and alignment": {
        "parts_create": ("Make parts of walls, floors, roofs and other layered elements (one part per layer).", {"ids": IDS}),
        "parts_divide": ("Divide parts (or the parts of elements given) along lines on a level (pour breaks, construction joints) and / or by "
                         "grids, levels and reference planes that cross them.",
                         {"ids": "parts, or elements made into parts", "lines?": "list of [" + XY + ", " + XY + "] dividing lines",
                          "level?": "level the lines are drawn on (with lines)", "datums?": "grid, level or reference plane ids"}),
        "parts_merge": ("Merge touching parts into one.", {"ids": "part ids (at least two)"}),
        "array_create": ("Array elements: linear (by a vector between neighbours, or to the last member) or radial (about a centre through an "
                         "angle), as a Revit array group (default) or as plain copies.",
                         {"ids": IDS, "kind": "linear | radial", "count": "number of members incl. the original (2 to 200)",
                          "vector?": "linear: " + XYZ + " offset to the second member (anchor second) or to the last (anchor last)",
                          "center?": "radial: " + XY + " centre", "angle?": "radial: degrees to the second or last member",
                          "anchor?": "second (default) | last", "group?": "default true (Revit array); false: separate copies", "view?": VIEW}),
        "reference_plane_create": ("Create a reference plane through a line (vertical by default).",
                                   {"start": XYZ, "end": XYZ, "cut?": XYZ + " a direction in the plane, default up (vertical plane)",
                                    "name?": "", "view?": VIEW}),
        "reference_planes_create": ("Create several reference planes: from lines, and / or parallel to a grid or reference plane at offsets "
                                    "(positive to the left of the datum's start -> end). Names must be unique in the model.",
                                    {"planes?": "list of {start: " + XYZ + ", end: " + XYZ + ", cut?: " + XYZ + ", name?}",
                                     "parallel_to?": "grid or reference plane name", "offsets?": "with parallel_to: list of distances, e.g. [1500, -1500]",
                                     "names?": "with parallel_to: one name per offset", "prefix?": "with parallel_to: names prefix1, prefix2 ...",
                                     "if_exists?": "fail (default) | skip: a plane name already in the model", "view?": VIEW}),
        "reference_plane_set": ("Change a reference plane: rename it, move it along its normal, set its ends, or flip it.",
                                {"plane": "reference plane name or id", "name?": "", "offset?": "distance to move it along its normal",
                                 "start?": XYZ + " new start (bubble) end", "end?": XYZ + " new free end", "flip?": "true flips it"}),
        "work_plane_set": ("Set a view's work plane to a reference plane, level or grid (for work-plane based families and model lines placed "
                           "in that view).",
                           {"plane": "reference plane, level or grid name (or id)", "view?": VIEW, "show?": "default false: true shows the work plane"}),
        "align_lock": ("Lock element faces to a grid or reference plane (Revit's Align padlock). The element's face parallel to the datum must lie "
                       "on it, or move: true moves the element onto it first.",
                       {"datum": "grid or reference plane id", "ids": IDS, "move?": "default false", "tolerance?": "default 1 mm", "view?": VIEW + " (plan or section)"}),
    },
    "From CAD": {
        "columns_from_cad": ("Model columns from the outlines on a CAD column layer (as cad_columns lists them): each outline gets the type of its size, "
                             "rotated to match; outlines with no type of their size are reported, not placed.",
                             {"id": CAD_ID, "layer": COLUMN_LAYER,
                          "include?": "concrete (default: plain rectangles and circles) | steel (H / I and other outlines) | all",
                          "types?": "{\"650x1300\": \"Type name\", ...}: type per outline size (width x depth as listed), checked before the automatic match",
                          "tolerance?": "size match tolerance; default 10 mm", "gap?": "curves closer than this belong to one column; default 25 mm",
                          "min_size?": "default 150 mm", "max_size?": "default 4000 mm",
                          "skip_existing?": "default true: skip outlines where a column already stands at the base", "level": LEVEL + " (base)", "top_level?": "top level", "height?": "height if no top_level",
                              "base_offset?": "", "top_offset?": "",
                              "create_types?": "base type (with b / h or Width / Depth type parameters): for every size with no type, duplicate it and set the size",
                              "type_name?": "name of created types with {b} and {h}; default the base name with its size replaced"}),
        "grids_from_cad": ("Model grids from the straight lines on a CAD grid layer: north-south lines numbered 1, 2, 3 ... west to east, "
                           "east-west lines lettered A, B, C ... south to north (CAD text is not readable, so give names when they differ).",
                           {"id": CAD_ID, "layer": "the grid layer, e.g. S-GRID", "min_length?": "default 3000 mm",
                            "x_names?": "names of the north-south lines, west to east", "y_names?": "names of the east-west lines, south to north",
                            "prefix?": "put before automatic names, e.g. 'N-'", "skip_existing?": "default true: skip lines on an existing grid"}),
        "beams_from_cad": ("Model beams from a CAD beam layer: two parallel edge lines a beam width apart (or two concentric arcs) give one beam "
                           "on their centre line, top at the level, typed by width; beams already modelled there are skipped.",
                           {"id": CAD_ID, "layer": "beam edge layer(s), e.g. 'S-BEAM' or 'S-BEAM, S-BEAM-HDLN'", "level": LEVEL,
                            "z_offset?": "top of beam above the level; default 0", "depth?": "prefer types of this depth",
                            "types?": "{\"300\": \"Type name\", ...}: type per width (mm)", "include?": "concrete (default) | steel",
                            "create_types?": "base framing type: missing widths are made from it (same depth)", "type_name?": "with {b} and {h}",
                            "min_width?": "default 150 mm", "max_width?": "default 1500 mm", "min_length?": "default 500 mm",
                            "tolerance?": "width match; default 10 mm", "skip_existing?": SKIP_EXISTING}),
        "walls_from_cad": ("Model walls from a CAD wall layer: two parallel face lines (or concentric arcs) give a wall on their centre line, "
                           "typed by thickness; walls already modelled there are skipped.",
                           {"id": CAD_ID, "layer": "wall layer(s)", "level": LEVEL + " (base)", "top_level?": "", "height?": "if no top_level",
                            "base_offset?": "", "top_offset?": "", "types?": "{\"250\": \"Wall type\", ...}: type per thickness (mm)",
                            "structural?": "default true", "min_width?": "default 100 mm", "max_width?": "default 1500 mm",
                            "min_length?": "default 500 mm", "tolerance?": "default 10 mm", "skip_existing?": SKIP_EXISTING}),
        "slabs_from_cad": ("Model slabs from closed outlines on a CAD layer (polylines, circles, or lines / arcs meeting end to end); outlines inside "
                           "a slab outline become its openings. Outlines where a slab of that level already stands are skipped.",
                           {"id": CAD_ID, "layer": "slab outline layer(s)", "level": LEVEL, "type": "floor / slab type",
                            "mode?": "closed (default): each closed outline is a slab | outer: the outer outline of everything on 'layer' "
                                     "(give the slab edge, beam and column layers together) is one slab per separate area",
                            "opening_layer?": "mode outer: closed outlines on this layer inside the slab become openings (e.g. CE-VOID)",
                            "opening_gap?": "mode outer: largest gap closed between the pieces of an opening outline; default 5 mm",
                            "cell?": "mode outer: grid size; default 25 mm",
                            "preview?": "mode outer: draw the outlines as model lines on the level instead of making slabs (to check them first)",
                            "offset?": "height offset from the level", "min_area?": "m2; default 1",
                            "gap?": "largest gap bridged between edge pieces (dashed edges, edges broken at columns); default 5 mm (closed) / 500 mm (outer)",
                            "structural?": "default true", "skip_existing?": SKIP_EXISTING}),
    },
    "Sheets": {
        "sheet_set_create": ("A saved sheet set (Print > Select): the sheets or views to print or export together.",
                             {"name": "set name", "sheets?": SHEETS, "views?": VIEWS, "view?": ONE_VIEW, "if_exists?": "fail (default) | replace (new list of views)"}),
        "image_place": ("Place an image (logo, key plan, photo; .png .jpg .bmp .tif, or a .pdf page) on a 2D view or a sheet.",
                        {"path": "full path of the image file", "view?": "view or sheet name / number / id; default the active view",
                         "point": "[x, y] in the view (sheet coordinates on a sheet)", "anchor?": "center (default) | top_left | top_right | bottom_left | bottom_right",
                         "width?": "image width (keeps proportions unless height is given too)", "height?": "", "page?": "pdf page number",
                         "draw?": "background | foreground", "reload?": "true: reload an image already in the model from the file"}),
        "draw_order": ("Detail draw order in a view (Arrange): bring to front, send to back, forward or backward.",
                       {"ids": "detail element ids (detail lines, filled regions, detail components, images ...)", "view?": VIEW,
                        "to": "front | back | forward | backward"}),
        "viewport_align": ("Put viewports' and schedules' anchor (centre or a corner; view origin on Revit 2027) at a sheet point, or at the same "
                           "anchor of another viewport or schedule. Revit 2027 uses the crop region; 2024 the viewport box; schedules their table.",
                           {"viewports": "viewport and / or schedule-on-sheet ids", "anchor?": "center (default) | top_left | top_right | bottom_left | bottom_right (2027: crop region points, the view needs its crop region on) | view_origin (Revit 2027, viewports)",
                            "position?": "[x, y] on the sheet", "match?": "a viewport or schedule id to line up with"}),
        "annotation_align": ("Line up tags, text notes and keynotes on one edge or centre line; leaders stay on their elements (Revit 2027: Revit's "
                             "own alignment; 2024: from each annotation's extent, tags move their head).",
                             {"ids": "annotation ids in one view", "edge": "left | right | top | bottom | center_h | center_v",
                              "to?": "coordinate along the view's right (left, right, center_v) or up (top, bottom, center_h); default the outermost one (centres: the average)"}),
        "register_schedule_create": ("Drawing registers: a sheet list, view list, revision schedule, keynote legend or note block, with the fields "
                                     "you name (replacing Revit's defaults) and a sort.",
                                     {"kind": "sheet_list | view_list | keynote_legend | note_block | revision_schedule (only in a title block family)", "name?": "",
                                      "fields?": "field names in order (default: Revit's own)", "sort_by?": "one of the fields",
                                      "family?": "note_block: the generic annotation family to schedule"}),
        "sheet_placeholder_create": ("Placeholder sheets for the sheet register (number and name, no drawing yet).",
                                     {"sheets": "list of {number, name?}"}),
        "sheet_placeholder_convert": ("Turn placeholder sheets into real sheets with a title block.", {"ids": "placeholder sheet ids", "title_block": "title block type"}),
        "revision_numbering_create": ("A revision numbering sequence: numeric (start, minimum digits, prefix, suffix) or alphanumeric (your list).",
                                      {"name": "", "kind?": "numeric (default) | alphanumeric", "start?": "numeric, default 1", "min_digits?": "numeric, default 1",
                                       "sequence?": "alphanumeric: values in order, e.g. [\"A\", \"B\", \"C\"]", "prefix?": "", "suffix?": "",
                                       "if_exists?": "fail (default) | update"}),
        "keynote_table_load": ("Load (path) or reload the keynote file or the assembly code / classification file (e.g. Uniclass in Revit's format); "
                               "reports entries and file errors.",
                               {"kind?": "keynote (default) | assembly_code", "path?": "full path of the .txt; without it the current file is reloaded"}),
        "shared_coordinates": ("Acquire coordinates from a link, publish this model's coordinates to a link (location), or set the project position "
                               "(east, north, elevation, angle to true north). Moves how every link lines up: confirm must repeat the action. "
                               "Reports the position before and after (publish: the link's location too).",
                               {"action": "acquire | publish | set_position", "confirm": "the same word as action", "link?": "Revit link instance id (acquire / publish)",
                                "location?": "publish: a named location in the link (default its active one)", "east?": "", "north?": "", "elevation?": "",
                                "angle?": "degrees to true north"}),
        "ifc_template_set": ("Revit 2027: IFC category or parameter mapping templates: import from a file, create, set category mappings "
                             "(IFC entity / predefined type), property set switches, make active, export (not in the Revit 2024 API).",
                             {"kind?": "category (default) | parameter", "name?": "template name (default the active one)", "import?": "file to import (with name)",
                              "create?": "make the template when missing", "mappings?": "category: list of {category, subcategory?, entity, predefined?, user_defined?, layer?, export?}",
                              "common_property_sets?": "parameter: true / false", "base_quantities?": "parameter: true / false",
                              "revit_parameters?": "parameter: true / false", "activate?": "make it the active template",
                              "export?": "write this file after commit", "overwrite?": OVERWRITE}),
        "sheet_collection_set": ("Revit 2027: put sheets into a sheet collection (made when missing).",
                                 {"name": "collection name", "sheets?": "sheet numbers or names"}),
        "color_fill_scheme_set": ("A colour fill scheme for a category (rooms, areas, spaces, ducts, pipes ...): use one by name or copy one ('from') "
                                  "under that name; colour by a parameter; set each value's colour and caption; apply it to views, optionally "
                                  "with a legend. Colours are the user's.",
                                  {"category": CATEGORY, "scheme": "scheme name", "from?": "scheme to copy when 'scheme' does not exist ('*': the first one)",
                                   "title?": "", "parameter?": "parameter to colour by (e.g. Department, Name)",
                                   "entries?": "list of {value, color?: '#RRGGBB', caption?, visible?}; new values are added for text parameters",
                                   "views?": "plans or sections to show it in", "legend_at?": XY + " place a colour fill legend there in each view"}),
        "sheets_from_views": ("Make a sheet set: one sheet per view, numbered from 'number' upwards (S-101, S-102 ...; used numbers skipped), "
                              "named from a template, the view centred on the title block. Views already on a sheet are skipped.",
                              {"views?": "view names", "view_type?": "or: plan | FloorPlan | EngineeringPlan | Section | Elevation | ThreeD ...",
                               "name_contains?": "with view_type: only views whose name contains this",
                               "exclude_contains?": "leave out views whose name contains any of these (e.g. ['Copy'])", "number?": "first sheet number; default S-101",
                               "name_template?": "default '{view}'; also {level} and {number}", "title_block?": "default: the one used most",
                               "view_template?": "apply this view template to each view", "scale?": "e.g. 100 (views without a template)",
                               "skip_placed?": "default true"}),
    },
    "Materials": {
        "fix_materials": ("Material fixer: give elements the right material by rule (check_materials lists the problems). Loadable families "
                          "(columns, beams, footings) get Structural Material on the type when the whole type is fixed, else per element; "
                          "slab / wall types get the matching layer material changed, only when every element of the type is fixed.",
                          {"steel_material?": "material for steel members carrying a non-metal material (e.g. 'KTR-S-ST-52/3')",
                           "concrete_material?": "material replacing Revit default materials (Concrete, Cast-in-Place gray, Default ...) on non-steel elements",
                           "rules?": "[{material, problem?: any | steel | default | none, category?, family_contains?, type_contains?, level?, "
                                     "from_contains?: current material name contains}, ...]; checked in order, first match wins, after the two shortcuts",
                           "category?": "default the structural categories", "level?": "only this level",
                           "family_contains?": STEEL_WORDS}),
        "family_material_set": ("Set the material of every solid in the chosen families to one material (no parameter link), e.g. all built-up steel "
                                "families to KTR-S-ST-52/3; the families are loaded back. Use it when the grade is fixed per family. Runs after the commit.",
                                {"families?": "family names", "family_contains?": "or: families whose name contains this (e.g. 'BUILTUP')",
                                 "material": "material name in the model", "category?": "default structural columns, framing and foundations"}),
        "family_material_link": ("Fix families whose solids carry a fixed material: open each family, link its solids' material to Structural "
                                 "Material, load it back (project type values kept), so the element's material is what the geometry shows. "
                                 "Runs after the commit; a dry run lists the families.",
                                 {"families?": "family names", "family_contains?": "or: families whose name contains this (e.g. 'S-STL')",
                                  "category?": "default structural columns, framing and foundations"}),
        "family_create": ("Build a new parametric family from your spec, as a modeller would: your template, named reference planes, parameters "
                          "(values, formulas), dimensions between planes labelled with parameters (or equal), solids and voids (extrusion, "
                          "revolution, blend) whose faces are locked to the planes they lie on, types. Every type is then flexed: each labelled "
                          "dimension must equal its value; the family is saved and loaded only when all types pass. Runs after the commit.",
                          {"name": "family name (also the .rfa file name)", "template": "template file name (searched in Revit's family template folder) or full .rft path",
                           "category?": "family category, if not the template's", "folder?": "where to save the .rfa (default %TEMP%\\RevitMcpFamilies)", "overwrite?": OVERWRITE,
                           "parameters?": "list of {name, type: length | area | volume | angle | number | integer | text | yes_no | material, instance?, group?, value?, formula?}",
                           "planes?": "list of {name, axis: x | y | z (the plane's normal), offset}; the template's own planes can be used by name",
                           "dimensions?": "list of {planes: [a, b] with parameter, or [a, centre, b] with equal: true, at?: where the dimension line sits}",
                           "solids?": "list of {kind: extrusion | revolution | blend | sweep, plane?: level (default) | front | right, profile: [[a, b] ...] closed, "
                                     "holes?: [profiles], from?, to (extrusion / blend depth), top_profile? (blend), axis? [[a,b],[a,b]] and angle? (revolution), "
                                     "path? [[a, b] ...] in the plane (sweep: the profile is drawn square to the path's start, a along the side, b along the plane's normal), "
                                     "void?: true (voids cut the family's solids; Revit's API cannot make a void cut the template's host: use openings), material?: a material parameter, "
                                     "visible?: a yes / no parameter, subcategory?, label?}",
                           "openings?": "list of {profile: [[a, b] ...]} cut through the template's host so it cuts the wall / floor the family is placed on: "
                                        "a wall host takes [along the wall, height above the level], a floor / ceiling / roof host takes plan [x, y]. "
                                        "With openings, solids may be left out (an opening-only family)",
                           "nested?": "list of {family: an .rfa path or a family loaded in the model, type?, at?: [x, y, z], parameters?: {nested instance parameter: family parameter}}",
                           "size_tables?": "CSV files in Revit's size-table format, imported into the family (use size_lookup in formulas)",
                           "cut_with_voids_when_loaded?": "true / false (face-based templates)",
                           "types?": "list of {name, values: {parameter: value}}; when given, these are the family's types",
                           "lock_template_planes?": "also lock faces lying on the template's planes, default true", "load?": "default true",
                           "replace?": "reload over a family of the same name", "overwrite?": "overwrite the .rfa, default true"}),
        "adaptive_family_create": ("Build a simple adaptive component family: placement points at your coordinates (family space), "
                                   "optionally a curve through them and, for a closed loop, an extrusion or a surface; saved and loaded. "
                                   "Runs after the commit. Place it with adaptive_place.",
                                   {"name": "family name (also the .rfa file name)", "points": "list of 2 to 50 " + XYZ + " placement points, in order",
                                    "connect?": "open (default) | closed | none: reference curves through the points",
                                    "form?": "none (default) | extrusion | surface (closed loops only)", "depth?": "extrusion depth along Z (negative: down)",
                                    "template?": "adaptive template name or full .rft path (default Metric Generic Model Adaptive / Generic Model Adaptive)",
                                    "folder?": "where to save the .rfa (default %TEMP%\\RevitMcpFamilies)", "overwrite?": OVERWRITE,
                                    "load?": "default true", "replace?": "true: reload over a family of the same name"}),
        "family_parameters": ("Inside loadable families (any category), as given: add parameters, rename them, add types, set formulas, set "
                              "type values and remove parameters, then load the families back with these values. No geometry is changed. "
                              "Runs after the commit; a dry run lists the families.",
                              {"families?": "family names", "family_contains?": "or: families whose name contains this", "category?": "only these categories",
                               "add?": "list of {name, type: length | area | volume | angle | number | integer | text | yes_no | material, "
                                       "instance?: default false (type parameter), group?: dimensions | construction | data | identity_data | "
                                       "materials | structural | text | graphics | other (default), if_exists?: 'skip'}",
                               "rename?": "{old name: new name}",
                               "new_types?": "list of {name, from?: type to copy (default the current type), if_exists?: 'skip'}",
                               "formulas?": "{parameter: formula as typed in Revit, e.g. 'Width * 2'; null clears it}",
                               "values?": "{type name or '*' (all types): {parameter: value}}: lengths in request units, areas m2, volumes m3, "
                                          "angles degrees, yes_no true / false, material by name",
                               "remove?": "parameter names to delete"}),
    },
    "Model management": {
        "parameter_add": ("Add shared parameters to the model and bind them to categories. Takes each one from the shared parameter file "
                          "(the model's, or 'shared_file'), adding it there first when missing; if one is already bound, its categories are extended.",
                          {"name?": "parameter name", "names?": "several names (same settings)", "categories": CATEGORY_LIST,
                           "binding?": "instance (default) | type", "data_type?": "text (default) | multiline | url | number | integer | yes_no | length | area | volume | angle | material",
                           "group_under?": "properties-palette group label, e.g. Identity Data, Constraints, Structural; default Data",
                           "shared_file?": "full path; default the model's shared parameter file, or the bridge's own file if none is set",
                           "file_group?": "group in the file for new definitions; default 'Revit MCP'",
                           "create_if_missing?": "default true"}),
        "parameter_remove": ("Remove project / shared parameters from the model (their values go with them). Use dry_run first.",
                             {"name?": "parameter name", "names?": "several names"}),
        "purge": ("Purge unused families, types, materials, patterns and styles, in several passes (Revit 2024 and later). "
                  "Checks cascaded deletions against the keep lists. Counts all removed IDs. A purge dry run lists first-pass candidate IDs and names without deleting. Cascades and later passes are unknown.",
                  {"categories?": CATEGORY_LIST + "; default everything", "keep_ids?": IDS + " to keep",
                   "keep_names?": "keep anything whose name contains one of these words", "passes?": "default 3", "limit?": "names listed, default 200"}),
        "standards_copy": ("Copy standards from another open model (template or library): view templates, filters, text / dimension types, "
                           "fill / line patterns, materials, wall / floor types, title blocks, line styles (recreated by name with weight, colour and pattern). Names already in this model are kept, not overwritten.",
                           {"model": "title of the other open model", "kind?": "one kind", "kinds?": "view_templates | filters | text_types | dimension_types | fill_patterns | "
                            "line_patterns | materials | wall_types | floor_types | title_blocks | line_styles (list)",
                            "names?": "only these names", "name_contains?": "only names containing this"}),
        "workset_create": ("Create worksets (workshared models only).", {"name?": "workset name", "names?": "several names"}),
        "workset_set": ("Move elements to a workset (workshared models only; elements owned by another user are refused).",
                        {"ids": IDS, "workset": "workset name"}),
        "phase_set": ("Set the phase created and / or demolished of elements.",
                      {"ids": IDS, "created?": "phase name", "demolished?": "phase name, or 'none' to clear"}),
        "worksharing_enable": ("Turn worksharing on (after the commit; it cannot be turned off) with the names of the two first worksets.",
                               {"levels_workset?": "default 'Shared Levels and Grids'", "default_workset?": "default 'Workset1'"}),
        "workset_rename": ("Rename a user workset.", {"workset": "current name", "name": "new name"}),
        "workset_delete": ("Delete a user workset in the batch (one Undo step): its elements move to another workset, or are deleted with it.",
                           {"workset": "name", "move_to?": "workset receiving the elements", "delete_elements?": "true: delete them (give this or move_to)"}),
    },
    "Warnings": {
        "fix_warnings": ("Fix Revit warnings that have one safe fix: 'joined but do not intersect' pairs are unjoined (no quantity change; the default). "
                         "When named in kinds: identical instances in the same place (copies deleted, lowest id kept) and overlapping lines "
                         "(a line lying within another is deleted). Every other warning is listed under notFixed, by message, to review.",
                         {"kinds?": "joined_disjoint (default) | duplicate_instances | overlapping_lines (list)", "ids?": "only warnings involving these elements"}),
    },
    "Template standards": {
        "rebar_standards_create": ("The office's rebar standards: bar types (diameters, bend diameters, hook lengths), hook types, cover types and "
                                   "planar rebar shapes by segments. Every value comes from the office standard (BS 8666, ECP ...); none is chosen here.",
                                   {"bar_types?": "[{name, diameter, model_diameter?, bend_diameter?, hook_bend_diameter?, stirrup_bend_diameter?, "
                                                  "max_bend_radius?, deformation?: deformed | plain, mass_per_m? (kg/m, Revit 2027), hook_lengths?: {hook type name: length}}]",
                                    "hook_types?": "[{name, angle (degrees), extension_multiplier (x bar diameter), style?: standard | stirrup_tie}]",
                                    "cover_types?": "[{name, cover}]",
                                    "shapes?": "[{name, segments: [{param: A | B | C ... (a rebar shape parameter in the model), length (its default), "
                                               "turn?: degrees into the next segment, + left / - right}], style?: standard | stirrup_tie, "
                                               "hook_angle_start?, hook_angle_end?}]",
                                    "if_exists?": "fail (default) | skip | update (bar, hook and cover types; shapes cannot be updated)"}),
        "rebar_cover_set": ("Set rebar cover types on hosts (floors, walls, foundations, beams, columns).",
                            {"hosts": IDS, "all?": "cover type for every face", "top?": "cover type", "bottom?": "cover type",
                             "other?": "cover type (other faces)", "exterior?": "cover type (walls)", "interior?": "cover type (walls)"}),
        "units_set": ("Project units (Manage > Project Units): unit, rounding, symbol per spec; decimal and digit grouping symbols. "
                      "The bridge's own units do not change.",
                      {"specs?": "{spec (Length, Area, Volume, Angle, Slope, Force, ...): {unit?: Millimeters | Meters | SquareMeters | ..., "
                                 "accuracy?: e.g. 1 or 0.01, symbol?: e.g. mm or none, suppress_trailing_zeros?, digit_grouping?}}",
                       "decimal_symbol?": "dot | comma", "digit_grouping_symbol?": "dot | comma | apostrophe | space"}),
        "object_style_set": ("Object styles: line weights, colour, line pattern and material of a category or subcategory, or a new "
                             "subcategory. A subcategory of Lines is a line style.",
                             {"category": CATEGORY + " (Lines for line styles)", "subcategory?": "name", "create?": "true: make the subcategory if missing",
                              "projection_weight?": "pen 1 to 16", "cut_weight?": "pen 1 to 16", "color?": "\"#RRGGBB\" or [r, g, b]",
                              "line_pattern?": "line pattern name or Solid", "cut_line_pattern?": "line pattern name or Solid", "material?": "material name"}),
        "line_pattern_create": ("A line pattern from dashes, spaces and dots.",
                                {"name": "pattern name", "segments": "[{kind: dash | space | dot, length (dash and space)}]",
                                 "if_exists?": "fail (default) | skip | update"}),
        "phase_filter_create": ("A phase filter: how new, existing, demolished and temporary elements show.",
                                {"name": "filter name", "new?": "by_category (default) | overridden | not_displayed", "existing?": "same",
                                 "demolished?": "same", "temporary?": "same", "if_exists?": "fail (default) | skip | update"}),
        "selection_set_create": ("A saved selection set (Manage > Selection); filter_apply can then use it as a view filter.",
                                 {"name": "set name", "ids": IDS, "if_exists?": "fail (default) | replace | add"}),
    },
    "Standards and data": {
        "acc_parameter_add": ("Add a parameter from the Autodesk parameters service (ACC) to the model by its id, bound to categories. Revit must be "
                              "signed in with access to it.",
                              {"id": "parameter id from the service, e.g. parameters.<collection>:<name>-1.0.0", "categories": CATEGORY_LIST,
                               "instance?": "default the service's", "visible?": "", "region?": "hub region (US, EMEA, AUS ...); Revit 2027 default US"}),
        "global_parameter_create": ("Create a global parameter, with the value or formula you give.",
                                    {"name": "", "spec": "length | area | volume | angle | number | integer | text | yes_no | material",
                                     "value?": "lengths in request units, m2, m3, degrees, true / false, material name, text",
                                     "formula?": "a Revit formula instead of a value", "reporting?": "bool",
                                     "if_exists?": "fail (default) | update"}),
        "global_parameter_set": ("Set a global parameter's value, formula or reporting state.",
                                 {"name": "", "value?": "as for global_parameter_create", "formula?": "", "reporting?": "bool"}),
        "global_parameter_associate": ("Drive an element (or type) parameter by a global parameter, or clear the association.",
                                       {"name?": "global parameter (not needed with clear)", "ids": IDS, "parameter": "parameter name on the elements",
                                        "target?": "instance (default) | type", "clear?": "true removes the association"}),
        "material_asset_set": ("Set a material's structural / thermal asset values and appearance colour from the values you give. An asset "
                               "shared with other materials is copied into a new asset for this one unless change_shared is true.",
                               {"material": "material name or id",
                                "structural?": "{density kg/m3, young_modulus MPa, shear_modulus MPa, poisson_ratio, thermal_expansion 1/C, "
                                               "concrete_compression MPa, yield_stress MPa, tensile_strength MPa, lightweight}",
                                "thermal?": "{conductivity W/(m K), specific_heat J/(kg C), density kg/m3, emissivity, porosity, reflectivity}",
                                "appearance?": "{color (render colour, Generic assets), shading_color, transparency 0-100}",
                                "change_shared?": "default false"}),
        "material_carbon_set": ("Revit 2027: give materials an embodied carbon asset: one already in the model (made or picked from the carbon "
                                "database in Revit's Embodied Carbon tab), the one another material uses, or a new empty named asset; or remove "
                                "it. Revit 2027 does not let add-ins set the coefficient or its unit: enter those in Revit. Give exactly one of "
                                "asset, from_material, new_asset, remove.",
                                {"materials": "material names", "asset?": "name of a carbon asset in this model",
                                 "from_material?": "material whose carbon asset the others get",
                                 "new_asset?": "name of a new empty carbon asset (coefficient set later in Revit)",
                                 "remove?": "true: take the carbon asset off the materials",
                                 "source?": "source text stored on the asset, e.g. the EPD reference",
                                 "if_exists?": "fail (default) | replace: a material that already has an asset gets this one",
                                 "coefficient?": "not settable in Revit 2027: refused with the reason",
                                 "unit?": "not settable in Revit 2027: refused with the reason"}),
        "shared_parameter_file_write": ("Revit 2027: write a shared parameter file (.txt) of the shared parameters the model uses.",
                                        {"folder": FOLDER, "name?": "file name without extension; default '<model> shared parameters'",
                                         "overwrite?": OVERWRITE}),
    },
    "Openings": {
        "opening_create": ("Cut an opening in a slab or roof (rectangle/polygon or circle), a sleeve through a beam web or a hole through its top, or a rectangular opening in a wall.",
                           {"host": "id of the slab / roof / beam / wall", "boundary?": "slabs, beam top: list of " + XY + " corners",
                            "center?": XY + " circle centre; beam web: " + XY + " or " + XYZ + " (z defaults to mid depth), projected on the beam axis",
                            "radius?": "circle radius", "face?": "beams: 'web' (default, horizontal sleeve) | 'top' (vertical hole)",
                            "width?": "beam web rectangle: length along the beam", "height?": "beam web rectangle: height",
                            "start?": "walls: " + XYZ + " lower-left corner (or plan point with bottom/top)", "end?": "walls: " + XYZ + " upper-right corner",
                            "bottom?": "walls: bottom z", "top?": "walls: top z", "perpendicular?": "default true: cut square to the face"}),
        "shaft_create": ("Create a shaft opening through every slab between two levels.",
                         {"bottom_level": LEVEL, "top_level": LEVEL, "boundary?": "list of " + XY + " corners", "center?": XY, "radius?": "",
                          "base_offset?": "", "top_offset?": ""}),
        "crossing_opening": ("Cut an opening in a host wall, slab, roof, ceiling, beam or brace where a duct, pipe, tray or conduit (host or link) "
                             "passes through it (see mep_crossings): the run's size plus the clearance you give on each side, square to the face. "
                             "Walls get rectangular openings; slabs and beams round or rectangular like the run. Refused when the run is more "
                             "than 15 degrees off square, or no longer passes through (an opening already clears it). Structure in a link cannot be cut.",
                             {"structure": "id of the host element to cut", "mep": "id of the run", "mep_link?": "the link holding the run (from list_links)",
                              "clearance": "gap on each side of the run, e.g. 50 (the engineer's value)",
                              "shape?": "auto (default: like the run) | round | rectangular", "at?": XYZ + " picks the crossing nearest this point when the run passes through the element more than once"}),
    },
    "MEP": {
        "mep_route": ("One CONNECTED duct / pipe / tray / conduit run along a path of points, with the elbows the type's routing "
                      "preferences give (straight segments with the given type, system and size); it can start on an equipment, terminal "
                      "or panel connector (from) and end on a main (to_main); a sanitary / drainage run can fall at the engineer's slope.",
                      {"kind": "duct | pipe | cable_tray | conduit", "level": LEVEL, "path": "list of " + XYZ + " (2D points: at the level plus z)",
                       "z?": "centreline height above the level for 2D points", "type?": "type name or id; default the first",
                       "slope?": "percent, the engineer's: the run falls by it along the path from the first point (negative rises); 2D path points only",
                       "system?": "ducts and pipes: system type name", "diameter?": "not with from (the run takes the connector's size)", "width?": "", "height?": "",
                       "from?": "{element: equipment / terminal id, classification?: e.g. SupplyAir, ReturnAir (mep_connectors), stub?: straight "
                                "length out of the connector when the first path point is not ahead of it, default 300}: the run starts on that connector",
                       "to_main?": "id of a duct / pipe / tray / conduit the last segment points at: joined with a tap or tee (trays and conduits: tee)",
                       "size_changes?": "list of {at: " + XY + " on a straight segment, diameter? | width? / height?}: the run takes that size from "
                                        "there on, joined by a transition (reducer) from the type's routing preferences"}),
        "mep_connect": ("Connect an element's open connector (air terminal, fixture, sprinkler, equipment, the open end of a run) to a main duct, "
                        "pipe, cable tray or conduit: a straight branch along the connector's direction, then the tap / tee from the main's "
                        "routing preferences (trays and conduits: a tee, the main split there). The connector must point at the main.",
                                              {"element": "id of the terminal / fixture / equipment / run", "main": "id of the main duct, pipe, tray or conduit",
                                               "type?": "branch type; default the main's", "diameter?": "branch size", "width?": "", "height?": "",
                                               "level?": LEVEL + " (only if the main has none)",
                                               "classification?": "which open connector, e.g. SupplyAir or ReturnAir (mep_connectors lists them)"}),
        "mep_fixture_place": ("Plumbing fixtures, sprinklers, electrical / lighting / fire alarm / data / security / communication devices "
                              "and plumbing or mechanical equipment of the engineer's type at the engineer's points: level-based types on the level "
                              "at height; face-based types on a plane at height facing down (ceiling sprinklers, downlights) or up (floor drains), or, with walls, "
                              "on the nearer side face of a wall (receptacles, switches; walls of a link with wall_link). Optional rotation, "
                              "parameter values and a connection of each to a main pipe or duct (sprinkler drops, fixture branches).",
                              {"type": TYPE, "level": LEVEL, "points": "list of " + XYZ, "height?": "mounting height above the level, default 0",
                               "rotation?": "degrees about the vertical: one, or one per point (not on walls)",
                               "face?": "face-based types without walls: down (default, a ceiling plane: sprinklers, downlights) | up (a floor plane: floor drains, floor boxes)",
                               "walls?": "wall id for every point, or a list of one id (or null) per point: face-based types sit on its nearer side face",
                               "wall_link?": "the link holding the walls (from list_links)", "set?": "{parameter: value} for every placed element",
                               "main?": "pipe or duct to connect each one to (its connector must point at it; a tee splits the main, later points use the piece they point at)",
                               "classification?": "which connector, e.g. DomesticColdWater, Sanitary, FireProtectWet", "branch_type?": "", "branch_diameter?": "",
                               "branch_width?": "", "branch_height?": ""}),
        "sleeve_place": ("Sleeves of the family type the engineer gives where runs cross walls / slabs / beams (host or link): centred on the "
                         "crossing (wall centre plane, slab mid-depth), turned so the family's own axis lies along the run, with the parameter "
                         "values given; a value can be a length measured at the crossing: crossing_length, run_outside_diameter, run_diameter, "
                         "run_width or run_height, optionally + or - the engineer's clearance (e.g. \"run_outside_diameter + 50\"). The run is "
                         "not cut (crossing_opening cuts openings; mep_crossings finds the crossings).",
                         {"type": TYPE + " (generic model, pipe / duct accessory or fitting, specialty or mechanical equipment; level- or work-plane-based; "
                                         "or a wall-hosted opening family (generic model, window or door), placed in the crossed wall of this model; "
                                         "a work-plane-based family with axis z through a wall of this model goes on the wall's face, square to it; "
                                         "a hosted or face-placed family's voids cut the wall)",
                          "items": "list of {run: duct / pipe / tray / conduit id, crossing: wall / floor / beam id}",
                          "crossing_link?": "the link holding the crossed elements", "axis?": "x | y | z (default): the family's own axis along its length",
                          "set?": "{parameter: value or measured length}, e.g. {\"Diameter\": \"run_outside_diameter + 50\", \"Length\": \"crossing_length\"}"}),
        "electrical_circuit_create": ("Electrical circuits from the engineer's list: each circuit's loads (devices, fixtures, equipment), and "
                                      "optionally its panel, kind, load name and breaker rating. Revit computes the load, voltage and current.",
                                      {"circuits": "list of {elements: ids, panel?: panel name or id, kind?: power (default) | data | telephone | "
                                                   "security | fire_alarm | nurse_call | controls | communication, load_name?, rating?: amperes}"}),
        "electrical_circuit_edit": ("Change a circuit: add or remove loads, put it on a panel or take it off, load name, rating.",
                                    {"circuit": "circuit id (electrical_circuits)", "add?": IDS, "remove?": IDS, "panel?": "panel name or id",
                                     "disconnect_panel?": "default false", "load_name?": "", "rating?": "amperes"}),
        "wire_create": ("Wires in a plan view between two elements' electrical connectors (arc or chamfer), through optional points, or "
                        "home runs from an element to a free end (Revit draws the home run arrow there); annotation only (it does not "
                        "circuit anything).",
                        {"items": "list of {from: id, to?: id, home_run?: " + XY + " free end toward the panel (instead of to), via?: list of " + XY + "}",
                         "view?": VIEW + " (a plan)", "type?": "wire type name; default the first", "wiring?": "arc (default) | chamfer",
                         "hot?": "hot conductors", "neutral?": "", "ground?": ""}),
        "wire_set": ("Edit placed wires: tick marks display (Revit's own choice labels, listed if one does not match), hot / neutral / "
                     "ground conductors (the tick marks Revit draws), wire type, arc / chamfer.",
                     {"wires": "wire ids (electrical_wires lists them)", "tick_marks?": "Revit's label for the choice", "hot?": "0-20",
                      "neutral?": "0-20", "ground?": "0-20", "type?": "wire type name or id", "wiring?": "arc | chamfer"}),
        "panel_schedule_edit": ("Change a panel schedule's slots: add / remove spares and spaces, lock / unlock slots, move a circuit to "
                                "another slot, renumber. Slot numbers as panel_schedule_data shows them.",
                                {"panel": "panel name or id", "actions": "list of {do: add_spare | add_space | remove_spare | remove_space | "
                                 "lock | unlock | move | renumber, slot?, to_slot? (move)}"}),
        "load_classification_set": ("Create a load classification (or change one): abbreviation and the demand factor it uses.",
                                    {"name": "", "abbreviation?": "", "demand_factor?": "demand factor name (electrical_settings)"}),
        "demand_factor_set": ("Create a demand factor definition (or replace one's table) with the engineer's rule and factors.",
                              {"name": "", "rule": "constant | quantity | load | quantity_portion | load_portion",
                               "factor?": "constant rule: ratio (1 = 100 %)",
                               "values?": "table rules: list of {from, to? (open-ended when left out), factor: ratio}; load rules in VA, quantity rules in items",
                               "additional_load?": "VA added to the demanded load"}),
        "circuit_path_set": ("A circuit's path for its length: all devices, farthest device, or a custom path; optional path offset.",
                             {"circuit": "circuit id", "mode": "all_devices | farthest_device | custom", "path?": "custom: list of " + XYZ + " from the panel through the loads",
                              "offset?": "path offset"}),
        "electrical_settings_add": ("Add voltage types and distribution systems to the electrical settings (the engineer's values).",
                                    {"voltage_types?": "list of {name, volts, min?, max?}",
                                     "distribution_systems?": "list of {name, phase: single | three, configuration?: wye | delta | undefined, wires: 1-5, "
                                     "line_to_line?: voltage type name, line_to_ground?: voltage type name}"}),
        "cable_standards_create": ("Revit 2027: cable standards from the office standard: conductor materials, insulation materials, temperature "
                                   "ratings, conductor sizes, cable sizes and cable types. Names are the standard's; nothing is sized.",
                                   {"conductor_materials?": "names, e.g. [\"Copper\"]", "insulation_materials?": "names, e.g. [\"XLPE\"]",
                                    "temperature_ratings?": "names, e.g. [\"90 C\"]",
                                    "conductor_sizes?": "list of {name, diameter}",
                                    "cable_sizes?": "list of {name, hot_size?, hot_count?, neutral_size?, neutral_count?, ground_size?, ground_count?, "
                                                    "other_size?, other_count?, comments?}: sizes are conductor size names",
                                    "cable_types?": "list of {name, conductor_material?, insulation?, temperature_rating?, core?: single | multi, "
                                                    "sizes?: cable size names it may use (replaces the list)}",
                                    "if_exists?": "fail (default) | skip | update"}),
        "circuit_cable_set": ("Revit 2027: cable type and / or cable size on circuits; the size must be one the type may use.",
                              {"circuits": "circuit ids (electrical_circuits)", "cable_type?": "cable type name (cable_standards)",
                               "cable_size?": "cable size name"}),
        "power_node_create": ("Electrical analytical nodes for early-stage power distribution, each optionally fed from an existing node or "
                              "one earlier in the list. Ratings, voltages, loads are the engineer's; Revit computes currents and totals.",
                              {"nodes": "list of {kind: source | transformer | transfer_switch | bus | load, name, fed_by?: node name or id, "
                                        "voltage?: V (Revit 2024 nodes; on 2027 loads only), distribution_system?: name (2027: source, transformer, "
                                        "transfer switch, bus), secondary_distribution_system?: name (2027 transformer), power_rating?: kVA (2027 "
                                        "source, transformer), current_rating?: A (bus, transfer switch), load?: VA (load), power_factor? (load), "
                                        "load_classification? (load), phases?: 1-3 (2027 load)}"}),
        "power_node_connect": ("Feed an analytical node or an area-based load from a node, or disconnect it.",
                               {"node": "node or area-based load name or id", "fed_by?": "upstream node name or id",
                                "disconnect_from?": "node: the upstream node to disconnect from", "disconnect?": "area-based load: true to disconnect"}),
        "area_load_type_create": ("An area-based load type: load classification, apparent power density and power factor (the engineer's values).",
                                  {"name": "", "load_classification?": "name (electrical_settings)", "density?": "VA/m2",
                                   "power_factor?": "0-1", "power_factor_state?": "lagging | leading (Revit 2027)",
                                   "if_exists?": "fail (default) | skip | update"}),
        "area_load_boundary_create": ("Area-based load boundary lines on a level (closed polygons or lines) and, by default, the electrical load "
                                      "areas Revit makes in the empty regions they enclose.",
                                      {"level": LEVEL, "loops?": "list of polygons, each a list of " + XY, "lines?": "list of {start, end, mid?}",
                                       "top_level?": "", "bottom_level?": "", "load_areas?": "default true", "phase?": "default the last phase"}),
        "area_load_create": ("An area-based load on a level: its type, the load areas it covers (given, or every free load area on the "
                             "level) and optionally the node that feeds it. Revit computes the load from area x density.",
                             {"name": "", "level": LEVEL, "type": "area-based load type name", "load_areas?": "load area ids (power_distribution)",
                              "fed_by?": "node name or id", "voltage?": "V", "phases?": "1-3 (Revit 2027)", "phase?": "default the last phase"}),
        "light_group_set": ("Create a light group, rename it, add or remove lighting fixtures, or delete it.",
                            {"name": "group name (created when missing)", "add?": "lighting fixture instance ids", "remove?": "ids",
                             "rename?": "new name", "delete?": "default false"}),
        "light_view_set": ("Rendering light state in a view: turn a light group, or single lights, on or off; set lights' dimmer.",
                           {"view?": "default the active view", "group?": "light group name or id", "lights?": "lighting fixture ids",
                            "on?": "true | false", "dimmer?": "0 to 1, per light"}),
        "light_type_set": ("Photometric data of a lighting fixture type (its family needs a light source): the values are the lighting "
                           "designer's, from the manufacturer's data.",
                           {"type": "lighting fixture type 'Family : Type' or id",
                            "intensity?": "{kind: flux, lumens} | {kind: luminous, candela} | {kind: illuminance, lux, distance} | "
                                          "{kind: wattage, watts, efficacy lm/W}",
                            "color?": "{temperature: K} | {preset: D65, Halogen, Incandescent, FluorescentCool, MetalHalide, ...}",
                            "loss_factor?": "number 0-1, or {ballast, lamp_lumen_depreciation, lamp_tilt, luminaire_dirt_depreciation, "
                                            "surface_depreciation, temperature, voltage} (each default 1)",
                            "distribution?": "{kind: spherical | hemispherical} | {kind: spot, beam_angle, field_angle, tilt?} (degrees) | "
                                             "{kind: photometric_web, file: full path of an .ies file, tilt?}",
                            "shape?": "{kind: point} | {kind: line, length} | {kind: rectangle, length, width} | {kind: circle, diameter}",
                            "dimming_color?": "none | incandescent", "color_filter?": "[r, g, b] 0-255"}),
        "area_volume_settings_set": ("Area and volume computations: compute volumes on or off, and the boundary location of rooms "
                                     "(and spaces) - a project-wide setting. New rooms are measured at the new boundary at once; Revit keeps "
                                     "placed rooms' area at the old boundary until it re-measures them.",
                                     {"compute_volumes?": "true | false", "room_boundary?": "finish | center | core_boundary | core_center",
                                      "space_boundary?": "same choices", "area_boundary?": "same choices (Revit may refuse)"}),
        "spatial_recenter": ("Revit 2027: move rooms, spaces or areas back to the default location in their region (Recenter).",
                             {"ids": "room, space or area ids"}),
        "multistory_stairs_create": ("Multistorey stairs from a component stairs (with a top level), optionally extended to more levels of the "
                                     "same storey height.", {"stairs": "stairs id", "levels?": "level names to connect"}),
        "multistory_stairs_set": ("Connect or disconnect levels of a multistorey stairs; unpin a storey's stairs to edit it on its own, or pin it back.",
                                  {"multistory_stairs?": "id (or give stairs: a member stairs id)", "stairs?": "member stairs id",
                                   "connect?": "level names", "disconnect?": "level names", "unpin?": "level names", "pin?": "level names"}),
        "stairs_path_create": ("A stairs path (up / down arrow and text) on stairs in a plan view, or on every storey of a multistorey stairs.",
                               {"stairs?": "stairs id", "view?": "plan view; default the active view", "all_levels?": "default false: on every storey "
                                "(multistorey stairs; give stairs or multistory_stairs)", "multistory_stairs?": "id", "type?": "stairs path type",
                                "up_text?": "", "down_text?": "", "show_up_text?": "", "show_down_text?": "", "offset?": "from the run centre",
                                "text_orientation?": "horizontal | vertical",
                                "if_exists?": "fail (default) | update: a path already on these stairs in the view gets the type, texts and offset"}),
        "stairs_path_type_set": ("A stairs path type's drawing rules (optionally on a copy).",
                                 {"type": "stairs path type", "duplicate_as?": "new type name", "full_step_arrow?": "", "start_from_riser?": "",
                                  "end_at_riser?": "", "draw_for_each_run?": "", "show_arrowhead_to_cut_mark?": "", "start_extension?": "",
                                  "distance_to_cut_mark?": "", "line_shape_at_corner?": "straight | curved"}),
        "railing_type_set": ("A railing type's top rail (type, height), primary / secondary handrails (type, side) and baluster per tread on "
                             "stairs (optionally on a copy).",
                             {"type": "railing type", "duplicate_as?": "new type name", "top_rail_type?": "top rail type or none",
                              "top_rail_height?": "", "primary_handrail_type?": "handrail type or none",
                              "primary_handrail_position?": "none | left | right | left_and_right", "secondary_handrail_type?": "",
                              "secondary_handrail_position?": "", "baluster_per_tread?": "{use?, number? 1-10, family? baluster type}"}),
        "rail_type_set": ("A top rail or handrail type (optionally on a copy): handrail height, hand clearance, fillet radius, join, "
                          "transition, profile, start / end extensions, handrail supports.",
                          {"type": "top rail or handrail type", "duplicate_as?": "new type name", "height?": "handrail only", "hand_clearance?": "",
                           "fillet_radius?": "", "join?": "miter | fillet", "transition?": "none | gooseneck | simple", "profile?": "profile family type",
                           "start_extension?": "{style: none | wall | floor | post, length?}", "end_extension?": "same",
                           "supports?": "handrail: {type?, layout?: none | fixed_distance | align_with_posts | fixed_number | max_spacing | "
                                        "min_spacing, spacing?, number?}"}),
        "curtain_panel_set": ("Change curtain panels (by id, or every panel of a curtain wall / system) to a curtain panel type, a door / "
                              "window panel type or a wall type. Panels pinned by the curtain wall type are skipped unless unpin: true.",
                              {"type": "panel, door / window panel or wall type", "panels?": "panel ids", "host?": "curtain wall / system id: all its panels",
                               "unpin?": "default false"}),
        "mullion_set": ("Mullions (by id, or every mullion of a curtain wall / system): type, join (continuous through the crossing) or break, "
                        "lock to the grid. Pinned mullions are skipped unless unpin: true.",
                        {"mullions?": "mullion ids", "host?": "curtain wall / system id", "type?": "mullion type", "join?": "join | break",
                         "lock?": "true | false", "unpin?": "default false"}),
        "wall_layers_set": ("A wall type's layer wrapping at inserts and at ends, which layers wrap, and (Revit 2027) layer priorities; "
                            "optionally on a copy.",
                            {"type": "basic wall type", "duplicate_as?": "new type name", "at_inserts?": "do_not_wrap | exterior | interior | both",
                             "at_ends?": "none | exterior | interior", "layers?": "list of {layer: 1-based exterior to interior, wrap?, priority?: 0-5 (Revit 2027)}"}),
        "face_wall_create": ("Walls of a type on every vertical face of a mass or generic model (Wall by Face).",
                             {"element": "mass or generic model id", "type": "basic wall type",
                              "location_line?": "wall_centerline (default) | core_centerline | finish_exterior | finish_interior | core_exterior | core_interior"}),
        "toposolid_contours_set": ("A toposolid type's contour settings (optionally on a copy): add single contours or ranges, or clear them.",
                                   {"type": "toposolid type", "duplicate_as?": "new type name", "clear?": "default false: remove existing first",
                                    "contours?": "list of {elevation} or {start, stop, step} (mm), subcategory? (default Secondary Contours)"}),
        "toposolid_split": ("Split a toposolid by closed loops on its sketch plane; returns the new toposolids.",
                            {"toposolid": "toposolid id", "loops": "a loop (list of [x,y]) or a list of loops"}),
        "toposolid_simplify": ("Reduce a toposolid's inner points to a share of the original.", {"toposolid": "", "keep": "> 0 and < 1"}),
        "toposolid_from_surface": ("A toposolid from a legacy topography surface (the surface stays).",
                                   {"surface": "topography surface id", "level": "", "type?": "toposolid type (default first)"}),
        "toposolid_excavate": ("Revit 2027: excavate a toposolid by elements that touch it (floors, walls, pads, generic models ...), or remove "
                               "that excavation.", {"toposolid": "", "by": "element ids", "remove?": "default false"}),
        "toposolid_settings_set": ("Revit 2027: project toposolid settings.", {"smoothed_surface?": "true | false", "cut_void_stability?": "true | false"}),
        "topography_link_reload": ("Reload linked topography (all, or one link type). The API cannot create a topography link (toposolid_import reads the survey instead).",
                                   {"link?": "link type name or id"}),
        "stairs_set": ("Edit a placed component stairs in Revit's stairs edit scope (after the commit, all or nothing): risers, tread depth, "
                       "type, base / top offset, run widths, begins / ends with a riser, landing heights. Returns Revit's numbers before "
                       "and after.",
                       {"stairs": "stairs id", "risers?": "desired risers 2-200", "tread_depth?": "", "type?": "stairs type",
                        "base_offset?": "", "top_offset?": "",
                        "runs?": "[{id, width?, begins_with_riser?, ends_with_riser?}] (stairs_detail lists run ids)",
                        "landings?": "[{id, base_elevation}] (relative to the stairs base)"}),
        "stairs_type_set": ("A stairs type's limits and parts (optionally on a copy). The construction method is fixed by the family.",
                            {"type": "stairs type", "duplicate_as?": "new type name", "max_riser_height?": "", "min_tread_depth?": "",
                             "min_run_width?": "", "run_type?": "stairs run type", "landing_type?": "stairs landing type",
                             "end_connection?": "notch | straight_cut (precast)",
                             "calculation_rules?": "{target?, min?, max? (lengths), riser_multiplier?, tread_multiplier?, enabled? (refused where the type has no such flag, as on Revit 2024 / 2027 types)}"}),
        "stairs_run_type_set": ("A stairs run type: treads, risers, nosing, profiles, materials; monolithic material, structural depth and "
                                "underside on cast-in-place / precast run types (optionally on a copy).",
                                {"type": "stairs run type", "duplicate_as?": "new type name", "has_treads?": "", "has_risers?": "",
                                 "tread_thickness?": "", "riser_thickness?": "", "slanted?": "", "nosing_length?": "",
                                 "nosing_profile?": "profile type or none", "nosing_position?": "front | front_and_left | front_and_right | front_left_and_right",
                                 "tread_profile?": "profile type or none", "riser_profile?": "profile type or none",
                                 "riser_to_tread?": "join_all | tread_under_riser | riser_behind_tread", "tread_material?": "material or by category",
                                 "riser_material?": "", "run_material?": "monolithic only", "structural_depth?": "monolithic only",
                                 "underside?": "smooth | stepped (monolithic only)"}),
        "stairs_landing_type_set": ("A stairs landing type: thickness, monolithic material, tread / riser same as the run (optionally on a copy).",
                                    {"type": "stairs landing type", "duplicate_as?": "new type name", "thickness?": "",
                                     "material?": "material or by category", "same_as_run?": "true | false"}),
        "railing_set": ("Edit a placed railing: a new sketch path, flip, host, remove the host, reset to its stairs, storeys of a "
                        "multistorey stairs railing.",
                        {"railing": "railing id", "path?": "list of [x,y] (unhosted railing)", "closed?": "default false", "flip?": "",
                         "host?": "element id", "remove_host?": "", "reset?": "", "storeys?": "level names (multistorey stairs)"}),
        "circuit_naming_scheme_set": ("A circuit naming scheme from the engineer's parts (create, or replace the parts with if_exists: update); "
                                      "optionally the project default and the scheme of given panels.",
                                      {"name": "", "parts?": "list of {parameter: circuit parameter name or built-in name, prefix?, suffix?, separator?} "
                                                             "(circuit_naming_schemes parameters: true lists them); needed to create",
                                       "if_exists?": "fail (default) | skip | update", "make_default?": "default false",
                                       "panels?": "panel names or ids that use this scheme"}),
        "electrical_panel_set": ("A panel's distribution system (from Revit's Electrical Settings) and / or panel name.",
                                 {"panel": "panel name or id", "distribution_system?": "name or id", "name?": "new panel name"}),
        "mep_system_create": ("Create a duct or piping system of a given system type from the free connectors of given terminals / equipment "
                              "(only the connectors of the type's classification; others are listed); optional base equipment (its connector is the source, so the system also needs at least one other element).", {"kind": "duct | pipe", "system_type?": "e.g. Supply Air, Chilled Water Supply; default the type matching the connectors' classification",
                                                           "elements": IDS, "name?": "system name", "base_equipment?": "equipment id"}),
        "air_terminal_place": ("Place air terminals of a given type at points and a height above a level, with the airflow the engineer gives, "
                               "optionally each connected to a main duct above it (branch + tap / tee, as mep_connect; a main split for a tee is "
                               "followed to the next terminal). Face-based types are hosted on a reference plane facing down at that height.",
                               {"type": TYPE + " (air terminals)", "level": LEVEL, "points": "list of " + XY, "height": "terminal face height above the level",
                                "flows?": "L/s: one value, or one per point (the engineer's values)", "main?": "id of a duct above the points to connect to",
                                "branch_type?": "branch duct type; default the main's", "branch_diameter?": "branch size (round)",
                                "branch_width?": "", "branch_height?": ""}),
        "mep_system_add": ("Add elements to an existing duct or piping system (their free connectors of the system's classification; others are listed).",
                           {"system": "system id (mep_systems)", "elements": IDS}),
        "mep_system_remove": ("Remove elements from a duct or piping system (not its base equipment).", {"system": "system id (mep_systems)", "elements": IDS}),
        "mep_accessory_place": ("Insert duct accessories (dampers, fire dampers) or pipe accessories (valves) of the type the engineer gives into "
                                "existing straight ducts / pipes, at a point on the run or where the run crosses a given wall / slab (its centre "
                                "plane or mid-depth, so an opening already cut there does not matter; host or link). Revit splits the run, gives "
                                "the accessory the run's size and connects it; several items on one run follow its pieces. Nothing is chosen here: "
                                "type, fire rating and positions are the engineer's (mep_crossings finds the crossings).",
                                {"type": TYPE + " (duct or pipe accessories)",
                                 "items": "list of {run: duct / pipe id, point?: " + XYZ + " on the run ([x, y] is matched in plan), "
                                          "crossing?: id of the wall / floor / other element it passes through}: give point or crossing",
                                 "crossing_link?": "the link holding the crossing elements (from list_links)"}),
        "mep_insulation_add": ("Add duct / pipe insulation or duct lining of the type and thickness the engineer gives to ducts, pipes, their "
                               "fittings and accessories, or to a whole system's network. Elements that already have it are listed, or changed with replace.",
                               {"kind": "insulation | lining (ducts only)", "type": "insulation / lining type name or id (mep_insulation and list_types show them)",
                                "thickness": "the engineer's thickness", "elements?": IDS, "system?": "duct or piping system id (mep_systems): its ducts / pipes, fittings, accessories",
                                "replace?": "change the type and thickness of existing insulation; default false"}),
        "mep_insulation_remove": ("Remove the insulation or lining of the elements given, or of a system's network.",
                                  {"kind": "insulation | lining", "elements?": IDS, "system?": "duct or piping system id"}),
        "mep_run_create": ("Create straight ducts, pipes, cable trays or conduits between the points given, with the type, system and size given "
                           "(no fittings are added between runs).",
                           {"kind": "duct | pipe | cable_tray | conduit", "level": LEVEL, "runs": "list of {start: " + XYZ + ", end: " + XYZ + "} (z defaults to the level)",
                            "type?": "type name or id; default the first", "system?": "ducts and pipes: system type name; default the first",
                            "diameter?": "round ducts, pipes, conduits", "width?": "rectangular ducts, trays", "height?": "rectangular ducts, trays"}),
        "mep_flex_create": ("A flex duct or flex pipe through the points given (a spline), of the type, system and diameter given; with from / to it "
                            "starts / ends on an element's open connector (an air terminal, a fixture, the open end of a run), leaves along the "
                            "connector's direction and is connected to it.",
                            {"kind": "duct | pipe", "level": LEVEL, "points": "list of " + XYZ + " (z defaults to the level); with from / to, the connector is added as the first / last point",
                             "type?": "flex duct / flex pipe type name or id; default the first", "system?": "system type name; default the first",
                             "diameter?": "round flex ducts and flex pipes; default the type's", "width?": "rectangular flex ducts", "height?": "rectangular flex ducts",
                             "from?": "{element: id, classification?: e.g. SupplyAir}", "to?": "{element: id, classification?}"}),
        "mep_placeholder_create": ("Duct or pipe placeholders (single lines, no fittings, for early layout) of the type, system and size given: "
                                   "a path (consecutive segments joined at elbows) or separate runs.",
                                   {"kind": "duct | pipe", "level": LEVEL, "path?": "list of " + XYZ, "runs?": "list of {start, end}",
                                    "type?": "duct / pipe type (its routing preferences give the fittings when converted)", "system?": "system type name",
                                    "diameter?": "", "width?": "rectangular ducts", "height?": "rectangular ducts"}),
        "mep_slope_set": ("Re-slope existing straight pipes / ducts (a drainage run, a sloped duct) at the engineer's slope: the runs in flow "
                          "order along one path; the first run's upstream end keeps its height (or takes start_elevation) and every later end falls "
                          "by the slope times the plan distance. Fittings between them follow; reports each run's slope before / after and any "
                          "connection lost. Consecutive runs must connect directly or through fittings. Give each run once. Risers are left out.",
                          {"ids": "straight runs in flow order (upstream first)", "slope": "percent, the engineer's (2 = 2 %); negative rises",
                           "start_elevation?": "height of the first upstream end above the first run's reference level; moving a connected end works only if what it is connected to can follow (else Revit refuses the edit)",
                           "reverse?": "a single run: flow from its end 1 to end 0; default false"}),
        "mep_placeholder_convert": ("Convert duct and pipe placeholders into ducts and pipes with the fittings of each type's routing preferences.",
                                    {"ids?": "placeholder ids", "all?": "true: every placeholder in the model"}),
        "panel_schedule_create": ("Panel schedule views for the electrical panels / switchboards / data panels given, from the panel schedule "
                                  "template given (default Revit's for the panel); a panel that already has one keeps it (the template is applied). "
                                  "Optionally placed side by side on a sheet.",
                                  {"panels": "electrical equipment ids", "template?": "panel schedule template name or id",
                                   "sheet?": "sheet number, name or id to place the schedules on"}),
        "routing_preference_set": ("Change a pipe or duct type's routing preferences: the preferred junction, and the rules of one group "
                                   "(add at the end or at an index, remove by index, or replace the group). Parts as the engineer names them.",
                                   {"type": "pipe or duct type", "junction?": "tee | tap",
                                    "group?": "segments | elbows | junctions | crosses | transitions | unions | mechanical_joints | "
                                              "transitions_rect_round | transitions_rect_oval | transitions_oval_round | caps",
                                    "rules?": "list of {part: segment name (segments) or fitting type 'Family : Type', min_size?, max_size?, "
                                              "range?: all | none (default all), description?, index?}",
                                    "remove?": "rule indexes to remove (routing_preferences lists them)", "replace?": "default false: replace the whole group with 'rules'"}),
        "mep_sizes_set": ("Add or remove sizes: a pipe segment's sizes, duct sizes of a shape, a conduit standard's sizes (a new standard from "
                          "an existing one), cable tray sizes.",
                          {"domain": "pipe | duct | conduit | cable_tray", "segment?": "pipe: segment name", "shape?": "duct: round | rectangular | oval",
                           "standard?": "conduit: standard name", "based_on?": "conduit: existing standard to copy when 'standard' is new",
                           "add?": "list of {nominal, inner?, outer? (default nominal), bend_radius? (conduit, required), lists?, sizing? (default true)}",
                           "remove?": "nominal sizes to remove"}),
        "pipe_segment_create": ("A new pipe segment (material + schedule) with its sizes, roughness and description.",
                                {"material": "material name", "schedule": "pipe schedule type name", "create_schedule?": "default false: make the schedule type if missing",
                                 "sizes?": "list of {nominal, inner?, outer?, lists?, sizing?}", "copy_sizes_from?": "segment name whose sizes to start from",
                                 "roughness?": "length", "description?": ""}),
        "fluid_set": ("Create a fluid (optionally from another) or change its temperature table: density and viscosity per temperature.",
                      {"name": "fluid name", "based_on?": "fluid to copy for a new one", "temperatures?": "list of {temperature (°C), density (kg/m3), viscosity (Pa.s)}",
                       "remove?": "temperatures (°C) to remove", "clear?": "default false: remove every temperature first"}),
        "analytical_system_create": ("An analytical air system or water loop (Revit's systems analysis) with the engineer's equipment choices.",
                                     {"kind": "air | water", "name": "",
                                      "loop_type?": "water: ChilledWater | CondenserWater | HotWater | VRF", "chiller?": "water: AirCooled | WaterCooled",
                                      "condenser_loop?": "water: condenser water loop name",
                                      "fan?": "air: ConstantVolume | VariableVolume", "cooling_coil?": "air: None | ChilledWater | DirectExpansion",
                                      "heating_coil?": "air: None | ElectricResistance | Furnace | HotWater", "preheat_coil?": "air: as heating_coil",
                                      "heat_exchanger?": "air: None | Enthalpy | Sensible", "chilled_water_loop?": "air: loop name",
                                      "hot_water_loop?": "air: loop name", "preheat_loop?": "air: loop name"}),
        "zone_equipment_create": ("Zone equipment for systems analysis, with its type, behaviour, systems, coils and the spaces it serves.",
                                  {"name": "", "type?": "VAVBox | CAVBox | FourPipeFanCoil | ... (Revit's ZoneEquipmentHvacType)", "behavior?": "OnePerSpace | GroupSpaces",
                                   "air_system?": "analytical air system name", "chilled_water_loop?": "", "hot_water_loop?": "", "condenser_water_loop?": "", "vrf_loop?": "",
                                   "cooling_coil?": "", "heating_coil?": "", "spaces?": "space ids moved to this equipment"}),
        "systems_analysis_report": ("A systems analysis report view; run: true asks Revit to run the analysis in the background "
                                    "(needs an energy model; mep_analytical_systems shows when it is done).",
                                    {"name": "view name", "style?": "detailed | loads", "run?": "default false", "weather_file?": "full path (.epw), with run",
                                     "output_folder?": "full path, with run", "workflow?": "OpenStudio workflow file, with run"}),
        "hvac_loads_report": ("Revit 2027: an HVAC loads report view; run: true runs the heating and cooling loads analysis.",
                              {"name": "view name", "run?": "default false"}),
        "fabrication_config_set": ("Set the model's fabrication configuration (one installed on this PC, optionally a profile) and load or unload services.",
                                   {"configuration?": "configuration name (fabrication_info lists them)", "profile?": "profile name (default global)",
                                    "load?": "service names to load", "unload?": "service names to unload (not in use)"}),
        "fabrication_convert": ("Convert design ducts, pipes and fittings to fabrication parts of a loaded service (Revit's converter).",
                                {"elements": "duct / pipe / fitting ids", "service": "loaded service name or id"}),
        "fabrication_part_place": ("Place a fabrication part from a service button at a point (condition, or width and depth for a straight).",
                                   {"service": "loaded service", "palette": "palette name or index", "button": "button name, code or index",
                                    "level": LEVEL, "at": XYZ, "condition?": "condition index (default 0)", "width?": "", "depth?": "",
                                    "rotation?": "degrees", "justification?": "middle (default) | top | bottom"}),
        "fabrication_hanger_place": ("Place fabrication hangers on a horizontal fabrication straight at distances from one of its ends.",
                                     {"host": "fabrication straight id", "palette": "", "button": "hanger button", "service?": "default the host's",
                                      "distances": "list of distances from the end", "from_end?": "0 (default) or 1", "attach_to_structure?": "default false"}),
        "toposolid_import": ("A toposolid from a surveyor's LandXML surface or points file (CSV / TXT): the API's route in place of a "
                             "topography link. Points in the file's unit, shared coordinates by default.",
                             {"file": "full path (.xml LandXML, or .csv / .txt points)", "level": LEVEL, "type?": "toposolid type (default first)",
                              "surface?": "LandXML surface name (when the file has several)", "unit?": "m | mm | cm | ft | us_ft (LandXML: from the file)",
                              "order?": "points file columns: xyz (default) | yxz | pxyz | pyxz (p = point id)", "skip_lines?": "header lines to skip",
                              "coordinates?": "shared (default) | internal", "drop_duplicates?": "default false", "max_points?": "default 20000",
                              "name?": "written to Mark"}),
    },
    "Architecture": {
        "door_window_place": ("Doors or windows of the type given in walls: each at a point (projected onto the wall's line) or at a distance "
                              "along the wall from its start, with the sill or head height, flips and mark given. Without 'wall', the wall "
                              "through the point on the level given is used. Sizes come from the type; positions and heights are the architect's.",
                              {"type": TYPE + " (door or window)", "items": "list of {wall?: id, at?: " + XY + ", distance?: along the wall from its start, "
                               "level?: " + LEVEL + ", sill_height?, head_height?, flip_facing?, flip_hand?, mark?}",
                               "level?": "default level for items given by point only", "sill_height?": "for all items (or head_height)",
                               "head_height?": "for all items", "tolerance?": "how far the point may sit outside the wall, default 50 mm"}),
        "layered_type_create": ("A wall, floor, roof or ceiling type with the layers given (walls exterior to interior, others top to bottom): "
                                "function, material and thickness each; the core spans the structure layers unless 'core' says otherwise. "
                                "Made by duplicating a layered type of that kind; if_exists update gives an existing type the new layers.",
                                {"kind": "wall | floor | roof | ceiling", "name": "new type name",
                                 "layers": "list of {function: structure | substrate | insulation | membrane | finish1 | finish2, material?: name "
                                           "(default By Category), thickness (none for a membrane)}",
                                 "core?": "[first, last] layer number (1-based) of the core", "base_type?": "type to duplicate; default the first layered one",
                                 "if_exists?": "fail (default) | update"}),
        "area_plan_create": ("An area plan of a level in an existing area scheme (gross building by default; the API cannot create schemes).",
                             {"level": LEVEL, "scheme?": "area scheme name", "name?": "view name"}),
        "area_boundary": ("Area boundary lines in an area plan: the segments given, or one along each straight wall of the plan's level (or the walls "
                          "given) at the face the architect names (the building's outside / inside, found from the walls' outline, or a wall's "
                          "own exterior / interior side or centre), extended past the ends so corners close.",
                          {"view": "area plan name or id", "lines?": "list of " + SEGMENT, "from_walls?": "outside | inside (of the building) | exterior | interior (the wall's own sides, as drawn) | centre (instead of lines)",
                           "walls?": "with from_walls: only these wall ids"}),
        "area_create": ("Areas at the points given in an area plan, with names and numbers; warns about any not enclosed.",
                        {"view": "area plan name or id", "points": "list of " + XY, "names?": "one per point", "numbers?": "one per point"}),
        "ceiling_create": ("A ceiling from a closed outline on a level at the height given above it (holes, slope arrow as for floors).",
                           {"level": LEVEL, "boundary": "list of [x,y] corners", "type?": "ceiling type; default the first", "height?": "above the level, default 0",
                            "holes?": "list of outlines", "slope_arrow?": "{start: [x,y], end: [x,y]}", "slope?": "with slope_arrow: percent"}),
        "roof_create": ("A footprint roof from the outline given on a level: every edge at one slope, a slope per edge (null = flat edge), or "
                        "flat; with the overhang and base offset given. Reports the roof's top and bottom above the level.",
                        {"level": LEVEL, "footprint": "list of [x,y] corners", "type?": "roof type; default the first", "slope?": "degrees, every edge",
                         "slopes?": "degrees per edge in footprint order, null for a flat edge", "overhang?": "", "base_offset?": "from the level"}),
        "curtain_grid_set": ("On a straight curtain wall: vertical grid lines at distances along the wall, horizontal ones at heights above its base, "
                             "mullions of the type given on the new lines, and panel types at points (along, height).",
                             {"wall": "curtain wall id", "u?": "distances along the wall from its start", "v?": "heights above the wall base",
                              "mullion_type?": "mullion type for the new grid lines", "panels?": "list of {along, height, type: curtain panel type (or a door panel)}"}),
        "stairs_create": ("Stairs between two levels from the architect's numbers: total risers, tread depth, run width, and runs (start point, a point "
                          "it heads toward, risers in the run); each run is laid out risers - 1 treads long, rising from the risers before it; "
                          "landings join consecutive runs; optional railings. Built after the commit (Revit's stairs edit scope).",
                          {"base_level": LEVEL, "top_level": LEVEL, "risers": "total number of risers", "tread_depth": "", "width": "run width",
                           "runs": "list of {start: [x,y], toward: [x,y], risers}", "type?": "stairs type", "justification?": "center (default) | left | right",
                           "railing_type?": "add railings of this type", "railing_position?": "treads (default) | stringer"}),
        "railing_create": ("A railing along a path (open or closed polyline) on a level, or on stairs / a ramp.",
                           {"type?": "railing type; default the first", "level?": LEVEL + " (with path)", "path?": "list of [x,y] points",
                            "closed?": "default false", "base_offset?": "", "stairs?": "stairs or ramp id (instead of path)", "position?": "treads (default) | stringer"}),
        "slab_edge_create": ("Slab edges of the type given along a floor's top outer edges: all of them, or those nearest the points given.",
                             {"floor": "floor id", "type?": "slab edge type; default the first", "near?": "list of [x,y]: the edge nearest each"}),
        "wall_sweep_create": ("Wall sweeps or reveals (by the type's category) on walls: horizontal at a height above the base, or vertical at a "
                              "distance from the wall start; exterior or interior side.",
                              {"walls": IDS, "type": "wall sweep or reveal type", "height?": "horizontal: above the wall base", "vertical?": "default false",
                               "along?": "vertical: from the wall start", "side?": "exterior (default) | interior"}),
        "toposolid_create": ("A toposolid from survey points (x, y, z), optionally within an outline, on a level.",
                             {"level": LEVEL, "points": "list of [x, y, z]", "boundary?": "list of [x,y] corners", "type?": "toposolid type; default the first"}),
        "toposolid_subdivision_create": ("A sub-division of a toposolid (paths, lawns, paving) inside the loops given; Revit 2027 can give it its own type.",
                                         {"toposolid": "toposolid id", "boundary": LOOPS_DESC, "type?": "toposolid type (Revit 2027)"}),
        "building_pad_create": ("A building pad (cuts a topography surface) of the type given on a level, inside the loops given.",
                                {"level": LEVEL, "boundary": LOOPS_DESC, "type?": "building pad type; default the first", "offset?": "height above the level"}),
        "property_line_create": ("Revit 2027: a property line from closed loops (not in the Revit 2024 API).",
                                 {"boundary": LOOPS_DESC, "name?": ""}),
        "roof_edge_create": ("Fascias or gutters of the type given along a roof's eave edges (all, or those nearest the points given).",
                             {"roof": "roof id", "kind": "fascia | gutter", "type?": "fascia / gutter type", "near?": "list of " + XYZ}),
        "roof_extrusion_create": ("An extrusion roof: a profile [u, z] drawn in the vertical plane along x (or y) at 'at', extruded between "
                                  "the depths start and end; a reference plane is made for it.",
                                  {"level": LEVEL, "plane": "x | y", "at?": "plane position (y for plane x, x for plane y)",
                                   "profile": "list of [u, z]: along the plane, height above the level", "start": "", "end": "",
                                   "type?": "roof type", "plane_name?": "name for the reference plane"}),
        "curtain_system_create": ("A curtain system of the type given on the faces of a mass or generic model (vertical, top, sloped or all faces).",
                                  {"element": "mass / generic model id", "faces?": "vertical (default) | top | sloped | all", "type?": "curtain system type"}),
        "sketch_edit": ("Replace the sketch of an existing floor, roof, ceiling or other sketch-based element with new loops (Revit's sketch edit "
                        "mode; runs after the batch commits).",
                        {"element": "element id", "boundary": LOOPS_DESC + " at the sketch's own plane"}),
        "scope_box_assign": ("Assign a scope box (or none) to views and to grids / levels / reference planes.",
                             {"scope_box": "scope box name or id, or none", "views?": "view names or ids", "datums?": "grid / level / reference plane ids"}),
        "path_of_travel_create": ("Paths of travel (Revit's shortest route avoiding obstacles) in a floor plan, one per start / end pair.",
                                  {"view?": VIEW + " (a floor plan)", "runs": "list of {start: " + XY + ", end: " + XY + "}"}),
        "fill_pattern_create": ("A drafting or model fill pattern: parallel lines (hatch) or a crosshatch, at an angle and spacing.",
                                {"name": "", "target?": "drafting (default) | model", "kind?": "hatch (default) | crosshatch", "angle?": "degrees",
                                 "spacing": "line spacing", "spacing2?": "crosshatch second spacing"}),
    },
    "Rooms and spaces": {
        "room_create": ("Create rooms or MEP spaces at the points given, with the names and numbers given, or (all_regions) a room in every enclosed region "
                        "of a level that has none. Reports each one's area and warns about any that are not enclosed.",
                        {"kind?": "rooms (default) | spaces", "level": LEVEL, "points?": "list of " + XY, "names?": "one per point",
                         "numbers?": "one per point", "all_regions?": "default false: rooms in every enclosed region instead of points",
                         "phase?": "phase name (spaces at points, or rooms with all_regions)"}),
        "spaces_from_rooms": ("Create an MEP space for every placed room of a linked architectural model, on the host level at the same elevation, "
                              "with the room's name, number and height; the link is made room-bounding; regions that hold a space are skipped. Reports "
                              "spaces that are not enclosed.", {"link": "link instance id (list_links)", "levels?": "only these host levels",
                                                                 "room_bounding?": "default true", "level_tolerance?": "default 50", "phase?": "phase name", "max?": "default 2000",
                                                                 "regions_if_no_rooms?": "default true: when the link has no placed rooms, a space in every enclosed region of the matching host levels"}),
        "hvac_zone_create": ("Create an HVAC zone holding the given spaces (all on one level). Revit 2024: an HVAC zone. Revit 2027: a "
                             "space-based system zone of a system zone type (type; create_type: true makes the type, its set points "
                             "left at Revit's defaults for the engineer to set).",
                             {"spaces": "list of space ids", "name?": "zone name", "type?": "Revit 2027: system zone type name (needed when there are several)",
                              "create_type?": "Revit 2027: default false; true creates 'type' when missing"}),
        "space_airflow_set": ("Set spaces' design supply / return / exhaust airflow to the engineer's values (L/s); air_terminals compares them with "
                              "the terminals.", {"spaces": "list of space ids", "supply?": "L/s: one value or one per space", "return?": "", "exhaust?": ""}),
        "room_separation": ("Draw room (or space) separation lines on a level's plan.",
                            {"kind?": "rooms (default) | spaces", "level": LEVEL, "lines": "list of " + SEGMENT, "view?": "plan of that level; default the first floor plan"}),
    },
    "Analytical model and loads": {
        "analytical_member_create": ("Create an analytical member (Revit 2023+ analytical model) along a line or arc, optionally tied to its physical element.",
                                     {"start": XYZ, "end": XYZ, "mid?": XYZ + " a point on the arc", "role?": "beam (default) | column | girder | member | unset",
                                      "section?": TYPE + " (framing or column type)", "material?": "material name", "physical?": "id of the physical element to associate"}),
        "analytical_panel_create": ("Create an analytical panel from a flat outline (floor or wall), optionally tied to its physical element.",
                                    {"points": "list of " + XYZ + " corners in one plane", "role?": "floor | wall (default from the outline) | panel | unset",
                                     "thickness?": "", "physical?": "id of the physical element to associate"}),
        "load_case_create": ("Create a load case.",
                             {"name": "", "category": "dead | live | wind | snow | roof_live | accidental | temperature | seismic",
                              "nature?": "load nature name; default the category's (Dead, Live ...)", "create_nature?": "default false: add the nature when missing",
                              "number?": "case number", "if_exists?": "'skip' to accept an existing case of that name"}),
        "load_combination_create": ("Create a load combination from the cases and factors you give (no factors are chosen for you).",
                                    {"name": "", "components": "list of {case: load case or combination name, factor}",
                                     "type?": "combination (default) | envelope", "state?": "ultimate (default) | serviceability",
                                     "usages?": "load usage names (load_usage_create makes them)"}),
        "load_place": ("Place a point, line or area load with the values you give on an analytical member or panel (or a physical element with "
                       "an associated analytical one). Forces in global axes: kN (point), kN/m (line), kN/m2 (area); moments kN m (point), kN m/m (line).",
                       {"kind": "point | line | area", "load_case": "load case name", "host": "analytical member / panel id, or its physical element id",
                        "force": "[fx, fy, fz]", "moment?": "[mx, my, mz]", "point?": "point loads: " + XYZ + " on the member; default at_end",
                        "at_end?": "point loads: start (default) | end", "start?": "line loads: " + XYZ + " start of a part of the member; default all of it",
                        "end?": "line loads: " + XYZ, "points?": "area loads: list of " + XYZ + " corners of a region of the panel; default all of it"}),
        "analytical_release_set": ("Set the end releases of analytical members as the engineer gives them: fixed, pinned, bending_moment, "
                                   "or user with the released directions.",
                                   {"members": "analytical member ids", "end?": "start | end | both (default)",
                                    "release": "fixed | pinned | bending_moment | user",
                                    "fx?": "release 'user' only: true = released, false or missing = fixed", "fy?": "as fx",
                                    "fz?": "as fx", "mx?": "as fx", "my?": "as fx", "mz?": "as fx"}),
        "boundary_condition_create": ("Place a support on the analytical model as given: a point at an analytical member's end, a line along a "
                                      "member, or an area on an analytical panel. Presets fixed, pinned (translations fixed, rotations free), "
                                      "roller (only Z fixed); 'user' takes each direction. No springs.",
                                      {"kind": "point | line | area", "host": "analytical member id (point, line) or panel id (area)",
                                       "end?": "point: start | end", "condition": "fixed | pinned | roller | user",
                                       "x?": "condition 'user': fixed (default) | released", "y?": "as x", "z?": "as x",
                                       "rx?": "as x (point, line)", "ry?": "as x (point only)", "rz?": "as x (point only)"}),
        "analytical_link_create": ("Analytical links between analytical nodes (rigid links), of a link type the engineer names.",
                                   {"links": "list of {start, end: node id or " + XYZ + " at a node, type?: link type name}",
                                    "type?": "link type for every link (needed when the model has more than one)",
                                    "tolerance?": "distance from a point to its node; default 5 mm"}),
        "analytical_link_type_set": ("Make or change an analytical link type: fixity of each translation and rotation, as given.",
                                     {"name": "link type name", "duplicate_from?": "existing link type to copy when the name is new",
                                      "tx?": "fixed | released", "ty?": "as tx", "tz?": "as tx", "rx?": "as tx", "ry?": "as tx", "rz?": "as tx"}),
        "analytical_opening_create": ("An opening in an analytical panel, from a closed outline in the panel's plane.",
                                      {"panel": "analytical panel id", "points": "list of " + XYZ + " corners, inside the panel"}),
        "load_usage_create": ("Load usages (Analyze > Load Combinations > Usage) by name, to tag combinations.",
                              {"names": "list of names", "if_exists?": "fail (default) | skip"}),
        "load_nature_create": ("Load natures by name (Dead, Live ... are in the template).",
                               {"names": "list of names", "if_exists?": "fail (default) | skip"}),
    },
    "Steel connections": {
        "steel_connection_create": ("Place steel connections of the types the engineer chooses (loaded in the model) between the members given; "
                                    "or a generic connection. The connection's plates, bolts and welds come from its type; nothing is designed.",
                                    {"connections": "list of {members: ids (beams, columns, braces, plates), type?: connection type name, generic?: true, approval?: approval type}"}),
        "steel_connection_edit": ("Change steel connections: type, approval, members, or record the engineer's code check result.",
                                  {"ids": "connection ids", "type?": "", "approval?": "", "add_members?": "ids", "remove_members?": "ids",
                                   "code_checking?": "not_calculated | ok | failed"}),
        "steel_coping_set": ("Cope steel beams or columns around the cutters given (Modify > Cope), remove copes, or set the full list; "
                             "optionally the coping distance.",
                             {"ids": "steel beam / column ids to cut", "cutters?": "ids of the beams / columns that cut them (required for add and remove)",
                              "mode?": "add (default) | remove | set (replace the list; [] clears)", "distance?": "coping distance (clearance)"}),
    },
    "Coordination models": {
        "coordination_model_link": ("Revit 2027: link a Navisworks coordination model (.nwc / .nwd) from a local path, by shared coordinates or origin to origin.",
                                    {"path": "full path of the .nwc / .nwd", "positioning?": "shared (default) | origin"}),
        "coordination_model_manage": ("Revit 2027: reload, reload from another file, or unload a coordination model.",
                                      {"model": "coordination model name or type id", "action": "reload | reload_from | unload", "path?": "reload_from: the new file"}),
        "coordination_model_override": ("Revit 2027: in a view, show / hide a coordination model (or one of its categories), colour it, or set its transparency.",
                                        {"model": "name or type id", "view?": VIEW, "category?": "a category inside the model (coordination_models lists them)",
                                         "visible?": "", "color?": "[r, g, b] or #rrggbb", "transparency?": "0-100 (whole model)"}),
    },
    "Links": {
        "cad_link": ("Link (or import) a DWG / DXF file.",
                     {"path": "full path of the .dwg / .dxf", "mode?": "link (default) | import", "view?": VIEW,
                      "this_view_only?": "default false (visible in all views)", "placement?": PLACEMENT,
                      "cad_units?": "auto (default) | mm | cm | m | ft | in - give them when the DWG is unitless",
                      "colors?": "preserve (default) | black_white | invert", "visible_layers_only?": "default false", "pin?": "default true"}),
        "revit_link": ("Link another Revit model.", {"path": "full path of the .rvt", "placement?": PLACEMENT, "pin?": "default true"}),
        "link_reload": ("Reload a Revit link or a linked CAD file, or reload it from another file (change its path). Runs after the commit "
                        "(Revit reloads in its own transaction): a dry run only checks.",
                        {"link": "Revit link (instance id, type id or file name) or linked CAD file id, from list_links",
                         "path?": "reload from this file instead (.rvt for a Revit link, .dwg / .dxf for CAD)"}),
        "link_unload": ("Unload a Revit link (moved shared positions are not saved back to it). Runs after the commit; a dry run only checks. "
                        "Revit's API cannot unload CAD links.",
                        {"link": "Revit link (instance id, type id or file name)",
                         "for?": "everyone (default) | me: unload only for you in a workshared model"}),
        "link_set": ("Change a link: pin / unpin it, overlay or attachment, relative or absolute path, room-bounding (its walls, floors, "
                     "ceilings bound this model's rooms and spaces).",
                     {"link": "Revit link (instance id, type id or file name) or linked CAD file id",
                      "pinned?": "true / false", "attachment?": "overlay | attachment (Revit links)",
                      "path_type?": "relative | absolute (Revit links)", "room_bounding?": "true / false (Revit links; for all instances of the link type)"}),
    },
    "Coordination views": {
        "view_3d_set": ("Set a 3D view's section box (a box, or around elements plus a margin), turn it off, set the camera "
                        "(eye, target, up), lock or unlock the view, and zoom the window to a box after the commit.",
                        {"view?": "3D view name or id; default: the active view",
                         "section_box?": "{min: " + XYZ + ", max: " + XYZ + "} (model coordinates)",
                         "around?": IDS + ": the section box fits these elements", "margin?": "with around: added on every side",
                         "section_box_off?": "true: hide the section box", "eye?": XYZ + ": camera position", "target?": XYZ + ": point looked at",
                         "up?": "[x,y,z] up direction, default [0,0,1]", "lock?": "true: save orientation and lock (isometric only); false: unlock",
                         "zoom?": "true: zoom to the section box set here; or {min, max}"}),
        "view_temporary": ("Temporary hide / isolate in a view (Revit's sunglasses tool), by elements or by categories, or reset it. "
                           "Not saved with the model.",
                           {"mode": "isolate | hide | reset", "view?": VIEW, "ids?": IDS, "categories?": CATEGORY_LIST}),
        "view_visibility_set": ("Per view or view template: workset visibility and how Revit links display (by host view, or by a view "
                                "of the link), or reset a link back to by host view.",
                                {"view?": "view or view template name or id; default: the active view",
                                 "views?": "list of views / view templates (instead of view)",
                                 "worksets?": "{workset name: visible | hidden | use_global}",
                                 "links?": "{link (instance id, type id or file name): {mode: by_host_view | by_linked_view, "
                                           "linked_view?: a view name in the link (by_linked_view), all_instances?: true to set it on the link type}}",
                                 "links_reset?": "list of links whose overrides are removed"}),
        "workset_default_visibility_set": ("A workset's 'Visible in all views' setting (Manage Worksets).",
                                           {"worksets": "{workset name: true | false}"}),
        "analysis_display": ("Show values the engineer gives as analysis results in a view (Revit Analysis Visualization Framework): "
                             "at points (markers) or on element faces (coloured surface). The values are drawn, never computed.",
                             {"name": "result name (one per view; repeat calls add to it)", "view?": VIEW,
                              "points?": "[{at: " + XYZ + ", value: number}]",
                              "elements?": "[{id, value, faces?: top (default, upward faces) | all}]",
                              "unit?": "unit label for the legend, e.g. kN/m2", "description?": "legend description",
                              "style?": "{name, kind?: colored_surface | markers, min_color?: [r,g,b], max_color?: [r,g,b], "
                                        "legend?: true, labels?: true (markers), marker_size?, grid_lines?: false}; an existing style by name is reused"}),
        "analysis_display_clear": ("Remove all analysis results from a view.", {"view?": VIEW}),
        "site_location_set": ("The project's site location: latitude / longitude (degrees), time zone, place name, geographic "
                              "coordinate system. It does not move the model or the shared coordinates.",
                              {"latitude?": "degrees, -90 to 90 (with longitude)", "longitude?": "degrees, -180 to 180",
                               "match_city?": "default false; true lets Revit match a city and time zone (Revit 2027)",
                               "time_zone?": "hours from UTC, e.g. 4", "place?": "place name text",
                               "coordinate_system?": "geographic coordinate system id, e.g. UTM84-40N"}),
    },
    "Export and save": {
        "export_dwg": ("Export views / sheets to DWG (one file per view, named by name_template).",
                       {"folder": FOLDER, "overwrite?": OVERWRITE, "views?": VIEWS, "view?": ONE_VIEW, "sheets?": SHEETS,
                        "name_template?": NAME_TEMPLATE, "setup?": "a saved DWG export setup (export_setup_create); default Revit's default options",
                        "version?": "AutoCAD version: 2007 | 2010 | 2013 | 2018 (a setup does not keep it)"}),
        "export_ifc": ("Export the model to IFC.", {**EXPORT, "version?": "IFC2x3CV2 (default), IFC4, IFC2x3, IFC4RV, ...", "view?": "export only what this view shows"}),
        "export_pdf": ("Export views / sheets to PDF: one combined file, or one file per sheet named by name_template.",
                       {**EXPORT, "views?": VIEWS, "view?": ONE_VIEW, "sheets?": SHEETS,
                        "combine?": "default true, or false when name_template is given",
                        "name_template?": NAME_TEMPLATE, "setup?": "a saved PDF export setup (export_setup_create); its paper, colour, zoom ... are used"}),
        "export_setup_create": ("A saved PDF or DWG export setup with the options given (used by export_pdf / export_dwg setup, and in Revit's export dialogs).",
                                {"kind": "pdf | dwg", "name": "setup name", "if_exists?": "fail (default) | replace",
                                 "paper?": "pdf: default | iso_a0 .. iso_a4 | iso_b1 .. | ansi_a .. | arch_a ..", "orientation?": "pdf: auto | landscape | portrait",
                                 "color?": "pdf: color | grayscale | black_white", "raster_quality?": "pdf: low | medium | high | presentation",
                                 "zoom?": "pdf: percentage", "fit_to_page?": "pdf: true", "placement?": "pdf: center | lower_left",
                                 "combine?": "pdf", "halftone_thin_lines?": "pdf", "always_raster?": "pdf", "mask_coincident_lines?": "pdf", "links_in_blue?": "pdf",
                                 "hide_crop_boundaries?": "pdf", "hide_scope_boxes?": "pdf, dwg", "hide_reference_planes?": "pdf, dwg", "hide_unreferenced_tags?": "pdf, dwg",
                                 "version?": "dwg: refused (a DWG setup does not keep the AutoCAD version; give it to export_dwg)", "shared_coordinates?": "dwg", "merged_views?": "dwg",
                                 "colors?": "dwg: index | true_color | true_color_per_view", "units?": "dwg: default | mm | cm | m | inch | foot",
                                 "solids?": "dwg: polymesh | acis", "layer_standard?": "dwg: aia | iso13567 | cp83 | bs1192"}),
        "print_setting_create": ("A saved print setting (Print Setup) for a printer: paper, orientation, zoom, placement, colour, quality, hidden lines, hide options.",
                                 {"name": "setting name", "printer?": "printer name as Windows shows it; default the current one", "if_exists?": "fail (default) | replace",
                                  "paper?": "a paper size of that printer (e.g. A3)", "orientation?": "landscape | portrait", "zoom?": "percentage", "fit_to_page?": "true",
                                  "placement?": "center | lower_left", "color?": "color | grayscale | black_white", "raster_quality?": "low | medium | high | presentation",
                                  "hidden_lines?": "vector | raster", "hide_crop_boundaries?": "", "hide_scope_boxes?": "", "hide_reference_planes?": "",
                                  "hide_unreferenced_tags?": "", "links_in_blue?": "", "halftone_thin_lines?": ""}),
        "print": ("Print a sheet set or sheets / views on a printer with a saved print setting: to a file in a folder, or (confirm: true) to paper.",
                  {"printer": "a real printer or plotter, name as Windows shows it; virtual PDF / XPS printers (and names with PDF, XPS, OneNote or Fax) are refused: they open their own Save dialog, which blocks Revit; use export_pdf for PDF", "sheet_set?": "a saved sheet set", "sheets?": SHEETS, "views?": VIEWS, "view?": ONE_VIEW + " (default when nothing else is given)",
                   "setting?": "a saved print setting", "folder?": FOLDER + " (print to file)", "name?": "file name without extension; default the model name",
                   "extension?": "default .prn", "combined?": "default true: one file", "overwrite?": OVERWRITE,
                   "confirm?": "true to send the job to a real printer (no folder)"}),
        "export_nwc": ("Export to Navisworks (.nwc); needs the Navisworks exporter installed.", {**EXPORT, "view?": "a 3D view; default: the whole model"}),
        "export_image": ("Export views to PNG images.", {**EXPORT, "views?": VIEWS, "view?": ONE_VIEW, "sheets?": SHEETS,
                                                         "width_px?": "default 2000"}),
        "export_dwf": ("Export views / sheets to DWF: one merged file, or one file per view named by name_template.",
                       {**EXPORT, "views?": VIEWS, "view?": ONE_VIEW, "sheets?": SHEETS, "merged?": "default true",
                        "name_template?": NAME_TEMPLATE}),
        "export_fbx": ("Export a 3D view to FBX.", {**EXPORT, "view?": "a 3D view; default the active view"}),
        "export_gbxml": ("Export the model to gbXML from its building elements with the model's Energy Settings; an energy analysis model it needs "
                         "is made for the export and rolled back (the model is not changed).", {**EXPORT}),
        "export_dgn": ("Export views / sheets to DGN, one file per view.",
                       {"folder": FOLDER, "overwrite?": OVERWRITE, "views?": VIEWS, "view?": ONE_VIEW, "sheets?": SHEETS,
                        "name_template?": NAME_TEMPLATE,
                        "setup?": "a DGN export setup saved in the model; default: Revit's defaults, then the model's setups (the one used is reported)",
                        "seed?": "full path of a .dgn seed file (needed when the model has no DGN setup and Revit's defaults fail)"}),
        "export_step": ("Revit 2027: export what a 3D view shows to STEP (.stp).", {"folder": FOLDER, "name?": "default: the model name",
                                                                                   "view?": "3D view; default the active 3D view, else {3D}",
                                                                          "protocol?": "STEP application protocol, default Revit's", "overwrite?": OVERWRITE}),
        "export_schedule": ("Export a schedule to CSV.", {"schedule": "schedule name or id", "folder": FOLDER, "name?": "default: the schedule name", "overwrite?": OVERWRITE}),
        "save": ("Save the model.", {}),
        "save_as": ("Save the model under a new path (not for workshared models).", {"path": "full path ending in .rvt", "overwrite?": OVERWRITE}),
        "export_obj": ("Export what a 3D view shows to OBJ (mesh).", {**EXPORT, "view?": "3D view; default the active 3D view, else {3D}",
                                                                     "unit?": "default | mm | cm | m | inch | foot", "resolution?": "coarse | medium (default) | fine"}),
        "export_stl": ("Export what a 3D view shows to STL (mesh).", {**EXPORT, "view?": "3D view", "unit?": "default | mm | cm | m | inch | foot",
                                                                     "resolution?": "coarse | medium (default) | fine", "binary?": "default true", "color?": "default false"}),
        "export_sat": ("Export model views to SAT (ACIS solids), one file per view.", {**EXPORT, "views?": VIEWS, "view?": ONE_VIEW}),
        "export_dwfx": ("Export views / sheets to DWFx, merged into one file or one per view.",
                        {"folder": FOLDER, "overwrite?": OVERWRITE, "name?": "merged file name", "views?": VIEWS, "view?": ONE_VIEW, "sheets?": SHEETS,
                         "merged?": "default true", "name_template?": NAME_TEMPLATE}),
        "export_dxf": ("Export views / sheets to DXF, one file per view.",
                       {"folder": FOLDER, "overwrite?": OVERWRITE, "views?": VIEWS, "view?": ONE_VIEW, "sheets?": SHEETS,
                        "name_template?": NAME_TEMPLATE, "version?": "AutoCAD version (Revit's ACADVersion names), default Revit's"}),
        "guard_set": ("Quality gate for sync or save on this PC: the engineer's checks with allowed counts; warn records and tells, block "
                      "cancels the sync / save. Written after the commit.",
                      {"on": "sync | save", "mode": "off | warn | block",
                       "checks?": "{warnings_over | unplaced_rooms | not_enclosed_rooms | unplaced_spaces | not_enclosed_spaces | cad_imports | in_place_over: allowed count}",
                       "test?": "default false: also report what the checks find in the active model now"}),
    },
}


def _flatten(groups: dict[str, Group]) -> Group:
    flat: Group = {}
    for group in groups.values():
        for name, entry in group.items():
            assert name not in flat, f"{name} is listed twice"
            flat[name] = entry
    return flat


READ_ACTIONS: Group = _flatten(READ_GROUPS)
EDIT_OPS: Group = _flatten(EDIT_GROUPS)

WORKSHARE_NOTE = (
    "These talk to the central model, cannot be undone and have no dry run, so each is its own action (never inside edit). "
    "They need the same one-time edit permission. sync_with_central and relinquish also need confirm: true: ask the user "
    "first, every time. Revit then shows its own Yes/No dialog for that one action: the first call returns permission "
    "'not granted'; after the user clicks Yes, send the same request again within 5 minutes. "
    "Pass document_id from ping to make sure the right model is synced."
)
WORKSHARE_GROUPS: dict[str, Group] = {
    "Worksharing": {
        "sync_with_central": ("Synchronize the active workshared model with its central (server or Autodesk Docs): send your changes, "
                              "receive others', relinquish by choice. Reports what you held before and after.",
                              {"confirm": "true, after the user agreed to this sync", "comment?": "sync comment",
                               "relinquish?": "all (default) | borrowed (elements only, keep worksets) | none",
                               "compact?": "default false", "save_local?": "default true: save the local file before and after (always on for cloud models, Revit requires it)",
                               "document_id?": "documentId from ping", "operation_id?": "request ID"}),
        "reload_latest": ("Bring other users' synced changes into this model (no changes are sent).",
                          {"document_id?": "documentId from ping", "operation_id?": "request ID"}),
        "relinquish": ("Give back what you hold in the central model without synchronising (only what is not modified locally).",
                       {"confirm": "true, after the user agreed", "what?": "all (default) | borrowed (elements) | worksets",
                        "document_id?": "documentId from ping", "operation_id?": "request ID"}),
        "checkout": ("Take ownership of elements and / or worksets in the central model before editing them.",
                     {"ids?": IDS, "worksets?": "workset names", "document_id?": "documentId from ping", "operation_id?": "request ID"}),
        "local_create": ("Make a new local file of a file-server central model for this user (the central is only read). Not for cloud models.",
                         {"target": "full path of the new local (.rvt)", "central?": "central file path; default the active model's central",
                          "overwrite?": "default false", "document_id?": "documentId from ping", "operation_id?": "request ID"}),
    },
}
WORKSHARE_ACTIONS: Group = _flatten(WORKSHARE_GROUPS)

# --------------------------------------------------------------------------- rendering

EDIT_PARAMS = {"operations": "list of edit operations", "document_id?": "documentId from ping: refuse if another model is active",
               "operation_id?": "request ID (generated when omitted); reuse only for an identical retry", "dry_run?": "bool",
               "units?": "mm (default) | cm | m | ft | in"}

UNITS_NOTE = (
    "UNITS: every length and coordinate you send or receive is in millimetres unless params.units says otherwise "
    "(mm | cm | m | ft | in; for an edit it applies to the whole batch). Take-off lengths are metres, areas m2, volumes m3, "
    "rebar weight kg, angles degrees. Coordinates are relative to the Revit internal origin; z defaults to the level."
)

NO_DESIGN_NOTE = (
    "NO DESIGN: this tool models, reads and documents; it never designs. Engineering values (bar counts, spacings, cover, "
    "anchorage, laps, bend lengths, end zones, joist spacing, member sizes) come from the user or their design; never invent "
    "them or apply a design code. If one is missing, ask the user for it."
)


def _signatures(groups: dict[str, Group], summaries: bool = True) -> list[str]:
    """One heading per group, one line per entry: '- name(param, param?): summary' (or without the summary)."""
    out: list[str] = []
    for title, group in groups.items():
        out.append(f"[{title}]")
        for name, (summary, params) in group.items():
            line = f"- {name}({', '.join(params)})" if params else f"- {name}"
            out.append(f"{line}: {summary}" if summaries else line)
    return out


def description_detail() -> str:
    """How much the tool description spells out: 'compact' (default: names and parameter names only; what each does
    comes from action='help') or, with REVIT_MCP_DESCRIPTION=full, every action and edit operation with its summary
    and parameter descriptions (about three times the text, carried by every conversation)."""
    return "full" if os.environ.get("REVIT_MCP_DESCRIPTION", "").strip().lower() == "full" else "compact"


COMPACT_NOTE = (
    "The lists below give names and parameter names only. Before the first use of an action or edit operation in a "
    "conversation, call action='help' with topic=<name>, a list of names or a [group] title: it returns what it does "
    "and what every parameter means. Do not guess a parameter's format."
)


# Actions with effects outside the model (G46): they open, close or create models, change the selection, the view,
# session graphics, watches or the Revit the server talks to, ask the user to pick, or write report files. In the
# three-tool surface (REVIT_MCP_TOOLS=three) they go through revit_session, so revit_read can honestly claim
# readOnlyHint. Model changes stay in revit_edit.
SESSION_READ_ACTIONS = ("show_elements", "canvas_markers", "canvas_markers_clear", "model_open", "model_close", "model_new",
                        "batch_read", "pick", "watch_start", "watch_changes", "watch_stop", "preview_show", "preview_clear",
                        "cancel")
SESSION_LOCAL_ACTIONS = ("qs_report", "mep_report", "room_report", "bbs_report", "params_to_excel", "excel_template",
                         "select_revit")
SESSION_ACTIONS = frozenset(SESSION_READ_ACTIONS + SESSION_LOCAL_ACTIONS)
LOCAL_EDIT_NAMES = ("params_from_excel", "excel_to_model")


def _split_groups(groups: dict[str, Group], session: bool) -> dict[str, Group]:
    """The read groups with only the session actions (session=True) or only the pure reads."""
    out: dict[str, Group] = {}
    for title, group in groups.items():
        kept = {k: v for k, v in group.items() if (k in SESSION_ACTIONS) == session}
        if kept:
            out[title] = kept
    return out


def tool_description(mode: str = "all") -> str:
    """Text Claude sees for the MCP tool. mode: 'all', 'read' or 'edit' (one and two tools); 'pure' and 'session'
    (the read tools of the three-tool surface)."""
    full = description_detail() == "full"
    out: list[str] = []
    if mode in ("pure", "session"):
        session = mode == "session"
        out.append(("Revit session and files (no model changes): open, close or create models and batch-read files, select "
                    "and zoom, in-canvas markers and previews, watches, picks, which Revit receives the calls, and report "
                    "workbooks written on this computer (an existing file is replaced only with overwrite: true). "
                    if session else
                    "Read the model open in Autodesk Revit on this computer: nothing in Revit or on disk is changed "
                    "(selection, views, files and models are handled by revit_session; model changes by revit_edit). ")
                   + "Call with action=<name> and params={...}. Parameters ending in ? are optional. "
                   + ("revit_read's action='help' lists every action with its summary; with topic=<name> it returns every parameter description."
                      if session else "action='help' lists every action with its summary; with topic=<name> it returns every parameter description."))
        out.append(UNITS_NOTE)
        out.append(NO_DESIGN_NOTE)
        if not full:
            out.append(COMPACT_NOTE.replace("call action='help'", "call revit_read's action='help'") if session else COMPACT_NOTE)
        out.append("\nSESSION ACTIONS" if session else "\nREAD ACTIONS")
        out += _signatures(_split_groups(READ_GROUPS, session), full)
        local = {k: v for k, v in LOCAL_ACTIONS.items() if k not in LOCAL_EDIT_NAMES and (k in SESSION_ACTIONS) == session}
        out += _signatures({"Reports and Revit sessions" if session else "Help": local})
        return "\n".join(out)
    if mode in ("all", "read"):
        out.append("Work with the model open in Autodesk Revit on this computer. Call with action=<name> and params={...}. "
                   "Export actions write files. Session and selection actions change application state. "
                   "Parameters ending in ? are optional. action='help' lists every action with its summary; "
                   "with topic=<name> it returns every parameter description.")
        out.append(UNITS_NOTE)
        out.append(NO_DESIGN_NOTE)
        if not full:
            out.append(COMPACT_NOTE)
        out.append("\nREAD ACTIONS")
        out += _signatures(READ_GROUPS, full)
        out += _signatures({"Help": {k: v for k, v in LOCAL_ACTIONS.items()
                                      if mode == "all" or k not in ("params_from_excel", "excel_to_model")}})
    if mode in ("all", "edit"):
        if mode == "edit":
            out.append(UNITS_NOTE)
            out.append(NO_DESIGN_NOTE)
            if not full:
                out.append(COMPACT_NOTE.replace("call action='help'", "call the read tool's action='help'"))
        out.append("\nEDIT ACTION\n- edit(" + ", ".join(EDIT_PARAMS) + "): " + EDIT_ACTION)
        if mode == "edit":
            out.append("To close a bridge-owned inactive document and discard changes, pass document_id and discard_changes=true.")
            out += _signatures({"Excel edits (pass name as excel_action)": {
                name: LOCAL_ACTIONS[name] for name in ("params_from_excel", "excel_to_model")}})
        out.append("\nWORKSHARING ACTIONS (own actions, not edit operations): " + WORKSHARE_NOTE)
        if mode == "edit":
            out.append("Pass the name as worksharing_action and its arguments as worksharing_params.")
        out += _signatures(WORKSHARE_GROUPS)
        out.append("\nEDIT OPERATIONS (each is {op: name, ...})")
        out += _signatures(EDIT_GROUPS, full)
        out.append("\nElements are addressed by the 'id' the read actions return; levels, views, sheets and types by name. "
                   "Types must exist in the model (list_types; family_load / type_duplicate add more). Before a large edit, "
                   "read the relevant lists, then send ONE batch; later operations of a batch can use levels and types made "
                   "by earlier ones.")
    return "\n".join(out)


def op_keys(name: str) -> set[str]:
    """Every key an edit operation of this name may carry (the catalogue's parameters, without the '?' marks)."""
    return {key.rstrip("?") for key in EDIT_OPS[name][1]} | {"op"}


def help_index() -> dict:
    """help without a topic: every name by group with its summary, and how to ask for the parameters.
    The whole catalogue with every parameter (topic 'all') is about two and a half times this size."""
    def names(groups: dict[str, Group]) -> dict:
        return {title: {name: summary for name, (summary, _) in group.items()} for title, group in groups.items()}

    return {"how": "This lists names and summaries only. For parameters call help with topic=<name>, a list of up to 40 "
                   "names, a group title (e.g. 'Quantities'), 'edit', or 'all' (everything; large).",
            "units": UNITS_NOTE, "noDesign": NO_DESIGN_NOTE,
            "readActions": names(READ_GROUPS),
            "localActions": {name: summary for name, (summary, _) in LOCAL_ACTIONS.items()},
            "edit": {"summary": EDIT_ACTION, "params": EDIT_PARAMS},
            "editOperations": names(EDIT_GROUPS),
            "worksharing": {"note": WORKSHARE_NOTE, "actions": {name: summary for name, (summary, _) in WORKSHARE_ACTIONS.items()}}}


def help_data(topic: str | list[str] | None = None) -> dict:
    def full(entries: Group) -> dict:
        return {name: {"summary": summary, "params": params} for name, (summary, params) in entries.items()}

    edit = {"summary": EDIT_ACTION, "params": EDIT_PARAMS}
    if isinstance(topic, list):
        if not topic or len(topic) > 40 or any(not isinstance(t, str) or not t.strip() for t in topic):
            raise ValueError("topic must be a name or a list of 1 to 40 names.")
        merged: dict = {}
        for one in topic:
            merged.update(help_data(one))
        return merged
    if topic is not None and not isinstance(topic, str):
        raise ValueError("topic must be a name or a list of names.")
    if topic is not None:
        topic = topic.strip().strip("[]")
        if topic == "all":
            topic = None
    if topic is not None:
        # a group title as the tool description prints it, e.g. 'Quantities' or 'Model QA'
        for groups, kind in ((READ_GROUPS, "read actions"), (EDIT_GROUPS, "edit operations (use inside action 'edit')"),
                             (WORKSHARE_GROUPS, "worksharing actions")):
            for title, group in groups.items():
                if title.casefold() == topic.casefold() and topic not in READ_ACTIONS and topic not in EDIT_OPS:
                    return {title: {"kind": kind, "entries": full(group)}}
    if topic is None:
        return {"units": UNITS_NOTE, "noDesign": NO_DESIGN_NOTE, "readActions": full(READ_ACTIONS), "localActions": full(LOCAL_ACTIONS),
                "edit": edit, "editOperations": full(EDIT_OPS), "worksharing": {"note": WORKSHARE_NOTE, "actions": full(WORKSHARE_ACTIONS)}}
    if topic == "edit":
        return {"edit": {**edit, "operations": full(EDIT_OPS)}}
    for entries, kind in ((READ_ACTIONS, "action"), (LOCAL_ACTIONS, "action"), (WORKSHARE_ACTIONS, "worksharing action (changes the central model)"),
                          (EDIT_OPS, "edit operation (use inside action 'edit')")):
        if topic in entries:
            summary, params = entries[topic]
            return {topic: {"summary": summary, "params": params, "kind": kind}}
    raise ValueError(f"Unknown help topic '{topic}'.")
