using Autodesk.Revit.DB.Architecture;

namespace RevitMcpBridge;

/// <summary>Read for gap G20: stairs (with multistorey groups), stairs paths, railings and the railing, rail and stairs
/// path types.</summary>
internal static class StairsRailRead
{
    private static string Name(Document doc, ElementId id) => id == null || id == ElementId.InvalidElementId ? null : doc.GetElement(id)?.Name;

    public static object StairsRailings(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        int max = Int(p, "max", 500, 1, 5000);
        var stairs = new FilteredElementCollector(doc).OfClass(typeof(Stairs)).Cast<Stairs>().Take(max).ToList();
        var multis = new FilteredElementCollector(doc).OfClass(typeof(MultistoryStairs)).Cast<MultistoryStairs>().ToList();
        var railings = new FilteredElementCollector(doc).OfClass(typeof(Railing)).Cast<Railing>().Take(max).ToList();
        var paths = new FilteredElementCollector(doc).OfClass(typeof(StairsPath)).Cast<StairsPath>().Take(max).ToList();
        return new
        {
            stairs = stairs.Select(s => new
            {
                id = s.Id.Value, type = Name(doc, s.GetTypeId()), baseLevel = Name(doc, s.get_Parameter(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM)?.AsElementId()),
                topLevel = Name(doc, s.get_Parameter(BuiltInParameter.STAIRS_TOP_LEVEL_PARAM)?.AsElementId()),
                height = U.Out(s.Height), risers = s.ActualRisersNumber, riserHeight = U.Out(s.ActualRiserHeight),
                multistory = s.MultistoryStairsId == null || s.MultistoryStairsId == ElementId.InvalidElementId ? (long?)null : s.MultistoryStairsId.Value,
                railings = s.GetAssociatedRailings().Select(x => x.Value).ToList(),
            }).ToList(),
            multistoryStairs = multis.Select(m => MultiRow(doc, m)).ToList(),
            stairsPaths = paths.Select(sp => PathRow(doc, sp)).ToList(),
            railings = railings.Select(r => RailingRow(doc, r)).ToList(),
            railingTypes = new FilteredElementCollector(doc).OfClass(typeof(RailingType)).Cast<RailingType>().Select(t => RailingTypeRow(doc, t)).ToList(),
            railTypes = new FilteredElementCollector(doc).OfClass(typeof(ContinuousRailType)).Cast<ContinuousRailType>().Select(t => RailTypeRow(doc, t)).ToList(),
            stairsPathTypes = new FilteredElementCollector(doc).OfClass(typeof(StairsPathType)).Cast<StairsPathType>().Select(PathTypeRow).ToList(),
            units = "lengths in model units",
        };
    }

    internal static object MultiRow(Document doc, MultistoryStairs m) => new
    {
        id = m.Id.Value,
        standardStairs = m.StandardStairsId.Value,
        levels = m.GetAllConnectedLevels().Select(id => Name(doc, id)).OrderBy(n => n).ToList(),
        stairs = m.GetAllStairsIds().Select(id => new
        {
            id = id.Value,
            pinned = doc.GetElement(id) is Stairs s && m.IsPinned(s),
            levels = doc.GetElement(id) is Stairs s2 ? m.GetStairsPlacementLevels(s2).Select(l => Name(doc, l)).OrderBy(n => n).ToList() : new List<string>(),
        }).ToList(),
    };

    internal static object PathRow(Document doc, StairsPath sp) => new
    {
        id = sp.Id.Value, type = Name(doc, sp.GetTypeId()), stairs = sp.StairsId.HostElementId.Value, view = Name(doc, sp.OwnerViewId),
        upText = sp.UpText, downText = sp.DownText, showUpText = sp.ShowUpText, showDownText = sp.ShowDownText,
        offset = U.Out(sp.StairsPathOffset), textOrientation = sp.TextOrientation.ToString(),
    };

    internal static object PathTypeRow(StairsPathType t) => new
    {
        id = t.Id.Value, name = t.Name, label = Find.TypeLabel(t), direction = t.StairsPathDirection.ToString(), fullStepArrow = t.FullStepArrow, startFromRiser = t.StartFromRiser,
        endAtRiser = t.EndAtRiser, drawForEachRun = t.DrawForEachRun, showArrowheadToCutMark = t.ShowArrowheadToCutMark,
        startExtension = U.Out(t.StartExtension), distanceToCutMark = U.Out(t.DistanceToCutMark), lineShapeAtCorner = t.LineShapeAtCorner.ToString(),
    };

    internal static object RailingRow(Document doc, Railing r)
    {
        double len = 0;
        try { len = r.GetPath().Sum(cv => cv.Length); } catch { }
        List<string> storeys = null;
        try { storeys = r.GetMultistoryStairsPlacementLevels().Select(id => Name(doc, id)).ToList(); } catch { }
        return new
        {
            id = r.Id.Value, type = Name(doc, r.GetTypeId()), level = Name(doc, r.LevelId), hasHost = r.HasHost, host = r.HasHost ? r.HostId.Value : (long?)null,
            flipped = r.Flipped, canReset = r.CanReset, pathLength = U.Out(len),
            topRail = r.TopRail == ElementId.InvalidElementId ? (long?)null : r.TopRail.Value, handRails = r.GetHandRails().Select(x => x.Value).ToList(),
            storeys = storeys != null && storeys.Count > 0 ? storeys : null,
        };
    }

    internal static object RailingTypeRow(Document doc, RailingType t)
    {
        object baluster = null;
        try
        {
            using var bp = t.BalusterPlacement;
            baluster = new { perTreadOnStairs = bp.UseBalusterPerTreadOnStairs, perTreadNumber = bp.BalusterPerTreadNumber, perTreadFamily = Name(doc, bp.BalusterPerTreadFamilyId) };
        }
        catch { }
        return new
        {
            id = t.Id.Value, name = t.Name, topRailType = Name(doc, t.TopRailType), topRailHeight = Safe(() => U.Out(t.TopRailHeight)),
            primaryHandrailType = Name(doc, t.PrimaryHandrailType), primaryHandrailPosition = t.PrimaryHandRailPosition.ToString(),
            primaryHandrailHeight = Safe(() => U.Out(t.PrimaryHandrailHeight)),
            secondaryHandrailType = Name(doc, t.SecondaryHandrailType), secondaryHandrailPosition = t.SecondaryHandRailPosition.ToString(),
            secondaryHandrailHeight = Safe(() => U.Out(t.SecondaryHandrailHeight)),
            baluster,
        };
    }

    /// <summary>A railing type's rail heights throw when it has no such rail ("The rail has no primary hand rail"): null then.</summary>
    private static double? Safe(Func<double> get)
    {
        try { return get(); }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException) { return null; }
    }

    internal static object RailTypeRow(Document doc, ContinuousRailType t) => new
    {
        id = t.Id.Value, name = t.Name, kind = t is HandRailType ? "handrail" : t is TopRailType ? "top_rail" : "rail",
        height = t is HandRailType h ? U.Out(h.Height) : (double?)null, handClearance = U.Out(t.HandClearance), filletRadius = U.Out(t.FilletRadius),
        join = t.DefaultJoinOption.ToString(), transition = t.Transition.ToString(), profile = Name(doc, t.ProfileId),
        startExtension = new { style = t.StartOrBottomExtensionStyle.ToString(), length = U.Out(t.StartOrBottomExtensionLength) },
        endExtension = new { style = t.EndOrTopExtensionStyle.ToString(), length = U.Out(t.EndOrTopExtensionLength) },
        supports = t is HandRailType hs ? new { type = Name(doc, hs.SupportTypeId), layout = hs.SupportLayout.ToString(), spacing = U.Out(hs.SupportSpacing), number = hs.SupportNumber } : null,
    };
}
