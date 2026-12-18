using Autodesk.Revit.DB.Architecture;

namespace RevitMcpBridge;

/// <summary>Read for gap G23: toposolids (type, level, sub-divisions, host surface, excavations on Revit 2027), toposolid
/// types with their contour settings, legacy topography surfaces, topography links and the site settings.</summary>
internal static class SiteRead
{
    public static object SiteTopography(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var topos = new FilteredElementCollector(doc).OfClass(typeof(Toposolid)).Cast<Toposolid>().ToList();
        object settings = null;
#if !REVIT2024
        settings = new { smoothedSurface = Toposolid.IsSmoothedSurfaceEnabled(doc), cutVoidStability = Toposolid.IsCutVoidStabilityEnabled(doc) };
#endif
        return new
        {
            toposolids = topos.Select(t =>
            {
                var bb = t.get_BoundingBox(null);
                return new
                {
                    id = t.Id.Value, type = doc.GetElement(t.GetTypeId())?.Name, level = doc.GetElement(t.LevelId)?.Name,
                    subDivisions = t.GetSubDivisionIds().Select(i => i.Value).ToList(),
                    hostSurface = t.HostTopoId == null || t.HostTopoId == ElementId.InvalidElementId ? (long?)null : t.HostTopoId.Value,
                    lowest = bb == null ? (double?)null : U.Out(bb.Min.Z), highest = bb == null ? (double?)null : U.Out(bb.Max.Z),
                    points = t.GetSlabShapeEditor()?.SlabShapeVertices?.Size,
                    intersections = Intersections(doc, t),
                };
            }).ToList(),
            toposolidTypes = new FilteredElementCollector(doc).OfClass(typeof(ToposolidType)).Cast<ToposolidType>().Select(t => TypeRow(doc, t)).ToList(),
            topographySurfaces = new FilteredElementCollector(doc).OfClass(typeof(TopographySurface)).Cast<TopographySurface>()
                .Select(s => new { id = s.Id.Value, points = s.GetPoints().Count, subRegion = s.IsSiteSubRegion }).ToList(),
            topographyLinks = new FilteredElementCollector(doc).OfClass(typeof(TopographyLinkType)).Select(t => new { id = t.Id.Value, name = t.Name }).ToList(),
            settings,
            units = "elevations and lengths in model units",
        };
    }

    internal static object Intersections(Document doc, Toposolid t)
    {
#if REVIT2024
        return null;
#else
        try
        {
            return t.GetIntersectingElementData().Select(d => new
            {
                element = d.IntersectingElementId.Value, kind = d.IntersectionType.ToString(),
                volumeM3 = Math.Round(UnitUtils.ConvertFromInternalUnits(d.IntersectionVolume, UnitTypeId.CubicMeters), 3),
            }).ToList();
        }
        catch { return null; }
#endif
    }

    internal static object TypeRow(Document doc, ToposolidType t)
    {
        var cs = t.GetContourSetting();
        var items = new List<object>();
        foreach (var it in cs.GetContourSettingItems())
        {
            string kind;
            bool? enabled = null;
#if REVIT2024
            kind = Math.Abs(it.Stop - it.Start) < 1e-9 ? "single" : "range";
#else
            kind = it.Type.ToString();
            enabled = cs.IsItemEnabled(it);
#endif
            items.Add(new
            {
                kind, start = U.Out(it.Start), stop = double.IsInfinity(it.Stop) || it.Stop > 1e8 ? (double?)null : U.Out(it.Stop), step = U.Out(it.Step),
                subcategory = doc.GetElement(it.SubCategoryId)?.Name ?? Category.GetCategory(doc, it.SubCategoryId)?.Name, enabled,
            });
        }
        return new { id = t.Id.Value, name = t.Name, contours = items };
    }
}
