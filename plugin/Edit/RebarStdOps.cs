using Autodesk.Revit.DB.Structure;

namespace RevitMcpBridge;

/// <summary>Roadmap phase 24 (0.47.0, gap G7): the office's rebar standards. Bar types, hook types, cover types and rebar
/// shapes created from the values the engineer gives (BS 8666 / ECP shape codes and diameters are the office's, never
/// chosen here), and cover types set on hosts.</summary>
internal static class RebarStdOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["rebar_standards_create"] = StandardsCreate;
        ops["rebar_cover_set"] = CoverSet;
    }

    private static T Named<T>(Document doc, string name) where T : Element =>
        new FilteredElementCollector(doc).OfClass(typeof(T)).Cast<T>().FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static object StandardsCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string ifExists = Choice(p, "if_exists", "fail", "fail", "skip", "update");
        var hooks = ObjList(p, "hook_types", 100, required: false) ?? new List<Obj>();
        var bars = ObjList(p, "bar_types", 100, required: false) ?? new List<Obj>();
        var covers = ObjList(p, "cover_types", 100, required: false) ?? new List<Obj>();
        var shapes = ObjList(p, "shapes", 100, required: false) ?? new List<Obj>();
        if (hooks.Count + bars.Count + covers.Count + shapes.Count == 0)
            throw new ArgumentException("Give bar_types, hook_types, cover_types and / or shapes.");

        var made = new List<object>();
        // hooks first: bar types can name their hook lengths
        foreach (var h in hooks)
        {
            string name = NeedStr(h, "name");
            double angle = NeedDbl(h, "angle");
            if (angle <= 0 || angle > 180) throw new ArgumentException($"hook '{name}': angle is degrees, more than 0 and at most 180.");
            double mult = NeedDbl(h, "extension_multiplier");
            if (mult < 0) throw new ArgumentException($"hook '{name}': extension_multiplier (of the bar diameter) cannot be negative.");
            var hook = Named<RebarHookType>(doc, name);
            if (hook != null && ifExists == "fail") throw new ArgumentException($"A hook type '{name}' exists. Give if_exists: skip or update.");
            if (hook != null && ifExists == "skip") { made.Add(new { kind = "hook_type", name, id = hook.Id.Value, skipped = true }); continue; }
            if (hook == null) { hook = RebarHookType.Create(doc, U.Rad(angle), mult); hook.Name = name; }
            else { hook.HookAngle = U.Rad(angle); hook.StraightLineMultiplier = mult; }
            if (Str(h, "style") is string st) hook.Style = Choice(h, "style", null, "standard", "stirrup_tie") == "standard" ? RebarStyle.Standard : RebarStyle.StirrupTie;
            made.Add(new { kind = "hook_type", name = hook.Name, id = hook.Id.Value, angle = U.Deg(hook.HookAngle), extensionMultiplier = hook.StraightLineMultiplier });
        }

        foreach (var b in bars)
        {
            string name = NeedStr(b, "name");
            var bar = Named<RebarBarType>(doc, name);
            if (bar != null && ifExists == "fail") throw new ArgumentException($"A bar type '{name}' exists. Give if_exists: skip or update.");
            if (bar != null && ifExists == "skip") { made.Add(new { kind = "bar_type", name, id = bar.Id.Value, skipped = true }); continue; }
            if (bar == null) { bar = RebarBarType.Create(doc); bar.Name = name; }
            double dia = U.Len(b, "diameter", 0);
            if (dia <= 0) throw new ArgumentException($"bar '{name}': diameter is required and must be more than 0.");
            bar.BarNominalDiameter = dia;
            bar.BarModelDiameter = U.Len(b, "model_diameter", dia);
            if (Has(b, "bend_diameter")) bar.StandardBendDiameter = U.Len(b, "bend_diameter", 0);
            if (Has(b, "hook_bend_diameter")) bar.StandardHookBendDiameter = U.Len(b, "hook_bend_diameter", 0);
            if (Has(b, "stirrup_bend_diameter")) bar.StirrupTieBendDiameter = U.Len(b, "stirrup_bend_diameter", 0);
            if (Has(b, "max_bend_radius")) bar.MaximumBendRadius = U.Len(b, "max_bend_radius", 0);
            if (Str(b, "deformation") is string) bar.DeformationType = Choice(b, "deformation", null, "deformed", "plain") == "plain" ? RebarDeformationType.Plain : RebarDeformationType.Deformed;
            if (Dbl(b, "mass_per_m") is double kgm)
            {
#if REVIT2024
                throw new ArgumentException($"bar '{name}': mass_per_m needs Revit 2027 (RebarBarType.BarMassPerUnitLength). Revit 2024 takes the mass from the diameter.");
#else
                bar.BarMassPerUnitLength = kgm * 0.3048;   // kg per metre -> kg per foot (internal)
#endif
            }
            var hookRows = new List<object>();
            if (Has(b, "hook_lengths"))
                foreach (var kv in Sub(b, "hook_lengths"))
                {
                    var hook = Named<RebarHookType>(doc, kv.Key) ?? throw new ArgumentException($"bar '{name}': no hook type '{kv.Key}'.");
                    double len = U.In(Number(kv.Value, $"hook_lengths.{kv.Key}"));
                    bar.SetHookPermission(hook.Id, true);
                    bar.SetAutoCalcHookLengths(hook.Id, false);
                    bar.SetHookLength(hook.Id, len);
                    hookRows.Add(new { hook = hook.Name, length = U.Out(len) });
                }
            made.Add(new { kind = "bar_type", name = bar.Name, id = bar.Id.Value, diameter = U.Out(bar.BarNominalDiameter),
                           bendDiameter = U.Out(bar.StandardBendDiameter), hookBendDiameter = U.Out(bar.StandardHookBendDiameter), hooks = hookRows });
        }

        foreach (var cv in covers)
        {
            string name = NeedStr(cv, "name");
            double cover = U.Len(cv, "cover", -1);
            if (cover <= 0) throw new ArgumentException($"cover type '{name}': cover is required and must be more than 0.");
            var ct = Named<RebarCoverType>(doc, name);
            if (ct != null && ifExists == "fail") throw new ArgumentException($"A cover type '{name}' exists. Give if_exists: skip or update.");
            if (ct != null && ifExists == "skip") { made.Add(new { kind = "cover_type", name, id = ct.Id.Value, skipped = true }); continue; }
            if (ct == null) ct = RebarCoverType.Create(doc, name, cover); else ct.CoverDistance = cover;
            made.Add(new { kind = "cover_type", name = ct.Name, id = ct.Id.Value, cover = U.Out(ct.CoverDistance) });
        }

        foreach (var s in shapes) made.Add(ShapeCreate(doc, s, ifExists));
        return new { created = made.Count, items = made, note = "Values are the office standard's, as given; nothing was chosen or checked against a code." };
    }

    // ------------------------------------------------------------------ shapes

    /// <summary>A planar rebar shape by segments: each segment is driven by a shape parameter (A, B, C ... as the model's
    /// shapes use them) with a default length, and turns left or right by an angle into the next segment.</summary>
    private static object ShapeCreate(Document doc, Obj s, string ifExists)
    {
        string name = NeedStr(s, "name");
        var existing = Named<RebarShape>(doc, name);
        if (existing != null && ifExists != "skip") throw new ArgumentException($"A rebar shape '{name}' exists. Shapes cannot be updated; give another name or if_exists: skip.");
        if (existing != null) return new { kind = "shape", name, id = existing.Id.Value, skipped = true };

        var segs = ObjList(s, "segments", 20);
        if (segs.Count < 1) throw new ArgumentException($"shape '{name}': give at least one segment.");
        // the shape parameters already in the model (A, B, C ... from its shapes or shared parameter file)
        var paramIds = RebarShapeParameters.GetAllRebarShapeParameters(doc);
        var byName = new Dictionary<string, ElementId>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in paramIds)
        {
            string n = doc.GetElement(id)?.Name;
            if (!string.IsNullOrEmpty(n) && !byName.ContainsKey(n)) byName[n] = id;
        }
        var def = new RebarShapeDefinitionBySegments(doc, segs.Count);
        double heading = 0;   // direction of the current segment in the shape plane, radians
        var used = new HashSet<ElementId>();
        for (int i = 0; i < segs.Count; i++)
        {
            var seg = segs[i];
            string pn = NeedStr(seg, "param");
            if (!byName.TryGetValue(pn, out var pid))
                throw new ArgumentException($"shape '{name}': no rebar shape parameter '{pn}' in this model. Available: {string.Join(", ", byName.Keys.OrderBy(k => k).Take(40))}.");
            double len = U.Len(seg, "length", -1);
            if (len <= 0) throw new ArgumentException($"shape '{name}' segment {i + 1}: length (the default value of {pn}) is required.");
            if (!used.Add(pid)) throw new ArgumentException($"shape '{name}': parameter {pn} is used twice.");
            def.AddParameter(pid, len);
            if (i > 0)
            {
                // the bend into this segment, given on the previous segment
                var prev = segs[i - 1];
                double turn = Dbl(prev, "turn") ?? throw new ArgumentException($"shape '{name}' segment {i}: give turn (degrees, + left, - right) into the next segment.");
                double a = Math.Abs(turn);
                if (a < 1 || a > 179) throw new ArgumentException($"shape '{name}' segment {i}: turn must be between 1 and 179 degrees either way.");
                var angle = Math.Abs(a - 90) < 1e-6 ? RebarShapeBendAngle.Right : a < 90 ? RebarShapeBendAngle.Obtuse : RebarShapeBendAngle.Acute;
                def.AddBendDefaultRadius(i, turn > 0 ? RebarShapeVertexTurn.Left : RebarShapeVertexTurn.Right, angle);
                heading += U.Rad(turn);
            }
            def.SetSegmentFixedDirection(i, Math.Round(Math.Cos(heading), 9), Math.Round(Math.Sin(heading), 9));
            def.AddConstraintParallelToSegment(i, pid, false, false);
        }
        if (Has(segs[segs.Count - 1], "turn")) throw new ArgumentException($"shape '{name}': the last segment has no turn after it.");
        if (!def.CheckDefaultParameterValues(0, 0) || !def.Complete)
            throw new ArgumentException($"shape '{name}': Revit cannot solve the shape with these segments, turns and default lengths.");

        var style = Choice(s, "style", "standard", "standard", "stirrup_tie") == "standard" ? RebarStyle.Standard : RebarStyle.StirrupTie;
        int hookStart = IntStrict(s, "hook_angle_start", 0, 0, 180), hookEnd = IntStrict(s, "hook_angle_end", 0, 0, 180);
        RebarShape shape;
#if REVIT2024
        shape = RebarShape.Create(doc, def, null, style, StirrupTieAttachmentType.InteriorFace,
                                  hookStart, RebarHookOrientation.Left, hookEnd, RebarHookOrientation.Left, 0);
#else
        var term = new RebarShapeTerminationsData(doc) { HookAngleAtStart = hookStart, HookAngleAtEnd = hookEnd };
        shape = RebarShape.Create(doc, def, null, style, StirrupTieAttachmentType.InteriorFace, 0, term);
#endif
        shape.Name = name;
        return new { kind = "shape", name = shape.Name, id = shape.Id.Value, segments = segs.Count, style = style.ToString(),
                     parameters = segs.Select(x => Str(x, "param")).ToList() };
    }

    // ------------------------------------------------------------------ cover on hosts

    private static readonly Dictionary<string, BuiltInParameter> Faces = new Dictionary<string, BuiltInParameter>
    {
        ["top"] = BuiltInParameter.CLEAR_COVER_TOP, ["bottom"] = BuiltInParameter.CLEAR_COVER_BOTTOM,
        ["other"] = BuiltInParameter.CLEAR_COVER_OTHER, ["exterior"] = BuiltInParameter.CLEAR_COVER_EXTERIOR,
        ["interior"] = BuiltInParameter.CLEAR_COVER_INTERIOR, ["all"] = BuiltInParameter.CLEAR_COVER,
    };

    private static object CoverSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var hosts = c.Elements(p, "hosts", 5000);
        var wanted = new List<(string face, RebarCoverType type)>();
        foreach (var face in Faces.Keys)
            if (Str(p, face) is string tn)
                wanted.Add((face, Named<RebarCoverType>(doc, tn) ?? throw new ArgumentException($"{face}: no rebar cover type '{tn}'. rebar_standards_create makes one.")));
        if (wanted.Count == 0) throw new ArgumentException("Give a cover type for all, top, bottom, other, exterior and / or interior.");
        int done = 0;
        var refused = new List<object>();
        foreach (var e in hosts)
        {
            c.Editable(e);
            var data = RebarHostData.GetRebarHostData(e);
            if (data == null || !data.IsValidHost()) { refused.Add(new { id = e.Id.Value, reason = "not a valid rebar host" }); continue; }
            var missing = new List<string>();
            foreach (var (face, type) in wanted)
            {
                if (face == "all") { data.SetCommonCoverType(type); continue; }
                var prm = e.get_Parameter(Faces[face]);
                if (prm == null || prm.IsReadOnly) { missing.Add(face); continue; }
                prm.Set(type.Id);
            }
            if (missing.Count > 0) refused.Add(new { id = e.Id.Value, category = e.Category?.Name, reason = "has no cover for " + string.Join(", ", missing) });
            else done++;
        }
        if (done == 0) throw new ArgumentException("No host took the cover: " + string.Join("; ", refused.Take(5).Select(r => r.ToString())));
        return new { hosts = done, refused, covers = wanted.Select(w => new { face = w.face, type = w.type.Name, cover = U.Out(w.type.CoverDistance) }).ToList() };
    }
}
