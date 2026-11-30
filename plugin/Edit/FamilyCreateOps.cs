namespace RevitMcpBridge;

/// <summary>
/// Phase 22: new parametric families from the engineer's spec, built the way a modeller builds them: the office template,
/// named reference planes, parameters (with formulas), dimensions between planes labelled with parameters, solids and voids
/// whose faces are aligned and locked to the planes they lie on, types; then every type is flexed and checked before the
/// family is saved and loaded. Runs after the commit (a family document cannot be built while the project has a transaction).
/// </summary>
internal static class FamilyCreateOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["family_create"] = FamilyCreate;
    }

    private sealed class Plane3
    {
        public string Name; public XYZ Normal; public double Offset; public ReferencePlane Rp; public bool Existing;
        public double Pos() => Rp != null ? Rp.GetPlane().Origin.DotProduct(Normal) : Offset;
    }

    private static string TemplatePath(Autodesk.Revit.ApplicationServices.Application app, string spec)
    {
        if (IOPath.IsPathRooted(spec))
        {
            spec = EditContext.FullPath(spec, "template");
            if (!File.Exists(spec)) throw new ArgumentException($"Family template not found: {spec}");
            return spec;
        }
        string name = spec.EndsWith(".rft", StringComparison.OrdinalIgnoreCase) ? spec : spec + ".rft";
        var root = app.FamilyTemplatePath;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) throw new ArgumentException($"Revit's family template folder is not set or missing ({root}); give the template's full path.");
        var hit = Directory.EnumerateFiles(root, name, SearchOption.AllDirectories).FirstOrDefault();
        return hit ?? throw new ArgumentException($"No family template '{name}' under {root}. Give the full path of your office template.");
    }

    private static XYZ AxisNormal(string axis) => axis == "x" ? XYZ.BasisX : axis == "y" ? XYZ.BasisY : XYZ.BasisZ;

    /// <summary>A closed polygon of [a, b] points mapped into 3D by 'map'.</summary>
    private static CurveArray Loop(List<object> pts, Func<double, double, XYZ> map, string what)
    {
        if (pts == null || pts.Count < 3) throw new ArgumentException($"{what}: a profile needs at least 3 points.");
        var p3 = pts.Select((v, i) =>
        {
            if (!(v is List<object> l) || l.Count != 2) throw new ArgumentException($"{what} point {i + 1} must be [a, b].");
            return map(U.In(Number(l[0], what)), U.In(Number(l[1], what)));
        }).ToList();
        var ca = new CurveArray();
        for (int i = 0; i < p3.Count; i++)
        {
            var a = p3[i]; var b = p3[(i + 1) % p3.Count];
            if (a.DistanceTo(b) < U.Mm(0.5)) throw new ArgumentException($"{what}: points {i + 1} and {(i + 1) % p3.Count + 1} coincide.");
            ca.Append(Line.CreateBound(a, b));
        }
        return ca;
    }

    private static object FamilyCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var app = doc.Application;
        string name = NeedStr(p, "name");
        if (name.IndexOfAny(IOPath.GetInvalidFileNameChars()) >= 0) throw new ArgumentException("'name' must be usable as a file name.");
        if (Find.Families(doc).Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) && !Flag(p, "replace", false))
            throw new ArgumentException($"The model already has a family '{name}' (replace: true reloads it over the old one).");
        string template = TemplatePath(app, NeedStr(p, "template"));
        string folder = Has(p, "folder") ? EditContext.FullPath(NeedStr(p, "folder"), "folder") : BridgeInfo.FamilyFolder;
        bool overwrite = Flag(p, "overwrite", false);
        if (!overwrite && File.Exists(IOPath.Combine(folder, name + ".rfa")))
            throw new ArgumentException($"'{name}.rfa' already exists in {folder}. Pass overwrite: true to replace it.");
        // validate the spec before the commit
        var pars = Has(p, "parameters") ? ObjList(p, "parameters", 100) : new List<Obj>();
        foreach (var a in pars) { NeedStr(a, "name"); Choice(a, "type", null, FamilyOps.Specs.Keys.ToArray()); Choice(a, "group", "dimensions", FamilyOps.Groups.Keys.ToArray()); }
        var planes = Has(p, "planes") ? ObjList(p, "planes", 100) : new List<Obj>();
        foreach (var a in planes) { NeedStr(a, "name"); Choice(a, "axis", null, "x", "y", "z"); NeedDbl(a, "offset"); }
        var dims = Has(p, "dimensions") ? ObjList(p, "dimensions", 100) : new List<Obj>();
        var openings = Has(p, "openings") ? ObjList(p, "openings", 20) : new List<Obj>();
        foreach (var o in openings) NeedArr(o, "profile", 200);
        var solids = openings.Count > 0 && !Has(p, "solids") ? new List<Obj>() : NeedArr(p, "solids", 50).Cast<Obj>().ToList();
        foreach (var s in solids) Choice(s, "kind", "extrusion", "extrusion", "revolution", "blend", "sweep");
        var nested = Has(p, "nested") ? ObjList(p, "nested", 50) : new List<Obj>();
        foreach (var nd in nested) NeedStr(nd, "family");
        var sizeTables = Has(p, "size_tables") ? StrList(p, "size_tables", 20).Select(f => EditContext.FullPath(f, "size_tables")).ToList() : new List<string>();
        foreach (var f in sizeTables) if (!File.Exists(f)) throw new ArgumentException($"Size table file not found: {f}");
        var types = Has(p, "types") ? ObjList(p, "types", 200) : new List<Obj>();
        bool load = Flag(p, "load", true);

        var result = new Obj
        {
            ["family"] = name, ["template"] = template,
            ["status"] = c.DryRun ? "dry run: the spec is valid as far as it can be checked without building; nothing made" : "queued: built after the commit",
        };
        if (c.DryRun) return result;

        c.Defer(() =>
        {
            Document fdoc = null; string stage = "create the family document"; var fc = new FailureCollector();
            try
            {
                fdoc = app.NewFamilyDocument(template) ?? throw new InvalidOperationException("Revit did not create a family from this template.");
                var fm = fdoc.FamilyManager;
                var plan = new FilteredElementCollector(fdoc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(v => !v.IsTemplate)
                           ?? throw new InvalidOperationException("the template has no plan view");
                var front = new FilteredElementCollector(fdoc).OfClass(typeof(ViewSection)).Cast<View>()
                                .Where(v => !v.IsTemplate && v.ViewType == ViewType.Elevation)
                                .OrderByDescending(v => string.Equals(v.Name, "Front", StringComparison.OrdinalIgnoreCase))
                                .ThenBy(v => Math.Abs(v.ViewDirection.Y + 1)).FirstOrDefault();
                var named = new Dictionary<string, Plane3>(StringComparer.OrdinalIgnoreCase);
                foreach (var rp in new FilteredElementCollector(fdoc).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>())
                {
                    var n = rp.Normal;
                    var ax = Math.Abs(n.X) > 0.999 ? XYZ.BasisX : Math.Abs(n.Y) > 0.999 ? XYZ.BasisY : Math.Abs(n.Z) > 0.999 ? XYZ.BasisZ : null;
                    if (ax != null && !string.IsNullOrEmpty(rp.Name)) named[rp.Name] = new Plane3 { Name = rp.Name, Normal = ax, Rp = rp, Existing = true };
                }
                var made = new Obj();
                int locks = 0; var lockFailures = new List<string>();
                stage = "load nested families";
                var nestedFams = new List<Family>();
                foreach (var nd in nested)
                {
                    string spec = NeedStr(nd, "family");
                    Family nf = null;
                    if (spec.EndsWith(".rfa", StringComparison.OrdinalIgnoreCase))
                    {
                        string nPath = EditContext.FullPath(spec, "nested family");
                        if (!File.Exists(nPath)) throw new ArgumentException($"nested family not found: {nPath}");
                        if (!fdoc.LoadFamily(nPath, new FamilyOps.OverwriteValues(), out nf) && nf == null)
                            nf = new FilteredElementCollector(fdoc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(f => f.Name == IOPath.GetFileNameWithoutExtension(nPath));
                    }
                    else
                    {
                        var pf = Find.Families(doc).FirstOrDefault(f => string.Equals(f.Name, spec, StringComparison.OrdinalIgnoreCase))
                                 ?? throw new ArgumentException($"nested: no family '{spec}' in the model (or give an .rfa path)");
                        var nd2 = doc.EditFamily(pf);
                        try { nf = nd2.LoadFamily(fdoc, new FamilyOps.OverwriteValues()); } finally { nd2.Close(false); }
                    }
                    nestedFams.Add(nf ?? throw new InvalidOperationException($"nested family '{spec}' did not load"));
                }
                using (var t = new Transaction(fdoc, "Claude: build family"))
                {
                    fc.Start(t);
                    stage = "category";
                    if (Has(p, "category"))
                    {
                        var cat = Category.GetCategory(fdoc, new ElementId(Find.Cat(doc, NeedStr(p, "category"))))
                                  ?? throw new InvalidOperationException("this template cannot take that category");
                        fdoc.OwnerFamily.FamilyCategory = cat;
                    }
                    stage = "parameters";
                    foreach (var a in pars)
                    {
                        string pn = NeedStr(a, "name");
                        var fp = fm.get_Parameter(pn) ?? fm.AddParameter(pn, FamilyOps.Groups[Choice(a, "group", "dimensions", FamilyOps.Groups.Keys.ToArray())],
                                                                           FamilyOps.Specs[Choice(a, "type", null, FamilyOps.Specs.Keys.ToArray())], Flag(a, "instance", false));
                        if (fm.CurrentType == null) fm.NewType(name);
                        if (Has(a, "value")) FamilyOps.SetValue(fdoc, fm, fp, a["value"], $"parameter {pn}");
                    }
                    if (fm.CurrentType == null) fm.NewType(name);
                    // a template's own single type (e.g. "Type 1" in the wall-based template) takes the family name
                    else if (fm.Types.Size == 1 && fm.CurrentType.Name != name) fm.RenameCurrentType(name);
                    stage = "reference planes";
                    double L = U.Mm(2000);
                    foreach (var a in planes)
                    {
                        string pn = NeedStr(a, "name"); string axis = Choice(a, "axis", null, "x", "y", "z"); double off = U.In(NeedDbl(a, "offset"));
                        if (named.ContainsKey(pn)) throw new InvalidOperationException($"a reference plane '{pn}' already exists in the template");
                        ReferencePlane rp;
                        if (axis == "x") rp = fdoc.FamilyCreate.NewReferencePlane(new XYZ(off, -L, 0), new XYZ(off, L, 0), XYZ.BasisZ, plan);
                        else if (axis == "y") rp = fdoc.FamilyCreate.NewReferencePlane(new XYZ(-L, off, 0), new XYZ(L, off, 0), XYZ.BasisZ, plan);
                        else
                        {
                            if (front == null) throw new InvalidOperationException("the template has no elevation view for horizontal planes");
                            rp = fdoc.FamilyCreate.NewReferencePlane(new XYZ(-L, 0, off), new XYZ(L, 0, off), XYZ.BasisY, front);
                        }
                        rp.Name = pn;
                        named[pn] = new Plane3 { Name = pn, Normal = AxisNormal(axis), Offset = off, Rp = rp };
                    }
                    fdoc.Regenerate();
                    stage = "solids";
                    var forms = new List<(GenericForm Form, string Label)>();
                    for (int i = 0; i < solids.Count; i++)
                    {
                        var s = solids[i]; string what = $"solids[{i + 1}]";
                        bool solid = !Flag(s, "void", false);
                        string kind = Choice(s, "kind", "extrusion", "extrusion", "revolution", "blend", "sweep");
                        string sk = Choice(s, "plane", "level", "level", "front", "right");
                        Func<double, double, XYZ> map = sk == "level" ? (a, b) => new XYZ(a, b, 0) : sk == "front" ? (Func<double, double, XYZ>)((a, b) => new XYZ(a, 0, b)) : (a, b) => new XYZ(0, a, b);
                        var normal = sk == "level" ? XYZ.BasisZ : sk == "front" ? -XYZ.BasisY : XYZ.BasisX;
                        var sp = SketchPlane.Create(fdoc, Plane.CreateByNormalAndOrigin(normal, XYZ.Zero));
                        GenericForm g;
                        if (kind == "extrusion")
                        {
                            var prof = new CurveArrArray(); prof.Append(Loop(Arr(s, "profile", 500), map, what));
                            foreach (var hole in Has(s, "holes") ? NeedArr(s, "holes", 20) : new List<object>()) prof.Append(Loop(hole as List<object>, map, what + " hole"));
                            double from = U.Len(s, "from", 0), to = U.In(NeedDbl(s, "to"));
                            if (Math.Abs(to - from) < U.Mm(0.5)) throw new ArgumentException($"{what}: 'from' and 'to' must differ.");
                            var ex = fdoc.FamilyCreate.NewExtrusion(solid, prof, sp, to);
                            ex.StartOffset = from; ex.EndOffset = to;
                            g = ex;
                        }
                        else if (kind == "revolution")
                        {
                            var prof = new CurveArrArray(); prof.Append(Loop(Arr(s, "profile", 500), map, what));
                            var ax = NeedArr(s, "axis", 2);
                            if (ax.Count != 2) throw new ArgumentException($"{what}: 'axis' is two points [[a, b], [a, b]] in the sketch plane.");
                            var pa = ax.Select(v => { var l = (List<object>)v; return map(U.In(Number(l[0], "axis")), U.In(Number(l[1], "axis"))); }).ToList();
                            g = fdoc.FamilyCreate.NewRevolution(solid, prof, sp, Line.CreateBound(pa[0], pa[1]), 0, U.Rad(Dbl(s, "angle") ?? 360));
                        }
                        else if (kind == "sweep")
                        {
                            var raw = NeedArr(s, "path", 200);
                            if (raw.Count < 2) throw new ArgumentException($"{what}: 'path' needs two or more points.");
                            var pts = raw.Select((v, k) => { if (!(v is List<object> l) || l.Count != 2) throw new ArgumentException($"{what}: path point {k + 1} must be [a, b]."); return map(U.In(Number(l[0], "path")), U.In(Number(l[1], "path"))); }).ToList();
                            var sweepPath = new CurveArray();
                            for (int k = 0; k + 1 < pts.Count; k++) sweepPath.Append(Line.CreateBound(pts[k], pts[k + 1]));
                            var d0 = (pts[1] - pts[0]).Normalize();
                            var uAx = normal.CrossProduct(d0).Normalize(); var vAx = normal;
                            // the profile in the plane square to the path's start; Revit also accepts it in its local XY frame
                            var profRaw = Arr(s, "profile", 500);
                            try
                            {
                                var prof = new CurveArrArray();
                                prof.Append(Loop(profRaw, (a, b) => pts[0] + uAx * a + vAx * b, what + " profile"));
                                g = fdoc.FamilyCreate.NewSweep(solid, sweepPath, sp, app.Create.NewCurveLoopsProfile(prof), 0, ProfilePlaneLocation.Start);
                            }
                            catch (Autodesk.Revit.Exceptions.ArgumentException)
                            {
                                var prof = new CurveArrArray();
                                prof.Append(Loop(profRaw, (a, b) => new XYZ(a, b, 0), what + " profile"));
                                g = fdoc.FamilyCreate.NewSweep(solid, sweepPath, sp, app.Create.NewCurveLoopsProfile(prof), 0, ProfilePlaneLocation.Start);
                            }
                        }
                        else
                        {
                            double to = U.In(NeedDbl(s, "to")), from = U.Len(s, "from", 0);
                            if (to - from < U.Mm(0.5)) throw new ArgumentException($"{what}: 'to' must be above 'from'.");
                            var bottom = Loop(Arr(s, "profile", 500), map, what);
                            var top = Loop(Arr(s, "top_profile", 500), (a, b) => map(a, b) + normal * (to - from), what + " top");
                            var bl = fdoc.FamilyCreate.NewBlend(solid, top, bottom, sp);
                            if (Math.Abs(from) > 1e-9) { bl.BottomOffset = from; bl.TopOffset = to; }
                            g = bl;
                        }
                        if (Str(s, "material") is string mpName)
                        {
                            var mfp = fm.get_Parameter(mpName) ?? throw new InvalidOperationException($"{what}: no material parameter '{mpName}' (add it in 'parameters' with type material)");
                            var mp = g.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);
                            if (mp != null) fm.AssociateElementParameterToFamilyParameter(mp, mfp);
                        }
                        if (Str(s, "visible") is string visName)
                        {
                            var vfp = fm.get_Parameter(visName) ?? throw new InvalidOperationException($"{what}: no yes / no parameter '{visName}' (add it in 'parameters' with type yes_no)");
                            var vp = g.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                            if (vp != null) fm.AssociateElementParameterToFamilyParameter(vp, vfp);
                        }
                        if (Str(s, "subcategory") is string subName && solid)
                        {
                            var owner = fdoc.OwnerFamily.FamilyCategory;
                            var sub = owner.SubCategories.Cast<Category>().FirstOrDefault(x => string.Equals(x.Name, subName, StringComparison.OrdinalIgnoreCase))
                                      ?? fdoc.Settings.Categories.NewSubcategory(owner, subName);
                            g.Subcategory = sub;
                        }
                        forms.Add((g, Str(s, "label") ?? $"{kind} {i + 1}"));
                    }
                    fdoc.Regenerate();
                    stage = "voids cut solids";
                    foreach (var (vf, vl) in forms.Where(f => !f.Form.IsSolid))
                        foreach (var (sf, sl) in forms.Where(f => f.Form.IsSolid))
                            try { if (SolidSolidCutUtils.CanElementCutElement(vf, sf, out _)) SolidSolidCutUtils.AddCutBetweenSolids(fdoc, sf, vf); }
                            catch (Exception ex) { lockFailures.Add($"{vl} did not cut {sl}: {ex.Message.Trim()}"); }
                    var formIds = new HashSet<long>(forms.Select(f => f.Form.Id.Value));
                    var hosts = new FilteredElementCollector(fdoc).WhereElementIsNotElementType().Where(e => (e is HostObject || e is GenericForm) && !formIds.Contains(e.Id.Value)).ToList();
                    int hostCuts = 0;
                    foreach (var (vf, vl) in forms.Where(f => !f.Form.IsSolid))
                        foreach (var h in hosts)
                            try
                            {
                                // Revit cuts a hosted template's host with an intersecting void by itself: that counts as cut too
                                if (SolidSolidCutUtils.CanElementCutElement(vf, h, out var why)) { SolidSolidCutUtils.AddCutBetweenSolids(fdoc, h, vf); hostCuts++; }
                                else if (why == CutFailureReason.CutAlreadyExists) hostCuts++;
                                else
                                {
                                    // the pre-check is conservative for template hosts: try the cut and report Revit's own reason if it refuses
                                    try { SolidSolidCutUtils.AddCutBetweenSolids(fdoc, h, vf); hostCuts++; }
                                    catch (Exception ex2)
                                    {
                                        var hb = h.get_BoundingBox(null); var vb = vf.get_BoundingBox(null);
                                        bool overlap = hb != null && vb != null && hb.Min.X <= vb.Max.X && vb.Min.X <= hb.Max.X && hb.Min.Y <= vb.Max.Y && vb.Min.Y <= hb.Max.Y && hb.Min.Z <= vb.Max.Z && vb.Min.Z <= hb.Max.Z;
                                        lockFailures.Add($"{vl} did not cut the template's {h.Category?.Name} ({why}; boxes {(overlap ? "overlap" : "do not overlap")}): {ex2.Message.Trim()}");
                                    }
                                }
                            }
                            catch (Exception ex) { lockFailures.Add($"{vl} did not cut the template's {h.Category?.Name}: {ex.Message.Trim()}"); }
                    if (hosts.Count > 0 && forms.Any(f => !f.Form.IsSolid)) made["templateHostCuts"] = hostCuts;
                    if (hostCuts == 0 && forms.Any(f => !f.Form.IsSolid) && hosts.OfType<HostObject>().Any())
                        lockFailures.Add("Revit's API cannot cut a template's host wall/floor with a void inside a family; to cut the host where the family is placed use 'openings' (an opening cut on the template host).");
                    stage = "host openings";
                    var openRows = new List<object>();
                    if (openings.Count > 0)
                    {
                        var host = hosts.OfType<HostObject>().FirstOrDefault()
                                   ?? throw new InvalidOperationException("'openings' needs a hosted template (wall, floor, ceiling or roof based): this template has no host element.");
                        Func<double, double, XYZ> omap;
                        if (host is Wall hw && hw.Location is LocationCurve lc && lc.Curve is Line wl)
                        {
                            // [along the wall from the origin, height above the level] on the wall's own plane
                            var o0 = wl.Project(XYZ.Zero).XYZPoint; var d = wl.Direction;
                            omap = (a, b) => new XYZ(o0.X + d.X * a, o0.Y + d.Y * a, b);
                        }
                        else
                        {
                            // [x, y] in plan on the floor, ceiling or roof host
                            var hb = host.get_BoundingBox(null);
                            double zTop = hb?.Max.Z ?? 0;
                            omap = (a, b) => new XYZ(a, b, zTop);
                        }
                        int oi = 0;
                        foreach (var o in openings)
                        {
                            oi++;
                            var op = fdoc.FamilyCreate.NewOpening(host, Loop(NeedArr(o, "profile", 200), omap, $"opening {oi}"));
                            openRows.Add(new { id = op.Id.Value, host = host.Category?.Name });
                        }
                        made["openings"] = openRows;
                    }
                    if (Bool(p, "cut_with_voids_when_loaded") is bool cwv)
                    {
                        var cp = fdoc.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_ALLOW_CUT_WITH_VOIDS);
                        if (cp == null || cp.IsReadOnly) lockFailures.Add("this template cannot set 'Cut with voids when loaded'");
                        else cp.Set(cwv ? 1 : 0);
                    }
                    stage = "place nested families";
                    var nestedRows = new List<object>();
                    var lvl = new FilteredElementCollector(fdoc).OfClass(typeof(Level)).Cast<Level>().FirstOrDefault();
                    for (int k = 0; k < nested.Count; k++)
                    {
                        var nd = nested[k]; var nf = nestedFams[k];
                        var syms = nf.GetFamilySymbolIds().Select(id => (FamilySymbol)fdoc.GetElement(id)).ToList();
                        var sym = Str(nd, "type") is string tnm ? syms.FirstOrDefault(x => string.Equals(x.Name, tnm, StringComparison.OrdinalIgnoreCase))
                                  ?? throw new InvalidOperationException($"nested {nf.Name}: no type '{tnm}' ({string.Join(", ", syms.Select(x => x.Name))})") : syms.First();
                        if (!sym.IsActive) sym.Activate();
                        var at = Has(nd, "at") ? U.NeedPt(nd, "at", 0) : XYZ.Zero;
                        var ni = lvl != null && nf.FamilyPlacementType == FamilyPlacementType.OneLevelBased
                            ? fdoc.FamilyCreate.NewFamilyInstance(at, sym, lvl, RStruct.StructuralType.NonStructural)
                            : fdoc.FamilyCreate.NewFamilyInstance(at, sym, RStruct.StructuralType.NonStructural);
                        var assoc = new List<string>();
                        if (Has(nd, "parameters"))
                            foreach (var kv in Sub(nd, "parameters"))
                            {
                                var ep = ni.LookupParameter(kv.Key) ?? throw new InvalidOperationException($"nested {nf.Name}: no instance parameter '{kv.Key}' (only instance parameters of a nested family can be linked)");
                                var hp = fm.get_Parameter(Convert.ToString(kv.Value, CultureInfo.InvariantCulture)) ?? throw new InvalidOperationException($"nested {nf.Name}: no family parameter '{kv.Value}'");
                                fm.AssociateElementParameterToFamilyParameter(ep, hp); assoc.Add($"{kv.Key} <- {hp.Definition.Name}");
                            }
                        nestedRows.Add(new { family = nf.Name, type = sym.Name, id = ni.Id.Value, linked = assoc });
                    }
                    if (nestedRows.Count > 0) made["nested"] = nestedRows;
                    stage = "size tables";
                    if (sizeTables.Count > 0)
                    {
                        FamilySizeTableManager.CreateFamilySizeTableManager(fdoc, fdoc.OwnerFamily.Id);
                        var mgr = FamilySizeTableManager.GetFamilySizeTableManager(fdoc, fdoc.OwnerFamily.Id);
                        var tabRows = new List<object>();
                        foreach (var f in sizeTables)
                        {
                            var err = new FamilySizeTableErrorInfo();
                            if (!mgr.ImportSizeTable(fdoc, f, err))
                                throw new InvalidOperationException($"size table {IOPath.GetFileName(f)} not imported: {err.FamilySizeTableErrorType} (row {err.InvalidRowIndex}, column {err.InvalidColumnIndex}, header '{err.InvalidHeaderText}')");
                            string tn = IOPath.GetFileNameWithoutExtension(f);
                            var tab = mgr.GetSizeTable(tn);
                            tabRows.Add(new { name = tn, rows = tab?.NumberOfRows, columns = tab?.NumberOfColumns });
                        }
                        made["sizeTables"] = tabRows;
                    }
                    fdoc.Regenerate();
                    stage = "lock faces to planes";
                    var opts = new Options { ComputeReferences = true, IncludeNonVisibleObjects = true, DetailLevel = ViewDetailLevel.Fine };
                    foreach (var (form, label) in forms)
                    {
                        var geo = form.get_Geometry(opts);
                        foreach (var pl in named.Values.Where(x => !x.Existing || Flag(p, "lock_template_planes", true)))
                        {
                            var view = Math.Abs(pl.Normal.Z) > 0.5 ? front : plan;
                            if (view == null) continue;
                            double pos = pl.Pos();
                            foreach (var so in geo.OfType<Solid>())
                                foreach (Face f in so.Faces)
                                {
                                    if (!(f is PlanarFace pf) || f.Reference == null) continue;
                                    if (Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(pl.Normal)) - 1) > 1e-6) continue;
                                    if (Math.Abs(pf.Origin.DotProduct(pl.Normal) - pos) > U.Mm(0.01)) continue;
                                    try
                                    {
                                        var al = fdoc.FamilyCreate.NewAlignment(view, pl.Rp.GetReference(), f.Reference);
                                        al.IsLocked = true; locks++;
                                    }
                                    catch (Exception ex) { lockFailures.Add($"{label} face on {pl.Name}: {ex.Message.Trim()}"); }
                                }
                        }
                    }
                    stage = "dimensions";
                    var dimRows = new List<object>();
                    foreach (var d in dims)
                    {
                        var two = StrList(d, "planes", 10);
                        if (two.Count < 2) throw new ArgumentException("dimensions: 'planes' names two (or more, with equal: true) parallel planes.");
                        var pls = two.Select(nm => named.TryGetValue(nm, out var q) ? q : throw new ArgumentException($"dimensions: unknown plane {nm}. Planes: {string.Join(", ", named.Keys)}")).ToList();
                        var pa = pls[0];
                        if (pls.Any(q => !q.Normal.IsAlmostEqualTo(pa.Normal))) throw new ArgumentException($"dimensions: the planes {string.Join(", ", two)} are not parallel.");
                        var pb = pls.OrderBy(q => q.Pos()).Last(); pa = pls.OrderBy(q => q.Pos()).First();
                        var view = Math.Abs(pa.Normal.Z) > 0.5 ? front : plan;
                        double a0 = pa.Pos(), b0 = pb.Pos(), off = U.Mm(Dbl(d, "at") ?? -600);
                        Line line = pa.Normal.IsAlmostEqualTo(XYZ.BasisX) ? Line.CreateBound(new XYZ(a0, off, 0), new XYZ(b0, off, 0))
                                  : pa.Normal.IsAlmostEqualTo(XYZ.BasisY) ? Line.CreateBound(new XYZ(off, a0, 0), new XYZ(off, b0, 0))
                                  : Line.CreateBound(new XYZ(off, 0, a0), new XYZ(off, 0, b0));
                        var ra = new ReferenceArray(); foreach (var q in pls) ra.Append(q.Rp.GetReference());
                        var dim = fdoc.FamilyCreate.NewLinearDimension(view, line, ra);
                        if (Flag(d, "equal", false))
                        {
                            if (pls.Count < 3) throw new ArgumentException("dimensions: equal needs three or more planes.");
                            dim.AreSegmentsEqual = true;
                        }
                        string label = Str(d, "parameter");
                        if (label != null)
                        {
                            var lp = fm.get_Parameter(label) ?? throw new InvalidOperationException($"dimensions: no parameter '{label}'");
                            dim.FamilyLabel = lp;
                        }
                        if (label != null && pls.Count != 2) throw new ArgumentException("dimensions: a parameter labels a dimension between two planes.");
                        dimRows.Add(new { planes = two, parameter = label, equal = Flag(d, "equal", false), value = dim.Value is double dv ? U.Out(dv) : (double?)null });
                    }
                    stage = "formulas";
                    foreach (var a in pars.Where(a => Has(a, "formula")))
                        fm.SetFormula(fm.get_Parameter(NeedStr(a, "name")), NeedStr(a, "formula"));
                    stage = "types";
                    var typeNames = new List<string> { fm.CurrentType.Name };
                    foreach (var ty in types)
                    {
                        string tn = NeedStr(ty, "name");
                        var existing = fm.Types.Cast<FamilyType>().FirstOrDefault(x => x.Name == tn);
                        if (existing != null) fm.CurrentType = existing; else fm.NewType(tn);
                        if (Has(ty, "values")) foreach (var kv in Sub(ty, "values")) FamilyOps.SetValue(fdoc, fm, fm.get_Parameter(kv.Key) ?? throw new InvalidOperationException($"type {tn}: no parameter '{kv.Key}'"), kv.Value, $"type {tn}");
                        fdoc.Regenerate();
                        if (!typeNames.Contains(tn)) typeNames.Add(tn);
                    }
                    if (types.Count > 0 && !types.Any(x => NeedStr(x, "name") == name))
                    {
                        // the default type made for the parameters is dropped when the engineer listed the types
                        var first = fm.Types.Cast<FamilyType>().FirstOrDefault(x => x.Name == name);
                        if (first != null && fm.Types.Size > 1) { fm.CurrentType = first; fm.DeleteCurrentType(); typeNames.Remove(name); }
                    }
                    stage = "commit the family";
                    if (t.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit rolled the family back: " + string.Join("; ", fc.Errors));
                    made["planes"] = named.Values.Where(x => !x.Existing).Select(x => x.Name).ToList();
                    made["dimensions"] = dimRows;
                    made["solids"] = forms.Select(f => new { f.Label, id = f.Form.Id.Value, solid = f.Form.IsSolid }).ToList();
                    made["faceLocks"] = locks;
                    if (lockFailures.Count > 0) made["lockFailures"] = lockFailures.Take(20).ToList();
                    made["types"] = typeNames;
                }

                // ---------------- flex every type: each labelled dimension equals its parameter, every locked face stays on its plane
                stage = "flex test";
                var flex = new List<object>(); int flexFailures = 0;
                FamilyParameter LabelOf(Dimension d) { try { return d.FamilyLabel; } catch (Exception) { return null; } }   // equality / alignment dimensions throw
                var labelled = new FilteredElementCollector(fdoc).OfClass(typeof(Dimension)).Cast<Dimension>().Where(d => LabelOf(d) != null).ToList();
                var locked = new FilteredElementCollector(fdoc).OfClass(typeof(Dimension)).Cast<Dimension>().Where(d => { try { return d.IsLocked && LabelOf(d) == null; } catch (Exception) { return false; } }).ToList();
                foreach (FamilyType ft in fm.Types)
                {
                    var issues = new List<string>();
                    using (var t = new Transaction(fdoc, "Claude: flex " + ft.Name))
                    {
                        var ffc = new FailureCollector(); ffc.Start(t);
                        fm.CurrentType = ft;
                        fdoc.Regenerate();
                        foreach (var d in labelled)
                        {
                            double want = ft.AsDouble(d.FamilyLabel) ?? double.NaN, got = d.Value ?? double.NaN;
                            if (Math.Abs(want - got) > U.Mm(0.05)) issues.Add($"{d.FamilyLabel.Definition.Name}: dimension {U.Out(got)} vs value {U.Out(want)}");
                        }
                        var box = new List<double>();
                        BoundingBoxXYZ all = null;
                        foreach (var gf in new FilteredElementCollector(fdoc).OfClass(typeof(GenericForm)).Cast<GenericForm>().Where(x => x.IsSolid))
                        {
                            var b = gf.get_BoundingBox(null); if (b == null) continue;
                            if (all == null) all = new BoundingBoxXYZ { Min = b.Min, Max = b.Max };
                            else { all.Min = new XYZ(Math.Min(all.Min.X, b.Min.X), Math.Min(all.Min.Y, b.Min.Y), Math.Min(all.Min.Z, b.Min.Z)); all.Max = new XYZ(Math.Max(all.Max.X, b.Max.X), Math.Max(all.Max.Y, b.Max.Y), Math.Max(all.Max.Z, b.Max.Z)); }
                        }
                        issues.AddRange(ffc.Errors);
                        if (issues.Count > 0) flexFailures++;
                        flex.Add(new
                        {
                            type = ft.Name, ok = issues.Count == 0, issues,
                            size = all == null ? null : new[] { U.Out(all.Max.X - all.Min.X), U.Out(all.Max.Y - all.Min.Y), U.Out(all.Max.Z - all.Min.Z) },
                            values = labelled.Select(d => d.FamilyLabel).Distinct().ToDictionary(fp => fp.Definition.Name, fp => FamilyOps.Shown(fm, ft, fp)),
                        });
                        t.Commit();
                    }
                }
                made["flex"] = flex;
                made["lockedAlignments"] = locked.Count;
                if (fm.Types.Size > 0)
                    using (var t = new Transaction(fdoc, "Claude: first type")) { t.Start(); fm.CurrentType = fm.Types.Cast<FamilyType>().First(); t.Commit(); }

                stage = "save the family";
                Directory.CreateDirectory(folder);
                string path = IOPath.Combine(folder, name + ".rfa");
                fdoc.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = overwrite });
                made["path"] = path;
                if (flexFailures > 0)
                {
                    made["loaded"] = false;
                    foreach (var kv in made) result[kv.Key] = kv.Value;
                    result["status"] = $"built and saved, NOT loaded: {flexFailures} type(s) failed the flex test";
                    throw new InvalidOperationException($"family_create: {flexFailures} type(s) failed the flex test; the family was saved to {path} but not loaded.");
                }
                if (load)
                {
                    stage = "load into the model";
                    fdoc.LoadFamily(doc, new FamilyOps.OverwriteValues());
                    made["loaded"] = true;
                }
                foreach (var kv in made) result[kv.Key] = kv.Value;
                if (fc.Warnings.Count > 0) result["revitWarnings"] = fc.Warnings;
                result["status"] = load ? "built, flexed, saved and loaded" : "built, flexed and saved";
            }
            catch (Exception ex)
            {
                result["stage"] = stage;
                if (!(result["status"] as string ?? "").StartsWith("built")) result["status"] = "failed";
                result["error"] = FamilyOps.Why(ex);
                if (fc.Errors.Count > 0) result["revitErrors"] = fc.Errors;
                throw;
            }
            finally { try { fdoc?.Close(false); } catch { /* closed */ } }
        });
        return result;
    }
}
