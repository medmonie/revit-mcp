using Autodesk.Revit.DB.Structure;

namespace RevitMcpBridge;

/// <summary>
/// Roadmap phase 7 (rest): bars along the engineer's own centrelines in any host (irregular members: planar bars as
/// ordinary rebar sets, non-planar ones as free-form rebar), and on Revit 2027 crank types, cranks on bar ends and
/// numbering schemas. Every value is the engineer's.
/// </summary>
internal static class RebarExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["rebar_from_curves"] = RebarFromCurves;
        ops["crank_type_create"] = CrankTypeCreate;
        ops["rebar_crank_set"] = RebarCrankSet;
        ops["numbering_schema_create"] = NumberingSchemaCreate;
    }

    private static RebarBarType BarType(Document doc, string spec)
    {
        var all = new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Cast<RebarBarType>().ToList();
        return all.FirstOrDefault(b => b.Id.Value.ToString(CultureInfo.InvariantCulture) == spec || string.Equals(b.Name, spec, StringComparison.OrdinalIgnoreCase))
               ?? throw new ArgumentException($"No bar type '{spec}'. Bar types: {string.Join(", ", all.Select(b => b.Name).OrderBy(x => x))}.");
    }

    private static List<XYZ> Points3(object v, string what)
    {
        if (!(v is List<object> raw) || raw.Count < 2) throw new ArgumentException($"{what}: give at least two [x, y, z] points.");
        return raw.Select((q, i) =>
        {
            var l = q as List<object>;
            if (l == null || l.Count != 3) throw new ArgumentException($"{what} point {i + 1} must be [x, y, z].");
            return new XYZ(U.In(Number(l[0], "x")), U.In(Number(l[1], "y")), U.In(Number(l[2], "z")));
        }).ToList();
    }

    /// <summary>The plane normal of a polyline (Newell), null when it is not planar; a straight bar gets a level normal across it.</summary>
    private static XYZ PlaneNormal(List<XYZ> pts, out bool planar)
    {
        planar = true;
        if (pts.Count == 2)
        {
            var d = (pts[1] - pts[0]).Normalize();
            var n = XYZ.BasisZ.CrossProduct(d);
            return n.GetLength() < 1e-6 ? XYZ.BasisX : n.Normalize();
        }
        double nx = 0, ny = 0, nz = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i]; var b = pts[(i + 1) % pts.Count];
            nx += (a.Y - b.Y) * (a.Z + b.Z); ny += (a.Z - b.Z) * (a.X + b.X); nz += (a.X - b.X) * (a.Y + b.Y);
        }
        var nn = new XYZ(nx, ny, nz);
        if (nn.GetLength() < 1e-9) { planar = true; return PlaneNormal(new List<XYZ> { pts[0], pts[pts.Count - 1] }, out _); }   // collinear
        nn = nn.Normalize();
        foreach (var q in pts) if (Math.Abs(nn.DotProduct(q - pts[0])) > U.Mm(0.5)) { planar = false; break; }
        return nn;
    }

    /// <summary>
    /// Bars along the centrelines the engineer gives (polylines of [x, y, z] points) in a host: a planar bar becomes a rebar
    /// set, laid out as a fixed number or at a maximum spacing over a length along its plane normal when asked; a bar that
    /// is not planar becomes free-form rebar. For members the standard operations do not cover (sloped, curved, irregular).
    /// </summary>
    private static object RebarFromCurves(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var host = c.Editable(Find.Elem(doc, NeedId(p, "host")));
        if (!RebarHostData.IsValidHost(host)) throw new ArgumentException($"Element {host.Id.Value} cannot host rebar (check its material is concrete and 'Can Host Rebar').");
        var type = BarType(doc, NeedStr(p, "bar"));
        var style = Choice(p, "style", "standard", "standard", "stirrup_tie") == "stirrup_tie" ? RebarStyle.StirrupTie : RebarStyle.Standard;
        var rows = new List<object>();
        var bars = ObjList(p, "bars", 200);
        for (int i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            string what = $"bars[{i + 1}]";
            var pts = Points3(b["points"], what);
            for (int k = 1; k < pts.Count; k++)
                if (pts[k].DistanceTo(pts[k - 1]) < U.Mm(1)) throw new ArgumentException($"{what}: points {k} and {k + 1} coincide.");
            var curves = new List<Curve>();
            for (int k = 1; k < pts.Count; k++) curves.Add(Line.CreateBound(pts[k - 1], pts[k]));
            if (Flag(b, "closed", false)) curves.Add(Line.CreateBound(pts[pts.Count - 1], pts[0]));
            var normal = PlaneNormal(pts, out bool planar);
            if (Has(b, "normal"))
            {
                var nv = Points3(new List<object> { b["normal"], b["normal"] }, $"{what} normal")[0];
                if (nv.GetLength() < 1e-9) throw new ArgumentException($"{what}: 'normal' must not be zero.");
                normal = nv.Normalize();
                if (pts.Count > 2 && planar && Math.Abs(Math.Abs(normal.DotProduct(PlaneNormal(pts, out _))) - 1) > 1e-3)
                    throw new ArgumentException($"{what}: 'normal' is not square to the bar's plane.");
            }
            Rebar bar;
            string kind;
            if (planar)
            {
#if REVIT2024 || REVIT2025
                bar = Rebar.CreateFromCurves(doc, style, type, null, null, host, normal, curves, RebarHookOrientation.Left, RebarHookOrientation.Left, true, true);
#else
                bar = Rebar.CreateFromCurves(doc, style, type, host, normal, curves, new BarTerminationsData(doc), true, true);
#endif
                if (bar == null) throw new InvalidOperationException($"{what}: Revit could not make a bar of this shape.");
                kind = "planar set";
                bool hasCount = Has(b, "count"), hasSpacing = Has(b, "spacing");
                if (hasCount && hasSpacing) throw new ArgumentException($"{what}: give 'count' or 'spacing', not both.");
                if (hasCount || hasSpacing)
                {
                    double len = U.Len(b, "length", 0);
                    if (len <= 0) throw new ArgumentException($"{what}: 'length' (how far the set spreads along its normal) must be above zero.");
                    var acc = bar.GetShapeDrivenAccessor();
                    if (hasCount)
                    {
                        int n = IntegerValue(NeedDbl(b, "count"), $"{what} count");
                        if (n < 2 || n > 500) throw new ArgumentException($"{what}: 'count' must be 2..500.");
                        acc.SetLayoutAsFixedNumber(n, len, true, true, true);
                    }
                    else
                    {
                        double sp = U.Len(b, "spacing", 0);
                        if (sp <= 0) throw new ArgumentException($"{what}: 'spacing' must be above zero.");
                        acc.SetLayoutAsMaximumSpacing(sp, len, true, true, true);
                    }
                }
            }
            else
            {
                if (Has(b, "count") || Has(b, "spacing")) throw new ArgumentException($"{what}: the bar is not planar (free-form): give each bar of the set as its own centreline.");
                var set = new List<IList<Curve>> { curves };
#if REVIT2024 || REVIT2025
                RebarFreeFormValidationResult err = RebarFreeFormValidationResult.Success;
                bar = Rebar.CreateFreeForm(doc, type, host, set, out err);
                if (bar == null || err != RebarFreeFormValidationResult.Success) throw new InvalidOperationException($"{what}: Revit refused the free-form bar ({err}).");
#else
                var res = Rebar.CreateFreeForm(doc, type, host, set, style);
                bar = res?.Rebar;
                if (bar == null) throw new InvalidOperationException($"{what}: Revit refused the free-form bar ({res?.Error}).");
#endif
                kind = "free form";
            }
            doc.Regenerate();
            rows.Add(new
            {
                id = bar.Id.Value, kind, bars = bar.Quantity, normal = planar ? new[] { Math.Round(normal.X, 4), Math.Round(normal.Y, 4), Math.Round(normal.Z, 4) } : null,
                barLength = U.Out(bar.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0),
                totalLength = U.Out(bar.get_Parameter(BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH)?.AsDouble() ?? 0),
            });
        }
        return new { host = host.Id.Value, barType = type.Name, created = rows.Count, items = rows, note = "Centrelines, counts and spacings as given; nothing is checked against a design code." };
    }

    // ---------------------------------------------------------------- Revit 2027: cranks and numbering schemas

#if REVIT2024 || REVIT2025 || REVIT2026
    private static object CrankTypeCreate(EditContext c, Obj p) => throw Need2027("Rebar crank types");
    private static object RebarCrankSet(EditContext c, Obj p) => throw Need2027("Rebar cranks");
    private static object NumberingSchemaCreate(EditContext c, Obj p) => throw Need2027("Numbering schemas");
    private static Exception Need2027(string what) => new InvalidOperationException($"{what} need Revit 2027 (the API does not exist before).");
    // parameters read on Revit 2027 only: name, ratio, length_multiplier, offset_multiplier, if_exists, ids, end, crank_type,
    // crank_ratio, offset_length, straight_length, crank_length, parameter, filter, priority, category
#else
    private static ElementId CrankType(Document doc, string spec)
    {
        var all = RebarCrankTypeUtils.GetAllRebarCrankTypes(doc).Select(id => doc.GetElement(id)).Where(e => e != null).ToList();
        return all.FirstOrDefault(e => e.Id.Value.ToString(CultureInfo.InvariantCulture) == spec.Trim() || string.Equals(e.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase))?.Id
               ?? throw new ArgumentException($"No crank type '{spec}'. In this model: {string.Join(", ", all.Select(e => e.Name))}. crank_type_create makes one with your values.");
    }

    /// <summary>A crank type with the engineer's crank ratio and length / offset multipliers (of the bar diameter).</summary>
    private static object CrankTypeCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        string ifExists = Choice(p, "if_exists", "fail", "fail", "update");
        var existing = RebarCrankTypeUtils.GetAllRebarCrankTypes(doc).FirstOrDefault(id => string.Equals(doc.GetElement(id)?.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null && ifExists != "update") throw new ArgumentException($"A crank type '{name}' exists. Use if_exists: update to change its values.");
        var id = existing ?? RebarCrankTypeUtils.CreateRebarCrankType(doc, name).Id;
        if (Has(p, "ratio")) { double r = NeedDbl(p, "ratio"); if (r <= 0) throw new ArgumentException("'ratio' must be above zero."); RebarCrankTypeUtils.SetCrankRatio(doc, id, r); }
        if (Has(p, "length_multiplier")) RebarCrankTypeUtils.SetCrankLengthMultiplier(doc, id, NeedDbl(p, "length_multiplier"));
        if (Has(p, "offset_multiplier")) RebarCrankTypeUtils.SetCrankOffsetMultiplier(doc, id, NeedDbl(p, "offset_multiplier"));
        return new
        {
            id = id.Value, name, created = existing == null, ratio = RebarCrankTypeUtils.GetCrankRatio(doc, id),
            lengthMultiplier = RebarCrankTypeUtils.GetCrankLengthMultiplier(doc, id), offsetMultiplier = RebarCrankTypeUtils.GetCrankOffsetMultiplier(doc, id),
        };
    }

    /// <summary>A crank of the type given at the start / end of bars, with the engineer's overrides; reports what Revit computes.</summary>
    private static object RebarCrankSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string end = Choice(p, "end", "start", "start", "end", "both");
        ElementId type = Has(p, "crank_type") ? CrankType(doc, NeedStr(p, "crank_type")) : ElementId.InvalidElementId;
        var ends = end == "both" ? new[] { 0, 1 } : end == "end" ? new[] { 1 } : new[] { 0 };
        var rows = new List<object>();
        foreach (var e in c.Elements(p, "ids", 500))
        {
            var bar = e as Rebar ?? throw new ArgumentException($"{e.Id.Value} is not a rebar set.");
            bool lengths = Has(p, "straight_length") || Has(p, "crank_length");
            if (type != ElementId.InvalidElementId && lengths && !bar.IsCrankLengthOverrideEnabled()) bar.EnableCrankLengthOverride(true);
            foreach (int k in ends)
            {
                bar.SetCrankTypeId(k, type);
                if (type != ElementId.InvalidElementId)
                {
                    if (Has(p, "crank_ratio")) bar.SetCrankRatioOverride(k, NeedDbl(p, "crank_ratio"));
                    if (Has(p, "offset_length")) bar.SetCrankOffsetLengthOverride(k, U.Len(p, "offset_length", 0));
                    if (Has(p, "straight_length")) bar.SetCrankStraightLengthOverride(k, U.Len(p, "straight_length", 0));
                    if (Has(p, "crank_length")) bar.SetCrankLengthOverride(k, U.Len(p, "crank_length", 0));
                }
            }
            doc.Regenerate();
            if (type != ElementId.InvalidElementId)
                foreach (int k in ends)
                    if (bar.GetCrankRatio(k) <= 0 || bar.GetCrankStraightLength(k) < 0 || bar.GetCrankOffsetLength(k) <= 0)
                        throw new ArgumentException($"Bar {bar.Id.Value}: Revit cannot form this crank at the {(k == 0 ? "start" : "end")} (offset "
                            + $"{U.Out(Math.Max(0, bar.GetCrankOffsetLength(k)))}, straight length {U.Out(bar.GetCrankStraightLength(k))}): with this bar the type's offset "
                            + "and ratio leave no straight part. Give the crank type a larger offset or length multiplier, or a straight_length / crank_length override.");
            rows.Add(new
            {
                id = bar.Id.Value,
                ends = ends.Select(k => new
                {
                    end = k == 0 ? "start" : "end", crankType = doc.GetElement(bar.GetCrankTypeId(k))?.Name,
                    ratio = bar.GetCrankTypeId(k) == ElementId.InvalidElementId ? (double?)null : bar.GetCrankRatio(k),
                    offsetLength = bar.GetCrankTypeId(k) == ElementId.InvalidElementId ? (double?)null : U.Out(bar.GetCrankOffsetLength(k)),
                    straightLength = bar.GetCrankTypeId(k) == ElementId.InvalidElementId ? (double?)null : U.Out(bar.GetCrankStraightLength(k)),
                    crankLength = bar.GetCrankTypeId(k) == ElementId.InvalidElementId ? (double?)null : U.Out(bar.GetCrankLength(k)),
                }).ToList(),
            });
        }
        return new { crankType = type == ElementId.InvalidElementId ? null : doc.GetElement(type)?.Name, removed = type == ElementId.InvalidElementId, items = rows };
    }

    /// <summary>
    /// A numbering schema (Revit 2027): its name, the parameter it numbers into, the view filter choosing the elements and
    /// its priority among the schemas.
    /// </summary>
    private static object NumberingSchemaCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var cat = new ElementId(Find.Cat(doc, Str(p, "category") ?? "rebar"));
        var available = NumberingSchema.GetAvailableParameters(cat, doc).ToList();
        string Label(NumberingParameter np)
        {
            var named = doc.GetElement(np.ParameterId)?.Name;
            if (named != null) return named;
            try { return LabelUtils.GetLabelFor((BuiltInParameter)np.ParameterId.Value); }
            catch { return np.ParameterId.Value.ToString(CultureInfo.InvariantCulture); }
        }
        string fname = NeedStr(p, "filter");
        var filter = new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)).FirstOrDefault(f => string.Equals(f.Name, fname, StringComparison.OrdinalIgnoreCase))
                     ?? throw new ArgumentException($"No view filter '{fname}' (filter_create makes one) to choose the elements this schema numbers.");
        // only the parameters that can take numbers for the elements this filter chooses
        var compatible = NumberingSchema.FilterCompatibleOutputParameters(doc, new HashSet<NumberingParameter>(available), new HashSet<ElementId> { cat }, filter.Id).ToList();
        string want = NeedStr(p, "parameter");
        var param = compatible.FirstOrDefault(np => string.Equals(Label(np), want, StringComparison.OrdinalIgnoreCase) || np.ParameterId.Value.ToString(CultureInfo.InvariantCulture) == want)
                    ?? throw new ArgumentException($"'{want}' cannot carry numbers for the elements of filter '{filter.Name}'. Parameters: {string.Join(", ", compatible.Select(Label))}.");
        int priority = Int(p, "priority", 1, 0, 1000);
        if (NumberingSchema.GetNumberingSchema(doc, name) != null) throw new ArgumentException($"A numbering schema '{name}' exists.");
        var schema = NumberingSchema.Create(doc, name, param.ParameterId, filter.Id, priority);
        return new { id = schema.Id.Value, name = schema.Name, parameter = Label(param), filter = filter.Name, priority };
    }
#endif
}
