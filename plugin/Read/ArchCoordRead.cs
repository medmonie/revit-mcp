using Autodesk.Revit.DB.Analysis;
#if !REVIT2024
using Autodesk.Revit.DB.ExternalData;
#endif

namespace RevitMcpBridge;

/// <summary>Phase 23 / 21 reads: paths of travel; Navisworks coordination models (Revit 2027).</summary>
internal static class ArchCoordRead
{
    public static object PathsOfTravel(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        View view = Has(p, "view") ? Find.ViewOf(doc, NeedStr(p, "view")) : null;
        int limit = Int(p, "limit", 200, 1, 5000);
        var rows = new FilteredElementCollector(doc).OfClass(typeof(PathOfTravel)).Cast<PathOfTravel>()
            .Where(x => view == null || x.OwnerViewId == view.Id)
            .Select(x =>
            {
                double len = 0;
                try { foreach (var cv in x.GetCurves()) len += cv.Length; } catch { /* not calculated */ }
                return new { id = x.Id.Value, view = doc.GetElement(x.OwnerViewId)?.Name, start = U.Xyz(x.PathStart), end = U.Xyz(x.PathEnd),
                             waypoints = x.GetWaypoints().Count, length = U.Out(len) };
            }).OrderByDescending(x => x.length).ToList();
        return new { units = U.Name, count = rows.Count, longest = rows.FirstOrDefault(), paths = rows.Take(limit).ToList(), truncated = rows.Count > limit,
                     note = "Lengths as Revit calculates them in each view; the allowed egress distance is the designer's." };
    }

    public static object CoordinationModels(Rc rc, Obj p)
    {
#if REVIT2024
        return new { count = 0, models = new List<object>(), note = "Navisworks coordination models have an API from Revit 2027; Revit 2024 cannot read them." };
#else
        var doc = rc.Doc;
        View view = Has(p, "view") ? Find.ViewOf(doc, NeedStr(p, "view")) : null;
        var instances = CoordinationModelLinkUtils.GetAllCoordinationModelInstanceIds(doc).Select(i => doc.GetElement(i)).Where(e => e != null).ToList();
        var models = CoordinationModelLinkUtils.GetAllCoordinationModelTypeIds(doc).Select(i => doc.GetElement(i) as ElementType).Where(t => t != null).Select(t =>
        {
            var d = CoordinationModelLinkUtils.GetCoordinationModelTypeData(doc, t);
            object overrides = null;
            if (view != null)
            {
                try
                {
                    var col = CoordinationModelLinkUtils.GetColorOverride(doc, view, t);
                    overrides = new { visible = CoordinationModelLinkUtils.GetVisibilityOverride(doc, view, t), transparency = CoordinationModelLinkUtils.GetTransparencyOverride(doc, view, t),
                                      color = col != null && col.IsValid ? new[] { (int)col.Red, col.Green, col.Blue } : null };
                }
                catch (Exception ex) { overrides = new { error = ex.Message.Trim() }; }
            }
            return new
            {
                typeId = t.Id.Value, name = t.Name, path = d.DisplayPath, pathType = d.GetPathType().ToString(), version = d.VersionLabel, sizeMB = Math.Round(d.FileSize / 1048576.0, 1),
                cloud = new { project = d.ProjectId, file = d.FileId, view = d.ViewName },
                instances = instances.Where(e => e.GetTypeId() == t.Id).Select(e => new { id = e.Id.Value, pinned = e.Pinned }).ToList(),
                categories = d.GetCategoryNames(), viewOverrides = overrides,
            };
        }).ToList();
        return new { count = models.Count, models, view = view?.Name,
                     note = "Element properties inside a coordination model need a picked reference; they are not read here yet." };
#endif
    }
}
