using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;

namespace RevitMcpBridge;

/// <summary>Phase 25 (gap G18): the electrical analytical model for early-stage power distribution. Analytical nodes
/// (power source, transformer, transfer switch, bus, equipment load) fed from each other, area-based load types,
/// boundary lines and load areas, and area-based loads. Every voltage, rating, load and density is the engineer's;
/// Revit computes currents and totals.</summary>
internal static class PowerOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["power_node_create"] = PowerNodeCreate;
        ops["power_node_connect"] = PowerNodeConnect;
        ops["area_load_type_create"] = AreaLoadTypeCreate;
        ops["area_load_boundary_create"] = AreaLoadBoundaryCreate;
        ops["area_load_create"] = AreaLoadCreate;
    }

    internal static double InV(double v) => UnitUtils.ConvertToInternalUnits(v, UnitTypeId.Volts);
    internal static double InA(double a) => UnitUtils.ConvertToInternalUnits(a, UnitTypeId.Amperes);
    internal static double InVA(double va) => UnitUtils.ConvertToInternalUnits(va, UnitTypeId.VoltAmperes);
    internal static double InVAm2(double d) => UnitUtils.ConvertToInternalUnits(d, UnitTypeId.VoltAmperesPerSquareMeter);
    internal static double V(double x) => Math.Round(UnitUtils.ConvertFromInternalUnits(x, UnitTypeId.Volts), 2);
    internal static double A(double x) => Math.Round(UnitUtils.ConvertFromInternalUnits(x, UnitTypeId.Amperes), 2);
    internal static double VA(double x) => Math.Round(UnitUtils.ConvertFromInternalUnits(x, UnitTypeId.VoltAmperes), 1);
    internal static double VAm2(double x) => Math.Round(UnitUtils.ConvertFromInternalUnits(x, UnitTypeId.VoltAmperesPerSquareMeter), 2);

    internal static List<ElectricalAnalyticalNode> Nodes(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(ElectricalAnalyticalNode)).Cast<ElectricalAnalyticalNode>().OrderBy(n => n.Name).ToList();

    internal static ElectricalAnalyticalNode NodeOf(Document doc, string spec, Dictionary<string, ElectricalAnalyticalNode> madeNow = null)
    {
        if (madeNow != null && madeNow.TryGetValue(spec.ToLowerInvariant(), out var m)) return m;
        if (long.TryParse(spec, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && doc.GetElement(new ElementId(id)) is ElectricalAnalyticalNode byId) return byId;
        var all = Nodes(doc).Where(n => string.Equals(n.Name, spec, StringComparison.OrdinalIgnoreCase)).ToList();
        if (all.Count == 1) return all[0];
        if (all.Count > 1) throw new ArgumentException($"{all.Count} analytical nodes are named '{spec}': give the id.");
        throw new ArgumentException($"No electrical analytical node '{spec}' (power_distribution lists them).");
    }

    internal static ElectricalLoadClassification LoadClass(Document doc, string spec) =>
        new FilteredElementCollector(doc).OfClass(typeof(ElectricalLoadClassification)).Cast<ElectricalLoadClassification>()
            .FirstOrDefault(l => string.Equals(l.Name, spec, StringComparison.OrdinalIgnoreCase) || l.Id.Value.ToString(CultureInfo.InvariantCulture) == spec)
        ?? throw new ArgumentException($"No load classification '{spec}' (electrical_settings lists them; load_classification_set makes one).");

#if !REVIT2024
    private static DistributionSysType DistSys(Document doc, string spec)
    {
        var all = new FilteredElementCollector(doc).OfClass(typeof(DistributionSysType)).Cast<DistributionSysType>().ToList();
        return all.FirstOrDefault(d => string.Equals(d.Name, spec, StringComparison.OrdinalIgnoreCase) || d.Id.Value.ToString(CultureInfo.InvariantCulture) == spec)
               ?? throw new ArgumentException($"No distribution system '{spec}'. Available: {string.Join(", ", all.Select(d => d.Name))}.");
    }
#endif

    private static ElectricalAnalyticalNodeType Kind(string k) => k switch
    {
        "source" => ElectricalAnalyticalNodeType.PowerSource,
        "transformer" => ElectricalAnalyticalNodeType.Transformer,
        "transfer_switch" => ElectricalAnalyticalNodeType.TransferSwitch,
        "bus" => ElectricalAnalyticalNodeType.Bus,
        "load" => ElectricalAnalyticalNodeType.EquipmentLoad,
        _ => throw new ArgumentException($"kind '{k}': give source, transformer, transfer_switch, bus or load."),
    };

    private static void Connect(Document doc, ElectricalAnalyticalNode node, ElectricalAnalyticalNode up)
    {
        doc.Regenerate();   // property data set in this transaction must be current before Revit checks the connection rules
        if (node.CanConnectToUpstreamNode(up.Id)) { node.ConnectToUpstreamNode(up.Id); return; }
        string why;
        try { node.ConnectToUpstreamNode(up.Id); return; }   // Revit's own message says more than CanConnect's false
        catch (Exception ex) { why = ex.Message; }
        throw new ArgumentException($"'{node.Name}' cannot be fed from '{up.Name}' (Revit: {why}; e.g. a source has no upstream, a load feeds nothing, "
            + $"a loop, or on Revit 2027 a voltage / phases / distribution system that do not suit the upstream node). {Describe(doc, up)}; {Describe(doc, node)}.");
    }

    private static void ConnectArea(Document doc, AreaBasedLoadData d, string name, ElectricalAnalyticalNode n)
    {
        doc.Regenerate();
        if (d.CanConnectToUpstreamNode(n.Id)) { d.ConnectToUpstreamNode(n.Id); return; }
        string why;
        try { d.ConnectToUpstreamNode(n.Id); return; }
        catch (Exception ex) { why = ex.Message; }
        throw new ArgumentException($"Area-based load '{name}' cannot be fed from '{n.Name}' (Revit: {why}; on Revit 2027 the load's voltage and phases "
            + $"must suit the upstream distribution system: give voltage / phases). Load: {Math.Round(UnitUtils.ConvertFromInternalUnits(d.Voltage, UnitTypeId.Volts), 1)} V. {Describe(doc, n)}.");
    }

    private static string Describe(Document doc, ElectricalAnalyticalNode n)
    {
        var d = n.GetAnalyticalPropertyData();
        string s = $"{n.Name} [{n.NodeType}";
#if !REVIT2024
        if (d is AnalyticalPowerDistributableNodeData pd)
            s += $", distribution system {doc.GetElement(pd.DistributionSystem)?.Name ?? "none"}, {Math.Round(UnitUtils.ConvertFromInternalUnits(pd.AssignedVoltage, UnitTypeId.Volts), 1)} V, {pd.AssignedPhasesNumber} phase(s)";
        if (d is AnalyticalEquipmentLoadData ld)
            s += $", {Math.Round(UnitUtils.ConvertFromInternalUnits(ld.Voltage, UnitTypeId.Volts), 1)} V, {ld.PhasesNumber} phase(s)";
#endif
        return s + $", upstream {n.GetUpstreamNodeIds().Count}, downstream {n.GetDownstreamNodeIds().Count}]";
    }

    /// <summary>Electrical analytical nodes from the engineer's list, each optionally fed from an existing node or one made
    /// earlier in the same list; ratings, voltages, loads and distribution systems as given.</summary>
    private static object PowerNodeCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var made = new Dictionary<string, ElectricalAnalyticalNode>();
        var rows = new List<object>();
        foreach (var item in ObjList(p, "nodes", 200))
        {
            string name = NeedStr(item, "name");
            string kindName = NeedStr(item, "kind").ToLowerInvariant();
            var kind = Kind(kindName);
            if (Nodes(doc).Any(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)) || made.ContainsKey(name.ToLowerInvariant()))
                throw new ArgumentException($"An analytical node '{name}' exists. Give another name.");
            var node = ElectricalAnalyticalNode.Create(doc, kind, name);
            made[name.ToLowerInvariant()] = node;
            SetData(doc, node, item, kindName);
            if (Str(item, "fed_by") is string up) Connect(doc, node, NodeOf(doc, up, made));
            rows.Add(node);
        }
        doc.Regenerate();
        return new { nodes = rows.Cast<ElectricalAnalyticalNode>().Select(n => PowerRead.NodeRow(doc, n)).ToList() };
    }

    private static void SetData(Document doc, ElectricalAnalyticalNode node, Obj item, string kind)
    {
        var data = node.GetAnalyticalPropertyData();
        string Not(string key) => $"'{key}' does not apply to a {kind} node.";
        if (Dbl(item, "current_rating") is double cr)
        {
            if (data is AnalyticalBusData bus) bus.CurrentRating = InA(cr);
            else if (data is AnalyticalTransferSwitchData ts) ts.CurrentRating = InA(cr);
            else throw new ArgumentException(Not("current_rating"));
        }
        if (Dbl(item, "load") is double va)
        {
            if (data is AnalyticalEquipmentLoadData ld) ld.ApparentLoad = InVA(va); else throw new ArgumentException(Not("load"));
        }
        if (Dbl(item, "power_factor") is double pf)
        {
            if (pf <= 0 || pf > 1) throw new ArgumentException("power_factor must be > 0 and <= 1.");
            if (data is AnalyticalEquipmentLoadData ld) ld.PowerFactor = pf; else throw new ArgumentException(Not("power_factor"));
        }
        if (Str(item, "load_classification") is string lc)
        {
            if (data is AnalyticalEquipmentLoadData ld) ld.LoadClassification = LoadClass(doc, lc).Id; else throw new ArgumentException(Not("load_classification"));
        }
#if REVIT2024
        if (Dbl(item, "voltage") is double v)
        {
            if (data is AnalyticalBusData bus) bus.Voltage = InV(v);
            else if (data is AnalyticalPowerSourceData src) src.Voltage = InV(v);
            else if (data is AnalyticalTransferSwitchData ts) ts.Voltage = InV(v);
            else if (data is AnalyticalEquipmentLoadData ld) ld.Voltage = InV(v);
            else throw new ArgumentException(Not("voltage"));
        }
        foreach (var k in new[] { "distribution_system", "secondary_distribution_system", "power_rating", "phases" })
            if (Has(item, k)) throw new ArgumentException($"'{k}' needs Revit 2027; Revit 2024 nodes take voltage.");
#else
        if (Str(item, "distribution_system") is string ds)
        {
            if (data is AnalyticalPowerDistributableNodeData pd) pd.DistributionSystem = DistSys(doc, ds).Id; else throw new ArgumentException(Not("distribution_system"));
        }
        if (Str(item, "secondary_distribution_system") is string sds)
        {
            if (data is AnalyticalTransformerData tr) tr.SecondaryDistributionSystem = DistSys(doc, sds).Id; else throw new ArgumentException(Not("secondary_distribution_system"));
        }
        if (Dbl(item, "power_rating") is double kva)
        {
            if (data is AnalyticalPowerSourceData src) src.ApparentPowerRating = InVA(kva * 1000);
            else if (data is AnalyticalTransformerData tr) tr.ApparentPowerRating = InVA(kva * 1000);
            else throw new ArgumentException(Not("power_rating"));
        }
        if (Dbl(item, "voltage") is double v)
        {
            if (data is AnalyticalEquipmentLoadData ld) ld.Voltage = InV(v);
            else throw new ArgumentException("On Revit 2027 a source, transformer, transfer switch or bus takes its voltage from distribution_system; voltage is for loads.");
        }
        if (Has(item, "phases"))
        {
            if (data is AnalyticalEquipmentLoadData ld) ld.PhasesNumber = Int(item, "phases", 1, 1, 3); else throw new ArgumentException(Not("phases"));
        }
#endif
    }

    /// <summary>Feed a node (or an area-based load) from another node, or disconnect it from one.</summary>
    private static object PowerNodeConnect(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string spec = NeedRef(p, "node");
        string up = Str(p, "fed_by"), off = Str(p, "disconnect_from");
        if ((up == null) == (off == null) && !Flag(p, "disconnect", false)) throw new ArgumentException("Give fed_by or disconnect_from (or disconnect: true for an area-based load).");
        if (AreaLoadOf(doc, spec) is Zone z)
        {
            var d = (AreaBasedLoadData)z.GetDomainData();
            if (up != null)
            {
                var n = NodeOf(doc, up);
                ConnectArea(doc, d, z.Name, n);
            }
            else
            {
                if (!d.CanDisconnectFromUpstreamNode()) throw new ArgumentException($"Area-based load '{z.Name}' has no upstream node.");
                d.DisconnectFromUpstreamNode();
            }
            doc.Regenerate();
            return new { areaLoad = PowerRead.AreaLoadRow(doc, z) };
        }
        var node = (ElectricalAnalyticalNode)c.Editable(NodeOf(doc, spec));
        if (up != null) Connect(doc, node, NodeOf(doc, up));
        else
        {
            var from = NodeOf(doc, off);
            if (!node.CanDisconnectFromUpstreamNode(from.Id)) throw new ArgumentException($"'{node.Name}' is not fed from '{from.Name}'.");
            node.DisconnectFromUpstreamNode(from.Id);
        }
        doc.Regenerate();
        return new { node = PowerRead.NodeRow(doc, node) };
    }

    internal static List<Zone> AreaLoads(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(Zone)).Cast<Zone>().Where(z => z.GetDomainData() is AreaBasedLoadData).OrderBy(z => z.Name).ToList();

    private static Zone AreaLoadOf(Document doc, string spec)
    {
        if (long.TryParse(spec, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && doc.GetElement(new ElementId(id)) is Zone byId
            && byId.GetDomainData() is AreaBasedLoadData) return byId;
        var hits = AreaLoads(doc).Where(z => string.Equals(z.Name, spec, StringComparison.OrdinalIgnoreCase)).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    internal static List<AreaBasedLoadType> LoadTypes(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(AreaBasedLoadType)).Cast<AreaBasedLoadType>().OrderBy(t => t.Name).ToList();

    /// <summary>An area-based load type: load classification, apparent power density (VA/m2) and power factor.</summary>
    private static object AreaLoadTypeCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        string ifExists = Choice(p, "if_exists", "fail", "fail", "skip", "update");
        var t = LoadTypes(doc).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        string action;
        if (t != null)
        {
            if (ifExists == "fail") throw new ArgumentException($"An area-based load type '{name}' exists. Give if_exists: skip or update.");
            if (ifExists == "skip") return new { action = "skipped", type = PowerRead.LoadTypeRow(doc, t) };
            t = (AreaBasedLoadType)c.Editable(t);
            action = "updated";
        }
        else { t = AreaBasedLoadType.Create(doc, name); action = "created"; }
        if (Str(p, "load_classification") is string lc) t.LoadClassification = LoadClass(doc, lc).Id;
        // Revit keeps the true power density when the power factor changes (apparent density moves with it),
        // so the power factor goes first and the engineer's apparent density is written last.
        double? density = Dbl(p, "density");
        if (density is double d && d < 0) throw new ArgumentException("density must be >= 0 (VA/m2).");
        if (Dbl(p, "power_factor") is double pf)
        {
            if (pf <= 0 || pf > 1) throw new ArgumentException("power_factor must be > 0 and <= 1.");
            double keep = t.ApparentPowerDensity;
            t.PowerFactor = pf;
            if (density == null && action == "updated") t.ApparentPowerDensity = keep;
        }
        if (density is double dd) t.ApparentPowerDensity = InVAm2(dd);
#if !REVIT2024
        if (Str(p, "power_factor_state") is string st)
            t.PowerFactorState = st.Equals("leading", StringComparison.OrdinalIgnoreCase) ? PowerFactorStateType.Leading
                               : st.Equals("lagging", StringComparison.OrdinalIgnoreCase) ? PowerFactorStateType.Lagging
                               : throw new ArgumentException("power_factor_state must be lagging or leading.");
#else
        if (Has(p, "power_factor_state")) throw new ArgumentException("power_factor_state needs Revit 2027.");
#endif
        return new { action, type = PowerRead.LoadTypeRow(doc, t) };
    }

    /// <summary>Area-based load boundary lines on a level (closed loops or single lines); optionally the load areas Revit
    /// makes in the empty regions they enclose.</summary>
    private static object AreaLoadBoundaryCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var level = Find.NeedLevel(doc, p);
        var curves = new List<Curve>();
        if (Has(p, "loops"))
        {
            int i = 0;
            foreach (var loop in NeedArr(p, "loops", 50))
            {
                i++;
                if (!(loop is List<object> pts) || pts.Count < 3) throw new ArgumentException($"loops[{i}] needs at least 3 points [x, y].");
                var xyz = pts.Select((v, k) => U.Pt(v, $"loops[{i}] point {k + 1}", level.Elevation)).Select(q => new XYZ(q.X, q.Y, level.Elevation)).ToList();
                for (int k = 0; k < xyz.Count; k++) curves.Add(U.Segment(xyz[k], xyz[(k + 1) % xyz.Count], $"loops[{i}] edge {k + 1}"));
            }
        }
        if (Has(p, "lines"))
            foreach (var l in ObjList(p, "lines", 500)) curves.Add(U.Curve(l, "lines", level.Elevation, flatten: true));
        if (curves.Count == 0) throw new ArgumentException("Give loops (closed polygons) and / or lines ({start, end, mid?}).");
        var made = CurveElement.CreateAreaBasedLoadBoundaryLines(doc, curves, level.Id);
        var top = Str(p, "top_level") is string tl ? Find.LevelOf(doc, tl) : null;
        var bottom = Str(p, "bottom_level") is string bl ? Find.LevelOf(doc, bl) : null;
        if (top != null || bottom != null)
            foreach (var ce in made)
            {
                var d = ce.GetAreaBasedLoadBoundaryLineData();
                if (top != null) d.TopLevelId = top.Id;
                if (bottom != null) d.BottomLevelId = bottom.Id;
            }
        var areas = new List<object>();
        if (Flag(p, "load_areas", true))
        {
            doc.Regenerate();
            var phase = Phase(doc, p);
            var ids = ElectricalLoadAreaData.CreateElectricalLoadAreas(doc, level.Id, phase.Id);
            doc.Regenerate();
            areas = ids.Select(id => doc.GetElement(id)).OfType<SpatialElement>().Select(PowerRead.LoadAreaRow).Cast<object>().ToList();
        }
        return new { lines = made.Select(x => x.Id.Value).ToList(), loadAreas = areas };
    }

    private static Phase Phase(Document doc, Obj p)
    {
        var phases = doc.Phases.Cast<Phase>().ToList();
        if (Str(p, "phase") is string n)
            return phases.FirstOrDefault(ph => string.Equals(ph.Name, n, StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"No phase '{n}'. Phases: {string.Join(", ", phases.Select(ph => ph.Name))}.");
        return phases.Last();
    }

    /// <summary>An area-based load on a level: its type, the load areas it covers (given, or every load area on the level
    /// not yet in a load) and optionally the node that feeds it.</summary>
    private static object AreaLoadCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var level = Find.NeedLevel(doc, p);
        var phase = Phase(doc, p);
        string tn = NeedStr(p, "type");
        var type = LoadTypes(doc).FirstOrDefault(t => string.Equals(t.Name, tn, StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"No area-based load type '{tn}' (area_load_type_create makes one).");
        List<SpatialElement> areas;
        if (Has(p, "load_areas"))
            areas = c.Elements(p, "load_areas", 500).Select(e => e as SpatialElement is SpatialElement s && s.SpatialElementType == SpatialElementType.ElectricalLoadArea
                        ? s : throw new ArgumentException($"{e.Id.Value} is not an electrical load area (power_distribution lists them).")).ToList();
        else
            areas = PowerRead.LoadAreas(doc).Where(a => a.LevelId == level.Id
                        && !(((ElectricalLoadAreaData)a.GetSpatialElementDomainData()).GetAreaBasedLoadIds().Any())).ToList();
        if (areas.Count == 0) throw new ArgumentException($"No free electrical load area on level '{level.Name}': area_load_boundary_create makes them.");
        var z = Zone.CreateAreaBasedLoad(doc, name, level.Id, phase.Id);
        var d = (AreaBasedLoadData)z.GetDomainData();
        d.AreaBasedLoadType = type.Id;
        foreach (var a in areas) d.AddElectricalLoadArea(a.Id);
        if (Dbl(p, "voltage") is double v) d.Voltage = InV(v);
#if !REVIT2024
        if (Has(p, "phases")) d.PhasesNumber = Int(p, "phases", 1, 1, 3);
#else
        if (Has(p, "phases")) throw new ArgumentException("phases needs Revit 2027.");
#endif
        if (Str(p, "fed_by") is string up)
        {
            var n = NodeOf(doc, up);
            ConnectArea(doc, d, name, n);
        }
        doc.Regenerate();
        return new { areaLoad = PowerRead.AreaLoadRow(doc, z) };
    }
}
