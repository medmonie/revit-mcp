# Roadmap

Planned and finished work for the Revit MCP bridge, by phase. S = one build batch, M = one or two batches with a live
test, L = several batches. Status as of version 0.32.0 (28 November 2026).

| Status | Meaning |
|---|---|
| Done | Built for Revit 2024 and 2027 and tested live |
| Built | Built and compiled for both releases; live test pending |
| Planned | Not started |
| Not possible | The Revit API does not allow it |
| Out of scope | Left out by rule: the bridge never designs |

Priority: High, Medium, Low. The bridge models, reads, checks and documents; it never designs, so every planned
feature places or reads what the engineer gives.

The whole Revit API (2024 and 2027: 2,713 public types) is mapped against the bridge in the
[Revit API capability map](https://claude.ai/artifact/1TPLW8RrsshSPtNaz7fxiJ) (Sheet, 25 Nov 2026): 90 capabilities,
36 built, 20 partly built, 22 planned or not built. Its Build plan tab gives each gap a phase and a priority
(P1 first). Agreed build order:

1. Phase 6 (P1): coordinates read, link management, annotation values, clash check against a linked Revit / IFC model. Built in 0.18.0, done (tested on both releases) in 0.30.1.
2. Phase 7 (P1 / P2): path and fabric reinforcement, then couplers, hooks, rebar tags, numbering, 2027 splices.
3. Phase 7 (rest): sloped / curved members, 2027 cranks. Phase 15 (P1): ray casting (what is above / below, clearances); Phase 16 (P1): open / close models, batch reads.
4. Phases 10, 11, 12, 13, 14 by their P2 items, then the P3 items.

## Phase 1 - Drafting and detailing (done)

| Feature | Effort | Status |
|---|---|---|
| Drafting views | S | Done |
| Detail lines: arcs, polylines, line styles | S | Done |
| Filled and masking regions | M | Done |
| Detail components (points, along a line, line-based) and detail groups | M | Done |
| Callouts, duplicate views, view settings (scale, crop, view range, scope box) | S | Done |
| Copy drafting views / details from another open model (`views_copy_from`) | M | Done (tested 0.23.1 from Task 02) |
| Repeating details | - | Not possible (API cannot create them; existing ones are listed) |
| Legends | - | Not possible to create from nothing; an existing legend can be duplicated |

## Phase 2 - Documentation (done)

| Feature | Effort | Status |
|---|---|---|
| Dimensions to element faces | L | Done |
| Spot elevations | M | Done |
| View filters, colour by parameter, graphic overrides | M | Done |
| View templates: create from a view, apply | M | Done |
| Revisions and revision clouds | M | Done |
| Several views and schedules per sheet, auto-arranged | M | Done |

## Phase 3 - Reinforcement (done)

| Feature | Effort | Status |
|---|---|---|
| Column bars and ties; laps into the column above, bends at the roof, feet on the footing, closer ties at the ends, starter ties in the footing | L | Done |
| Beam bars anchored into supports (straight or bent), corner supports, laps into the next span, stock-length splitting, closer stirrups at the ends | L | Done |
| Footing meshes, top mesh, U bars | M | Done |
| Slab area reinforcement | M | Done |
| Bar list (`rebar_list`) and bar bending schedule to Excel | M | Done |
| No defaults: every engineering value from the engineer (0.15.0) | M | Done |

## Phase 4 - Modelling gaps (done)

| Feature | Effort | Status |
|---|---|---|
| Sloped slabs (slope arrow, slab shape points) | M | Done |
| Beam systems | M | Done |
| Braces | S | Done |

## Phase 5 - Model management (done)

| Feature | Effort | Status |
|---|---|---|
| Model health report (`model_health`) | S | Done |
| Project and shared parameters: list, add from a shared parameter file, remove | M | Done (0.30.1: real add and remove tested in a scratch, Revit 2024 and 2027) |
| Purge unused (preview, then per-element purge) | S | Done |
| Copy standards from another open model (templates, filters, types, patterns, materials, title blocks, line styles) | M | Done (tested 0.23.1 from Task 02) |
| Worksets: list, ownership, create, move elements | S | Done (tested 0.22.2 on a detached workshared copy) |
| Phases and design options: read; phase created / demolished | S | Done |
| Create non-shared project parameters; move elements into a design option | - | Not possible (no API) |

## Phase 6 - Coordination and links (done)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Read elements inside linked Revit models (with the link transform) | Read | High | M | Done (0.16.0) |
| Clash check against a linked Revit or IFC model | Read | High | L | Done (0.18.0, hard clashes; IFC links are linked by Revit Insert > Link IFC) |
| Link management: reload, unload, change path, pin | Edit | High | S | Done (0.18.0) |
| Project base point, survey point, shared coordinates: read | Read | High | S | Done (0.18.0) |
| Annotation values: dimension values, tag text, for drawing QA | Read | High | S | Done (0.18.0) |

## Phase 7 - Reinforcement completion (done)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Path reinforcement for walls and slabs (given values) | Edit | High | M | Done (0.19.0; re-tested 0.32.0 on Revit 2024 and 2027) |
| Fabric sheets and fabric areas | Edit | High | M | Done (0.19.0; re-tested 0.32.0) |
| Rebar hooks from the model's hook types (given by the engineer) | Edit | High | M | Done (0.19.0, on existing bar sets; re-tested 0.32.0) |
| Rebar tags and rebar views (sections through members) | Edit | High | M | Done (0.19.0 rebar_annotate; sections by section_create; tags by tag_elements; re-tested 0.32.0) |
| Couplers | Edit | Medium | M | Done (0.19.0; re-tested 0.32.0) |
| Rebar in sloped, curved and irregular members | Edit | Medium | L | Done 0.32 (rebar_beam: sloped beams along their axis, level curved beams with arc bars and stirrups along the arc; rebar_column: slanted columns; rebar_from_curves: planar sets or free-form bars along the engineer's centrelines; column_create slanted) |
| Path reinforcement, couplers, rebar containers in rebar_list | Read | Medium | S | Done (0.19.0 / 0.20.0; re-tested 0.32.0) |
| Revit 2027: splices by rules, cranks, numbering schemas | Edit | Medium | M | Done: splices (0.20.0), numbering read and renumber (both versions), 0.32 crank_type_create / rebar_crank_set (cranks Revit cannot form are refused) and numbering_schema_create (parameter checked against the filter) |

## Phase 8 - Modify and documentation depth (done)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Flip facing and hand | Edit | Medium | S | Done (0.17.0) |
| Wall and beam end joins (allow / disallow, extensions) | Edit | Medium | M | Done (0.17.0) |
| Face-based and work-plane-based families | Edit | Medium | M | Done (0.17.0) |
| Groups and assemblies: read, create, assembly views | Read + Edit | Medium | L | Done (0.17.0) |
| Schedules: filters, sorting, grouping, formatting | Edit | Medium | M | Done (0.17.0) |
| Dimensions: rotated, angular, radial | Edit | Medium | L | Done (0.17.0); radial needs Revit 2027 (tested 0.30.1) |
| Spot coordinates | Edit | Low | S | Done (0.17.0) |
| Spot slopes | Edit | Low | - | Not possible (no API) |
| fix_warnings: more warning types with one safe fix | Edit | Medium | M | Done (0.17.0) |
| Raw element geometry (faces, edges, solids) read | Read | Low | S | Done (0.17.0) |

## Phase 9 - Standards and data (done)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Global parameters: read, create, set | Read + Edit | Medium | S | Done (0.17.0) |
| Material assets (structural, thermal, appearance): read, set | Read + Edit | Medium | M | Done (0.17.0) |
| Keynotes and assembly codes: read | Read | Low | S | Done (0.17.0) |
| Export DWF, FBX, gbXML, DGN | Edit | Low | S | Done (0.17.0 DWF and FBX; 0.30.0 staged publishing, DGN falls back to a seed file installed with Revit, gbXML tries building elements then rooms / spaces). DGN needs a DGN setup or seed file when none is installed (none on the test PC); gbXML needs a model Revit can build an energy model from |

## Phase 10 - Analytical model and loads (done)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Analytical members and panels: read, with releases and supports | Read | Medium | M | Done (0.21.0; 0.30.0 supports with their direction states; tested on 2024 and 2027 with members, panels, releases and supports made from nothing) |
| Load cases, combinations and loads: read | Read | Medium | M | Done (tested 0.30.0 on 2024 and 2027) |
| Place loads and load cases from given values (no load derivation) | Edit | Low | L | Done (0.22.0: load cases, combinations, hosted point / line / area loads; analytical members and panels; 0.30.0: end releases, point / line / area supports; 0.22.0 checks passed on Revit 2027) |

## Phase 11 - Architectural and site modelling (done in 0.33.0; the architecture rows were done in phase 17)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Pile caps and piles from a layout | Edit | Medium | S | Done (0.33.0 pile_cap_create) |
| Roofs and ceilings | Edit | Low | M | Done in phase 17 (0.31.0) |
| Slab edges and wall sweeps | Edit | Low | M | Done in phase 17 (0.31.0) |
| Stairs, railings, ramps | Edit | Low | L | Done in phase 17 (0.31.0; ramps not possible) |
| Curtain walls and grids | Edit | Low | L | Done in phase 17 (0.31.0) |
| Rooms, areas, spaces: read, create | Read + Edit | Low | M | Done (0.21.0 read; 0.22.0 rooms and spaces at points or every region, separation lines; 0.31.0 area plans, boundaries and areas) |
| Topography and site (toposolid) | Edit | Low | M | Done in phase 17 (0.31.0) |
| Imported or free-form geometry (DirectShape): clash markers from link_clashes / find_overlaps, boxes, meshes | Edit | Medium | M | Done (0.33.0 marker_create) |
| Column attachment to beams / floors (ColumnAttachment) | Edit | Medium | S | Done (0.33.0 column_attach) |
| Wall attach top / base to floors or roofs | Edit | Medium | S | Done (0.33.0 wall_attach, Revit 2027 only: no API in 2024) |
| Section dimensions per framing / column type (StructuralSectionUtils) | Read | Medium | S | Done (0.33.0 section_properties) |
| Trusses | Edit | Low | M | Done (0.33.0 truss_create) |

## Phase 12 - Worksharing (done)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Synchronise with central (comment, relinquish options); reload latest | Edit | Medium | M | Done (0.23.1, tested on a cloud model) |
| Relinquish all or chosen elements; check out elements before an edit | Edit | Medium | S | Done (0.23.1; relinquish by kind, not by element) |
| Separate confirmation for every sync: no dry run exists, so it never runs inside an edit batch | Edit | Medium | S | Done (own actions; sync and relinquish need confirm: true) |

## Phase 13 - MEP (done; its last rows were finished in phase 18)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Read MEP systems, connectors, sizes, flow direction | Read | Medium | M | Done (0.21.0 mep_systems; 0.27.0 mep_connectors with flow direction) |
| MEP quantities: duct, pipe, tray, conduit lengths by size; fittings and equipment counts | Read | Medium | M | Done (0.21.0, mep_quantities) |
| MEP crossings through beams, walls and slabs, feeding opening_create (sleeves, openings) | Read + Edit | Medium | M | Done (0.21.0 mep_crossings; 0.22.0 crossing_opening; 0.29.0 sleeve_place; 0.30.1 opening families: wall-hosted, or face-based on the wall face, cutting the wall; tested with a face-based Wall Opening family) |
| Ducts, pipes, cable trays, conduits between points with given types and sizes | Edit | Low | L | Done (0.22.0 straight runs; 0.25.0 to 0.29.0 mep_route with fittings) |
| Place MEP equipment and fixtures and connect them to systems | Edit | Low | M | Done in phase 18 (0.27.0 / 0.29.0) |
| Create systems and assign elements | Edit | Low | L | Done in phase 18 (0.25.0 mep_system_create / add / remove) |

## Phase 14 - Steel connections (0.41.0 built; create / edit tested as dry runs on Task 02, Revit 2024)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Read steel connections: type, members joined, plates, bolts | Read | Low | S | Built (0.21.0: type, members, approval; tested on Task 02, 80 connections; plates / bolts not yet) |
| Place connections of a type the engineer chooses between given members | Edit | Low | L | Built 0.41.0 (steel_connection_create / _edit; types and approvals listed by steel_connections); dry runs on Task 02 (Revit 2024) as expected; 0.41.1 suggests the closest type names |
| Steel plates, bolts, cuts and welds (Steel namespace) from given values | Edit | Low | L | Not built: needs the Advance Steel libraries (not in the Revit API references); connection types carry them |

## Phase 15 - Model QA and query depth (done)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Ray casting: what is above / below / beside a point or element, clearances (ReferenceIntersector) | Read | P1 | M | Done (0.21.0: ray_cast, clearances; tested on the KTR15 federated model) |
| Parts: create from layers, divide (pour breaks, construction joints), merge | Edit | P2 | M | Done 0.30 (parts_create, parts_divide by lines on a level or by grids / levels / reference planes, parts_merge) |
| More model_health checks from Revit's PerformanceAdviser rules | Read | P2 | S | Done 0.30 (performance_adviser: Revit's rules and their findings with elements) |
| Linear / radial arrays; alignment locks; reference planes | Edit | P3 | S | Done 0.30 (array_create grouped or plain; align_lock to a grid or reference plane; reference_plane_create) |
| Interactive picking (the user clicks elements or points while Claude waits) | Read | P3 | M | Done 0.30 (pick: element, elements or point; Esc cancels) |
| Change watching (dynamic model updaters) and preview graphics before an edit (DirectContext3D) | Read | P3 | L | Done 0.30 (watch_start / watch_changes / watch_stop; preview_show / preview_clear) |

## Phase 16 - Documents and batch automation (done)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Open (detached, read-only), close, new from template; reads over a folder of models without saving | Read + Edit | P1 | M | Done (0.24.1: list_documents, model_files, model_open / close / new, batch_read; reads by document_id of any open model) |
| Schedule depth: calculated fields, key schedules, cell styles, split schedules | Edit | P2 | M | Done 0.30 (schedule_key_create / schedule_key_assign; schedule_set style, split, unsplit). Calculated fields (formula or percentage): Not possible, Revit's API cannot make them (refused with the reason) |
| Family type parameters and formulas in loaded families (no geometry) | Edit | P3 | M | Done 0.30 (family_parameters: add, rename, types, formulas, values, remove; loaded back with the family's values) |
| Colour fill schemes; arc-length and ordinate dimensions; sheet collections and STEP export (2027) | Edit | P3 | M | Done 0.30 (color_fill_scheme_set with legend; ordinate dimensions through a dimension 'type'; sheet_collection_set and export_step on 2027). Arc-length dimensions: Not possible in projects (the API makes them in families only) |
| Autodesk (ACC) parameters service | Edit | P3 | M | Closed 0.30 (acc_parameter_add by the service's parameter id; refusals tested; closed without a live add: no ACC parameter is available to test with) |

## Phase 17 - Architecture (done in 0.31.0; for the architecture department; took over the rest of phase 11)

Values (sizes, ratings, finishes, heights) come from the architect; nothing is designed or code-checked.

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Doors and windows hosted in walls at given positions (type, sill / head height, flip) | Edit | P1 | M | Done 0.31 (door_window_place: by distance along the wall, by point, or by point alone on a level; sill / head, flips, mark; rooms either side reported) |
| Wall layers, finishes and wall types from given layers | Edit | P1 | M | Done 0.31 (layered_type_create for walls, floors, roofs, ceilings: function, material, thickness, core; read type_layers) |
| Room data: finishes, occupancy, names / numbers from Excel; room-data and finish sheets to Excel | Read + Edit | P1 | M | Done 0.31 (room_finishes: finishes and floor / ceiling / gross and net wall areas measured from each room, its doors and windows; room_report workbook; data from Excel by params_to_excel / params_from_excel) |
| Door, window, room and finish schedules | Edit | P1 | S | Done 0.31 (schedule_create presets doors, windows, rooms, room_finishes, sorted by mark / number) |
| Architectural QA: untagged / unplaced / not enclosed rooms, door and window marks, naming | Read | P1 | S | Done 0.31 (arch_qa; room / area / space tags in tag_elements; naming by check_names) |
| Area plans and area schemes (gross, rentable), colour fill schemes | Edit | P2 | M | Done 0.31 (area_plan_create in an existing scheme, area_boundary from lines or the walls' outside / inside / own faces / centre, area_create; colour fill by color_fill_scheme_set). Creating a new area scheme: not possible (no API) |
| Ceilings and roofs (footprint, slope from given values) | Edit | P2 | M | Done 0.31 (ceiling_create at a height, holes, slope arrow; roof_create footprint with a slope per edge, overhang, base offset) |
| Curtain walls: grids, mullions, panels | Edit | P2 | L | Done 0.31 (curtain_grid_set: vertical / horizontal grid lines, mullions on them, panel types at points; curtain walls by wall_create with a curtain type) |
| Stairs, railings, ramps from given risers / treads / widths | Edit | P3 | L | Done 0.31 for stairs and railings (stairs_create: risers, tread, width, runs, landings, railing type; railing_create along a path or on stairs). Ramps: not possible (no API to create them; railings on existing ramps work) |
| Slab edges, wall sweeps and reveals; toposolid and site | Edit | P3 | M | Done 0.31 (slab_edge_create on a floor's top edges, wall_sweep_create sweeps / reveals, toposolid_create from survey points) |

## Phase 18 - MEP and HVAC (done: 0.25.4, 0.26.3, 0.27.0, 0.28.0 and 0.29.0; for the MEP department; takes over the rest of phase 13)

Revit's own calculated values (flow, velocity, pressure drop) are read and reported; design values (airflow per space,
equipment capacity, sizes, flow rates, lighting levels, circuit loads) come from the engineer. Nothing is sized here.

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| **HVAC:** connected duct runs with fittings (elbows, tees, transitions) from the routing preferences of the duct type | Edit | P1 | L | Done 0.25 (mep_route; mep_connect for branches: tap or tee) |
| **HVAC:** air terminals (supply, return, exhaust) placed in ceilings / spaces with the given airflow, connected to a duct | Edit | P1 | M | Done 0.26 (air_terminal_place: flows, connected to a main) |
| **HVAC:** mechanical equipment (AHU, FCU, VRF indoor / outdoor units, fans) placed from given families and connected | Edit | P1 | M | Done 0.27 (family_place; mep_route from an equipment connector, to_main; mep_connect classification) |
| **HVAC:** duct systems (supply / return / exhaust) and hydronic piping systems (chilled / hot water, condensate): create, assign | Edit | P1 | M | Done 0.25 / 0.26 (mep_system_create; mep_system_add / remove) |
| **HVAC:** spaces and HVAC zones with the engineer's design airflow; read space airflow vs. sum of its terminals | Read + Edit | P1 | M | Done 0.26 (spaces_from_rooms, space_airflow_set, hvac_zone_create; read: air_terminals); 0.30 hvac_zone_create on Revit 2027 makes system zones |
| **HVAC:** read Revit's computed flow, velocity and pressure drop per duct / pipe and per system; flag values over limits the engineer gives | Read | P1 | M | Done 0.25 (mep_flow) |
| **HVAC:** duct accessories (dampers, fire dampers at fire-rated walls / slabs found by crossings), insulation and lining | Read + Edit | P2 | M | Done 0.28 (mep_accessory_place at points or crossings, host or link; mep_insulation_add / remove; read mep_insulation). Pipe accessories (valves) too |
| **HVAC:** air terminal, equipment, duct and pipe schedules; quantities to Excel | Read + Edit | P1 | S | Done 0.27 / 0.29 (schedule_create on MEP categories; mep_quantities with duct surface area; mep_report workbook) |
| Plumbing and fire fighting: fixtures, sprinklers at given points, connected pipe runs with fittings, systems | Edit | P2 | L | Done 0.29 (mep_fixture_place: level, ceiling / floor plane, wall face; connected to a main; mep_route slope; systems with mep_system_create) |
| Electrical: read panels, circuits and connected loads; place devices and circuit them from a given list | Read + Edit | P2 | L | Done 0.29 (electrical_circuits; mep_fixture_place on walls / ceilings, host or link; electrical_circuit_create / edit; electrical_panel_set) |
| Cable trays and conduits with fittings | Edit | P3 | M | Done 0.29 (mep_route elbows; tees with to_main / mep_connect; routes from tray / conduit connectors) |
| MEP QA: open ends, disconnected elements, elements not in a system, terminals outside spaces | Read | P1 | M | Open ends and unsystemed connectors done 0.25 (mep_connectivity); terminals outside spaces via air_terminals |
| Sleeves (sleeve families) at crossings found by mep_crossings, beside the existing crossing_opening | Edit | P1 | S | Done 0.29 (sleeve_place, host or link, measured lengths plus clearance) |
| Connectors and flow direction read (the rest of phase 13's first row) | Read | P2 | S | Done 0.27 (mep_connectors) |

## Phase 19 - Rebar shop drawings (done in 0.34.0)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Bending details (RebarBendingDetail; Revit 2024 and 2027) | Edit | High | M | Done (0.34.0) |
| Rebar by shape name (Rebar.CreateFromRebarShape) | Edit | High | S | Done (0.34.0) |
| Split a bar (Rebar.SplitRebar) | Edit | Medium | S | Done (0.34.0, Revit 2027 only: no API in 2024) |
| Area / path reinforcement systems to single bars (ConvertRebarInSystemToRebars) | Edit | Medium | S | Done (0.34.0) |
| Tag by example (Revit 2027), tag leader / elbow editing | Edit | Medium | S | Done (0.34.0: tag_by_example 2027 only, tag_edit) |

## Phase 20 - Deliverables and ISO 19650 information (done: 0.35.0, leftovers in 0.38.0)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Drawing registers: sheet list, view list, revision schedule, note block, keynote legend | Edit | High | S | Done (0.35.0; revision schedule only in a title block family) |
| Placeholder sheets; revision numbering sequences | Edit | Medium | S | Done (0.35.0) |
| Keynote file and classification file reload | Edit | Medium | S | Done (0.35.0) |
| IFC category / parameter mapping templates (Revit 2027) | Edit | Medium | M | Done (0.35.0) |
| Acquire / publish shared coordinates, set project position (own confirmation each: moves every link) | Edit | Medium | M | Done (0.35.0; 0.38.0 acquire and publish tested live on a linked model, both years) |
| Arc length (2027) and ordinate dimensions | Edit | Low | S | Done (0.38.0 dimension_arc_length on 2027; string_type continuous / baseline / ordinate on dimension_elements and dimension_rotated) |

## Phase 21 - Navisworks coordination models, Revit 2027 (0.41.0 built; linking a real NWC to run)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Link NWC / NWD from a path or ACC, reload, colour / transparency overrides | Edit | Medium | M | Built 0.41.0 for local paths (coordination_model_link / _manage / _override, coordination_models read); ACC links not yet; live test pending |
| Extended properties read | Read | Low | M | Not built: needs a reference picked inside the model |

## Phase 22 - Family creation and editing (done: 0.36.0 parametric solids, 0.37.0 sweeps, visibility, nested, hosted templates, size tables)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Open a family, edit type parameters and formulas, reload into the project | Edit | Medium | M | Done (family_parameters, phase 16) |
| Size tables | Edit | Low | M | Done (0.37.0 family_create size_tables: CSV imported, rows / columns reported) |
| New parametric families from a spec: the office template, reference planes, parameters and types, labelled and locked dimensions, solids and voids (extrusion, blend, revolve), materials, subcategories | Edit | High | L | Done (0.36.0 family_create; blend run live in 0.37.0) |
| Sweeps, visibility parameters, nested families, hosted (face / wall) templates | Edit | Medium | M | Done (0.37.0: sweep along a sketched path, visible bound to a yes / no parameter, nested .rfa or project families with linked parameters, wall- and face-based templates with host openings; family_place with host / side). Revit's API cannot make a family void cut the template's host wall: openings are used instead |
| Flex test before loading: every type applied, labelled dimensions checked against the values, failures reported | Read | High | M | Done (0.36.0) |
| First families: embed plates, sleeves, precast units, pile caps, simple profiles | Edit | High | M | Done for embed plate and sleeve (tests); others from specs as needed |

Sizes, shapes and parameters come from the engineer's spec; the family follows the office template, naming and
subcategories. Nothing is designed.

## Phase 23 - Architecture and MEP extras (MEP 0.39.0, electrical 0.40.0; architecture 0.41.0, tested)

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| Path of travel (egress) checks | Read + Edit | Low | M | Built 0.41.0 (path_of_travel_create, paths_of_travel) |
| Panel schedules; flex duct / pipe; placeholder conversion | Edit | Low | M | Done (0.39.0 panel_schedule_create, mep_flex_create, mep_placeholder_create / _convert) |
| Electrical (from the Task 03 review): wires, panel schedule contents and slots, load classifications, demand factors, circuit paths, feed tree, per-phase loads, electrical settings | Read + Edit | Medium | M | Done (0.40.0). Not possible: switch systems (no API); calculated schedule fields (no API) |
| Building pads, property lines, sub-regions; stacked walls; fascia, gutter, extrusion roofs; curtain systems | Edit | Low | M | Built 0.41.0 (property lines 2027 only; stacked walls from existing stacked types: the API cannot edit their layout) |
| Sketch edits in place (SketchEditScope); scope box assign; analysis results display; patterns | Edit | Low | M | Built 0.41.0 (sketch_edit, scope_box_assign, fill_pattern_create); analysis results display not built. Scope boxes cannot be created (no API) |

Next: steel connections on a steel model; link a real NWC / NWD. Not possible via the API: calculated schedule
fields (added to the list below).

## Phase 24 - API gap report build (0.46.0 to 0.52.0; Mohamed 2026-12-13: G1 to G10, G25 to G35, G46)

From the [Revit API vs Revit MCP gap report](https://claude.ai/artifact/T2hRC6Z6H4Wd8TgkAvTnZx) (13 Dec 2026). One
version per row; each gets a handoff file and a live test in a scratch project.

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| 0.46.0 Coordination views (G1 to G6): 3D section box, camera, lock, zoom; temporary isolate / hide; workset and link visibility per view; default workset visibility; analysis results display (AVF); site location; outline zoom; in-canvas markers | Read + Edit | High | M | Done 0.46.0, tested 2024 and 2027 (view_3d_set, view_3d_info, view_temporary, view_visibility_set, view_visibility_info, workset_default_visibility_set, analysis_display, analysis_display_clear, site_location_set, canvas_markers, show_elements outline). Not possible: 2027 ShowElementsWithOutline and EPSG / geolocation reads (internal in the API) |
| 0.47.0 Rebar bar, hook and cover types and shapes (G7); units, object styles, line patterns, phase filters, selection sets (G29 to G31) | Edit | High | M | Built and live tested 0.47.0 (rebar_standards_create, rebar_cover_set, units_set, object_style_set, line_pattern_create, phase_filter_create, selection_set_create; filter_apply takes selection sets) |
| 0.48.0 Rebar constraints, analytical links and openings, load usages, steel cope (G8 to G10) | Edit | Medium | M | Built and live tested 0.48.0 (rebar_constraint_set, rebar_constraints, analytical_link_create, analytical_link_type_set, analytical_opening_create, analytical_links, load_usage_create, load_nature_create, steel_coping_set; combinations take usages) |
| 0.49.0 Sheet sets, print and export setups, images, viewport anchors, draw order and alignment, 2027 tag leaders (G25 to G28) | Edit | Medium | M | Built and live tested 0.49.0 (Revit 2024 32/32, Revit 2027 36/36; sheet_set_create, export_setup_create, print_setting_create, print, image_place, draw_order, viewport_align and annotation_align on 2027, tag_edit leader_start / reset_to_reference on 2027, output_setups; export_pdf / export_dwg take a setup) |
| 0.50.0 Provenance stamp (extensible storage, G32: taken out of "out of scope" by Mohamed's request); 2027 embodied carbon and shared parameter file (G33) | Edit | Medium | M | Built and live tested 0.50.0 (Revit 2024 16/16, Revit 2027 25/25; provenance stamp by a model updater inside each MCP edit, provenance read; material_carbon_set assigns / creates / removes carbon assets (Revit 2027 API cannot set the coefficient: entered in Revit), shared_parameter_file_write, material_carbon, extended_properties on 2027; extended properties links are made in the Revit UI) |
| 0.51.0 Adaptive components; DirectShape types and imports (G34, G35) | Edit | Low | M | Built and live tested 0.51.0 (Revit 2024 26/26, Revit 2027 26/26; adaptive_family_create, adaptive_place, directshape_create from mesh or SAT / STEP / STL / OBJ / 3DM / SKP, types placed at points, engineer-given scale) |
| 0.52.0 Three-tool MCP surface: revit_read (readOnlyHint), revit_session, revit_edit (G46) | Server | Medium | M | Built and live tested 0.52.0 (Revit 2024 18/18, Revit 2027 18/18; REVIT_MCP_TOOLS=three, the default for Claude Desktop; each tool refuses the others' actions) |

## Phase 25 - API gap report build 2 (0.53.0 to 0.60.0; Mohamed 2026-12-14: G16 to G24, then stairs editing and electrical drafting)

From the [Revit API vs Revit MCP gap report](https://claude.ai/artifact/T2hRC6Z6H4Wd8TgkAvTnZx). One version per row; each gets a
handoff file and a live test in a scratch project.

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| 0.53.0 Cable types (2027) and circuit naming schemes (G16, G17) | Read + Edit | Medium | M | Built and live tested 0.53.0 (Revit 2024 17/17, Revit 2027 28/28; cable_standards, cable_standards_create, circuit_cable_set on 2027; circuit_naming_schemes, circuit_naming_scheme_set) |
| 0.54.0 Electrical analytical model: nodes, area-based loads (G18) | Read + Edit | Medium | M | Built and live tested 0.54.0 (Revit 2024 25/25, Revit 2027 29/29; power_distribution, power_node_create, power_node_connect, area_load_type_create, area_load_boundary_create, area_load_create; voltage-type unit fix) |
| 0.55.0 Lighting (G19); area and volume settings, room recenter (G24) | Read + Edit | Medium | M | Built and live tested 0.55.0 (Revit 2024 29/29; Revit 2027 13/13 settings part and 17/17 lighting part (lighting from the run before the last area / volume change, code unchanged); lighting, light_group_set, light_view_set, light_type_set, area_volume_settings, area_volume_settings_set, spatial_recenter on 2027) |
| 0.56.0 Railings, multistorey stairs, stairs paths (G20) | Read + Edit | Medium | M | Built and live tested 0.56.0 (Revit 2024 23/23, Revit 2027 23/23; stairs_railings, multistory_stairs_create / _set, stairs_path_create, stairs_path_type_set, railing_type_set, rail_type_set, railing_set) |
| 0.57.0 Curtain panels and mullions (G21); wall wrapping, layer priority, face walls (G22) | Read + Edit | Medium | M | Built and live tested 0.57.0 (Revit 2024 17/17, Revit 2027 17/17; curtain_layout, wall_layers, curtain_panel_set, mullion_set, wall_layers_set (priority on 2027), face_wall_create) |
| 0.58.0 Site and topography (G23) | Read + Edit | Low | M | Built and live tested 0.58.0 (Revit 2024 19/19, Revit 2027 23/23; site_topography, toposolid_contours_set, toposolid_split, toposolid_simplify, toposolid_from_surface, toposolid_excavate and toposolid_settings_set on 2027, topography_link_reload. Not possible: creating a topography link (API)) |
| 0.59.0 Stairs editing (follow-up to G20, Mohamed 2026-12-14) | Read + Edit | Medium | M | Built and live tested 0.59.0 (Revit 2024 28/28, Revit 2027 28/28; stairs_detail, stairs_set, stairs_type_set, stairs_run_type_set, stairs_landing_type_set. Not possible: construction method, run type total depth, calculator on / off flag (API)) |
| 0.60.0 Home runs, tick marks, run size changes (electrical follow-up, Mohamed 2026-12-14) | Edit | Medium | S | Built and live tested 0.60.0 (Revit 2024 21/21, Revit 2027 21/21; wire_create home_run, wire_set, electrical_wires homeRun / tickMarks, mep_route size_changes) |

## Phase 26 - API gap report build 3 (0.61.0 to 0.67.0; Mohamed 2026-12-18: G11 to G15, G38, G40, G44, G45, G48, complete G23 and G27)

All seven versions were live tested together with tests/live_v067.py on Revit 2024 and 2027 (scratch project plus a
Task 03 copy closed without saving).

| Feature | Read / edit | Priority | Effort | Status |
|---|---|---|---|---|
| 0.61.0 Routing preferences and MEP size tables, pipe segments, fluids (G11, G12) | Read + Edit | Medium | M | Built and live tested (0.67.0 run: Revit 2024 79/79, Revit 2027 79/79) (routing_preferences, mep_settings, routing_preference_set, mep_sizes_set, pipe_segment_create, fluid_set) |
| 0.62.0 Sizing calculator (2027) and MEP analytical network and systems (G13, G14) | Read + Edit | Medium | M | Built and live tested (0.67.0 run: Revit 2024 79/79, Revit 2027 79/79) (mep_size_calc 2027, mep_network, mep_analytical_systems, analytical_system_create, zone_equipment_create, systems_analysis_report, hvac_loads_report 2027) |
| 0.63.0 Fabrication (G15) | Read + Edit | Low | M | Built; live tested reads and refusals only (no fabrication configuration installed on the test PC) |
| 0.64.0 Workshare administration and local files (G38); OBJ, STL, SAT, DWFx, DXF export (G40) | Edit | Medium | M | Built and live tested (0.67.0 run: Revit 2024 79/79, Revit 2027 79/79) (worksharing_enable, workset_rename, workset_delete, local_create; export_obj / _stl / _sat / _dwfx / _dxf). USD export is not in the 2027.4 API |
| 0.65.0 Survey surface import (G23 completed) | Edit | Low | S | Built and live tested (0.67.0 run: Revit 2024 79/79, Revit 2027 79/79) (toposolid_import LandXML / points, shared or internal coordinates). Creating a topography link is not possible: the API is internal |
| 0.66.0 Quality gates on sync / save (G44); MCP Activity pane and 2027 context menu (G45) | Edit + UI | Medium | M | Built and live tested (0.67.0 run: Revit 2024 79/79, Revit 2027 79/79) (guard_set, guard_status, save blocked by the gate). Toasts not possible: the 2027 toast API is internal |
| 0.67.0 MCP resources and prompts (G48); viewport_align / annotation_align on 2024, schedule alignment (G27 completed) | Server + Edit | Medium | S | Built and live tested (0.67.0 run: Revit 2024 79/79, Revit 2027 79/79). The schedule anchor property is internal, so schedules align by their box |

## Out of scope

| Feature | Status |
|---|---|
| Any design: code-calculated anchorage or laps, MEP sizing and calculations, connection design | Out of scope |
| Point clouds, extensible storage, fabrication parts | Out of scope |
| Move elements into a design option; non-shared project parameters | Not possible (no API) |
| Create spot slopes; radial dimensions in Revit 2024 | Not possible (no API) |
| Create ramps; create area schemes | Not possible (no API) |
| Calculated (formula) schedule fields | Not possible (no API) |

## Open checks

- export_dgn with a DGN setup or seed file (none is installed on the test PC); export_gbxml is tested on a model with
  floors and a roof (live_v030b), not on any model.
