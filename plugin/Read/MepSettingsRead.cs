using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace RevitMcpBridge;

/// <summary>Routing preferences and MEP settings (0.61, gaps G11 and G12): the rules of each pipe and duct type (segments
/// and fittings per group, size ranges, preferred junction), and the size tables, pipe segments, fluids, slopes and
/// fitting angles that Revit's Mechanical / Electrical Settings dialogs hold. Values as the model stores them.</summary>
internal static class MepSettingsRead
{
    internal static readonly Dictionary<string, RoutingPreferenceRuleGroupType> Groups = new Dictionary<string, RoutingPreferenceRuleGroupType>
    {
        ["segments"] = RoutingPreferenceRuleGroupType.Segments,
        ["elbows"] = RoutingPreferenceRuleGroupType.Elbows,
        ["junctions"] = RoutingPreferenceRuleGroupType.Junctions,
        ["crosses"] = RoutingPreferenceRuleGroupType.Crosses,
        ["transitions"] = RoutingPreferenceRuleGroupType.Transitions,
        ["unions"] = RoutingPreferenceRuleGroupType.Unions,
        ["mechanical_joints"] = RoutingPreferenceRuleGroupType.MechanicalJoints,
        ["transitions_rect_round"] = RoutingPreferenceRuleGroupType.TransitionsRectangularToRound,
        ["transitions_rect_oval"] = RoutingPreferenceRuleGroupType.TransitionsRectangularToOval,
        ["transitions_oval_round"] = RoutingPreferenceRuleGroupType.TransitionsOvalToRound,
        ["caps"] = RoutingPreferenceRuleGroupType.Caps,
    };

    internal static string PartName(Document doc, ElementId id)
    {
        var e = id == null || id == ElementId.InvalidElementId ? null : doc.GetElement(id);
        return e == null ? null : e is ElementType t ? Find.TypeLabel(t) : e.Name;
    }

    internal static object Criterion(RoutingCriterionBase c)
    {
        if (c is PrimarySizeCriterion s)
        {
            // Revit stores "All" as 0 .. a very large size and "None" as an empty range.
            bool all = s.MinimumSize <= 0 && s.MaximumSize >= 1000;
            bool none = s.MaximumSize < s.MinimumSize;
            return new { kind = all ? "all" : none ? "none" : "size", min = all || none ? (double?)null : U.Out(s.MinimumSize),
                max = all || none ? (double?)null : U.Out(s.MaximumSize) };
        }
        return new { kind = c?.GetType().Name };
    }

    internal static object RulesOf(Document doc, MEPCurveType t)
    {
        var rpm = t.RoutingPreferenceManager;
        var groups = new Obj();
        foreach (var g in Groups)
        {
            int n;
            try { n = rpm.GetNumberOfRules(g.Value); } catch { continue; }
            var rules = new List<object>();
            for (int i = 0; i < n; i++)
            {
                var r = rpm.GetRule(g.Value, i);
                var crit = new List<object>();
                for (int k = 0; k < r.NumberOfCriteria; k++) crit.Add(Criterion(r.GetCriterion(k)));
                rules.Add(new { index = i, part = PartName(doc, r.MEPPartId), partId = r.MEPPartId.Value, description = r.Description, criteria = crit });
            }
            groups[g.Key] = rules;
        }
        return new { type = Find.TypeLabel(t), id = t.Id.Value, kind = t is PipeType ? "pipe" : t is DuctType ? "duct" : t.GetType().Name,
            preferredJunction = rpm.PreferredJunctionType == PreferredJunctionType.Tap ? "tap" : "tee", groups };
    }

    /// <summary>routing_preferences: each pipe / duct type's rules (default every pipe and duct type).</summary>
    public static object RoutingPreferences(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        List<MEPCurveType> types;
        if (Has(p, "types"))
            types = StrList(p, "types", 200).Select(s => Find.TypeOf(doc, s, null, typeof(MEPCurveType)) as MEPCurveType).ToList();
        else
            types = new FilteredElementCollector(doc).OfClass(typeof(MEPCurveType)).Cast<MEPCurveType>()
                .Where(t => t is PipeType || t is DuctType).OrderBy(t => t.Name).ToList();
        var rows = new List<object>();
        foreach (var t in types)
        {
            try { rows.Add(RulesOf(doc, t)); }
            catch (Exception ex) { rows.Add(new { type = Find.TypeLabel(t), id = t.Id.Value, error = ErrorText(ex) }); }
        }
        return new { count = rows.Count, types = rows, groups = Groups.Keys.ToList(),
            note = "Sizes in the model's length unit. 'all' and 'none' are Revit's All / None size ranges." };
    }

    internal static object SizeRow(MEPSize s) => new
    {
        nominal = U.Out(s.NominalDiameter), inner = U.Out(s.InnerDiameter), outer = U.Out(s.OuterDiameter),
        lists = s.UsedInSizeLists, sizing = s.UsedInSizing,
    };

    // Duct sizes carry only a nominal size: Revit fills inner / outer with a placeholder.
    internal static object DuctSizeRow(MEPSize s) => new { nominal = U.Out(s.NominalDiameter), lists = s.UsedInSizeLists, sizing = s.UsedInSizing };

    internal static object ConduitSizeRow(ConduitSize s) => new
    {
        nominal = U.Out(s.NominalDiameter), inner = U.Out(s.InnerDiameter), outer = U.Out(s.OuterDiameter),
        bendRadius = U.Out(s.BendRadius), lists = s.UsedInSizeLists, sizing = s.UsedInSizing,
    };

    internal static double TempOut(double t) => Math.Round(UnitUtils.ConvertFromInternalUnits(t, UnitTypeId.Celsius), 3);
    internal static double DensOut(double d) => Math.Round(UnitUtils.ConvertFromInternalUnits(d, UnitTypeId.KilogramsPerCubicMeter), 6);
    internal static double ViscOut(double v) => Math.Round(UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.PascalSeconds), 9);

    private static List<object> Angles(IList<double> all, Func<double, bool> used) =>
        all.Select(a => (object)new { degrees = U.Deg(a), used = used(a) }).ToList();

    /// <summary>mep_settings: size tables and settings of one domain.</summary>
    public static object MepSettings(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        string domain = Choice(p, "domain", null, "pipe", "duct", "conduit", "cable_tray");
        bool withSizes = Flag(p, "sizes", true);
        switch (domain)
        {
            case "pipe":
            {
                var ps = PipeSettings.GetPipeSettings(doc);
                var segs = new FilteredElementCollector(doc).OfClass(typeof(PipeSegment)).Cast<PipeSegment>().OrderBy(s => s.Name).Select(s => (object)new
                {
                    id = s.Id.Value, name = s.Name, material = doc.GetElement(s.MaterialId)?.Name, schedule = doc.GetElement(s.ScheduleTypeId)?.Name,
                    roughness = U.Out(s.Roughness), description = s.Description, sizeCount = s.SizeCount,
                    sizes = withSizes ? s.GetSizes().OrderBy(z => z.NominalDiameter).Select(SizeRow).ToList() : null,
                }).ToList();
                var fluids = new FilteredElementCollector(doc).OfClass(typeof(FluidType)).Cast<FluidType>().OrderBy(f => f.Name).Select(f =>
                {
                    var temps = new List<object>();
                    foreach (FluidTemperature t in f)
                        temps.Add(new { temperature = TempOut(t.Temperature), density = DensOut(t.Density), viscosity = ViscOut(t.Viscosity) });
                    return (object)new { id = f.Id.Value, name = f.Name, inUse = FluidType.IsFluidInUse(doc, f.Id), temperatures = temps };
                }).ToList();
                var schedules = new FilteredElementCollector(doc).OfClass(typeof(PipeScheduleType)).Select(s => s.Name).OrderBy(s => s).ToList();
                return new
                {
                    domain, segments = segs, fluids, schedules,
                    slopes = ps.GetPipeSlopes().Select(s => Math.Round(s * 100, 4)).ToList(),
                    fittingAngles = Angles(ps.GetSpecificFittingAngles(), ps.GetSpecificFittingAngleStatus),
                    fittingAngleUsage = ps.FittingAngleUsage.ToString(), sizePrefix = ps.SizePrefix, sizeSuffix = ps.SizeSuffix,
                    connectorTolerance = U.Deg(ps.ConnectorTolerance),
                    note = "Lengths in the model unit; temperature in °C, density in kg/m³, viscosity in Pa·s; slopes in %.",
                };
            }
            case "duct":
            {
                var ds = DuctSettings.GetDuctSettings(doc);
                var dss = DuctSizeSettings.GetDuctSizeSettings(doc);
                var shapes = new Obj();
                foreach (var sh in new[] { ("round", DuctShape.Round), ("rectangular", DuctShape.Rectangular), ("oval", DuctShape.Oval) })
                {
                    var sizes = new List<object>();
                    if (withSizes) foreach (MEPSize z in dss[sh.Item2]) sizes.Add(DuctSizeRow(z));
                    shapes[sh.Item1] = new { count = dss.GetSizeCount(sh.Item2), sizes = withSizes ? sizes : null };
                }
                return new
                {
                    domain, shapes,
#if REVIT2024
                    airViscosity = ViscOut(ds.AirViscosity),
#else
                    airViscosity = ViscOut(ds.AirDynamicViscosity),
#endif
                    airDensity = DensOut(ds.AirDensity),
                    fittingAngles = Angles(ds.GetSpecificFittingAngles(), ds.GetSpecificFittingAngleStatus),
                    fittingAngleUsage = ds.FittingAngleUsage.ToString(),
                    note = "Sizes: nominal = the size (round diameter, or the rectangular / oval side). Density kg/m³, viscosity Pa·s.",
                };
            }
            case "conduit":
            {
                var cs = ConduitSizeSettings.GetConduitSizeSettings(doc);
                var standards = new List<object>();
                foreach (KeyValuePair<string, ConduitSizes> kv in cs)
                {
                    var sizes = new List<object>();
                    if (withSizes) foreach (ConduitSize z in kv.Value) sizes.Add(ConduitSizeRow(z));
                    standards.Add(new { standard = kv.Key, count = kv.Value.Count, sizes = withSizes ? sizes : null });
                }
                return new { domain, standards };
            }
            default:
            {
                var ct = CableTraySizes.GetCableTraySizes(doc);
                var sizes = new List<object>();
                foreach (MEPSize z in ct) sizes.Add(new { nominal = U.Out(z.NominalDiameter), lists = z.UsedInSizeLists, sizing = z.UsedInSizing });
                return new { domain, count = ct.GetSizeCount(), sizes };
            }
        }
    }
}
