namespace RevitMcpBridge;

/// <summary>
/// Annotation beyond the automatic chains: a dimension between references the user names (aligned / horizontal /
/// vertical, any view), editing placed dimensions; text notes with width, alignment, rotation, leaders and formatting,
/// editing them, find / replace, text types; generic annotation symbols; dimension types.
/// </summary>
internal static class AnnotationExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["dimension_create"] = DimensionCreate;
        ops["dimension_set"] = DimensionSet;
        ops["dimension_type_set"] = DimensionTypeSet;
        ops["text_note_set"] = TextNoteSet;
        ops["text_find_replace"] = TextFindReplace;
        ops["text_type_set"] = TextTypeSet;
        ops["symbol_place"] = SymbolPlace;
    }

    private static bool Same(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    private static double[] Dir(XYZ v) => new[] { Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6) };

    // ---------------------------------------------------------------- dimension between named references

    private sealed class Ref
    {
        public Reference Reference;
        public double Along;        // position along the measuring direction (feet)
        public XYZ Normal;          // the plane's normal (for aligned)
        public string Label;
    }

    /// <summary>One reference of a dimension: a grid, level, reference plane, line, or an element face.</summary>
    private static List<Ref> Resolve(Document doc, View view, Obj item, XYZ dir, int index)
    {
        string what = $"reference {index + 1}";
        if (Str(item, "grid") is string gn)
        {
            var g = new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>().FirstOrDefault(x => Same(x.Name, gn))
                    ?? throw new ArgumentException($"{what}: no grid named '{gn}'.");
            if (!(g.Curve is Line l)) throw new ArgumentException($"{what}: grid '{g.Name}' is curved; dimension a straight grid.");
            var n = l.Direction.CrossProduct(XYZ.BasisZ).Normalize();
            return new List<Ref> { new Ref { Reference = new Reference(g), Normal = n, Along = dir == null ? 0 : l.Origin.DotProduct(dir), Label = "grid " + g.Name } };
        }
        if (Str(item, "level") is string ln)
        {
            var lv = Find.LevelOf(doc, ln);
            return new List<Ref> { new Ref { Reference = lv.GetPlaneReference(), Normal = XYZ.BasisZ, Along = dir == null ? 0 : new XYZ(0, 0, lv.Elevation).DotProduct(dir), Label = "level " + lv.Name } };
        }
        if (Str(item, "plane") is string pn)
        {
            var rp = TemplatePlaneOps.PlaneOf(doc, pn);
            var pl = rp.GetPlane();
            return new List<Ref> { new Ref { Reference = rp.GetReference(), Normal = pl.Normal, Along = dir == null ? 0 : pl.Origin.DotProduct(dir), Label = "plane " + rp.Name } };
        }
        if (Has(item, "line"))
        {
            var e = Find.Elem(doc, new ElementId((long)NeedDbl(item, "line")));
            if (!(e is CurveElement ce) || !(ce.GeometryCurve is Line l)) throw new ArgumentException($"{what}: {e.Id.Value} is not a straight model or detail line.");
            var n = l.Direction.CrossProduct(view.ViewDirection).Normalize();
            return new List<Ref> { new Ref { Reference = ce.GeometryCurve.Reference, Normal = n, Along = dir == null ? 0 : l.Origin.DotProduct(dir), Label = "line " + e.Id.Value } };
        }
        if (Has(item, "element"))
        {
            var e = Find.Elem(doc, new ElementId((long)NeedDbl(item, "element")));
            var faces = DocOps.Faces(e, view).ToList();
            if (faces.Count == 0) throw new ArgumentException($"{what}: element {e.Id.Value} has no planar faces with references in '{view.Name}'.");
            if (dir == null)
                throw new ArgumentException($"{what}: an element face needs the direction first: put a grid, level, plane or line first, or give style horizontal / vertical / angle.");
            var square = faces.Where(f => Math.Abs(Math.Abs(f.normal.DotProduct(dir)) - 1) < 1e-4).ToList();
            if (square.Count == 0) throw new ArgumentException($"{what}: element {e.Id.Value} has no face square to the dimension direction.");
            string side = Str(item, "face");
            if (Has(item, "near"))
            {
                var near = U.NeedPt(item, "near", view.GenLevel?.ProjectElevation ?? 0);
                var f = square.OrderBy(x => Math.Abs((near - x.origin).DotProduct(dir))).First();
                return new List<Ref> { new Ref { Reference = f.reference, Normal = f.normal, Along = f.origin.DotProduct(dir), Label = $"element {e.Id.Value} face" } };
            }
            var ordered = square.OrderBy(x => x.origin.DotProduct(dir)).ToList();
            var picks = side == null || Same(side, "both") ? new[] { ordered.First(), ordered.Last() }
                      : Same(side, "min") ? new[] { ordered.First() } : Same(side, "max") ? new[] { ordered.Last() }
                      : throw new ArgumentException($"{what}: face must be min, max or both (or give near).");
            return picks.Distinct().Select(f => new Ref { Reference = f.reference, Normal = f.normal, Along = f.origin.DotProduct(dir), Label = $"element {e.Id.Value} face" }).ToList();
        }
        throw new ArgumentException($"{what}: give one of grid, level, plane, line (id) or element (id, with near / face).");
    }

    private static object DimensionCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p);
        if (view is View3D || view is ViewSheet || view is ViewSchedule) throw new ArgumentException($"Dimensions go in a plan, section, elevation or drafting view, not '{view.Name}'.");
        var items = ObjList(p, "references", 200);
        if (items.Count < 2) throw new ArgumentException("A dimension needs at least two references.");
        string style = Choice(p, "style", "aligned", "aligned", "horizontal", "vertical", "angle");
        bool plan = view is ViewPlan;
        XYZ right = plan ? XYZ.BasisX : view.RightDirection, up = plan ? XYZ.BasisY : view.UpDirection;
        XYZ dir = style == "horizontal" ? right : style == "vertical" ? up
                : style == "angle" ? (right * Math.Cos(U.Rad(NeedDbl(p, "angle"))) + up * Math.Sin(U.Rad(NeedDbl(p, "angle")))).Normalize()
                : null;
        // aligned: the direction is the first named reference's normal (grid, level, plane or line)
        var refs = new List<Ref>();
        for (int i = 0; i < items.Count; i++)
        {
            if (dir == null)
            {
                var first = Resolve(doc, view, items[i], null, i).First();
                dir = first.Normal.Normalize();
                if (Math.Abs(dir.DotProduct(view.ViewDirection)) > 1e-3)
                    throw new ArgumentException($"{first.Label} is parallel to the view's plane: it cannot be dimensioned in '{view.Name}'.");
            }
            refs.AddRange(Resolve(doc, view, items[i], dir, i));
        }
        foreach (var r in refs)
            if (Math.Abs(Math.Abs(r.Normal.Normalize().DotProduct(dir)) - 1) > 1e-3)
                throw new ArgumentException($"{r.Label} is not parallel to the others: a linear dimension measures between parallel references (use dimension_angular for an angle).");
        refs = refs.OrderBy(r => r.Along).ToList();
        // The dimension line: through 'at', along dir, in the view's plane.
        double z = view.GenLevel?.ProjectElevation ?? 0;
        XYZ at = Has(p, "at") ? U.NeedPt(p, "at", z) : null;
        if (at == null)
        {
            // default: beside the references, 'offset' along the side direction from the view's centre line
            var bb = view.CropBox;
            var centre = bb != null ? bb.Transform.OfPoint((bb.Min + bb.Max) / 2) : XYZ.Zero;
            at = centre;
        }
        if (!plan)
        {
            // keep the line in the view's plane (sections, elevations, drafting)
            var o = view.Origin; var n = view.ViewDirection;
            at = at - n * (at - o).DotProduct(n);
        }
        else at = new XYZ(at.X, at.Y, z);
        double t0 = refs.First().Along - at.DotProduct(dir), t1 = refs.Last().Along - at.DotProduct(dir);
        if (Math.Abs(t1 - t0) < 1e-6) throw new ArgumentException("The references lie in one plane: nothing to measure.");
        var line = Line.CreateBound(at + dir * t0, at + dir * t1);
        var array = new ReferenceArray();
        foreach (var r in refs) array.Append(r.Reference);
        Dimension dim;
        try
        {
            dim = Str(p, "type") is string tn ? doc.Create.NewDimension(view, line, array, (DimensionType)Find.TypeOf(doc, tn, null, typeof(DimensionType)))
                                              : doc.Create.NewDimension(view, line, array);
        }
        catch (Exception ex) { throw new ArgumentException($"Revit could not make the dimension in '{view.Name}': {ex.Message} (are all references visible in this view?)"); }
        if (dim == null) throw new InvalidOperationException("Revit made no dimension (are all references visible in this view?).");
        if (Bool(p, "equal") is bool eq && dim.NumberOfSegments > 1) dim.AreSegmentsEqual = eq;
        var values = dim.NumberOfSegments > 1 ? dim.Segments.Cast<DimensionSegment>().Select(s => s.Value is double v ? U.Out(v) : (double?)null).ToList()
                                              : new List<double?> { dim.Value is double v ? U.Out(v) : (double?)null };
        return new { id = dim.Id.Value, view = view.Name, style, direction = Dir(dir), references = refs.Select(r => r.Label).ToList(), values, type = dim.DimensionType?.Name };
    }

    // ---------------------------------------------------------------- edit placed dimensions

    private static void SetTexts(Obj o, List<string> changed, Action<string> vo, Action<string> pf, Action<string> sf, Action<string> ab, Action<string> be)
    {
        if (TryText(o, "value_override", out var a)) { vo(a); changed.Add("value_override"); }
        if (TryText(o, "prefix", out var b)) { pf(b); changed.Add("prefix"); }
        if (TryText(o, "suffix", out var c)) { sf(c); changed.Add("suffix"); }
        if (TryText(o, "above", out var d)) { ab(d); changed.Add("above"); }
        if (TryText(o, "below", out var e)) { be(e); changed.Add("below"); }
    }
    private static void SetTexts(DimensionSegment t, Obj o, List<string> ch) =>
        SetTexts(o, ch, v => t.ValueOverride = v, v => t.Prefix = v, v => t.Suffix = v, v => t.Above = v, v => t.Below = v);
    private static void SetTexts(Dimension t, Obj o, List<string> ch) =>
        SetTexts(o, ch, v => t.ValueOverride = v, v => t.Prefix = v, v => t.Suffix = v, v => t.Above = v, v => t.Below = v);

    /// <summary>A text parameter that may be given as "" or null to clear it.</summary>
    private static bool TryText(Obj o, string key, out string value)
    {
        value = null;
        if (o == null || !o.ContainsKey(key)) return false;
        value = o[key] == null ? "" : Text(o[key]);
        return true;
    }

    private static object DimensionSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var dims = Ids(p, "ids", 2000).Select(id => Find.Elem(doc, id) as Dimension ?? throw new ArgumentException($"{id.Value} is not a dimension.")).ToList();
        var done = new List<object>();
        foreach (var d in dims)
        {
            var changed = new List<string>();
            if (Str(p, "type") is string tn) { d.DimensionType = (DimensionType)Find.TypeOf(doc, tn, null, typeof(DimensionType)); changed.Add("type"); }
            if (d.NumberOfSegments > 1)
            {
                if (new[] { "value_override", "prefix", "suffix", "above", "below" }.Any(k => p.ContainsKey(k)))
                {
                    // a chain: the whole-dimension texts apply to every segment
                    foreach (DimensionSegment s in d.Segments) SetTexts(s, p, changed);
                }
                foreach (var so in ObjList(p, "segments", 500, required: false))
                {
                    int i = Int(so, "index", 1, 1, d.NumberOfSegments);
                    var seg = d.Segments.get_Item(i - 1);
                    SetTexts(seg, so, changed);
                    if (Bool(so, "locked") is bool sl) { seg.IsLocked = sl; changed.Add("segment locked"); }
                    if (Flag(so, "reset_text_position", false)) { seg.ResetTextPosition(); changed.Add("segment text position"); }
                }
                if (Bool(p, "equal") is bool eq) { d.AreSegmentsEqual = eq; changed.Add("equal"); }
            }
            else
            {
                SetTexts(d, p, changed);
                if (Has(p, "segments")) throw new ArgumentException($"Dimension {d.Id.Value} has one segment: give the texts directly, not 'segments'.");
            }
            bool chain = d.NumberOfSegments > 1;
            if (Bool(p, "locked") is bool lk)
            {
                if (chain) foreach (DimensionSegment sg in d.Segments) sg.IsLocked = lk; else d.IsLocked = lk;
                changed.Add("locked");
            }
            if (Bool(p, "leader") is bool ld)
            {
                if (chain) throw new ArgumentException($"Dimension {d.Id.Value} is a chain: Revit has no leader switch for a chain (segments keep their own text positions).");
                d.HasLeader = ld; changed.Add("leader");
            }
            if (Flag(p, "reset_text_position", false))
            {
                if (chain) { foreach (DimensionSegment sg in d.Segments) if (sg.IsTextPositionAdjustable()) sg.ResetTextPosition(); }
                else d.ResetTextPosition();
                changed.Add("text position");
            }
            if (Dbl(p, "dx") is double || Dbl(p, "dy") is double || Dbl(p, "dz") is double)
            {
                var v = new XYZ(U.In(Dbl(p, "dx") ?? 0), U.In(Dbl(p, "dy") ?? 0), U.In(Dbl(p, "dz") ?? 0));
                ElementTransformUtils.MoveElement(doc, d.Id, v);
                changed.Add("moved");
            }
            if (changed.Count == 0)
                throw new ArgumentException("Nothing to change: give type, value_override, prefix, suffix, above, below, segments, equal, locked, leader, reset_text_position or dx / dy / dz.");
            done.Add(new { id = d.Id.Value, segments = d.NumberOfSegments, changed = changed.Distinct().ToList(), text = d.NumberOfSegments > 1 ? null : d.ValueString });
        }
        return new { dimensions = done.Count, items = done };
    }

    // ---------------------------------------------------------------- types: text and dimension

    private static readonly Dictionary<string, BuiltInParameter> TextFlags = new Dictionary<string, BuiltInParameter>
    {
        ["bold"] = BuiltInParameter.TEXT_STYLE_BOLD, ["italic"] = BuiltInParameter.TEXT_STYLE_ITALIC, ["underline"] = BuiltInParameter.TEXT_STYLE_UNDERLINE,
    };

    /// <summary>Settings shared by text types and dimension types (their text): font, size on paper, bold / italic /
    /// underline, width factor, colour, line weight.</summary>
    private static void TypeText(Document doc, ElementType t, Obj p, List<string> changed)
    {
        void Need(Parameter prm, string key) { if (prm == null || prm.IsReadOnly) throw new ArgumentException($"Type '{t.Name}' has no settable {key}."); }
        if (Str(p, "font") is string font) { var prm = t.get_Parameter(BuiltInParameter.TEXT_FONT); Need(prm, "font"); prm.Set(font); changed.Add("font"); }
        if (Dbl(p, "size") is double size)
        {
            if (size <= 0) throw new ArgumentException("size must be positive (text height on the printed sheet).");
            var prm = t.get_Parameter(BuiltInParameter.TEXT_SIZE); Need(prm, "size"); prm.Set(U.In(size)); changed.Add("size");
        }
        foreach (var kv in TextFlags)
            if (Bool(p, kv.Key) is bool on) { var prm = t.get_Parameter(kv.Value); Need(prm, kv.Key); prm.Set(on ? 1 : 0); changed.Add(kv.Key); }
        if (Dbl(p, "width_factor") is double wf)
        {
            if (wf <= 0 || wf > 10) throw new ArgumentException("width_factor must be between 0 and 10.");
            var prm = t.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE); Need(prm, "width_factor"); prm.Set(wf); changed.Add("width_factor");
        }
        if (Has(p, "color"))
        {
            var col = DocOps.ColorOf(p["color"], "color");
            var prm = t.get_Parameter(BuiltInParameter.LINE_COLOR); Need(prm, "color");
            prm.Set(col.Red | (col.Green << 8) | (col.Blue << 16)); changed.Add("color");
        }
        if (Has(p, "line_weight"))
        {
            var prm = t.get_Parameter(BuiltInParameter.LINE_PEN); Need(prm, "line_weight"); prm.Set(Int(p, "line_weight", 1, 1, 16)); changed.Add("line_weight");
        }
    }

    /// <summary>The type to change: an existing one by name, or a copy of 'from' (default the model's default) under 'name'.</summary>
    private static ElementType TypeToSet(Document doc, Obj p, Type cls, ElementType dflt, out bool created)
    {
        string name = NeedStr(p, "name");
        var existing = new FilteredElementCollector(doc).OfClass(cls).Cast<ElementType>().FirstOrDefault(t => Same(t.Name, name));
        created = false;
        if (existing != null && !Has(p, "from")) return existing;
        if (existing != null) throw new ArgumentException($"A type named '{name}' already exists: leave out 'from' to change it.");
        var source = Has(p, "from") ? Find.TypeOf(doc, Str(p, "from"), null, cls) : dflt
                     ?? throw new ArgumentException("No type to copy: give 'from'.");
        created = true;
        return source.Duplicate(name);
    }

    private static object TextTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var dflt = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)) as ElementType;
        var t = TypeToSet(doc, p, typeof(TextNoteType), dflt, out bool created);
        var changed = new List<string>();
        TypeText(doc, t, p, changed);
        if (Str(p, "background") is string bg)
        {
            string b = Choice(p, "background", "opaque", "opaque", "transparent");
            t.get_Parameter(BuiltInParameter.TEXT_BACKGROUND).Set(b == "transparent" ? 1 : 0); changed.Add("background");
        }
        if (Bool(p, "border") is bool border) { t.get_Parameter(BuiltInParameter.TEXT_BOX_VISIBILITY).Set(border ? 1 : 0); changed.Add("border"); }
        if (Dbl(p, "tab_size") is double tab) { t.get_Parameter(BuiltInParameter.TEXT_TAB_SIZE).Set(U.In(tab)); changed.Add("tab_size"); }
        if (Str(p, "arrowhead") is string ah)
        {
            var prm = t.get_Parameter(BuiltInParameter.LEADER_ARROWHEAD) ?? throw new ArgumentException($"Type '{t.Name}' has no leader arrowhead.");
            ElementId id = ElementId.InvalidElementId;
            if (!Same(ah, "none"))
                id = new FilteredElementCollector(doc).OfClass(typeof(ElementType)).Cast<ElementType>()
                        .FirstOrDefault(e => e.FamilyName == "Arrowhead" && Same(e.Name, ah))?.Id
                     ?? throw new ArgumentException($"No arrowhead type named '{ah}' (Manage > Additional Settings > Arrowheads lists them).");
            prm.Set(id); changed.Add("arrowhead");
        }
        if (!created && changed.Count == 0) throw new ArgumentException("Nothing to change: give font, size, bold, italic, underline, width_factor, color, line_weight, background, border, tab_size or arrowhead (or 'from' to make a new type).");
        return new { type = t.Name, id = t.Id.Value, created, changed };
    }

    private static object DimensionTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var dflt = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType)) as ElementType;
        var t = (DimensionType)TypeToSet(doc, p, typeof(DimensionType), dflt, out bool created);
        var changed = new List<string>();
        TypeText(doc, t, p, changed);
        if (TryText(p, "prefix", out var pf)) { t.Prefix = pf; changed.Add("prefix"); }
        if (TryText(p, "suffix", out var sf)) { t.Suffix = sf; changed.Add("suffix"); }
        if (Has(p, "unit") || Has(p, "decimals"))
        {
            var fo = t.GetUnitsFormatOptions();
            var unit = Choice(p, "unit", "mm", "mm", "cm", "m");
            var id = unit == "m" ? UnitTypeId.Meters : unit == "cm" ? UnitTypeId.Centimeters : UnitTypeId.Millimeters;
            int dec = Int(p, "decimals", unit == "mm" ? 0 : 2, 0, 6);
            var opt = new FormatOptions(id) { Accuracy = Math.Pow(10, -dec) };
            t.SetUnitsFormatOptions(opt);
            changed.Add("unit");
        }
        if (!created && changed.Count == 0) throw new ArgumentException("Nothing to change: give font, size, bold, italic, underline, width_factor, color, line_weight, prefix, suffix, unit or decimals (or 'from' to make a new type).");
        return new { type = t.Name, id = t.Id.Value, style = t.StyleType.ToString(), created, changed };
    }

    // ---------------------------------------------------------------- text notes

    private static readonly Dictionary<string, ListType> Lists = new Dictionary<string, ListType>(StringComparer.OrdinalIgnoreCase)
    {
        ["none"] = ListType.None, ["bullet"] = ListType.Bullet, ["numbers"] = ListType.ArabicNumbers,
        ["lower_letters"] = ListType.LowerCaseLetters, ["upper_letters"] = ListType.UpperCaseLetters,
    };

    private static HorizontalTextAlignment HAlign(string a) =>
        Same(a, "center") || Same(a, "centre") ? HorizontalTextAlignment.Center : Same(a, "right") ? HorizontalTextAlignment.Right
        : Same(a, "left") ? HorizontalTextAlignment.Left : throw new ArgumentException($"align '{a}': use left, center or right.");

    private static VerticalTextAlignment VAlign(string a) =>
        Same(a, "middle") ? VerticalTextAlignment.Middle : Same(a, "bottom") ? VerticalTextAlignment.Bottom
        : Same(a, "top") ? VerticalTextAlignment.Top : throw new ArgumentException($"valign '{a}': use top, middle or bottom.");

    /// <summary>Formatting for the whole note or for one piece of its text: bold, italic, underline, all caps,
    /// superscript, subscript, list type.</summary>
    internal static List<string> Format(TextNote note, Obj p)
    {
        var changed = new List<string>();
        if (!(new[] { "bold", "italic", "underline", "all_caps", "superscript", "subscript", "list" }.Any(p.ContainsKey))) return changed;
        var ft = note.GetFormattedText();
        string plain = ft.GetPlainText();
        var ranges = new List<TextRange>();
        if (Str(p, "range") is string piece)
        {
            int from = 0;
            while (from < plain.Length)
            {
                var r = ft.Find(piece, from, true, false);
                if (r == null || r.Length == 0) break;
                ranges.Add(r);
                from = r.Start + r.Length;
                if (!Flag(p, "all_matches", true)) break;
            }
            if (ranges.Count == 0) throw new ArgumentException($"'{piece}' is not in the note's text.");
        }
        else ranges.Add(new TextRange(0, plain.Length));
        foreach (var r in ranges)
        {
            if (Bool(p, "bold") is bool b) { ft.SetBoldStatus(r, b); changed.Add("bold"); }
            if (Bool(p, "italic") is bool i) { ft.SetItalicStatus(r, i); changed.Add("italic"); }
            if (Bool(p, "underline") is bool u) { ft.SetUnderlineStatus(r, u); changed.Add("underline"); }
            if (Bool(p, "all_caps") is bool ac) { ft.SetAllCapsStatus(r, ac); changed.Add("all_caps"); }
            if (Bool(p, "superscript") is bool sp) { ft.SetSuperscriptStatus(r, sp); changed.Add("superscript"); }
            if (Bool(p, "subscript") is bool sb) { ft.SetSubscriptStatus(r, sb); changed.Add("subscript"); }
            if (Str(p, "list") is string lt)
            {
                if (!Lists.TryGetValue(lt.Trim(), out var type)) throw new ArgumentException($"list '{lt}': use {string.Join(" | ", Lists.Keys)}.");
                ft.SetListType(r, type); changed.Add("list");
            }
        }
        note.SetFormattedText(ft);
        return changed.Distinct().ToList();
    }

    /// <summary>Leaders: list of {end: point, elbow?: point, side?: left | right, arc?: bool}.</summary>
    internal static int AddLeaders(TextNote note, Obj p, double z)
    {
        int n = 0;
        foreach (var lo in ObjList(p, "leaders", 20, required: false))
        {
            bool right = Same(Str(lo, "side") ?? "left", "right"), arc = Flag(lo, "arc", false);
            var kind = arc ? (right ? TextNoteLeaderTypes.TNLT_ARC_R : TextNoteLeaderTypes.TNLT_ARC_L)
                           : (right ? TextNoteLeaderTypes.TNLT_STRAIGHT_R : TextNoteLeaderTypes.TNLT_STRAIGHT_L);
            var leader = note.AddLeader(kind);
            leader.End = U.NeedPt(lo, "end", z);
            if (Has(lo, "elbow") && !arc) leader.Elbow = U.NeedPt(lo, "elbow", z);
            n++;
        }
        return n;
    }

    /// <summary>Width, alignment, rotation-readability shared by create and set.</summary>
    internal static List<string> Layout(TextNote note, Obj p)
    {
        var changed = new List<string>();
        if (Dbl(p, "width") is double w)
        {
            double ft = U.In(w), min = note.GetMinimumAllowedWidth(), max = note.GetMaximumAllowedWidth();
            if (ft < min || ft > max) throw new ArgumentException($"width {w}: this text type allows {U.Out(min)} to {U.Out(max)} (on paper, request units).");
            note.Width = ft; changed.Add("width");
        }
        if (Str(p, "align") is string a) { note.HorizontalAlignment = HAlign(a); changed.Add("align"); }
        if (Str(p, "valign") is string va) { note.VerticalAlignment = VAlign(va); changed.Add("valign"); }
        if (Bool(p, "keep_readable") is bool kr) { note.KeepRotatedTextReadable = kr; changed.Add("keep_readable"); }
        return changed;
    }

    private static object TextNoteSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var notes = Ids(p, "ids", 2000).Select(id => Find.Elem(doc, id) as TextNote ?? throw new ArgumentException($"{id.Value} is not a text note.")).ToList();
        var done = new List<object>();
        foreach (var n in notes)
        {
            var changed = new List<string>();
            var view = doc.GetElement(n.OwnerViewId) as View;
            double z = view?.GenLevel?.ProjectElevation ?? n.Coord.Z;
            if (Str(p, "text") is string text) { n.Text = text; changed.Add("text"); }
            if (Str(p, "append") is string add) { n.Text = n.Text.TrimEnd('\r', '\n') + "\r" + add; changed.Add("append"); }
            if (Str(p, "type") is string tn) { n.ChangeTypeId(Find.TypeOf(doc, tn, null, typeof(TextNoteType)).Id); changed.Add("type"); }
            changed.AddRange(Layout(n, p));
            if (Has(p, "position")) { n.Coord = U.NeedPt(p, "position", z); changed.Add("position"); }
            if (Dbl(p, "dx") is double || Dbl(p, "dy") is double)
            {
                ElementTransformUtils.MoveElement(doc, n.Id, new XYZ(U.In(Dbl(p, "dx") ?? 0), U.In(Dbl(p, "dy") ?? 0), 0));
                changed.Add("moved");
            }
            if (Dbl(p, "rotate") is double deg && view != null)
            {
                ElementTransformUtils.RotateElement(doc, n.Id, Line.CreateUnbound(n.Coord, view.ViewDirection), U.Rad(deg));
                changed.Add("rotated");
            }
            if (Flag(p, "remove_leaders", false)) { n.RemoveLeaders(); changed.Add("remove_leaders"); }
            if (AddLeaders(n, p, z) > 0) changed.Add("leaders");
            changed.AddRange(Format(n, p));
            if (changed.Count == 0)
                throw new ArgumentException("Nothing to change: give text, append, type, width, align, valign, keep_readable, position, dx / dy, rotate, " +
                                            "leaders, remove_leaders, or formatting (bold, italic, underline, all_caps, superscript, subscript, list; with range for part of the text).");
            done.Add(new { id = n.Id.Value, changed = changed.Distinct().ToList(), text = n.Text, leaders = n.LeaderCount });
        }
        return new { notes = done.Count, items = done };
    }

    private static object TextFindReplace(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string find = NeedStr(p, "find");
        if (find.Length == 0) throw new ArgumentException("'find' is empty.");
        string repl = Has(p, "replace") ? (p["replace"] == null ? "" : Text(p["replace"])) : throw new ArgumentException("Give 'replace' (\"\" deletes the text found).");
        bool matchCase = Flag(p, "match_case", false), whole = Flag(p, "whole_word", false);
        IEnumerable<TextNote> notes;
        if (Has(p, "views") || Has(p, "view"))
        {
            var views = (Has(p, "views") ? StrList(p, "views", 2000) : new List<string> { Ref(p, "view") }).Select(v => Find.ViewOf(doc, v)).ToList();
            // a sheet also covers the views placed on it
            var ids = new HashSet<ElementId>(views.Select(v => v.Id));
            foreach (var s in views.OfType<ViewSheet>()) foreach (var id in s.GetAllPlacedViews()) ids.Add(id);
            notes = new FilteredElementCollector(doc).OfClass(typeof(TextNote)).Cast<TextNote>().Where(n => ids.Contains(n.OwnerViewId));
        }
        else notes = new FilteredElementCollector(doc).OfClass(typeof(TextNote)).Cast<TextNote>();
        int total = 0;
        var changedNotes = new List<object>();
        foreach (var n in notes)
        {
            var ft = n.GetFormattedText();
            int count = 0, from = 0, guard = 0;
            while (guard++ < 10000)
            {
                var r = ft.Find(find, from, matchCase, whole);
                if (r == null || r.Length == 0) break;
                ft.SetPlainText(r, repl);   // keeps the formatting of the text around it
                count++;
                from = r.Start + repl.Length;
                if (from >= ft.GetPlainText().Length) break;
            }
            if (count == 0) continue;
            n.SetFormattedText(ft);
            total += count;
            changedNotes.Add(new { id = n.Id.Value, view = doc.GetElement(n.OwnerViewId)?.Name, replaced = count, text = n.Text });
        }
        return new { find, replace = repl, replaced = total, notes = changedNotes.Count, items = changedNotes.Take(500).ToList(),
                     note = "Text notes only: tag text comes from element parameters (set_parameters), dimension text from dimension_set." };
    }

    // ---------------------------------------------------------------- generic annotation symbols

    private static object SymbolPlace(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p);
        if (view is View3D) throw new ArgumentException("Annotation symbols go in 2D views (plan, section, elevation, drafting, legend, sheet).");
        var sym = Find.TypeOf(doc, NeedStr(p, "type"), null, typeof(FamilySymbol)) as FamilySymbol;
        var cat = sym.Category?.Id.Value ?? 0;
        if (sym.Family.FamilyPlacementType != FamilyPlacementType.ViewBased)
            throw new ArgumentException($"'{sym.FamilyName} : {sym.Name}' is not an annotation symbol (generic annotation or another view-based family): use family_place.");
        if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }
        double z = view.GenLevel?.ProjectElevation ?? 0;
        var pts = U.PtList(p, "points", 1, 2000, z);
        double rot = Dbl(p, "rotation") ?? 0;
        var ids = new List<long>();
        foreach (var pt in pts)
        {
            var fi = doc.Create.NewFamilyInstance(pt, sym, view);
            if (Math.Abs(rot) > 1e-9) ElementTransformUtils.RotateElement(doc, fi.Id, Line.CreateUnbound(pt, view.ViewDirection), U.Rad(rot));
            ids.Add(fi.Id.Value);
        }
        return new { placed = ids.Count, ids, type = sym.FamilyName + " : " + sym.Name, view = view.Name };
    }
}
