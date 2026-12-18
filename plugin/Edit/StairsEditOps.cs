using Autodesk.Revit.DB.Architecture;

namespace RevitMcpBridge;

/// <summary>Stairs editing (0.59): a placed stairs (risers, tread depth, type, offsets, run widths, begins / ends with a
/// riser, landing heights) in Revit's stairs edit scope, and the stairs, run and landing types (riser and tread limits,
/// calculation rules, tread / riser / nosing, thicknesses, profiles, materials, monolithic depths). Every value is the
/// architect's, as given; Revit's own checks decide what it accepts, and its refusal is returned as it says it.</summary>
internal static class StairsEditOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["stairs_set"] = StairsSet;
        ops["stairs_type_set"] = StairsTypeSet;
        ops["stairs_run_type_set"] = RunTypeSet;
        ops["stairs_landing_type_set"] = LandingTypeSet;
    }

    /// <summary>Runs one setter; Revit's refusal comes back naming the value it refused.</summary>
    private static void Apply(string what, Action set)
    {
        try { set(); }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex) { throw new ArgumentException($"{what}: Revit refused it: {ex.Message}"); }
        catch (InvalidOperationException ex) { throw new ArgumentException($"{what}: Revit refused it: {ex.Message}"); }
    }

    private static Parameter NeedParam(Element e, BuiltInParameter bip, string what)
    {
        var prm = e.get_Parameter(bip);
        if (prm == null) throw new ArgumentException($"'{what}': this {e.GetType().Name} has no such parameter in Revit.");
        if (prm.IsReadOnly) throw new ArgumentException($"'{what}' is read-only on {e.Name}.");
        return prm;
    }

    private static void SetMaterial(Document doc, Element e, Obj p, string key, BuiltInParameter bip, List<string> changed)
    {
        if (!Has(p, key)) return;
        var prm = NeedParam(e, bip, key);
        string name = NeedStr(p, key);
        var id = name.Equals("by category", StringComparison.OrdinalIgnoreCase) || name.Equals("<by category>", StringComparison.OrdinalIgnoreCase)
            ? ElementId.InvalidElementId : Materials.Named(doc, name, key).Id;
        Apply(key, () => prm.Set(id));
        changed.Add(key);
    }

    private static ElementId Profile(Document doc, Obj p, string key)
    {
        string spec = NeedStr(p, key);
        if (spec.Equals("none", StringComparison.OrdinalIgnoreCase)) return ElementId.InvalidElementId;
        return Find.TypeOf(doc, spec, BuiltInCategory.OST_ProfileFamilies).Id;
    }

    private static double Positive(Obj p, string key, bool zeroOk = false)
    {
        double v = U.Len(p, key, 0);
        if (v < 0 || (!zeroOk && v == 0)) throw new ArgumentException($"'{key}' must be {(zeroOk ? "zero or more" : "above zero")}.");
        return v;
    }

    // ------------------------------------------------------------------ a placed stairs

    /// <summary>
    /// Edits a component stairs in Revit's stairs edit scope after the commit: risers, tread_depth, type, base_offset,
    /// top_offset, runs [{id, width, begins_with_riser, ends_with_riser}] and landings [{id, base_elevation}]. All or nothing:
    /// a value Revit refuses rolls the stairs back and names the value. Returns Revit's own numbers after the edit.
    /// </summary>
    private static object StairsSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var s = (Stairs)c.Editable(StairsRailOps.StairsOf(doc, p));
        if (!Stairs.IsByComponent(doc, s.Id)) throw new ArgumentException($"Stairs {s.Id.Value} is sketched (not by component): Revit edits only component stairs this way.");
        var plan = new List<string>();
        int? risers = null;
        if (Has(p, "risers"))
        {
            risers = IntegerValue(NeedDbl(p, "risers"), "risers");
            if (risers < 2 || risers > 200) throw new ArgumentException("'risers' must be 2..200.");
            plan.Add($"risers {risers}");
        }
        double? tread = Has(p, "tread_depth") ? Positive(p, "tread_depth") : (double?)null;
        if (tread != null) plan.Add("tread_depth " + U.Out(tread.Value));
        var stairsType = Has(p, "type") ? ArchBuildOps.TypeOrFirst<StairsType>(doc, p, "type", "stairs") : null;
        if (stairsType != null) plan.Add("type " + Find.TypeLabel(stairsType));
        double? baseOff = Has(p, "base_offset") ? U.Len(p, "base_offset", 0) : (double?)null;
        double? topOff = Has(p, "top_offset") ? U.Len(p, "top_offset", 0) : (double?)null;
        if (baseOff != null) plan.Add("base_offset " + U.Out(baseOff.Value));
        if (topOff != null) plan.Add("top_offset " + U.Out(topOff.Value));

        var runIds = new HashSet<ElementId>(s.GetStairsRuns());
        var runEdits = new List<(StairsRun run, double? width, bool? begins, bool? ends)>();
        foreach (var r in ObjList(p, "runs", 50, false))
        {
            var id = NeedId(r, "id");
            if (!runIds.Contains(id)) throw new ArgumentException($"Run {id.Value} is not a run of stairs {s.Id.Value} (stairs_detail lists its runs).");
            var run = (StairsRun)doc.GetElement(id);
            double? w = Has(r, "width") ? Positive(r, "width") : (double?)null;
            if (w != null && run.StairsRunStyle == StairsRunStyle.Sketched)
                throw new ArgumentException($"Run {id.Value} is sketched: Revit sets width only on straight, winder and spiral runs.");
            var e = (run, w, Bool(r, "begins_with_riser"), Bool(r, "ends_with_riser"));
            if (e.Item2 == null && e.Item3 == null && e.Item4 == null) throw new ArgumentException($"Run {id.Value}: give width, begins_with_riser or ends_with_riser.");
            runEdits.Add(e);
            plan.Add($"run {id.Value}" + (w != null ? " width " + U.Out(w.Value) : "") + (e.Item3 != null ? " begins_with_riser " + e.Item3 : "") + (e.Item4 != null ? " ends_with_riser " + e.Item4 : ""));
        }
        var landingIds = new HashSet<ElementId>(s.GetStairsLandings());
        var landingEdits = new List<(StairsLanding landing, double z)>();
        foreach (var l in ObjList(p, "landings", 50, false))
        {
            var id = NeedId(l, "id");
            if (!landingIds.Contains(id)) throw new ArgumentException($"Landing {id.Value} is not a landing of stairs {s.Id.Value} (stairs_detail lists its landings).");
            double z = U.In(NeedDbl(l, "base_elevation"));
            landingEdits.Add(((StairsLanding)doc.GetElement(id), z));
            plan.Add($"landing {id.Value} base_elevation {U.Out(z)}");
        }
        if (plan.Count == 0) throw new ArgumentException("Nothing to set: give risers, tread_depth, type, base_offset, top_offset, runs or landings.");

        var result = new Obj
        {
            ["stairs"] = s.Id.Value, ["changes"] = plan, ["before"] = StairsDetailRead.StairsRow(doc, s),
            ["status"] = c.DryRun ? "dry run: the stairs would be edited after the commit (Revit's stairs edit scope)" : "queued: edited after the commit",
        };
        if (landingEdits.Count > 0) result["note"] = "Revit keeps a landing at a whole number of risers: 'after' shows the height it took.";
        if (c.DryRun) return result;
        var stairsId = s.Id;
        c.Defer(() =>
        {
            var fc = new FailureCollector();
            using (var scope = new StairsEditScope(doc, "MCP: stairs_set"))
            {
                scope.Start(stairsId);
                using (var t = new Transaction(doc, "MCP: stairs_set"))
                {
                    t.Start();
                    var st = (Stairs)doc.GetElement(stairsId);
                    if (stairsType != null) Apply("type", () => st.ChangeTypeId(stairsType.Id));
                    if (baseOff != null) Apply("base_offset", () => NeedParam(st, BuiltInParameter.STAIRS_BASE_OFFSET, "base_offset").Set(baseOff.Value));
                    if (topOff != null) Apply("top_offset", () => NeedParam(st, BuiltInParameter.STAIRS_TOP_OFFSET, "top_offset").Set(topOff.Value));
                    if (risers != null) Apply("risers", () => st.DesiredRisersNumber = risers.Value);
                    if (tread != null) Apply("tread_depth", () => st.ActualTreadDepth = tread.Value);
                    foreach (var (run, w, begins, ends) in runEdits)
                    {
                        string at = $"run {run.Id.Value}";
                        if (w != null) Apply(at + " width", () => run.ActualRunWidth = w.Value);
                        if (begins != null) Apply(at + " begins_with_riser", () => run.BeginsWithRiser = begins.Value);
                        if (ends != null) Apply(at + " ends_with_riser", () => run.EndsWithRiser = ends.Value);
                    }
                    foreach (var (landing, z) in landingEdits)
                        Apply($"landing {landing.Id.Value} base_elevation", () => landing.BaseElevation = z);
                    t.Commit();
                }
                scope.Commit(fc);
            }
            var after = doc.GetElement(stairsId) as Stairs ?? throw new InvalidOperationException("Revit did not keep the stairs: " + string.Join("; ", fc.Errors));
            result["after"] = StairsDetailRead.StairsRow(doc, after);
            result["revitWarnings"] = fc.Warnings;
            result["status"] = "edited";
        });
        return result;
    }

    // ------------------------------------------------------------------ types

    /// <summary>A stairs type: max_riser_height, min_tread_depth, min_run_width, run_type, landing_type,
    /// end_connection and calculation_rules {enabled, target, min, max, riser_multiplier, tread_multiplier}.</summary>
    private static object StairsTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = (StairsType)c.Editable(ArchBuildOps.TypeOrFirst<StairsType>(doc, new Obj { ["type"] = NeedRef(p, "type") }, "type", "stairs"));
        if (Str(p, "duplicate_as") is string nn) t = (StairsType)t.Duplicate(nn);
        var changed = new List<string>();
        void L(string k, Action<double> set) { if (Has(p, k)) { double v = Positive(p, k); Apply(k, () => set(v)); changed.Add(k); } }
        L("max_riser_height", v => t.MaxRiserHeight = v);
        L("min_tread_depth", v => t.MinTreadDepth = v);
        L("min_run_width", v => t.MinRunWidth = v);
        if (Has(p, "run_type"))
        {
            var rt = ArchBuildOps.TypeOrFirst<StairsRunType>(doc, p, "run_type", "stairs run");
            Apply("run_type", () => t.RunType = rt.Id); changed.Add("run_type");
        }
        if (Has(p, "landing_type"))
        {
            var lt = ArchBuildOps.TypeOrFirst<StairsLandingType>(doc, p, "landing_type", "stairs landing");
            Apply("landing_type", () => t.LandingType = lt.Id); changed.Add("landing_type");
        }
        if (Has(p, "end_connection"))
        {
            var e = Choice(p, "end_connection", null, "notch", "straight_cut") == "notch" ? StairsEndConnectionType.Notch : StairsEndConnectionType.StraightCut;
            Apply("end_connection", () => t.EndConnectionType = e); changed.Add("end_connection");
        }
        if (Sub(p, "calculation_rules") is Obj cr)
        {
            void R(string k, BuiltInParameter bip, bool length)
            {
                if (!Has(cr, k)) return;
                var prm = NeedParam(t, bip, "calculation_rules." + k);
                double v = NeedDbl(cr, k);
                Apply("calculation_rules." + k, () =>
                {
                    if (prm.StorageType == StorageType.Integer) prm.Set(IntegerValue(v, "calculation_rules." + k));
                    else prm.Set(length ? U.In(v) : v);
                });
                changed.Add("calculation_rules." + k);
            }
            if (Bool(cr, "enabled") is bool en)
            {
                // Revit 2024 / 2027 stairs types carry the on / off flag of the stair calculator as "Calculation Rules" (yes / no);
                // the separate checking flag is not on the type there
                var flag = t.get_Parameter(BuiltInParameter.STAIRS_ENABLE_CALCULATION_RULE_CHECKING);
                if (flag == null && t.get_Parameter(BuiltInParameter.STAIRSTYPE_CALCULATION_RULES) is Parameter rules && rules.StorageType == StorageType.Integer) flag = rules;
                var prm = flag == null ? NeedParam(t, BuiltInParameter.STAIRS_ENABLE_CALCULATION_RULE_CHECKING, "calculation_rules.enabled")
                                       : (flag.IsReadOnly ? throw new ArgumentException("'calculation_rules.enabled' is read-only on " + t.Name + ".") : flag);
                Apply("calculation_rules.enabled", () => prm.Set(en ? 1 : 0)); changed.Add("calculation_rules.enabled");
            }
            R("target", BuiltInParameter.STAIRSTYPE_CALC_RULE_TARGET_RESULT, true);
            R("min", BuiltInParameter.STAIRSTYPE_CALC_RULE_MIN_RESULT, true);
            R("max", BuiltInParameter.STAIRSTYPE_CALC_RULE_MAX_RESULT, true);
            R("riser_multiplier", BuiltInParameter.STAIRSTYPE_CALC_RULE_RISER_MULTIPLIER, false);
            R("tread_multiplier", BuiltInParameter.STAIRSTYPE_CALC_RULE_TREAD_MULTIPLIER, false);
        }
        if (changed.Count == 0 && !Has(p, "duplicate_as")) throw new ArgumentException("Nothing to set.");
        return new { changed, type = StairsDetailRead.StairsTypeRow(doc, t) };
    }

    /// <summary>A stairs run type: treads, risers, thicknesses, slanted, nosing (length, profile, position), tread / riser
    /// profiles, riser-to-tread connection, tread / riser materials and, on monolithic run types, material, depths and
    /// underside.</summary>
    private static object RunTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = (StairsRunType)c.Editable(ArchBuildOps.TypeOrFirst<StairsRunType>(doc, new Obj { ["type"] = NeedRef(p, "type") }, "type", "stairs run"));
        if (Str(p, "duplicate_as") is string nn) t = (StairsRunType)t.Duplicate(nn);
        var changed = new List<string>();
        void B(string k, Action<bool> set) { if (Bool(p, k) is bool v) { Apply(k, () => set(v)); changed.Add(k); } }
        void L(string k, Action<double> set, bool zeroOk) { if (Has(p, k)) { double v = Positive(p, k, zeroOk); Apply(k, () => set(v)); changed.Add(k); } }
        void P(string k, Action<ElementId> set) { if (Has(p, k)) { var id = Profile(doc, p, k); Apply(k, () => set(id)); changed.Add(k); } }
        B("has_treads", v => t.HasTreads = v);
        B("has_risers", v => t.HasRisers = v);
        L("tread_thickness", v => t.TreadThickness = v, false);
        L("riser_thickness", v => t.RiserThickness = v, false);
        B("slanted", v => t.IsSlanted = v);
        L("nosing_length", v => t.NosingLength = v, true);
        P("nosing_profile", id => t.NosingProfile = id);
        P("tread_profile", id => t.TreadProfile = id);
        P("riser_profile", id => t.RiserProfile = id);
        if (Has(p, "nosing_position"))
        {
            var np = Choice(p, "nosing_position", null, "front", "front_and_left", "front_and_right", "front_left_and_right") switch
            {
                "front_and_left" => TreadNosingPosition.FrontAndLeft,
                "front_and_right" => TreadNosingPosition.FrontAndRight,
                "front_left_and_right" => TreadNosingPosition.FrontLeftAndRight,
                _ => TreadNosingPosition.FrontOnly,
            };
            Apply("nosing_position", () => t.TreadNosingPosition = np); changed.Add("nosing_position");
        }
        if (Has(p, "riser_to_tread"))
        {
            var rc = Choice(p, "riser_to_tread", null, "join_all", "tread_under_riser", "riser_behind_tread") switch
            {
                "tread_under_riser" => RiserToTreadConnectionOption.TreadUnderRiser,
                "riser_behind_tread" => RiserToTreadConnectionOption.RiserBehindTread,
                _ => RiserToTreadConnectionOption.JoinAll,
            };
            Apply("riser_to_tread", () => t.RiserToTreadConnect = rc); changed.Add("riser_to_tread");
        }
        SetMaterial(doc, t, p, "tread_material", BuiltInParameter.STAIRS_TRISERTYPE_TREAD_MATERIAL, changed);
        SetMaterial(doc, t, p, "riser_material", BuiltInParameter.STAIRS_TRISERTYPE_RISER_MATERIAL, changed);
        bool monoKeys = new[] { "run_material", "structural_depth", "underside" }.Any(k => Has(p, k));
        if (monoKeys && !t.IsMonolithic)
            throw new ArgumentException($"Run type '{t.Name}' is not monolithic: run_material, structural_depth and underside belong to monolithic (cast-in-place / precast) run types.");
        if (Has(p, "run_material"))
        {
            var m = Materials.Named(doc, NeedStr(p, "run_material"), "run_material");
            Apply("run_material", () => t.MaterialId = m.Id); changed.Add("run_material");
        }
        L("structural_depth", v => t.StructuralDepth = v, false);
        if (Has(p, "underside"))
        {
            var u = Choice(p, "underside", null, "smooth", "stepped") == "stepped" ? StairsUndersideSurfaceStyle.Stepped : StairsUndersideSurfaceStyle.Smooth;
            Apply("underside", () => t.UndersideSurfaceStyle = u); changed.Add("underside");
        }
        if (changed.Count == 0 && !Has(p, "duplicate_as")) throw new ArgumentException("Nothing to set.");
        return new { changed, type = StairsDetailRead.RunTypeRow(doc, t) };
    }

    /// <summary>A stairs landing type: thickness, material (monolithic material) and same_as_run (tread / riser as the run).</summary>
    private static object LandingTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = (StairsLandingType)c.Editable(ArchBuildOps.TypeOrFirst<StairsLandingType>(doc, new Obj { ["type"] = NeedRef(p, "type") }, "type", "stairs landing"));
        if (Str(p, "duplicate_as") is string nn) t = (StairsLandingType)t.Duplicate(nn);
        var changed = new List<string>();
        if (Has(p, "thickness")) { double v = Positive(p, "thickness"); Apply("thickness", () => t.Thickness = v); changed.Add("thickness"); }
        SetMaterial(doc, t, p, "material", BuiltInParameter.STAIRS_LANDINGTYPE_LANDING_MATERIAL, changed);
        if (Bool(p, "same_as_run") is bool same)
        {
            var prm = NeedParam(t, BuiltInParameter.STAIRS_LANDINGTYPE_USE_SAME_TRISER_AS_RUN, "same_as_run");
            Apply("same_as_run", () => prm.Set(same ? 1 : 0)); changed.Add("same_as_run");
        }
        if (changed.Count == 0 && !Has(p, "duplicate_as")) throw new ArgumentException("Nothing to set.");
        return new { changed, type = StairsDetailRead.LandingTypeRow(doc, t) };
    }
}
