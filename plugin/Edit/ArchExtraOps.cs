using Autodesk.Revit.DB.Analysis;
using Autodesk.Revit.DB.Architecture;

namespace RevitMcpBridge;

/// <summary>Roadmap phase 23 (architecture part): building pads, property lines (2027), toposolid sub-divisions, fascias and
/// gutters, extrusion roofs, curtain systems on faces, sketch edits of existing elements, scope box assignment, paths of
/// travel and fill patterns. Geometry and types are the user's; nothing is designed here.</summary>
internal static class ArchExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["building_pad_create"] = BuildingPadCreate;
        ops["property_line_create"] = PropertyLineCreate;
        ops["toposolid_subdivision_create"] = ToposolidSubdivision;
        ops["roof_edge_create"] = RoofEdgeCreate;
        ops["roof_extrusion_create"] = RoofExtrusionCreate;
        ops["curtain_system_create"] = CurtainSystemCreate;
        ops["sketch_edit"] = SketchEdit;
        ops["scope_box_assign"] = ScopeBoxAssign;
        ops["path_of_travel_create"] = PathOfTravelCreate;
        ops["fill_pattern_create"] = FillPatternCreate;
    }

    private static List<CurveLoop> Loops(Obj p, string name, double z)
    {
        var raw = NeedArr(p, name, 100);
        // one loop ([[x, y], ...]) or several ([[[x, y], ...], ...])
        bool many = raw.Count > 0 && raw[0] is List<object> first && first.Count > 0 && first[0] is List<object> inner && inner.Count > 0 && inner[0] is List<object>;
        return many ? raw.Select((l, i) => EditContext.Loop(l, $"{name} loop {i + 1}", z)).ToList() : new List<CurveLoop> { EditContext.Loop(raw, name, z) };
    }

    // ------------------------------------------------------------------ site

    private static object BuildingPadCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var level = Find.NeedLevel(doc, p);
        var type = ArchBuildOps.TypeOrFirst<BuildingPadType>(doc, p, "type", "building pad");
        var loops = Loops(p, "boundary", level.Elevation);
        var pad = BuildingPad.Create(doc, type.Id, level.Id, loops);
        if (Has(p, "offset")) pad.get_Parameter(BuiltInParameter.BUILDINGPAD_HEIGHTABOVELEVEL_PARAM)?.Set(U.Len(p, "offset", 0));
        return new { id = pad.Id.Value, type = type.Name, level = level.Name, loops = loops.Count,
                     note = "Building pads cut topography surfaces; a toposolid is cut by floors and by toposolid_subdivision_create instead." };
    }

    private static object PropertyLineCreate(EditContext c, Obj p)
    {
#if REVIT2024
        throw new InvalidOperationException("Revit 2024's API cannot create property lines (PropertyLine.Create arrived later). Use Revit 2027, or draw it by hand.");
#else
        var doc = c.Doc;
        var loops = Loops(p, "boundary", 0);
        var pl = PropertyLine.Create(doc, loops);
        if (Str(p, "name") is string n) pl.LookupParameter("Name")?.Set(n);
        double len = loops.Sum(l => l.GetExactLength());
        return new { id = pl.Id.Value, loops = loops.Count, perimeter = U.Out(len) };
#endif
    }

    private static object ToposolidSubdivision(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var topo = c.Editable(Find.Elem(doc, NeedId(p, "toposolid"))) as Toposolid ?? throw new ArgumentException("'toposolid' must be a toposolid id.");
        var loops = Loops(p, "boundary", 0);
        Toposolid sub;
#if REVIT2024
        if (Has(p, "type")) throw new ArgumentException("Revit 2024 makes a sub-division with the toposolid's own type; change its type afterwards with set_type.");
        sub = topo.CreateSubDivision(doc, loops);
#else
        sub = Has(p, "type") ? topo.CreateSubDivision(doc, ArchBuildOps.TypeOrFirst<ToposolidType>(doc, p, "type", "toposolid").Id, loops) : topo.CreateSubDivision(doc, loops);
#endif
        return new { id = sub.Id.Value, host = topo.Id.Value, type = doc.GetElement(sub.GetTypeId())?.Name, subdivisions = topo.GetSubDivisionIds().Count };
    }

    // ------------------------------------------------------------------ roofs

    /// <summary>Fascias or gutters along a roof's eave edges (all, or those nearest the points given).</summary>
    private static object RoofEdgeCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var roof = Find.Elem(doc, NeedId(p, "roof")) as RoofBase ?? throw new ArgumentException("'roof' must be a roof id.");
        string kind = Choice(p, "kind", null, "fascia", "gutter");
        var edges = new List<Edge>();
        foreach (var o in roof.get_Geometry(new Options { ComputeReferences = true }))
            if (o is Solid s && s.Volume > 1e-9)
                foreach (Edge e in s.Edges)
                {
                    if (e.Reference == null || !(e.AsCurve() is Line l)) continue;
                    if (Math.Abs(l.Direction.Z) > 1e-3) continue;
                    // an edge of a sloped or flat top face (the outer upper edges where a fascia or gutter attaches)
                    var f0 = e.GetFace(0); var f1 = e.GetFace(1);
                    bool top(Face f) => f is PlanarFace pf && pf.FaceNormal.Z > 0.05;
                    if (top(f0) || top(f1)) edges.Add(e);
                }
        if (edges.Count == 0) throw new ArgumentException($"Roof {roof.Id.Value} has no horizontal top edges.");
        List<Edge> chosen;
        if (Has(p, "near"))
            chosen = U.PtList(p, "near", 1, 200).Select(pt => edges.OrderBy(e => e.AsCurve().Distance(pt)).First()).Distinct().ToList();
        else
        {
            // eaves: the lowest horizontal top edges
            double zmin = edges.Min(e => e.AsCurve().GetEndPoint(0).Z);
            chosen = edges.Where(e => Math.Abs(e.AsCurve().GetEndPoint(0).Z - zmin) < U.Mm(5)).ToList();
        }
        var refs = new ReferenceArray();
        foreach (var e in chosen) refs.Append(e.Reference);
        Element made;
        string typeName;
        if (kind == "fascia") { var t = ArchBuildOps.TypeOrFirst<FasciaType>(doc, p, "type", "fascia"); typeName = t.Name; made = doc.Create.NewFascia(t, refs); }
        else { var t = ArchBuildOps.TypeOrFirst<GutterType>(doc, p, "type", "gutter"); typeName = t.Name; made = doc.Create.NewGutter(t, refs); }
        return new { id = made.Id.Value, kind, type = typeName, roof = roof.Id.Value, edges = chosen.Count, length = U.Out(chosen.Sum(e => e.ApproximateLength)) };
    }

    /// <summary>An extrusion roof: a profile drawn in a vertical plane (along x or along y at an offset), extruded between two depths.</summary>
    private static object RoofExtrusionCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var level = Find.NeedLevel(doc, p);
        var type = ArchBuildOps.TypeOrFirst<RoofType>(doc, p, "type", "roof");
        string along = Choice(p, "plane", null, "x", "y");
        double at = U.Len(p, "at", 0);
        // profile points are [u, z]: u along the plane's direction, z above the level
        var raw = U.PtList(p, "profile", 2, 200);
        Func<XYZ, XYZ> map = along == "x" ? (q => new XYZ(q.X, at, level.Elevation + q.Y)) : (q => new XYZ(at, q.X, level.Elevation + q.Y));
        var pts = raw.Select(map).ToList();
        var profile = new CurveArray();
        for (int i = 1; i < pts.Count; i++) profile.Append(U.Segment(pts[i - 1], pts[i], $"profile segment {i}"));
        var view = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(v => !v.IsTemplate)
                   ?? throw new InvalidOperationException("The model has no plan view to host the roof's reference plane.");
        XYZ a = along == "x" ? new XYZ(0, at, level.Elevation) : new XYZ(at, 0, level.Elevation);
        XYZ b = along == "x" ? new XYZ(1, at, level.Elevation) : new XYZ(at, 1, level.Elevation);
        var rp = doc.Create.NewReferencePlane(a, b, XYZ.BasisZ, view);
        if (Str(p, "plane_name") is string pn) rp.Name = pn;
        double start = U.Len(p, "start", 0), end = U.Len(p, "end", 0);
        if (Math.Abs(end - start) < U.Mm(10)) throw new ArgumentException("'start' and 'end' (the extrusion depths) must differ.");
        var roof = doc.Create.NewExtrusionRoof(profile, rp, level, type, start, end);
        return new { id = roof.Id.Value, type = type.Name, level = level.Name, referencePlane = rp.Id.Value, segments = profile.Size,
                     depth = U.Out(Math.Abs(end - start)), note = "Depths are measured along the reference plane's normal (y for plane x, x for plane y)." };
    }

    // ------------------------------------------------------------------ curtain systems

    private static object CurtainSystemCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var host = Find.Elem(doc, NeedId(p, "element"));
        var type = ArchBuildOps.TypeOrFirst<CurtainSystemType>(doc, p, "type", "curtain system");
        string which = Choice(p, "faces", "vertical", "vertical", "all", "top", "sloped");
        var refs = new ReferenceArray();
        int n = 0;
        foreach (var o in host.get_Geometry(new Options { ComputeReferences = true }))
        {
            IEnumerable<Solid> solids = o is Solid s ? new[] { s } : o is GeometryInstance gi ? gi.GetInstanceGeometry().OfType<Solid>() : Enumerable.Empty<Solid>();
            foreach (var sd in solids.Where(x => x.Volume > 1e-9))
                foreach (Face f in sd.Faces)
                {
                    if (f.Reference == null) continue;
                    var nz = f.ComputeNormal(new UV(0.5, 0.5)).Z;
                    bool ok = which == "all" || (which == "vertical" && Math.Abs(nz) < 0.05) || (which == "top" && nz > 0.95) || (which == "sloped" && nz > 0.05 && nz < 0.95);
                    if (ok) { refs.Append(f.Reference); n++; }
                }
        }
        if (n == 0) throw new ArgumentException($"Element {host.Id.Value} has no {which} faces with references (use a mass or generic model).");
        var ids = doc.Create.NewCurtainSystem2(refs, type);
        return new { type = type.Name, host = host.Id.Value, faces = n, created = ids.Count, ids = ids.Select(i => i.Value).ToList() };
    }

    // ------------------------------------------------------------------ sketch edits

    /// <summary>Replace the sketch of a floor, roof, ceiling, opening or other sketch-based element with new loops. Runs
    /// after the batch commits (Revit's sketch edit mode needs its own transactions).</summary>
    private static object SketchEdit(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var el = c.Editable(Find.Elem(doc, NeedId(p, "element")));
        ElementId sketchId = el is Floor f ? f.SketchId : el is Ceiling ce ? ce.SketchId : ElementId.InvalidElementId;
        if (sketchId == ElementId.InvalidElementId)
        {
            var dep = el.GetDependentElements(new ElementClassFilter(typeof(Sketch)));
            if (dep.Count > 0) sketchId = dep[0];
        }
        if (sketchId == ElementId.InvalidElementId) throw new ArgumentException($"Element {el.Id.Value} ({el.Category?.Name}) has no sketch.");
        var sketch = doc.GetElement(sketchId) as Sketch ?? throw new ArgumentException("The element's sketch was not found.");
        double z = sketch.SketchPlane.GetPlane().Origin.Z;
        var loops = Loops(p, "boundary", z);
        var result = new Obj { ["element"] = el.Id.Value, ["category"] = el.Category?.Name, ["loops"] = loops.Count,
                               ["status"] = c.DryRun ? "dry run: nothing changed" : "queued: the sketch is replaced after the commit" };
        if (c.DryRun) return result;
        c.Defer(() =>
        {
            var fc = new FailureCollector();
            using var scope = new SketchEditScope(doc, "Claude MCP: sketch edit");
            scope.Start(sketchId);
            using (var t = new Transaction(doc, "Claude MCP: new sketch"))
            {
                t.Start();
                var sk = (Sketch)doc.GetElement(sketchId);
                var old = sk.GetAllElements().Where(id => doc.GetElement(id) is CurveElement).ToList();
                doc.Delete(old);
                int made = 0;
                foreach (var loop in loops)
                    foreach (var cv in loop) { doc.Create.NewModelCurve(cv, sk.SketchPlane); made++; }
                t.Commit();
                result["removedCurves"] = old.Count; result["newCurves"] = made;
            }
            scope.Commit(fc);
            result["status"] = "sketch replaced";
            if (fc.Warnings.Count > 0) result["revitWarnings"] = fc.Warnings;
        });
        return result;
    }

    // ------------------------------------------------------------------ scope boxes

    private static object ScopeBoxAssign(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string sb = NeedStr(p, "scope_box");
        ElementId box = ElementId.InvalidElementId;
        if (!sb.Equals("none", StringComparison.OrdinalIgnoreCase))
            box = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType()
                      .FirstOrDefault(e => e.Name.Equals(sb, StringComparison.OrdinalIgnoreCase) || e.Id.Value.ToString(CultureInfo.InvariantCulture) == sb)?.Id
                  ?? throw new ArgumentException($"No scope box '{sb}' (list_documentation kind scope_boxes lists them; 'none' clears).");
        var done = new List<object>(); var refused = new List<object>();
        foreach (var spec in Has(p, "views") ? StrList(p, "views", 500) : new List<string>())
        {
            var v = (View)c.Editable(Find.ViewOf(doc, spec));
            var prm = v.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP);
            if (prm == null || prm.IsReadOnly || !prm.Set(box)) refused.Add(new { view = v.Name, reason = prm == null ? "no scope box parameter" : "Revit refused (a view template may control it)" });
            else done.Add(new { view = v.Name });
        }
        foreach (var id in Has(p, "datums") ? Ids(p, "datums") : new List<ElementId>())
        {
            var d = c.Editable(Find.Elem(doc, id));
            if (!(d is DatumPlane)) { refused.Add(new { id = id.Value, reason = "not a grid, level or reference plane" }); continue; }
            var prm = d.get_Parameter(BuiltInParameter.DATUM_VOLUME_OF_INTEREST);
            if (prm == null || prm.IsReadOnly || !prm.Set(box)) refused.Add(new { id = id.Value, reason = "Revit refused" });
            else done.Add(new { datum = d.Name, id = id.Value });
        }
        if (done.Count + refused.Count == 0) throw new ArgumentException("Give 'views' and / or 'datums' (grid, level or reference plane ids).");
        return new { scopeBox = box == ElementId.InvalidElementId ? "none" : sb, assigned = done, refused };
    }

    // ------------------------------------------------------------------ path of travel

    private static object PathOfTravelCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p) as ViewPlan ?? throw new ArgumentException("Paths of travel are made in floor plan views ('view').");
        double z = view.GenLevel?.Elevation ?? 0;
        var runs = ObjList(p, "runs", 200);
        var starts = runs.Select(r => U.NeedPt(r, "start", z)).Select(q => new XYZ(q.X, q.Y, z)).ToList();
        var ends = runs.Select(r => U.NeedPt(r, "end", z)).Select(q => new XYZ(q.X, q.Y, z)).ToList();
        IList<PathOfTravelCalculationStatus> status;
        var paths = PathOfTravel.CreateMultiple(view, starts, ends, out status);
        var rows = new List<object>();
        for (int i = 0; i < runs.Count; i++)
        {
            var pt = i < paths.Count ? paths[i] : null;
            double len = 0;
            if (pt != null) foreach (var cv in pt.GetCurves()) len += cv.Length;
            rows.Add(new { run = i + 1, id = pt?.Id.Value, status = status != null && i < status.Count ? status[i].ToString() : null, length = pt == null ? (double?)null : U.Out(len) });
        }
        return new { view = view.Name, created = paths.Count(x => x != null), paths = rows,
                     note = "Lengths are Revit's shortest route avoiding the view's obstacles; limits for egress are the designer's." };
    }

    // ------------------------------------------------------------------ fill patterns

    private static object FillPatternCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var target = Choice(p, "target", "drafting", "drafting", "model") == "model" ? FillPatternTarget.Model : FillPatternTarget.Drafting;
        if (FillPatternElement.GetFillPatternElementByName(doc, target, name) != null) throw new ArgumentException($"A {target} fill pattern '{name}' already exists.");
        string kind = Choice(p, "kind", "hatch", "hatch", "crosshatch");
        double angle = U.Rad(Dbl(p, "angle") ?? 0);
        double s1 = U.Len(p, "spacing", 0);
        if (s1 <= 0) throw new ArgumentException("'spacing' must be above 0.");
        FillPattern fp = kind == "hatch"
            ? new FillPattern(name, target, FillPatternHostOrientation.ToHost, angle, s1)
            : new FillPattern(name, target, FillPatternHostOrientation.ToHost, angle, s1, Has(p, "spacing2") ? U.Len(p, "spacing2", 0) : s1);
        var el = FillPatternElement.Create(doc, fp);
        return new { id = el.Id.Value, name, target = target.ToString(), kind };
    }
}
