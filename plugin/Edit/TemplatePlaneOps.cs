namespace RevitMcpBridge;

/// <summary>
/// View templates beyond create / apply (settings, which properties a template controls, hidden categories, duplicate,
/// default template per view type) and reference planes (several at once, parallel offsets from a grid or plane, rename
/// / move / flip, and the work plane of a view).
/// </summary>
internal static class TemplatePlaneOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["view_template_set"] = ViewTemplateSet;
        ops["view_template_duplicate"] = ViewTemplateDuplicate;
        ops["view_template_default"] = ViewTemplateDefault;
        ops["reference_planes_create"] = ReferencePlanesCreate;
        ops["reference_plane_set"] = ReferencePlaneSet;
        ops["work_plane_set"] = WorkPlaneSet;
    }

    private static bool Same(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- view templates

    internal static List<View> Templates(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate).ToList();

    internal static View TemplateOf(Document doc, string nameOrId)
    {
        var all = Templates(doc);
        var hit = all.FirstOrDefault(t => Same(t.Name, nameOrId));
        if (hit == null && long.TryParse(nameOrId, out long n)) hit = all.FirstOrDefault(t => t.Id.Value == n);
        return hit ?? throw new ArgumentException($"No view template named '{nameOrId}'. list_documentation kind view_templates lists them.");
    }

    /// <summary>The name of a parameter a view template can control (built-in or a project parameter).</summary>
    internal static string TemplateParamName(Document doc, ElementId id)
    {
        if (id.Value < 0)
        {
            try { return LabelUtils.GetLabelFor((BuiltInParameter)(int)id.Value); } catch { /* not a labelled built-in */ }
            return ((BuiltInParameter)(int)id.Value).ToString();
        }
        return doc.GetElement(id)?.Name ?? id.Value.ToString();
    }

    private static readonly Dictionary<string, DisplayStyle> Styles = new Dictionary<string, DisplayStyle>(StringComparer.OrdinalIgnoreCase)
    {
        ["wireframe"] = DisplayStyle.Wireframe, ["hidden_line"] = DisplayStyle.HLR, ["shaded"] = DisplayStyle.Shading,
        ["shaded_with_edges"] = DisplayStyle.ShadingWithEdges, ["consistent_colors"] = DisplayStyle.FlatColors,
        ["realistic"] = DisplayStyle.Realistic, ["realistic_with_edges"] = DisplayStyle.RealisticWithEdges,
    };

    private static object ViewTemplateSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = TemplateOf(doc, NeedRef(p, "template"));
        foreach (var k in new[] { "crop", "crop_active", "crop_visible", "scope_box" })
            if (Has(p, k)) throw new ArgumentException($"A view template has no {k.Replace('_', ' ')}: set it on the views (view_set).");
        var changed = DetailOps.ApplyViewSettings(doc, t, p);   // name, scale, detail_level, discipline, view_range ...
        if (Str(p, "visual_style") is string vs)
        {
            if (!Styles.TryGetValue(vs.Trim().Replace(' ', '_'), out var style))
                throw new ArgumentException($"visual_style '{vs}': use {string.Join(" | ", Styles.Keys)}.");
            if (!t.HasDisplayStyle() || !t.CanModifyDisplayStyle()) throw new ArgumentException($"Template '{t.Name}' has no visual style to set.");
            t.DisplayStyle = style;
            changed.Add("visual_style");
        }
        if (Str(p, "phase_filter") is string pf)
        {
            var prm = t.get_Parameter(BuiltInParameter.VIEW_PHASE_FILTER) ?? throw new ArgumentException($"Template '{t.Name}' has no Phase Filter.");
            var id = new FilteredElementCollector(doc).OfClass(typeof(PhaseFilter)).FirstOrDefault(e => Same(e.Name, pf))?.Id
                     ?? throw new ArgumentException($"No phase filter named '{pf}'. list_phases lists them.");
            if (!prm.Set(id)) throw new InvalidOperationException($"Revit refused phase filter '{pf}' for '{t.Name}'.");
            changed.Add("phase_filter");
        }
        // Categories hidden / shown in the template's Visibility/Graphics.
        var hiddenNow = new List<string>(); var refused = new List<object>();
        void Hide(string key, bool hide)
        {
            if (!Has(p, key)) return;
            foreach (var bic in Find.Cats(doc, p, key))
            {
                var catId = new ElementId(bic);
                if (!t.CanCategoryBeHidden(catId)) { refused.Add(new { category = bic.ToString(), reason = "cannot be hidden in this view type" }); continue; }
                t.SetCategoryHidden(catId, hide);
                hiddenNow.Add((hide ? "hide " : "show ") + bic);
            }
            changed.Add(key);
        }
        Hide("hide_categories", true);
        Hide("show_categories", false);
        // Which properties the template controls (the 'Include' column of View Templates).
        if (Has(p, "include") || Has(p, "exclude") || Has(p, "include_all") || Has(p, "exclude_all"))
        {
            var all = t.GetTemplateParameterIds().ToList();
            var byName = all.GroupBy(id => TemplateParamName(doc, id), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var nonControlled = new HashSet<ElementId>(t.GetNonControlledTemplateParameterIds());
            if (Flag(p, "include_all", false)) nonControlled.Clear();
            if (Flag(p, "exclude_all", false)) nonControlled = new HashSet<ElementId>(all);
            ElementId Pick(string name) => byName.TryGetValue(name.Trim(), out var id) ? id
                : throw new ArgumentException($"Template '{t.Name}' has no property '{name}'. It has: {string.Join(", ", byName.Keys.OrderBy(k => k))}.");
            if (Has(p, "include")) foreach (var n in StrList(p, "include", 200)) nonControlled.Remove(Pick(n));
            if (Has(p, "exclude")) foreach (var n in StrList(p, "exclude", 200)) nonControlled.Add(Pick(n));
            t.SetNonControlledTemplateParameterIds(nonControlled);
            changed.Add("include");
        }
        if (changed.Count == 0)
            throw new ArgumentException("Nothing to change: give name, scale, detail_level, discipline, view_range, visual_style, phase_filter, " +
                                        "hide_categories, show_categories, include, exclude, include_all or exclude_all.");
        int usedBy = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Count(v => !v.IsTemplate && v.ViewTemplateId == t.Id);
        return new { template = t.Name, changed, categories = hiddenNow, refused, viewsUsingIt = usedBy,
                     controls = t.GetTemplateParameterIds().Except(t.GetNonControlledTemplateParameterIds()).Count() };
    }

    private static object ViewTemplateDuplicate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = TemplateOf(doc, NeedRef(p, "template"));
        string name = NeedStr(p, "name");
        if (Templates(doc).Any(x => Same(x.Name, name))) throw new ArgumentException($"A view template named '{name}' already exists.");
        ElementId id;
        if (t.CanViewBeDuplicated(ViewDuplicateOption.Duplicate)) id = t.Duplicate(ViewDuplicateOption.Duplicate);
        else id = ElementTransformUtils.CopyElements(doc, new List<ElementId> { t.Id }, doc, Transform.Identity, new CopyPasteOptions()).First();
        var copy = (View)doc.GetElement(id);
        copy.Name = name;
        return new { id = copy.Id.Value, name = copy.Name, from = t.Name };
    }

    /// <summary>A view type (Floor Plan, Structural Plan, Section ...) by name; with kind, of that ViewFamily.</summary>
    private static ViewFamilyType ViewTypeOf(Document doc, string name) =>
        new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(v => Same(v.Name, name))
        ?? throw new ArgumentException($"No view type named '{name}'. view_template_info lists the view types and their default templates.");

    private static object ViewTemplateDefault(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var types = StrList(p, "view_types", 50, required: false);
        if (Ref(p, "view_type") is string one) types.Add(one);
        if (types.Count == 0) throw new ArgumentException("Give view_type (or view_types): e.g. 'Structural Plan', 'Floor Plan', 'Building Section'.");
        string tname = NeedRef(p, "template");
        bool none = Same(tname, "none");
        var t = none ? null : TemplateOf(doc, tname);
        var done = new List<object>(); var refused = new List<object>();
        foreach (var name in types)
        {
            var vft = ViewTypeOf(doc, name);
            var id = t?.Id ?? ElementId.InvalidElementId;
            if (t != null && (!Fits(vft.ViewFamily, t.ViewType) || !vft.IsValidDefaultTemplate(id))) { refused.Add(new { viewType = vft.Name, reason = $"'{t.Name}' is not a template for {vft.ViewFamily} views" }); continue; }
            vft.DefaultTemplateId = id;
            done.Add(new { viewType = vft.Name, family = vft.ViewFamily.ToString() });
        }
        return new { template = t?.Name ?? "none", set = done, refused,
                     note = "New views of these types get the template when they are created (Revit's 'View template applied to new views')." };
    }

    /// <summary>Which view types a template of this ViewType fits (Revit's IsValidDefaultTemplate accepts a plan
    /// template for a section type, so the family is checked here as well).</summary>
    private static bool Fits(ViewFamily family, ViewType templateType)
    {
        switch (family)
        {
            case ViewFamily.FloorPlan: case ViewFamily.StructuralPlan:
                return templateType == ViewType.FloorPlan || templateType == ViewType.EngineeringPlan;
            case ViewFamily.CeilingPlan: return templateType == ViewType.CeilingPlan;
            case ViewFamily.AreaPlan: return templateType == ViewType.AreaPlan;
            case ViewFamily.Section: case ViewFamily.Detail: return templateType == ViewType.Section || templateType == ViewType.Detail;
            case ViewFamily.Elevation: return templateType == ViewType.Elevation || templateType == ViewType.Section;
            case ViewFamily.ThreeDimensional: return templateType == ViewType.ThreeD;
            case ViewFamily.Drafting: return templateType == ViewType.DraftingView;
            default: return true;   // other families: Revit's own check decides
        }
    }

    /// <summary>A view made through the bridge gets its view type's default template, as Revit's UI does for a new
    /// view (the API leaves it out). Returns the template's name, or null.</summary>
    internal static string ApplyTypeDefault(View v)
    {
        try
        {
            if (v.ViewTemplateId != ElementId.InvalidElementId) return null;
            var vft = v.Document.GetElement(v.GetTypeId()) as ViewFamilyType;
            if (vft == null || vft.DefaultTemplateId == ElementId.InvalidElementId || !v.IsValidViewTemplate(vft.DefaultTemplateId)) return null;
            v.ViewTemplateId = vft.DefaultTemplateId;
            return v.Document.GetElement(vft.DefaultTemplateId)?.Name;
        }
        catch { return null; /* a view that cannot take the template keeps its own settings */ }
    }

    // ---------------------------------------------------------------- reference planes

    private static List<ReferencePlane> Planes(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>().ToList();

    internal static ReferencePlane PlaneOf(Document doc, string nameOrId)
    {
        var all = Planes(doc);
        var hit = all.FirstOrDefault(r => Same(r.Name, nameOrId));
        if (hit == null && long.TryParse(nameOrId, out long n)) hit = all.FirstOrDefault(r => r.Id.Value == n);
        return hit ?? throw new ArgumentException($"No reference plane named '{nameOrId}'. list_reference_planes lists them.");
    }

    /// <summary>A straight datum's line in plan and its horizontal normal: grid, reference plane (vertical) or wall-like line.</summary>
    private static (XYZ a, XYZ b, XYZ cut, string name) Datum(Document doc, string nameOrId)
    {
        var grid = new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>().FirstOrDefault(g => Same(g.Name, nameOrId));
        if (grid != null)
        {
            if (!(grid.Curve is Line l)) throw new ArgumentException($"Grid '{grid.Name}' is curved; offsets need a straight grid.");
            return (l.GetEndPoint(0), l.GetEndPoint(1), XYZ.BasisZ, grid.Name);
        }
        var rp = PlaneOf(doc, nameOrId);
        return (rp.BubbleEnd, rp.FreeEnd, rp.Normal.CrossProduct(rp.Direction).Normalize(), rp.Name);
    }

    private static object ReferencePlanesCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p);
        string ifExists = Choice(p, "if_exists", "fail", "fail", "skip");
        var existing = new HashSet<string>(Planes(doc).Select(r => r.Name), StringComparer.OrdinalIgnoreCase);
        var items = new List<(XYZ a, XYZ b, XYZ cut, string name)>();
        if (Has(p, "planes"))
            foreach (var o in ObjList(p, "planes", 500))
                items.Add((U.NeedPt(o, "start"), U.NeedPt(o, "end"), Has(o, "cut") ? U.NeedPt(o, "cut") : XYZ.BasisZ, Str(o, "name")));
        if (Has(p, "parallel_to"))
        {
            var d = Datum(doc, NeedRef(p, "parallel_to"));
            var dir = (d.b - d.a).Normalize();
            var normal = dir.CrossProduct(d.cut).Normalize();          // the side positive offsets go to
            var names = StrList(p, "names", 500, required: false);
            int i = 0;
            if (!Has(p, "offsets")) throw new ArgumentException("parallel_to needs offsets: distances from it, e.g. [1500, -1500]");
            foreach (var off in NeedArr(p, "offsets", 200).Select(v => Number(v, "an offset")))
            {
                var shift = normal * U.In(off);
                string nm = names != null && i < names.Count ? names[i] : (Str(p, "prefix") is string pre ? $"{pre}{i + 1}" : null);
                items.Add((d.a + shift, d.b + shift, d.cut, nm));
                i++;
            }
        }
        if (items.Count == 0) throw new ArgumentException("Give planes (list of {start, end, cut?, name?}) or parallel_to with offsets.");
        var made = new List<object>(); var skipped = new List<string>();
        foreach (var it in items)
        {
            if (it.a.DistanceTo(it.b) < 0.003) throw new ArgumentException("A plane's start and end are too close.");
            if (it.cut.CrossProduct(it.b - it.a).GetLength() < 1e-9) throw new ArgumentException("A plane's 'cut' must not run along its line.");
            if (it.name != null && existing.Contains(it.name))
            {
                if (ifExists == "skip") { skipped.Add(it.name); continue; }
                throw new ArgumentException($"A reference plane named '{it.name}' already exists (if_exists: skip passes over it).");
            }
            var rp = doc.Create.NewReferencePlane(it.a, it.b, it.cut, view);
            if (it.name != null) { rp.Name = it.name; existing.Add(it.name); }
            made.Add(new { id = rp.Id.Value, name = rp.Name });
        }
        return new { created = made.Count, planes = made, skipped, view = view.Name };
    }

    private static object ReferencePlaneSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var rp = PlaneOf(doc, NeedRef(p, "plane"));
        var changed = new List<string>();
        if (Str(p, "name") is string name)
        {
            if (Planes(doc).Any(r => r.Id != rp.Id && Same(r.Name, name))) throw new ArgumentException($"A reference plane named '{name}' already exists.");
            rp.Name = name; changed.Add("name");
        }
        if (Dbl(p, "offset") is double off)
        {
            ElementTransformUtils.MoveElement(doc, rp.Id, rp.Normal * U.In(off));
            changed.Add("offset");
        }
        if (Has(p, "start") || Has(p, "end"))
        {
            if (Has(p, "start")) rp.BubbleEnd = U.NeedPt(p, "start", rp.BubbleEnd.Z);
            if (Has(p, "end")) rp.FreeEnd = U.NeedPt(p, "end", rp.FreeEnd.Z);
            changed.Add("ends");
        }
        if (Flag(p, "flip", false)) { rp.Flip(); changed.Add("flip"); }
        if (changed.Count == 0) throw new ArgumentException("Nothing to change: give name, offset (moves it along its normal), start / end, or flip.");
        return new { id = rp.Id.Value, name = rp.Name, changed, start = U.Xyz(rp.BubbleEnd), end = U.Xyz(rp.FreeEnd), normal = new[] { Math.Round(rp.Normal.X, 6), Math.Round(rp.Normal.Y, 6), Math.Round(rp.Normal.Z, 6) } };
    }

    private static object WorkPlaneSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p);
        string what = NeedRef(p, "plane");
        Element datum = Planes(doc).FirstOrDefault(r => Same(r.Name, what))
                        ?? (Element)new FilteredElementCollector(doc).OfClass(typeof(Level)).FirstOrDefault(l => Same(l.Name, what))
                        ?? new FilteredElementCollector(doc).OfClass(typeof(Grid)).FirstOrDefault(g => Same(g.Name, what));
        if (datum == null && long.TryParse(what, out long n)) datum = doc.GetElement(new ElementId(n));
        if (!(datum is ReferencePlane || datum is Level || datum is Grid))
            throw new ArgumentException($"'{what}' is not a reference plane, level or grid of this model.");
        SketchPlane sp;
        try { sp = SketchPlane.Create(doc, datum.Id); }
        catch (Exception ex) { throw new ArgumentException($"Revit cannot make a work plane from '{datum.Name}': {ex.Message}"); }
        try { view.SketchPlane = sp; }
        catch (Exception ex) { throw new ArgumentException($"View '{view.Name}' cannot use '{datum.Name}' as its work plane: {ex.Message}"); }
        if (Flag(p, "show", false)) view.ShowActiveWorkPlane();
        return new { view = view.Name, workPlane = datum.Name, kind = datum.GetType().Name, sketchPlaneId = sp.Id.Value };
    }
}
