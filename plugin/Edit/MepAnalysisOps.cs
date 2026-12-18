using Autodesk.Revit.DB.Analysis;
using Autodesk.Revit.DB.Mechanical;

namespace RevitMcpBridge;

/// <summary>MEP analytical systems (0.62, gap G14): analytical air systems and water loops, zone equipment with its
/// spaces, systems analysis reports and (Revit 2027) HVAC loads reports. Every choice is the engineer's; the analysis
/// itself is Revit's, run in the background by Revit.</summary>
internal static class MepAnalysisOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["analytical_system_create"] = AnalyticalSystemCreate;
        ops["zone_equipment_create"] = ZoneEquipmentCreate;
        ops["systems_analysis_report"] = SystemsAnalysisReport;
        ops["hvac_loads_report"] = HvacLoadsReport;
    }

    private static T Enum<T>(Obj p, string key) where T : struct
    {
        var names = System.Enum.GetNames(typeof(T));
        string v = NeedStr(p, key).Replace("_", "").Replace(" ", "");
        var hit = names.FirstOrDefault(n => string.Equals(n, v, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"'{key}' must be one of: {string.Join(", ", names)}.");
        return (T)System.Enum.Parse(typeof(T), hit);
    }

    private static ElementId Loop(Document doc, Obj p, string key, params WaterLoopType[] kinds)
    {
        string spec = NeedStr(p, key);
        var all = new FilteredElementCollector(doc).OfClass(typeof(MEPAnalyticalSystem)).Cast<MEPAnalyticalSystem>()
            .Where(s => s.AnalyticalSystemDomain == AnalyticalSystemDomain.WaterLoop).ToList();
        var hit = all.FirstOrDefault(s => s.Id.Value.ToString() == spec.Trim() || string.Equals(s.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"'{key}': no water loop '{spec}'. Loops: {string.Join(", ", all.Select(s => s.Name))} (analytical_system_create makes one).");
        if (kinds.Length > 0 && !kinds.Contains(hit.GetWaterLoopData().WaterLoopType))
            throw new ArgumentException($"'{key}': loop '{hit.Name}' is a {hit.GetWaterLoopData().WaterLoopType} loop; expected {string.Join(" or ", kinds)}.");
        return hit.Id;
    }

    private static object AnalyticalSystemCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string kind = Choice(p, "kind", null, "air", "water");
        string name = NeedStr(p, "name");
        var s = MEPAnalyticalSystem.Create(doc, kind == "air" ? AnalyticalSystemDomain.AirSystem : AnalyticalSystemDomain.WaterLoop, name);
        var set = new List<string>();
        if (kind == "water")
        {
            var w = s.GetWaterLoopData();
            w.WaterLoopType = Enum<WaterLoopType>(p, "loop_type"); set.Add("loop_type");
            if (Has(p, "chiller")) { w.ChillerType = Enum<WaterChillerType>(p, "chiller"); set.Add("chiller"); }
            if (Has(p, "condenser_loop")) { w.CondenserWaterLoopId = Loop(doc, p, "condenser_loop", WaterLoopType.CondenserWater); set.Add("condenser_loop"); }
            foreach (var k in new[] { "fan", "cooling_coil", "heating_coil", "preheat_coil", "heat_exchanger", "chilled_water_loop", "hot_water_loop", "preheat_loop" })
                if (Has(p, k)) throw new ArgumentException($"'{k}' is for an air system (kind: air).");
        }
        else
        {
            if (Has(p, "loop_type") || Has(p, "chiller") || Has(p, "condenser_loop")) throw new ArgumentException("loop_type, chiller and condenser_loop are for a water loop (kind: water).");
            var a = s.GetAirSystemData();
            if (Has(p, "fan")) { a.AirFanType = Enum<AirFanType>(p, "fan"); set.Add("fan"); }
            if (Has(p, "cooling_coil")) { a.CoolingCoilType = Enum<AirCoolingCoilType>(p, "cooling_coil"); set.Add("cooling_coil"); }
            if (Has(p, "heating_coil")) { a.HeatingCoilType = Enum<AirHeatingCoilType>(p, "heating_coil"); set.Add("heating_coil"); }
            if (Has(p, "preheat_coil")) { a.PreheatCoilType = Enum<AirHeatingCoilType>(p, "preheat_coil"); set.Add("preheat_coil"); }
            if (Has(p, "heat_exchanger")) { a.HeatExchangerType = Enum<AirHeatExchangerType>(p, "heat_exchanger"); set.Add("heat_exchanger"); }
            if (Has(p, "chilled_water_loop")) { a.ChilledWaterLoopId = Loop(doc, p, "chilled_water_loop", WaterLoopType.ChilledWater); set.Add("chilled_water_loop"); }
            if (Has(p, "hot_water_loop")) { a.HeatingHotWaterLoopId = Loop(doc, p, "hot_water_loop", WaterLoopType.HotWater); set.Add("hot_water_loop"); }
            if (Has(p, "preheat_loop")) { a.PreheatHotWaterLoopId = Loop(doc, p, "preheat_loop", WaterLoopType.HotWater); set.Add("preheat_loop"); }
        }
        return new { id = s.Id.Value, name = s.Name, kind, set,
            note = s.Name != name ? $"Revit named it '{s.Name}' ('{name}' was taken)." : null };
    }

    private static object ZoneEquipmentCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var z = ZoneEquipment.Create(doc, name);
        var d = z.GetZoneEquipmentData();
        var set = new List<string>();
        if (Has(p, "type")) { d.EquipmentType = Enum<ZoneEquipmentHvacType>(p, "type"); set.Add("type"); }
        if (Has(p, "behavior")) { d.EquipmentBehavior = Enum<ZoneEquipmentBehavior>(p, "behavior"); set.Add("behavior"); }
        if (Has(p, "cooling_coil")) { d.CoolingCoilType = Enum<AirCoolingCoilType>(p, "cooling_coil"); set.Add("cooling_coil"); }
        if (Has(p, "heating_coil")) { d.HeatingCoilType = Enum<AirHeatingCoilType>(p, "heating_coil"); set.Add("heating_coil"); }
        if (Has(p, "air_system"))
        {
            string spec = NeedStr(p, "air_system");
            var air = new FilteredElementCollector(doc).OfClass(typeof(MEPAnalyticalSystem)).Cast<MEPAnalyticalSystem>()
                .Where(s => s.AnalyticalSystemDomain == AnalyticalSystemDomain.AirSystem)
                .FirstOrDefault(s => s.Id.Value.ToString() == spec.Trim() || string.Equals(s.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"'air_system': no analytical air system '{spec}'.");
            d.AirSystemId = air.Id; set.Add("air_system");
        }
        if (Has(p, "chilled_water_loop")) { d.ChilledWaterLoopId = Loop(doc, p, "chilled_water_loop", WaterLoopType.ChilledWater); set.Add("chilled_water_loop"); }
        if (Has(p, "hot_water_loop")) { d.HotWaterLoopId = Loop(doc, p, "hot_water_loop", WaterLoopType.HotWater); set.Add("hot_water_loop"); }
        if (Has(p, "condenser_water_loop")) { d.CondenserWaterLoopId = Loop(doc, p, "condenser_water_loop", WaterLoopType.CondenserWater); set.Add("condenser_water_loop"); }
        if (Has(p, "vrf_loop")) { d.VRFLoopId = Loop(doc, p, "vrf_loop", WaterLoopType.VRF); set.Add("vrf_loop"); }
        var moved = new List<object>();
        if (Has(p, "spaces"))
        {
            foreach (var id in Ids(p, "spaces", 2000))
            {
                var sp = Find.Elem(doc, id);
                if (!(sp is Space)) throw new ArgumentException($"{id.Value} is not a space.");
                var from = ZoneEquipment.GetAssociatedZoneEquipment(doc, id).FirstOrDefault() ?? ElementId.InvalidElementId;
                ZoneEquipment.MoveSpaceToEquipment(doc, new HashSet<ElementId> { id }, from, z.Id);
                moved.Add(new { space = id.Value, from = from == ElementId.InvalidElementId ? null : doc.GetElement(from)?.Name });
            }
        }
        return new { id = z.Id.Value, name = z.Name, set, spaces = moved, complete = d.IsDataCompleted() };
    }

    private static object SystemsAnalysisReport(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var v = ViewSystemsAnalysisReport.Create(doc, name);
        if (Has(p, "style")) v.ReportStyle = Choice(p, "style", null, "detailed", "loads") == "loads" ? SystemsAnalysisReportStyle.Loads : SystemsAnalysisReportStyle.Detailed;
        bool run = Flag(p, "run", false);
        if (run)
        {
            var o = new SystemsAnalysisOptions();
            if (Has(p, "weather_file")) { string w = NeedStr(p, "weather_file"); if (!File.Exists(w)) throw new ArgumentException($"weather_file not found: {w}"); o.WeatherFile = w; }
            if (Has(p, "output_folder")) { string f = PathPolicy.Check(IOPath.GetFullPath(NeedStr(p, "output_folder")), "output_folder"); Directory.CreateDirectory(f); o.OutputFolder = f; }
            if (Has(p, "workflow")) { string f = NeedStr(p, "workflow"); if (!File.Exists(f)) throw new ArgumentException($"workflow not found: {f}"); o.WorkflowFile = f; }
            try { v.RequestSystemsAnalysis(o); }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) { throw new ArgumentException("Revit refused to start the systems analysis: " + ex.Message); }
        }
        else if (Has(p, "weather_file") || Has(p, "output_folder") || Has(p, "workflow")) throw new ArgumentException("weather_file, output_folder and workflow go with run: true.");
        return new { id = v.Id.Value, name = v.Name, style = v.ReportStyle.ToString(), requested = run,
            note = run ? "Revit runs the analysis in the background; mep_analytical_systems shows when it is completed and its content." : null };
    }

#if REVIT2024
    private static object HvacLoadsReport(EditContext c, Obj p) =>
        throw new InvalidOperationException("hvac_loads_report needs Revit 2027 (ViewHVACLoadsReport is new in the 2027 API). systems_analysis_report with style 'loads' works on 2024.");
    // parameters read on Revit 2027 only: name, run
#else
    private static object HvacLoadsReport(EditContext c, Obj p)
    {
        var v = ViewHVACLoadsReport.Create(c.Doc, NeedStr(p, "name")) ?? throw new ArgumentException("Revit did not create the loads report view.");
        bool run = Flag(p, "run", false);
        if (run)
        {
            try { v.RunLoadsAnalysis(); }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) { throw new ArgumentException("Revit refused to run the loads analysis: " + ex.Message); }
        }
        return new { id = v.Id.Value, name = v.Name, requested = run, completed = v.IsAnalysisCompleted() };
    }
#endif
}
