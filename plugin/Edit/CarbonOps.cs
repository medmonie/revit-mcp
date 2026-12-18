namespace RevitMcpBridge;

/// <summary>
/// Roadmap phase 24 (0.50.0, G33, Revit 2027): embodied carbon assets on materials, and a shared parameter file written
/// from the model. Revit 2027 gives add-ins no way to set a carbon coefficient (no setter, no parameter), so the MCP assigns
/// carbon assets the engineer made or picked in Revit, creates empty named ones, and records the source text.
/// On Revit 2024 both operations are refused with the reason.
/// </summary>
internal static class CarbonOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["material_carbon_set"] = MaterialCarbonSet;
        ops["shared_parameter_file_write"] = SharedParameterFileWrite;
    }

#if REVIT2024
    private static object MaterialCarbonSet(EditContext c, Obj p) =>
        throw new InvalidOperationException("material_carbon_set needs Revit 2027 (embodied carbon assets do not exist before).");
    // parameters read on Revit 2027 only: materials, asset, from_material, new_asset, remove, source, if_exists, coefficient, unit

    private static object SharedParameterFileWrite(EditContext c, Obj p) =>
        throw new InvalidOperationException("shared_parameter_file_write needs Revit 2027 (ParameterUtils.WriteSharedParametersToFile does not exist before). "
            + "On 2024, list_parameters lists the shared parameters with their GUIDs.");
    // parameters read on Revit 2027 only: folder, name, overwrite
#else
    private static readonly Dictionary<string, (EmbodiedCarbonCoefficientUnitType kind, ForgeTypeId param, ForgeTypeId unit, string label)> Units =
        new Dictionary<string, (EmbodiedCarbonCoefficientUnitType, ForgeTypeId, ForgeTypeId, string)>
        {
            ["per_mass"] = (EmbodiedCarbonCoefficientUnitType.PerMass, ParameterTypeId.CarbonMaterialParamCoefficientPerMass, UnitTypeId.KilogramsCarbonDioxidePerKilogram, "kgCO2e/kg"),
            ["per_volume"] = (EmbodiedCarbonCoefficientUnitType.PerVolume, ParameterTypeId.CarbonMaterialParamCoefficientPerVolume, UnitTypeId.KilogramsCarbonDioxidePerCubicMeter, "kgCO2e/m3"),
            ["per_area"] = (EmbodiedCarbonCoefficientUnitType.PerArea, ParameterTypeId.CarbonMaterialParamCoefficientPerArea, UnitTypeId.KilogramsCarbonDioxidePerSquareMeter, "kgCO2e/m2"),
            ["per_length"] = (EmbodiedCarbonCoefficientUnitType.PerLength, ParameterTypeId.CarbonMaterialParamCoefficientPerLength, UnitTypeId.KilogramsCarbonDioxidePerMeter, "kgCO2e/m"),
            ["per_item"] = (EmbodiedCarbonCoefficientUnitType.PerItem, ParameterTypeId.CarbonMaterialParamCoefficientPerItem, UnitTypeId.KilogramsCarbonDioxidePerItem, "kgCO2e/item"),
            ["per_energy"] = (EmbodiedCarbonCoefficientUnitType.PerEnergy, ParameterTypeId.CarbonMaterialParamCoefficientPerEnergy, UnitTypeId.KilogramsCarbonDioxidePerKilowattHour, "kgCO2e/kWh"),
        };

    internal static string UnitName(EmbodiedCarbonCoefficientUnitType t) => Units.FirstOrDefault(u => u.Value.kind == t).Key ?? t.ToString();
    internal static string UnitLabel(EmbodiedCarbonCoefficientUnitType t) => Units.FirstOrDefault(u => u.Value.kind == t).Value.label;

    internal static double ToUser(double internalValue, EmbodiedCarbonCoefficientUnitType t)
    {
        var u = Units.FirstOrDefault(x => x.Value.kind == t);
        if (u.Key == null) return internalValue;
        try { return Math.Round(UnitUtils.ConvertFromInternalUnits(internalValue, u.Value.unit), 6); } catch { return internalValue; }
    }

    internal static EmbodiedCarbonAsset AssetOf(PropertySetElement pse)
    {
        try { return pse?.GetEmbodiedCarbonAsset(); } catch { return null; }
    }

    /// <summary>Carbon assets: property sets a material uses as its carbon asset, or that carry the carbon category
    /// parameter (structural and thermal property sets do not).</summary>
    internal static List<PropertySetElement> CarbonAssets(Document doc)
    {
        var used = new HashSet<ElementId>(new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
            .Select(m => m.EmbodiedCarbonAssetId).Where(i => i != ElementId.InvalidElementId));
        return new FilteredElementCollector(doc).OfClass(typeof(PropertySetElement)).Cast<PropertySetElement>()
            .Where(x => used.Contains(x.Id) || x.get_Parameter(BuiltInParameter.CARBON_MATERIAL_PARAM_CATEGORY_NAME) != null).ToList();
    }

    private static PropertySetElement CarbonAssetNamed(Document doc, string name)
    {
        var all = CarbonAssets(doc);
        return all.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No carbon asset named '{name}' in this model. Carbon assets here: "
                + (all.Count == 0 ? "none" : string.Join(", ", all.Select(x => x.Name).OrderBy(x => x).Take(50)))
                + ". Load one from the carbon database in the material's Embodied Carbon tab, or use new_asset.");
    }

    private static object MaterialCarbonSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        if (Has(p, "coefficient") || Has(p, "unit"))
            throw new ArgumentException("Revit 2027 does not let add-ins set a carbon coefficient or its unit: EmbodiedCarbonAsset has no setter and the asset "
                + "exposes no coefficient parameter (only name, provider, category and source text). Set the value in the material's Embodied Carbon tab "
                + "or pick it from the carbon database, then use 'asset' to give that asset to other materials. material_carbon reads the coefficients.");
        var names = StrList(p, "materials", 200, true);
        string assetName = Str(p, "asset"), fromMat = Str(p, "from_material"), newName = Str(p, "new_asset");
        bool remove = Flag(p, "remove", false);
        int given = new[] { assetName != null, fromMat != null, newName != null, remove }.Count(x => x);
        if (given != 1) throw new ArgumentException("Give exactly one of 'asset' (a carbon asset in this model), 'from_material', 'new_asset' or 'remove: true'.");
        string source = Str(p, "source");
        if (source != null && remove) throw new ArgumentException("'source' cannot go with 'remove'.");
        bool replace = Choice(p, "if_exists", "fail", "fail", "replace") == "replace";
        var mats = names.Select(n => Materials.Named(doc, n, "materials")).ToList();
        if (!remove)
            foreach (var m in mats)
                if (m.EmbodiedCarbonAssetId != ElementId.InvalidElementId && !replace)
                    throw new ArgumentException($"Material '{m.Name}' already has a carbon asset ('{doc.GetElement(m.EmbodiedCarbonAssetId)?.Name}'). Pass if_exists: 'replace' to give it another one.");

        PropertySetElement pse = null;
        if (assetName != null) pse = CarbonAssetNamed(doc, assetName);
        else if (fromMat != null)
        {
            var src = Materials.Named(doc, fromMat, "from_material");
            pse = (src.EmbodiedCarbonAssetId == ElementId.InvalidElementId ? null : doc.GetElement(src.EmbodiedCarbonAssetId) as PropertySetElement)
                ?? throw new ArgumentException($"Material '{src.Name}' has no carbon asset to share.");
        }
        else if (newName != null)
        {
            if (new FilteredElementCollector(doc).OfClass(typeof(PropertySetElement)).Any(x => string.Equals(x.Name, newName, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"An asset named '{newName}' already exists. Use 'asset' to assign it, or give another 'new_asset' name.");
            pse = PropertySetElement.Create(doc, new EmbodiedCarbonAsset(newName));
            c.Warn($"'{newName}' is a new carbon asset with no coefficient: Revit 2027 lets only its UI or carbon database set the value (material's Embodied Carbon tab).");
        }
        foreach (var m in mats) c.Editable(m);
        foreach (var m in mats) m.EmbodiedCarbonAssetId = remove ? ElementId.InvalidElementId : pse.Id;
        foreach (var m in mats) Provenance.Touch(m);   // Revit's updater does not report a changed carbon asset id
        if (source != null)
        {
            var prm = pse.get_Parameter(BuiltInParameter.MATERIAL_ASSET_PARAM_SOURCE) ?? throw new InvalidOperationException("The carbon asset has no 'Source' parameter in this Revit build.");
            if (prm.IsReadOnly) throw new InvalidOperationException("Revit does not let add-ins set the carbon asset's 'Source' (read-only). Leave 'source' out.");
            prm.Set(source);
        }
        doc.Regenerate();
        if (remove) return new { removed = mats.Select(m => m.Name).ToList() };
        var back = AssetOf(pse);
        bool hasValue = back != null && back.CarbonCoefficientUnitType != EmbodiedCarbonCoefficientUnitType.Undefined;
        return new
        {
            assetId = pse.Id.Value, asset = pse.Name, created = newName != null, materials = mats.Select(m => m.Name).ToList(),
            coefficient = hasValue ? ToUser(back.CarbonCoefficient, back.CarbonCoefficientUnitType) : (double?)null,
            unit = hasValue ? UnitName(back.CarbonCoefficientUnitType) : null, unitLabel = hasValue ? UnitLabel(back.CarbonCoefficientUnitType) : null,
            source = pse.get_Parameter(BuiltInParameter.MATERIAL_ASSET_PARAM_SOURCE)?.AsString(),
            provider = back?.ProviderName, category = back?.CategoryName,
        };
    }

    private static object SharedParameterFileWrite(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string folder = EditContext.Folder(p);
        string file = EditContext.SafeName(Str(p, "name") ?? IOPath.GetFileNameWithoutExtension(doc.Title) + " shared parameters") + ".txt";
        c.GuardOverwrite(p, folder, file);
        c.DeferOutput(folder, p, stage => ParameterUtils.WriteSharedParametersToFile(doc, IOPath.Combine(stage, file)));
        return new { file = IOPath.Combine(folder, file), note = "Revit writes the shared parameters the model uses; the file is written after the commit (see postCommit)." };
    }
#endif
}
