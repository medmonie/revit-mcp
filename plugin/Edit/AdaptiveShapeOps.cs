namespace RevitMcpBridge;

/// <summary>
/// Roadmap phase 24 (0.51.0, G34, G35): adaptive components placed on the engineer's points, simple adaptive families
/// (placement points, a curve through them and an optional extrusion or surface) and DirectShape types made from a mesh
/// or an imported SAT / STEP / STL / OBJ / 3DM / SKP file, placed as instances. Every point, size and category is the
/// engineer's; the MCP only builds what it is given.
/// </summary>
internal static class AdaptiveShapeOps
{
    private const string AppId = "RevitMcpBridge";

    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["adaptive_place"] = AdaptivePlace;
        ops["adaptive_family_create"] = AdaptiveFamilyCreate;
        ops["directshape_create"] = DirectShapeCreate;
    }

    // ---------------------------------------------------------------- adaptive_place

    private static object AdaptivePlace(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var cat = Has(p, "category") ? Find.Cat(doc, NeedStr(p, "category")) : (BuiltInCategory?)null;
        var symbol = (FamilySymbol)Find.TypeOf(doc, NeedStr(p, "type"), cat, typeof(FamilySymbol));
        if (!AdaptiveComponentInstanceUtils.IsAdaptiveFamilySymbol(symbol))
            throw new ArgumentException($"'{Find.TypeLabel(symbol)}' is not an adaptive component (use family_place for other families).");
        int need = AdaptiveComponentFamilyUtils.GetNumberOfPlacementPoints(symbol.Family);
        double z0 = Has(p, "level") ? Find.NeedLevel(doc, p).ProjectElevation : 0;
        var items = ObjList(p, "instances", 2000);
        var pts = items.Select((it, i) =>
        {
            var l = U.PtList(it, "points", 1, 200, z0);
            if (l.Count != need) throw new ArgumentException($"instances item {i + 1}: '{symbol.Family.Name}' has {need} placement points; {l.Count} given.");
            for (int k = 1; k < l.Count; k++)
                if (l[k].DistanceTo(l[k - 1]) < U.Mm(1)) throw new ArgumentException($"instances item {i + 1}: points {k} and {k + 1} coincide.");
            return l;
        }).ToList();
        bool flip = Flag(p, "flip", false);
        string comment = Str(p, "comment");
        if (!symbol.IsActive) { symbol.Activate(); doc.Regenerate(); }

        var made = new List<object>();
        for (int i = 0; i < pts.Count; i++)
        {
            var fi = AdaptiveComponentInstanceUtils.CreateAdaptiveComponentInstance(doc, symbol);
            var refs = AdaptiveComponentInstanceUtils.GetInstancePlacementPointElementRefIds(fi);
            for (int k = 0; k < refs.Count; k++)
                ((ReferencePoint)doc.GetElement(refs[k])).Position = pts[i][k];
            if (flip) AdaptiveComponentInstanceUtils.SetInstanceFlipped(fi, true);
            string cm = Str(items[i], "comment") ?? comment;
            if (cm != null) c.SetBuiltinText(fi, "ALL_MODEL_INSTANCE_COMMENTS", cm);
            made.Add(new { id = fi.Id.Value, points = refs.Select(r => U.Xyz(((ReferencePoint)doc.GetElement(r)).Position)).ToList() });
        }
        doc.Regenerate();
        return new { type = Find.TypeLabel(symbol), placementPoints = need, created = made.Count, instances = made };
    }

    // ---------------------------------------------------------------- adaptive_family_create

    private static string AdaptiveTemplate(Autodesk.Revit.ApplicationServices.Application app, string spec)
    {
        if (spec != null && IOPath.IsPathRooted(spec))
        {
            spec = EditContext.FullPath(spec, "template");
            if (!File.Exists(spec)) throw new ArgumentException($"Family template not found: {spec}");
            return spec;
        }
        var root = app.FamilyTemplatePath;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) throw new ArgumentException($"Revit's family template folder is not set or missing ({root}); give the template's full path.");
        var names = spec != null ? new[] { spec.EndsWith(".rft", StringComparison.OrdinalIgnoreCase) ? spec : spec + ".rft" }
                                 : new[] { "Metric Generic Model Adaptive.rft", "Generic Model Adaptive.rft" };
        foreach (var n in names)
        {
            var hit = Directory.EnumerateFiles(root, n, SearchOption.AllDirectories).FirstOrDefault();
            if (hit != null) return hit;
        }
        throw new ArgumentException($"No adaptive family template ({string.Join(" / ", names)}) under {root}. Give 'template' (a name or full path).");
    }

    private static object AdaptiveFamilyCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var app = doc.Application;
        string name = NeedStr(p, "name");
        if (name.IndexOfAny(IOPath.GetInvalidFileNameChars()) >= 0) throw new ArgumentException("'name' must be usable as a file name.");
        if (Find.Families(doc).Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) && !Flag(p, "replace", false))
            throw new ArgumentException($"The model already has a family '{name}' (replace: true reloads it over the old one).");
        string template = AdaptiveTemplate(app, Str(p, "template"));
        var pts = U.PtList(p, "points", 2, 50);
        for (int k = 0; k < pts.Count; k++)
            for (int j = 0; j < k; j++)
                if (pts[k].DistanceTo(pts[j]) < U.Mm(1)) throw new ArgumentException($"points {j + 1} and {k + 1} coincide.");
        string connect = Choice(p, "connect", "open", "none", "open", "closed");
        string form = Choice(p, "form", "none", "none", "extrusion", "surface");
        if (form != "none" && connect != "closed") throw new ArgumentException($"form '{form}' needs connect: 'closed' (a closed loop of 3 or more points).");
        if (connect == "closed" && pts.Count < 3) throw new ArgumentException("connect 'closed' needs 3 or more points.");
        double depth = 0;
        if (form == "extrusion")
        {
            depth = U.In(NeedDbl(p, "depth"));
            if (Math.Abs(depth) < U.Mm(1)) throw new ArgumentException("'depth' must not be 0.");
        }
        else if (Has(p, "depth")) throw new ArgumentException("'depth' goes with form 'extrusion' only.");
        string folder = Has(p, "folder") ? EditContext.FullPath(NeedStr(p, "folder"), "folder") : BridgeInfo.FamilyFolder;
        bool overwrite = Flag(p, "overwrite", false);
        if (!overwrite && File.Exists(IOPath.Combine(folder, name + ".rfa")))
            throw new ArgumentException($"'{name}.rfa' already exists in {folder}. Pass overwrite: true to replace it.");
        bool load = Flag(p, "load", true);

        var result = new Obj
        {
            ["family"] = name, ["template"] = template, ["placementPoints"] = pts.Count, ["connect"] = connect, ["form"] = form,
            ["status"] = c.DryRun ? "dry run: the spec is valid as far as it can be checked without building; nothing made" : "queued: built after the commit",
        };
        if (c.DryRun) return result;

        c.Defer(() =>
        {
            Document fdoc = null; string stage = "create the family document"; var fc = new FailureCollector();
            try
            {
                fdoc = app.NewFamilyDocument(template) ?? throw new InvalidOperationException("Revit did not create a family from this template.");
                using (var t = new Transaction(fdoc, "MCP: adaptive family"))
                {
                    fc.Start(t);
                    stage = "placement points";
                    var rpa = new ReferencePointArray();
                    var rps = new List<ReferencePoint>();
                    foreach (var pt in pts)
                    {
                        var rp = fdoc.FamilyCreate.NewReferencePoint(pt);
                        AdaptiveComponentFamilyUtils.MakeAdaptivePoint(fdoc, rp.Id, AdaptivePointType.PlacementPoint);
                        rps.Add(rp); rpa.Append(rp);
                    }
                    var curves = new List<CurveByPoints>();
                    if (connect != "none")
                    {
                        stage = "curves through the points";
                        for (int k = 0; k + 1 < rps.Count; k++) curves.Add(Segment(fdoc, rps[k], rps[k + 1]));
                        if (connect == "closed") curves.Add(Segment(fdoc, rps[rps.Count - 1], rps[0]));
                    }
                    long formId = 0;
                    if (form != "none")
                    {
                        stage = form;
                        var profile = new ReferenceArray();
                        foreach (var cb in curves) profile.Append(cb.GeometryCurve.Reference);
                        fdoc.Regenerate();
                        var f = form == "extrusion" ? fdoc.FamilyCreate.NewExtrusionForm(true, profile, XYZ.BasisZ * depth)
                                                    : fdoc.FamilyCreate.NewFormByCap(true, profile);
                        formId = f.Id.Value;
                    }
                    stage = "commit the family";
                    if (t.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit rolled the family back: " + string.Join("; ", fc.Errors));
                    result["curves"] = curves.Count;
                    if (formId != 0) result["formId"] = formId;
                }
                result["adaptivePoints"] = AdaptiveComponentFamilyUtils.GetNumberOfPlacementPoints(fdoc.OwnerFamily);

                stage = "save the family";
                Directory.CreateDirectory(folder);
                string path = IOPath.Combine(folder, name + ".rfa");
                fdoc.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = overwrite });
                result["path"] = path;
                if (load)
                {
                    stage = "load into the model";
                    fdoc.LoadFamily(doc, new FamilyOps.OverwriteValues());
                    result["loaded"] = true;
                }
                if (fc.Warnings.Count > 0) result["revitWarnings"] = fc.Warnings;
                result["status"] = load ? "built, saved and loaded" : "built and saved";
            }
            catch (Exception ex)
            {
                result["stage"] = stage; result["status"] = "failed"; result["error"] = FamilyOps.Why(ex);
                if (fc.Errors.Count > 0) result["revitErrors"] = fc.Errors;
                throw;
            }
            finally { try { fdoc?.Close(false); } catch { /* closed */ } }
        });
        return result;
    }

    private static CurveByPoints Segment(Document fdoc, ReferencePoint a, ReferencePoint b)
    {
        var arr = new ReferencePointArray();
        arr.Append(a); arr.Append(b);
        return fdoc.FamilyCreate.NewCurveByPoints(arr);
    }

    // ---------------------------------------------------------------- directshape_create

    private static readonly Dictionary<string, ImportUnit> SatUnits = new Dictionary<string, ImportUnit>(StringComparer.OrdinalIgnoreCase)
    {
        ["mm"] = ImportUnit.Millimeter, ["cm"] = ImportUnit.Centimeter, ["m"] = ImportUnit.Meter, ["ft"] = ImportUnit.Foot, ["in"] = ImportUnit.Inch,
    };
    private static readonly string[] Formats = { ".sat", ".step", ".stp", ".stpz", ".stl", ".obj", ".3dm", ".skp" };

    private static IList<GeometryObject> MeshGeometry(EditContext c, Obj m)
    {
        var verts = NeedArr(m, "vertices", 200000).Select((v, i) => U.Pt(v, $"mesh vertex {i + 1}")).ToList();
        var faces = NeedArr(m, "faces", 400000);
        var tsb = new TessellatedShapeBuilder { Target = TessellatedShapeBuilderTarget.AnyGeometry, Fallback = TessellatedShapeBuilderFallback.Mesh };
        tsb.OpenConnectedFaceSet(Flag(m, "closed", true));
        int bad = 0;
        foreach (var (f, i) in faces.Select((f, i) => (f, i)))
        {
            if (!(f is List<object> l) || l.Count < 3) throw new ArgumentException($"mesh face {i + 1}: a list of 3 or more vertex indexes (0-based).");
            var loop = l.Select(x => { int k = IntegerValue(Number(x, "vertex index"), "vertex index"); if (k < 0 || k >= verts.Count) throw new ArgumentException($"mesh face {i + 1}: vertex {k} does not exist."); return verts[k]; }).ToList();
            var tf = new TessellatedFace(loop, ElementId.InvalidElementId);
            if (!tsb.DoesFaceHaveEnoughLoopsAndVertices(tf)) { bad++; continue; }
            tsb.AddFace(tf);
        }
        tsb.CloseConnectedFaceSet();
        tsb.Build();
        var res = tsb.GetBuildResult();
        if (res.Outcome == TessellatedShapeBuilderOutcome.Nothing) throw new ArgumentException("Revit made no geometry from this mesh.");
        if (bad > 0) c.Warn($"{bad} degenerate mesh faces were skipped.");
        if (res.Outcome != TessellatedShapeBuilderOutcome.Solid) c.Warn($"the mesh was built as {res.Outcome} (not a closed solid): it shows but does not cut or schedule volume.");
        return res.GetGeometricalObjects();
    }

    /// <summary>The imported geometry scaled about the file's origin by the engineer's factor.</summary>
    private static IList<GeometryObject> Scaled(IList<GeometryObject> geo, double f)
    {
        if (Math.Abs(f - 1) < 1e-12) return geo;
        var t = Transform.Identity.ScaleBasis(f);
        var outList = new List<GeometryObject>();
        foreach (var g in geo)
        {
            switch (g)
            {
                case Solid so: outList.Add(SolidUtils.CreateTransformed(so, t)); break;
                case Mesh me: outList.Add(me.get_Transformed(t)); break;
                case Curve cu: outList.Add(cu.CreateTransformed(t)); break;
                case Point pt: outList.Add(Point.Create(t.OfPoint(pt.Coord))); break;
                case PolyLine pl: outList.Add(pl.GetTransformed(t)); break;
                default: throw new ArgumentException($"'scale' cannot scale a {g.GetType().Name} from this file.");
            }
        }
        return outList;
    }

    private static object DirectShapeCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        if (doc.IsFamilyDocument) throw new InvalidOperationException("directshape_create works in a project, not a family.");
        var cat = Find.Cat(doc, NeedStr(p, "category"));
        var catId = new ElementId(cat);
        if (!DirectShape.IsValidCategoryId(catId, doc)) throw new ArgumentException($"DirectShape cannot use the category {cat}.");
        string name = NeedStr(p, "name");
        if ((Has(p, "source") ? 1 : 0) + (Has(p, "mesh") ? 1 : 0) + (Has(p, "type") ? 1 : 0) != 1)
            throw new ArgumentException("Give one of: source (a SAT / STEP / STL / OBJ / 3DM / SKP file), mesh ({vertices, faces}) or type (an existing DirectShape type).");
        string typeName = Str(p, "type_name");
        if (typeName != null && Has(p, "type")) throw new ArgumentException("'type_name' names a new type made from source or mesh; with 'type' the existing type is used.");
        double z0 = Has(p, "level") ? Find.NeedLevel(doc, p).ProjectElevation : 0;
        var at = Has(p, "points") ? U.PtList(p, "points", 1, 2000, z0) : new List<XYZ> { new XYZ(0, 0, z0) };
        double rot = U.Rad(Dbl(p, "rotation") ?? 0);
        string comment = Str(p, "comment");
        if ((typeName != null || Has(p, "type")) == false && at.Count > 1)
            throw new ArgumentException("Several points need a type to share: give type_name (a new DirectShape type) or type.");

        // the geometry, in the file's or mesh's own coordinates
        IList<GeometryObject> geo = null; string source = null;
        if (Has(p, "source"))
        {
            source = EditContext.FullPath(NeedStr(p, "source"), "source");
            if (!File.Exists(source)) throw new ArgumentException($"File not found: {source}");
            string ext = IOPath.GetExtension(source).ToLowerInvariant();
            if (!Formats.Contains(ext)) throw new ArgumentException($"'{ext}' is not a format Revit's ShapeImporter reads ({string.Join(", ", Formats)}).");
            if (!ShapeImporter.IsServiceAvailable()) throw new InvalidOperationException("Revit's data conversion service (ShapeImporter) or its Material Library is not available in this installation.");
            using (var si = new ShapeImporter())
            {
                if (Has(p, "source_units"))
                {
                    if (ext != ".sat") throw new ArgumentException("'source_units' applies to unitless SAT files only.");
                    si.SetDefaultLengthUnit(SatUnits[Choice(p, "source_units", null, SatUnits.Keys.ToArray())]);
                }
                geo = si.Convert(doc, source);
            }
            if (geo == null || geo.Count == 0) throw new ArgumentException($"Revit read no geometry from {IOPath.GetFileName(source)}.");
            if (Dbl(p, "scale") is double f)
            {
                if (!(f > 0) || double.IsInfinity(f)) throw new ArgumentException("'scale' must be a positive factor.");
                geo = Scaled(geo, f);
            }
        }
        else if (Has(p, "scale")) throw new ArgumentException("'scale' goes with source (a file's geometry as Revit reads it).");
        else if (Has(p, "mesh")) geo = MeshGeometry(c, Sub(p, "mesh"));
        else if (Has(p, "source_units")) throw new ArgumentException("'source_units' goes with source.");

        DirectShapeType dst = null; bool typeCreated = false;
        if (Has(p, "type"))
        {
            dst = new FilteredElementCollector(doc).OfClass(typeof(DirectShapeType)).Cast<DirectShapeType>()
                      .FirstOrDefault(x => string.Equals(x.Name, NeedStr(p, "type"), StringComparison.OrdinalIgnoreCase) || x.Id.Value.ToString() == NeedStr(p, "type"))
                  ?? throw new ArgumentException($"No DirectShape type '{NeedStr(p, "type")}'. DirectShape types here: "
                      + string.Join(", ", new FilteredElementCollector(doc).OfClass(typeof(DirectShapeType)).Select(x => x.Name).OrderBy(x => x).Take(40)));
            if (dst.Category?.Id.Value != (long)cat) throw new ArgumentException($"DirectShape type '{dst.Name}' is in category {dst.Category?.Name}, not {cat}.");
        }
        else if (typeName != null)
        {
            if (new FilteredElementCollector(doc).OfClass(typeof(DirectShapeType)).Any(x => string.Equals(x.Name, typeName, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"A DirectShape type '{typeName}' already exists: place it with 'type', or give another type_name.");
            dst = DirectShapeType.Create(doc, typeName, catId);
            if (!dst.IsValidShape(geo)) throw new ArgumentException("Revit does not accept this geometry for a DirectShape type.");
            dst.SetShape(geo);
            string fam = Str(p, "family_name");
            if (fam != null)
            {
                if (!dst.CanChangeFamilyName()) throw new ArgumentException("This DirectShape type cannot take a family name.");
                dst.SetFamilyName(fam);
            }
            typeCreated = true;
        }
        else if (Has(p, "family_name")) throw new ArgumentException("'family_name' goes with type_name.");

        var ids = new List<long>();
        if (dst != null)
        {
            var lib = DirectShapeLibrary.GetDirectShapeLibrary(doc);
            string defId = "RevitMcp:" + dst.UniqueId;
            if (!lib.ContainsType(defId)) lib.AddDefinitionType(defId, dst.Id);
            foreach (var pt in at)
            {
                var tr = Transform.CreateTranslation(pt).Multiply(Transform.CreateRotation(XYZ.BasisZ, rot));
                var ds = DirectShape.CreateElementInstance(doc, dst.Id, catId, defId, tr);
                ds.SetTypeId(dst.Id);
                ds.ApplicationId = AppId; ds.ApplicationDataId = name;
                ds.SetName(name);
                if (comment != null) c.SetBuiltinText(ds, "ALL_MODEL_INSTANCE_COMMENTS", comment);
                ids.Add(ds.Id.Value);
            }
        }
        else
        {
            var tr = Transform.CreateTranslation(at[0]).Multiply(Transform.CreateRotation(XYZ.BasisZ, rot));
            var ds = DirectShape.CreateElement(doc, catId);
            if (!ds.IsValidShape(geo)) throw new ArgumentException("Revit does not accept this geometry for a DirectShape.");
            ds.ApplicationId = AppId; ds.ApplicationDataId = name;
            if (tr.IsIdentity) ds.SetShape(geo);
            else
            {
                var lib = DirectShapeLibrary.GetDirectShapeLibrary(doc);
                string defId = "RevitMcp:geo:" + Guid.NewGuid().ToString("N");
                lib.AddDefinition(defId, geo);
                ds.SetShape(DirectShape.CreateGeometryInstance(doc, defId, tr));
            }
            ds.SetName(name);
            if (comment != null) c.SetBuiltinText(ds, "ALL_MODEL_INSTANCE_COMMENTS", comment);
            ids.Add(ds.Id.Value);
        }
        doc.Regenerate();
        var first = doc.GetElement(new ElementId(ids[0]));
        var bb = first.get_BoundingBox(null);
        return new
        {
            name, category = cat.ToString(), source = source != null ? IOPath.GetFileName(source) : null,
            type = dst?.Name, typeId = dst?.Id.Value, typeCreated, created = ids.Count, ids,
            geometryObjects = geo?.Count,
            firstBox = bb == null ? null : new { min = U.Xyz(bb.Min), max = U.Xyz(bb.Max) },
        };
    }
}
