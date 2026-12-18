using Autodesk.Revit.DB.Analysis;

namespace RevitMcpBridge;

/// <summary>Roadmap phase 24 (0.46.0, gaps G1 to G5): coordination view control. Section box and camera of 3D views,
/// temporary isolate and hide, workset and link visibility per view, default workset visibility, analysis results shown
/// with Revit's Analysis Visualization Framework (values given by the engineer, never computed here) and the site
/// location. Every value comes from the request.</summary>
internal static class CoordViewOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["view_3d_set"] = View3dSet;
        ops["view_temporary"] = ViewTemporary;
        ops["view_visibility_set"] = ViewVisibilitySet;
        ops["workset_default_visibility_set"] = WorksetDefaultVisibilitySet;
        ops["analysis_display"] = AnalysisDisplay;
        ops["analysis_display_clear"] = AnalysisDisplayClear;
        ops["site_location_set"] = SiteLocationSet;
    }

    // ------------------------------------------------------------------ helpers

    internal static View3D View3dOf(Document doc, Obj p)
    {
        var v = Find.ViewOrActive(doc, p);
        return v as View3D ?? throw new ArgumentException($"View '{v.Name}' is not a 3D view.");
    }

    /// <summary>The box around elements (model coordinates), grown by a margin.</summary>
    internal static BoundingBoxXYZ BoxAround(Document doc, IEnumerable<ElementId> ids, double margin)
    {
        XYZ lo = null, hi = null;
        foreach (var id in ids)
        {
            var bb = Find.Elem(doc, id).get_BoundingBox(null);
            if (bb == null) continue;
            var a = bb.Transform.OfPoint(bb.Min); var b = bb.Transform.OfPoint(bb.Max);
            var mn = new XYZ(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
            var mx = new XYZ(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
            lo = lo == null ? mn : new XYZ(Math.Min(lo.X, mn.X), Math.Min(lo.Y, mn.Y), Math.Min(lo.Z, mn.Z));
            hi = hi == null ? mx : new XYZ(Math.Max(hi.X, mx.X), Math.Max(hi.Y, mx.Y), Math.Max(hi.Z, mx.Z));
        }
        if (lo == null) throw new ArgumentException("None of those elements has a bounding box.");
        var m = new XYZ(margin, margin, margin);
        return new BoundingBoxXYZ { Min = lo - m, Max = hi + m };
    }

    private static BoundingBoxXYZ BoxOf(Obj box, string what)
    {
        var a = U.Pt(box.TryGetValue("min", out var mn) ? mn : throw new ArgumentException($"'{what}' needs min and max."), what + ".min");
        var b = U.Pt(box.TryGetValue("max", out var mx) ? mx : throw new ArgumentException($"'{what}' needs min and max."), what + ".max");
        var lo = new XYZ(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        var hi = new XYZ(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
        if (hi.X - lo.X < 1e-6 || hi.Y - lo.Y < 1e-6 || hi.Z - lo.Z < 1e-6) throw new ArgumentException($"'{what}' is empty in at least one direction.");
        return new BoundingBoxXYZ { Min = lo, Max = hi };
    }

    internal static Obj BoxOut(BoundingBoxXYZ bb)
    {
        var a = bb.Transform.OfPoint(bb.Min); var b = bb.Transform.OfPoint(bb.Max);
        return new Obj { ["min"] = U.Xyz(new XYZ(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z))),
                         ["max"] = U.Xyz(new XYZ(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z))) };
    }

    private static double[] Dir(XYZ v) => new[] { Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6) };

    // ------------------------------------------------------------------ G1 section box and camera

    private static object View3dSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var v = View3dOf(doc, p);
        if (v.IsTemplate) throw new ArgumentException("Give a 3D view, not a view template.");
        bool boxGiven = Has(p, "section_box"), aroundGiven = Has(p, "around");
        bool camera = Has(p, "eye") || Has(p, "target");
        bool? off = Bool(p, "section_box_off");
        bool? lockIt = Bool(p, "lock");
        if (!boxGiven && !aroundGiven && off == null && !camera && lockIt == null && !Has(p, "zoom"))
            throw new ArgumentException("Give section_box, around, section_box_off, eye and target, lock or zoom.");
        if (boxGiven && aroundGiven) throw new ArgumentException("Give 'section_box' or 'around', not both.");
        if (off == true && (boxGiven || aroundGiven)) throw new ArgumentException("section_box_off cannot go with section_box or around.");
        if (v.IsLocked && (camera || boxGiven || aroundGiven) && lockIt != false)
            throw new ArgumentException($"3D view '{v.Name}' is locked. Give lock: false to unlock it first.");

        if (lockIt == false && v.IsLocked) v.Unlock();
        BoundingBoxXYZ box = null;
        if (boxGiven) box = BoxOf(Sub(p, "section_box"), "section_box");
        else if (aroundGiven) box = BoxAround(doc, Ids(p, "around", 2000), U.Len(p, "margin", 0));
        if (box != null)
        {
            v.SetSectionBox(box);
            v.IsSectionBoxActive = true;
        }
        if (off == true) v.IsSectionBoxActive = false;

        if (camera)
        {
            if (!Has(p, "eye") || !Has(p, "target")) throw new ArgumentException("A camera needs both eye and target.");
            var eye = U.NeedPt(p, "eye"); var target = U.NeedPt(p, "target");
            var fwd = target - eye;
            if (fwd.GetLength() < 1e-6) throw new ArgumentException("eye and target are the same point.");
            fwd = fwd.Normalize();
            var upHint = Has(p, "up") ? U.Pt(p["up"], "up", 0) : XYZ.BasisZ;
            if (upHint.GetLength() < 1e-9) throw new ArgumentException("'up' is a zero vector.");
            // up must be at right angles to the forward direction: keep its plane, drop the forward part
            var up = upHint.Normalize() - fwd.Multiply(upHint.Normalize().DotProduct(fwd));
            if (up.GetLength() < 1e-6) throw new ArgumentException("'up' is parallel to the view direction; give another up.");
            v.SetOrientation(new ViewOrientation3D(eye, up.Normalize(), fwd));
        }
        if (lockIt == true && !v.IsLocked)
        {
            if (v.IsPerspective) throw new ArgumentException("Revit locks only isometric (orthographic) 3D views.");
            v.SaveOrientationAndLock();
        }

        // zoom (UI only) after the transaction: to the box set here, a box given, or the elements around
        if (Has(p, "zoom") && !(p["zoom"] is bool zb && !zb))
        {
            BoundingBoxXYZ zbox = p["zoom"] is Obj zo ? BoxOf(zo, "zoom") : box;
            if (zbox == null) throw new ArgumentException("zoom: true needs section_box or around; or give zoom as {min, max}.");
            var viewId = v.Id; var ui = c.UiDoc;
            c.Defer(() =>
            {
                if (ui.ActiveView?.Id != viewId) ui.ActiveView = (View)ui.Document.GetElement(viewId);
                var uv = ui.GetOpenUIViews().FirstOrDefault(x => x.ViewId == viewId);
                uv?.ZoomAndCenterRectangle(zbox.Min, zbox.Max);
            });
        }

        var o = new Obj { ["view"] = v.Name, ["id"] = v.Id.Value, ["sectionBoxActive"] = v.IsSectionBoxActive, ["locked"] = v.IsLocked, ["perspective"] = v.IsPerspective };
        if (v.IsSectionBoxActive) o["sectionBox"] = BoxOut(v.GetSectionBox());
        var or = v.GetOrientation();
        o["eye"] = U.Xyz(or.EyePosition); o["forward"] = Dir(or.ForwardDirection); o["up"] = Dir(or.UpDirection);
        return o;
    }

    // ------------------------------------------------------------------ G2 temporary isolate and hide

    private static object ViewTemporary(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var v = Find.ViewOrActive(doc, p);
        string mode = Choice(p, "mode", null, "isolate", "hide", "reset");
        if (mode == "reset")
        {
            bool was = v.IsInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
            v.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
            return new { view = v.Name, mode, wasActive = was };
        }
        bool hasIds = Has(p, "ids"), hasCats = Has(p, "categories");
        if (hasIds == hasCats) throw new ArgumentException("Give 'ids' or 'categories' (one of them).");
        int n;
        if (hasIds)
        {
            var ids = Ids(p, "ids", 5000).Where(id => doc.GetElement(id) != null).ToList();
            if (ids.Count == 0) throw new ArgumentException("None of those ids exist in this model.");
            if (mode == "isolate") v.IsolateElementsTemporary(ids); else v.HideElementsTemporary(ids);
            n = ids.Count;
        }
        else
        {
            var cats = Find.Cats(doc, p, "categories").Select(b => new ElementId(b)).ToList();
            if (mode == "isolate") v.IsolateCategoriesTemporary(cats); else v.HideCategoriesTemporary(cats);
            n = cats.Count;
        }
        return new { view = v.Name, mode, by = hasIds ? "elements" : "categories", count = n,
                     active = v.IsInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate),
                     note = "Temporary hide / isolate is not saved with the model; mode reset (or Revit's Reset Temporary Hide/Isolate) ends it." };
    }

    // ------------------------------------------------------------------ G3 worksets and links per view

    private static View ViewOrTemplate(Document doc, string name)
    {
        var t = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
            .FirstOrDefault(x => x.IsTemplate && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return t ?? Find.ViewOf(doc, name);
    }

    internal static Workset WorksetNamed(Document doc, string name)
    {
        var all = new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).ToWorksets();
        return all.FirstOrDefault(w => w.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
               ?? throw new ArgumentException($"No workset '{name}'. Worksets: {string.Join(", ", all.Select(w => w.Name))}.");
    }

    private static object ViewVisibilitySet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var views = Has(p, "views") ? StrList(p, "views", 500).Select(n => ViewOrTemplate(doc, n)).ToList()
                  : new List<View> { Has(p, "view") ? ViewOrTemplate(doc, NeedRef(p, "view")) : Find.ViewOrActive(doc, p) };
        var ws = Has(p, "worksets") ? Sub(p, "worksets") : null;
        var links = Has(p, "links") ? Sub(p, "links") : null;
        var reset = StrList(p, "links_reset", 200, required: false);
        if (ws == null && links == null && (reset == null || reset.Count == 0)) throw new ArgumentException("Give worksets, links or links_reset.");
        if (ws != null && !doc.IsWorkshared) throw new ArgumentException("This model is not workshared, so it has no worksets.");

        var wsPlan = new List<(Workset w, WorksetVisibility vis)>();
        if (ws != null)
            foreach (var kv in ws)
            {
                string s = Text(kv.Value)?.ToLowerInvariant();
                var vis = s == "visible" || s == "show" ? WorksetVisibility.Visible
                        : s == "hidden" || s == "hide" ? WorksetVisibility.Hidden
                        : s == "use_global" ? WorksetVisibility.UseGlobalSetting
                        : throw new ArgumentException($"worksets.{kv.Key}: give visible, hidden or use_global.");
                wsPlan.Add((WorksetNamed(doc, kv.Key), vis));
            }

        var linkPlan = new List<(ElementId id, string name, RevitLinkGraphicsSettings s)>();
        if (links != null)
            foreach (var kv in links)
            {
                var inst = LinkScope.Resolve(doc, kv.Key);
                var spec = kv.Value as Obj ?? throw new ArgumentException($"links.{kv.Key} must be an object with mode.");
                string mode = Choice(spec, "mode", null, "by_host_view", "by_linked_view");
                var s = new RevitLinkGraphicsSettings();
                if (mode == "by_host_view") s.LinkVisibilityType = LinkVisibility.ByHostView;
                else
                {
                    var linkDoc = inst.GetLinkDocument() ?? throw new ArgumentException($"Link '{kv.Key}' is not loaded.");
                    string lv = NeedRef(spec, "linked_view");
                    var lview = new FilteredElementCollector(linkDoc).OfClass(typeof(View)).Cast<View>()
                        .FirstOrDefault(x => !x.IsTemplate && x.Name.Equals(lv, StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException($"Link '{kv.Key}' has no view named '{lv}'.");
                    s.LinkVisibilityType = LinkVisibility.ByLinkView;
                    s.LinkedViewId = lview.Id;
                }
                bool perType = Flag(spec, "all_instances", false);
                linkPlan.Add((perType ? inst.GetTypeId() : inst.Id, inst.Name, s));
            }
        var resetIds = (reset ?? new List<string>()).Select(n => (n, LinkScope.Resolve(doc, n).Id)).ToList();

        var rows = new List<Obj>();
        foreach (var v in views)
        {
            if (!v.IsTemplate && v.ViewTemplateId != ElementId.InvalidElementId)
                c.Warn($"view '{v.Name}' uses view template '{doc.GetElement(v.ViewTemplateId)?.Name}': if the template controls V/G overrides, change the template instead.");
            foreach (var (w, vis) in wsPlan) v.SetWorksetVisibility(w.Id, vis);
            foreach (var (id, _, s) in linkPlan) v.SetLinkOverrides(id, s);
            foreach (var (_, id) in resetIds) v.RemoveLinkOverrides(id);
            rows.Add(new Obj
            {
                ["view"] = v.Name, ["template"] = v.IsTemplate,
                ["worksets"] = wsPlan.Select(x => new { workset = x.w.Name, visibility = v.GetWorksetVisibility(x.w.Id).ToString() }).ToList(),
                ["links"] = linkPlan.Select(x => new { link = x.name, mode = x.s.LinkVisibilityType.ToString() }).ToList(),
            });
        }
        return new { views = rows.Count, items = rows, linksReset = resetIds.Select(r => r.n).ToList() };
    }

    private static object WorksetDefaultVisibilitySet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        if (!doc.IsWorkshared) throw new ArgumentException("This model is not workshared, so it has no worksets.");
        var ws = Sub(p, "worksets");
        if (ws.Count == 0) throw new ArgumentException("worksets is empty.");
        var settings = WorksetDefaultVisibilitySettings.GetWorksetDefaultVisibilitySettings(doc);
        var rows = new List<object>();
        foreach (var kv in ws)
        {
            bool show = kv.Value is bool b ? b : throw new ArgumentException($"worksets.{kv.Key} must be true (visible in all views) or false.");
            var w = WorksetNamed(doc, kv.Key);
            settings.SetWorksetVisibility(w.Id, show);
            rows.Add(new { workset = w.Name, visibleByDefault = settings.IsWorksetVisible(w.Id) });
        }
        return new { items = rows, note = "This is the workset's 'Visible in all views' setting; views with their own workset visibility keep it." };
    }

    // ------------------------------------------------------------------ G4 analysis visualization (AVF)

    private static object AnalysisDisplay(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var v = Find.ViewOrActive(doc, p);
        if (v.IsTemplate) throw new ArgumentException("Give a view, not a view template.");
        string result = NeedStr(p, "name");
        string unit = Str(p, "unit") ?? "";
        string description = Str(p, "description") ?? result;
        bool hasPts = Has(p, "points"), hasEl = Has(p, "elements");
        if (hasPts == hasEl) throw new ArgumentException("Give 'points' ([{at, value}]) or 'elements' ([{id, value}]).");

        var sfm = SpatialFieldManager.GetSpatialFieldManager(v) ?? SpatialFieldManager.CreateSpatialFieldManager(v, 1);
        if (sfm.NumberOfMeasurements != 1)
            throw new ArgumentException($"View '{v.Name}' already holds analysis results with {sfm.NumberOfMeasurements} measurements. Run analysis_display_clear first.");
        // one registered result per name
        int schemaIndex = -1;
        foreach (int i in sfm.GetRegisteredResults())
            if (sfm.GetResultSchema(i).Name == result) { schemaIndex = i; break; }
        if (schemaIndex < 0)
        {
            var schema = new AnalysisResultSchema(result, description);
            if (unit.Length > 0) schema.SetUnits(new List<string> { unit }, new List<double> { 1.0 });
            schemaIndex = sfm.RegisterResult(schema);
        }

        int primitives = 0, values = 0;
        var valueList = new List<double>();
        if (hasPts)
        {
            var pts = new List<XYZ>(); var vals = new List<ValueAtPoint>();
            foreach (var item in ObjList(p, "points", 20000))
            {
                pts.Add(U.Pt(item.TryGetValue("at", out var at) ? at : throw new ArgumentException("Each point needs 'at'."), "points.at"));
                double val = NeedDbl(item, "value");
                vals.Add(new ValueAtPoint(new List<double> { val })); valueList.Add(val);
            }
            int idx = sfm.AddSpatialFieldPrimitive();
            sfm.UpdateSpatialFieldPrimitive(idx, new FieldDomainPointsByXYZ(pts), new FieldValues(vals), schemaIndex);
            primitives = 1; values = pts.Count;
        }
        else
        {
            var opt = new Options { ComputeReferences = true };
            foreach (var item in ObjList(p, "elements", 2000))
            {
                var e = Find.Elem(doc, NeedId(item, "id"));
                double val = NeedDbl(item, "value");
                string facesWanted = Choice(item, "faces", "top", "top", "all");
                int faces = 0, hidden = 0;
                foreach (var face in Faces(e, opt))
                {
                    if (face.Reference == null) continue;
                    if (facesWanted == "top" && !(face is PlanarFace pf && pf.FaceNormal.Z > 0.7)) continue;
                    var bb = face.GetBoundingBox();
                    var uvs = new List<UV> { bb.Min, bb.Max, new UV(bb.Min.U, bb.Max.V), new UV(bb.Max.U, bb.Min.V), (bb.Min + bb.Max) / 2 };
                    int idx;
                    try { idx = sfm.AddSpatialFieldPrimitive(face.Reference); }
                    catch (Autodesk.Revit.Exceptions.ArgumentException)
                    {
                        // Revit takes only faces it draws in this view (hidden, temporarily hidden or cut away: refused)
                        hidden++; continue;
                    }
                    sfm.UpdateSpatialFieldPrimitive(idx, new FieldDomainPointsByUV(uvs),
                        new FieldValues(uvs.Select(_ => new ValueAtPoint(new List<double> { val })).ToList()), schemaIndex);
                    primitives++; faces++; values += uvs.Count;
                }
                if (faces == 0 && hidden > 0)
                    throw new ArgumentException($"Element {e.Id.Value} is not visible in view '{v.Name}' (hidden, temporarily hidden or outside the section box), so Revit cannot colour its faces there.");
                if (faces == 0) c.Warn($"element {e.Id.Value} has no {(facesWanted == "top" ? "upward " : "")}faces to colour.");
                else if (hidden > 0) c.Warn($"element {e.Id.Value}: {hidden} face(s) not drawn in the view were skipped.");
                valueList.Add(val);
            }
        }

        // display style: an existing one by name, or a new one the request describes
        if (Has(p, "style"))
        {
            var st = Sub(p, "style");
            string sname = NeedStr(st, "name");
            var existing = new FilteredElementCollector(doc).OfClass(typeof(AnalysisDisplayStyle)).Cast<AnalysisDisplayStyle>()
                .FirstOrDefault(a => a.Name.Equals(sname, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
            {
                string kind = Choice(st, "kind", hasPts ? "markers" : "colored_surface", "colored_surface", "markers");
                var colors = new AnalysisDisplayColorSettings();
                if (Has(st, "min_color")) colors.MinColor = ColorOf(Arr(st, "min_color", 3), "style.min_color");
                if (Has(st, "max_color")) colors.MaxColor = ColorOf(Arr(st, "max_color", 3), "style.max_color");
                var legend = new AnalysisDisplayLegendSettings { ShowLegend = Flag(st, "legend", true), ShowUnits = true, ShowDataDescription = true };
                if (kind == "markers")
                {
                    var mk = new AnalysisDisplayMarkersAndTextSettings { TextLabelType = Flag(st, "labels", true) ? AnalysisDisplayStyleMarkerTextLabelType.ShowAll : AnalysisDisplayStyleMarkerTextLabelType.ShowNone };
                    if (Has(st, "marker_size")) mk.MarkerSize = U.Len(st, "marker_size", 0.1);
                    existing = AnalysisDisplayStyle.CreateAnalysisDisplayStyle(doc, sname, mk, colors, legend);
                }
                else
                {
                    var cs = new AnalysisDisplayColoredSurfaceSettings { ShowGridLines = Flag(st, "grid_lines", false) };
                    existing = AnalysisDisplayStyle.CreateAnalysisDisplayStyle(doc, sname, cs, colors, legend);
                }
            }
            v.AnalysisDisplayStyleId = existing.Id;
        }
        else if (v.AnalysisDisplayStyleId == ElementId.InvalidElementId)
            c.Warn("the view has no analysis display style, so Revit draws the results with its default; give 'style' to choose one.");

        return new { view = v.Name, result, unit, primitives, values, min = valueList.Count > 0 ? valueList.Min() : 0, max = valueList.Count > 0 ? valueList.Max() : 0,
                     displayStyle = doc.GetElement(v.AnalysisDisplayStyleId)?.Name,
                     note = "Analysis results are view-only graphics: Revit does not save them with the model. The display style is a model element." };
    }

    private static IEnumerable<Face> Faces(Element e, Options opt)
    {
        foreach (var o in e.get_Geometry(opt) ?? Enumerable.Empty<GeometryObject>())
        {
            if (o is Solid s && s.Volume > 1e-9) foreach (Face f in s.Faces) yield return f;
            else if (o is GeometryInstance gi)
                foreach (var g in gi.GetInstanceGeometry())
                    if (g is Solid s2 && s2.Volume > 1e-9) foreach (Face f in s2.Faces) yield return f;
        }
    }

    private static Color ColorOf(List<object> rgb, string what)
    {
        if (rgb == null || rgb.Count != 3) throw new ArgumentException($"{what} must be [r, g, b] (0 to 255).");
        byte b(int i) => (byte)IntegerValue(Math.Max(0, Math.Min(255, Number(rgb[i], what))), what);
        return new Color(b(0), b(1), b(2));
    }

    private static object AnalysisDisplayClear(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var v = Find.ViewOrActive(doc, p);
        var sfm = SpatialFieldManager.GetSpatialFieldManager(v);
        if (sfm == null) return new { view = v.Name, cleared = false, note = "The view has no analysis results." };
        sfm.Clear();
        return new { view = v.Name, cleared = true };
    }

    // ------------------------------------------------------------------ G5 site location

    private static object SiteLocationSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var site = doc.SiteLocation;
        bool hasLat = Has(p, "latitude"), hasLon = Has(p, "longitude");
        if (hasLat != hasLon) throw new ArgumentException("Give latitude and longitude together (degrees).");
        if (!hasLat && !Has(p, "time_zone") && !Has(p, "place") && !Has(p, "coordinate_system"))
            throw new ArgumentException("Give latitude and longitude, time_zone, place or coordinate_system.");
        bool lookup = Flag(p, "match_city", false);
        if (hasLat)
        {
            double lat = NeedDbl(p, "latitude"), lon = NeedDbl(p, "longitude");
            if (lat < -90 || lat > 90) throw new ArgumentException("latitude must be between -90 and 90 degrees.");
            if (lon < -180 || lon > 180) throw new ArgumentException("longitude must be between -180 and 180 degrees.");
#if REVIT2024
            if (lookup) throw new ArgumentException("match_city needs Revit 2027 (SiteLocation.SetLatitudeAndLongitude). Give place and time_zone instead.");
            site.Latitude = U.Rad(lat); site.Longitude = U.Rad(lon);
#else
            site.SetLatitudeAndLongitude(U.Rad(lat), U.Rad(lon), lookup);
#endif
        }
        if (Dbl(p, "time_zone") is double tz)
        {
            if (tz < -12 || tz > 14) throw new ArgumentException("time_zone is hours from UTC, between -12 and 14.");
            site.TimeZone = tz;
        }
        if (Str(p, "place") is string place) site.PlaceName = place;
        if (Str(p, "coordinate_system") is string cs) site.SetGeoCoordinateSystem(cs);
        var o = new Obj { ["latitudeDeg"] = U.Deg(site.Latitude), ["longitudeDeg"] = U.Deg(site.Longitude), ["timeZoneHours"] = site.TimeZone, ["placeName"] = site.PlaceName };
        try { o["geoCoordinateSystem"] = site.GeoCoordinateSystemId; } catch { /* optional */ }
        o["note"] = "Site location (sun, energy, geolocation). It does not move the model or the shared coordinates.";
        return o;
    }
}
