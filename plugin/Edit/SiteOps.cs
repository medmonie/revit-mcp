using Autodesk.Revit.DB.Architecture;

namespace RevitMcpBridge;

/// <summary>Phase 25 (gap G23): toposolid contour settings per type, split, simplify, conversion of a legacy topography
/// surface, excavation by elements and site settings (Revit 2027), and reloading topography links. Every elevation,
/// interval and choice is the engineer's, as given.</summary>
internal static class SiteOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["toposolid_contours_set"] = ContoursSet;
        ops["toposolid_split"] = Split;
        ops["toposolid_simplify"] = Simplify;
        ops["toposolid_from_surface"] = FromSurface;
        ops["toposolid_excavate"] = Excavate;
        ops["toposolid_settings_set"] = SettingsSet;
        ops["topography_link_reload"] = LinkReload;
        ops["toposolid_import"] = Import;
    }

    internal static Toposolid TopoOf(Document doc, Obj p, string key = "toposolid") =>
        Find.Elem(doc, NeedId(p, key)) as Toposolid ?? throw new ArgumentException($"'{key}' must be a toposolid id (site_topography lists them).");

    /// <summary>A contour line subcategory of Toposolids (or Topography) by name; default "Secondary Contours".</summary>
    private static ElementId Sub(Document doc, string name)
    {
        var all = new List<Category>();
        foreach (var bic in new[] { BuiltInCategory.OST_Toposolid, BuiltInCategory.OST_Topography })
        {
            var cat = Category.GetCategory(doc, bic);
            if (cat != null) foreach (Category s in cat.SubCategories) all.Add(s);
        }
        var hit = all.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        return hit?.Id ?? throw new ArgumentException($"No toposolid line subcategory '{name}'. Available: {string.Join(", ", all.Select(s => s.Name).Distinct())}.");
    }

    /// <summary>A toposolid type's contour settings: add single contours or ranges, optionally clearing the existing ones.</summary>
    private static object ContoursSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = (ToposolidType)c.Editable(Find.TypeOf(doc, NeedRef(p, "type"), null, typeof(ToposolidType)));
        if (Str(p, "duplicate_as") is string nn) t = (ToposolidType)t.Duplicate(nn);
        var cs = t.GetContourSetting();
        int removed = 0;
        if (Flag(p, "clear", false))
            foreach (var it in cs.GetContourSettingItems().ToList()) { cs.RemoveItem(it); removed++; }
        int added = 0;
        foreach (var o in ObjList(p, "contours", 100, false))
        {
            var sub = Sub(doc, Str(o, "subcategory") ?? "Secondary Contours");
            if (Has(o, "elevation")) cs.AddSingleContour(U.Len(o, "elevation", 0), sub);
            else
            {
                double start = U.Len(o, "start", 0), step = U.Len(o, "step", 0);
                if (step <= 0) throw new ArgumentException("A contour range needs step > 0.");
                if (!Has(o, "stop")) throw new ArgumentException("A contour range needs start, stop and step (Revit takes no open-ended range).");
                double stop = U.Len(o, "stop", 0);
                if (stop <= start) throw new ArgumentException("A contour range needs stop > start.");
                cs.AddContourRange(start, stop, step, sub);
            }
            added++;
        }
        if (added == 0 && removed == 0 && !Has(p, "duplicate_as")) throw new ArgumentException("Give contours (and / or clear: true).");
#if !REVIT2024
        t.SetContourSettting(cs);
#endif
        return new { removed, added, type = SiteRead.TypeRow(doc, t) };
    }

    /// <summary>Split a toposolid by closed loops drawn on its sketch plane.</summary>
    private static object Split(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var topo = (Toposolid)c.Editable(TopoOf(doc, p));
        double z = (doc.GetElement(topo.LevelId) as Level)?.Elevation ?? 0;
        var raw = NeedArr(p, "loops", 50);
        bool many = raw.Count > 0 && raw[0] is List<object> f && f.Count > 0 && f[0] is List<object> inner && inner.Count > 0 && inner[0] is List<object>;
        var loops = many ? raw.Select((l, i) => EditContext.Loop(l, $"loops {i + 1}", z)).ToList() : new List<CurveLoop> { EditContext.Loop(raw, "loops", z) };
        IList<ElementId> ids;
        try { ids = topo.Split(loops); }
        catch (Exception ex) { throw new ArgumentException($"Revit refused the split: {ex.Message} (loops must be closed, inside the toposolid's outline)."); }
        doc.Regenerate();
        return new { toposolid = topo.Id.Value, created = ids.Count, ids = ids.Select(i => i.Value).ToList() };
    }

    private static object Simplify(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var topo = (Toposolid)c.Editable(TopoOf(doc, p));
        double pc = NeedDbl(p, "keep");
        if (pc <= 0 || pc >= 1) throw new ArgumentException("keep: the share of inner points to keep, > 0 and < 1 (e.g. 0.5).");
        int before = topo.GetSlabShapeEditor()?.SlabShapeVertices?.Size ?? -1;
        topo.Simplify(pc);
        doc.Regenerate();
        int after = topo.GetSlabShapeEditor()?.SlabShapeVertices?.Size ?? -1;
        return new { toposolid = topo.Id.Value, pointsBefore = before, pointsAfter = after };
    }

    /// <summary>A toposolid from a legacy topography surface (the surface stays; the toposolid is new).</summary>
    private static object FromSurface(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var surf = Find.Elem(doc, NeedId(p, "surface")) as TopographySurface ?? throw new ArgumentException("'surface' must be a topography surface id.");
        var level = Find.NeedLevel(doc, p);
        var type = ArchBuildOps.TypeOrFirst<ToposolidType>(doc, p, "type", "toposolid");
        var topo = Toposolid.CreateFromTopographySurface(doc, surf.Id, type.Id, level.Id);
        doc.Regenerate();
        return new { id = topo.Id.Value, surface = surf.Id.Value, type = type.Name, level = level.Name };
    }

    /// <summary>Revit 2027: excavate a toposolid by elements (floors, walls, pads, generic models ...), or remove that.</summary>
    private static object Excavate(EditContext c, Obj p)
    {
#if REVIT2024
        throw new InvalidOperationException("toposolid_excavate needs Revit 2027 (Toposolid.ExcavateBy is new in the 2025 API).");
        // parameters read on Revit 2027 only: toposolid, by, remove
#else
        var doc = c.Doc;
        var topo = (Toposolid)c.Editable(TopoOf(doc, p));
        bool remove = Flag(p, "remove", false);
        var rows = new List<object>();
        foreach (var id in Ids(p, "by", 500))
        {
            Find.Elem(doc, id);
            if (remove) topo.RemoveExcavationBy(id);
            else
            {
                if (!topo.CanBeExcavatedBy(id)) throw new ArgumentException($"Element {id.Value} cannot excavate this toposolid (it must touch it, and be a supported category).");
                topo.ExcavateBy(id);
            }
            rows.Add(id.Value);
        }
        if (rows.Count == 0) throw new ArgumentException("Give by: element ids.");
        doc.Regenerate();
        return new { toposolid = topo.Id.Value, action = remove ? "excavation removed" : "excavated", by = rows, intersections = SiteRead.Intersections(doc, topo) };
#endif
    }

    /// <summary>Revit 2027: project-wide toposolid settings (smoothed surface display, cut / void stability).</summary>
    private static object SettingsSet(EditContext c, Obj p)
    {
#if REVIT2024
        throw new InvalidOperationException("toposolid_settings_set needs Revit 2027 (smoothed surface and cut void stability are new in the 2025 / 2026 API).");
        // parameters read on Revit 2027 only: smoothed_surface, cut_void_stability
#else
        var doc = c.Doc;
        var changed = new List<string>();
        if (Bool(p, "smoothed_surface") is bool sm) { Toposolid.SetSmoothedSurface(doc, sm); changed.Add("smoothed_surface"); }
        if (Bool(p, "cut_void_stability") is bool cv) { Toposolid.SetCutVoidStability(doc, cv); changed.Add("cut_void_stability"); }
        if (changed.Count == 0) throw new ArgumentException("Give smoothed_surface and / or cut_void_stability.");
        return new { changed, smoothedSurface = Toposolid.IsSmoothedSurfaceEnabled(doc), cutVoidStability = Toposolid.IsCutVoidStabilityEnabled(doc) };
#endif
    }

    /// <summary>Reload topography links (Revit's linked civil surfaces); the API cannot create one.</summary>
    private static object LinkReload(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var types = new FilteredElementCollector(doc).OfClass(typeof(TopographyLinkType)).Cast<TopographyLinkType>().ToList();
        if (Str(p, "link") is string s) types = types.Where(t => string.Equals(t.Name, s, StringComparison.OrdinalIgnoreCase) || t.Id.Value.ToString(CultureInfo.InvariantCulture) == s).ToList();
        if (types.Count == 0) throw new ArgumentException(Has(p, "link") ? $"No topography link '{Str(p, "link")}'." : "The model has no topography link (the API cannot create one: link it in Revit, Insert > Link Topography, or bring the surface in with toposolid_import from a LandXML or points file).");
        var rows = new List<object>();
        foreach (var t in types)
        {
            var r = t.Reload();
            rows.Add(new { name = t.Name, result = r?.LoadResult.ToString() });
        }
        return new { reloaded = rows };
    }

    // ---------------------------------------------------------------- surface from a survey file (0.65)

    /// <summary>Survey points from a LandXML surface (P elements: northing easting elevation) or a points file
    /// (CSV / TXT, one point per line in the column order given). Values in the file's unit.</summary>
    private static List<XYZ> ReadSurvey(Obj p, string file, out string source, out string unit)
    {
        var pts = new List<XYZ>();
        string ext = IOPath.GetExtension(file).ToLowerInvariant();
        unit = Str(p, "unit");
        if (ext == ".xml" || ext == ".landxml")
        {
            var x = System.Xml.Linq.XDocument.Load(file);
            var ns = x.Root?.Name.Namespace ?? System.Xml.Linq.XNamespace.None;
            var surfaces = x.Descendants(ns + "Surface").ToList();
            if (surfaces.Count == 0) throw new ArgumentException("The LandXML file has no Surface.");
            string want = Str(p, "surface");
            var surf = want == null
                ? (surfaces.Count == 1 ? surfaces[0] : throw new ArgumentException($"The file has {surfaces.Count} surfaces: give 'surface' ({string.Join(", ", surfaces.Select(sf => (string)sf.Attribute("name")))})."))
                : surfaces.FirstOrDefault(sf => string.Equals((string)sf.Attribute("name"), want, StringComparison.OrdinalIgnoreCase))
                  ?? throw new ArgumentException($"No surface '{want}'. Surfaces: {string.Join(", ", surfaces.Select(sf => (string)sf.Attribute("name")))}.");
            if (unit == null)
            {
                var u = x.Descendants(ns + "Units").SelectMany(e => e.Elements()).FirstOrDefault();
                string lu = ((string)u?.Attribute("linearUnit") ?? "").ToLowerInvariant();
                unit = lu == "meter" ? "m" : lu == "millimeter" ? "mm" : lu == "centimeter" ? "cm" : lu == "foot" ? "ft" : lu == "ussurveyfoot" ? "us_ft"
                    : throw new ArgumentException("The LandXML file does not name its linear unit: give 'unit' (m, mm, cm, ft or us_ft).");
            }
            foreach (var e in surf.Descendants(ns + "P"))
            {
                var v = ((string)e).Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (v.Length < 3) continue;
                double n = double.Parse(v[0], CultureInfo.InvariantCulture), east = double.Parse(v[1], CultureInfo.InvariantCulture), z = double.Parse(v[2], CultureInfo.InvariantCulture);
                pts.Add(new XYZ(east, n, z));   // LandXML points are northing, easting, elevation
            }
            source = "LandXML surface " + (string)surf.Attribute("name");
        }
        else
        {
            if (unit == null) throw new ArgumentException("A points file does not say its unit: give 'unit' (m, mm, cm, ft or us_ft).");
            string order = Choice(p, "order", "xyz", "xyz", "yxz", "pxyz", "pyxz");
            int skip = Int(p, "skip_lines", 0, 0, 1000);
            int line = 0;
            foreach (var raw in File.ReadLines(file))
            {
                line++;
                if (line <= skip || string.IsNullOrWhiteSpace(raw) || raw.TrimStart().StartsWith("#")) continue;
                var v = raw.Split(new[] { ',', ';', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                int o = order.StartsWith("p") ? 1 : 0;
                if (v.Length < o + 3) throw new ArgumentException($"Line {line}: expected {(o == 1 ? "id, " : "")}three numbers, got '{raw.Trim()}'.");
                if (!double.TryParse(v[o], NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
                    || !double.TryParse(v[o + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double b)
                    || !double.TryParse(v[o + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out double z))
                {
                    if (pts.Count == 0) continue;   // a header line
                    throw new ArgumentException($"Line {line}: not numbers: '{raw.Trim()}'.");
                }
                pts.Add(order.EndsWith("yxz") ? new XYZ(b, a, z) : new XYZ(a, b, z));
            }
            source = "points file (" + order + ")";
        }
        return pts;
    }

    private static double FeetPer(string unit) => unit switch
    {
        "m" => 1 / 0.3048, "mm" => 1 / 304.8, "cm" => 1 / 30.48, "ft" => 1.0, "us_ft" => 1200.0 / 3937.0 / 0.3048,
        _ => throw new ArgumentException("'unit' must be m, mm, cm, ft or us_ft."),
    };

    /// <summary>A toposolid from a surveyor's LandXML surface or points file: the route the API offers in place of a
    /// topography link (which only Revit's Insert > Link Topography can create).</summary>
    private static object Import(EditContext c, Obj p)
    {
        var doc = c.Doc;
        // Same rule as every other path a request names: full path, allowed_roots.txt, no device paths, no links.
        string file = EditContext.FullPath(NeedStr(p, "file"), "file");
        if (!File.Exists(file)) throw new ArgumentException($"'file' must be the full path of an existing file: {file}");
        var raw = ReadSurvey(p, file, out string source, out string unit);
        int max = Int(p, "max_points", 20000, 3, 100000);
        if (raw.Count < 3) throw new ArgumentException($"Found {raw.Count} point(s) in the file; a toposolid needs at least 3.");
        if (raw.Count > max) throw new ArgumentException($"The file has {raw.Count} points, above max_points ({max}). Raise max_points or thin the survey first.");
        double k = FeetPer(unit);
        string coords = Choice(p, "coordinates", "shared", "shared", "internal");
        // ProjectLocation is placed like an instance: its transform takes shared coordinates to the model's internal ones.
        var toInternal = coords == "shared" ? doc.ActiveProjectLocation.GetTotalTransform() : Transform.Identity;
        var pts = raw.Select(q => toInternal.OfPoint(new XYZ(q.X * k, q.Y * k, q.Z * k))).ToList();
        var dup = pts.GroupBy(q => (Math.Round(q.X, 4), Math.Round(q.Y, 4))).Where(g => g.Count() > 1).ToList();
        if (dup.Count > 0)
        {
            if (!Flag(p, "drop_duplicates", false)) throw new ArgumentException($"{dup.Count} plan positions appear more than once (first at {U.Out(dup[0].First().X)}, {U.Out(dup[0].First().Y)}). Pass drop_duplicates: true to keep the first of each.");
            pts = pts.GroupBy(q => (Math.Round(q.X, 4), Math.Round(q.Y, 4))).Select(g => g.First()).ToList();
        }
        var level = Find.NeedLevel(doc, p);
        var type = ArchBuildOps.TypeOrFirst<ToposolidType>(doc, p, "type", "toposolid");
        Toposolid topo;
        try { topo = Toposolid.Create(doc, pts, type.Id, level.Id); }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex) { throw new ArgumentException("Revit could not build the toposolid from these points: " + ex.Message); }
        if (Str(p, "name") is string nm) topo.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set(nm);
        doc.Regenerate();
        var bb = topo.get_BoundingBox(null);
        return new
        {
            id = topo.Id.Value, source, file = IOPath.GetFileName(file), unit, coordinates = coords, points = pts.Count, type = type.Name, level = level.Name,
            extent = bb == null ? null : new { min = U.Xyz(bb.Min), max = U.Xyz(bb.Max) },
            note = "Extent in the model's internal coordinates. Unlike a topography link, the toposolid does not update when the survey changes: import again.",
        };
    }
}
