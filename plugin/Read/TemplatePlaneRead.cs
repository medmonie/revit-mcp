namespace RevitMcpBridge;

/// <summary>View templates in detail (what each controls and sets, who uses it, which view types default to it) and
/// reference planes (ends, normal, the work planes made from them).</summary>
internal static class TemplatePlaneRead
{
    private static object Ov(OverrideGraphicSettings o)
    {
        var d = new Obj();
        if (o.ProjectionLineColor.IsValid) d["lineColor"] = $"{o.ProjectionLineColor.Red},{o.ProjectionLineColor.Green},{o.ProjectionLineColor.Blue}";
        if (o.ProjectionLineWeight > 0) d["lineWeight"] = o.ProjectionLineWeight;
        if (o.SurfaceForegroundPatternColor.IsValid) d["fillColor"] = $"{o.SurfaceForegroundPatternColor.Red},{o.SurfaceForegroundPatternColor.Green},{o.SurfaceForegroundPatternColor.Blue}";
        if (o.Transparency > 0) d["transparency"] = o.Transparency;
        if (o.Halftone) d["halftone"] = true;
        return d;
    }

    public static object ViewTemplateInfo(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().ToList();
        var vfts = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
        var defaults = vfts.Select(v => new { viewType = v.Name, family = v.ViewFamily.ToString(),
                                               defaultTemplate = v.DefaultTemplateId != ElementId.InvalidElementId ? doc.GetElement(v.DefaultTemplateId)?.Name : null })
                           .OrderBy(v => v.family).ThenBy(v => v.viewType).ToList();
        if (!Has(p, "template"))
            return new
            {
                templates = views.Where(v => v.IsTemplate).OrderBy(v => v.Name).Select(t => new
                {
                    id = t.Id.Value, name = t.Name, viewType = t.ViewType.ToString(),
                    usedBy = views.Count(v => !v.IsTemplate && v.ViewTemplateId == t.Id),
                    defaultFor = vfts.Where(f => f.DefaultTemplateId == t.Id).Select(f => f.Name).ToList(),
                }).ToList(),
                viewTypes = defaults,
                note = "Give template for one template's settings, the properties it controls, hidden categories and filters.",
            };

        var t = TemplatePlaneOps.TemplateOf(doc, NeedRef(p, "template"));
        var nonControlled = new HashSet<ElementId>(t.GetNonControlledTemplateParameterIds());
        var all = t.GetTemplateParameterIds();
        var hidden = new List<string>();
        foreach (Category c in doc.Settings.Categories)
        {
            if (c.CategoryType != CategoryType.Model && c.CategoryType != CategoryType.Annotation) continue;
            try { if (t.CanCategoryBeHidden(c.Id) && t.GetCategoryHidden(c.Id)) hidden.Add(c.Name); } catch { /* category not shown in this view type */ }
        }
        object range = null;
        if (t is ViewPlan plan)
        {
            try
            {
                var r = plan.GetViewRange();
                range = new { top = U.Out(r.GetOffset(PlanViewPlane.TopClipPlane)), cut = U.Out(r.GetOffset(PlanViewPlane.CutPlane)),
                              bottom = U.Out(r.GetOffset(PlanViewPlane.BottomClipPlane)), depth = U.Out(r.GetOffset(PlanViewPlane.ViewDepthPlane)) };
            }
            catch { /* some plan templates hold no view range */ }
        }
        string Prm(BuiltInParameter b) { try { return t.get_Parameter(b)?.AsValueString(); } catch { return null; } }
        return new
        {
            id = t.Id.Value, name = t.Name, viewType = t.ViewType.ToString(),
            scale = t.Scale, detailLevel = t.DetailLevel.ToString(),
            discipline = t.HasViewDiscipline() ? t.Discipline.ToString() : null,
            visualStyle = t.HasDisplayStyle() ? t.DisplayStyle.ToString() : null,
            phaseFilter = Prm(BuiltInParameter.VIEW_PHASE_FILTER),
            viewRange = range,
            controls = all.Where(id => !nonControlled.Contains(id)).Select(id => TemplatePlaneOps.TemplateParamName(doc, id)).OrderBy(n => n).ToList(),
            doesNotControl = all.Where(id => nonControlled.Contains(id)).Select(id => TemplatePlaneOps.TemplateParamName(doc, id)).OrderBy(n => n).ToList(),
            hiddenCategories = hidden.OrderBy(n => n).ToList(),
            filters = t.GetOrderedFilters().Select(id => new { name = doc.GetElement(id)?.Name, visible = t.GetFilterVisibility(id), overrides = Ov(t.GetFilterOverrides(id)) }).ToList(),
            usedBy = views.Where(v => !v.IsTemplate && v.ViewTemplateId == t.Id).Select(v => v.Name).OrderBy(n => n).Take(Int(p, "limit", 200, 1, 5000)).ToList(),
            defaultFor = vfts.Where(f => f.DefaultTemplateId == t.Id).Select(f => f.Name).ToList(),
        };
    }

    public static object ListReferencePlanes(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        string contains = Str(p, "name_contains");
        // Work planes lying on each reference plane (same plane: parallel normals, origin on it).
        var sketchPlanes = new FilteredElementCollector(doc).OfClass(typeof(SketchPlane)).Cast<SketchPlane>()
            .Select(sp => { try { return sp.GetPlane(); } catch { return null; } }).Where(pl => pl != null).ToList();
        int On(ReferencePlane r)
        {
            var pl = r.GetPlane();
            return sketchPlanes.Count(sp => sp.Normal.CrossProduct(pl.Normal).GetLength() < 1e-6 && Math.Abs((sp.Origin - pl.Origin).DotProduct(pl.Normal)) < 1e-6);
        }
        var planes = new FilteredElementCollector(doc).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>()
            .Where(r => contains == null || r.Name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(r => r.Name).ToList();
        int limit = Int(p, "limit", 500, 1, 5000);
        return new
        {
            count = planes.Count,
            planes = planes.Take(limit).Select(r => new
            {
                id = r.Id.Value, name = string.IsNullOrEmpty(r.Name) ? null : r.Name,
                start = U.Xyz(r.BubbleEnd), end = U.Xyz(r.FreeEnd), length = U.Out(r.BubbleEnd.DistanceTo(r.FreeEnd)),
                normal = new[] { Math.Round(r.Normal.X, 6), Math.Round(r.Normal.Y, 6), Math.Round(r.Normal.Z, 6) },
                vertical = Math.Abs(r.Normal.Z) < 1e-6,
                workPlanes = On(r),
                ownerView = r.OwnerViewId != ElementId.InvalidElementId ? doc.GetElement(r.OwnerViewId)?.Name : null,
            }).ToList(),
            truncated = planes.Count > limit,
            note = "Unnamed planes have name null: reference_plane_set names them. workPlanes counts work planes made from each plane.",
        };
    }
}
