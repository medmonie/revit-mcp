using Autodesk.Revit.DB.Analysis;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace RevitMcpBridge;

/// <summary>MEP sizing and the MEP analytical network (0.62, gaps G13 and G14): Revit's own sizing calculator on the
/// engineer's flow and target (Revit 2027), the analytical network Revit computes for a duct or pipe system (nodes,
/// segments, flow, velocity, pressure drop, critical path), analytical systems, zone equipment and analysis reports.
/// It reports what Revit calculates; it chooses no size.</summary>
internal static class MepAnalysisRead
{
    internal static double Lps(double v) => Math.Round(UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.LitersPerSecond), 4);
    internal static double Mps(double v) => Math.Round(UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.MetersPerSecond), 4);
    internal static double Pa(double v) => Math.Round(UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.Pascals), 4);
    internal static double PaM(double v) => Math.Round(UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.PascalsPerMeter), 4);

    private static object Safe<T>(Func<T> get) => StairsDetailRead.Safe(get);

#if REVIT2024
    public static object MepSizeCalc(Rc rc, Obj p) =>
        throw new InvalidOperationException("mep_size_calc needs Revit 2027 (Revit's SizingCalculator is new in the 2027 API).");
    // parameters read on Revit 2027 only: flow, method, target, like, domain, shape, roughness, density, viscosity, height, width, snap
#else
    /// <summary>mep_size_calc: the size Revit's calculator gives for a flow at a friction or velocity target.</summary>
    public static object MepSizeCalc(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        double flowLps = NeedDbl(p, "flow");
        string method = Choice(p, "method", null, "friction", "velocity");
        double target = NeedDbl(p, "target");
        if (flowLps <= 0 || target <= 0) throw new ArgumentException("'flow' and 'target' must be above zero.");
        SizingOptions o;
        MEPCurve like = null;
        if (Has(p, "like"))
        {
            like = Find.Elem(doc, NeedId(p, "like")) as MEPCurve;
            if (!(like is Duct) && !(like is Pipe)) throw new ArgumentException("'like' must be a duct or pipe: Revit takes the shape, roughness, fluid and size range from it.");
            o = new SizingOptions(like);
        }
        else
        {
            string domain = Choice(p, "domain", null, "duct", "pipe");
            o = new SizingOptions
            {
                DomainType = domain == "duct" ? ConnectorDomainType.Hvac : ConnectorDomainType.Piping,
                ProfileType = Choice(p, "shape", "round", "round", "rectangular", "oval") switch
                {
                    "rectangular" => ConnectorProfileType.Rectangular, "oval" => ConnectorProfileType.Oval, _ => ConnectorProfileType.Round,
                },
                Roughness = U.In(NeedDbl(p, "roughness")),
                Density = UnitUtils.ConvertToInternalUnits(NeedDbl(p, "density"), UnitTypeId.KilogramsPerCubicMeter),
                Viscosity = UnitUtils.ConvertToInternalUnits(NeedDbl(p, "viscosity"), UnitTypeId.PascalSeconds),
            };
            if (Has(p, "min_size")) o.MinSize = U.In(NeedDbl(p, "min_size"));
            if (Has(p, "max_size")) o.MaxSize = U.In(NeedDbl(p, "max_size"));
        }
        if (Has(p, "like") && (Has(p, "domain") || Has(p, "roughness") || Has(p, "density") || Has(p, "viscosity")))
            throw new ArgumentException("With 'like' Revit takes domain, roughness, density and viscosity from that element; do not give them too.");
        if (!o.IsValid()) throw new ArgumentException("Revit says these sizing options are not valid (check roughness, density, viscosity and the size range).");
        var calc = new SizingCalculator(doc);
        double flow = UnitUtils.ConvertToInternalUnits(flowLps, UnitTypeId.LitersPerSecond);
        try
        {
            if (method == "friction") calc.CalculateSizeByFriction(flow, UnitUtils.ConvertToInternalUnits(target, UnitTypeId.PascalsPerMeter), o);
            else calc.CalculateSizeByVelocity(flow, UnitUtils.ConvertToInternalUnits(target, UnitTypeId.MetersPerSecond), o);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex) { throw new ArgumentException("Revit could not size it: " + ex.Message); }
        bool round = o.ProfileType == ConnectorProfileType.Round;
        var calculated = new { diameter = round ? U.Out(o.Diameter) : (double?)null, width = round ? (double?)null : U.Out(o.Width),
            height = round ? (double?)null : U.Out(o.Height), areaM2 = U.Area(o.Area) };
        // Rectangular / oval: one side fixed by the engineer, the other from the equivalent area.
        object fixedSide = null;
        if (!round && (Has(p, "height") || Has(p, "width")))
        {
            if (Has(p, "height") && Has(p, "width")) throw new ArgumentException("Give 'height' or 'width' (the fixed side), not both.");
            var sizes = Available(doc, o, like);
            if (sizes.Count == 0) throw new ArgumentException("height / width: no duct size list found for this shape.");
            try
            {
                if (Has(p, "height")) o.SetEquivalentWidth(U.In(NeedDbl(p, "height")), sizes);
                else o.SetEquivalentHeight(U.In(NeedDbl(p, "width")), sizes);
            }
            catch (Autodesk.Revit.Exceptions.ArgumentOutOfRangeException)
            {
                throw new ArgumentException($"The fixed {(Has(p, "height") ? "height" : "width")} must lie within the model's {o.ProfileType.ToString().ToLowerInvariant()} duct sizes "
                    + "(mep_settings domain duct lists them).");
            }
            fixedSide = new { width = U.Out(o.Width), height = U.Out(o.Height) };
        }
        object snapped = null;
        if (Flag(p, "snap", false))
        {
            var avail = Available(doc, o, like);
            if (avail.Count == 0) throw new ArgumentException("snap: no size list found (for pipes give 'like' with a pipe whose type has a segment).");
            if (round) o.SetNextAvailableSize(o.Diameter, avail);
            else o.SetNextAvailableSize(o.ProfileType, o.Width, o.Height, avail);
            snapped = new { diameter = round ? U.Out(o.Diameter) : (double?)null, width = round ? (double?)null : U.Out(o.Width), height = round ? (double?)null : U.Out(o.Height) };
        }
        double fr = calc.Friction(flow, o), ve = calc.Velocity(flow, o);
        return new
        {
            method, flowLps, target, targetUnit = method == "friction" ? "Pa/m" : "m/s", from = like != null ? $"element {like.Id.Value}" : "given values",
            shape = o.ProfileType.ToString(), calculated, fixedSide, snapped,
            atResult = new { frictionPaPerM = PaM(fr), velocityMps = Mps(ve) },
            note = "Revit's sizing calculator; sizes in the model length unit. The engineer picks the size to use.",
        };
    }
#endif

    /// <summary>mep_network: the analytical network Revit computes for a duct or pipe network, from one of its elements.</summary>
    public static object MepNetwork(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var e = Find.Elem(doc, NeedId(p, "element"));
        int max = Int(p, "max", 500, 1, 20000);
        var seed = MEPAnalyticalModelData.GetMEPAnalyticalModelData(e)
            ?? throw new ArgumentException($"Element {e.Id.Value} has no MEP analytical data. Revit builds it for ducts when 'network based calculations' is on "
                + "(Mechanical Settings > Duct Settings > Calculation), and for pipes in closed-loop hydronic networks when that analysis is on.");
        var domain = Find.Elem(doc, e.Id) is Duct || e.Category?.Id.Value == (long)BuiltInCategory.OST_DuctFitting ? ConnectorDomainType.Hvac : ConnectorDomainType.Piping;
        if (Has(p, "domain")) domain = Choice(p, "domain", null, "duct", "pipe") == "duct" ? ConnectorDomainType.Hvac : ConnectorDomainType.Piping;
        var it = new MEPNetworkIterator(doc, seed, domain);
        var segs = new List<object>();
        var nodes = new Dictionary<int, object>();
        var elems = new HashSet<long>();
        bool truncated = false;
        (ElementId el, int id)? firstSeg = null;
        for (it.Start(); !it.End(); it.Next())
        {
            var s = it.GetAnalyticalSegment();
            if (s == null) continue;
            if (segs.Count >= max) { truncated = true; break; }
            var elemId = s.RevitElementId;
            elems.Add(elemId.Value);
            var model = it.GetAnalyticalModelData();
            MEPNetworkSegmentData d = null;
            try { d = model?.GetSegmentData(s.Id); } catch { }
            bool ok = d != null && d.IsValid();
            segs.Add(new
            {
                element = elemId.Value, segment = s.Id, type = s.SegmentType.ToString(), start = s.StartNode, end = s.EndNode,
                innerDiameter = U.Out(s.InnerDiameter), areaM2 = U.Area(s.Area), roughness = U.Out(s.Roughness), demandFlowLps = Lps(s.DemandFlow),
                flowLps = ok ? Lps(d.Flow) : (double?)null, velocityMps = ok ? Mps(d.Velocity) : (double?)null,
                pressureDropPa = ok ? Pa(d.PressureDrop) : (double?)null, coefficient = ok ? Math.Round(d.Coefficient, 6) : (double?)null,
                reynolds = ok ? Math.Round(d.ReynoldsNumber, 1) : (double?)null, flowState = ok ? d.FlowState.ToString() : null,
                section = ok ? d.SectionNumber : (int?)null, criticalPath = ok ? d.IsCriticalPath : (bool?)null,
            });
            if (firstSeg == null) firstSeg = (elemId, s.Id);
            foreach (var n in new[] { it.GetAnalyticalNode(), it.GetOtherAnalyticalNode() })
                if (n != null && !nodes.ContainsKey(n.Id))
                    nodes[n.Id] = new { id = n.Id, at = U.Xyz(n.Location), flowBlocked = n.IsFlowBlocked, focal = n.IsFocalNode };
        }
        object critical = null;
#if !REVIT2024
        if (Flag(p, "critical_path", false) && firstSeg != null)
        {
            var f = firstSeg.Value;
            try
            {
                var cp = new CriticalPathCollector(doc, new MEPNetworkSegmentId(f.el, f.id));
                critical = new
                {
                    flowLps = Lps(cp.GetCalculatedFlow()), pressureDropPa = Pa(cp.GetCalculatedPressureDrop()),
                    segments = cp.ToNetworkSegmentIds().Take(max).Select(x => new { element = x.ElementId.Value, segment = x.SegmentId }).ToList(),
                };
            }
            catch (Exception ex) { critical = new { error = ErrorText(ex) }; }
        }
#else
        if (Flag(p, "critical_path", false)) critical = new { error = "The critical path collector needs Revit 2025 or later; 'criticalPath' on each segment still shows it." };
#endif
        return new
        {
            seed = e.Id.Value, domain = domain == ConnectorDomainType.Hvac ? "duct" : "pipe", segmentCount = segs.Count, elementCount = elems.Count,
            nodeCount = nodes.Count, truncated, segments = segs, nodes = nodes.Values.ToList(), critical,
            note = "Flow L/s, velocity m/s, pressure drop Pa, area m², sizes in the model unit; values Revit's network calculation holds now.",
        };
    }

    /// <summary>mep_analytical_systems: analytical air systems and water loops, zone equipment, systems analysis / loads reports.</summary>
    public static object AnalyticalSystems(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        string N(ElementId id) => id == null || id == ElementId.InvalidElementId ? null : doc.GetElement(id)?.Name;
        var systems = new FilteredElementCollector(doc).OfClass(typeof(MEPAnalyticalSystem)).Cast<MEPAnalyticalSystem>().Select(s =>
        {
            object data = null;
            if (s.AnalyticalSystemDomain == AnalyticalSystemDomain.AirSystem && s.GetAirSystemData() is AirSystemData a)
                data = new { fan = a.AirFanType.ToString(), coolingCoil = a.CoolingCoilType.ToString(), heatingCoil = a.HeatingCoilType.ToString(),
                    preheatCoil = a.PreheatCoilType.ToString(), heatExchanger = a.HeatExchangerType.ToString(),
                    chilledWaterLoop = N(a.ChilledWaterLoopId), hotWaterLoop = N(a.HeatingHotWaterLoopId), preheatLoop = N(a.PreheatHotWaterLoopId) };
            else if (s.AnalyticalSystemDomain == AnalyticalSystemDomain.WaterLoop && s.GetWaterLoopData() is WaterLoopData w)
                data = new { loopType = w.WaterLoopType.ToString(), chiller = Safe(() => w.ChillerType.ToString()), condenserLoop = N(w.CondenserWaterLoopId) };
            return (object)new { id = s.Id.Value, name = s.Name, domain = s.AnalyticalSystemDomain.ToString(), data };
        }).ToList();
        var zones = new FilteredElementCollector(doc).OfClass(typeof(ZoneEquipment)).Cast<ZoneEquipment>().Select(z =>
        {
            var d = z.GetZoneEquipmentData();
            return (object)new { id = z.Id.Value, name = z.Name, type = d?.EquipmentType.ToString(), behavior = d?.EquipmentBehavior.ToString(),
                airSystem = N(d?.AirSystemId), chilledWaterLoop = N(d?.ChilledWaterLoopId), hotWaterLoop = N(d?.HotWaterLoopId),
                condenserWaterLoop = N(d?.CondenserWaterLoopId), vrfLoop = N(d?.VRFLoopId), coolingCoil = d?.CoolingCoilType.ToString(),
                heatingCoil = d?.HeatingCoilType.ToString(), complete = d?.IsDataCompleted() };
        }).ToList();
        int maxText = Int(p, "report_chars", 4000, 0, 200000);
        var reports = new FilteredElementCollector(doc).OfClass(typeof(ViewSystemsAnalysisReport)).Cast<ViewSystemsAnalysisReport>().Select(v =>
        {
            bool done = v.IsAnalysisCompleted();
            string text = done && maxText > 0 ? Safe(() => v.GetReportContent()) as string : null;
            return (object)new { id = v.Id.Value, name = v.Name, kind = "systems_analysis", completed = done, style = v.ReportStyle.ToString(),
                at = done ? Safe(() => v.AnalysisDateAndTime.ToString("s")) : null, weatherFile = v.WeatherFile, outputFolder = v.SystemsAnalysisOutputFolder,
                content = text == null ? null : text.Length > maxText ? text.Substring(0, maxText) + " ..." : text };
        }).ToList();
#if !REVIT2024
        reports.AddRange(new FilteredElementCollector(doc).OfClass(typeof(ViewHVACLoadsReport)).Cast<ViewHVACLoadsReport>()
            .Select(v => (object)new { id = v.Id.Value, name = v.Name, kind = "hvac_loads", completed = v.IsAnalysisCompleted() }));
#endif
        return new { systems, zoneEquipment = zones, reports };
    }

#if !REVIT2024
    /// <summary>The size list Revit sizes against: the pipe's segment sizes (like a pipe), or the model's duct sizes of the shape.</summary>
    private static HashSet<MEPSize> Available(Document doc, SizingOptions o, Element like)
    {
        var avail = new HashSet<MEPSize>();
        if (like is Pipe pipe && doc.GetElement(pipe.PipeType.get_Parameter(BuiltInParameter.RBS_PIPE_SEGMENT_PARAM)?.AsElementId() ?? ElementId.InvalidElementId) is Segment seg)
            foreach (var z in seg.GetSizes()) avail.Add(z);
        else if (o.DomainType == ConnectorDomainType.Hvac)
        {
            var dss = DuctSizeSettings.GetDuctSizeSettings(doc);
            var sh = o.ProfileType == ConnectorProfileType.Round ? DuctShape.Round : o.ProfileType == ConnectorProfileType.Oval ? DuctShape.Oval : DuctShape.Rectangular;
            foreach (MEPSize z in dss[sh]) if (z.UsedInSizing) avail.Add(z);
        }
        return avail;
    }
#endif
}
