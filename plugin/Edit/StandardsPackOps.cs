using System.Reflection;

namespace RevitMcpBridge;

/// <summary>Roadmap phase 24 (0.47.0, gaps G29 to G31): the template standards pack. Project units, object styles
/// (categories and subcategories, line styles included), line patterns, phase filters and saved selection sets. Every
/// value is the office template's, as given.</summary>
internal static class StandardsPackOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["units_set"] = UnitsSet;
        ops["object_style_set"] = ObjectStyleSet;
        ops["line_pattern_create"] = LinePatternCreate;
        ops["phase_filter_create"] = PhaseFilterCreate;
        ops["selection_set_create"] = SelectionSetCreate;
    }

    // ------------------------------------------------------------------ G29 units

    /// <summary>A ForgeTypeId by its property name on SpecTypeId / UnitTypeId (e.g. Length, Millimeters), case and _ ignored.</summary>
    private static ForgeTypeId Typed(Type holder, string name, string what)
    {
        string key = name.Replace("_", "").Replace(" ", "");
        var props = holder.GetProperties(BindingFlags.Public | BindingFlags.Static).Where(pr => pr.PropertyType == typeof(ForgeTypeId)).ToList();
        var hit = props.FirstOrDefault(pr => pr.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (hit == null)
        {
            var near = props.Where(pr => pr.Name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0).Select(pr => pr.Name).Take(12).ToList();
            throw new ArgumentException($"{what}: unknown '{name}'." + (near.Count > 0 ? " Did you mean: " + string.Join(", ", near) + "?" : ""));
        }
        return (ForgeTypeId)hit.GetValue(null);
    }

    private static object UnitsSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var units = doc.GetUnits();
        var rows = new List<object>();
        if (Has(p, "specs"))
            foreach (var kv in Sub(p, "specs"))
            {
                var spec = Typed(typeof(SpecTypeId), kv.Key, "specs");
                if (!Units.IsModifiableSpec(spec)) throw new ArgumentException($"specs.{kv.Key} cannot be changed in the project units.");
                var o = kv.Value as Obj ?? throw new ArgumentException($"specs.{kv.Key} must be {{unit, accuracy?, symbol?}}.");
                var fo = new FormatOptions(units.GetFormatOptions(spec));
                fo.UseDefault = false;
                if (Str(o, "unit") is string un)
                {
                    var unit = Typed(typeof(UnitTypeId), un, $"specs.{kv.Key}.unit");
                    if (!UnitUtils.IsValidUnit(spec, unit))
                        throw new ArgumentException($"specs.{kv.Key}: {un} is not a unit of this spec. Valid: " +
                            string.Join(", ", UnitUtils.GetValidUnits(spec).Select(LabelUtils.GetLabelForUnit).Take(20)) + ".");
                    fo.SetUnitTypeId(unit);
                    // the symbol of the old unit does not fit the new one
                    fo.SetSymbolTypeId(new ForgeTypeId());
                }
                if (Dbl(o, "accuracy") is double acc)
                {
                    if (!fo.IsValidAccuracy(acc)) throw new ArgumentException($"specs.{kv.Key}: accuracy {acc} is not valid for {LabelUtils.GetLabelForUnit(fo.GetUnitTypeId())}.");
                    fo.Accuracy = acc;
                }
                if (Str(o, "symbol") is string sym)
                {
                    var valid = fo.GetValidSymbols().Where(s => !s.Empty()).ToList();
                    var hit = valid.FirstOrDefault(s => LabelUtils.GetLabelForSymbol(s).Equals(sym, StringComparison.Ordinal))
                              ?? valid.FirstOrDefault(s => LabelUtils.GetLabelForSymbol(s).Equals(sym, StringComparison.OrdinalIgnoreCase));
                    if (sym.Length == 0 || sym.Equals("none", StringComparison.OrdinalIgnoreCase)) fo.SetSymbolTypeId(new ForgeTypeId());
                    else if (hit == null) throw new ArgumentException($"specs.{kv.Key}: symbol '{sym}' is not offered. Valid: {string.Join(", ", valid.Select(LabelUtils.GetLabelForSymbol))}.");
                    else fo.SetSymbolTypeId(hit);
                }
                if (Bool(o, "suppress_trailing_zeros") is bool z && fo.CanSuppressTrailingZeros()) fo.SuppressTrailingZeros = z;
                if (Bool(o, "digit_grouping") is bool g) fo.UseDigitGrouping = g;
                units.SetFormatOptions(spec, fo);
                rows.Add(new { spec = LabelUtils.GetLabelForSpec(spec), unit = LabelUtils.GetLabelForUnit(fo.GetUnitTypeId()), accuracy = fo.Accuracy,
                               symbol = fo.GetSymbolTypeId().Empty() ? "" : LabelUtils.GetLabelForSymbol(fo.GetSymbolTypeId()) });
            }
        if (Str(p, "decimal_symbol") is string ds)
            units.DecimalSymbol = Choice(p, "decimal_symbol", null, "dot", "comma") == "dot" ? DecimalSymbol.Dot : DecimalSymbol.Comma;
        if (Str(p, "digit_grouping_symbol") is string gs)
        {
            string g2 = Choice(p, "digit_grouping_symbol", null, "dot", "comma", "apostrophe", "space");
            units.DigitGroupingSymbol = g2 == "dot" ? DigitGroupingSymbol.Dot : g2 == "comma" ? DigitGroupingSymbol.Comma
                                      : g2 == "apostrophe" ? DigitGroupingSymbol.Apostrophe : DigitGroupingSymbol.Space;
        }
        if (rows.Count == 0 && !Has(p, "decimal_symbol") && !Has(p, "digit_grouping_symbol"))
            throw new ArgumentException("Give specs, decimal_symbol or digit_grouping_symbol.");
        doc.SetUnits(units);
        return new { specs = rows, decimalSymbol = units.DecimalSymbol.ToString(), digitGrouping = units.DigitGroupingSymbol.ToString(),
                     note = "Project display units only. The bridge's own units (mm by default) do not change." };
    }

    // ------------------------------------------------------------------ G30 object styles and line patterns

    internal static ElementId PatternId(Document doc, string name)
    {
        if (name.Equals("solid", StringComparison.OrdinalIgnoreCase)) return LinePatternElement.GetSolidPatternId();
        return LinePatternElement.GetLinePatternElementByName(doc, name)?.Id
               ?? new FilteredElementCollector(doc).OfClass(typeof(LinePatternElement)).Cast<LinePatternElement>()
                   .FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id
               ?? throw new ArgumentException($"No line pattern '{name}'. line_pattern_create makes one.");
    }

    private static Color ColorOf(object v, string what)
    {
        if (v is string s && s.StartsWith("#") && s.Length == 7)
            return new Color(Convert.ToByte(s.Substring(1, 2), 16), Convert.ToByte(s.Substring(3, 2), 16), Convert.ToByte(s.Substring(5, 2), 16));
        if (v is List<object> l && l.Count == 3)
        {
            byte b(int i) => (byte)IntegerValue(Math.Max(0, Math.Min(255, Number(l[i], what))), what);
            return new Color(b(0), b(1), b(2));
        }
        throw new ArgumentException($"{what} must be \"#RRGGBB\" or [r, g, b].");
    }

    private static object ObjectStyleSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var parent = Category.GetCategory(doc, Find.Cat(doc, NeedStr(p, "category")))
                     ?? throw new ArgumentException("That category does not exist in this model.");
        Category cat = parent;
        bool created = false;
        if (Str(p, "subcategory") is string subName)
        {
            cat = parent.SubCategories.Cast<Category>().FirstOrDefault(s => s.Name.Equals(subName, StringComparison.OrdinalIgnoreCase));
            if (cat == null)
            {
                if (!Flag(p, "create", false)) throw new ArgumentException($"{parent.Name} has no subcategory '{subName}'. Give create: true to make it.");
                if (!parent.CanAddSubcategory) throw new ArgumentException($"Revit does not allow subcategories of {parent.Name}.");
                cat = doc.Settings.Categories.NewSubcategory(parent, subName);
                created = true;
            }
        }
        else if (Flag(p, "create", false)) throw new ArgumentException("create goes with subcategory.");
        int weightMax = 16;
        if (Dbl(p, "projection_weight") is double pw) cat.SetLineWeight(IntegerValue(pw, "projection_weight"), GraphicsStyleType.Projection);
        if (Dbl(p, "cut_weight") is double cw)
        {
            if (!cat.IsCuttable) throw new ArgumentException($"{cat.Name} is not cut, so it has no cut line weight.");
            cat.SetLineWeight(IntegerValue(cw, "cut_weight"), GraphicsStyleType.Cut);
        }
        foreach (var k in new[] { "projection_weight", "cut_weight" })
            if (Dbl(p, k) is double w && (w < 1 || w > weightMax)) throw new ArgumentException($"{k} is a Revit pen number, 1 to 16.");
        if (Has(p, "color")) cat.LineColor = ColorOf(p["color"], "color");
        if (Str(p, "line_pattern") is string lp) cat.SetLinePatternId(PatternId(doc, lp), GraphicsStyleType.Projection);
        if (Str(p, "cut_line_pattern") is string clp) cat.SetLinePatternId(PatternId(doc, clp), GraphicsStyleType.Cut);
        if (Str(p, "material") is string mn) cat.Material = DataOps.MaterialOf(doc, mn);
        var col = cat.LineColor;
        return new
        {
            category = parent.Name, subcategory = cat.Id == parent.Id ? null : cat.Name, id = cat.Id.Value, created,
            projectionWeight = cat.GetLineWeight(GraphicsStyleType.Projection), cutWeight = cat.IsCuttable ? cat.GetLineWeight(GraphicsStyleType.Cut) : (int?)null,
            color = col != null && col.IsValid ? $"#{col.Red:X2}{col.Green:X2}{col.Blue:X2}" : null,
            linePattern = doc.GetElement(cat.GetLinePatternId(GraphicsStyleType.Projection))?.Name ?? (cat.GetLinePatternId(GraphicsStyleType.Projection) == LinePatternElement.GetSolidPatternId() ? "Solid" : null),
            material = cat.Material?.Name,
            note = parent.Id.Value == (long)BuiltInCategory.OST_Lines ? "A subcategory of Lines is a line style (detail_lines_create line_style)." : null,
        };
    }

    private static object LinePatternCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var segs = new List<LinePatternSegment>();
        foreach (var s in ObjList(p, "segments", 50))
        {
            string kind = Choice(s, "kind", null, "dash", "space", "dot");
            double len = kind == "dot" ? 0 : U.Len(s, "length", -1);
            if (kind != "dot" && len <= 0) throw new ArgumentException($"A {kind} needs a length more than 0.");
            segs.Add(new LinePatternSegment(kind == "dash" ? LinePatternSegmentType.Dash : kind == "space" ? LinePatternSegmentType.Space : LinePatternSegmentType.Dot, len));
        }
        if (segs.Count < 2) throw new ArgumentException("A line pattern needs at least two segments (e.g. a dash and a space).");
        var lp = new LinePattern(name);
        lp.SetSegments(segs);
        var existing = new FilteredElementCollector(doc).OfClass(typeof(LinePatternElement)).Cast<LinePatternElement>()
            .FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        string ifExists = Choice(p, "if_exists", "fail", "fail", "skip", "update");
        if (existing != null && ifExists == "fail") throw new ArgumentException($"A line pattern '{name}' exists. Give if_exists: skip or update.");
        if (existing != null && ifExists == "skip") return new { id = existing.Id.Value, name, skipped = true };
        LinePatternElement el;
        if (existing != null) { existing.SetLinePattern(lp); el = existing; }
        else el = LinePatternElement.Create(doc, lp);
        return new { id = el.Id.Value, name = el.Name, segments = segs.Count, updated = existing != null };
    }

    // ------------------------------------------------------------------ G31 phase filters and selection sets

    private static PhaseStatusPresentation Presentation(Obj p, string key)
    {
        string v = Choice(p, key, "by_category", "by_category", "overridden", "not_displayed");
        return v == "by_category" ? PhaseStatusPresentation.ShowByCategory : v == "overridden" ? PhaseStatusPresentation.ShowOverriden : PhaseStatusPresentation.DontShow;
    }

    private static object PhaseFilterCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var existing = new FilteredElementCollector(doc).OfClass(typeof(PhaseFilter)).Cast<PhaseFilter>()
            .FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        string ifExists = Choice(p, "if_exists", "fail", "fail", "skip", "update");
        if (existing != null && ifExists == "fail") throw new ArgumentException($"A phase filter '{name}' exists. Give if_exists: skip or update.");
        if (existing != null && ifExists == "skip") return new { id = existing.Id.Value, name, skipped = true };
        var pf = existing ?? PhaseFilter.Create(doc, name);
        var statuses = new[] { ("new", ElementOnPhaseStatus.New), ("existing", ElementOnPhaseStatus.Existing),
                               ("demolished", ElementOnPhaseStatus.Demolished), ("temporary", ElementOnPhaseStatus.Temporary) };
        var rows = new Obj();
        foreach (var (key, st) in statuses)
        {
            if (Has(p, key) || existing == null) pf.SetPhaseStatusPresentation(st, Presentation(p, key));
            rows[key] = pf.GetPhaseStatusPresentation(st).ToString();
        }
        return new { id = pf.Id.Value, name = pf.Name, updated = existing != null, presentation = rows };
    }

    private static object SelectionSetCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var ids = Ids(p, "ids", 20000).Where(id => doc.GetElement(id) != null).ToList();
        if (ids.Count == 0) throw new ArgumentException("None of those ids exist in this model.");
        var existing = new FilteredElementCollector(doc).OfClass(typeof(SelectionFilterElement)).Cast<SelectionFilterElement>()
            .FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        string mode = Choice(p, "if_exists", "fail", "fail", "replace", "add");
        if (existing != null && mode == "fail") throw new ArgumentException($"A selection set '{name}' exists. Give if_exists: replace or add.");
        if (existing == null && new FilteredElementCollector(doc).OfClass(typeof(FilterElement)).Cast<FilterElement>()
                .Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A view filter is already named '{name}'; selection sets and filters share names.");
        var set = existing ?? SelectionFilterElement.Create(doc, name);
        if (existing != null && mode == "add") set.AddSet(ids); else set.SetElementIds(ids);
        return new { id = set.Id.Value, name = set.Name, elements = set.GetElementIds().Count, updated = existing != null,
                     note = "A saved selection (Manage > Selection > Load). filter_apply can use it as a view filter by name." };
    }
}
