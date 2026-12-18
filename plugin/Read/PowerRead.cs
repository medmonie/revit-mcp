using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;

namespace RevitMcpBridge;

/// <summary>Reads for the electrical analytical model (gap G18): nodes and what feeds what, area-based load types,
/// load areas and area-based loads, with the loads and currents Revit computes.</summary>
internal static class PowerRead
{
    public static object PowerDistribution(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var nodes = PowerOps.Nodes(doc);
        return new
        {
            nodes = nodes.Select(n => NodeRow(doc, n)).ToList(),
            areaLoads = PowerOps.AreaLoads(doc).Select(z => AreaLoadRow(doc, z)).ToList(),
            areaLoadTypes = PowerOps.LoadTypes(doc).Select(t => LoadTypeRow(doc, t)).ToList(),
            loadAreas = LoadAreas(doc).Select(LoadAreaRow).ToList(),
            units = "voltage V, current A, load VA, rating kVA (power) or A (current), density VA/m2, area m2",
        };
    }

    internal static List<SpatialElement> LoadAreas(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(SpatialElement)).Cast<SpatialElement>()
            .Where(s => s.SpatialElementType == SpatialElementType.ElectricalLoadArea).ToList();

    internal static object LoadAreaRow(SpatialElement s)
    {
        IEnumerable<long> loads;
        try { loads = ((ElectricalLoadAreaData)s.GetSpatialElementDomainData()).GetAreaBasedLoadIds().Select(i => i.Value).ToList(); } catch { loads = new List<long>(); }
        return new { id = s.Id.Value, name = s.Name, level = s.Level?.Name, areaM2 = U.Area(s.Area), areaLoads = loads };
    }

    internal static object LoadTypeRow(Document doc, AreaBasedLoadType t) => new
    {
        id = t.Id.Value, name = t.Name, loadClassification = doc.GetElement(t.LoadClassification)?.Name,
        densityVAm2 = PowerOps.VAm2(t.ApparentPowerDensity), powerFactor = Math.Round(t.PowerFactor, 3),
#if !REVIT2024
        powerFactorState = t.PowerFactorState.ToString(),
#endif
    };

    internal static Obj NodeRow(Document doc, ElectricalAnalyticalNode n)
    {
        var row = new Obj
        {
            ["id"] = n.Id.Value, ["name"] = n.Name, ["kind"] = n.NodeType.ToString(),
            ["fedBy"] = n.GetUpstreamNodeIds().Select(i => doc.GetElement(i)?.Name ?? i.Value.ToString(CultureInfo.InvariantCulture)).ToList(),
            ["feeds"] = n.GetDownstreamNodeIds().Select(i => doc.GetElement(i)?.Name ?? i.Value.ToString(CultureInfo.InvariantCulture)).ToList(),
            ["totalLoadVA"] = PowerOps.VA(n.TotalLoad),
        };
        object Try(Func<object> f) { try { return f(); } catch { return null; } }
        var d = n.GetAnalyticalPropertyData();
        switch (d)
        {
            case AnalyticalEquipmentLoadData ld:
                row["loadVA"] = Try(() => PowerOps.VA(ld.ApparentLoad)); row["trueLoadW"] = Try(() => PowerOps.VA(ld.TrueLoad));
                row["powerFactor"] = Try(() => Math.Round(ld.PowerFactor, 3)); row["voltage"] = Try(() => PowerOps.V(ld.Voltage));
                row["current"] = Try(() => PowerOps.A(ld.Current)); row["loadClassification"] = doc.GetElement(ld.LoadClassification)?.Name;
#if !REVIT2024
                row["phases"] = Try(() => ld.PhasesNumber);
#endif
                break;
            case AnalyticalBusData bus:
                row["currentRating"] = Try(() => PowerOps.A(bus.CurrentRating)); row["connectedCurrent"] = Try(() => PowerOps.A(bus.TotalConnectedCurrent));
#if REVIT2024
                row["voltage"] = Try(() => PowerOps.V(bus.Voltage));
#endif
                break;
            case AnalyticalTransferSwitchData ts:
                row["currentRating"] = Try(() => PowerOps.A(ts.CurrentRating)); row["connectedCurrent"] = Try(() => PowerOps.A(ts.TotalConnectedCurrent));
#if REVIT2024
                row["voltage"] = Try(() => PowerOps.V(ts.Voltage));
#endif
                break;
            case AnalyticalPowerSourceData src:
                row["connectedCurrent"] = Try(() => PowerOps.A(src.TotalConnectedCurrent));
#if REVIT2024
                row["voltage"] = Try(() => PowerOps.V(src.Voltage));
#else
                row["powerRatingKVA"] = Try(() => Math.Round(PowerOps.VA(src.ApparentPowerRating) / 1000, 3));
#endif
                break;
#if !REVIT2024
            case AnalyticalTransformerData tr:
                row["powerRatingKVA"] = Try(() => Math.Round(PowerOps.VA(tr.ApparentPowerRating) / 1000, 3));
                row["secondaryDistributionSystem"] = doc.GetElement(tr.SecondaryDistributionSystem)?.Name;
                break;
#endif
        }
#if !REVIT2024
        if (d is AnalyticalPowerDistributableNodeData pd)
        {
            row["distributionSystem"] = doc.GetElement(pd.DistributionSystem)?.Name;
            row["voltage"] = Try(() => PowerOps.V(pd.AssignedVoltage));
            row["demandCurrentPerPhase"] = Try(() => { var x = pd.GetDemandPerPhaseResults(); return new { a = PowerOps.A(x.CurrentPhaseA), b = PowerOps.A(x.CurrentPhaseB), c = PowerOps.A(x.CurrentPhaseC) }; });
        }
#endif
        return row;
    }

    internal static object AreaLoadRow(Document doc, Zone z)
    {
        var d = (AreaBasedLoadData)z.GetDomainData();
        object Try(Func<object> f) { try { return f(); } catch { return null; } }
        var up = d.GetUpstreamNodeId();
        return new
        {
            id = z.Id.Value, name = z.Name, type = doc.GetElement(d.AreaBasedLoadType)?.Name,
            fedBy = up == null || up == ElementId.InvalidElementId ? null : doc.GetElement(up)?.Name,
            loadAreas = d.GetElectricalLoadAreas().Select(i => i.Value).ToList(), areaM2 = Try(() => U.Area(z.Area)),
            densityVAm2 = Try(() => PowerOps.VAm2(d.ApparentPowerDensity)), loadVA = Try(() => PowerOps.VA(d.ApparentLoad)),
            voltage = Try(() => PowerOps.V(d.Voltage)), current = Try(() => PowerOps.A(d.Current)), phases = Try(() => d.PhasesNumber),
        };
    }
}
