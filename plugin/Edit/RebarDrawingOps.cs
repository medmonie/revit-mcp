using Autodesk.Revit.DB.Structure;

namespace RevitMcpBridge;

/// <summary>
/// Phase 19, rebar shop drawings: bars from a rebar shape by name, splitting a set (2027), area / path systems to single
/// bars, bending details in views, tag leaders and heads, tag by example (2027). Values come from the engineer.
/// </summary>
internal static class RebarDrawingOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["rebar_from_shape"] = RebarFromShape;
        ops["rebar_split"] = RebarSplit;
        ops["reinforcement_to_bars"] = ReinforcementToBars;
        ops["bending_detail_place"] = BendingDetailPlace;
        ops["tag_edit"] = TagEdit;
        ops["tag_by_example"] = TagByExampleCreate;
    }

    private static RebarBarType BarType(Document doc, string spec)
    {
        var all = new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Cast<RebarBarType>().ToList();
        return all.FirstOrDefault(b => b.Id.Value.ToString(CultureInfo.InvariantCulture) == spec || string.Equals(b.Name, spec, StringComparison.OrdinalIgnoreCase))
               ?? throw new ArgumentException($"No bar type '{spec}'. Bar types: {string.Join(", ", all.Select(b => b.Name).OrderBy(x => x))}.");
    }

    private static RebarShape Shape(Document doc, string spec)
    {
        var all = new FilteredElementCollector(doc).OfClass(typeof(RebarShape)).Cast<RebarShape>().ToList();
        return all.FirstOrDefault(s => s.Id.Value.ToString(CultureInfo.InvariantCulture) == spec.Trim() || string.Equals(s.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? throw new ArgumentException($"No rebar shape '{spec}'. Shapes in this model: {string.Join(", ", all.Select(s => s.Name).OrderBy(x => x).Take(80))} (list_reinforcement_types lists them with their parameters).");
    }

    private static XYZ Vec(Obj p, string name)
    {
        if (!Has(p, name)) throw new ArgumentException($"Missing '{name}' ([dx, dy, dz]).");
        if (!(p[name] is List<object> l) || l.Count != 3) throw new ArgumentException($"'{name}' must be [dx, dy, dz].");
        return new XYZ(U.In(Number(l[0], name)), U.In(Number(l[1], name)), U.In(Number(l[2], name)));
    }

    // ---------------------------------------------------------------- bars from a rebar shape

    /// <summary>
    /// A bar of a rebar shape (by name) in a host, fitted into the box the engineer gives: origin = the box's corner, x_vector
    /// and y_vector = its sides in the bar's plane (their lengths are the box size). Shape dimensions (A, B, ...) can be set
    /// where Revit lets them be set; a set by count or spacing along the plane's normal (x × y).
    /// </summary>
    private static object RebarFromShape(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var host = c.Editable(Find.Elem(doc, NeedId(p, "host")));
        if (!RebarHostData.IsValidHost(host)) throw new ArgumentException($"Element {host.Id.Value} cannot host rebar (check its material is concrete and 'Can Host Rebar').");
        var type = BarType(doc, NeedStr(p, "bar"));
        var shape = Shape(doc, NeedStr(p, "shape"));
        var origin = U.NeedPt(p, "origin");
        var xv = Vec(p, "x_vector"); var yv = Vec(p, "y_vector");
        if (xv.GetLength() < U.Mm(1) || yv.GetLength() < U.Mm(1)) throw new ArgumentException("x_vector and y_vector must be at least 1 mm long.");
        if (Math.Abs(xv.Normalize().DotProduct(yv.Normalize())) > 1e-3) throw new ArgumentException("x_vector and y_vector must be square to each other.");
        var bar = Rebar.CreateFromRebarShape(doc, shape, type, host, origin, xv, yv)
                  ?? throw new InvalidOperationException($"Revit could not place shape '{shape.Name}' in this box.");
        bool fitted = true;
        try { bar.GetShapeDrivenAccessor().ScaleToBox(origin, xv, yv); }   // fit the shape into the box (creation keeps the shape's default size)
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            fitted = false;
            c.Warn($"Revit could not fit shape '{shape.Name}' into a {U.Out(xv.GetLength())} x {U.Out(yv.GetLength())} box ({ex.Message.Trim()}): the bar keeps the shape's default size; " +
                   "use a larger box, another shape, or values for its dimensions.");
        }
        var notSet = new List<object>(); var set = new List<string>();
        if (Has(p, "values"))
        {
            foreach (var kv in Sub(p, "values"))
            {
                var prm = bar.LookupParameter(kv.Key);
                if (prm == null) { notSet.Add(new { parameter = kv.Key, reason = $"shape '{shape.Name}' has no parameter {kv.Key}" }); continue; }
                if (prm.IsReadOnly || prm.StorageType != StorageType.Double) { notSet.Add(new { parameter = kv.Key, reason = "read-only (driven by the shape's box / host constraints)" }); continue; }
                prm.Set(U.In(Number(kv.Value, kv.Key))); set.Add(kv.Key);
            }
        }
        bool hasCount = Has(p, "count"), hasSpacing = Has(p, "spacing");
        if (hasCount && hasSpacing) throw new ArgumentException("Give 'count' or 'spacing', not both.");
        if (hasCount || hasSpacing)
        {
            double len = U.Len(p, "length", 0);
            if (len <= 0) throw new ArgumentException("'length' (how far the set spreads along x_vector × y_vector) must be above zero.");
            var acc = bar.GetShapeDrivenAccessor();
            if (hasCount)
            {
                int n = IntegerValue(NeedDbl(p, "count"), "count");
                if (n < 2 || n > 500) throw new ArgumentException("'count' must be 2..500.");
                acc.SetLayoutAsFixedNumber(n, len, true, true, true);
            }
            else
            {
                double sp = U.Len(p, "spacing", 0);
                if (sp <= 0) throw new ArgumentException("'spacing' must be above zero.");
                acc.SetLayoutAsMaximumSpacing(sp, len, true, true, true);
            }
        }
        if (Str(p, "mark") is string mark) c.SetBuiltinText(bar, "ALL_MODEL_MARK", mark);
        doc.Regenerate();
        var dims = new Obj();
        foreach (var n in ReinforcementRead.ShapeParams(doc, shape))
        {
            var prm = bar.LookupParameter(n);
            if (prm != null && prm.StorageType == StorageType.Double) dims[n] = U.Out(prm.AsDouble());
        }
        var normal = xv.CrossProduct(yv).Normalize();
        return new
        {
            id = bar.Id.Value, host = host.Id.Value, shape = shape.Name, barType = type.Name, bars = bar.Quantity,
            normal = new[] { Math.Round(normal.X, 4), Math.Round(normal.Y, 4), Math.Round(normal.Z, 4) },
            fittedToBox = fitted, dimensions = dims, valuesSet = set, valuesNotSet = notSet,
            barLength = U.Out(bar.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0),
            totalLength = U.Out(bar.get_Parameter(BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH)?.AsDouble() ?? 0),
            note = "The bar is fitted into the box given (origin, x_vector, y_vector); dimensions as Revit computed them.",
        };
    }

    // ---------------------------------------------------------------- split a set (Revit 2027)

#if REVIT2024 || REVIT2025 || REVIT2026
    private static object RebarSplit(EditContext c, Obj p) =>
        throw new InvalidOperationException("Splitting a rebar set needs Revit 2027 (Rebar.SplitRebar does not exist before).");
    // parameters read on Revit 2027 only: id, after, constrain, splice_chain
#else
    /// <summary>Split a rebar set into consecutive sets (Revit 2027 Rebar.SplitRebar): cut after the bar positions given (1..n-1).</summary>
    private static object RebarSplit(EditContext c, Obj p)
    {
        var doc = c.Doc;
        if (!(c.Editable(Find.Elem(doc, NeedId(p, "id"))) is Rebar bar)) throw new ArgumentException("'id' must be a rebar set.");
        int n = bar.NumberOfBarPositions;
        if (n < 2) throw new ArgumentException("A set of one bar cannot be split.");
        var idx = new HashSet<int>();
        foreach (var v in NeedArr(p, "after", 500))
        {
            int k = IntegerValue(Number(v, "bar position"), "bar position");
            if (k < 1 || k > n - 1) throw new ArgumentException($"Split position {k} is outside 1..{n - 1} (cut after bar k of {n}).");
            idx.Add(k - 1);
        }
        long original = bar.Id.Value;
        var ids = Rebar.SplitRebar(doc, bar.Id, idx, Flag(p, "constrain", true), Flag(p, "splice_chain", false));
        doc.Regenerate();
        return new
        {
            original, originalRemains = doc.GetElement(new ElementId(original)) != null, positionsBefore = n, cutAfter = idx.Select(i => i + 1).OrderBy(i => i).ToList(),
            sets = ids.Select(id => new { id = id.Value, bars = (doc.GetElement(id) as Rebar)?.Quantity }).ToList(),
        };
    }
#endif

    // ---------------------------------------------------------------- area / path systems to single bars

    /// <summary>Turn area or path reinforcement into ordinary rebar sets (the system element is removed; the bars stay).</summary>
    private static object ReinforcementToBars(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var rows = new List<object>();
        foreach (var id in Ids(p, "ids", 500))
        {
            var e = c.Editable(Find.Elem(doc, id));
            IList<ElementId> made;
            string kind;
            if (e is AreaReinforcement ar) { made = AreaReinforcement.ConvertRebarInSystemToRebars(doc, ar); kind = "area"; }
            else if (e is PathReinforcement pr) { made = PathReinforcement.ConvertRebarInSystemToRebars(doc, pr); kind = "path"; }
            else throw new ArgumentException($"Element {id.Value} is not area or path reinforcement.");
            rows.Add(new { system = id.Value, kind, rebarSets = made.Count, bars = made.Sum(x => (doc.GetElement(x) as Rebar)?.Quantity ?? 0), ids = made.Select(x => x.Value).ToList() });
        }
        return new { converted = rows.Count, items = rows, note = "The area / path systems are replaced by ordinary rebar sets (marks, shapes and numbers can now be edited per set)." };
    }

    // ---------------------------------------------------------------- bending details

    /// <summary>A point in a view: plans take model [x, y] (z ignored); sections, elevations and drafting views take [x, y] along the view's right / up from its origin; [x, y, z] is taken as is.</summary>
    internal static XYZ ViewPoint(View v, object value, string what, double? planZ = null)
    {
        if (!(value is List<object> l) || l.Count < 2 || l.Count > 3) throw new ArgumentException($"{what} must be [x, y] or [x, y, z].");
        double x = U.In(Number(l[0], what)), y = U.In(Number(l[1], what));
        if (l.Count == 3) return new XYZ(x, y, U.In(Number(l[2], what)));
        if (v is ViewPlan) return new XYZ(x, y, planZ ?? (v.GenLevel?.ProjectElevation ?? 0));
        return v.Origin + v.RightDirection * x + v.UpDirection * y;
    }

    private static RebarBendingDetailType BendingType(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var all = new FilteredElementCollector(doc).OfClass(typeof(RebarBendingDetailType)).Cast<RebarBendingDetailType>().ToList();
        if (Str(p, "type") is string spec)
            return all.FirstOrDefault(t => t.Id.Value.ToString(CultureInfo.InvariantCulture) == spec.Trim() || string.Equals(t.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"No bending detail type '{spec}'. In this model: {(all.Count > 0 ? string.Join(", ", all.Select(t => t.Name)) : "none (leave type out to make one)")}.");
#if REVIT2024 || REVIT2025 || REVIT2026
        if (all.Count > 0) return all[0];
        var made = RebarBendingDetailType.Create(doc);
#else
        string kind = Choice(p, "kind", "schematic", "schematic", "realistic");
        var match = all.FirstOrDefault(t => t.Name.IndexOf(kind, StringComparison.OrdinalIgnoreCase) >= 0) ?? (all.Count > 0 && kind == "schematic" ? all[0] : null);
        if (match != null) return match;
        var made = kind == "realistic" ? RebarBendingDetailType.CreateRealistic(doc) : RebarBendingDetailType.CreateSchematic(doc);
#endif
        c.Warn($"no bending detail type in the model: made '{made.Name}'.");
        return made;
    }

    /// <summary>Bending details of bars in a view, at the points given (or stacked from 'at' by 'step' down the view).</summary>
    private static object BendingDetailPlace(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p);
        var type = BendingType(c, p);
        var ids = Ids(p, "ids", 200);
        double rot = U.Rad(Dbl(p, "rotation") ?? 0);
        List<XYZ> pts;
        if (Has(p, "points"))
        {
            var raw = NeedArr(p, "points", 200);
            if (raw.Count != ids.Count) throw new ArgumentException($"Give one point per bar ({ids.Count}), or 'at' with 'step'.");
            pts = raw.Select((v, i) => ViewPoint(view, v, $"points item {i + 1}")).ToList();
        }
        else
        {
            var at = ViewPoint(view, p.TryGetValue("at", out var av) ? av : throw new ArgumentException("Give 'points' (one per bar) or 'at' (first detail) with 'step'."), "'at'");
            double step = U.Len(p, "step", U.Mm(600));
            pts = ids.Select((_, i) => at - view.UpDirection * step * i).ToList();
        }
        var rows = new List<object>(); var refused = new List<object>();
        var visible = new HashSet<long>(new FilteredElementCollector(doc, view.Id).OfCategory(BuiltInCategory.OST_Rebar).WhereElementIsNotElementType().ToElementIds().Select(x => x.Value));
        for (int i = 0; i < ids.Count; i++)
        {
            var e = Find.Elem(doc, ids[i]);
            if (!(e is Rebar || e is RebarInSystem)) { refused.Add(new { id = ids[i].Value, reason = "not a rebar set or a bar of an area / path system" }); continue; }
            if (!visible.Contains(ids[i].Value))
            { refused.Add(new { id = ids[i].Value, reason = $"the bar is not shown in view '{view.Name}': bending details go in a view that shows the bar (a section or structural plan; rebar is hidden in architectural views and absent from drafting views)" }); continue; }
            Element d = null; string last = null; int usedKey = 0;
            foreach (int key in new[] { 0, -1, 1 })
            {
                try { d = RebarBendingDetail.Create(doc, view.Id, ids[i], key, type, pts[i], rot); usedKey = key; break; }
                catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException || ex is ArgumentException) { last = ex.Message; }
            }
            if (d == null) { refused.Add(new { id = ids[i].Value, reason = last }); continue; }
            rows.Add(new { id = d.Id.Value, bar = ids[i].Value, at = U.Xyz(pts[i]), subelementKey = usedKey });
        }
        if (rows.Count == 0) throw new ArgumentException("No bending detail was placed: " + string.Join("; ", refused.Take(5).Select(r => Json.Write(r))));
        return new { view = view.Name, type = type.Name, created = rows.Count, items = rows, refused };
    }

    // ---------------------------------------------------------------- tags: head, leader, elbow, free end

    /// <summary>Move tag heads, show / hide leaders, set elbows and free leader ends of existing tags (rebar tags too).</summary>
    private static object TagEdit(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var rows = new List<object>();
        foreach (var id in Ids(p, "ids", 500))
        {
            var el = c.Editable(Find.Elem(doc, id));
            if (el is SpatialElementTag st)
            {
                // room, space and area tags: only the 2027 'back to the room's reference point' and the head move apply
                if (!Flag(p, "reset_to_reference", false) && !Has(p, "head")) throw new ArgumentException($"Element {id.Value} is a room / space / area tag: tag_edit takes reset_to_reference (Revit 2027) or head for it.");
                if (Flag(p, "reset_to_reference", false))
                {
#if REVIT2024
                    throw new InvalidOperationException("reset_to_reference needs Revit 2027 (SpatialElementTag.MoveToReferenceLocation does not exist before).");
#else
                    st.MoveToReferenceLocation();
#endif
                }
                if (Has(p, "head")) st.TagHeadPosition = ViewPoint(doc.GetElement(st.OwnerViewId) as View, p["head"], "'head'", st.TagHeadPosition.Z);
                doc.Regenerate();
                rows.Add(new { id = id.Value, view = doc.GetElement(st.OwnerViewId)?.Name, head = U.Xyz(st.TagHeadPosition), leader = st.HasLeader, endCondition = (string)null, elbow = (double[])null, text = st.TagText });
                continue;
            }
            if (!(el is IndependentTag tag)) throw new ArgumentException($"Element {id.Value} is not a tag.");
            var view = doc.GetElement(tag.OwnerViewId) as View ?? throw new ArgumentException($"Tag {id.Value} has no view.");
            double z = tag.TagHeadPosition.Z;
            var refs = tag.GetTaggedReferences();
            if (Bool(p, "leader") is bool lead) tag.HasLeader = lead;
            if (Has(p, "end_condition"))
            {
                var cond = Choice(p, "end_condition", "attached", "attached", "free") == "free" ? LeaderEndCondition.Free : LeaderEndCondition.Attached;
                if (!tag.CanLeaderEndConditionBeAssigned(cond)) throw new ArgumentException($"Tag {id.Value} cannot have a {cond} leader end.");
                tag.LeaderEndCondition = cond;
            }
            if (Has(p, "leader_start"))
            {
                string ls = Choice(p, "leader_start", null, "attached", "free");
#if REVIT2024
                throw new InvalidOperationException($"leader_start ({ls}) needs Revit 2027 (IndependentTag.LeaderStartCondition does not exist before).");
#else
                var sc = ls == "free" ? LeaderStartCondition.Free : LeaderStartCondition.Attached;
                if (!tag.HasLeader) tag.HasLeader = true;
                if (!tag.CanLeaderStartConditionBeAssigned(sc)) throw new ArgumentException($"Tag {id.Value} cannot have a {ls} leader start.");
                tag.LeaderStartCondition = sc;
#endif
            }
            if (Has(p, "end"))
            {
                if (!tag.HasLeader) tag.HasLeader = true;
                if (tag.LeaderEndCondition != LeaderEndCondition.Free && tag.CanLeaderEndConditionBeAssigned(LeaderEndCondition.Free)) tag.LeaderEndCondition = LeaderEndCondition.Free;
                foreach (var r in refs) tag.SetLeaderEnd(r, ViewPoint(view, p["end"], "'end'", z));
            }
            if (Has(p, "elbow"))
            {
                if (!tag.HasLeader) tag.HasLeader = true;
                foreach (var r in refs) tag.SetLeaderElbow(r, ViewPoint(view, p["elbow"], "'elbow'", z));
            }
            if (Has(p, "head")) tag.TagHeadPosition = ViewPoint(view, p["head"], "'head'", z);
            if (Has(p, "dx") || Has(p, "dy"))
                tag.TagHeadPosition = tag.TagHeadPosition + view.RightDirection * U.Len(p, "dx", 0) + view.UpDirection * U.Len(p, "dy", 0);
            doc.Regenerate();
            rows.Add(new
            {
                id = id.Value, view = view.Name, head = U.Xyz(tag.TagHeadPosition), leader = tag.HasLeader, endCondition = tag.HasLeader ? tag.LeaderEndCondition.ToString() : null,
                elbow = tag.HasLeader && refs.Count > 0 && tag.HasLeaderElbow(refs[0]) ? U.Xyz(tag.GetLeaderElbow(refs[0])) : null,
                text = tag.TagText,
            });
        }
        return new { edited = rows.Count, tags = rows };
    }

    // ---------------------------------------------------------------- tag by example (Revit 2027)

#if REVIT2024 || REVIT2025 || REVIT2026
    private static object TagByExampleCreate(EditContext c, Obj p) =>
        throw new InvalidOperationException("Tag by example needs Revit 2027 (TagByExample does not exist before). Use tag_elements or rebar_annotate.");
    // parameters read on Revit 2027 only: example, ids, view, match_orientation, match_flip, match_rotation
#else
    /// <summary>Copy an existing tag's type, orientation and offset to other elements in the same view (Revit 2027).</summary>
    private static object TagByExampleCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var exId = NeedId(p, "example");
        if (!(Find.Elem(doc, exId) is IndependentTag ex)) throw new ArgumentException($"Element {exId.Value} is not a tag.");
        if (!TagByExample.IsAllowedTag(doc, exId)) throw new ArgumentException($"Revit does not allow tag {exId.Value} as an example (multi-reference or leader-only tags are not).");
        var view = Has(p, "view") ? Find.ViewOrActive(doc, p) : doc.GetElement(ex.OwnerViewId) as View;
        if (!TagByExample.IsAllowedView(view)) throw new ArgumentException($"Tag by example is not allowed in view '{view.Name}'.");
        var opts = new TagByExampleOptions(Flag(p, "match_orientation", true), Flag(p, "match_flip", true), Flag(p, "match_rotation", true));
        var made = new List<object>(); var refused = new List<object>();
        foreach (var id in Ids(p, "ids", 1000))
        {
            var target = new LinkElementId(id);
            if (!TagByExample.CanTagBeCreatedOnHost(doc, view, exId, target)) { refused.Add(new { id = id.Value, reason = "Revit cannot tag this element like the example in this view" }); continue; }
            var t = TagByExample.CreateTagByExample(doc, view, exId, target, opts);
            made.Add(new { tag = t.Value, element = id.Value });
        }
        if (made.Count == 0 && refused.Count > 0) throw new ArgumentException("No tag was made: " + string.Join("; ", refused.Take(5).Select(r => Json.Write(r))));
        return new { example = exId.Value, view = view.Name, created = made.Count, tags = made, refused };
    }
#endif
}
