using Autodesk.Revit.DB.Architecture;

namespace RevitMcpBridge;

/// <summary>Phase 25 (gap G20): multistorey stairs (create, connect / disconnect levels, pin / unpin a storey), stairs paths
/// and their types, railing types (top rail, handrails, baluster per tread), continuous rail types (top rail / handrail:
/// height, clearance, extensions, supports) and editing a placed railing (path, flip, host, reset, storeys). Every value is
/// the architect's, as given.</summary>
internal static class StairsRailOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["multistory_stairs_create"] = MultistoryCreate;
        ops["multistory_stairs_set"] = MultistorySet;
        ops["stairs_path_create"] = StairsPathCreate;
        ops["stairs_path_type_set"] = StairsPathTypeSet;
        ops["railing_type_set"] = RailingTypeSet;
        ops["rail_type_set"] = RailTypeSet;
        ops["railing_set"] = RailingSet;
    }

    internal static Stairs StairsOf(Document doc, Obj p, string key = "stairs") =>
        Find.Elem(doc, NeedId(p, key)) as Stairs ?? throw new ArgumentException($"'{key}' must be a stairs id (stairs_railings lists them).");

    private static ISet<ElementId> LevelSet(Document doc, Obj p, string key)
    {
        var set = new HashSet<ElementId>();
        foreach (var s in StrList(p, key, 200, false)) set.Add(Find.LevelOf(doc, s).Id);
        return set;
    }

    private static MultistoryStairs MultiOf(Document doc, Obj p)
    {
        if (Has(p, "multistory_stairs"))
            return Find.Elem(doc, NeedId(p, "multistory_stairs")) as MultistoryStairs ?? throw new ArgumentException("'multistory_stairs' must be a multistorey stairs id.");
        var s = StairsOf(doc, p);
        if (s.MultistoryStairsId == null || s.MultistoryStairsId == ElementId.InvalidElementId)
            throw new ArgumentException($"Stairs {s.Id.Value} is not part of a multistorey stairs: multistory_stairs_create makes one.");
        return (MultistoryStairs)doc.GetElement(s.MultistoryStairsId);
    }

    private static string Lv(Document doc, ElementId id) => doc.GetElement(id)?.Name ?? id.Value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A multistorey stairs from a component stairs, optionally extended to the levels given.</summary>
    private static object MultistoryCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var s = (Stairs)c.Editable(StairsOf(doc, p));
        if (s.MultistoryStairsId != null && s.MultistoryStairsId != ElementId.InvalidElementId)
            throw new ArgumentException($"Stairs {s.Id.Value} is already in multistorey stairs {s.MultistoryStairsId.Value}.");
        if (!MultistoryStairs.IsAcceptableForMultistoryStairs(s))
            throw new ArgumentException($"Revit does not accept stairs {s.Id.Value} for multistorey stairs (it must be component-based stairs with a top level).");
        var ms = MultistoryStairs.Create(s);
        doc.Regenerate();
        var add = LevelSet(doc, p, "levels");
        Connect(doc, ms, add);
        return StairsRailRead.MultiRow(doc, ms);
    }

    private static void Connect(Document doc, MultistoryStairs ms, ISet<ElementId> add)
    {
        if (add.Count == 0) return;
        var bad = add.Where(id => !ms.CanConnectLevel(id)).ToList();
        if (bad.Count > 0)
            throw new ArgumentException($"Revit cannot connect level(s) {string.Join(", ", bad.Select(b => Lv(doc, b)))} (a storey must match the stairs' height, "
                                        + "be above / below the connected levels, and not be connected already).");
        ms.ConnectLevels(add);
        doc.Regenerate();
    }

    /// <summary>Connect or disconnect levels of a multistorey stairs; pin or unpin the stairs on a level.</summary>
    private static object MultistorySet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var ms = (MultistoryStairs)c.Editable(MultiOf(doc, p));
        var connect = LevelSet(doc, p, "connect");
        var disconnect = LevelSet(doc, p, "disconnect");
        var unpin = LevelSet(doc, p, "unpin");
        var pin = LevelSet(doc, p, "pin");
        if (connect.Count + disconnect.Count + unpin.Count + pin.Count == 0) throw new ArgumentException("Give connect, disconnect, unpin or pin (level names).");
        Connect(doc, ms, connect);
        if (disconnect.Count > 0)
        {
            var bad = disconnect.Where(id => !ms.CanDisconnectLevel(id)).ToList();
            if (bad.Count > 0) throw new ArgumentException($"Revit cannot disconnect level(s) {string.Join(", ", bad.Select(b => Lv(doc, b)))} (not connected, or the base storey).");
            ms.DisconnectLevels(disconnect);
            doc.Regenerate();
        }
        var unpinned = new List<object>();
        foreach (var id in unpin)
        {
            var st = ms.Unpin(id) ?? throw new ArgumentException($"No stairs of this group on level {Lv(doc, id)} to unpin.");
            unpinned.Add(new { level = Lv(doc, id), stairs = st.Id.Value });
        }
        foreach (var id in pin) ms.Pin(id);
        doc.Regenerate();
        return new { multistory = StairsRailRead.MultiRow(doc, ms), unpinned };
    }

    // ------------------------------------------------------------------ stairs paths

    private static object StairsPathCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var type = Has(p, "type") ? (StairsPathType)Find.TypeOf(doc, NeedRef(p, "type"), null, typeof(StairsPathType))
                                  : new FilteredElementCollector(doc).OfClass(typeof(StairsPathType)).Cast<StairsPathType>().FirstOrDefault()
                                    ?? throw new ArgumentException("The model has no stairs path type.");
        var made = new List<StairsPath>();
        if (Flag(p, "all_levels", false))
        {
            var ms = MultiOf(doc, p);
            var link = new LinkElementId(ms.Id);
            if (!StairsPath.CanCreateOnMultistoryStairs(doc, link))
                throw new ArgumentException("Revit cannot add stairs paths on this multistorey stairs (each storey's plan view needs to exist, and none may have a path).");
            made.AddRange(StairsPath.CreateOnMultistoryStairs(doc, link, type.Id));
        }
        else
        {
            var s = StairsOf(doc, p);
            var view = Find.ViewOrActive(doc, p);
            if (view.ViewType != ViewType.FloorPlan && view.ViewType != ViewType.CeilingPlan && view.ViewType != ViewType.EngineeringPlan)
                throw new ArgumentException($"A stairs path goes in a plan view; '{view.Name}' is a {view.ViewType}.");
            var existing = new FilteredElementCollector(doc, view.Id).OfClass(typeof(StairsPath)).Cast<StairsPath>()
                .FirstOrDefault(x => x.StairsId?.HostElementId == s.Id);
            if (existing != null)
            {
                if (Choice(p, "if_exists", "fail", "fail", "update") != "update")
                    throw new ArgumentException($"Stairs {s.Id.Value} already has a stairs path in '{view.Name}' (id {existing.Id.Value}): if_exists: update sets its texts, offset and type.");
                if (Has(p, "type")) existing.ChangeTypeId(type.Id);
                made.Add(existing);
            }
            else made.Add(StairsPath.Create(doc, new LinkElementId(s.Id), type.Id, view.Id));
        }
        foreach (var sp in made)
        {
            if (Str(p, "up_text") is string ut) sp.UpText = ut;
            if ((Has(p, "down_text") || Has(p, "show_down_text")) && doc.GetElement(sp.GetTypeId()) is StairsPathType spt && spt.StairsPathDirection != StairsPathDirection.AutomaticUpDown)
                throw new ArgumentException($"down_text / show_down_text need a stairs path type with automatic up / down direction; '{Find.TypeLabel(spt)}' is {spt.StairsPathDirection}.");
            if (Str(p, "down_text") is string dt) sp.DownText = dt;
            if (Bool(p, "show_up_text") is bool su) sp.ShowUpText = su;
            if (Bool(p, "show_down_text") is bool sd) sp.ShowDownText = sd;
            if (Has(p, "offset")) sp.StairsPathOffset = U.Len(p, "offset", 0);
            if (Has(p, "text_orientation"))
                sp.TextOrientation = Choice(p, "text_orientation", null, "horizontal", "vertical") == "vertical" ? StairsTextOrientation.Vertical : StairsTextOrientation.Horizontal;
        }
        doc.Regenerate();
        return new { type = type.Name, paths = made.Select(sp => StairsRailRead.PathRow(doc, sp)).ToList() };
    }

    private static object StairsPathTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = (StairsPathType)c.Editable(Find.TypeOf(doc, NeedRef(p, "type"), null, typeof(StairsPathType)));
        if (Str(p, "duplicate_as") is string nn) t = (StairsPathType)t.Duplicate(nn);
        var changed = new List<string>();
        void B(string k, Action<bool> set) { if (Bool(p, k) is bool v) { set(v); changed.Add(k); } }
        B("full_step_arrow", v => t.FullStepArrow = v);
        B("start_from_riser", v => t.StartFromRiser = v);
        B("end_at_riser", v => t.EndAtRiser = v);
        B("draw_for_each_run", v => t.DrawForEachRun = v);
        B("show_arrowhead_to_cut_mark", v => t.ShowArrowheadToCutMark = v);
        if (Has(p, "start_extension")) { t.StartExtension = U.Len(p, "start_extension", 0); changed.Add("start_extension"); }
        if (Has(p, "distance_to_cut_mark")) { t.DistanceToCutMark = U.Len(p, "distance_to_cut_mark", 0); changed.Add("distance_to_cut_mark"); }
        if (Has(p, "line_shape_at_corner"))
        {
            t.LineShapeAtCorner = Choice(p, "line_shape_at_corner", null, "straight", "curved") == "curved" ? StairsPathLineShapeAtCorner.Curved : StairsPathLineShapeAtCorner.Straight;
            changed.Add("line_shape_at_corner");
        }
        if (changed.Count == 0 && !Has(p, "duplicate_as")) throw new ArgumentException("Nothing to set.");
        return new { changed, type = StairsRailRead.PathTypeRow(t) };
    }

    // ------------------------------------------------------------------ railing types

    private static HandRailPosition Side(Obj p, string key) => Choice(p, key, null, "none", "left", "right", "left_and_right") switch
    {
        "left" => HandRailPosition.Left,
        "right" => HandRailPosition.Right,
        "left_and_right" => HandRailPosition.LeftAndRight,
        _ => HandRailPosition.None,
    };

    private static ElementId RailType<T>(Document doc, Obj p, string key) where T : ContinuousRailType
    {
        string s = NeedRef(p, key);
        if (s.Equals("none", StringComparison.OrdinalIgnoreCase)) return ElementId.InvalidElementId;
        return Find.TypeOf(doc, s, null, typeof(T)).Id;
    }

    /// <summary>A railing type's top rail (type, height), primary / secondary handrails (type, side) and baluster per tread.</summary>
    private static object RailingTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = (RailingType)c.Editable(Find.TypeOf(doc, NeedRef(p, "type"), null, typeof(RailingType)));
        if (Str(p, "duplicate_as") is string nn) t = (RailingType)t.Duplicate(nn);
        var changed = new List<string>();
        if (Has(p, "top_rail_type")) { t.TopRailType = RailType<TopRailType>(doc, p, "top_rail_type"); changed.Add("top_rail_type"); }
        if (Has(p, "top_rail_height")) { t.TopRailHeight = U.Len(p, "top_rail_height", 0); changed.Add("top_rail_height"); }
        if (Has(p, "primary_handrail_type")) { t.PrimaryHandrailType = RailType<HandRailType>(doc, p, "primary_handrail_type"); changed.Add("primary_handrail_type"); }
        if (Has(p, "primary_handrail_position")) { t.PrimaryHandRailPosition = Side(p, "primary_handrail_position"); changed.Add("primary_handrail_position"); }
        if (Has(p, "secondary_handrail_type")) { t.SecondaryHandrailType = RailType<HandRailType>(doc, p, "secondary_handrail_type"); changed.Add("secondary_handrail_type"); }
        if (Has(p, "secondary_handrail_position")) { t.SecondaryHandRailPosition = Side(p, "secondary_handrail_position"); changed.Add("secondary_handrail_position"); }
        if (Sub(p, "baluster_per_tread") is Obj bt)
        {
            using var bp = t.BalusterPlacement;
            if (Bool(bt, "use") is bool use) bp.UseBalusterPerTreadOnStairs = use;
            if (Has(bt, "number")) bp.BalusterPerTreadNumber = IntStrict(bt, "number", 1, 1, 10);
            if (Str(bt, "family") is string fam) bp.BalusterPerTreadFamilyId = Find.TypeOf(doc, fam, BuiltInCategory.OST_StairsRailingBaluster).Id;
            changed.Add("baluster_per_tread");
        }
        if (changed.Count == 0 && !Has(p, "duplicate_as")) throw new ArgumentException("Nothing to set.");
        return new { changed, type = StairsRailRead.RailingTypeRow(doc, t) };
    }

    private static RailExtensionStyle Ext(string s) => s switch
    {
        "none" => RailExtensionStyle.None, "wall" => RailExtensionStyle.Wall, "floor" => RailExtensionStyle.Floor, "post" => RailExtensionStyle.Post,
        _ => throw new ArgumentException("extension style: none, wall, floor or post."),
    };

    /// <summary>A top rail or handrail type: height (handrail), hand clearance, fillet radius, join, transition, profile,
    /// start / end extensions and (handrail) supports.</summary>
    private static object RailTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = (ContinuousRailType)c.Editable(Find.TypeOf(doc, NeedRef(p, "type"), null, typeof(ContinuousRailType)));
        if (Str(p, "duplicate_as") is string nn) t = (ContinuousRailType)t.Duplicate(nn);
        var changed = new List<string>();
        if (Has(p, "height"))
        {
            if (t is not HandRailType h) throw new ArgumentException("height is for a handrail type; a top rail's height is on the railing type (railing_type_set top_rail_height).");
            h.Height = U.Len(p, "height", 0); changed.Add("height");
        }
        if (Has(p, "hand_clearance")) { t.HandClearance = U.Len(p, "hand_clearance", 0); changed.Add("hand_clearance"); }
        if (Has(p, "fillet_radius")) { t.FilletRadius = U.Len(p, "fillet_radius", 0); changed.Add("fillet_radius"); }
        if (Has(p, "join")) { t.DefaultJoinOption = Choice(p, "join", null, "miter", "fillet") == "fillet" ? RailTypeDefaultJoinOption.Fillet : RailTypeDefaultJoinOption.Miter; changed.Add("join"); }
        if (Has(p, "transition"))
        {
            t.Transition = Choice(p, "transition", null, "none", "gooseneck", "simple") switch { "gooseneck" => RailTransitionOption.Gooseneck, "simple" => RailTransitionOption.Simple, _ => RailTransitionOption.None };
            changed.Add("transition");
        }
        if (Str(p, "profile") is string prof) { t.ProfileId = Find.TypeOf(doc, prof, BuiltInCategory.OST_ProfileFamilies).Id; changed.Add("profile"); }
        if (Sub(p, "start_extension") is Obj se)
        {
            t.StartOrBottomExtensionStyle = Ext(Choice(se, "style", null, "none", "wall", "floor", "post"));
            if (Has(se, "length")) t.StartOrBottomExtensionLength = U.Len(se, "length", 0);
            changed.Add("start_extension");
        }
        if (Sub(p, "end_extension") is Obj ee)
        {
            t.EndOrTopExtensionStyle = Ext(Choice(ee, "style", null, "none", "wall", "floor", "post"));
            if (Has(ee, "length")) t.EndOrTopExtensionLength = U.Len(ee, "length", 0);
            changed.Add("end_extension");
        }
        if (Sub(p, "supports") is Obj sp)
        {
            if (t is not HandRailType h) throw new ArgumentException("supports are for a handrail type.");
            if (Str(sp, "type") is string st) h.SupportTypeId = Find.TypeOf(doc, st, null, typeof(FamilySymbol)).Id;
            bool wantsLayout = (Has(sp, "layout") && Str(sp, "layout") != "none") || Has(sp, "spacing") || Has(sp, "number");
            if (wantsLayout && (h.SupportTypeId == null || h.SupportTypeId == ElementId.InvalidElementId))
                throw new ArgumentException($"Handrail type '{h.Name}' has no support family: give supports.type (a handrail support family type loaded in the model) with the layout.");
            if (Has(sp, "layout"))
                h.SupportLayout = Choice(sp, "layout", null, "none", "fixed_distance", "align_with_posts", "fixed_number", "max_spacing", "min_spacing") switch
                {
                    "fixed_distance" => RailSupportsLayout.FixedDistance, "align_with_posts" => RailSupportsLayout.AlignWithRailingPosts,
                    "fixed_number" => RailSupportsLayout.FixedNumber, "max_spacing" => RailSupportsLayout.MaxSpacing,
                    "min_spacing" => RailSupportsLayout.MinSpacing, _ => RailSupportsLayout.None,
                };
            if (Has(sp, "spacing")) h.SupportSpacing = U.Len(sp, "spacing", 0);
            if (Has(sp, "number")) h.SupportNumber = IntStrict(sp, "number", 1, 1, 1000);
            changed.Add("supports");
        }
        if (changed.Count == 0 && !Has(p, "duplicate_as")) throw new ArgumentException("Nothing to set.");
        return new { changed, type = StairsRailRead.RailTypeRow(doc, t) };
    }

    // ------------------------------------------------------------------ a placed railing

    /// <summary>Edit a placed railing: new sketch path, flip, host, remove host, reset to the stairs, storeys of a
    /// multistorey stairs railing.</summary>
    private static object RailingSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var r = Find.Elem(doc, NeedId(p, "railing")) as Railing ?? throw new ArgumentException("'railing' must be a railing id.");
        c.Editable(r);
        var changed = new List<string>();
        if (Has(p, "path"))
        {
            if (r.HasHost) throw new ArgumentException("A railing on a host follows the host: remove_host first, or edit the host.");
            double z = (doc.GetElement(r.LevelId) as Level)?.Elevation ?? 0;
            var pts = U.PtList(p, "path", 2, 500, z).Select(q => new XYZ(q.X, q.Y, z)).ToList();
            var loop = new CurveLoop();
            for (int i = 1; i < pts.Count; i++) loop.Append(U.Segment(pts[i - 1], pts[i], $"path segment {i}"));
            if (Flag(p, "closed", false)) loop.Append(U.Segment(pts[pts.Count - 1], pts[0], "closing segment"));
            if (!Railing.IsValidPathForRailing(loop)) throw new ArgumentException("Revit does not accept this path for a railing (it must be one continuous, non-self-intersecting chain).");
            r.SetPath(loop);
            changed.Add("path");
        }
        if (Has(p, "host"))
        {
            var hid = NeedId(p, "host");
            if (!r.RailingCanBeHostedByElement(hid)) throw new ArgumentException($"Element {hid.Value} cannot host this railing (stairs, ramps, floors, walls' tops, toposolids).");
            r.HostId = hid;
            changed.Add("host");
        }
        if (Flag(p, "remove_host", false)) { if (!r.HasHost) throw new ArgumentException("The railing has no host."); r.RemoveHost(); changed.Add("remove_host"); }
        if (Flag(p, "reset", false)) { if (!r.CanReset) throw new ArgumentException("Revit cannot reset this railing (CanReset is false)."); r.Reset(); changed.Add("reset"); }
        if (Flag(p, "flip", false)) { r.Flip(); changed.Add("flip"); }
        if (Has(p, "storeys")) { r.SetMultistoryStairsPlacementLevels(LevelSet(doc, p, "storeys")); changed.Add("storeys"); }
        if (changed.Count == 0) throw new ArgumentException("Give path, host, remove_host, reset, flip or storeys.");
        doc.Regenerate();
        return new { changed, railing = StairsRailRead.RailingRow(doc, r) };
    }
}
