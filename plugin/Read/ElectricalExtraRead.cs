using Autodesk.Revit.DB.Electrical;

namespace RevitMcpBridge;

/// <summary>Phase 23 (electrical): wires, panel schedule contents, and the model's electrical settings (voltages,
/// distribution systems, wire types, load classifications, demand factors, circuit naming). Reads only.</summary>
internal static class ElectricalExtraRead
{
    private static double Amps(double v) => Math.Round(UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.Amperes), 2);

    /// <summary>Wires: type, wiring type, view, the circuits they show, conductors, vertices, length; totals by type and view.</summary>
    public static object ElectricalWires(Rc rc, Obj p)
    {
        var doc = LinkScope.DocOf(rc.Doc, p, out var link);
        int limit = Int(p, "limit", 200, 1, 10000);
        View view = Has(p, "view") ? Find.ViewOf(doc, NeedStr(p, "view")) : null;
        long? circuit = Has(p, "circuit") ? NeedId(p, "circuit").Value : (long?)null;
        var all = new FilteredElementCollector(doc).OfClass(typeof(Wire)).Cast<Wire>()
            .Where(w => view == null || w.OwnerViewId == view.Id).ToList();
        var rows = new List<Obj>();
        foreach (var w in all)
        {
            List<long> sys;
            try { sys = w.GetMEPSystems().Select(i => i.Value).ToList(); } catch { sys = new List<long>(); }
            if (circuit != null && !sys.Contains(circuit.Value)) continue;
            double len = Find.Builtin(w, "CURVE_ELEM_LENGTH")?.AsDouble() ?? 0;
            if (len <= 0)
                for (int i = 1; i < w.NumberOfVertices; i++) len += w.GetVertex(i).DistanceTo(w.GetVertex(i - 1));
            rows.Add(new Obj
            {
                ["id"] = w.Id.Value, ["type"] = doc.GetElement(w.GetTypeId())?.Name, ["wiring"] = w.WiringType.ToString(),
                ["view"] = doc.GetElement(w.OwnerViewId)?.Name, ["circuits"] = sys,
                ["circuitNumbers"] = sys.Select(i => (doc.GetElement(new ElementId(i)) as ElectricalSystem)?.CircuitNumber).ToList(),
                ["panel"] = sys.Select(i => (doc.GetElement(new ElementId(i)) as ElectricalSystem)?.PanelName).FirstOrDefault(),
                ["hot"] = w.HotConductorNum, ["neutral"] = w.NeutralConductorNum, ["ground"] = w.GroundConductorNum,
                ["vertices"] = w.NumberOfVertices, ["length"] = U.Out(len),
                ["homeRun"] = ElectricalExtraOps.OpenEnds(w) > 0, ["tickMarks"] = ElectricalExtraOps.TickMarks(w),
            });
        }
        return new
        {
            model = doc.Title, link, units = U.Name, count = rows.Count,
            byType = rows.GroupBy(r => (string)r["type"] ?? "").Select(g => new { type = g.Key, count = g.Count(), length = Math.Round(g.Sum(r => (double)r["length"]), 1) }).ToList(),
            byView = rows.GroupBy(r => (string)r["view"] ?? "").Select(g => new { view = g.Key, count = g.Count() }).OrderByDescending(x => x.count).ToList(),
            withoutCircuit = rows.Count(r => ((List<long>)r["circuits"]).Count == 0),
            wires = rows.Take(limit).ToList(), truncated = rows.Count > limit,
            note = "Wires are 2D annotation of circuits in plan views; circuit lengths come from the circuit path, not the wires.",
        };
    }

    /// <summary>Panel schedules as they read: per slot the circuit (number, load name, phases) or spare / space and lock;
    /// optionally every cell of the circuit table and the header / summary / footer text.</summary>
    public static object PanelScheduleData(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        int limit = Int(p, "limit", 10, 1, 500);
        bool cells = Flag(p, "cells", false);
        var views = new FilteredElementCollector(doc).OfClass(typeof(PanelScheduleView)).Cast<PanelScheduleView>().Where(v => !v.IsTemplate).ToList();
        if (Str(p, "panel") is string pn)
            views = views.Where(v => doc.GetElement(v.GetPanel()) is Element e && (e.Id.Value.ToString(CultureInfo.InvariantCulture) == pn
                || string.Equals(ElectricalRead.Shown(e, "RBS_ELEC_PANEL_NAME"), pn, StringComparison.OrdinalIgnoreCase)
                || string.Equals(v.Name, pn, StringComparison.OrdinalIgnoreCase))).ToList();
        var outRows = new List<object>();
        foreach (var v in views.OrderBy(v => v.Name).Take(limit))
        {
            var data = v.GetTableData();
            var body = v.GetSectionData(SectionType.Body);
            var slots = new List<Obj>();
            for (int slot = 1; slot <= data.NumberOfSlots; slot++)
            {
                IList<int> rr, cc;
                try { v.GetCellsBySlotNumber(slot, out rr, out cc); } catch { continue; }
                if (rr == null || rr.Count == 0) continue;
                int r = rr[0], c = cc[0];
                var cid = v.GetCircuitIdByCell(r, c);
                var cs = cid == ElementId.InvalidElementId ? null : doc.GetElement(cid) as ElectricalSystem;
                slots.Add(new Obj
                {
                    ["slot"] = slot, ["row"] = r, ["column"] = c,
                    ["state"] = v.IsSpare(r, c) ? "spare" : v.IsSpace(r, c) ? "space" : cs != null ? "circuit" : "empty",
                    ["locked"] = v.IsSlotLocked(r, c), ["circuitId"] = cs?.Id.Value, ["circuit"] = cs?.CircuitNumber, ["loadName"] = cs?.LoadName,
                    ["poles"] = cs == null ? null : ElectricalRead.Shown(cs, "RBS_ELEC_NUMBER_OF_POLES"),
                    ["rating"] = cs == null ? null : ElectricalRead.Shown(cs, "RBS_ELEC_CIRCUIT_RATING_PARAM"),
                    ["phaseLoadVA"] = cs == null ? null : ElectricalRead.PhaseLoads(cs),
                });
            }
            List<List<string>> Text(SectionType st)
            {
                var sd = v.GetSectionData(st);
                if (sd == null || sd.HideSection) return null;
                var t = new List<List<string>>();
                for (int r = sd.FirstRowNumber; r <= sd.LastRowNumber; r++)
                {
                    var row = new List<string>();
                    for (int c = sd.FirstColumnNumber; c <= sd.LastColumnNumber; c++) { try { row.Add(v.GetCellText(st, r, c)); } catch { row.Add(null); } }
                    if (row.Any(x => !string.IsNullOrWhiteSpace(x))) t.Add(row);
                }
                return t;
            }
            var panel = doc.GetElement(v.GetPanel());
            var circuitSlots = slots.Where(x => (string)x["state"] == "circuit").ToList();
            double Sum(string ph) => Math.Round(circuitSlots.Select(x => x["circuitId"]).Distinct()
                .Select(id => doc.GetElement(new ElementId((long)id)) as ElectricalSystem).Where(x => x != null)
                .Sum(x => ph == "a" ? ElectricalRead.VA(x.ApparentLoadPhaseA) : ph == "b" ? ElectricalRead.VA(x.ApparentLoadPhaseB) : ElectricalRead.VA(x.ApparentLoadPhaseC)), 1);
            outRows.Add(new
            {
                view = v.Name, viewId = v.Id.Value, panel = panel == null ? null : ElectricalRead.Shown(panel, "RBS_ELEC_PANEL_NAME"), panelId = panel?.Id.Value,
                template = doc.GetElement(v.GetTemplate())?.Name, scheduleType = data.ScheduleType.ToString(), configuration = data.PanelConfiguration.ToString(),
                slotCount = data.NumberOfSlots, circuits = circuitSlots.Select(x => x["circuitId"]).Distinct().Count(),
                spares = slots.Count(x => (string)x["state"] == "spare"), spaces = slots.Count(x => (string)x["state"] == "space"),
                empty = slots.Count(x => (string)x["state"] == "empty"), locked = slots.Count(x => (bool)x["locked"]),
                phaseTotalsVA = new { a = Sum("a"), b = Sum("b"), c = Sum("c") },
                slots,
                header = cells ? Text(SectionType.Header) : null, body = cells ? Text(SectionType.Body) : null,
                summary = Text(SectionType.Summary), footer = cells ? Text(SectionType.Footer) : null,
                bodySize = new { rows = body?.NumberOfRows, columns = body?.NumberOfColumns },
            });
        }
        return new
        {
            count = views.Count, schedules = outRows, truncated = views.Count > limit,
            note = "Phase totals add each circuit's per-phase apparent load as Revit computes it (no demand factors); the summary rows are the schedule's own text.",
        };
    }

    /// <summary>Electrical settings: voltage types, distribution systems, wire types, load classifications with their demand
    /// factors, demand factor definitions (rule and table), circuit naming and defaults.</summary>
    public static object ElectricalSettings(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var es = ElectricalSetting.GetElectricalSettings(doc);
        var volts = new List<object>();
        foreach (VoltageType vt in es.VoltageTypes)
            volts.Add(new { id = vt.Id.Value, name = vt.Name, volts = Math.Round(vt.ActualValue, 2), min = Math.Round(vt.MinValue, 2), max = Math.Round(vt.MaxValue, 2), inUse = vt.IsInUse });
        var dists = new List<object>();
        foreach (DistributionSysType d in es.DistributionSysTypes)
            dists.Add(new { id = d.Id.Value, name = d.Name, phase = d.ElectricalPhase.ToString(), configuration = d.ElectricalPhaseConfiguration.ToString(),
                            wires = d.NumWires, lineToLine = d.VoltageLineToLine?.Name, lineToGround = d.VoltageLineToGround?.Name, inUse = d.IsInUse });
        var wires = new List<object>();
        foreach (WireType w in es.WireTypes) wires.Add(new { id = w.Id.Value, name = w.Name, neutralRequired = w.NeutralRequired, inUse = w.IsInUse });
        var dfs = new FilteredElementCollector(doc).OfClass(typeof(ElectricalDemandFactorDefinition)).Cast<ElectricalDemandFactorDefinition>().ToList();
        bool byLoad(ElectricalDemandFactorRule r) => r == ElectricalDemandFactorRule.LoadTable || r == ElectricalDemandFactorRule.LoadTablePerPortion;
        var demand = dfs.OrderBy(d => d.Name).Select(d => new
        {
            id = d.Id.Value, name = d.Name, rule = d.RuleType.ToString(),
            values = d.GetValues().Select(v => new
            {
                from = byLoad(d.RuleType) ? ElectricalRead.VA(v.MinRange) : v.MinRange,
                to = v.MaxRange > 1e20 ? (double?)null : byLoad(d.RuleType) ? ElectricalRead.VA(v.MaxRange) : v.MaxRange,
                factor = v.Factor,
            }).ToList(),
            rangeUnit = byLoad(d.RuleType) ? "VA" : d.RuleType == ElectricalDemandFactorRule.Constant ? null : "count",
            additionalLoadVA = d.IncludeAdditionalLoad ? ElectricalRead.VA(d.AdditionalLoad) : (double?)null,
        }).ToList();
        var lcs = new FilteredElementCollector(doc).OfClass(typeof(ElectricalLoadClassification)).Cast<ElectricalLoadClassification>()
            .OrderBy(l => l.Name).Select(l => new { id = l.Id.Value, name = l.Name, abbreviation = l.Abbreviation, demandFactor = doc.GetElement(l.DemandFactorId)?.Name,
                                                    spaceLoadClass = l.SpaceLoadClass.ToString(), motor = l.Motor, spare = l.Spare }).ToList();
        string naming = null;
        try { naming = doc.GetElement(CircuitNamingSchemeSettings.GetCircuitNamingSchemeSettings(doc).CircuitNamingSchemeId)?.Name; } catch { /* none */ }
        return new
        {
            units = U.Name, voltageTypes = volts, distributionSystems = dists, wireTypes = wires,
            loadClassifications = lcs, demandFactors = demand,
            circuits = new
            {
                namingScheme = naming, phaseNames = new[] { es.CircuitNamePhaseA, es.CircuitNamePhaseB, es.CircuitNamePhaseC },
                defaultRatingA = Amps(es.CircuitRating), pathOffset = U.Out(es.CircuitPathOffset),
                loadCalculation = es.CircuitLoadCalculationMethod.ToString(), sequence = es.CircuitSequence.ToString(),
            },
            note = "Demand factor ranges are VA for load-based rules and a number of items for quantity-based rules.",
        };
    }
}
