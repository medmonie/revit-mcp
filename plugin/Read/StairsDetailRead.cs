using Autodesk.Revit.DB.Architecture;

namespace RevitMcpBridge;

/// <summary>Read for stairs editing (0.59): each stairs with its runs and landings as Revit computed them, and the stairs,
/// run and landing types with every value stairs_type_set, stairs_run_type_set and stairs_landing_type_set can change.</summary>
internal static class StairsDetailRead
{
    private static string Name(Document doc, ElementId id) => id == null || id == ElementId.InvalidElementId ? null : doc.GetElement(id)?.Name;

    /// <summary>A getter that Revit refuses for this element (a monolithic-only value on an assembled run, no treads, ...) reads as null.</summary>
    internal static object Safe<T>(Func<T> get)
    {
        try { return get(); }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static object Len(Func<double> get) => Safe(get) is double d ? U.Out(d) : (object)null;

    private static object ParamValue(Document doc, Element e, BuiltInParameter bip, bool length)
    {
        var prm = e.get_Parameter(bip);
        if (prm == null || !prm.HasValue) return null;
        switch (prm.StorageType)
        {
            case StorageType.Double: return length ? U.Out(prm.AsDouble()) : Math.Round(prm.AsDouble(), 6);
            case StorageType.Integer: return prm.AsInteger();
            case StorageType.ElementId: return Name(doc, prm.AsElementId());
            default: return prm.AsString();
        }
    }

    public static object StairsDetail(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        int max = Int(p, "max", 200, 1, 5000);
        IEnumerable<Stairs> stairs;
        if (Has(p, "stairs"))
            stairs = Ids(p, "stairs", 500).Select(id => Find.Elem(doc, id) as Stairs ?? throw new ArgumentException($"{id.Value} is not a stairs id."));
        else stairs = new FilteredElementCollector(doc).OfClass(typeof(Stairs)).Cast<Stairs>().Take(max);
        return new
        {
            stairs = stairs.Select(s => StairsRow(doc, s)).ToList(),
            stairsTypes = new FilteredElementCollector(doc).OfClass(typeof(StairsType)).Cast<StairsType>().Select(t => StairsTypeRow(doc, t)).ToList(),
            runTypes = new FilteredElementCollector(doc).OfClass(typeof(StairsRunType)).Cast<StairsRunType>().Select(t => RunTypeRow(doc, t)).ToList(),
            landingTypes = new FilteredElementCollector(doc).OfClass(typeof(StairsLandingType)).Cast<StairsLandingType>().Select(t => LandingTypeRow(doc, t)).ToList(),
            units = "lengths in model units",
        };
    }

    internal static object StairsRow(Document doc, Stairs s) => new
    {
        id = s.Id.Value, type = doc.GetElement(s.GetTypeId()) is ElementType st ? Find.TypeLabel(st) : null,
        baseLevel = Name(doc, s.get_Parameter(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM)?.AsElementId()),
        topLevel = Name(doc, s.get_Parameter(BuiltInParameter.STAIRS_TOP_LEVEL_PARAM)?.AsElementId()),
        baseOffset = ParamValue(doc, s, BuiltInParameter.STAIRS_BASE_OFFSET, true),
        topOffset = ParamValue(doc, s, BuiltInParameter.STAIRS_TOP_OFFSET, true),
        height = U.Out(s.Height), byComponent = Stairs.IsByComponent(doc, s.Id),
        desiredRisers = Safe(() => s.DesiredRisersNumber), actualRisers = s.ActualRisersNumber, actualTreads = s.ActualTreadsNumber,
        riserHeight = U.Out(s.ActualRiserHeight), treadDepth = Len(() => s.ActualTreadDepth),
        multistory = s.MultistoryStairsId == null || s.MultistoryStairsId == ElementId.InvalidElementId ? (long?)null : s.MultistoryStairsId.Value,
        runs = Stairs.IsByComponent(doc, s.Id) ? s.GetStairsRuns().Select(id => doc.GetElement(id)).OfType<StairsRun>().Select(r => RunRow(doc, r)).ToList() : new List<object>(),
        landings = Stairs.IsByComponent(doc, s.Id) ? s.GetStairsLandings().Select(id => doc.GetElement(id)).OfType<StairsLanding>().Select(l => LandingRow(doc, l)).ToList() : new List<object>(),
    };

    internal static object RunRow(Document doc, StairsRun r) => new
    {
        id = r.Id.Value, type = Name(doc, r.GetTypeId()), style = r.StairsRunStyle.ToString(), width = Len(() => r.ActualRunWidth),
        risers = r.ActualRisersNumber, treads = r.ActualTreadsNumber, beginsWithRiser = Safe(() => r.BeginsWithRiser), endsWithRiser = Safe(() => r.EndsWithRiser),
        baseElevation = U.Out(r.BaseElevation), topElevation = U.Out(r.TopElevation), height = U.Out(r.Height),
        justification = Safe(() => r.LocationLineJustification.ToString()),
    };

    internal static object LandingRow(Document doc, StairsLanding l) => new
    {
        id = l.Id.Value, type = Name(doc, l.GetTypeId()), automatic = l.IsAutomaticLanding, baseElevation = U.Out(l.BaseElevation), thickness = Len(() => l.Thickness),
    };

    internal static object StairsTypeRow(Document doc, StairsType t) => new
    {
        id = t.Id.Value, name = t.Name, label = Find.TypeLabel(t),
        maxRiserHeight = Len(() => t.MaxRiserHeight), minTreadDepth = Len(() => t.MinTreadDepth), minRunWidth = Len(() => t.MinRunWidth),
        runType = Name(doc, t.RunType), landingType = Name(doc, t.LandingType),
        constructionMethod = Safe(() => t.ConstructionMethod.ToString()), endConnection = Safe(() => t.EndConnectionType.ToString()),
        calculationRules = new
        {
            enabled = ParamValue(doc, t, BuiltInParameter.STAIRS_ENABLE_CALCULATION_RULE_CHECKING, false)
                      ?? (t.get_Parameter(BuiltInParameter.STAIRSTYPE_CALCULATION_RULES)?.StorageType == StorageType.Integer ? ParamValue(doc, t, BuiltInParameter.STAIRSTYPE_CALCULATION_RULES, false) : null),
            rulesParameter = t.get_Parameter(BuiltInParameter.STAIRSTYPE_CALCULATION_RULES)?.StorageType.ToString(),
            target = ParamValue(doc, t, BuiltInParameter.STAIRSTYPE_CALC_RULE_TARGET_RESULT, true),
            min = ParamValue(doc, t, BuiltInParameter.STAIRSTYPE_CALC_RULE_MIN_RESULT, true),
            max = ParamValue(doc, t, BuiltInParameter.STAIRSTYPE_CALC_RULE_MAX_RESULT, true),
            riserMultiplier = ParamValue(doc, t, BuiltInParameter.STAIRSTYPE_CALC_RULE_RISER_MULTIPLIER, false),
            treadMultiplier = ParamValue(doc, t, BuiltInParameter.STAIRSTYPE_CALC_RULE_TREAD_MULTIPLIER, false),
        },
    };

    internal static object RunTypeRow(Document doc, StairsRunType t) => new
    {
        id = t.Id.Value, name = t.Name, monolithic = t.IsMonolithic,
        hasTreads = Safe(() => t.HasTreads), treadThickness = Len(() => t.TreadThickness), treadProfile = Safe(() => Name(doc, t.TreadProfile)),
        nosingLength = Len(() => t.NosingLength), nosingProfile = Safe(() => Name(doc, t.NosingProfile)), nosingPosition = Safe(() => t.TreadNosingPosition.ToString()),
        hasRisers = Safe(() => t.HasRisers), riserThickness = Len(() => t.RiserThickness), riserProfile = Safe(() => Name(doc, t.RiserProfile)),
        slanted = Safe(() => t.IsSlanted), riserToTread = Safe(() => t.RiserToTreadConnect.ToString()),
        treadMaterial = ParamValue(doc, t, BuiltInParameter.STAIRS_TRISERTYPE_TREAD_MATERIAL, false),
        riserMaterial = ParamValue(doc, t, BuiltInParameter.STAIRS_TRISERTYPE_RISER_MATERIAL, false),
        runMaterial = t.IsMonolithic ? Safe(() => Name(doc, t.MaterialId)) : null,
        structuralDepth = t.IsMonolithic ? Len(() => t.StructuralDepth) : null, totalDepth = t.IsMonolithic ? Len(() => t.TotalDepth) : null,
        underside = t.IsMonolithic ? Safe(() => t.UndersideSurfaceStyle.ToString()) : null,
    };

    internal static object LandingTypeRow(Document doc, StairsLandingType t) => new
    {
        id = t.Id.Value, name = t.Name, monolithic = t.IsMonolithic, thickness = Len(() => t.Thickness),
        material = ParamValue(doc, t, BuiltInParameter.STAIRS_LANDINGTYPE_LANDING_MATERIAL, false),
        sameAsRun = ParamValue(doc, t, BuiltInParameter.STAIRS_LANDINGTYPE_USE_SAME_TRISER_AS_RUN, false),
    };
}
