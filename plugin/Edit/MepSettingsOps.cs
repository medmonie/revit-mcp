using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace RevitMcpBridge;

/// <summary>Routing preferences and MEP size tables (0.61, gaps G11 and G12): the rules of a pipe or duct type, the
/// size lists of pipe segments, ducts, conduit standards and cable trays, new pipe segments and fluids. Every size,
/// part and fluid value is the engineer's; Revit's own checks decide what it accepts.</summary>
internal static class MepSettingsOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["routing_preference_set"] = RoutingPreferenceSet;
        ops["mep_sizes_set"] = MepSizesSet;
        ops["pipe_segment_create"] = PipeSegmentCreate;
        ops["fluid_set"] = FluidSet;
    }

    private static void Apply(string what, Action set)
    {
        try { set(); }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex) { throw new ArgumentException($"{what}: Revit refused it: {ex.Message}"); }
        catch (InvalidOperationException ex) { throw new ArgumentException($"{what}: Revit refused it: {ex.Message}"); }
    }

    // ------------------------------------------------------------------ routing preferences

    private static readonly BuiltInCategory[] PartCats =
    {
        BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_DuctAccessory,
    };

    /// <summary>The part of a rule: a segment by name for the segments group, else a fitting type 'Family : Type'.</summary>
    private static ElementId Part(Document doc, MEPCurveType type, RoutingPreferenceRuleGroupType g, string spec)
    {
        if (g == RoutingPreferenceRuleGroupType.Segments)
        {
            var segs = new FilteredElementCollector(doc).OfClass(typeof(Segment)).Cast<Segment>().ToList();
            if (long.TryParse(spec, out long sid) && segs.FirstOrDefault(s => s.Id.Value == sid) is Segment byId) return byId.Id;
            var hit = segs.Where(s => string.Equals(s.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (hit.Count == 1) return hit[0].Id;
            throw new ArgumentException($"No segment '{spec}'. Segments: {string.Join("; ", segs.Select(s => s.Name).OrderBy(s => s).Take(60))}"
                + " (mep_settings domain 'pipe' lists them; pipe_segment_create makes one).");
        }
        var cands = new List<string>();
        foreach (var cat in PartCats)
        {
            try { return Find.TypeOf(doc, spec, cat, typeof(FamilySymbol)).Id; }
            catch (ArgumentException ex) when (ex.Message.Contains("ambiguous")) { throw; }
            catch (ArgumentException) { }
        }
        var all = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .Where(s => s.Category != null && PartCats.Any(c => s.Category.Id.Value == (long)c)).Select(s => Find.TypeLabel(s)).OrderBy(s => s).ToList();
        throw new ArgumentException($"No pipe / duct fitting or accessory type '{spec}'. Loaded ({all.Count}): {string.Join("; ", all.Take(50))}"
            + (all.Count > 50 ? "; ..." : "") + ". Load the family first (family_load).");
    }

    private static object RoutingPreferenceSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var type = Find.TypeOf(doc, NeedStr(p, "type"), null, typeof(MEPCurveType)) as MEPCurveType;
        if (!(type is PipeType) && !(type is DuctType)) throw new ArgumentException($"'{type.Name}' is not a pipe or duct type (only those have routing preferences).");
        c.Editable(type);
        var rpm = type.RoutingPreferenceManager;
        var changed = new List<string>();

        if (Has(p, "junction"))
        {
            string j = Choice(p, "junction", null, "tee", "tap");
            Apply("junction", () => rpm.PreferredJunctionType = j == "tap" ? PreferredJunctionType.Tap : PreferredJunctionType.Tee);
            changed.Add("junction");
        }

        if (Has(p, "group"))
        {
            string gName = Choice(p, "group", null, MepSettingsRead.Groups.Keys.ToArray());
            var g = MepSettingsRead.Groups[gName];
            bool replace = Flag(p, "replace", false);
            var removeAt = Has(p, "remove") ? Arr(p, "remove", 200).Select(v => IntegerValue(Number(v, "remove"), "remove")).Distinct().OrderByDescending(i => i).ToList() : new List<int>();
            var rules = ObjList(p, "rules", 100, required: false) ?? new List<Obj>();
            if (!replace && removeAt.Count == 0 && rules.Count == 0) throw new ArgumentException("Give 'rules' to add, 'remove' (rule indexes) or replace: true with the new 'rules'.");
            int n = rpm.GetNumberOfRules(g);
            if (replace)
            {
                if (rules.Count == 0) throw new ArgumentException("replace: true needs the new 'rules' (a group must keep at least one).");
                for (int i = n - 1; i >= 0; i--) rpm.RemoveRule(g, i);
            }
            else
                foreach (int i in removeAt)
                {
                    if (i < 0 || i >= n) throw new ArgumentException($"remove: no rule {i} in group '{gName}' ({n} rules, from 0; routing_preferences lists them).");
                    rpm.RemoveRule(g, i);
                }
            int k = 0;
            foreach (var r in rules)
            {
                string spec = NeedStr(r, "part");
                var partId = Part(doc, type, g, spec);
                var rule = new RoutingPreferenceRule(partId, Str(r, "description") ?? "");
                bool hasMin = Has(r, "min_size"), hasMax = Has(r, "max_size");
                string range = Str(r, "range");
                if (range != null && (hasMin || hasMax)) throw new ArgumentException($"rules[{k}]: give 'range' (all | none) or min_size / max_size, not both.");
                if (range != null)
                {
                    if (range != "all" && range != "none") throw new ArgumentException($"rules[{k}].range must be all or none.");
                    rule.AddCriterion(range == "all" ? PrimarySizeCriterion.All() : PrimarySizeCriterion.None());
                }
                else if (hasMin || hasMax)
                {
                    if (!hasMin || !hasMax) throw new ArgumentException($"rules[{k}]: give both min_size and max_size (or range: all).");
                    double lo = U.In(NeedDbl(r, "min_size")), hi = U.In(NeedDbl(r, "max_size"));
                    if (lo < 0 || hi < lo) throw new ArgumentException($"rules[{k}]: min_size must be zero or more and not above max_size.");
                    rule.AddCriterion(new PrimarySizeCriterion(lo, hi));
                }
                else rule.AddCriterion(PrimarySizeCriterion.All());
                if (Has(r, "index"))
                {
                    int at = IntegerValue(NeedDbl(r, "index"), $"rules[{k}].index");
                    int now = rpm.GetNumberOfRules(g);
                    if (at < 0 || at > now) throw new ArgumentException($"rules[{k}].index must be 0..{now}.");
                    Apply($"rules[{k}]", () => rpm.AddRule(g, rule, at));
                }
                else Apply($"rules[{k}]", () => rpm.AddRule(g, rule));
                k++;
            }
            changed.Add(gName);
        }
        else if (Has(p, "rules") || Has(p, "remove") || Has(p, "replace")) throw new ArgumentException("Give the 'group' the rules belong to.");
        if (changed.Count == 0) throw new ArgumentException("Nothing to change: give 'junction' and / or 'group' with 'rules' / 'remove'.");
        return new { type = Find.TypeLabel(type), changed, now = MepSettingsRead.RulesOf(doc, type) };
    }

    // ------------------------------------------------------------------ size tables

    private static MEPSize Size(Obj s, int i, string what)
    {
        double nom = U.In(NeedDbl(s, "nominal"));
        double inner = Has(s, "inner") ? U.In(NeedDbl(s, "inner")) : nom;
        double outer = Has(s, "outer") ? U.In(NeedDbl(s, "outer")) : nom;
        if (nom <= 0 || inner <= 0 || outer < inner) throw new ArgumentException($"{what}[{i}]: sizes must be above zero and outer not below inner.");
        return new MEPSize(nom, inner, outer, Flag(s, "lists", true), Flag(s, "sizing", true));
    }

    private static object MepSizesSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string domain = Choice(p, "domain", null, "pipe", "duct", "conduit", "cable_tray");
        var add = ObjList(p, "add", 200, required: false) ?? new List<Obj>();
        var remove = Has(p, "remove") ? Arr(p, "remove", 200).Select(v => U.In(Number(v, "remove"))).ToList() : new List<double>();
        if (add.Count == 0 && remove.Count == 0) throw new ArgumentException("Give sizes to 'add' and / or nominal sizes to 'remove'.");
        int added = 0, removed = 0;
        string target;
        switch (domain)
        {
            case "pipe":
            {
                string spec = NeedStr(p, "segment");
                var seg = new FilteredElementCollector(doc).OfClass(typeof(PipeSegment)).Cast<PipeSegment>()
                    .FirstOrDefault(s => string.Equals(s.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase) || s.Id.Value.ToString() == spec.Trim())
                    ?? throw new ArgumentException($"No pipe segment '{spec}' (mep_settings domain 'pipe' lists them).");
                c.Editable(seg);
                target = seg.Name;
                foreach (double r in remove)
                {
                    if (!seg.GetSizes().Any(z => Math.Abs(z.NominalDiameter - r) < 1e-6)) throw new ArgumentException($"remove: segment '{seg.Name}' has no size {U.Out(r)}.");
                    Apply("remove", () => seg.RemoveSize(r)); removed++;
                }
                for (int i = 0; i < add.Count; i++) { var z = Size(add[i], i, "add"); Apply($"add[{i}]", () => seg.AddSize(z)); added++; }
                return new { domain, segment = target, added, removed, sizes = seg.GetSizes().OrderBy(z => z.NominalDiameter).Select(MepSettingsRead.SizeRow).ToList() };
            }
            case "duct":
            {
                string shape = Choice(p, "shape", null, "round", "rectangular", "oval");
                var sh = shape == "round" ? DuctShape.Round : shape == "rectangular" ? DuctShape.Rectangular : DuctShape.Oval;
                var dss = DuctSizeSettings.GetDuctSizeSettings(doc);
                c.Editable(dss);
                foreach (double r in remove)
                {
                    if (!dss[sh].Contains(r)) throw new ArgumentException($"remove: no {shape} duct size {U.Out(r)}.");
                    Apply("remove", () => dss.RemoveSize(sh, r)); removed++;
                }
                for (int i = 0; i < add.Count; i++) { var z = Size(add[i], i, "add"); Apply($"add[{i}]", () => dss.AddSize(sh, z)); added++; }
                return new { domain, shape, added, removed, count = dss.GetSizeCount(sh) };
            }
            case "conduit":
            {
                string std = NeedStr(p, "standard");
                var cs = ConduitSizeSettings.GetConduitSizeSettings(doc);
                c.Editable(cs);
                if (!cs.DoesConduitStandardTypeExist(std))
                {
                    string from = Str(p, "based_on") ?? throw new ArgumentException($"No conduit standard '{std}'. To make it, give 'based_on' (an existing standard: "
                        + string.Join(", ", cs.Cast<KeyValuePair<string, ConduitSizes>>().Select(kv => kv.Key)) + ").");
                    if (!cs.DoesConduitStandardTypeExist(from)) throw new ArgumentException($"based_on: no conduit standard '{from}'.");
                    bool ok = false;
                    Apply("standard", () => ok = cs.CreateConduitStandardTypeFromExisingStandardType(doc, std, from));
                    if (!ok) throw new ArgumentException($"Revit did not create conduit standard '{std}'.");
                }
                foreach (double r in remove) { Apply("remove", () => cs.RemoveSize(std, r)); removed++; }
                for (int i = 0; i < add.Count; i++)
                {
                    var s = add[i];
                    var z = Size(s, i, "add");
                    double bend = U.In(NeedDbl(s, "bend_radius"));
                    if (bend <= 0) throw new ArgumentException($"add[{i}].bend_radius must be above zero.");
                    var cz = new ConduitSize(z.NominalDiameter, z.InnerDiameter, z.OuterDiameter, bend, z.UsedInSizeLists, z.UsedInSizing);
                    Apply($"add[{i}]", () => cs.AddSize(std, cz)); added++;
                }
                return new { domain, standard = std, added, removed, count = cs.GetSizeCount(std) };
            }
            default:
            {
                var ct = CableTraySizes.GetCableTraySizes(doc);
                c.Editable(ct);
                foreach (double r in remove)
                {
                    var hit = ct.Cast<MEPSize>().FirstOrDefault(z => Math.Abs(z.NominalDiameter - r) < 1e-6)
                        ?? throw new ArgumentException($"remove: no cable tray size {U.Out(r)}.");
                    Apply("remove", () => ct.RemoveSize(hit)); removed++;
                }
                for (int i = 0; i < add.Count; i++) { var z = Size(add[i], i, "add"); Apply($"add[{i}]", () => ct.AddSize(z)); added++; }
                return new { domain, added, removed, count = ct.GetSizeCount() };
            }
        }
    }

    // ------------------------------------------------------------------ pipe segments and fluids

    private static object PipeSegmentCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var mat = Materials.Named(doc, NeedStr(p, "material"), "material");
        string schedName = NeedStr(p, "schedule");
        var schedId = PipeScheduleType.GetPipeScheduleId(doc, schedName);
        bool newSchedule = false;
        if (schedId == null || schedId == ElementId.InvalidElementId)
        {
            if (!Flag(p, "create_schedule", false))
                throw new ArgumentException($"No pipe schedule type '{schedName}'. Existing: "
                    + string.Join(", ", new FilteredElementCollector(doc).OfClass(typeof(PipeScheduleType)).Select(s => s.Name).OrderBy(s => s))
                    + ". Give create_schedule: true to make it.");
            schedId = PipeScheduleType.Create(doc, schedName).Id;
            newSchedule = true;
        }
        var sizes = new List<MEPSize>();
        if (Has(p, "copy_sizes_from"))
        {
            string from = NeedStr(p, "copy_sizes_from");
            var src = new FilteredElementCollector(doc).OfClass(typeof(PipeSegment)).Cast<PipeSegment>()
                .FirstOrDefault(s => string.Equals(s.Name, from.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"copy_sizes_from: no pipe segment '{from}'.");
            sizes.AddRange(src.GetSizes().Select(z => new MEPSize(z.NominalDiameter, z.InnerDiameter, z.OuterDiameter, z.UsedInSizeLists, z.UsedInSizing)));
        }
        var list = ObjList(p, "sizes", 200, required: false) ?? new List<Obj>();
        for (int i = 0; i < list.Count; i++)
        {
            var z = Size(list[i], i, "sizes");
            sizes.RemoveAll(s => Math.Abs(s.NominalDiameter - z.NominalDiameter) < 1e-6);
            sizes.Add(z);
        }
        if (sizes.Count == 0) throw new ArgumentException("Give the segment's 'sizes' and / or 'copy_sizes_from' (Revit needs at least one size).");
        if (new FilteredElementCollector(doc).OfClass(typeof(PipeSegment)).Cast<PipeSegment>()
            .Any(s => s.MaterialId == mat.Id && s.ScheduleTypeId == schedId))
            throw new ArgumentException($"A pipe segment of material '{mat.Name}' and schedule '{schedName}' exists already: add sizes with mep_sizes_set.");
        PipeSegment seg = null;
        Apply("pipe_segment_create", () => seg = PipeSegment.Create(doc, mat.Id, schedId, sizes));
        if (Has(p, "roughness"))
        {
            double r = U.In(NeedDbl(p, "roughness"));
            if (r < 0) throw new ArgumentException("'roughness' must be zero or more.");
            Apply("roughness", () => seg.Roughness = r);
        }
        if (Has(p, "description")) seg.Description = NeedStr(p, "description");
        return new { id = seg.Id.Value, name = seg.Name, material = mat.Name, schedule = schedName, newSchedule,
            roughness = U.Out(seg.Roughness), sizes = seg.SizeCount };
    }

    private static object FluidSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var fluid = FluidType.GetFluidType(doc, name);
        bool created = false;
        if (fluid == null)
        {
            if (Has(p, "based_on"))
            {
                string b = NeedStr(p, "based_on");
                var basis = FluidType.GetFluidType(doc, b) ?? throw new ArgumentException($"based_on: no fluid '{b}'.");
                fluid = FluidType.Create(doc, name, basis);
            }
            else fluid = FluidType.Create(doc, name);
            created = true;
        }
        else c.Editable(fluid);
        if (Flag(p, "clear", false)) fluid.ClearAllTemperatures();
        int removed = 0, set = 0;
        if (Has(p, "remove"))
            foreach (var v in Arr(p, "remove", 200))
            {
                double t = UnitUtils.ConvertToInternalUnits(Number(v, "remove"), UnitTypeId.Celsius);
                if (fluid.GetTemperature(t) == null) throw new ArgumentException($"remove: fluid '{name}' has no entry at {Number(v, "remove")} °C.");
                Apply("remove", () => fluid.RemoveTemperature(t)); removed++;
            }
        var temps = ObjList(p, "temperatures", 200, required: false) ?? new List<Obj>();
        for (int i = 0; i < temps.Count; i++)
        {
            var r = temps[i];
            double t = UnitUtils.ConvertToInternalUnits(NeedDbl(r, "temperature"), UnitTypeId.Celsius);
            double dens = NeedDbl(r, "density"), visc = NeedDbl(r, "viscosity");
            if (dens <= 0 || visc <= 0) throw new ArgumentException($"temperatures[{i}]: density and viscosity must be above zero.");
            var ft = new FluidTemperature(t, UnitUtils.ConvertToInternalUnits(visc, UnitTypeId.PascalSeconds),
                UnitUtils.ConvertToInternalUnits(dens, UnitTypeId.KilogramsPerCubicMeter));
            if (fluid.GetTemperature(t) != null) fluid.RemoveTemperature(t);
            Apply($"temperatures[{i}]", () => fluid.AddTemperature(ft)); set++;
        }
        if (created && set == 0 && !Has(p, "based_on")) throw new ArgumentException("A new fluid needs 'temperatures' (or 'based_on' to copy another fluid's).");
        if (!created && set == 0 && removed == 0 && !Flag(p, "clear", false)) throw new ArgumentException("Nothing to change: give 'temperatures', 'remove' or clear: true.");
        var now = new List<object>();
        foreach (FluidTemperature ft in fluid)
            now.Add(new { temperature = MepSettingsRead.TempOut(ft.Temperature), density = MepSettingsRead.DensOut(ft.Density), viscosity = MepSettingsRead.ViscOut(ft.Viscosity) });
        return new { id = fluid.Id.Value, name = fluid.Name, created, set, removed, temperatures = now };
    }
}
