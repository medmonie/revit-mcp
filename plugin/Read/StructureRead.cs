namespace RevitMcpBridge;

/// <summary>Structural section shapes and properties of framing and column types (StructuralSectionUtils). Reads only.</summary>
internal static class StructureRead
{
    private const double MmFt = 304.8, CmFt = 30.48;

    public static object SectionProperties(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        IEnumerable<FamilySymbol> types;
        if (Has(p, "types"))
            types = StrList(p, "types", 500).Select(t => Find.TypeOf(doc, t, null) as FamilySymbol
                                                     ?? throw new ArgumentException($"'{t}' is not a loadable family type."));
        else
        {
            var cats = Find.Cats(doc, p, "category", BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns);
            types = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Where(s => s.Category != null && cats.Contains((BuiltInCategory)s.Category.Id.Value))
                .OrderBy(s => s.Category.Name).ThenBy(s => s.FamilyName).ThenBy(s => s.Name);
        }
        bool usedOnly = Flag(p, "used_only", false);
        HashSet<long> used = null;
        if (usedOnly)
            used = new HashSet<long>(new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Select(i => i.Symbol.Id.Value));
        int limit = Int(p, "limit", 300, 1, 2000);
        var rows = new List<object>(); int withoutSection = 0;
        foreach (var t in types)
        {
            if (used != null && !used.Contains(t.Id.Value)) continue;
            if (rows.Count >= limit) break;
            RStruct.StructuralSections.StructuralSection s = null; string apiNote = null;
            try { s = RStruct.StructuralSections.StructuralSectionUtils.GetStructuralSection(doc, t.Id); }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException || ex is InvalidOperationException) { apiNote = ex.Message; }
            // the type's own section parameters (Structural Section Geometry / Dimensions / Analysis groups), as Revit shows them
            var shown = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (Parameter prm in t.Parameters)
            {
                ForgeTypeId g;
                try { g = prm.Definition.GetGroupTypeId(); } catch { continue; }
                if (g != GroupTypeId.StructuralSectionGeometry && g != GroupTypeId.StructuralSectionDimensions && g != GroupTypeId.StructuralAnalysis) continue;
                if (!prm.HasValue) continue;
                string v = prm.StorageType == StorageType.String ? prm.AsString() : prm.AsValueString();
                if (!string.IsNullOrEmpty(v)) shown[prm.Definition.Name] = v;
            }
            string shapeParam = t.get_Parameter(BuiltInParameter.STRUCTURAL_SECTION_SHAPE)?.AsValueString();
            if (s == null)
            {
                if (shown.Count == 0) withoutSection++;
                rows.Add(new { type = Find.TypeLabel(t), id = t.Id.Value, category = t.Category?.Name, section = (string)null, sectionShapeParameter = shapeParam,
                               apiNote = apiNote ?? (shown.Count > 0 ? "Revit returned no structural section object; the type's section parameters are listed" : null),
                               parameters = shown.Count > 0 ? shown : null });
                continue;
            }
            var dims = new SortedDictionary<string, double>(StringComparer.Ordinal);
            var props = new SortedDictionary<string, double>(StringComparer.Ordinal);
            foreach (var pi in s.GetType().GetProperties())
            {
                if (pi.PropertyType != typeof(double) || pi.GetIndexParameters().Length > 0) continue;
                double v;
                try { v = (double)pi.GetValue(s); } catch { continue; }
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                string n = pi.Name;
                string key = char.ToLowerInvariant(n[0]) + n.Substring(1);
                if (pi.DeclaringType == typeof(RStruct.StructuralSections.StructuralSection))
                {
                    if (n == "NominalWeight") continue;   // given below from the type parameter, with its unit
                    if (n.Contains("Angle")) props[key + "Deg"] = Math.Round(v * 180 / Math.PI, 4);
                    else if (n.Contains("Area")) props[key + "Cm2"] = Math.Round(v * CmFt * CmFt, 4);
                    else if (n.Contains("MomentOfInertia")) props[key + "Cm4"] = Math.Round(v * Math.Pow(CmFt, 4), 3);
                    else if (n.Contains("Modulus")) props[key + "Cm3"] = Math.Round(v * Math.Pow(CmFt, 3), 3);
                    else if (n == "WarpingConstant") props[key + "Cm6"] = Math.Round(v * Math.Pow(CmFt, 6), 1);
                    else props[key + "Mm"] = Math.Round(v * MmFt, 2);
                }
                else if (n.Contains("Angle") || n.Contains("Slope")) dims[key + "Deg"] = Math.Round(v * 180 / Math.PI, 4);
                else dims[key + "Mm"] = Math.Round(v * MmFt, 2);
            }
            bool computed = props.Values.Any(v => Math.Abs(v) > 1e-9);
            string weight = t.LookupParameter("Nominal Weight")?.AsValueString() ?? t.get_Parameter(BuiltInParameter.STRUCTURAL_SECTION_COMMON_NOMINAL_WEIGHT)?.AsValueString();
            rows.Add(new
            {
                type = Find.TypeLabel(t), id = t.Id.Value, category = t.Category?.Name,
                section = s.StructuralSectionShapeName, shape = s.StructuralSectionShape.ToString(), generalShape = s.StructuralSectionGeneralShape.ToString(),
                sectionName = s.SectionNameKey, nominalWeight = weight, dimensions = dims, properties = computed ? props : null,
                propertiesNote = computed ? null : "Revit has not computed the section properties of this type (all zero)", parameters = shown.Count > 0 ? shown : null,
            });
        }
        return new
        {
            count = rows.Count, withoutSectionData = withoutSection,
            units = "dimensions mm (angles deg); areas cm2, moments of inertia cm4, section moduli cm3, warping constant cm6; nominal weight as the type shows it",
            note = withoutSectionData(withoutSection), types = rows,
        };
    }

    private static string withoutSectionData(int n) => n == 0 ? null :
        $"{n} types have no structural section data and no section parameters: use get_element on the type for its own parameters.";
}
