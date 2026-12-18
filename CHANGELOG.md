# Changelog






## 0.67.1 - 2026-12-18

Fixes from the strict code audit of 0.67.0 (report AUDIT_revit_mcp_0.67.0.md). No new actions or operations.
- Edit operations no longer clamp out-of-range whole numbers silently: a panel slot, wire count, hot / neutral / ground
  conductors, scale, array count, columns, parts, hook angles and stairs numbers outside their range are refused with
  the allowed range (Args.IntStrict). Before, slot 0 became slot 1 without a word.
- MCP protocol: a request that is not valid JSON-RPC 2.0 (params not an object, wrong jsonrpc) but has an id is now
  answered with -32600 Invalid Request instead of no answer. Nothing is written to stdout except protocol messages.
- MCP resources: errors are returned as JSON-RPC errors (-32002 unknown resource, -32603 Revit not reachable) instead of
  an error text inside the resource; the warnings resource now sends "limit" (it sent "max", which was ignored).
- revit_edit schema: units, excel and worksharing actions are enums, so a wrong value is refused before Revit is called.
  help all and model_close results are no longer cut by the output cap.
- toposolid_import: the file path goes through the allowed_roots.txt check like every other file.
- Quality gates: Save As into the scratch folder (model_new) is no longer cancelled by the save guard; a malformed limit
  in guards.json is logged and skipped instead of breaking the guard.
- Receipts: a failure of the Activity pane no longer turns a committed edit into an error.
- Watch: the trial commit of a dry run no longer reports changes to the watch list.
- Built for Revit 2024 and 2027 (0 warnings). The add-in fixes are not yet live-tested in Revit.

## 0.67.0 - 2026-12-18

Gap report build 3 (Mohamed 2026-12-18: "go for G11 to G15, g44, g45, g48, g40, g38, complete g27 & g23"). Versions
0.61.0 to 0.67.0 were built together and live tested together (tests/live_v067.py). Every size, rule, limit and name
comes from the engineer; Revit's own engines size, route and analyse. Live: Revit 2024 79/79, Revit 2027 79/79.
- G48 (MCP layer): seven MCP resources (revit://model/info, model/levels, view/active, model/warnings, model/sheets,
  model/worksets, session/activity) and eight prompts (clash_review, rebar_beam_schedule, hvac_route_from_ahu,
  room_data_round_trip, sheet_publish, model_health_review, electrical_circuit_drafting, site_from_survey) in
  server/mcp_extras.py. The stdio test now expects the prompts and resources capabilities.
- G27 completed: Revit 2024 now has viewport_align (anchors are points of the viewport box; view_origin stays 2027 only)
  and annotation_align (edges from each annotation's extent; tags move their heads and keep their leader ends, text
  notes move their origin). On both years viewport_align also moves schedules placed on sheets (kind "schedule").
  The schedule anchor property of the API is internal, so schedules align by their box. On 2027, corner anchors of a
  viewport are crop-region points: the view's crop must be on.
- mep_size_calc: a fixed height / width is matched against the model's duct sizes of that shape (Revit needs the list).

## 0.66.0 - 2026-12-18

- G44 quality gates on sync and save: guard_set {on sync|save, mode off|warn|block, checks {name: allowed count}, test?}
  stores the engineer's checks for this PC (%LOCALAPPDATA%\RevitMcpBridge\guards.json). Checks: warnings_over,
  unplaced_rooms, not_enclosed_rooms, unplaced_spaces, not_enclosed_spaces, cad_imports, in_place_over. Block cancels
  the sync / save (Revit's own cancel); warn shows a dialog when the save came from a person, never during an MCP call.
  guard_status read: settings, the checks run now (run: true, active gates only) and the recent gate results.
- G45 Revit UI hooks: a dockable "MCP Activity" pane (ribbon button MCP Activity) listing every MCP edit as it
  completes or fails; on Revit 2027 an "MCP bridge" submenu in the canvas context menu (show activity, allow edits,
  stop editing). Revit 2027's toast API is internal, so there are no toasts.

## 0.65.0 - 2026-12-18

- G23 completed: toposolid_import builds a toposolid from a LandXML surface (points are N E Z; a file with several
  surfaces needs 'surface') or a points file (.csv / .txt; unit, column order xyz / yxz / pxyz / pyxz, skip_lines),
  in shared (default) or internal coordinates, with drop_duplicates and max_points. The topography link API is
  internal (TopographyLink.Create), so a link cannot be created; topography_link_reload now points to this operation.

## 0.64.0 - 2026-12-18

- G38 workshare administration: worksharing_enable (after the commit; levels / grids and default workset names),
  workset_rename, workset_delete (Revit's CanDeleteWorkset first; elements move to another workset or are deleted;
  inside the batch, one Undo step) and the local_create action (a new local file from a file-server central, with
  overwrite guard; a file that is not a Revit model is refused by name).
- G40 more exports: export_obj and export_stl (from a 3D view; unit and resolution, STL binary and colour), export_sat
  (model views, sheets refused), export_dwfx (merged or one per view) and export_dxf (DXF version). USD export options
  are not in the Revit 2027.4 API.

## 0.63.0 - 2026-12-18

- G15 fabrication: fabrication_info read (configurations installed on this PC, the model's configuration, services and
  their buttons), fabrication_config_set (configuration, profile, load / unload services), fabrication_convert (design
  ducts / pipes to fabrication parts of a service), fabrication_part_place (a button on a level at a point, with
  condition or width / depth, rotation, justification) and fabrication_hanger_place (hangers on a fabrication part at
  distances, optionally attached to structure). The test PC has no fabrication configuration installed, so only the
  reads and refusals were tested live.

## 0.62.0 - 2026-12-18

- G13 sizing: mep_size_calc (Revit 2027 SizingCalculator: flow, method, target velocity / friction, min / max size,
  fixed height or width, snap to the size table; like an existing element or with fluid and roughness given).
  Refused on 2024 with the reason. mep_network read: the MEP analytical network of an element (segments, nodes, flow
  data; the critical path collector needs Revit 2025 or later).
- G14 analytical systems: analytical_system_create (air systems with fan and coils, water loops with loop type,
  chiller and condenser loop), zone_equipment_create (type, behaviour, air system, loops, coils, spaces),
  systems_analysis_report (the Systems Analysis report view: style, run, weather file, output folder, workflow),
  hvac_loads_report (Revit 2027) and the mep_analytical_systems read.

## 0.61.0 - 2026-12-18

- G11 routing preferences: routing_preferences read (each pipe / duct type's segments, elbows, junctions, crosses,
  transitions, unions, mechanical joints, caps with size ranges) and routing_preference_set (add / replace / remove
  rules, preferred junction).
- G12 MEP settings: mep_settings read (pipe segments with sizes, duct sizes per shape, conduit standards, cable tray
  sizes), mep_sizes_set (add / remove sizes per segment, shape or standard, new conduit standards based on one),
  pipe_segment_create (material and schedule, sizes copied or given, roughness) and fluid_set (fluid types and their
  temperature tables). Duct sizes are reported by nominal size only (Revit keeps no inner / outer values for them).
- Live tested 0.61.0 to 0.67.0 together: Revit 2024 79/79, Revit 2027 79/79 (scratch project plus a Task 03 copy closed
  without saving; fabrication placement not tested, no configuration installed).

## 0.60.0 - 2026-12-14

Electrical drafting follow-up (Mohamed 2026-12-14): home runs, tick marks and runs that change size. Every size,
count and choice is the engineer's; Revit picks the fittings from the type's routing preferences.
- wire_create: an item can be a home run (from an element to a free end point, home_run instead of to); Revit draws
  the home run arrow at the free end. Wire rows now say homeRun and tickMarks.
- wire_set (new): tick marks display by Revit's own choice labels (Calculated, On, Off in the tested models; an unknown
  label lists them), hot / neutral / ground conductors, wire type, arc / chamfer on placed wires.
- electrical_wires read: homeRun (an open end) and tickMarks per wire.
- mep_route size_changes: points on straight segments where the run changes diameter or width / height; the segment
  is split there and joined by a transition (reducer). Tested on conduit (32 to 20 mm) and cable tray (600 to 450 to
  300 mm); the same code serves pipes and ducts.
- Live tested on a Task 03 copy (closed without saving): Revit 2024 21/21, Revit 2027 21/21 (tests/live_v060.py).

## 0.59.0 - 2026-12-14

Stairs editing (Mohamed 2026-12-14, after the stairs question). Every value is the architect's; Revit's own stairs
rules decide what it accepts, and the result shows Revit's numbers.
- stairs_detail read: each stairs (type, levels, offsets, desired and actual risers, riser height, tread depth) with its
  runs (style, width, risers, treads, begins / ends with a riser, elevations, justification) and landings (automatic,
  height, thickness); stairs, run and landing types with every value the new type operations change.
- stairs_set: edits a placed component stairs in Revit's stairs edit scope after the commit, all or nothing: desired
  risers, tread depth, type, base / top offset, run widths, begins / ends with a riser, landing heights. Returns the
  stairs before and after and Revit's warnings. Revit keeps a landing at a whole number of risers (a note says so).
- stairs_type_set (max riser height, min tread depth, min run width, run and landing types, end connection,
  calculation rule values), stairs_run_type_set (treads, risers, thicknesses, slanted, nosing length / profile /
  position, tread and riser profiles, riser-to-tread connection, tread and riser materials; monolithic material,
  structural depth and underside on monolithic run types) and stairs_landing_type_set (thickness, material, same as
  run), each optionally on a copy.
- API limits found: the construction method is fixed by the stairs family and a run type's total depth is read-only;
  Revit 2024 / 2027 stairs types carry no calculator on / off flag (refused with the reason); a non-monolithic landing
  type takes no thickness (Revit's refusal is returned).
- Live tested: Revit 2024 28/28, Revit 2027 28/28 (tests/live_v059.py).

## 0.58.0 - 2026-12-14

Site and topography (roadmap phase 25; gap G23). Every elevation, interval and choice is the engineer's.
- site_topography read: toposolids (type, level, sub-divisions, host surface, lowest / highest, points; on Revit 2027
  the elements excavating or meeting them with volumes), toposolid types with their contour settings, legacy
  topography surfaces, topography links and (2027) the project toposolid settings.
- toposolid_contours_set: a toposolid type's contours (optionally on a copy): single contours and ranges (start, stop,
  step) on a contour subcategory, or clear them. Revit takes no open-ended range: stop is required.
- toposolid_split (closed loops on the toposolid's sketch plane), toposolid_simplify (share of inner points kept),
  toposolid_from_surface (a toposolid from a legacy topography surface).
- Revit 2027: toposolid_excavate (by floors, walls, pads, generic models that touch it, or remove that) and
  toposolid_settings_set (smoothed surface, cut / void stability); Revit 2024 refuses them with the reason.
- topography_link_reload: reload linked topography. The API cannot create a topography link (it is made in Revit,
  Insert > Link Topography): gap G23 is built in part.
- Live tested: Revit 2024 19/19, Revit 2027 23/23 (tests/live_v058.py).

## 0.57.0 - 2026-12-14

Curtain panels and mullions, wall layer wrapping and walls by face (roadmap phase 25; gaps G21, G22).
- curtain_layout read: a curtain wall's or system's panels (a panel changed to a wall type is reported as the wall)
  and mullions (type, pinned, lockable, locked); wall_layers read: basic wall types' layers with wrapping at inserts
  and ends and (2027) layer priorities.
- curtain_panel_set: panels (by id or every panel of a host) to a curtain panel, door / window panel or wall type;
  pinned panels skipped unless unpin.
- mullion_set: mullion type, join (continuous) or break, lock; a corner mullion type on a grid mullion is refused with
  the reason.
- wall_layers_set: wrapping at inserts and at ends, which layers wrap, and (2027) layer priority 0 to 5, optionally on
  a copy; a layer number outside the type is refused (no longer brought to the nearest layer).
- face_wall_create: walls of a type on the vertical faces of a mass or generic model. In the live test Revit refused
  the faces of a loadable generic model box (reported as skipped).
- Live tested: Revit 2024 17/17, Revit 2027 17/17 (tests/live_v057.py).

## 0.56.0 - 2026-12-14

Railings, multistorey stairs and stairs paths (roadmap phase 25; gap G20). Every value is the architect's.
- stairs_railings read: stairs, multistorey stairs (connected levels, pinned members), stairs paths, railings, railing
  types, top rail / handrail types and stairs path types (with Family : Type labels). Rail heights of a type with no
  such rail are null (Revit throws for them).
- multistory_stairs_create / multistory_stairs_set (connect, disconnect, unpin, pin); stairs_path_create in a plan
  view or on every storey; a path already on the stairs in the view is refused with its id, if_exists: update sets its
  type, texts and offset; down text needs an automatic up / down path type.
- stairs_path_type_set, railing_type_set (top rail, handrails, baluster per tread), rail_type_set (handrail height,
  clearance, fillet, join, transition, profile, extensions, supports: a layout needs a support family on the type),
  railing_set (path, closed, flip, host, remove host, reset where Revit allows it, storeys).
- Live tested: Revit 2024 23/23, Revit 2027 23/23 (tests/live_v056.py).

## 0.55.0 - 2026-12-14

Lighting, area and volume settings (roadmap phase 25; gaps G19, G24).
- lighting read and light_group_set, light_view_set, light_type_set (photometric data: intensity as flux, luminous
  intensity, illuminance or wattage x efficacy; colour temperature or preset; loss factor basic or advanced; dimming
  colour, colour filter; distribution and emit shape). Values are the lighting designer's.
- area_volume_settings read and area_volume_settings_set (compute volumes, room and space boundary location);
  spatial_recenter on Revit 2027.
- After a boundary change Revit measures new rooms at the new boundary at once, but keeps placed rooms' area (on Revit
  2027 also their perimeter) at the old boundary until it re-measures them; nudging offsets or re-applying the setting
  did not refresh them, so the result says so in a note.
- Smoke test single-tool description budget raised from 35000 to 40000 characters (the all-actions description is
  about 36k).
- Live tested: Revit 2024 29/29; Revit 2027 13/13 settings part and 17/17 lighting part (lighting from the run before
  the last area / volume change, code unchanged) (tests/live_v055.py).

## 0.54.0 - 2026-12-14

Electrical analytical model (roadmap phase 25; gap G18).
- power_distribution read; power_node_create, power_node_connect, area_load_type_create, area_load_boundary_create,
  area_load_create. Ratings, voltages and loads are the engineer's; Revit computes currents and totals.
- Revit 2027 connects an analytical load or area load only when its voltage and phases match the upstream distribution
  system (area loads default to 480 V): refusals now carry Revit's message and both nodes' state.
- Area load type: the power factor is set before the density, so the density given is kept.
- Fix: voltage types are in volts in the API (AddVoltageType, ActualValue), not internal units:
  electrical_settings_add and the electrical_settings read had stored and reported them scaled.
- Live tested: Revit 2024 25/25, Revit 2027 29/29 (tests/live_v054.py).

## 0.53.0 - 2026-12-14

Cable types and circuit naming (roadmap phase 25; gaps G16, G17).
- Revit 2027: cable_standards read and cable_standards_create (conductor and insulation materials, temperature
  ratings, conductor sizes, cable sizes, cable types from the office standard; nothing is sized), circuit_cable_set
  (cable type and size on circuits).
- circuit_naming_schemes read and circuit_naming_scheme_set (parts, project default, panels' scheme). The circuit
  number itself is not a valid scheme part (circular): use Circuit Naming Index.
- Live tested: Revit 2024 17/17, Revit 2027 28/28 (tests/live_v053.py).

## 0.52.0 - 2026-12-13

Three-tool MCP surface (roadmap phase 24; gap G46).
- REVIT_MCP_TOOLS=three gives three tools: revit_read (pure reads; readOnlyHint true, destructiveHint false,
  idempotentHint true, so a client can run it without asking), revit_session (opens, closes, selects and shows in
  Revit, watches, previews, cancels, and the local reports and workbooks that write files: qs_report, mep_report,
  room_report, bbs_report, params_to_excel, excel_template, select_revit), and revit_edit (every model change).
  Each tool refuses the others' actions with the tool to use; revit_session refuses model_close with discard_changes
  (that stays on revit_edit).
- The Claude Desktop config written by install / configure_clients sets REVIT_MCP_TOOLS=three unless REVIT_MCP_TOOLS or
  REVIT_MCP_SPLIT is already set; other clients keep one tool. REVIT_MCP_TOOLS=one or two (or REVIT_MCP_SPLIT=1 / 3)
  choose the surface; the default without a setting is still the single revit tool.
- Live tested: Revit 2024 18/18, Revit 2027 18/18 (tests/live_v052.py, the real server over stdio).

## 0.51.0 - 2026-12-13

Adaptive components and DirectShape (roadmap phase 24; gaps G34, G35). Every point, size, category and factor is the engineer's.
- adaptive_family_create: a simple adaptive component family from the adaptive template: placement points at the given
  coordinates, reference curves through them (open or closed) and, for a closed loop, an extrusion of a given depth or
  a surface; saved and loaded after the commit.
- adaptive_place: adaptive component instances on the given points; the number of points must equal the family's
  placement points (refused otherwise, and for non-adaptive types); flip and comments.
- directshape_create: native elements with a category from a SAT / STEP / STL / OBJ / 3DM / SKP file (Revit's
  ShapeImporter; source_units for unitless SAT, scale for a factor on the file's geometry) or a triangle mesh; with
  type_name a DirectShape type placed at several points (rotation about Z), with type an existing one placed again.
  In the live test Revit 2024 and 2027 both read an ASCII STL's units as centimetres (1000 units became 10 m): scale 0.1
  brings a file in mm to size; the result's firstBox shows the size.
- Live tested: Revit 2024 26/26, Revit 2027 26/26 (tests/live_v051.py).

## 0.50.0 - 2026-12-13

Provenance and carbon data (roadmap phase 24; gaps G32, G33).
- Provenance stamp: every committed MCP edit stamps the elements it creates or changes with an extensible storage
  entity (operation id, operations, Revit user, UTC time, bridge version; creator kept, last change and a change count).
  A dynamic model updater writes it inside the edit's own transaction, so it is part of the same Undo step; only MCP
  batches are stamped (user edits never), dry runs leave none, and the updater is optional (no warning when a model
  opens without the add-in). The edit result gives provenance.stamped. provenance (read): by ids, by operation_id, or a
  summary of the stamped edits. The stamp is the bridge's own record and holds no design content.
- Revit 2027: material_carbon_set gives materials an embodied carbon asset: one already in the model (made or picked
  from the carbon database in Revit's Embodied Carbon tab), the asset another material uses, or a new empty named
  asset; or removes it; source text (e.g. the EPD reference) is stored on the asset. Revit 2027 gives add-ins no way to
  set a carbon coefficient or its unit (EmbodiedCarbonAsset has no setters and the asset exposes no coefficient
  parameter; found in the live test), so coefficient / unit are refused with that reason and the engineer enters them
  in Revit. material_carbon reads the assets (coefficient, unit, provider, category, source; null when not set);
  shared_parameter_file_write writes the shared parameters the model uses to a .txt; extended_properties lists
  extended properties links and their parameters. On Revit 2024 these are refused with the reason.
- Provenance.Touch stamps changes the updater does not see (a material's carbon asset id).
- Live tested: Revit 2024 16/16, Revit 2027 25/25 (tests/live_v050.py).
- Not built: creating extended properties links (they come from Autodesk Data Exchange / cloud datasets in the Revit UI).

## 0.49.0 - 2026-12-13

Sheets and output (roadmap phase 24; gaps G25 to G28). Every setting, size and position is the engineer's.
- sheet_set_create: saved sheet sets from sheet number / name patterns or views; replace changes the list.
- export_setup_create: saved PDF setups (paper, orientation, colour, raster quality, zoom or fit, placement, hide
  options, combine) and DWG setups (shared coordinates, merged views, colours, units, solids, layer standard; a DWG
  setup does not keep the AutoCAD version, so export_dwg takes version). export_pdf and export_dwg take setup.
- print_setting_create: saved print settings for a printer (paper, orientation, zoom, placement, colour, quality,
  hidden lines, hide options). print: a sheet set or sheets / views with a saved setting, to a file in an allowed
  folder, or to paper only with confirm: true. Virtual PDF / XPS printers are refused: Revit cannot send them to
  paper, and to a file they open their own Save dialog, which blocked Revit in the live test (Microsoft Print to PDF
  ignores the file name Revit gives); PDF goes through export_pdf. output_setups (read) lists sets, setups, settings
  and the printer.
- image_place: images (png, jpg, bmp, tif, or a pdf page) on 2D views and sheets at a point, by an anchor, with a
  width and / or height, background or foreground; an image already loaded from the same file is reused.
- draw_order: detail elements to front, back, forward or backward; the result gives their order.
- Revit 2027: viewport_align puts viewports' centre, a corner or the view origin at a sheet point or on another
  viewport's same anchor (the centre and corners are crop region points: a view with its crop off is refused with
  the fix, view_set crop_active or anchor view_origin); annotation_align lines up tags and text on an edge or centre line keeping leaders on their
  elements; tag_edit takes leader_start (attached / free) and reset_to_reference for room, space and area tags.
  On Revit 2024 these are refused with the reason.
- Not built: a schedule's anchor on a sheet (ScheduleSheetInstance.ScheduleAnchor is internal in the 2027.4
  reference assemblies); background PDF export (it would finish after the files are published from the staging folder).
- viewport_place: a view Revit will not put on a sheet (an analytical plan) is refused with the reason instead of a
  NullReferenceException (found by the 0.49.0 live test).

## 0.48.0 - 2026-12-13

Structural extras (roadmap phase 24; gaps G8 to G10). Every target, distance, fixity and name is the engineer's.
- rebar_constraint_set: a rebar handle (an edge, the start or end of a bar) constrained to a host face, the cover or
  another bar, at the distance given, as its preferred constraint; or the preferred constraint removed. The face (top,
  bottom, side0, side1, end0, end1) or a candidate index picks among what Revit offers; nothing is picked when more than
  one matches. Revit 2024 uses SetPreferredConstraintForHandle, Revit 2027 SetPreferredConstraint.
- rebar_constraints (read): each handle's current and preferred constraint, and with candidates: true the constraints
  Revit offers on the host.
- analytical_link_create: analytical links between analytical nodes (by id, or a point at a node within a tolerance),
  of the link type named. analytical_link_type_set: a link type made (duplicated) or changed, fixed / released per
  translation and rotation. analytical_opening_create: an opening in an analytical panel from a closed outline.
  analytical_links (read): nodes with their connected elements, links, link types with their fixity.
- load_usage_create, load_nature_create; load_combination_create takes usages; list_loads lists usages and natures.
- steel_coping_set: copes on steel beams / columns around the cutters given (add, remove, or set the list), and the
  coping distance.
- Not built: steel plates, bolts and welds are only in the Advance Steel API, not in RevitAPI.dll.
- Tests: smoke_test ALL OK; tests/live_v048.py ALL CHECKS OK (37) in Revit 2024 and in Revit 2027 (scratch projects, never
  saved). The first 2024 run showed that a floor's edge faces all come back as face kind "tagged", so a face kind
  cannot tell two candidates apart: candidates now carry the target face's outward normal, and rebar_constraint_set
  picks by normal (or by the candidate's index) and refuses an ambiguous request with the list.

## 0.47.0 - 2026-12-13

Template standards (roadmap phase 24; gaps G7, G29 to G31). Every value is the office standard's, as given.
- rebar_standards_create: bar types (nominal and model diameter, standard / hook / stirrup bend diameters, maximum bend
  radius, deformation, hook lengths per hook type; mass per metre on Revit 2027), hook types (angle, extension
  multiplier, style), cover types, and planar rebar shapes by segments (each segment driven by a rebar shape parameter
  already in the model, A, B, C ..., with its default length and the turn into the next segment; hook angles at the
  ends). if_exists: fail, skip or update (shapes cannot be updated).
- rebar_cover_set: cover types on hosts, for all faces or top, bottom, other, exterior, interior.
- units_set: project units per spec (unit, accuracy, symbol, trailing zeros, digit grouping), decimal and digit
  grouping symbols. Specs and units by their API names (Length, Area ...; Millimeters, SquareMeters ...).
- object_style_set: projection / cut line weight, colour, line patterns and material of a category or subcategory;
  create: true makes a subcategory (a subcategory of Lines is a line style). line_pattern_create: dashes, spaces, dots.
- phase_filter_create: new / existing / demolished / temporary as by category, overridden or not displayed.
- selection_set_create: saved selection sets (replace or add); filter_apply now takes a selection set by name too.
- Tests: smoke_test ALL OK; tests/live_v047.py ALL CHECKS OK (30) in Revit 2024 and in Revit 2027 on the first run
  (scratch projects, never saved).

## 0.46.0 - 2026-12-13

Coordination views (roadmap phase 24; gaps G1 to G6 of the API gap report). Every value comes from the request.
- view_3d_set: a 3D view's section box (a box in model coordinates, or around elements plus a margin), section box
  off, camera (eye, target, up), lock (save orientation and lock, isometric only) / unlock, and a zoom of the window to
  the box after the commit. A locked view refuses camera and box changes until lock: false. view_3d_info reads it all
  back (box, eye, forward, up, perspective, locked, temporary hide / isolate, template).
- view_temporary: temporary isolate / hide by elements or by categories, and reset (not saved with the model).
- view_visibility_set: per view, several views or a view template: workset visibility (visible, hidden, use_global)
  and Revit link display (by host view, or by a named view of the link; on the instance or the link type), and
  links_reset. workset_default_visibility_set: a workset's "Visible in all views". view_visibility_info reads both,
  with each link's mode and where the override sits.
- analysis_display / analysis_display_clear: values the engineer gives, drawn with Revit's Analysis Visualization
  Framework, at points (markers) or on element faces (top faces or all; coloured surface), with a display style found
  by name or created (kind, min / max colour, legend, labels, marker size). Nothing is computed.
- site_location_set: latitude / longitude, time zone, place name, geographic coordinate system id; match_city (Revit
  picks the city and time zone) is Revit 2027 only and refused on 2024 with the reason.
- show_elements: outline: true zooms and centres the box around the elements (plus margin) in the active view.
- canvas_markers / canvas_markers_clear: image markers at points in a view (TemporaryGraphicsManager in-canvas
  controls; session graphics, never saved), tooltip on Revit 2027; a default blue dot image is generated.
- Not built from the plan: Revit 2027's UIDocument.ShowElementsWithOutline and SiteLocation.IsGeolocated /
  GetEPSGCode / SetBasicGeolocationWithDatum are documented in the API XML but internal in the 2027.4 reference
  assemblies, so they cannot be called (outline uses UIView.ZoomAndCenterRectangle instead).
- ExportOps: ElementId.IntegerValue (obsolete) replaced by Value; the 2024 build has no warnings now.
- Tests: smoke_test ALL OK; tests/live_v046.py ALL CHECKS OK (34) in Revit 2024 and in Revit 2027 (scratch projects, never
  saved). The first 2024 run found that Revit refuses analysis results on faces it does not draw in the view: the
  operation now skips those faces and refuses an element that is hidden there with a clear reason.

## 0.45.0 - 2026-12-13

Annotation and text with their operations; the Modify tab's missing tools.
- dimension_create: a linear dimension between references you name, in plans, sections, elevations and drafting views:
  grids, levels, reference planes, lines, or element faces (both outer faces, min / max, or the face nearest a point).
  Aligned (square to the first named reference), horizontal, vertical or at an angle; more than two references make a
  chain (optionally EQ). Non-parallel references are refused (dimension_angular covers angles).
- dimension_set: text override, prefix, suffix, above / below for the whole dimension or chosen segments; EQ, lock,
  leader, type, text position reset, move. dimension_type_set: change or copy a dimension type (text font, size, bold /
  italic / underline, width factor, colour, line weight, prefix / suffix, units and decimals).
- text_note_create: width (wrapping), horizontal / vertical alignment, rotation, keep readable, leaders (straight or arc,
  left or right, with elbow) and formatting (bold, italic, underline, all caps, superscript, subscript, lists) for the
  whole note or a piece of its text.
- text_note_set: text, append a line, type, width, alignment, position, move, rotate, leaders added / removed, formatting.
  text_find_replace: across the model, some views, or sheets and the views on them (match case, whole word), keeping
  the formatting around the replaced text. text_type_set: change or copy a text type (font, size, bold / italic /
  underline, width factor, colour, line weight, background, border, tab size, arrowhead).
- tag_elements: mode category | multi_category | material. symbol_place: generic annotation symbols at points.
- list_annotations: text notes also give position, width, alignment and leader count.
- Modify: offset (copy or move sideways; true offset for curved lines), trim_extend (corner, or one / many to a grid,
  reference plane or element, keeping the side you point at), split (points, distances or equal parts, optional gap;
  pipes and ducts use Revit's break; a wall's doors stay on their piece), scale (lines and walls in plan), paint / remove
  paint on faces, cut_geometry (void or solid cut, and uncut), copy_to_levels (Paste Aligned to Selected Levels:
  copies re-hosted on the target levels with their offsets), copy_to_views (Paste Aligned to Selected Views for
  view-specific elements), wall_join_type (butt / miter / square off).
- rotate: copy option. mirror: axis may be a grid, reference plane or straight line.
- No API, left to the user: Split Face, spot slope, beam annotations, matchlines, spell check.

## 0.44.0 - 2026-12-13

View templates and reference planes, beyond create / apply.
- view_template_set: change a template's settings (name, scale, detail level, discipline, plan view range), visual style,
  phase filter, categories hidden / shown, and which properties it controls (include / exclude by name, or all / none).
- view_template_duplicate: copy a template under a new name. view_template_default: the template a view type gives its
  new views (or 'none').
- view_template_apply: pick views by view type, level and name as well as by name; only_without_template leaves views
  that already have one. 'views' is now optional.
- view_template_info (read): every template with its users and the view types defaulting to it; one template in full
  (controlled / uncontrolled properties, hidden categories, filters with overrides, view range, users).
- reference_planes_create: several planes at once, or parallel to a grid / reference plane at offsets; if_exists skip.
  reference_plane_set: rename, move along the normal, set ends, flip. work_plane_set: a view's work plane from a
  reference plane, level or grid.
- list_reference_planes (read): name, ends, length, normal, vertical, work planes made from each.
- view_set and view_template_set share one settings routine (no change for view_set).
- graphics_override accepts a view template's name: category colours, line weights, halftone, transparency and hiding
  go into the template (its error message already pointed there, but the template could not be found). Element ids on
  a template are refused.
- Cancel reaches Revit (audit M7): when a batch_read call is cancelled or times out, the server sends the add-in's new
  'cancel' (answered off Revit's main thread) and the run stops after the current file, returning cancelled: true and
  resumeAfter. max_seconds is also capped at 3600 inside the add-in. pick still waits for the user (Revit's pick
  cannot be interrupted from the API).
- MCP Status starts the bridge again if it had stopped (audit L8), instead of needing a Revit restart.
- watch_start: recording stops by itself after 'minutes' (default 120, at most 1440) or at 20,000 changes; reading the
  last changes of an ended watch removes it, so it no longer runs in every transaction (audit L13).
- Edit receipts: at the 65,536-id limit, ids whose result expired (or never ran) more than a day ago are released
  instead of refusing every edit until Revit restarts (audit L10).
- Neutral names in Revit, now that Codex, ChatGPT, Gemini CLI and Antigravity connect too: the ribbon panel is 'MCP
  Bridge' (was 'Claude MCP'); the dialogs are 'MCP - allow editing in Revit?' and 'MCP - change the central model?';
  undo entries start 'MCP:'; colour filters default to the 'MCP - ' prefix (filters made earlier keep 'Claude - ').
  The list_documents key openedByClaude is unchanged.

## 0.43.3 - 2026-12-08

Gemini CLI and Google Antigravity as clients, and the fixes taken from Gemini's audit of 0.43.2 after checking each
one against the code (docs/0.43.3-AUDIT-CHANGES.md lists what was taken, changed and left out, and why).
- Gemini CLI and Antigravity: install.bat adds revit to ~/.gemini/settings.json (%GEMINI_CLI_HOME% respected) and to
  Antigravity's ~/.gemini/config/mcp_config.json and ~/.gemini/antigravity/mcp_config.json, each when present, with
  REVIT_MCP_SPLIT = "1" as for Codex and a one-hour tool timeout in each client's own key: "timeout": 3600000 (ms;
  Gemini CLI's default is 10 minutes) and "timeoutSeconds": 3600 (Antigravity's default stops a call after 180 s).
  A longer timeout or a REVIT_MCP_SPLIT the user set is kept. uninstall.bat removes the entries. Snippets:
  gemini_mcp_config_snippet.json and antigravity_mcp_config_snippet.json next to the server; setup_server.bat writes
  gemini_config_snippet.json and antigravity_config_snippet.json. Not yet run from either client: see the audit record.
- Codex / ChatGPT settings: variables the user added under [mcp_servers.revit.env] survive a reinstall (they were
  dropped); the generated codex_config_snippet.toml has the two timeouts it lacked.
- A repeated operation_id that Revit has not finished, or whose result it no longer keeps, is refused with its state
  (queued, running, result_expired) and a pointer to get_operation_status. It used to come back as a non-error with
  an empty result.
- A read whose MCP request was cancelled or timed out stops waiting for Revit within a second, which frees its worker
  thread (a cancelled batch_read held one for up to 55 minutes). Edits still wait, so their outcome is recorded.
- room_report: totals per finish match the finish through its cell, case-sensitively. A finish with a double quote
  (5/8" GWB) broke the formula; one with * ? or a leading > < = was read as a pattern or a comparison; 'Paint' and
  'PAINT' were each given the sum of both. A model without rooms reported 1 room (the header was counted); empty
  note rows are left out. mep_report: no reversed range when there are no runs. Warning text is written as text.
- params_from_excel: a workbook re-saved by a tool that writes no sheet dimension gives short rows; a cleared last
  parameter cell was then dropped without a word, and an empty last baseline raised IndexError. Rows are padded.
- excel_to_model: a wall whose top_level is the number 0 is no longer grouped with walls that have none; a slab
  corner 'nan' or 'inf' is refused with the row, not later as a JSON error.
- Workbook paths with ':' after the drive letter (an NTFS alternate data stream, C:\Folder\a:b.xlsx) are refused.
- limit on params_to_excel and room_report must be a whole number of at least 1 (0 meant the default, true meant 1).
- model_close with discard_changes reports unread keys as ignoredParams like other actions; params_from_excel and
  excel_to_model check document_id and operation_id like edit does.
- Add-in: batch_read passes its own units to a step that names none (such a step answered in mm);
  performance_adviser max_seconds is limited to 600; an edit result that cannot be written as JSON leaves a readable
  receipt (get_operation_status failed for that id afterwards); the "request too large" reply is no longer lost to a
  connection reset; a failure to update bridge.json at startup no longer stops the bridge from answering.
- Built for Revit 2024 and 2027 and tested: smoke test ALL OK; in Revit 2024 tests/live_v0433.py and
  tests/live_v0432.py ALL CHECKS OK. Not yet run in Revit 2027 or from Gemini CLI / Antigravity.
- help: the check of the installed add-in against the catalogue no longer reports checkout, relinquish,
  reload_latest and sync_with_central as undocumented (they are documented with the worksharing actions). Found by
  tests/live_v0432.py in Revit 2024; the fake Revit in the smoke test now lists them as the add-in does.

## 0.43.2 - 2026-12-05

Server-side fixes from the 0.43.0 audit (claude/AUDIT_revit_mcp_0.43.0.md): M2, M4, L12, L14. The add-in is unchanged
apart from its version number.
- M2 tool description: compact is now the default (names and parameter names, about 28,000 characters instead of
  79,000). REVIT_MCP_DESCRIPTION=full restores the full text. help without a topic returns every action and edit
  operation by group with its summary (about 64,000 characters instead of 158,000); parameters come with a
  topic as before, and topic 'all' returns the whole catalogue.
- M4 unknown edit parameters: an edit operation carrying a key the catalogue does not list for it is refused before
  anything is sent, dry run or not, with the nearest known name and the operation's parameters. Such an edit used to
  run without the option, commit, and report it afterwards. REVIT_MCP_LENIENT_PARAMS=1 restores that. Reads still
  report unknown options as ignoredParams.
- Catalogue: three parameters the add-in reads were not listed and would now have been refused: view on export_dwg,
  export_pdf, export_dwf, export_dgn and export_image (one view when views is not given), sheets on export_image,
  opening_gap on slabs_from_cad (mode outer, default 5 mm).
- tools/op_keys_check.py: reads the add-in sources and fails when a handler reads a parameter the catalogue does not
  list. The smoke test runs it. It is a text scan: 76 documented parameters in 22 operations are read through helpers
  it cannot follow (--all lists them).
- L12 server/constraints.txt pins all 46 packages the exe is built from (taken from server\.venv);
  build_package.bat installs with it.
- L14 params_from_excel on a workbook without a Parameters sheet says so and names the sheets it found.
- Not built: this version has not been compiled or packaged. Run build_package.bat before installing or pushing.

## 0.43.1 - 2026-12-05

Fixes from the 0.43.0 protocol and code audit (claude/AUDIT_revit_mcp_0.43.0.md).
- H1 document_id: each open model gets its own token. Two detached copies of one workshared model (same creation
  GUID, no path) had the same document_id, so a read, model_close or edit could reach the other copy. The open counter
  and its three Revit event subscriptions are gone; a close and reopen still gives a new id. Checked live in Revit
  2024: Revit names detached copies uniquely (h1_model_detached, h1_model_detached_1), so the collision did not occur
  there; the token keeps ids unique without relying on that. Two new in-memory projects from one template have
  different creation GUIDs.
- H2 edits after a model switch: an edit without document_id is refused once when the active model differs from the
  one this server last saw (by ping, an edit, or model_open / model_new / model_close), with both model names.
- M3 result size: results are compact JSON (about half the size); a read over REVIT_MCP_MAX_RESULT_CHARS (default
  300,000; 0 = off) is refused with an outline of what it holds. Edit results are never held back.
- L1 the server leaves within 3 s after the client closes, even with a call still waiting on Revit.
- L2 a line on stdin that is not JSON-RPC is noted on stderr (it was answered with a log notification the server does
  not declare).
- L5 watch_start resolves the category before registering its updater (a bad category left an unreachable updater).
- L6 a null failing-element list no longer throws inside Revit's failure handling.
- L7 MCP Status shows a failure to make this Revit the default in its dialog instead of Revit's command error.
- L9 model_new closes the new document when saving the scratch file fails.
- L11 an unreadable bridge request reports the parser's message.

## 0.43.0 - 2026-12-04

The three follow-ups from the 0.42.2 tests, and an empty-NWC guard.
- mep_slope_set works on Revit 2027: tested by dry runs on Autodesk's Snowdon Towers Sample Plumbing (connected 3-run
  chains and single runs re-sloped from 2.083 % to 1.5 %, every connection kept; Revit refuses chains whose end fittings join runs it cannot move, and says so in revitErrors). The refusal seen in 0.42.2 ('Elements
  need to be disconnected') came from one upgraded project's runs and is reported in revitErrors as before. Moving the
  fittings instead was tried and dropped: Revit 2027 translates the connected runs with them, so the slope stays.
- link_set: room_bounding true / false on a Revit link type (its walls, floors, ceilings bound this model's rooms
  and spaces).
- spaces_from_rooms: a link with no placed rooms now gets a space in every enclosed region of the matching host
  levels (regions_if_no_rooms, default true; Revit's default names and numbers); false keeps the old refusal.
- export_nwc: counts the model elements the exporter will see and refuses when there are none (cameras and section boxes do not count; a structural
  template's 3D view hides non-structural walls, so 0.42.2's test NWC held only a Levels node: checked in
  Navisworks 2027); the result reports modelElements.

## 0.42.2 - 2026-12-04

Fixed
- Allowed folders: a path through a junction or symbolic link was accepted. PathPolicy.IsLink read the reparse tag from
  the wrong offset (WIN32_FIND_DATAW was declared without Pack = 4, so the CLR padded the FILETIMEs to 8 bytes and
  dwReserved0 read dwReserved1). Found by the Windows check on a real junction (tests/live_v0421_win.py).
Tests
- tests/export_publication_test.ps1: an existing target is refused before anything moves and leaves no staging folder
  (the test still expected the old leftover recovery folder).
- tests/live_v0421_win.py + run_live_v0421_win.bat: family_create overwrite, export into an existing target, allowed
  folders (inside, through a junction, outside), watch_changes with a small limit; on a scratch project.
- tests/live_v042b.py: the 0.42 MEP checks on any open E / HV / PL / FF set, any Revit year (no fixed element ids).
- tests/live_step5_links.py: HV with the block B architecture and structure models linked (in memory, never saved).
- tests/live_step6_nwc.py: a scratch exported to NWC and linked as a coordination model (Revit 2027).

Tested live (2026-12-04)
- Offline on the PC: smoke, stdio protocol and the three PowerShell 7 harnesses (receipts, main thread, publication).
- Revit 2027, scratch: family_create overwrite, export into an existing target (nothing published, no staging
  folder), allowed folders (inside / junction refused / outside refused), watch_changes limit 2 (6 of 6 over 4 calls).
- Revit 2027, NWC: export_nwc, coordination_model_link (origin), coordination_models, override colour /
  transparency / visibility, reload, unload. The NWC's geometry was not checked in Navisworks.
- Revit 2027, Task 05 detached E / HV / PL / FF (upgraded in memory, unsaved): counts by level, unwired-load levels,
  run slope and reference level, hosting_check (E: 1,521 of 1,526 hosted families orphaned), sprinklers. Known
  limit: mep_slope_set on connected runs is refused by Revit 2027 ('Elements need to be disconnected'); Revit 2024
  re-slopes the same runs. Nothing changed.
- Revit 2024, HV + block B architecture and structure links: both linked; clearances to linked ceilings (389) and
  beams (47); 108 crossings through the linked structure; link_clashes 2,014 host elements, 584 clashes; a space
  at a linked ceiling's centre enclosed by the linked walls (3.8477 m2, dry run, link room-bounding). The
  architecture model has no placed rooms, no stacked wall or building pad types; HV has no air terminals.

## 0.42.1 - 2026-11-30

Merge of the ChatGPT audit (its copy of 0.42.0) and the fixes from the re-audit of the merged code. No new actions.
Compiled for Revit 2024 and 2027; smoke and stdio tests pass. NOT yet run in Revit.

From the ChatGPT audit
- Bridge: busy replies are bounded; a request line must arrive within 60 s; a result that cannot be written as JSON is
  reported as outcome unknown; the request identity of an edit is its method and its arguments in key order.
- Main thread queue rewritten: waiting requests are answered when Revit closes or rejects the event.
- Receipts: at 65,536 edit ids new edits are refused until Revit restarts (no eviction). Scratch copies are no longer
  deleted automatically.
- Central approval is per model, action and options, and the dialog shows them.
- ifc_template_set export is written after the commit, with the overwrite guard (it was written on dry runs).
- mep_slope_set: runs ordered by connectivity; tolerances in mm (they were in display units); pipe or duct only.
- clashes, mep_qa, mep quantities, linked level elevations: corrections.
- model_close with discard_changes needs edit permission.
- stdio: requests before initialization, a second initialize and unknown methods are answered with an error.
- Excel: workbooks are always closed; real-path containment check.
- Exports are published through a staging folder with backups of replaced files.

Fixed in the re-audit
- Allowed folders: only links (symbolic links, junctions) are refused, not every reparse point, so OneDrive placeholder
  folders are usable; recursive model_files / batch_read skip links only.
- Export: every target is checked before the first file is published, so a refused file no longer leaves half a set.
- family_create: overwrite is false by default and documented; an existing .rfa is refused before the commit.
- coord_model_link, coord_model_manage (reload_from) and a full-path family template follow the allowed folders.
- watch_changes clears only what it returns; a watch ends when its model is closed.
- A request before initialization is answered with -32600.
- Above the connection limit every caller gets the busy reply (16 slots, and a short reply beyond them).
- mep_slope_set follows pipe and duct accessories between runs.
- At most 20 previews at a time. pick: the catalogue says Revit waits for the user.
- family_create's default folder is an allowed folder. The export staging folder is hidden.

Changed behaviour
- family_create needs overwrite: true to replace an existing .rfa.

## 0.42.0 - 2026-11-30

From a review of the KTR15 G26 MEP and electrical models (E, HV, PL, FF) and the FR architecture link.
Tested live on Revit 2024 on those detached copies (tests/live_v042.py: reads and dry runs only, all checks as expected,
no model changed). Not yet run on Revit 2027.
91 read actions, 234 edit operations.

New
- sprinklers (read): count by system, level and type; heads with an open connection, in no system or without a flow; per head
  type, level, system, height above level, connected, flow and location. Nothing is checked against a code.
- hosting_check (read): hosted families whose host is gone (Host = Orphaned) by category, level and type, and families
  hosted on a linked model's face (per link, unloaded links flagged).
- mep_slope_set (edit): re-slope existing straight pipes / ducts in flow order at the engineer's slope; the first upstream
  end keeps its height (or start_elevation); fittings follow; slope before / after and lost connections reported.
  Revit refuses the whole edit when a fitting cannot take the new angle (e.g. a fixed-angle wye on a 45 degree drop) or when
  start_elevation moves a connected end that cannot follow; the dry run reports it (revitErrors) and the op warns first.

Fixed
- mep_quantities: counts honour category and group by level or system (byGroup); before, every counted category came back,
  by type only.
- Level of face-hosted / ceiling families (lights, devices) from their schedule level: electrical_circuits' unassigned loads,
  doors / windows in arch reads and the selection read no longer show level null.
- get_elements / get_element: a straight duct or pipe reports slopePercent, slopeDeg (or vertical) and its reference level's
  elevation: Revit's elevation parameters of a run are measured from that level, its location from the internal origin.
- link_clashes: with no category, the host's MEP runs, fittings, accessories, terminals, sprinklers, fixtures and equipment
  are checked too (an MEP host scanned 1 element before); the categories checked are reported.

## 0.41.1 - 2026-11-30
- steel_connection_create / _edit: an unknown connection type now lists the 8 closest names (by shared words) and the
  number of types in the model, instead of up to 60 names; the steel_connections read lists them all.

## 0.41.0 - 2026-11-30

Roadmap phase 23 (architecture), phase 14 (steel connections) and phase 21 (Navisworks coordination models, Revit 2027).
Tested live in a scratch project (never saved) on Revit 2024 and Revit 2027 (tests/live_v041.py, all checks as expected).
steel_connection_create / _edit checked as dry runs on a steel model in Revit 2024 (tests/live_v041_steel.py: approval and
code check, type change, generic and typed create, refusals; model unchanged, nothing saved).
Not yet run live: stacked walls and building pads (the scratch template has neither type), linking a real NWC / NWD.
89 read actions, 233 edit operations.

- Architecture: building_pad_create, property_line_create (2027), toposolid_subdivision_create (type on 2027),
  roof_edge_create (fascia / gutter on eaves or nearest edges), roof_extrusion_create (profile in a vertical plane, a
  reference plane made for it), curtain_system_create (faces of a mass / generic model), sketch_edit (SketchEditScope after
  the commit), scope_box_assign (views and datums; none clears), path_of_travel_create and the paths_of_travel read,
  fill_pattern_create (hatch / crosshatch). wall_create reports stacked wall members for stacked types.
- Steel connections: steel_connection_create (types loaded in the model, or generic; approval), steel_connection_edit
  (type, approval, members, the engineer's code check result); steel_connections lists the connection and approval types.
  Plates, bolts and welds are not built: they need the Advance Steel libraries.
- Coordination models (Revit 2027; Revit 2024 refuses): coordination_model_link (.nwc / .nwd, shared or origin),
  coordination_model_manage (reload, reload_from, unload), coordination_model_override (visibility, colour per model or
  category, transparency), coordination_models read.
- Not possible (no API): creating scope boxes, editing a stacked wall type's layout, property lines in Revit 2024.

## 0.40.0 - 2026-11-29

Roadmap phase 23, electrical block, from Mohamed's review of the Task 03 electrical model (Oasis International Academy,
E2126). Tested live in a throwaway copy of that model (copied to tests\results, opened, edited, closed without saving) on
Revit 2024 and Revit 2027 (tests/live_v040.py, 20 checks each). 87 read actions, 218 edit operations.

- New reads: electrical_wires (type, arc / chamfer, view, circuit and panel, conductors, length; totals by type and view),
  panel_schedule_data (per slot: circuit / spare / space / empty, locked, poles, rating, per-phase VA; counts, phase
  totals, summary; all cells on request), electrical_settings (voltage types, distribution systems, wire types, load
  classifications with demand factors, demand factor tables, circuit naming, defaults).
- electrical_circuits: load per phase (VA) and path mode per circuit; fedFrom / feeds per panel and the panel feed tree.
- list_sheets: the schedules and panel schedules placed on each sheet (sheet instances, not viewports).
- New edits: wire_create (between two elements' connectors in a plan view; tries the plan heights Revit accepts),
  panel_schedule_edit (add / remove spare and space, lock / unlock, move, renumber, by slot number),
  load_classification_set, demand_factor_set (constant or table rules; factor as a ratio, load ranges in VA),
  circuit_path_set (all devices / farthest device / custom path, offset), electrical_settings_add (voltage types,
  distribution systems).
- Findings: Revit locks spares and spaces by default (unlock before removing); a wire joined to a circuit takes the
  circuit's conductors; Revit 2027 opens the 2024 Task 03 copy with 23 upgrade warnings (no errors).

## 0.39.0 - 2026-11-29

Roadmap phase 23, MEP part. Tested live in the detached KTR15 HV and E copies (opened, edited, closed without saving,
never synced) on Revit 2027 and Revit 2024 (tests/live_v039.py, 12 checks each). 212 edit operations.

- mep_flex_create: a flex duct or flex pipe through points (FlexDuct / FlexPipe.Create), with the type, system and
  size given (round: diameter; rectangular flex ducts: width / height); from / to start or end it on an element's open
  connector, leaving along the connector's direction, and connect it.
- mep_placeholder_create: duct / pipe placeholders along a path (consecutive segments joined at elbows with
  Connect*PlaceholdersAtElbow) or as separate runs.
- mep_placeholder_convert: placeholders (ids, or all) converted by MechanicalUtils / PlumbingUtils into ducts and
  pipes with the fittings of each type's routing preferences; reports the fittings made.
- panel_schedule_create: one panel schedule view per panel (PanelScheduleView.CreateInstanceView, template optional);
  a panel that already has one keeps it (the template named is applied); optionally placed on a sheet.
- Revit 2027 upgrades the 2024 KTR15 copies on open and stops on two upgrade errors in the HV copy (a disconnected
  family, an orphan tap): the API open is cancelled unless someone answers them in Revit. Answered once (Disconnect,
  Delete) in the unsaved copy for the 2027 run.

## 0.38.0 - 2026-11-29

Roadmap phase 20 leftovers done; phase 20 complete. Tested live in scratch projects on Revit 2027 (18 checks) and Revit
2024 (16 checks) (tests/live_v038.py, nothing saved apart from a throwaway link source in tests/results).

- dimension_elements / dimension_rotated: string_type continuous | baseline | ordinate. The type given (or the default
  linear type) is used when its Dimension String Type matches; otherwise a copy "<type> - Ordinate" (or Baseline) is made
  once and reused. Matched on the value Revit shows, not the stored number.
- dimension_arc_length (Revit 2027; refused on 2024): along an arc model / detail line, an arc grid or a curved wall,
  between its ends (line ends or wall end faces) or the straight grids / planes / lines in between; offset outside the
  arc. A curved wall is measured along its curved face, so the value differs from its location line's length.
- shared_coordinates publish: also reports the link location's position before and after.
- Tested on a real link: acquire (host takes the link's east 5000 / north 3000; get_coordinates agree) and publish (a
  second host at 0, 0 with the link placed at origin: disagree, publish, the link location goes from 5000 to 0, agree).
  A link already positioned by shared coordinates follows moves of the host or of the link instance, so there is nothing
  to publish in that case.

## 0.37.0 - 2026-11-29

Roadmap phase 22 (family creation) complete. Tested live in scratch projects on Revit 2027 and Revit 2024
(tests/live_v037.py, 14 checks on each year, nothing saved; families saved to %TEMP%\RevitMcpFamilies).

- family_create, sweeps: kind sweep with a path sketched in the plane; the profile is drawn square to the path's start
  (retried in the sketch plane's own axes when Revit refuses the first frame).
- family_create, blends: the top profile is placed at its height (fixes Revit's InternalException on the first run).
- family_create, visible: a solid's visibility bound to a yes / no family parameter.
- family_create, nested: an .rfa file or a family loaded in the project, placed at a point, with nested instance
  parameters linked to family parameters.
- family_create, size_tables: CSV files imported into the family (FamilySizeTableManager); rows and columns reported.
- family_create, openings: an opening cut on a hosted template's host (wall: along the wall and height; floor /
  ceiling / roof: plan x, y), so the loaded family cuts the wall or floor it is placed on. Revit's API refuses to cut a
  template host with a family void ("must be in a project document or a conceptual model..."): reported with this hint.
- family_create: a template's single default type ("Type 1") takes the family name; cut_with_voids_when_loaded.
- family_place: host and side for wall-based (placed in the wall at the level and offset) and face-based families (on
  the host's side, top or bottom face, or the face nearest the point); a hosted family without host is refused.
- Tests: live_v037: kerb sweep 2000 x 1000 x 300; cap plate nested in a blend pedestal with a Show Cap parameter and a
  size table; wall-based opening placed in a wall (wall volume 4.572 to 4.481 m3); face-based plate on a slab top.

## 0.36.0 - 2026-11-28

Roadmap phase 22 (family creation) done for parametric solids; size tables, sweeps and visibility parameters kept for
later. Tested live in scratch projects on Revit 2027 and Revit 2024 (tests/live_v036.py, nothing saved; families saved
to %TEMP%\RevitMcpFamilies).

- family_create: a new family from the template given (searched in Revit's family template folder, or a full path):
  named reference planes, parameters (values, formulas), dimensions between planes labelled with parameters or set
  equal, extrusions / revolutions / blends (solid or void; voids cut the solids), material parameters, subcategories;
  every solid face lying on a reference plane is aligned and locked to it. Each type is then flexed: every labelled
  dimension must equal its value and the solids' size is reported; the family is saved and loaded only when all types
  pass. replace: true reloads over a family of the same name.
- family_parameters (phase 16) remains the way to edit existing families' parameters, formulas and types.
- Tests: live_v036 (11 checks on each year): a 300 / 400 / 500 mm embed plate with a hole, centred by equality
  dimensions, placed and measured in the model; a revolved sleeve; refusals.

## 0.35.0 - 2026-11-28

Roadmap phase 20 (deliverables and ISO 19650 information) done, apart from arc length / ordinate dimensions (kept for
later). Tested live in scratch projects on Revit 2027 and Revit 2024 (tests/live_v035.py, nothing saved).

- register_schedule_create: sheet list, view list, keynote legend, note block with the fields you name and a sort; a
  revision schedule only in a title block family (Revit refuses it in a project; refused with that reason).
- sheet_placeholder_create / sheet_placeholder_convert: register entries without a drawing; to real sheets with a title
  block.
- revision_numbering_create: numeric (start, digits, prefix, suffix) or alphanumeric sequences; if_exists update.
- keynote_table_load: load or reload the keynote file or the assembly code (classification) file, with Revit's file
  errors.
- shared_coordinates: acquire from a link, publish to a link location, or set the project position; confirm must repeat
  the action; position before and after. (set_position tested live; acquire / publish need a linked model, not run.)
- ifc_template_set (Revit 2027; refused on 2024): IFC category templates (create / import, category to entity and
  predefined type, activate, export) and parameter templates (property set switches).
- Tests: live_v035 (22 checks on 2027, 20 on 2024).

## 0.34.0 - 2026-11-28

Roadmap phase 19 (rebar shop drawings) done. Tested live in scratch projects on Revit 2027 and Revit 2024
(tests/live_v034.py, nothing saved).

- rebar_from_shape: a bar or set of a rebar shape by name, fitted into the box given (origin, x_vector, y_vector;
  ScaleToBox), shape dimensions settable where Revit allows, count / spacing along the plane normal; a shape Revit cannot
  fit is kept at its default size with a warning. list_reinforcement_types lists rebar shapes with their parameters and
  bending detail types.
- reinforcement_to_bars: area / path reinforcement to ordinary rebar sets.
- rebar_split (Revit 2027; refused on 2024): cut a set after the bar positions given.
- bending_detail_place: bending details of bars in a view that shows them (sections, structural plans); one point per
  bar or stacked from 'at' by 'step'; a type is made when the model has none; a bar not shown in the view is refused with
  the reason.
- tag_edit: tag head, leader on / off, elbow, free end (any tag, rebar tags too).
- tag_by_example (Revit 2027; refused on 2024).
- Tests: live_v034 (16 checks on each year).

## 0.33.0 - 2026-11-28

Roadmap phase 11 done (pile caps and DirectShape, with column / wall attachment, section properties and trusses from the
gap review). Tested live in scratch projects on Revit 2027 and Revit 2024 (tests/live_v033.py, nothing saved), with
families from Revit's own library.

- pile_cap_create: caps at points (or caps with rotation / mark) and the piles under each at offsets in the cap's axes;
  pile top = the cap's bottom face + embedment (a family whose top is not at its insertion point is moved so its top lands
  there, reported as pileTopShiftMm); column-type piles with a length; a pile length on a family without an instance
  length parameter is refused with the parameters it has; warns when a pile is outside the cap or the cap family already
  models piles below its bottom face.
- column_attach: tops or bases to beams, floors, roofs, walls; cut, justification, offset; remove (as in Revit, the
  column keeps its attached height).
- wall_attach (Revit 2027; refused on 2024): tops or bases to floors, roofs, ceilings; before / after per wall, warns when
  Revit attached a wall that did not move.
- section_properties (read): section shape, dimensions (mm) and properties (cm2 / cm4 / cm3 / cm6) from Revit's section
  data, or the type's section parameters as Revit shows them; Revit computes section data only for types in use.
- truss_create: trusses of a loaded type along lines on a level.
- marker_create: DirectShape spheres / cubes at points (a link_clashes item list works as is), boxes, or a triangle mesh;
  named sets, replace:true swaps them.
- Tests: live_v033 (21 checks on 2027, 20 on 2024).

## 0.32.0 - 2026-11-28

Roadmap phase 7 (reinforcement) done. Tested live on Revit 2027 and Revit 2024 (tests/live_v032_chain.py): new work on a
detached structural copy (edited 200 m from the model, closed without saving), live_p7 / live_p7b in scratch projects
(real) and on Task 04 (dry runs).

- rebar_beam: sloped straight beams (bars and stirrups follow the beam's axis; slope reported) and level curved beams
  (bottom / top bars as arcs concentric with the beam across its width, closed stirrups square to it at stations along
  the centreline, zoned when end_zone is given; ends 'none').
- rebar_column: slanted columns (bars and ties along the column's axis; slant reported). column_create: slanted structural
  columns from base and top points.
- rebar_from_curves: bars along the engineer's own centrelines in any host: a planar bar as a set (fixed number or maximum
  spacing over a length along its plane normal), a non-planar bar as free-form rebar.
- Revit 2027: crank_type_create (ratio, length and offset multipliers), rebar_crank_set (start / end / both, overrides;
  a crank Revit cannot form on the bar is refused with the reason instead of a rolled-back batch), numbering_schema_create
  (the numbering parameter checked against what the filter's elements can take). Refused on Revit 2024.
- Fix: a face with a single middle bar (e.g. bars_y 3) made Revit refuse a zero-length set; such a bar now stays single.
- Tests: live_v032, live_v032_chain, live_crank_probe; live_p7 / live_p7b accept a model_new scratch, exit non-zero on
  failure, and live_p7b task04 runs on Revit 2027 (splice type as a dry run).

## 0.31.0 - 2026-11-28

Roadmap phase 17 (architecture) done, with the architectural rows of phase 11. Tested live in scratch projects on Revit
2027 and Revit 2024 (tests/live_v031.py and tests/live_v031b.py, nothing saved). Not possible through the API: creating
ramps and area schemes.

- area_plan_create (existing area scheme, gross building by default), area_boundary (segments, or lines along the walls at
  the building's outside / inside faces found from the walls' outline, a wall's own exterior / interior side, or its centre;
  extended so corners close), area_create (names, numbers; warns when not enclosed).
- ceiling_create (height above the level, holes, slope arrow); roof_create (footprint; one slope, a slope per edge or flat
  edges; overhang; base offset; reports the roof's top above the level).
- curtain_grid_set: vertical grid lines at distances along a curtain wall, horizontal ones at heights, mullions of a type on
  the new lines, panel types at points; reports the panel count and lines by direction.
- stairs_create: from the architect's risers, tread depth, width and runs (start, direction, risers each): each run laid out
  and raised from the risers before it, automatic landings, the railings Revit adds given the type asked for. Built after
  the commit in Revit's stairs edit scope; a dry run lays the runs out without building.
- railing_create along an open or closed path, or on stairs / a ramp; slab_edge_create on a floor's top outer edges (all or
  those nearest points); wall_sweep_create (sweeps and reveals, horizontal or vertical, either side); toposolid_create from
  survey points (optionally within an outline).
- Category aliases: slab_edges, wall_sweeps, reveals, mullions, railings, toposolids.

- door_window_place: doors and windows in walls at a distance along the wall, at a point (projected onto the wall's line,
  refused when it lies off the wall), or at a point alone with a level (the wall through it is found); sill or head height,
  flips and mark as given. Returns the rooms on either side of a door and the room of a window.
- layered_type_create: wall, floor, roof and ceiling types from the layers given (structure, substrate, insulation,
  membrane, finish 1 / 2; material; thickness); the core spans the structure layers unless 'core' is given; if_exists
  update replaces an existing type's layers. The kind's end cap and opening wrapping are kept. Read back with type_layers.
- room_finishes: per room the finish parameters, department, occupancy, and the floor, ceiling and wall areas measured from
  the room's geometry at the finish faces; wall area per bounding element; the doors and windows in its walls with their
  sizes; net wall area (gross minus openings with a known size).
- room_report (server): workbook with rooms, finishes and measured areas, totals per finish (formulas), wall faces by type,
  openings, QA and notes.
- arch_qa: rooms unplaced / not enclosed / without name or number / duplicate number / untagged; doors and windows without
  a mark, with a duplicate mark, untagged or without a host; doors with no room either side.
- schedule_create: presets doors, windows, rooms, room_finishes (usual fields, those missing skipped and listed), sort_by.
- tag_elements: rooms, areas and spaces get room / area / space tags (already tagged ones skipped).

## 0.30.1 - 2026-11-28

Roadmap phases 5, 6, 8, 9 and 13 closed. Tested live in one session per release (tests/live_close_chain.py) on Revit
2024 and 2027: scratch projects for real edits (nothing saved), Task 04 opened by the bridge for dry runs and closed unchanged.

- sleeve_place takes opening families: a wall-hosted family goes in the crossed wall of this model; a work-plane-based
  family with axis z through a wall (face-based openings) goes on the wall's face, square to it, instead of being tilted off
  a level (which Revit refuses). Its voids cut the wall; the result says whether they did and how much volume the wall lost
  (cut, wallVolumeRemoved). Tested with a face-based Wall Opening family: 500 x 400 x wall thickness at a 400 x 300 duct,
  0.061 m3 out of the wall, on both releases.
- family_inspect reports the family's placement and hosting: host (wall, floor, face ...), work-plane-based, always
  vertical, cut with voids when loaded.
- Phase 5: shared parameters added (text instance, length type) and removed for real (before, only dry runs).
- Phases 6, 8 and 9 (live_p6, live_p89) re-run on 0.30 on both releases; dimension_radial confirmed on Revit 2027 (refused on 2024).
- ACC parameters service closed without a live add: no ACC parameter is available to test with (refusals tested in 0.30.0).

## 0.30.0 - 2026-11-28

Roadmap phases 15, 16 and 18 closed, and the open items of the 0.26.3 audit fixed. Tested live in scratch projects on
Revit 2027 and Revit 2024 (nothing saved), Task 04 opened read-only and closed unchanged.

Audit items (0.26.3):
- Exports are staged: each exporter writes into a hidden folder beside the destination, and the files are then moved in
  with a move the file system refuses when the destination exists (no replace), unless overwrite: true. If another writer
  creates a file in between, the files already moved are taken back and everything is kept in a '_revit-mcp-unpublished-...'
  folder: nothing is half-replaced or lost.
- Document identity per open: a document_id now also counts how many times the file was opened in this Revit session, so
  an id handed out before a close and reopen no longer reaches the reopened model (the stable model key used by workbooks
  is unchanged).
- model_close: a model with unsaved changes is closed only with discard_changes: true and edit permission (before, the read
  tool could discard them).
- Revit's UI queue is bounded (32 waiting requests), runs at most 4 items per idle callback, and on shutdown answers every
  waiting request (cancelled, nothing changed). Over 16 connections the add-in answers "Revit is busy ... retry" instead of
  dropping the connection.
- Input workbooks: file size, expanded size, zip-bomb ratio, rows and cells are checked before and while reading; nothing
  is sent to Revit when a budget is exceeded.
- build_package.bat builds into dist\_staging, starts the new exe against a fake Revit (handshake, version, ping,
  validation, clean exit at end of input) and only then replaces dist\ (moving the previous build aside and back on
  failure). A prebuilt add-in DLL is used only with a manifest of this version and its SHA-256.
- The audit log is shared safely by several Revit processes (named lock), and its health (failed writes, last error) is
  reported in get_edit_permission and on any edit whose entry could not be written (auditLogged).
- The frozen server exe no longer prints "ValueError: I/O operation on closed file" when its client closes.
- install.bat /no_pause for scripted installs.

New:
- revit_addins (read): the add-ins Revit has loaded (names, files, versions), optional exporters, the structural analysis
  and steel connection add-ins by name, and the analytical members, panels, supports, load cases and steel connection
  types in the active model.
- analytical_release_set and boundary_condition_create: end releases (fixed, pinned, bending moment, or user directions)
  and supports (point at a member end, line along a member, area on a panel; fixed, pinned, roller or user directions) as
  the engineer gives them. analytical_model now lists each support with its host and direction states.
- hvac_zone_create on Revit 2027: a space-based system zone (GenericZone) of a system zone type; create_type makes the
  type, its set points left for the engineer.
- Schedules: schedule_set takes cell styles per field (bold, italic, underline, colours, font, size), split (parts or
  heights) and unsplit; schedule_key_create (key schedules with keys and values) and schedule_key_assign. Calculated fields
  (formula or percentage) are refused with the reason: Revit's API cannot make them.
- family_parameters: inside loadable families of any category, add parameters, rename, add types, set formulas, set type
  values (in request units), remove parameters, and load them back with these values; a value sent to a formula-driven
  parameter is refused.
- Phase 15: parts_create / parts_divide (lines on a level, grids, levels, reference planes) / parts_merge; array_create
  (linear or radial, grouped or plain copies); reference_plane_create; align_lock (Align's padlock to a grid or reference
  plane, optionally moving the element onto it first); performance_adviser (Revit's Performance Adviser rules and their
  findings); pick (the user picks an element, elements or a point while Claude waits; Esc cancels); watch_start /
  watch_changes / watch_stop (what is added, changed and deleted, by anyone); preview_show / preview_clear (temporary lines
  and boxes drawn in the views, never in the model).
- Phase 16: color_fill_scheme_set (copy or pick a scheme, colour by a parameter, colours and captions per value, apply to
  views, legend); dimension_rotated and dimension_elements take a dimension type (an Ordinate type gives ordinate
  dimensions); sheet_collection_set and export_step (Revit 2027); acc_parameter_add (a parameter from the Autodesk
  parameters service by its id).
- Category aliases spaces, mep_spaces and areas.
- Fixed: link_reload of a CAD link (it needs a transaction of its own); export_gbxml now works on Revit 2024 and 2027 (ground
  plane and export category set; building elements first, then rooms / spaces); export_dgn falls back to a seed file
  installed with Revit (when there is none, a DGN setup or 'seed' is still needed); array_create reports only the copies.

## 0.29.0 - 2026-11-28

Roadmap phase 18 (MEP and HVAC) completed: sleeves, plumbing and fire fighting, electrical, cable trays and conduits,
MEP quantities to Excel. Tested live on the detached FF, PL and E copies (nothing saved); Task 04 untouched.

- New edit sleeve_place: sleeves of the engineer's family type where runs cross walls / slabs / beams (host or link),
  centred on the crossing (wall centre plane, slab mid-depth), turned so the family's own axis (x, y or z) follows the run,
  with the parameter values given; a value can be a length measured at the crossing (crossing_length, run_outside_diameter,
  run_diameter, run_width, run_height) plus or minus the engineer's clearance. A level-based family that would have to tilt
  is refused with the way out.
- New edit mep_fixture_place: plumbing fixtures, sprinklers, electrical / lighting / fire alarm / data / security /
  communication devices and plumbing or mechanical equipment at the engineer's points: on the level, on a plane at height
  facing down (ceiling sprinklers, downlights) or up (floor drains), or on the nearer side face of a wall (host or link);
  optional rotation, parameter values and a connection of each one to a main (later points use the piece a tee left).
- mep_route: slope (percent, the engineer's) for sanitary and drainage runs; starts on a cable tray / conduit connector
  too. mep_route to_main and mep_connect: tees into cable trays and conduits (split by a copy; Revit has no BreakCurve for
  them).
- New read electrical_circuits: panels (distribution system, mains, connected / demand load and current, circuits) and
  circuits (number, panel, kind, load name, poles, voltage, loads, current, rating, wire, length) as Revit computes them, and
  the loads on no circuit.
- New edits electrical_circuit_create (circuits from the engineer's list: loads, panel, kind, load name, rating),
  electrical_circuit_edit (add / remove loads, panel on / off, load name, rating) and electrical_panel_set (distribution
  system, panel name). Nothing is grouped, balanced or sized.
- New server action mep_report: MEP quantities workbook (.xlsx) - runs by system, size, type and level with duct surface,
  fittings / accessories / terminals / equipment / fixtures by type, insulation totals and the elements without, panels and
  circuits, loads on no circuit; totals are Excel formulas.
- Fixed: mep_insulation (and mep_report) failed on pipes: Revit answers lining only for the duct side.

## 0.28.0 - 2026-11-28

Roadmap phase 18 (MEP and HVAC), fourth part: duct and pipe accessories, insulation and lining. Tested live on the
detached HVAC copy (nothing saved); Task 04 untouched.

- New edit mep_accessory_place: dampers, fire dampers and valves of the type the engineer gives, inserted in existing
  straight ducts / pipes at a point on the run ([x, y] matched in plan) or where the run crosses a given wall (its centre
  plane, so an opening already cut there does not matter), slab (mid-depth) or other element, in the host or a link
  (crossing_link: the fire damper at a fire wall of the architectural model). The run is split, the accessory lined up with
  it (rectangular ones turned to the run's width), sized to the run through the family parameters its connectors are tied
  to, and both pieces trimmed to it and connected. A size driven by a type parameter is left alone and reported (the
  engineer picks the type for that size). Several items, or later calls, on one run follow the pieces it was split into.
  Revit's API places an accessory on a duct host without breaking the run, so the bridge does the split itself.
- New edits mep_insulation_add / mep_insulation_remove: duct / pipe insulation and duct lining of the engineer's type and
  thickness (no defaults) on ducts, pipes, their fittings and accessories, or on a whole system's network (equipment and
  terminals in it are left out); existing insulation is listed, or changed with replace.
- New read mep_insulation: insulation and lining per element (type, thickness), totals by type and thickness with run
  length, elements with neither (missing_only), host or link.

## 0.27.0 - 2026-11-28

Roadmap phase 18 (MEP and HVAC), third part: connectors, runs from equipment and terminals, quantities, schedules.
Tested on the detached HVAC copy (nothing saved).

- New read mep_connectors: every connector of the elements given (or of a category): domain, shape, size, classification,
  flow direction, flow, system, what it is connected to, origin, facing, and the width / height axes of rectangular ones.
- mep_route can start on an equipment or terminal connector (from: {element, classification?, stub?}): the first segment
  is drawn from the connector itself, so it takes the connector's size and orientation and is connected; a first point
  within 2 degrees of the connector's axis is snapped onto it. It can end on a main (to_main) with a tap or tee. Sizes are
  refused with from (the run takes the connector's size).
- mep_route: when an elbow between two rectangular segments fails, the next segment's width and height are swapped once
  and the elbow tried again.
- mep_connect: classification picks which open connector (e.g. SupplyAir or ReturnAir on a unit with both).
- mep_quantities: duct surface area (m2) per group.
- Client setup checked against the CSI (ETABS / SAP2000) installers and OpenAI's current MCP page: the same three Claude
  Desktop files (incl. 6.x Claude-Data) and Codex (CODEX_HOME). The ChatGPT desktop app shares Codex's
  ~/.codex/config.toml, so the installer's entry serves it too (no separate step). That entry now sets
  startup_timeout_sec = 30 and tool_timeout_sec = 3600 (Codex / ChatGPT stop a tool call after 60 s by default). An
  existing Claude "revit" entry keeps its other settings (env), old python + server.py arguments are dropped; backups get
  unique names. The hand-copy Codex snippet carries the full entry.
- MEP schedules: schedule_create tested on air terminals (Family and Type, System Classification, Flow) and ducts
  (System Type, Size, Length).

## 0.26.5 - 2026-11-27

Installation fixed for Claude Desktop 6.x (compared with the working SAP2000 MCP package).

- install.bat (revit-mcp-server.exe --configure-clients) now also writes the "revit" entry to
  %LOCALAPPDATA%\Claude-Data\claude_*\claude_desktop_config.json, the file Claude Desktop 6.x reads. Before, only
  %APPDATA%\Claude and the Microsoft Store copy were written, so Claude Desktop 6.x never saw the server although the
  install log said "already configured". Its other settings and servers (sap2000, etabs, civil3d ...) are kept.
- Codex: %CODEX_HOME% is honoured; the new config.toml is checked as TOML (and for the revit entry) before it replaces the
  old one; an unchanged entry is reported as "already configured" instead of being rewritten.
- uninstall.bat removes the entry from the same files (the PowerShell fallback too).
- claude_config_snippet.json / codex_config_snippet.toml point to the installed server exe instead of the development
  Python environment.

## 0.26.5 (code audit fixes, made in the 'MCP implementation code audit' chat) - 2026-11-27

Fixes for the 0.26.4 code and protocol audit (two High, six Medium, ten Low findings). Python side tested with the smoke
test and raw stdio probes; the add-in compiles for Revit 2024 and 2027 and its bridge code was run against the Python
client outside Revit. NOT yet run inside Revit: build both add-ins and run the live suites before release.

- Lost replies: an edit whose MCP request was cancelled or timed out still finishes in Revit, and its generated
  operation_id never reached the caller. The server now keeps a journal of the writes it dispatched;
  get_operation_status without an operation_id lists them (applied, replyDelivered). Long calls send progress
  notifications when the client asks for them (progressToken).
- Central model: sync_with_central and relinquish need the user's Yes in a Revit dialog every time (one approval, one
  action, valid 5 minutes), not only confirm: true. tests/live_ws.py needs a click per sync.
- Bridge: one failed accept no longer ends the listener for the session (retry with back-off; a fatal error stops the
  bridge cleanly and removes the session file). A request over 4 MB is refused by the server before sending, instead of
  surfacing as "outcome unknown". The reply envelope carries the request keys no handler read ("unread").
- ignoredParams: an option the add-in never read and the catalogue does not list for that action or operation is
  reported in the result (a misspelling used to be ignored silently).
- Tool description: REVIT_MCP_DESCRIPTION=compact lists names and parameter names only (about 20,000 characters
  instead of 49,000); the full description stays the default (Mohamed, 28 Nov). help takes a name, a list of names or a
  group title.
- Paths: family_load, cad_link, revit_link, link_reload and shared_file must be full paths, like the output paths.
  Optional %LOCALAPPDATA%\RevitMcpBridge\allowed_roots.txt limits every path to the listed folders (add-in and
  workbooks). Device paths are refused.
- batch_read: max_seconds must be 1 to 3000 and the server waits the budget plus 300 s.
- worksharing_status, sync and relinquish: the "elements held" scan stops after 5 s (scanComplete, elementsScanned).
- Numbers and lists: a fractional value for a whole-number parameter is refused (it was rounded); a list of names
  refuses objects and nulls. Values above a documented maximum are still brought down to it.
- Receipts: at 65,536 reserved operation ids the oldest expired one is released instead of asking for a Revit restart.
- parameter_add warns that a definition written to the shared parameter file stays there if the batch rolls back.
- A dry run reports applied: true if Revit did not confirm the roll-back of its trial commit.
- Scratch projects are deleted on model_close and after 7 days untouched.
- Sessions of a Revit that crashed are skipped without probing their port.
- serverInfo.version is the server's version; the Codex config rewrite is atomic, idempotent and recognises
  [mcp_servers."revit"]; requirements are pinned and no longer pull the mcp CLI extra (recreate server\.venv to drop
  typer and rich from the exe).

## 0.26.4 - 2026-11-26

ChatGPT's 0.26.3 audit fixes (docs/0.26.3-AUDIT-CHANGES.md), reviewed, merged and tested live, plus one open item fixed.

- Documents: model_close only closes the very document Claude opened (a manual close and reopen of the same file no longer
  inherits the permission); Revit's close result is checked; model_open with activate on a model already open in the
  background activates it; scratch projects get a unique name and are never overwritten; batch_read refuses
  model_open / model_new / model_close as nested actions, rejects a non-positive max_seconds, always reads at least one
  file, deduplicates paths, refuses an ambiguous resume_after and reports background close failures in closeErrors.
- join_overlaps retries only after a confirmed rollback of a batch that holds nothing but join_overlaps.
- spaces_from_rooms: the duplicate check looks at spaces of the target phase, including the ones made in the same call;
  max now counts new spaces after the level filter, rooms are taken in a stable order (level, number) and a stop at max is
  reported (truncated).
- Server: split mode (revit_read / revit_edit) can run the four worksharing actions (worksharing_action and
  worksharing_params), and their failures are reported like edit failures.
- Tests: the HVAC tests pin their edits and the close to the HVAC copy they opened and exit non-zero on failure;
  exe_check no longer sends a real purge in its malformed-request probe.

## 0.26.3 - 2026-11-26

Roadmap phase 18 (MEP and HVAC), second part: spaces, zones, design airflow, air terminals, system membership. Tested on
the detached HVAC copy with the detached architecture model linked into it (nothing saved).

- spaces_from_rooms: one MEP space for every placed room of a linked architectural model, on the host level at the same
  elevation, with the room's name, number and height; the link type is made room-bounding; rooms that already have a
  space (found at the room point, or by number and name on that level) are skipped.
- space_airflow_set: spaces' design supply / return / exhaust airflow, as the engineer gives them (L/s).
- hvac_zone_create: an HVAC zone of given spaces on one level (Revit 2024; Revit 2027 replaced zones with system zones,
  so it refuses there for now).
- air_terminal_place: terminals of a given type at points and a height, with the given flows (L/s), optionally each
  connected to a main duct above (branch + tap / tee as mep_connect, following the main's pieces after a split). The
  flow is written to the parameter that drives the connector ("Flow") and checked; face-based types are hosted on a
  downward-facing reference plane. Each terminal joins the main's system before it is connected, so Revit does not make
  a new default system for it.
- mep_system_add / mep_system_remove: add elements' matching free connectors to an existing system; remove members
  (refused when it would empty the system, or for the base equipment, or for elements not in it).
- mep_connect is unchanged for callers (its core is shared with air_terminal_place).

## 0.25.4 - 2026-11-26

Roadmap phase 18 (MEP and HVAC), first part, tested on detached HVAC and plumbing copies (edits never saved).

- New reads: mep_flow (Revit's computed flow, velocity, friction and pressure drop per duct or pipe, totals per system;
  max_velocity / max_friction given by the engineer list the runs over them), mep_connectivity (open duct / pipe ends
  and equipment or terminal connectors in no system), air_terminals (flow and system per terminal, the MEP space it is
  in, and per space the terminals' supply total vs the space's design supply airflow).
- batch_read takes `actions`: up to 20 read actions run on each file while it is open.
- New edit operations: mep_route (a connected duct / pipe run along given points, elbows from the routing preferences;
  points in a line or turning back are refused), mep_connect (a branch from a terminal / equipment / run connector to a
  main: a tap, or a tee by splitting the main when the routing preferences have no tap; refused when the connector's
  line misses the main), mep_system_create (duct or piping system from the free connectors of given elements; the
  system type is given or found from the connectors' classification; connectors of other classifications are left out
  and listed; the base equipment's connector is the system's source, not a member, so a system needs one more element).

## 0.24.1 - 2026-11-26

Roadmap phase 16, first part: models as documents. Nothing here saves a model the user works on.

- list_documents: open models with their documentId, active, path, workshared, cloud, unsaved, opened by Claude.
- Reads take document_id of ANY open model (not only the active one) and read it without activating it. Reads that need
  the view or the selection refuse a background model; edits still need the active model.
- model_files: Revit version, workshared / central / local, central path, saved by, size and date of the .rvt files in a
  folder, without opening them (backups skipped).
- model_open: in the background or active; workshared files ALWAYS detached from their central (worksets kept or
  discarded); a file already open is reused. model_close: only models Claude opened, never the active one, never saved.
- model_new: a project from a template, in memory (read by document_id) or active (saved once as a scratch file under
  %TEMP%\RevitMcpScratch, since Revit can only activate a document with a path).
- batch_read: one read action over many files: each opened in the background, read, closed without saving; per-file
  result or error; max_files, max_seconds and resume_after.

## 0.23.1 - 2026-11-26

Roadmap phase 12 (worksharing), tested on a cloud (Autodesk Docs) test model.

- New actions, each its own request (never an edit operation, no dry run), behind the edit permission, with a
  document_id check and an operation_id receipt like edit: sync_with_central (comment, relinquish all / borrowed / none,
  compact, save local; needs confirm: true), reload_latest, relinquish (all / borrowed / worksets; needs confirm: true),
  checkout (elements and / or worksets). New read: worksharing_status (central path, cloud, user, elements and worksets
  held; per element checkout, owner, creator, last changed by, workset, model-updates status).
- Cloud models always save the local cache before and after a sync (Revit requires it; 0.23.0 skipped it and the sync
  was refused).
- Write actions other than edit mark their receipt as running only after their own checks, so a refused request
  (missing confirm, unknown workset) is a plain error, not "outcome unknown".

## 0.22.2 - 2026-11-26

- join_overlaps on real models: when Revit refuses a join at commit ("can't cut joined element"), the batch is run again
  (up to 3 times) without joining the elements Revit named, instead of the whole batch being rolled back. The pairs left
  out are listed in skippedCutConflict and a warning names the elements. Existing joins are never undone. Revit reports
  this failure with one element and under more than one failure definition, so the match is by element, not by message
  (0.22.1 matched one definition and did not trigger live; 0.22.2 fixes that).
- Dry runs of join_overlaps on workshared models warn that commit-time join failures show only on a real run (these
  dry runs do not commit on trial).

## 0.22.0 - 2026-11-26

Edit features of roadmap phases 10, 11 and 13. All values come from the engineer: nothing is sized or derived.

- crossing_opening: an opening in a host wall, slab, roof, ceiling, beam or brace where a duct, pipe, tray or conduit (host
  or link) passes through it: the run's cross-section plus the clearance given on each side, square to the face (walls
  rectangular, slabs and beams round or rectangular like the run). Refused when the run is more than 15 degrees off
  square or no longer passes through (an opening already clears it). Structure inside links cannot be cut.
- mep_run_create: straight ducts, pipes, cable trays and conduits between points with the type, system and size given
  (no fittings).
- room_create, room_separation: rooms or MEP spaces at points with names and numbers, or a room in every enclosed region
  that has none; room / space separation lines.
- analytical_member_create, analytical_panel_create: analytical members and panels, optionally associated with their
  physical element.
- load_case_create, load_combination_create, load_place: load cases; combinations from the factors given; point, line
  and area loads (kN, kN/m, kN/m2) on analytical members and panels, or on a physical element through its analytical one.
- list_spaces and room_create report the room name without the number (Revit's Room.Name joins both).

## 0.21.0 - 2026-11-25

Read features of roadmap phases 15 (P1), 13, 11, 10 and 14, built to work across linked models (a federated model
with architecture, MEP and structure links). Reads only; their edit counterparts come later.

- ray_cast: what lies above, below or beside a point or an element (host or link), through a 3D view and into links;
  hits nearest first with distance and point.
- clearances: clear distance from each element of a category (host or link) to the first element below / above;
  target categories, threshold (less_than), time limit with resume.
- mep_crossings: ducts, pipes, cable trays and conduits passing through beams, walls, slabs, columns and foundations,
  MEP and structure each in the host or a link: point, entry / exit, length inside, size, system, structural element.
- mep_systems, mep_quantities: systems (type, classification, members, base equipment, well connected); run lengths by
  size / type / system / level and counts of fittings, accessories, terminals, equipment and fixtures.
- list_spaces: rooms, areas or spaces with area, perimeter, volume, unplaced / not-enclosed status, totals by level.
- analytical_model, list_loads, steel_connections: analytical members and panels (role, section, releases, associated
  physical element), boundary conditions; load cases, combinations and loads in kN / kN/m / kN/m2; connections.

## 0.20.0 - 2026-11-25

Roadmap phase 7, second part: numbering, rebar containers, Revit 2027 splices. First live runs in Revit 2027.

- list_numbering (read): Revit's rebar, fabric and coupler numbering: each partition's numbers in use (ranges), count
  and gaps. Schemas are recognised by the parameter they number (Revit 2024 names every schema "NumberingSchema").
- rebar_numbering: remove gaps, shift a partition to start at a number, or change one number (calls kept in both
  Revit 2024 and 2027). Bars move to another partition with set_parameters (bip:NUMBER_PARTITION_PARAM).
- splice_type_create (Revit 2027): a splice type with the engineer's lap (and stagger) in bar diameters.
- rebar_splice (Revit 2027): splice bar sets by rules (max / min bar length, run-out) or at a line in a view; the
  result lists the new bar sets and their lengths. Refused in Revit 2024 with a clear message.
- list_reinforcement_types: Revit 2027 splice and crank types.
- rebar_list: rebar container items (one row per item).
- A missing required choice (e.g. 'action', 'kind') is reported as required instead of a null-reference error
  (built and compiled; live check with the next build).

## 0.19.0 - 2026-11-25

Roadmap phase 7 (reinforcement completion), first part. No design: bars, spacings, lengths, laps, hooks and cover are
the engineer's values or the model's own types; nothing is chosen by rule.

- path_reinforcement: bars perpendicular to a sketched path in a wall or slab (bar, spacing, length, face, flip,
  alternating bars, hooks, extra cover). Bars that leave the host are flagged (`barsBeyondHost`, with a hint to flip).
- fabric_area: welded mesh over a slab or wall (the whole host or a boundary), sheet type, location, cover and laps.
  Laps and cover are set after Revit lays out the sheets and read back: a value Revit does not keep is an error.
- fabric_sheet_place: one sheet at a point, rotated in the host plane; a sheet outside its host is refused with its size.
- Fabric sheet types without wire types are refused (they make sheets of 0 kg), and 'default' is refused in a model
  without fabric wire types.
- rebar_hooks: hooks of the model's hook types at the start / end of bar sets, with orientation and rotation; checks that
  the bar type permits the hook and the bar's style / shape can take it (Revit 2024 / 2027 API differences handled).
- coupler_place: a coupler of a given type on one or two bar ends; Revit's refusal reason is explained.
- rebar_annotate: multi-reference annotation (dimension across the bars plus tag) in a section, plan or elevation; the
  dimension runs along the set's distribution direction; a set laid out along the view is refused clearly; an
  annotation type without a tag type is reported.
- list_reinforcement_types (read): bar types (hooks allowed, 2027 mass), hook, path / area / fabric area types, fabric
  sheet and wire types, coupler and rebar annotation types.
- rebar_list: `systemKind` (area / path) for system bars, fabric sheets (cut size, kg) and couplers.

Not in this release: rebar in sloped / curved / irregular members, Revit 2027 splices, cranks and numbering schemas.

## 0.18.1 - 2026-11-25

API alignment audit of everything built so far (docs/API_ALIGNMENT_AUDIT.md). Every Revit API member the 2024 and 2027
add-ins reference (362 / 359 types, about 985 members, read from the compiled assemblies) exists and is not obsolete in
its Revit version. Fixes:

- Units: every spec with a length dimension follows the request `units`, not only `SpecTypeId.Length` (bar diameter,
  rebar cover / spacing / length, section dimensions, displacement ...); the same for area, volume and angle specs.
  Applies to reported values and to numbers given to set_parameters, filters, schedule filters and global parameters.
  parameterDetails name the unit of every measured value.
- Dry runs on models that are not workshared commit inside a transaction group that is rolled back, so they report the
  errors and warnings Revit raises only at commit (`trialCommit`, `revitErrors`, `revitWarnings`).
- rebar_list: in Revit 2027 the weight is Revit's own rebar mass (`weightSource: "model"`); Revit 2024 keeps d^2/162.2.
- Overlap volumes: a solid pair Revit cannot intersect no longer blanks the volume of the other pairs.

## 0.18.0 - 2026-11-25

Roadmap phase 6 completed (coordination and links). Reads only measure; nothing is moved or fixed for you.

- get_coordinates: internal origin, project base point and survey point (internal and shared positions, clipped),
  the active site location (angle to true north, east/west, north/south, elevation), all named locations, the site
  (place, latitude / longitude, time zone, GIS coordinate system) and a self-check of the shared transform. With
  `link=` it says whether a linked model sits where its own shared coordinates say (offset, rotation).
- list_annotations: dimension values per segment (shown text, value, override, prefix / suffix), spot dimensions, tag
  text and tagged element, text notes, in a view, a sheet or the whole model; flags overridden text, zero values,
  dimensions without references, orphaned tags and empty text (`only_issues`).
- link_clashes: hard clashes between host elements and a linked Revit or IFC model (solids intersected, volume and a
  point in host coordinates, grouped by category pair); category filters, minimum volume, time limit with resume.
- Edits link_reload (from the same or another file), link_unload (for everyone or only me in a workshared model;
  moved shared positions are not saved back to the link) and link_set (pin, overlay / attachment, relative /
  absolute path) for Revit links; reload and pin for CAD links. Reload and unload run after the commit; dry runs only
  check.
- list_links reports `fromIfc` for links created from IFC files.

## 0.17.1 - 2026-11-25

Protocol and robustness audit (done in a separate ChatGPT session, reviewed and corrected here). No new actions; full
record in `docs/0.17.0-AUDIT-CHANGES.md` and `docs/PROTOCOL_AUDIT.md`.

- Stricter input: unknown or misspelled tool / edit arguments (e.g. `dryRun`), `dry_run` that is null or inside an
  operation, unknown or null purge options, fractional pids and duplicate Excel headers are refused instead of ignored
  (checked in the server and again in the add-in). An edit batch is limited to 500 operations; 240 tool calls per minute.
- Failed edits (rollback, failed dry run, Excel conflicts) are now MCP tool errors carrying the full result and receipt.
  When the edit was committed and only a later save / export failed, the error says so and not to resend the edit.
- Edit receipts: an exception after the transaction starts is reported as `outcome_unknown` and that operation_id is
  never run again; a refused permission or a check that fails before the transaction (busy Revit, family document,
  wrong model, bad units) can be retried with the same operation_id.
- The server runs each call in a worker thread (stays responsive during long edits) and stops a cancelled workflow
  before its next bridge call or workbook save. Reply reading has an overall deadline, a 128 MB cap and envelope checks.
- select_revit binds to the session's connection (a recycled pid cannot redirect calls); a busy Revit is listed as busy,
  not unreachable; a corrupt bridge.json no longer hides an open Revit.
- Add-in: the default-Revit hand-over is serialised across Revit processes (a lock that times out no longer stops the
  bridge); stricter JSON parsing; incomplete request lines are not run; write timeout; failed start-up cleans up.
- Integer values (global parameters, schedule filters) must be whole numbers; geometry boxes use all eight corners and
  total volume is summed before rounding; geometry traversal is bounded; list_groups / list_assemblies index once.
- CAD outlines: limits on grid size and joins instead of running out of memory; build_package.bat stops when a
  compile or copy fails. MCP SDK pinned to 1.30.0.
- Installer: the server exe writes the MCP client settings itself (`--configure-clients` / `--remove-clients`)
  instead of a PowerShell script, which company script policies could block, leaving Claude Desktop without the
  "revit" entry and no message. It also writes the file when Claude Desktop is installed but was never started (the
  script skipped it), reads it back to confirm, leaves a broken JSON file untouched, and every result goes to the
  window and install_result.txt. install.bat now stops while Claude is running (it can write its settings back over
  the entry); `/claude_open` overrides.
- Review fixes on the audit: the receipt is marked running by the edit engine just before the transaction (the audit
  marked it before the checks, so "Revit is busy" would have read as an unknown outcome); the post-commit message above.

## 0.17.0 - 2026-11-24

Roadmap phases 8 (modify and documentation depth) and 9 (standards and data). No design: every value placed is given.

Phase 8
- flip: facing, hand or work plane of family instances (as the family allows); wall orientation.
- end_join: allow / disallow joins at the start / end of walls and framing; framing end extension (the length given).
- family_place_hosted: face-based families on a host face (nearest, top, bottom or side), work-plane-based families on a
  level or named reference plane, with a reference direction.
- Groups: group_create, group_place (model groups at points), ungroup; read list_groups.
- Assemblies: assembly_create, assembly_views (3D, elevations / detail sections, parts list, material take-off, sheet);
  read list_assemblies.
- schedule_set: filters (14 operators, numbers in request units / m2 / m3 / degrees), sorting / grouping with headers,
  footers, counts and blank lines, itemize, grand total, title / headers, and per field heading, hidden, alignment,
  totals, unit and decimals.
- Dimensions: dimension_rotated (chain along any plan direction), dimension_angular (two grids / reference planes /
  lines), dimension_radial (radius or diameter; Revit 2027 only, the 2024 API has no call), spot_coordinate.
  Spot slopes cannot be created through any Revit API.
- fix_warnings: new kinds duplicate_instances (copies deleted, lowest id kept) and overlapping_lines (a line within
  another deleted); both only when named in kinds, the default stays joined_disjoint.
- get_geometry: solids (volume, area, centroid, box), faces (kind, area, normal / axis, radius), curves, meshes; as
  modelled or original; also inside a Revit link.

Phase 9
- Global parameters: list_global_parameters, global_parameter_create (length, area, volume, angle, number, integer,
  text, yes_no, material; value or formula), global_parameter_set, global_parameter_associate (drive or clear an element
  / type parameter).
- Materials: get_material (identity, graphics, structural asset in kg/m3 / MPa / 1/C, thermal asset, appearance colour,
  materials sharing each asset); material_asset_set (structural / thermal values, render and shading colour,
  transparency; an asset shared with other materials is copied into a new asset for this material unless change_shared).
- list_keynotes: keynote file and entries, assembly code table, keynote / assembly code per type in use, missing counts.
- Export: export_dwf (merged or per view), export_dgn (per view; Revit's defaults, then the model's DGN setups),
  export_fbx (3D view), export_gbxml (from the building elements; the energy model it needs is made and rolled back).
  DWF, DGN and gbXML run inside a rolled-back transaction (Revit needs a modifiable document for them).
- Several Revit sessions: opening a second Revit no longer moves Claude to it (bridge.json now names the first one
  started, or the one where MCP Status was pressed); with several open, reads go to that default and `ping` lists the
  others, and edits are refused until `select_revit` picks one. With one Revit open it is used whatever bridge.json
  says, so closing the default (it hands over to another open Revit) or a crash no longer leaves "Revit is not
  reachable" while a Revit is open. Session files of crashed Revits are removed by the next Revit that starts.
  `list_revit_sessions` marks the default.
- Installer: install.bat / uninstall.bat show the account they install for and stop when it is not the desktop user
  (an elevated "Run as administrator" window under another account, e.g. on a domain controller, used to install
  into that account's profile); /this_user overrides. New package\check_user.ps1.
- Not working live yet: export_dgn without a DGN setup in the model (give `seed`), export_gbxml on a model without a
  compatible energy analysis model.
- Shared fix: spot_elevation and spot_coordinate place the spot on a point of the face itself (the centre of the
  face's box could fall outside an L-shaped or holed slab: "Spot Dimension does not lie on its reference").

## 0.16.0 - 2026-11-24

Roadmap phase 6, first item: read elements inside linked Revit models. Reads only; no design.

- New `link` parameter (instance id, link type id or file name from list_links) on get_elements, get_element,
  count_by_category, list_types, list_levels and list_grids: the action reads the loaded link's document. Ids, types and
  levels in the result are the linked model's own.
- New `coordinates` parameter with link: `host` (default) applies the link's total transform to points, curves and
  rotations; `link` reports the linked model's own internal coordinates. Boxes in host coordinates are the axis-aligned
  box of the transformed corners. Every result with link carries a `link` block (id, name, document, coordinates,
  transform) so the convention is always stated.
- get_elements / count_by_category with link and `view`: the link's elements visible in that host view (Revit's
  host-view link collector).
- list_levels with link: `elevation` in the reported coordinates and `linkElevation` in the linked model.
- list_links: per Revit link also `path`, `attachment`, `nested`, `loaded`, `document`, `workshared`, and `transform`
  (origin, plan rotation, tilted / mirrored flags).
- A link that is not loaded, an unknown name, or a file placed more than once gives a message listing what to give.
- New `plugin/Core/LinkScope.cs`; `Describe.Location` / `Describe.Box` take an optional transform (host results
  unchanged).

## 0.15.0 - 2026-11-24

No design in the bridge: reinforcement and joist spacing take the engineer's values only.

- rebar_column, rebar_beam, rebar_footing, rebar_area: removed every built-in engineering default (bar counts, spacings,
  cover, 40 Ø anchorage, 50 Ø laps, 12 Ø / 150 mm bend legs, 200 mm feet, end zones of max(long side, H/6, 450) and 2 x
  depth, 100 mm end spacing, 150 mm starter ties, 12 m stock length). A missing value stops the operation with the list
  of values to give.
- New parameters: rebar_column bend_leg, foot_length, starter_tie_spacing; rebar_beam bend_leg. top_bar is required.
- End zones are applied only when end_zone is given; starter ties only with starter_tie_spacing; bars are split with
  laps only when stock_length is given. top / bottom "auto" stays available as an explicit choice (a geometric rule).
- A beam anchorage that does not fit straight goes to the far face with the given bend_leg and is reported for checking;
  it no longer lengthens the bend to make up the anchorage.
- beam_system_create: spacing is required.
- The tool description now states the no-design rule (NO_DESIGN_NOTE).
- From the live test on Task 04 (dry runs): values that depend on top / bottom / ends are asked for only once that choice
  is given; a bend or U-bar leg shortened by the member size is now reported (column top bend, beam bend, footing U
  bars); a missing top_bar for a top mesh joins the list of missing values.

## 0.14.0 - 2026-11-23

Installer package, as in the Civil 3D bridge: nothing to install by hand on the user's PC.
- build_package.bat: builds the add-in for Revit 2024 (net48) and 2027 (net10) against the installed Revit or
  refs\<year>\ (else plugin\prebuilt\<year>\), the MCP server as one exe (PyInstaller, revit-mcp-server.exe), and
  dist\RevitMcp.zip + dist\RevitMcp-source.zip. Log package_build.txt.
- package\install.bat: installs the add-in for each Revit found, the server in %LOCALAPPDATA%\RevitMcpBridge, clears the
  internet mark on the unzipped files (Revit 2024 / .NET Framework will not load a marked DLL), and adds "revit" to
  Claude Desktop (normal and Microsoft Store config) and Codex through package\configure_clients.ps1, keeping the other
  servers and backing each file up. Log install_result.txt.
- package\uninstall.bat: removes the add-in from every Revit year, the server, and the "revit" entries.
- README: install section split into option A (installer zip) and option B (source folder), as in civil3d-mcp.
- No add-in or server behaviour changed since 0.13.3.

## 0.13.3 - 2026-11-23

- Fixed a Revit 2024 native crash during purge preview rollback. Purge previews enumerate first-pass candidates. The updated server requires protocol 4 for edits to keep previews off older add-ins.

## 0.13.2 - 2026-11-23

- Purge protects dependents named in keep lists and counts all deleted IDs. Parameter binding merges categories per definition. Phase updates succeed or roll back per element.
- Rebar placement deduplicates hosts, applies side cover using each layer’s diameter and splits beam and footing bars within stock, including end legs and laps. Incomplete bar bending schedules are refused before saving.
- Each edit targets a captured document. Transaction failure handling permits automatic detach only for the exact join that produced the identified failure. Overlap scope applies to both elements.
- Duplicate parameter names require a stable selector except for recognized Revit column and sheet built-ins. Deployment stages the DLL and manifest and restores previous files if replacement fails.

## 0.13.1 - 2026-11-23

From the first live test of 0.12 / 0.13 on Revit Task 04:
- Revit 2024 closed during a dry-run batch (parameter_add, phase_set, standards_copy, purge). Suspected cause:
  standards_copy copied line styles as GraphicsStyle elements between models. Line styles are now recreated as
  sub-categories of Lines (weight, colour, line pattern by name, pattern recreated if missing).
- parameter_add: a dry run works on a temporary copy of the shared parameter file (the file is outside Revit's undo).
- rebar_beam: a member meeting the beam at an L-corner (overlapping its end) is found as a support; bars run to
  cover and bend 90 degrees (was reported as a free end).
- rebar_column on a footing: locating ties for the starter bars inside the footing (hosted by the footing).
- Verified live in 0.13.0: column on footing (bars on the mesh, 200 mm feet outward, 800 lap above, ties 100/150/100),
  roof column (start at column below, 188 mm inward bend), beam start anchored to far face of the column + 192 bend,
  footing U bars (244 up, under the top mesh); model_health, list_parameters, list_phases, list_worksets.

## 0.13.0 - 2026-11-23

Roadmap phase 5, model management:
- Reads: model_health (size, warnings top 10, in-place families, CAD linked / imported, unloaded links, views not on
  sheets, unused templates and group types, purgeable count, attention list), list_parameters (project / shared
  parameters with GUID, data type, group, binding, categories; shared parameter file contents), list_worksets
  (worksets; per element workset, checkout status, owner, creator, last changed by), list_phases (phases, phase
  filters, design option sets).
- Edits: parameter_add (from the shared parameter file, created there if missing; extends categories of a bound
  parameter), parameter_remove, purge (Document.GetUnusedElements, several passes, keep lists), standards_copy (view
  templates, filters, text / dimension types, patterns, materials, wall / floor types, title blocks, line styles from
  another open model; same names kept), workset_create, workset_set, phase_set.
- The bridge's own shared parameter file (%LOCALAPPDATA%\RevitMcpBridge\SharedParameters.txt) is used when the
  model has none; the application's shared parameter file setting is restored after each call.

## 0.12.0 - 2026-11-23

Reinforcement detailing:
- rebar_beam: bars anchored into the supports found past each end face (column, girder, wall): straight when the
  support is deep enough for the anchorage, else as far as the support allows plus a 90 degree bend (bottom bars up,
  top bars down); lapped into a collinear next span; stop at cover at a free end. Bars longer than stock_length are
  split with laps. Stirrups closer over end zones (default 2h @ min(spacing, 100)). New: ends, anchorage_d, lap_d,
  end_zone, end_spacing, stock_length. Result lists how each end was detailed and the clear span.
- rebar_column: top auto = lap above (column above) or bend inward (no column above); bottom auto = stand on the
  footing mesh with outward feet (footing below), start at the member below otherwise. Ties closer at both ends
  (default zone max(long side, h/6, 450) @ min(spacing, 100)). New: top, bottom, lap_d, footing_cover, end_zone, end_spacing.
- rebar_footing: end_bends (bottom bars turned up to under the top mesh), bend_leg, lap_d, stock_length.
- Bends are drawn into the bar path (no hook types), so 2024 and 2027 behave the same.
- Anchorage / lap are multiples of the bar diameter set by the user (defaults 40 / 50), not calculated to a code.

## 0.11.4 - 2026-11-23

- rebar_beam: the bar length comes from the beam's placed concrete (support face to support face); only the section
  comes from the shape before joins. In 0.11.3 the length came from the family's default geometry (bars 495 mm).
- rebar_beam reports lengthMm and a note when a slab is joined to the beam (top bars in the slab zone may get
  Revit's "outside of its host" warning).
- Column and footing unchanged: verified in 0.11.3 (column bars full height with 40 mm cover).

## 0.11.3 - 2026-11-23

- Reinforcement: bars are sized from the member's own concrete before joins. Before, a slab joined over a column
  or beam cut their tops, so column bars stopped ~190 mm short, beam top bars sat ~260 mm below the beam top, and
  beam bars started at the column face. Falls back to the joined shape if the original geometry is not usable.

## 0.11.2 - 2026-11-23

Re-test of 0.11.1 on "Revit Task 04" (dry runs): revisions, sheet export, view range, slab corner move / point add and
spot elevations confirmed. Clearer messages: a slab Revit offers no shape editing for; a beam whose top face is covered
by a joined slab.

## 0.11.1 - 2026-11-23

Fixes from the live test of 0.11.0 (Revit 2024, "Revit Task 04" with 273 bar sets; all edits as dry runs).

- Revisions: models that number revisions per sheet made revision_create and list_documentation fail (Revit refuses
  the project-wide revision number there); the number is now reported as null.
- Same-name parameters with different values: when exactly one is editable it is used (a sheet's Sheet Number beside
  the read-only viewer sheet number made params_to_excel fail on sheets).
- slab_shape: corners are listed after shape editing is switched on (regenerate); a refused point gives a clear
  message with the slab's corners.
- spot_elevation: falls back to the element's full geometry when its top face is hidden in the view (beams under a
  slab).
- view_set view_range: a refused range reports the view's current planes.

## 0.11.0 - 2026-11-23

Roadmap phases 2 (documentation), 3 (reinforcement) and 4 (modelling gaps). Not yet tested live.

- Documentation: `filter_create`, `filter_apply`, `color_by_parameter`, `graphics_override`, `view_template_create`,
  `view_template_apply`, `dimension_elements` (chains through element faces and grids), `spot_elevation`,
  `revision_create`, `revision_cloud_create`, `sheet_layout` (several views / schedules on a sheet); `viewport_place`
  places schedules; `view_set` assigns scope boxes; read action `list_documentation`.
- Reinforcement: `rebar_column`, `rebar_beam`, `rebar_footing`, `rebar_area`; read action `rebar_list`; server
  action `bbs_report` (bar bending schedule workbook). Rebar creation uses the 2024 hook overload or the 2027
  BarTerminationsData overload.
- Modelling: `floor_create` slope arrow, `slab_shape`, `beam_system_create`, `brace_create`.
- Describe.ToInternal shared by set_parameters and filter rules.

## 0.10.1 - 2026-11-23

- join_overlaps: Revit's default fix is applied again to errors on elements joined in the batch ("Can't cut joined
  element"); 0.9.2 still insisted on the detach resolution, which Revit did not offer, and rolled back (live test).
- Blocked items worked around: `legend_create` (empty legend by duplicating an existing one);
  `repeating_detail_place` (copies a placed repeating detail from this model or another open one and reshapes it);
  `detail_component_place` with `along` (a component repeated along lines at a spacing, turned to the line).

## 0.10.0 - 2026-11-23

Roadmap phase 1: drafting and detailing.

- New read action `list_detailing`: line styles, filled region types, detail components, detail groups, repeating
  detail types, drafting views and legends, in the active model or another open one.
- New edit operations: `drafting_view_create`, `region_create` (filled and masking regions: polygons, holes, circles,
  boundary line style), `detail_component_place` (point- and line-based), `detail_group_place` (active view),
  `callout_create`, `view_duplicate` (plain, with detailing, dependent), `view_set` (name, scale, detail level,
  discipline, crop, view range), `views_copy_from` (drafting views and legends from another open model).
- `detail_lines_create` draws arcs (`mid`, as documented; the old code drew a straight line) and polylines, with a
  line style per call or per line; moved to Edit/DetailOps.cs.
- `model_lines_create` draws arcs (`mid`) on the arc's own plane.

## 0.9.2 - 2026-11-22

Fixes from the live test of 0.9.1 on the KTR15 detached model (Revit 2024).

- Parameters with the same name: Revit's own pairs (Base Level, Base Offset ... on columns: schedule + family
  parameter) hold the same value, so the editable one is used; only same-name parameters with different values are
  refused. 0.9.1 refused get_elements and params_to_excel on every column.
- join_overlaps: "Can't cut joined element" is resolved again (Revit's detach) when it concerns an element joined in
  this batch; 0.9.1 needed both elements named in the error, Revit names one, and the whole batch rolled back.
  Pairs whose overlap volume Revit cannot compute are joined again (they intersect), as in 0.8.0.
- Build with Revit open: after a successful compile the loaded DLL is moved aside and the new one copied (restart
  Revit to load it); a failed compile still leaves the installed add-in untouched.

## 0.9.1 - 2026-11-22

Review of 0.9.0 (made with ChatGPT) and merge into the main folder.

- Edits work again without extra values: `operation_id` is generated when omitted and `document_id` is checked only
  when given (0.9.0 refused every edit without both, and needed a new id after the permission dialog).
  `excel_to_model` follows the same rule.
- Restored the error hints for a Revit that cannot be reached (MCP Status / select_revit) and for an edit that times
  out (permission dialog or running command).
- Config snippets regenerated for the main folder.
- Docs and smoke test updated; see docs/IMPLEMENTATION_LOG.md for the 0.9.0 changes.

## 0.9.0 - 2026-11-21

- Bind edits and multi-call workflows to the active document. Expose edit receipts for retry and status checks.
- Preserve parameter identities and workbook baselines. Report Excel conflicts and applied counts separately.
- Classify quantities before calculating concrete totals. Report direct overlap review pairs and resume scans at the pair boundary.
- Report deferred save, export, family, and view outcomes. Fail deployment when the installed add-in cannot be copied.
- Generate current-folder Claude and Codex configuration snippets. The server and add-in must both be updated for writes.

## 0.8.0 - 2026-11-20

Code restructure. Every action, edit operation and parameter keeps its name and behaviour; the live-tested results do not change.

- Add-in, shared helpers instead of copies:
  - Core/Units.cs: one place for mm / m / m2 / m3 conversions (no 304.8 or 0.3048 literals elsewhere).
  - Core/Materials.cs: an element's materials, "is steel", generic-material test, material by name
    (was repeated in QaRead, QuantityRead, MaterialOps, Geo).
  - Core/Find.cs: Scope (category / view / level filter used by take-off and QA), Families, FamilyNamed.
  - Core/Describe.cs: element labels and paging of long lists.
  - Core/Poly.cs: polygon area, inside test, centroid, tidy, self-crossing test, CurveLoop from points
    (was in CadPairs, CadRaster, CadMemberOps and EditContext).
  - Core/CadSections.cs: section size from a type (parameters or the first 'AxB' in its name), matching and
    creating sized types (was in Cad.cs, CadOps and CadMemberOps).
  - Cad.cs: the "already modelled here?" checks for columns, beams, walls and slabs in one region.
  - StructureOps: PlaceBeam / PlaceWall used by beam_create, wall_create, beams_from_cad and walls_from_cad.
  - FamilyOps: family_material_set and family_material_link share one open -> change -> load back -> report routine.
- Loops: sheets_from_views looks up placed views once (was one viewport scan per view); fix_materials counts the
  planned elements per type once (was a scan of the plan per group).
- Server: xlsx_util.py holds the workbook header style, path checks and cell values for qs_report and excel_io;
  the dispatcher is two tables (server actions that read, server actions that edit), checked against the catalogue by
  the smoke test; repeated parameter wording in catalog.py is shared.
- README rewritten: every feature, grouped, with how to use each workflow.

## 0.7.1 - 2026-11-20

- slabs_from_cad mode outer: after snapping, spikes and straight-through corners are removed and the outline is tested for
  self-crossing; if snapping made it cross itself the grid outline is used (snappedToCad false). First live run on the
  KTR15 First Floor DWG: 1 outline of 2445 m2 / 522 corners, rejected by Revit as self-crossing.
- preview: draw the outlines as model lines instead of making slabs. Slab results include the outline's box.

## 0.7.0 - 2026-11-20

- slabs_from_cad mode 'outer': the slab outline is the outer outline of everything on the given layers (slab edge, beams,
  columns together), found on a grid: curves drawn and thickened to close gaps, the outside flood-filled, the outline traced,
  pulled back, simplified and snapped to the nearest CAD vertex. Openings from 'opening_layer'. For drawings where no
  single layer holds a closed slab edge (KTR15 First Floor: edge broken at columns, dashed curved edge, beam faces as edge).

- family_material_set / family_material_link: report names were read from the replaced Family object after a reload
  (InvalidObjectException after the change had succeeded); names are now taken before the reload.
- Live 0.6.5: 9 KTR15 steel families set (built-up ST-52/3, rolled / SHS / UPN ST-44/2) in Revit 2024 and 2027;
  check_materials 0 problems of 917 in both.

## 0.6.5 - 2026-11-20

- family_material_set: set the solids of chosen families to one material directly (KTR15 steel families had their only
  extrusion on <By Category>, so Object Styles' RC C30 showed). family_material_link failed in Revit while linking the
  solid to the built-in Structural Material ('Document regeneration failed'); errors now include inner exceptions.

## 0.6.4 - 2026-11-20

- family_inspect (read): parameters, solids with their material and linked parameter, nested families of a loaded family.
- family_material_link: reports the step that failed and Revit's own failure messages from the family document
  (0.6.3 failed on the 9 KTR15 steel families with only 'Document regeneration failed').

## 0.6.3 - 2026-11-20

- family_material_link: open families whose solids carry a fixed material (KTR15 steel families had RC C30 inside),
  link the solids' material to Structural Material and load them back, keeping project type values.
- fix_materials: notEffective grouped by type.
- Live: Revit 2027 editing confirmed (fix_warnings + fix_materials, 304 elements verified); concrete materials fixed in 2024.

## 0.6.2 - 2026-11-20

From the live run of 0.6 / 0.6.1 on the KTR15 model (Revit 2024; Revit 2027 read checks passed):
- fix_materials: uses the element's own Structural Material when it is an instance parameter (M_Concrete-Rectangular Beam
  and most structural families; the type's built-in one is unused), and re-reads every element after the change:
  'notEffective' lists elements whose geometry still shows the old material.
- slabs_from_cad: edge pieces are bridged to their nearest free end (shortest gaps first), so dashed edges and edges
  broken at columns close into outlines; 'gap' sets the largest gap.
- sheets_from_views: exclude_contains.

## 0.6.1 - 2026-11-20

- fix_materials: material fixer by rule (steel members, Revit default materials, filters by category / family / type / level /
  current material). Type-level where every element of the type is fixed, else per element; slab / wall layer materials only
  when the whole type is fixed.
- Steel check: material class 'Steel' (Revit's S235 / S275 / S355) now counts as metal, not only 'Metal'.

## 0.6.0 - 2026-11-20

- beams_from_cad / walls_from_cad: members from pairs of parallel edge lines (or concentric arcs), on their centre line,
  typed by width (beams can create missing widths from a base type); already modelled members skipped.
- slabs_from_cad: slabs from closed outlines (polylines, circles, or lines / arcs chained end to end), inner outlines become openings.
- sheets_from_views: sheet sets, one per view, numbered from a start number, named from a template, view template / scale, view centred.
- CAD layers can be given as a list ('S-BEAM, S-BEAM-HDLN').
- 0.5.1 checked live: steel / concrete split, create_types (5 First Floor columns placed exactly on the DWG outlines).

## 0.5.1 - 2026-11-20

From the first live run of the CAD tools on the First Floor slab DWG:
- Column matching respects material: steel outlines (H / I) only match steel families, rectangles and circles only non-steel
  (three 650x1200 steel outlines had matched the concrete C3 650x1200).
- Sizes from type names use the first 'AxB' ('BU 2000x700x22x35' is 2000 x 700, not 22 x 35).
- columns_from_cad create_types / type_name: create the missing column sizes from a base type, then place them.

## 0.5.0 - 2026-11-20

- CAD to model: read action cad_columns (column outlines on a DWG layer, fitted with size and rotation, matched to column types)
  and edit operations columns_from_cad and grids_from_cad. Touching curves form one column, so steel H / I outlines drawn
  in pieces are found too; columns already standing at the base are skipped.
- Warning fixer: edit operation fix_warnings unjoins 'joined but do not intersect' pairs and lists the other warnings.
- set_parameters: element-id parameters (levels, materials, phases, types) accept a name as well as an id.

## 0.4.1 - 2026-11-20

Fixes from the first live run of 0.4:
- find_overlaps / join_overlaps crashed ("Collection was modified") whenever duplicates were found; fixed.
- opening_create: beams and braces now work: a sleeve through the web ('face' web, circle or width x height, at mid depth or a given z) or a hole through the top ('face' top).
- grid_create / grid_layout: new grids span every level, so they show in all plans (API grids used to stop below the upper levels).
- New edit operation grid_extents: stretch existing grids to every level.
- dimension_grids: when named grids exist but do not reach the view's level, the error says so and points to grid_extents.
- Excel: the Levels 'plan' column accepts TRUE / FALSE; params_from_excel batch results no longer list empty fields.

## 0.4.0 - joins that commit, openings, annotation, Excel

- join_overlaps (first live run: Revit refused the whole batch over 6 "Can't cut joined element" errors in join chains):
  now applies Revit's own resolution (unjoin that pair) and reports it in resolvedByRevit; pairs that only touch are
  skipped (they produced "joined but do not intersect" warnings).
- Duplicates: in each group of elements inside each other the LARGEST is kept (0.3.1 proposed deleting a column that
  contained the others); each candidate is marked identical or contained.
- opening_create (slab / roof / beam polygon or circle, rectangular wall openings) and shaft_create.
- tag_elements (category tag, skips tagged elements) and dimension_grids (chain dimensions per set of parallel grids).
- Server: params_to_excel / params_from_excel (only changed cells, dry run, 500 elements per Undo step),
  excel_template / excel_to_model (levels, grids, columns, beams, walls, slabs, footings in one batch).
- Any edit batch can let Revit resolve its own errors when an operation asks for it (FailureCollector.ResolveErrors).

## 0.3.1 - duplicates are not overlaps

- First live run of find_overlaps on the KTR15 model: 470 pairs, 70.5 m3 counted twice - of which 27.1 m3 were identical
  columns modelled twice. Same-category elements (almost) entirely inside each other are now reported as duplicates
  (keep / delete ids) and join_overlaps skips them; joining a duplicate would hide the error instead of fixing it.
- qs_report: duplicates get their own table on the QA sheet, a line in the summary and a warning.

## 0.3.0 - trustworthy quantities

- find_overlaps (auto-join check): element pairs whose geometry overlaps but that are not joined, with the volume counted
  twice, grouped by category pair; time-limited with resume_after for big models; steel pairs skipped by default.
- join_overlaps: joins them all in one batch; the cut order follows a category priority (default foundations, columns,
  walls, beams, floors - the earlier one keeps the shared volume).
- formwork_takeoff: side, soffit and top face areas per type / level; formwork = sides + soffits of beams and slabs.
- material_takeoff: group_by level or type, and exclude_steel.
- qs_report (server): one .xlsx with Summary, Concrete (grade x level), Elements, Steel, Rebar, Formwork, QA, Notes;
  totals are Excel formulas; overwrite protection. Needs the openpyxl package (setup_server.bat installs it).
- check_materials: level filter.
- Fix: a dry run no longer creates the export folder.

## 0.2.0 - small, high-priority features

- Curved grids, walls and beams: give a 'mid' point on the arc. Sloped beams: give a z per point. Arcs are read back
  with their mid point and radius.
- steel_takeoff: steel weight by section (count, length, volume, kg, kg/m), independent of the material assigned.
- check_materials: elements with no material, a Revit default material or a name outside your pattern, and steel
  members carrying a non-metal material.
- check_names: naming-convention check for views, sheets, types, levels, grids, materials, families, view templates.
- section_create (along a line, a straight grid or through an element) and elevation_create (marker + chosen directions).
- export_pdf / export_dwg: 'sheets' wildcard filter (e.g. S-1*) and 'name_template' for one file per sheet.
- types_create: many types from one base type (a whole column or beam schedule), with skip / update for existing ones.
- Several Revits at once: each writes its own connection file; list_revit_sessions and select_revit choose one.

## 0.1.2 - first live edit test (Revit 2024, detached KTR15 G26 model)

- Edit path tested: level with plan, grid, 4 columns, 4 beams, slab in one transaction; dry run, then committed.
- beam_create: sets the beam's justification itself (default: top of beam at the level, centred on the line), because
  families differ (the KTR15 family placed beams above the level and to one side). New parameters z_justification and
  y_justification; 'family' keeps the family's own setting.
- Edit permission: the first edit no longer waits for the dialog (Claude's connection gave up after 80 s). It returns at
  once, the dialog opens in Revit, and the edit is sent again after Yes.

## 0.1.1 - first live test (Revit 2024, KTR15 G26 model)

- All read actions answered against a real model (284 columns, 419 framing, 137 foundations, 14 CAD files).
- count_by_category: physical elements only; sketches, materials, sun path and base points left out; CAD files counted together.
- material_takeoff: elements without a material (e.g. steel sections) are no longer skipped; listed as "(no material assigned)".
- get_element: choice parameters (justification, structural usage ...) show Revit's text next to the number.

## 0.1.0 - first version

- Add-in for Revit 2027 (.NET 10) and Revit 2024 (.NET Framework 4.8) from one source, no third-party DLLs.
- One MCP tool `revit(action, params)`: 24 read actions and 43 edit operations inside the single `edit` action.
- Same safeguards as the Civil 3D bridge: localhost + per-session token, one-time edit permission per Revit session,
  one transaction (one Undo step) per edit batch, dry run, audit log, overwrite protection for exported files.
- Read: model, levels, grids, views, sheets, types, elements and parameters, selection, links, geometry of linked CAD
  files by layer, quantity / material / rebar take-off, schedules, Revit warnings.
- Edit: levels and grids, columns, beams, walls, floors / slabs, footings, wall foundations, any level-based family;
  parameters, types, move / copy / rotate / mirror / delete, joins; views, sheets, schedules, text and lines;
  link DWG / DXF and Revit models; export DWG, IFC, PDF, NWC, PNG, schedule CSV; save.
- Not yet: placing rebar, openings / shafts, dimensions and tags, curved walls / beams / grids, synchronising with
  central, the Family Editor.
