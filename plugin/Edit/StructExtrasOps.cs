using Autodesk.Revit.DB.Structure;

namespace RevitMcpBridge;

/// <summary>
/// Roadmap phase 24 (0.48.0, gaps G8 to G10): rebar handle constraints, analytical links, link types and openings, load
/// usages and natures, and steel copes. Every target, distance, fixity and name is the engineer's; nothing is chosen here.
/// </summary>
internal static class StructExtrasOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["rebar_constraint_set"] = RebarConstraintSet;
        ops["analytical_link_create"] = LinkCreate;
        ops["analytical_link_type_set"] = LinkTypeSet;
        ops["analytical_opening_create"] = OpeningCreate;
        ops["load_usage_create"] = UsageCreate;
        ops["load_nature_create"] = NatureCreate;
        ops["steel_coping_set"] = CopingSet;
    }

    // ---------------------------------------------------------------- G8 rebar constraints

    internal static Rebar NeedRebar(Document doc, ElementId id) =>
        Find.Elem(doc, id) as Rebar ?? throw new ArgumentException($"{id.Value} is not a rebar (shape-driven or free-form Rebar element).");

    internal static string HandleLabel(RebarConstrainedHandle h)
    {
        string name = null;
        try { name = h.GetHandleName(); } catch { }
        if (!string.IsNullOrWhiteSpace(name)) return name;
        var t = h.GetHandleType();
        return t == RebarHandleType.Edge ? $"Edge {h.GetEdgeNumber()}" : t.ToString();
    }

    internal static RebarConstrainedHandle NeedHandle(RebarConstraintsManager mgr, string given)
    {
        var all = mgr.GetAllHandles();
        var h = all.FirstOrDefault(x => string.Equals(HandleLabel(x), given, StringComparison.OrdinalIgnoreCase))
             ?? all.FirstOrDefault(x => string.Equals(x.GetHandleType().ToString(), given, StringComparison.OrdinalIgnoreCase));
        return h ?? throw new ArgumentException($"No handle '{given}' on this rebar. Handles: {string.Join(", ", all.Select(HandleLabel))} (see rebar_constraints).");
    }

    private static readonly Dictionary<string, RebarConstraintTargetHostFaceType> Faces = new Dictionary<string, RebarConstraintTargetHostFaceType>
    {
        ["top"] = RebarConstraintTargetHostFaceType.Top, ["bottom"] = RebarConstraintTargetHostFaceType.Bottom,
        ["side0"] = RebarConstraintTargetHostFaceType.Side0, ["side1"] = RebarConstraintTargetHostFaceType.Side1,
        ["end0"] = RebarConstraintTargetHostFaceType.End0, ["end1"] = RebarConstraintTargetHostFaceType.End1,
        ["tagged"] = RebarConstraintTargetHostFaceType.FaceWithTagId,
    };

    internal static string TargetKind(RebarConstraint con)
    {
        if (con.IsToOtherRebar()) return "other_rebar";
        if (con.IsToCover()) return "cover";
        if (con.IsFixedDistanceToHostFace()) return "host_face";
        return con.GetConstraintType().ToString();
    }

    internal static Obj Describe(Document doc, RebarConstraint con)
    {
        if (con == null) return null;
        var o = new Obj { ["target"] = TargetKind(con), ["type"] = con.GetConstraintType().ToString() };
        try { o["targetElement"] = con.GetTargetElement()?.Id.Value; } catch { }
        try
        {
            if (con.IsToHostFaceOrCover())
            {
                var f = con.GetRebarConstraintTargetHostFaceType();
                o["face"] = Faces.FirstOrDefault(kv => kv.Value == f).Key ?? f.ToString();
            }
        }
        catch { }
        if (FaceNormal(con) is XYZ n) o["normal"] = new[] { Math.Round(n.X, 3), Math.Round(n.Y, 3), Math.Round(n.Z, 3) };
        try
        {
            if (con.IsToOtherRebar()) o["distance"] = U.Out(con.GetDistanceToTargetRebar());
            else if (con.IsToCover()) o["distance"] = U.Out(con.GetDistanceToTargetCover());
            else if (con.IsFixedDistanceToHostFace()) o["distance"] = U.Out(con.GetDistanceToTargetHostFace());
        }
        catch { }
        return o;
    }

    /// <summary>The outward normal of a host-face or cover constraint's target face, in model coordinates (null when not planar).</summary>
    internal static XYZ FaceNormal(RebarConstraint con)
    {
        try
        {
            if (!con.IsToHostFaceOrCover()) return null;
            var tf = Transform.Identity;
            return con.GetTargetHostFaceAndTransform(0, tf) is PlanarFace pf ? tf.OfVector(pf.FaceNormal).Normalize() : null;
        }
        catch { return null; }
    }

    private static XYZ Direction(object v, string what)
    {
        if (!(v is List<object> l) || l.Count != 3) throw new ArgumentException($"{what} must be a direction [x, y, z].");
        var d = new XYZ(Number(l[0], what), Number(l[1], what), Number(l[2], what));
        if (d.GetLength() < 1e-9) throw new ArgumentException($"{what} must not be [0, 0, 0].");
        return d.Normalize();
    }

    private static object RebarConstraintSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var bar = NeedRebar(doc, NeedId(p, "rebar"));
        c.Editable(bar);
        var mgr = bar.GetRebarConstraintsManager()
            ?? throw new ArgumentException($"Rebar {bar.Id.Value} has no constraints manager (Revit gives one for rebar placed in a host).");
        var handle = NeedHandle(mgr, NeedRef(p, "handle"));
        string label = HandleLabel(handle);

        if (Flag(p, "remove", false))
        {
            if (Has(p, "target") || Has(p, "distance")) throw new ArgumentException("remove: true takes no target or distance.");
            mgr.RemovePreferredConstraintFromHandle(handle);
            return new { rebar = bar.Id.Value, handle = label, removed = true, current = Describe(doc, mgr.GetCurrentConstraintOnHandle(handle)) };
        }

        string target = Choice(p, "target", null, "host_face", "cover", "other_rebar");
        ElementId targetId = Has(p, "target_element") ? NeedId(p, "target_element")
            : target == "other_rebar" ? throw new ArgumentException("target 'other_rebar' needs target_element (the other rebar's id).")
            : bar.GetHostId();
        Find.Elem(doc, targetId);
        var all = (mgr.GetConstraintCandidatesForHandle(handle, targetId) ?? new List<RebarConstraint>()).ToList();
        string Options() => string.Join("; ", all.Select((x, i) => $"{i}: {target_label(x)}"));
        string target_label(RebarConstraint x)
        {
            var d = Describe(doc, x);
            return $"{d["target"]}" + (d.ContainsKey("face") ? $" {d["face"]}" : "") + (d.ContainsKey("normal") ? $" normal [{string.Join(", ", (double[])d["normal"])}]" : "");
        }
        if (Dbl(p, "candidate") is double ci)
        {
            int i = IntegerValue(ci, "'candidate'");
            if (i < 0 || i >= all.Count) throw new ArgumentException($"'candidate' must be 0 to {all.Count - 1}. Candidates of handle '{label}': {Options()}.");
            if (TargetKind(all[i]) != target) throw new ArgumentException($"Candidate {i} is {TargetKind(all[i])}, not {target}. Candidates: {Options()}.");
        }
        var list = all.Select((x, i) => (x, i)).Where(t => TargetKind(t.x) == target).ToList();
        if (Dbl(p, "candidate") is double cj) list = list.Where(t => t.i == (int)cj).ToList();
        if (Has(p, "face"))
        {
            string f = Choice(p, "face", null, Faces.Keys.ToArray());
            list = list.Where(t => { try { return t.x.IsToHostFaceOrCover() && t.x.GetRebarConstraintTargetHostFaceType() == Faces[f]; } catch { return false; } }).ToList();
        }
        if (Has(p, "normal"))
        {
            var want = Direction(p["normal"], "'normal'");
            list = list.Where(t => FaceNormal(t.x) is XYZ n && n.IsAlmostEqualTo(want, 0.01)).ToList();
        }
        if (list.Count == 0)
            throw new ArgumentException($"Handle '{label}' of rebar {bar.Id.Value} has no {target} candidate on element {targetId.Value}" +
                                        (Has(p, "face") || Has(p, "normal") ? " for that face" : "") + $". Candidates: {(all.Count == 0 ? "none" : Options())}.");
        if (list.Count > 1)
            throw new ArgumentException($"{list.Count} {target} candidates match handle '{label}': " +
                                        string.Join("; ", list.Select(t => $"{t.i}: {target_label(t.x)}")) + ". Give 'normal', 'face' or 'candidate' (index).");
        var con = list[0].x;

        if (Dbl(p, "distance") is double d)
        {
            double ft = U.In(d);
            if (target == "other_rebar") con.SetDistanceToTargetRebar(ft);
            else if (target == "cover") con.SetDistanceToTargetCover(ft);
            else con.SetDistanceToTargetHostFace(ft);
        }
#if REVIT2024
        mgr.SetPreferredConstraintForHandle(handle, con);
#else
        mgr.SetPreferredConstraint(con);
#endif
        return new { rebar = bar.Id.Value, handle = label, preferred = Describe(doc, mgr.GetPreferredConstraintOnHandle(handle)),
                     current = Describe(doc, mgr.GetCurrentConstraintOnHandle(handle)) };
    }

    // ---------------------------------------------------------------- G9 analytical links, link types, openings

    internal static List<Hub> Hubs(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(Hub)).Cast<Hub>().ToList();

    internal static XYZ HubPoint(Hub h)
    {
        try { return h.HasOrigin() ? h.GetOrigin() : null; } catch { return null; }
    }

    private static Hub HubOf(Document doc, object v, string what, double tolFt, List<Hub> hubs)
    {
        if (v is List<object>)
        {
            var pt = U.Pt(v, what);
            var best = hubs.Select(h => (h, pt: HubPoint(h))).Where(x => x.pt != null).OrderBy(x => x.pt.DistanceTo(pt)).FirstOrDefault();
            if (best.h == null || best.pt.DistanceTo(pt) > tolFt)
                throw new ArgumentException($"{what}: no analytical node within {U.Out(tolFt)} of {string.Join(", ", U.Xyz(pt))}" +
                                            (best.h == null ? " (the model has no analytical nodes)." : $" (nearest: hub {best.h.Id.Value} at {string.Join(", ", U.Xyz(best.pt))})."));
            return best.h;
        }
        var id = ToId(v, what);
        return doc.GetElement(id) as Hub ?? throw new ArgumentException($"{what}: {id.Value} is not an analytical node (hub). See analytical_links.");
    }

    private static AnalyticalLinkType LinkType(Document doc, string name)
    {
        var types = new FilteredElementCollector(doc).OfClass(typeof(AnalyticalLinkType)).Cast<AnalyticalLinkType>().ToList();
        if (name == null)
        {
            if (types.Count == 1) return types[0];
            throw new ArgumentException($"Give the link 'type'. Analytical link types: {(types.Count == 0 ? "none" : string.Join(", ", types.Select(t => t.Name)))}.");
        }
        return types.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No analytical link type '{name}'. Types: {string.Join(", ", types.Select(t => t.Name))} (analytical_link_type_set makes one).");
    }

    private static object LinkCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        double tol = U.Len(p, "tolerance", U.Mm(5));
        var hubs = Hubs(doc);
        var rows = new List<object>();
        int i = 0;
        foreach (var item in ObjList(p, "links", 500))
        {
            i++;
            if (!item.ContainsKey("start") || !item.ContainsKey("end")) throw new ArgumentException($"link {i}: give 'start' and 'end' (a node id or a point).");
            var a = HubOf(doc, item["start"], $"link {i} start", tol, hubs);
            var b = HubOf(doc, item["end"], $"link {i} end", tol, hubs);
            if (a.Id == b.Id) throw new ArgumentException($"link {i}: start and end are the same node ({a.Id.Value}).");
            foreach (var h in new[] { a, b })
                if (!AnalyticalLink.IsValidHub(doc, h.Id)) throw new ArgumentException($"link {i}: node {h.Id.Value} cannot take an analytical link.");
            var t = LinkType(doc, Str(item, "type") ?? Str(p, "type"));
            var link = AnalyticalLink.Create(doc, t.Id, a.Id, b.Id);
            rows.Add(new { id = link.Id.Value, type = t.Name, startNode = a.Id.Value, endNode = b.Id.Value,
                           start = HubPoint(a) is XYZ s ? U.Xyz(s) : null, end = HubPoint(b) is XYZ e ? U.Xyz(e) : null });
        }
        return new { created = rows.Count, links = rows };
    }

    private static readonly string[] Dofs = { "tx", "ty", "tz", "rx", "ry", "rz" };

    internal static Obj Fixities(AnalyticalLinkType t) => new Obj
    {
        ["tx"] = t.TranslationX.ToString(), ["ty"] = t.TranslationY.ToString(), ["tz"] = t.TranslationZ.ToString(),
        ["rx"] = t.RotationX.ToString(), ["ry"] = t.RotationY.ToString(), ["rz"] = t.RotationZ.ToString(),
    };

    private static object LinkTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        var types = new FilteredElementCollector(doc).OfClass(typeof(AnalyticalLinkType)).Cast<AnalyticalLinkType>().ToList();
        var t = types.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        bool created = false;
        if (t == null)
        {
            string from = Str(p, "duplicate_from");
            var src = from != null ? LinkType(doc, from)
                : types.Count == 1 ? types[0]
                : throw new ArgumentException($"No analytical link type '{name}'. Give duplicate_from (one of: {(types.Count == 0 ? "none" : string.Join(", ", types.Select(x => x.Name)))}) to make it.");
            t = (AnalyticalLinkType)src.Duplicate(name);
            created = true;
        }
        else
        {
            if (Has(p, "duplicate_from")) throw new ArgumentException($"Analytical link type '{name}' already exists; leave out duplicate_from to change it.");
            c.Editable(t);
        }
        AnalyticalFixityState F(string dof)
        {
            string v = Choice(p, dof, null, "fixed", "released");
            return v == "fixed" ? AnalyticalFixityState.Fixed : AnalyticalFixityState.Released;
        }
        if (Has(p, "tx")) t.TranslationX = F("tx");
        if (Has(p, "ty")) t.TranslationY = F("ty");
        if (Has(p, "tz")) t.TranslationZ = F("tz");
        if (Has(p, "rx")) t.RotationX = F("rx");
        if (Has(p, "ry")) t.RotationY = F("ry");
        if (Has(p, "rz")) t.RotationZ = F("rz");
        if (!created && !Dofs.Any(d => Has(p, d))) throw new ArgumentException("Give at least one of tx, ty, tz, rx, ry, rz ('fixed' or 'released').");
        return new { id = t.Id.Value, name = t.Name, created, fixity = Fixities(t) };
    }

    private static object OpeningCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var panel = Find.Elem(doc, NeedId(p, "panel")) as AnalyticalPanel
            ?? throw new ArgumentException($"{Ref(p, "panel")} is not an analytical panel. Use analytical_model.");
        c.Editable(panel);
        var pts = U.PtList(p, "points", 3, 200);
        var loop = new CurveLoop();
        for (int i = 0; i < pts.Count; i++) loop.Append(U.Segment(pts[i], pts[(i + 1) % pts.Count], $"opening edge {i + 1}"));
        if (!AnalyticalOpening.IsCurveLoopValidForAnalyticalOpening(loop, doc, panel.Id))
            throw new ArgumentException($"The opening outline is not valid for panel {panel.Id.Value}: it must be closed, planar, in the panel's plane and inside its outline.");
        var o = AnalyticalOpening.Create(doc, loop, panel.Id);
        return new { id = o.Id.Value, panel = panel.Id.Value, points = pts.Count, panelOpenings = panel.GetAnalyticalOpeningsIds().Count };
    }

    // ---------------------------------------------------------------- G9 load usages and natures

    private static object NamedCreate(EditContext c, List<string> names, bool skip, Type cls, string what, Func<Document, string, Element> make)
    {
        var doc = c.Doc;
        var rows = new List<object>();
        foreach (string name in names)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException($"A {what} name is empty.");
            var have = new FilteredElementCollector(doc).OfClass(cls).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (have != null)
            {
                if (!skip) throw new ArgumentException($"{what} '{name}' already exists. Pass if_exists: 'skip' to accept it.");
                rows.Add(new { id = have.Id.Value, name = have.Name, skipped = true });
                continue;
            }
            var e = make(doc, name);
            rows.Add(new { id = e.Id.Value, name = e.Name, skipped = false });
        }
        return new { items = rows };
    }

    private static object UsageCreate(EditContext c, Obj p)
    {
        return NamedCreate(c, StrList(p, "names", 200), Choice(p, "if_exists", "fail", "fail", "skip") == "skip", typeof(LoadUsage), "Load usage", (d, n) => LoadUsage.Create(d, n));
    }

    private static object NatureCreate(EditContext c, Obj p)
    {
        return NamedCreate(c, StrList(p, "names", 200), Choice(p, "if_exists", "fail", "fail", "skip") == "skip", typeof(LoadNature), "Load nature", (d, n) => LoadNature.Create(d, n));
    }

    // ---------------------------------------------------------------- G10 steel copes

    private static object CopingSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string mode = Choice(p, "mode", "add", "add", "remove", "set");
        var beams = c.Elements(p, "ids", 500);
        var cutters = Ids(p, "cutters", 200, mode != "set")
            .Select(id => Find.Elem(doc, id) as FamilyInstance ?? throw new ArgumentException($"Cutter {id.Value} is not a beam or column (family instance).")).ToList();
        double? dist = Dbl(p, "distance");
        if (dist is double dd && dd < 0) throw new ArgumentException("'distance' must be zero or positive.");
        var rows = new List<object>();
        foreach (var e in beams)
        {
            var fi = e as FamilyInstance ?? throw new ArgumentException($"{e.Id.Value} is not a beam or column (family instance).");
            if (fi.StructuralType != StructuralType.Beam && fi.StructuralType != StructuralType.Column && fi.StructuralType != StructuralType.Brace)
                throw new ArgumentException($"{e.Id.Value} is not structural framing or a structural column (it is {fi.StructuralType}).");
            c.Editable(fi);
            if (mode == "set") fi.SetCopingIds(cutters.Select(x => x.Id).ToList());
            foreach (var cut in mode == "set" ? new List<FamilyInstance>() : cutters)
            {
                if (cut.Id == fi.Id) throw new ArgumentException($"{fi.Id.Value} cannot cope itself.");
                if (mode == "add") fi.AddCoping(cut);
                else
                {
                    if (!fi.GetCopingIds().Contains(cut.Id)) throw new ArgumentException($"{fi.Id.Value} has no cope by {cut.Id.Value}.");
                    fi.RemoveCoping(cut);
                }
            }
            if (dist is double d)
            {
                var prm = fi.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE)
                    ?? throw new ArgumentException($"{fi.Id.Value} has no coping distance parameter (only steel framing can be coped).");
                if (prm.IsReadOnly) throw new ArgumentException($"The coping distance of {fi.Id.Value} is read-only.");
                prm.Set(U.In(d));
            }
            var cd = fi.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE);
            rows.Add(new { id = fi.Id.Value, copedBy = fi.GetCopingIds().Select(x => x.Value).OrderBy(x => x).ToList(),
                           copingDistance = cd != null && cd.HasValue ? (object)U.Out(cd.AsDouble()) : null });
        }
        return new { mode, items = rows };
    }
}
