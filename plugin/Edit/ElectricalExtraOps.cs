using Autodesk.Revit.DB.Electrical;

namespace RevitMcpBridge;

/// <summary>Phase 23 (electrical): wires, panel schedule slots, load classifications, demand factors, circuit paths and
/// electrical settings. Values (factors, voltages, ratings) are the engineer's; nothing is sized or calculated here.</summary>
internal static class ElectricalExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["wire_create"] = WireCreate;
        ops["wire_set"] = WireSet;
        ops["panel_schedule_edit"] = PanelScheduleEdit;
        ops["load_classification_set"] = LoadClassificationSet;
        ops["demand_factor_set"] = DemandFactorSet;
        ops["circuit_path_set"] = CircuitPathSet;
        ops["electrical_settings_add"] = ElectricalSettingsAdd;
    }

    private static double InVA(double va) => UnitUtils.ConvertToInternalUnits(va, UnitTypeId.VoltAmperes);

    // ------------------------------------------------------------------ wires

    /// <summary>Wires in a plan view between two elements' electrical connectors (arc or chamfer), through optional points;
    /// or a home run: from an element's connector to a free end point (Revit draws the home run arrow there).</summary>
    private static object WireCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p);
        if (!(view is ViewPlan)) throw new ArgumentException($"Wires are drawn in plan views; '{view.Name}' is a {view.ViewType}.");
        var types = new FilteredElementCollector(doc).OfClass(typeof(WireType)).Cast<WireType>().ToList();
        if (types.Count == 0) throw new ArgumentException("This model has no wire type.");
        var wt = Str(p, "type") is string tn
            ? types.FirstOrDefault(t => string.Equals(t.Name, tn, StringComparison.OrdinalIgnoreCase) || t.Id.Value.ToString(CultureInfo.InvariantCulture) == tn)
              ?? throw new ArgumentException($"No wire type '{tn}'. Wire types: {string.Join(", ", types.Select(t => t.Name))}.")
            : types.OrderBy(t => t.Name).First();
        var wiring = Choice(p, "wiring", "arc", "arc", "chamfer") == "arc" ? WiringType.Arc : WiringType.Chamfer;
        double z = view.GenLevel?.Elevation ?? view.Origin.Z;
        int? hot = Has(p, "hot") ? IntStrict(p, "hot", 0, 0, 20) : (int?)null, neu = Has(p, "neutral") ? IntStrict(p, "neutral", 0, 0, 20) : (int?)null,
             gnd = Has(p, "ground") ? IntStrict(p, "ground", 0, 0, 20) : (int?)null;
        var made = new List<object>();
        int n = 0;
        foreach (var it in ObjList(p, "items", 500))
        {
            n++;
            var a = c.Editable(Find.Elem(doc, NeedId(it, "from")));
            bool homeRun = Has(it, "home_run");
            if (homeRun && Has(it, "to")) throw new ArgumentException($"Wire {n}: give 'to' (a wire between two elements) or 'home_run' (an end point toward the panel), not both.");
            if (homeRun)
            {
                made.Add(HomeRun(c, view, wt, wiring, n, a, U.NeedPt(it, "home_run", z), Has(it, "via") ? NeedArr(it, "via", 50).Select(o => U.NeedPt(new Obj { ["pt"] = o }, "pt", 0)).ToList() : new List<XYZ>(), z, hot, neu, gnd));
                continue;
            }
            var b = c.Editable(Find.Elem(doc, NeedId(it, "to")));
            var ca = ElectricalRead.ElecConns(a).ToList(); var cb = ElectricalRead.ElecConns(b).ToList();
            if (ca.Count == 0) throw new ArgumentException($"Wire {n}: element {a.Id.Value} has no electrical connector.");
            if (cb.Count == 0) throw new ArgumentException($"Wire {n}: element {b.Id.Value} has no electrical connector.");
            var conA = ca.OrderBy(x => x.Origin.DistanceTo(b is FamilyInstance fb && fb.Location is LocationPoint lb ? lb.Point : cb[0].Origin)).First();
            var conB = cb.OrderBy(x => x.Origin.DistanceTo(conA.Origin)).First();
            var via = Has(it, "via") ? NeedArr(it, "via", 50).Select(o => U.NeedPt(new Obj { ["pt"] = o }, "pt", 0)).ToList() : new List<XYZ>();
            // Revit wants the wire's vertices on the view's plane; which height that is differs between floor and ceiling
            // plans, so the candidate heights are tried in turn and the first set Revit accepts is used
            var heights = new List<double> { z, conA.Origin.Z, view.SketchPlane?.GetPlane().Origin.Z ?? z, 0 }.Distinct().ToList();
            List<XYZ> pts = null, first = null;
            foreach (var h in heights)
            {
                XYZ At(XYZ q) => new XYZ(q.X, q.Y, h);
                var cand = new List<XYZ> { At(conA.Origin) };
                cand.AddRange(via.Select(At));
                cand.Add(At(conB.Origin));
                if (cand[0].DistanceTo(cand[cand.Count - 1]) < U.Mm(10)) throw new ArgumentException($"Wire {n}: the two connectors are at the same point in plan.");
                var tries = new List<List<XYZ>> { cand };
                if (cand.Count == 2)
                {
                    // an arc wire is drawn through a middle vertex: bow it to one side by a fifth of its length
                    var d = cand[1] - cand[0]; var side = new XYZ(-d.Y, d.X, 0).Normalize() * (d.GetLength() / 5);
                    tries.Insert(0, new List<XYZ> { cand[0], cand[0] + d / 2 + side, cand[1] });
                }
                first ??= tries[0];
                pts = tries.FirstOrDefault(t => Wire.AreVertexPointsValid(t, conA, conB));
                if (pts != null) break;
            }
            Wire w;
            try { w = Wire.Create(doc, wt.Id, view.Id, wiring, pts ?? first, conA, conB); }
            catch (Exception ex)
            {
                throw new ArgumentException($"Wire {n}: Revit rejects the vertices at every plan height tried ({ex.Message.Trim()}). Check that 'via' points are distinct and between the elements, and that both elements show in view '{view.Name}'.");
            }
            doc.Regenerate();
            if (hot != null) w.HotConductorNum = hot.Value;
            if (neu != null) w.NeutralConductorNum = neu.Value;
            if (gnd != null) w.GroundConductorNum = gnd.Value;
            doc.Regenerate();
            if ((hot != null && w.HotConductorNum != hot) || (neu != null && w.NeutralConductorNum != neu) || (gnd != null && w.GroundConductorNum != gnd))
                c.Warn($"wire {n}: Revit keeps the conductors of the circuit's wire (hot {w.HotConductorNum}, neutral {w.NeutralConductorNum}, ground {w.GroundConductorNum}), not the ones given.");
            made.Add(WireRow(doc, w, a.Id.Value, b.Id.Value));
        }
        return new { view = view.Name, type = wt.Name, wiring = wiring.ToString(), created = made.Count, wires = made,
                     note = "Wires are annotation of circuits; they do not put elements on a circuit (electrical_circuit_create does)." };
    }

    /// <summary>A home run: a wire from the element's electrical connector, through the via points, to a free end (no
    /// connector there), so Revit shows the home run arrow at that end. Tried at the same plan heights as a wire.</summary>
    private static object HomeRun(EditContext c, View view, WireType wt, WiringType wiring, int n, Element a, XYZ end, List<XYZ> via, double z,
                                  int? hot, int? neu, int? gnd)
    {
        var doc = c.Doc;
        var ca = ElectricalRead.ElecConns(a).ToList();
        if (ca.Count == 0) throw new ArgumentException($"Wire {n}: element {a.Id.Value} has no electrical connector.");
        var conA = ca.OrderBy(x => new XYZ(x.Origin.X - end.X, x.Origin.Y - end.Y, 0).GetLength()).First();
        var heights = new List<double> { z, conA.Origin.Z, view.SketchPlane?.GetPlane().Origin.Z ?? z, 0 }.Distinct().ToList();
        Wire w = null;
        string why = null;
        foreach (var h in heights)
        {
            XYZ At(XYZ q) => new XYZ(q.X, q.Y, h);
            var pts = new List<XYZ> { At(conA.Origin) };
            pts.AddRange(via.Select(At));
            pts.Add(At(end));
            if (new XYZ(pts[0].X - pts[pts.Count - 1].X, pts[0].Y - pts[pts.Count - 1].Y, 0).GetLength() < U.Mm(10))
                throw new ArgumentException($"Wire {n}: the home run end is at the connector in plan.");
            if (pts.Count == 2 && wiring == WiringType.Arc)
            {
                var d = pts[1] - pts[0]; var side = new XYZ(-d.Y, d.X, 0).Normalize() * (d.GetLength() / 5);
                pts.Insert(1, pts[0] + d / 2 + side);
            }
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try { w = Wire.Create(doc, wt.Id, view.Id, wiring, pts, conA, null); doc.Regenerate(); st.Commit(); break; }
                catch (Exception ex) { st.RollBack(); w = null; why = ex.Message.Trim(); }
            }
        }
        if (w == null) throw new ArgumentException($"Wire {n}: Revit rejects the home run at every plan height tried ({why}). Check that the element shows in view '{view.Name}'.");
        Conductors(c, w, n, hot, neu, gnd);
        return WireRow(doc, w, a.Id.Value, null);
    }

    private static void Conductors(EditContext c, Wire w, int n, int? hot, int? neu, int? gnd)
    {
        var doc = c.Doc;
        if (hot != null) w.HotConductorNum = hot.Value;
        if (neu != null) w.NeutralConductorNum = neu.Value;
        if (gnd != null) w.GroundConductorNum = gnd.Value;
        doc.Regenerate();
        if ((hot != null && w.HotConductorNum != hot) || (neu != null && w.NeutralConductorNum != neu) || (gnd != null && w.GroundConductorNum != gnd))
            c.Warn($"wire {n}: Revit keeps the conductors of the circuit's wire (hot {w.HotConductorNum}, neutral {w.NeutralConductorNum}, ground {w.GroundConductorNum}), not the ones given.");
    }

    internal static int OpenEnds(Wire w)
    {
        try { return w.ConnectorManager.Connectors.Cast<Connector>().Count(x => x.ConnectorType == ConnectorType.End && !x.IsConnected); }
        catch { return 0; }
    }

    internal static string TickMarks(Wire w) => w.get_Parameter(BuiltInParameter.RBS_ELEC_WIRE_TICKMARK_STATE) is Parameter t && t.HasValue ? t.AsValueString() : null;

    private static object WireRow(Document doc, Wire w, long? from, long? to)
    {
        List<long> sys;
        try { sys = w.GetMEPSystems().Select(i => i.Value).ToList(); } catch { sys = new List<long>(); }
        return new { id = w.Id.Value, from, to, type = doc.GetElement(w.GetTypeId())?.Name, wiring = w.WiringType.ToString(), vertices = w.NumberOfVertices,
                     circuits = sys, homeRun = OpenEnds(w) > 0, tickMarks = TickMarks(w),
                     conductors = new { hot = w.HotConductorNum, neutral = w.NeutralConductorNum, ground = w.GroundConductorNum } };
    }

    /// <summary>Edit placed wires: tick marks display, conductor counts, wire type, arc / chamfer.</summary>
    private static object WireSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var wires = Ids(p, "wires", 2000).Select(id => c.Editable(Find.Elem(doc, id)) as Wire ?? throw new ArgumentException($"{id.Value} is not a wire (electrical_wires lists them).")).ToList();
        WireType wt = null;
        if (Str(p, "type") is string tn)
        {
            var types = new FilteredElementCollector(doc).OfClass(typeof(WireType)).Cast<WireType>().ToList();
            wt = types.FirstOrDefault(t => string.Equals(t.Name, tn, StringComparison.OrdinalIgnoreCase) || t.Id.Value.ToString(CultureInfo.InvariantCulture) == tn)
                 ?? throw new ArgumentException($"No wire type '{tn}'. Wire types: {string.Join(", ", types.Select(t => t.Name))}.");
        }
        WiringType? wiring = Has(p, "wiring") ? (Choice(p, "wiring", null, "arc", "chamfer") == "arc" ? WiringType.Arc : WiringType.Chamfer) : (WiringType?)null;
        int? hot = Has(p, "hot") ? IntegerValue(NeedDbl(p, "hot"), "hot") : (int?)null, neu = Has(p, "neutral") ? IntegerValue(NeedDbl(p, "neutral"), "neutral") : (int?)null,
             gnd = Has(p, "ground") ? IntegerValue(NeedDbl(p, "ground"), "ground") : (int?)null;
        foreach (var (k, v) in new[] { ("hot", hot), ("neutral", neu), ("ground", gnd) })
            if (v is int i && (i < 0 || i > 20)) throw new ArgumentException($"'{k}' must be 0..20.");
        string tick = Str(p, "tick_marks");
        if (wt == null && wiring == null && hot == null && neu == null && gnd == null && tick == null)
            throw new ArgumentException("Nothing to set: give tick_marks, hot, neutral, ground, type or wiring.");
        var rows = new List<object>();
        int n = 0;
        foreach (var w in wires)
        {
            n++;
            if (wt != null) w.ChangeTypeId(wt.Id);
            if (wiring != null && w.WiringType != wiring.Value) w.WiringType = wiring.Value;
            if (tick != null) SetTick(doc, w, tick);
            if (hot != null || neu != null || gnd != null) Conductors(c, w, n, hot, neu, gnd);
            rows.Add(WireRow(doc, w, null, null));
        }
        return new { changed = wires.Count, wires = rows };
    }

    /// <summary>The wire's "Tick Marks" value by the label Revit shows (the labels are found by trying the values in a
    /// sub-transaction, so they are Revit's own in the model's language).</summary>
    private static void SetTick(Document doc, Wire w, string label)
    {
        var prm = w.get_Parameter(BuiltInParameter.RBS_ELEC_WIRE_TICKMARK_STATE) ?? throw new ArgumentException($"Wire {w.Id.Value} has no Tick Marks parameter.");
        if (prm.IsReadOnly) throw new ArgumentException($"Tick Marks is read-only on wire {w.Id.Value}.");
        if (prm.StorageType != StorageType.Integer) throw new ArgumentException($"Tick Marks on wire {w.Id.Value} is not a choice Revit's API can set.");
        var labels = new List<(int v, string text)>();
        for (int v = 0; v <= 6; v++)
            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try { if (prm.Set(v)) labels.Add((v, prm.AsValueString())); } catch { /* not a value */ }
                st.RollBack();
            }
        var hit = labels.Where(x => !string.IsNullOrEmpty(x.text)).FirstOrDefault(x => string.Equals(x.text, label, StringComparison.OrdinalIgnoreCase)
                                                                                     || string.Equals(x.text.Replace(" ", "_"), label, StringComparison.OrdinalIgnoreCase));
        if (hit.text == null) throw new ArgumentException($"tick_marks '{label}': Revit's choices here are {string.Join(", ", labels.Select(x => x.text).Where(x => !string.IsNullOrEmpty(x)).Distinct())}.");
        prm.Set(hit.v);
    }

    // ------------------------------------------------------------------ panel schedule slots

    private static object PanelScheduleEdit(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var panel = ElectricalOps.Panel(c, NeedStr(p, "panel"), "panel_schedule_edit");
        var view = new FilteredElementCollector(doc).OfClass(typeof(PanelScheduleView)).Cast<PanelScheduleView>()
                       .FirstOrDefault(v => !v.IsTemplate && v.GetPanel() == panel.Id)
                   ?? throw new ArgumentException($"Panel '{ElectricalRead.Shown(panel, "RBS_ELEC_PANEL_NAME")}' has no panel schedule: make one with panel_schedule_create.");
        c.Editable(view);
        int slots = view.GetTableData().NumberOfSlots;
        (int r, int col) Cell(int slot, string what)
        {
            if (slot < 1 || slot > slots) throw new ArgumentException($"{what}: slot {slot} is outside 1..{slots}.");
            view.GetCellsBySlotNumber(slot, out var rr, out var cc);
            if (rr == null || rr.Count == 0) throw new ArgumentException($"{what}: slot {slot} has no cell in the schedule.");
            return (rr[0], cc[0]);
        }
        var done = new List<object>();
        int i = 0;
        foreach (var a in ObjList(p, "actions", 200))
        {
            i++;
            string act = Choice(a, "do", null, "add_spare", "add_space", "remove_spare", "remove_space", "lock", "unlock", "move", "renumber");
            string what = $"action {i} ({act})";
            if (act == "renumber") { view.RenumberIndexes(); done.Add(new { action = act }); continue; }
            int slot = IntStrict(a, "slot", 0, 1, 1000);
            var (r, col) = Cell(slot, what);
            switch (act)
            {
                case "add_spare":
                case "add_space":
                    if (view.GetCircuitIdByCell(r, col) != ElementId.InvalidElementId || view.IsSpare(r, col) || view.IsSpace(r, col))
                        throw new ArgumentException($"{what}: slot {slot} is not empty.");
                    if (act == "add_spare") view.AddSpare(r, col); else view.AddSpace(r, col);
                    break;
                case "remove_spare":
                    if (!view.IsSpare(r, col)) throw new ArgumentException($"{what}: slot {slot} is not a spare.");
                    view.RemoveSpare(r, col); break;
                case "remove_space":
                    if (!view.IsSpace(r, col)) throw new ArgumentException($"{what}: slot {slot} is not a space.");
                    view.RemoveSpace(r, col); break;
                case "lock": view.SetLockSlot(r, col, true); break;
                case "unlock": view.SetLockSlot(r, col, false); break;
                default:
                    int to = IntStrict(a, "to_slot", 0, 1, 1000);
                    var (tr, tc) = Cell(to, what);
                    if (!view.CanMoveSlotTo(r, col, tr, tc)) throw new ArgumentException($"{what}: Revit does not allow moving slot {slot} to slot {to} (occupied, locked, or the poles do not fit).");
                    view.MoveSlotTo(r, col, tr, tc);
                    break;
            }
            done.Add(new { action = act, slot, to = Has(a, "to_slot") ? IntStrict(a, "to_slot", 0, 1, 1000) : (int?)null });
        }
        return new { panel = ElectricalRead.Shown(panel, "RBS_ELEC_PANEL_NAME"), view = view.Name, slots, actions = done,
                     note = "panel_schedule_data shows the slots after the change." };
    }

    // ------------------------------------------------------------------ load classifications and demand factors

    private static ElectricalDemandFactorDefinition DemandFactor(Document doc, string spec) =>
        new FilteredElementCollector(doc).OfClass(typeof(ElectricalDemandFactorDefinition)).Cast<ElectricalDemandFactorDefinition>()
            .FirstOrDefault(d => string.Equals(d.Name, spec, StringComparison.OrdinalIgnoreCase) || d.Id.Value.ToString(CultureInfo.InvariantCulture) == spec);

    private static object LoadClassificationSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var lc = new FilteredElementCollector(doc).OfClass(typeof(ElectricalLoadClassification)).Cast<ElectricalLoadClassification>()
            .FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
        bool created = lc == null;
        lc = lc == null ? ElectricalLoadClassification.Create(doc, name) : (ElectricalLoadClassification)c.Editable(lc);
        if (Str(p, "abbreviation") is string ab) lc.Abbreviation = ab;
        if (Str(p, "demand_factor") is string df)
            lc.DemandFactorId = (DemandFactor(doc, df) ?? throw new ArgumentException($"No demand factor '{df}' (electrical_settings lists them; demand_factor_set makes one).")).Id;
        return new { id = lc.Id.Value, name = lc.Name, created, abbreviation = lc.Abbreviation, demandFactor = doc.GetElement(lc.DemandFactorId)?.Name };
    }

    private static object DemandFactorSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        string rule = Choice(p, "rule", null, "constant", "quantity", "load", "quantity_portion", "load_portion");
        var df = DemandFactor(doc, name);
        bool created = df == null;
        df = df == null ? ElectricalDemandFactorDefinition.Create(doc, name) : (ElectricalDemandFactorDefinition)c.Editable(df);
        df.RuleType = rule switch
        {
            "constant" => ElectricalDemandFactorRule.Constant, "quantity" => ElectricalDemandFactorRule.QuantityTable,
            "load" => ElectricalDemandFactorRule.LoadTable, "quantity_portion" => ElectricalDemandFactorRule.QuantityTablePerPortion,
            _ => ElectricalDemandFactorRule.LoadTablePerPortion,
        };
        bool byLoad = rule == "load" || rule == "load_portion";
        double Factor(Obj o, string what)
        {
            double f = NeedDbl(o, "factor");
            if (f < 0 || f > 2) throw new ArgumentException($"{what}: 'factor' is a ratio (1 = 100 %), between 0 and 2.");
            return f;
        }
        var values = new List<ElectricalDemandFactorValue>();
        if (rule == "constant")
        {
            var v = new ElectricalDemandFactorValue(0, 1, Factor(p, "constant"));
            v.SetMaxRangeToUnlimited();
            values.Add(v);
        }
        else
        {
            int k = 0;
            foreach (var o in ObjList(p, "values", 50))
            {
                k++;
                double from = NeedDbl(o, "from");
                var v = new ElectricalDemandFactorValue(byLoad ? InVA(from) : from, byLoad ? InVA(from) + 1 : from + 1, Factor(o, $"value {k}"));
                if (Dbl(o, "to") is double to)
                {
                    if (to <= from) throw new ArgumentException($"value {k}: 'to' must be above 'from'.");
                    v.MaxRange = byLoad ? InVA(to) : to;
                }
                else v.SetMaxRangeToUnlimited();
                values.Add(v);
            }
        }
        df.SetValues(values);
        if (Dbl(p, "additional_load") is double add) { df.IncludeAdditionalLoad = true; df.AdditionalLoad = InVA(add); }
        return new { id = df.Id.Value, name = df.Name, created, rule = df.RuleType.ToString(), values = df.GetValuesCount(),
                     rangeUnit = byLoad ? "VA" : rule == "constant" ? null : "count",
                     note = "The factors are the engineer's; load_classification_set assigns the demand factor to a load classification." };
    }

    // ------------------------------------------------------------------ circuit paths

    private static object CircuitPathSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        if (!(c.Editable(Find.Elem(doc, NeedId(p, "circuit"))) is ElectricalSystem s)) throw new ArgumentException("'circuit' is not an electrical circuit (electrical_circuits lists them).");
        string before = ElectricalRead.Shown(s, "RBS_ELEC_CIRCUIT_LENGTH_PARAM");
        string mode = Choice(p, "mode", null, "all_devices", "farthest_device", "custom");
        if (mode == "custom")
        {
            var pts = NeedArr(p, "path", 200).Select(o => U.NeedPt(new Obj { ["pt"] = o }, "pt", 0)).ToList();
            if (!s.IsCircuitPathValid(pts)) throw new ArgumentException("Revit rejects this path: it must start at the panel's connector and pass each load (try farthest_device first and read the path back).");
            s.SetCircuitPath(pts);
        }
        else s.CircuitPathMode = mode == "all_devices" ? ElectricalCircuitPathMode.AllDevices : ElectricalCircuitPathMode.FarthestDevice;
        if (Dbl(p, "offset") is double off) s.PathOffset = U.In(off);
        doc.Regenerate();
        return new { circuit = s.CircuitNumber, panel = s.PanelName, mode = s.CircuitPathMode.ToString(), lengthBefore = before,
                     lengthAfter = ElectricalRead.Shown(s, "RBS_ELEC_CIRCUIT_LENGTH_PARAM"), offset = s.HasPathOffset ? U.Out(s.PathOffset) : (double?)null };
    }

    // ------------------------------------------------------------------ settings

    private static object ElectricalSettingsAdd(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var es = ElectricalSetting.GetElectricalSettings(doc);
        var vAdded = new List<string>(); var dAdded = new List<string>();
        VoltageType Voltage(string spec)
        {
            foreach (VoltageType v in es.VoltageTypes) if (string.Equals(v.Name, spec, StringComparison.OrdinalIgnoreCase)) return v;
            throw new ArgumentException($"No voltage type '{spec}'.");
        }
        if (Has(p, "voltage_types"))
            foreach (var o in ObjList(p, "voltage_types", 50))
            {
                string n = NeedStr(o, "name");
                bool exists = false;
                foreach (VoltageType v in es.VoltageTypes) if (string.Equals(v.Name, n, StringComparison.OrdinalIgnoreCase)) exists = true;
                if (exists) throw new ArgumentException($"Voltage type '{n}' already exists.");
                double volts = NeedDbl(o, "volts");
                double min = Dbl(o, "min") ?? volts, max = Dbl(o, "max") ?? volts;
                if (min > volts || max < volts) throw new ArgumentException($"Voltage type '{n}': min <= volts <= max.");
                es.AddVoltageType(n, volts, min, max);   // VoltageType values are in volts (API docs), not internal units: fixed in 0.54.0
                vAdded.Add(n);
            }
        if (Has(p, "distribution_systems"))
            foreach (var o in ObjList(p, "distribution_systems", 50))
            {
                string n = NeedStr(o, "name");
                foreach (DistributionSysType d in es.DistributionSysTypes)
                    if (string.Equals(d.Name, n, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"Distribution system '{n}' already exists.");
                var phase = Choice(o, "phase", null, "single", "three") == "single" ? ElectricalPhase.SinglePhase : ElectricalPhase.ThreePhase;
                var cfg = Choice(o, "configuration", "undefined", "undefined", "wye", "delta") switch { "wye" => ElectricalPhaseConfiguration.Wye, "delta" => ElectricalPhaseConfiguration.Delta, _ => ElectricalPhaseConfiguration.Undefined };
                int wires = IntStrict(o, "wires", 0, 1, 5);
                var ll = Str(o, "line_to_line") is string a ? Voltage(a) : null;
                var lg = Str(o, "line_to_ground") is string b ? Voltage(b) : null;
                es.AddDistributionSysType(n, phase, cfg, wires, ll, lg);
                dAdded.Add(n);
            }
        if (vAdded.Count + dAdded.Count == 0) throw new ArgumentException("Give voltage_types and / or distribution_systems.");
        return new { voltageTypes = vAdded, distributionSystems = dAdded };
    }
}
