namespace RevitMcpBridge;

/// <summary>Phase 25 (gaps G21, G22): curtain panels and mullions by id (panel type, mullion type, join / break, lock),
/// wall type layer wrapping at inserts and ends, per-layer wrapping and (Revit 2027) layer priorities, and face-based
/// walls on mass or generic model faces. Every type and value is the architect's, as given.</summary>
internal static class CurtainWallOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["curtain_panel_set"] = CurtainPanelSet;
        ops["mullion_set"] = MullionSet;
        ops["wall_layers_set"] = WallLayersSet;
        ops["face_wall_create"] = FaceWallCreate;
    }

    internal static CurtainGrid GridOf(Element host) => host switch
    {
        Wall w when w.CurtainGrid != null => w.CurtainGrid,
        CurtainSystem cs when cs.CurtainGrids != null && cs.CurtainGrids.Size > 0 => cs.CurtainGrids.Cast<CurtainGrid>().First(),
        _ => throw new ArgumentException($"Element {host.Id.Value} is not a curtain wall or curtain system."),
    };

    private static List<CurtainGrid> GridsOf(Element host)
    {
        if (host is CurtainSystem cs) { var l = new List<CurtainGrid>(); foreach (CurtainGrid g in cs.CurtainGrids) l.Add(g); return l; }
        return new List<CurtainGrid> { GridOf(host) };
    }

    private static Element HostOf(Document doc, FamilyInstance fi)
    {
        var h = fi.Host ?? throw new ArgumentException($"Element {fi.Id.Value} has no curtain host.");
        return h;
    }

    /// <summary>Change the type of curtain panels (by id, or every panel of a curtain wall / system): a curtain panel type,
    /// or a wall type (a panel made a wall), or an empty system panel.</summary>
    private static object CurtainPanelSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string spec = NeedRef(p, "type");
        ElementType type = Find.TypeOf(doc, spec, null);
        if (type is not PanelType && type is not WallType && type is not FamilySymbol)
            throw new ArgumentException($"'{spec}' is not a curtain panel, door / window panel or wall type.");
        var panels = new List<Element>();
        if (Has(p, "panels")) panels.AddRange(c.Elements(p, "panels", 5000));
        if (Has(p, "host"))
        {
            var host = Find.Elem(doc, NeedId(p, "host"));
            foreach (var g in GridsOf(host)) foreach (var id in g.GetPanelIds()) panels.Add(c.Editable(doc.GetElement(id)));
        }
        if (panels.Count == 0) throw new ArgumentException("Give panels (ids) or host (a curtain wall or system: all its panels).");
        var rows = new List<object>();
        var skipped = new List<object>();
        foreach (var el in panels.GroupBy(e => e.Id.Value).Select(g => g.First()))
        {
            if (el is not FamilyInstance fi || (el is not Panel && el.Category?.BuiltInCategory != BuiltInCategory.OST_CurtainWallPanels && !(el is Wall)))
                throw new ArgumentException($"Element {el.Id.Value} is not a curtain panel.");
            var host = HostOf(doc, fi);
            var grid = GridOf(host);
            if (el is Panel pn && pn.Pinned && Flag(p, "unpin", false)) pn.Pinned = false;
            if (el.Pinned) { skipped.Add(new { id = el.Id.Value, why = "pinned (locked to the grid's type): give unpin: true" }); continue; }
            var now = grid.ChangePanelType(el, type);
            rows.Add(new { from = el.Id.Value, id = now.Id.Value, type = Find.TypeLabel(type) });
        }
        return new { changed = rows.Count, panels = rows, skipped };
    }

    /// <summary>Mullions by id (or every mullion of a curtain wall / system): type, join (continuous) or break, lock.</summary>
    private static object MullionSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var list = new List<Element>();
        if (Has(p, "mullions")) list.AddRange(c.Elements(p, "mullions", 5000));
        if (Has(p, "host"))
        {
            var host = Find.Elem(doc, NeedId(p, "host"));
            foreach (var g in GridsOf(host)) foreach (var id in g.GetMullionIds()) list.Add(c.Editable(doc.GetElement(id)));
        }
        if (list.Count == 0) throw new ArgumentException("Give mullions (ids) or host (a curtain wall or system: all its mullions).");
        MullionType mt = Has(p, "type") ? (MullionType)Find.TypeOf(doc, NeedRef(p, "type"), null, typeof(MullionType)) : null;
        string joinAct = Has(p, "join") ? Choice(p, "join", null, "join", "break") : null;
        bool? lockV = Bool(p, "lock");
        bool unpin = Flag(p, "unpin", false);
        if (mt == null && joinAct == null && lockV == null) throw new ArgumentException("Give type, join (join | break) or lock.");
        var rows = new List<object>();
        var skipped = new List<object>();
        foreach (var e in list.GroupBy(x => x.Id.Value).Select(g => g.First()))
        {
            var m = e as Mullion ?? throw new ArgumentException($"Element {e.Id.Value} is not a mullion.");
            if (m.Pinned && unpin) m.Pinned = false;
            if (m.Pinned && (mt != null || joinAct != null)) { skipped.Add(new { id = m.Id.Value, why = "pinned (from the curtain wall type): give unpin: true" }); continue; }
            if (mt != null)
            {
                try { m.MullionType = mt; }
                catch (Autodesk.Revit.Exceptions.ArgumentException)
                { throw new ArgumentException($"Mullion type '{mt.Name}' does not suit mullion {m.Id.Value} (a corner mullion type goes only on a corner)."); }
            }
            if (joinAct == "join") m.JoinMullion(); else if (joinAct == "break") m.BreakMullion();
            if (lockV is bool lk)
            {
                if (!m.Lockable) { skipped.Add(new { id = m.Id.Value, why = "not lockable (only mullions on a grid line can be locked)" }); }
                else m.Lock = lk;
            }
            rows.Add(new { id = m.Id.Value, type = m.MullionType?.Name, locked = m.Lockable ? m.Lock : (bool?)null });
        }
        return new { changed = rows.Count, mullions = rows, skipped };
    }

    // ------------------------------------------------------------------ wall layers: wrapping and priority

    internal static string Wrap(OpeningWrappingCondition o) => o switch
    {
        OpeningWrappingCondition.None => "do_not_wrap", OpeningWrappingCondition.Exterior => "exterior",
        OpeningWrappingCondition.Interior => "interior", OpeningWrappingCondition.ExteriorAndInterior => "both", _ => o.ToString(),
    };

    internal static string Cap(EndCapCondition e) => e switch
    {
        EndCapCondition.None => "none", EndCapCondition.Exterior => "exterior", EndCapCondition.Interior => "interior",
        EndCapCondition.NoEndCap => "no_end_cap", _ => e.ToString(),
    };

    /// <summary>A wall type's layer wrapping at inserts and at ends, which layers take part in wrapping, and (Revit 2027)
    /// layer priorities; optionally on a copy of the type.</summary>
    private static object WallLayersSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = (WallType)c.Editable(Find.TypeOf(doc, NeedRef(p, "type"), null, typeof(WallType)));
        if (Str(p, "duplicate_as") is string nn) t = (WallType)t.Duplicate(nn);
        var cs = t.GetCompoundStructure() ?? throw new ArgumentException($"Wall type '{t.Name}' has no layers (a curtain or stacked wall type).");
        var changed = new List<string>();
        if (Has(p, "at_inserts"))
        {
            cs.OpeningWrapping = Choice(p, "at_inserts", null, "do_not_wrap", "exterior", "interior", "both") switch
            {
                "exterior" => OpeningWrappingCondition.Exterior, "interior" => OpeningWrappingCondition.Interior,
                "both" => OpeningWrappingCondition.ExteriorAndInterior, _ => OpeningWrappingCondition.None,
            };
            changed.Add("at_inserts");
        }
        if (Has(p, "at_ends"))
        {
            cs.EndCap = Choice(p, "at_ends", null, "none", "exterior", "interior") switch
            {
                "exterior" => EndCapCondition.Exterior, "interior" => EndCapCondition.Interior, _ => EndCapCondition.NoEndCap,
            };
            changed.Add("at_ends");
        }
        foreach (var o in ObjList(p, "layers", 100, false))
        {
            double ln = Dbl(o, "layer") ?? throw new ArgumentException("Each layers entry needs layer (1-based, exterior to interior).");
            if (ln != Math.Truncate(ln) || ln < 1 || ln > cs.LayerCount)
                throw new ArgumentException($"layer {ln} is not a layer of this type: give 1 to {cs.LayerCount} (exterior to interior).");
            int n = (int)ln;
            int i = n - 1;
            if (Bool(o, "wrap") is bool w) { cs.SetParticipatesInWrapping(i, w); changed.Add($"layer {n} wrap"); }
            if (Has(o, "priority"))
            {
#if REVIT2024
                throw new InvalidOperationException("Layer priority needs Revit 2027 (CompoundStructure.SetLayerPriority is new in the 2027 API).");
#else
                double prd = Dbl(o, "priority") ?? 0;
                if (prd != Math.Truncate(prd) || prd < 0 || prd > 5) throw new ArgumentException($"priority {prd}: give a whole number 0 to 5.");
                int pr = (int)prd;
                if (!cs.IsValidLayerPriority(i, pr)) throw new ArgumentException($"Priority {pr} is not valid for layer {n} ({cs.GetLayerFunction(i)}).");
                cs.SetLayerPriority(i, pr);
                changed.Add($"layer {n} priority");
#endif
            }
        }
        if (changed.Count == 0 && !Has(p, "duplicate_as")) throw new ArgumentException("Give at_inserts, at_ends or layers.");
        t.SetCompoundStructure(cs);
        return new { changed, type = CurtainWallRead.LayersRow(doc, t) };
    }

    // ------------------------------------------------------------------ face-based walls

    /// <summary>Walls of a type on the vertical faces of a mass or generic model (Revit's "Wall by Face").</summary>
    private static object FaceWallCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var host = Find.Elem(doc, NeedId(p, "element"));
        var type = (WallType)Find.TypeOf(doc, NeedRef(p, "type"), null, typeof(WallType));
        var line = Choice(p, "location_line", "wall_centerline", "wall_centerline", "core_centerline", "finish_exterior", "finish_interior", "core_exterior", "core_interior") switch
        {
            "core_centerline" => WallLocationLine.CoreCenterline, "finish_exterior" => WallLocationLine.FinishFaceExterior,
            "finish_interior" => WallLocationLine.FinishFaceInterior, "core_exterior" => WallLocationLine.CoreExterior,
            "core_interior" => WallLocationLine.CoreInterior, _ => WallLocationLine.WallCenterline,
        };
        var made = new List<object>();
        int refused = 0;
        foreach (var o in host.get_Geometry(new Options { ComputeReferences = true }))
        {
            IEnumerable<Solid> solids = o is Solid s ? new[] { s } : o is GeometryInstance gi ? gi.GetInstanceGeometry().OfType<Solid>() : Enumerable.Empty<Solid>();
            foreach (var sd in solids.Where(x => x.Volume > 1e-9))
                foreach (Face f in sd.Faces)
                {
                    if (f.Reference == null || Math.Abs(f.ComputeNormal(new UV(0.5, 0.5)).Z) > 0.05) continue;
                    if (!FaceWall.IsValidFaceReferenceForFaceWall(doc, f.Reference)) { refused++; continue; }
                    var fw = FaceWall.Create(doc, type.Id, line, f.Reference);
                    made.Add(new { id = fw.Id.Value, areaM2 = U.Area(f.Area) });
                }
        }
        if (made.Count == 0)
            throw new ArgumentException($"Element {host.Id.Value} has no vertical face Revit accepts for a face wall ({refused} refused): Revit takes the faces of masses (in-place or loaded); in the live tests it refused those of a loadable generic model.");
        doc.Regenerate();
        return new { type = type.Name, host = host.Id.Value, created = made.Count, refusedFaces = refused, walls = made };
    }
}
