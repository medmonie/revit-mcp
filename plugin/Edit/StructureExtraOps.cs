namespace RevitMcpBridge;

/// <summary>
/// Phase 11 remainder: pile caps with their piles from a layout, column attachment, wall attachment (Revit 2027),
/// trusses, and DirectShape markers / shapes (clash points, boxes, meshes). Values come from the engineer; nothing is designed here.
/// </summary>
internal static class StructureExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["pile_cap_create"] = PileCapCreate;
        ops["column_attach"] = ColumnAttach;
        ops["wall_attach"] = WallAttach;
        ops["truss_create"] = TrussCreate;
        ops["marker_create"] = MarkerCreate;
    }

    // ---------------------------------------------------------------- pile caps and piles

    /// <summary>
    /// Pile caps at points (or 'caps' items with their own rotation / mark), and optionally piles under each cap at the
    /// offsets given (cap local x / y, turned with the cap). Piles: a structural-foundation family (default) or a structural
    /// column type; their top is the cap's bottom plus 'embedment'; their length is the engineer's.
    /// </summary>
    private static object PileCapCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var capSym = Find.Symbol(doc, NeedStr(p, "type"), BuiltInCategory.OST_StructuralFoundation);
        var level = Find.NeedLevel(doc, p);
        double offset = U.Len(p, "offset", 0);
        double defaultRot = U.Rad(Dbl(p, "rotation") ?? 0);

        var caps = new List<(XYZ At, double Rot, string Mark)>();
        if (Has(p, "caps") && Has(p, "points")) throw new ArgumentException("Give 'points' or 'caps', not both.");
        if (Has(p, "caps"))
            foreach (var (it, i) in ObjList(p, "caps", 2000).Select((o, i) => (o, i)))
                caps.Add((U.NeedPt(it, "at"), Dbl(it, "rotation") is double r ? U.Rad(r) : defaultRot, Str(it, "mark")));
        else
            foreach (var pt in U.PtList(p, "points", 1, 2000)) caps.Add((pt, defaultRot, null));

        // piles (optional)
        FamilySymbol pileSym = null; bool pileAsColumn = false; List<XYZ> pileOffsets = null;
        double pileLen = 0, embed = U.Len(p, "embedment", 0); string lenParam = Str(p, "pile_length_parameter");
        if (Has(p, "pile_type"))
        {
            string cat = Choice(p, "pile_category", "foundation", "foundation", "column");
            pileAsColumn = cat == "column";
            pileSym = Find.Symbol(doc, NeedStr(p, "pile_type"), pileAsColumn ? BuiltInCategory.OST_StructuralColumns : BuiltInCategory.OST_StructuralFoundation);
            pileOffsets = U.PtList(p, "piles", 1, 100);
            if (pileAsColumn && !Has(p, "pile_length")) throw new ArgumentException("Piles as structural columns need pile_length.");
            pileLen = Has(p, "pile_length") ? U.In(NeedDbl(p, "pile_length")) : 0;
            if (Has(p, "pile_length") && pileLen <= 0) throw new ArgumentException("pile_length must be positive.");
        }
        else if (Has(p, "piles")) throw new ArgumentException("'piles' needs pile_type (the pile family type).");

        if (!capSym.IsActive) capSym.Activate();
        if (pileSym != null && !pileSym.IsActive) pileSym.Activate();
        doc.Regenerate();

        var rows = new List<object>();
        int pileCount = 0; double? shifted = null;
        foreach (var (atXy, rot, mark) in caps)
        {
            var at = new XYZ(atXy.X, atXy.Y, level.ProjectElevation);
            var cap = doc.Create.NewFamilyInstance(at, capSym, level, RStruct.StructuralType.Footing);
            if (Math.Abs(offset) > 1e-12) c.SetBuiltin(cap, "INSTANCE_FREE_HOST_OFFSET_PARAM", offset);
            if (Math.Abs(rot) > 1e-12) ElementTransformUtils.RotateElement(doc, cap.Id, Line.CreateBound(at, at + XYZ.BasisZ), rot);
            if (!string.IsNullOrEmpty(mark)) c.SetBuiltinText(cap, "ALL_MODEL_MARK", mark);
            doc.Regenerate();
            var bb = cap.get_BoundingBox(null);
            double capBottom = CapBottom(cap) ?? bb?.Min.Z ?? (level.ProjectElevation + offset);
            if (bb != null && bb.Min.Z < capBottom - U.Mm(5))
                c.Warn($"cap {cap.Id.Value}: the cap family has geometry {Math.Round((capBottom - bb.Min.Z) * 304.8)} mm below its bottom face " +
                       "(its own nested piles?)" + (pileSym != null ? "; the piles placed here may double them." : "."));
            var pileIds = new List<long>();
            var outside = new List<int>();
            if (pileSym != null)
            {
                double topZ = capBottom + embed;
                var turn = Transform.CreateRotation(XYZ.BasisZ, rot);
                for (int k = 0; k < pileOffsets.Count; k++)
                {
                    var d = turn.OfVector(new XYZ(pileOffsets[k].X, pileOffsets[k].Y, 0));
                    var pt = new XYZ(at.X + d.X, at.Y + d.Y, 0);
                    if (bb != null && (pt.X < bb.Min.X - 1e-6 || pt.X > bb.Max.X + 1e-6 || pt.Y < bb.Min.Y - 1e-6 || pt.Y > bb.Max.Y + 1e-6)) outside.Add(k + 1);
                    Element pile;
                    if (pileAsColumn)
                        pile = StructureOps.PlaceColumn(c, pileSym, level, null, pileLen, topZ - pileLen - level.ProjectElevation, 0, pt, rot);
                    else
                    {
                        var fi = doc.Create.NewFamilyInstance(new XYZ(pt.X, pt.Y, level.ProjectElevation), pileSym, level, RStruct.StructuralType.Footing);
                        c.SetBuiltin(fi, "INSTANCE_FREE_HOST_OFFSET_PARAM", topZ - level.ProjectElevation);
                        if (Math.Abs(rot) > 1e-12)
                            ElementTransformUtils.RotateElement(doc, fi.Id, Line.CreateBound(new XYZ(pt.X, pt.Y, 0), new XYZ(pt.X, pt.Y, 1)), rot);
                        if (pileLen > 0) SetPileLength(c, fi, pileLen, lenParam);
                        // families whose top is not at their insertion point: move the pile so its top is where it was asked
                        doc.Regenerate();
                        var pb = fi.get_BoundingBox(null);
                        if (pb != null && Math.Abs(pb.Max.Z - topZ) > U.Mm(0.5))
                        {
                            shifted = Math.Round((topZ - pb.Max.Z) * 304.8, 1);
                            c.SetBuiltin(fi, "INSTANCE_FREE_HOST_OFFSET_PARAM", topZ - level.ProjectElevation + (topZ - pb.Max.Z));
                        }
                        pile = fi;
                    }
                    pileIds.Add(pile.Id.Value);
                }
                if (outside.Count > 0) c.Warn($"cap {cap.Id.Value}: piles {string.Join(", ", outside)} are outside the cap's plan extent.");
            }
            pileCount += pileIds.Count;
            rows.Add(new { id = cap.Id.Value, at = U.Xy(at), rotation = U.Deg(rot), mark, bottomElevation = U.Out(capBottom), piles = pileIds });
        }
        return new
        {
            created = rows.Count, piles = pileCount, type = Find.TypeLabel(capSym), pileType = pileSym == null ? null : Find.TypeLabel(pileSym),
            pileCategory = pileSym == null ? null : (pileAsColumn ? "structural column" : "structural foundation"),
            embedment = U.Out(embed), pileTopShiftMm = shifted, pileLength = pileLen > 0 ? U.Out(pileLen) : (double?)null, caps = rows,
        };
    }

    private static void SetPileLength(EditContext c, FamilyInstance pile, double feet, string name)
    {
        bool Fits(Parameter q) => q != null && q.StorageType == StorageType.Double && SpecTypeId.Length.Equals(q.Definition.GetDataType());
        Parameter prm = null;
        if (name != null) prm = pile.LookupParameter(name);
        else
        {
            foreach (var n in new[] { "Length", "Pile Length", "Pile length", "L" }) { prm = pile.LookupParameter(n); if (Fits(prm) && !prm.IsReadOnly) break; prm = null; }
            prm = prm ?? pile.Parameters.Cast<Parameter>().FirstOrDefault(q => Fits(q) && !q.IsReadOnly && !q.IsShared &&
                     (q.Definition.Name.IndexOf("length", StringComparison.OrdinalIgnoreCase) >= 0 || q.Definition.Name.IndexOf("depth", StringComparison.OrdinalIgnoreCase) >= 0));
        }
        if (Fits(prm) && !prm.IsReadOnly) { prm.Set(feet); return; }
        var typeLen = pile.Symbol.Parameters.Cast<Parameter>().Where(q => Fits(q) && q.Definition.Name.IndexOf("length", StringComparison.OrdinalIgnoreCase) >= 0).Select(q => q.Definition.Name).ToList();
        var inst = pile.Parameters.Cast<Parameter>().Where(q => Fits(q) && !q.IsReadOnly).Select(q => q.Definition.Name).Distinct().OrderBy(n => n).ToList();
        if (name == null && typeLen.Count > 0)
            throw new ArgumentException($"The pile length ({string.Join(", ", typeLen)}) is a type parameter of '{pile.Symbol.Name}': setting it would change every pile of that type. " +
                                        "Make a pile type of this length first (types_create), then use it without pile_length.");
        throw new ArgumentException($"The pile family '{pile.Symbol.FamilyName}' has no writable instance length parameter{(name != null ? $" '{name}'" : "")}. " +
                                    $"Its writable instance lengths: {(inst.Count > 0 ? string.Join(", ", inst) : "none")}. Give pile_length_parameter, or leave pile_length out.");
    }

    /// <summary>The cap's bottom: the largest downward-facing horizontal face of its geometry (nested piles have small ones).</summary>
    private static double? CapBottom(FamilyInstance cap)
    {
        double best = 0; double? z = null;
        void Walk(GeometryElement ge, Transform tf)
        {
            foreach (var go in ge)
            {
                if (go is GeometryInstance gi) { Walk(gi.GetSymbolGeometry(), tf.Multiply(gi.Transform)); continue; }
                if (!(go is Solid so) || so.Volume <= 0) continue;
                foreach (Face f in so.Faces)
                {
                    if (!(f is PlanarFace pf)) continue;
                    var nrm = tf.OfVector(pf.FaceNormal);
                    if (nrm.Z > -0.999 || pf.Area <= best) continue;
                    best = pf.Area; z = tf.OfPoint(pf.Origin).Z;
                }
            }
        }
        var geo = cap.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
        if (geo != null) Walk(geo, Transform.Identity);
        return z;
    }

    // ---------------------------------------------------------------- column attachment

    /// <summary>Attach column tops or bases to beams, floors, roofs, ... (ColumnAttachment), or remove the attachment.</summary>
    private static object ColumnAttach(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string end = Choice(p, "end", "top", "top", "base");
        int baseOrTop = end == "base" ? 0 : 1;
        bool remove = Flag(p, "remove", false);
        string cut = Choice(p, "cut", "column", "column", "target", "none");
        var cutStyle = cut == "column" ? ColumnAttachmentCutStyle.CutColumn : cut == "target" ? ColumnAttachmentCutStyle.CutTarget : ColumnAttachmentCutStyle.None;
        string just = Choice(p, "justification", "minimum", "minimum", "midpoint", "maximum", "tangent");
        var justification = just == "minimum" ? ColumnAttachmentJustification.Minimum : just == "midpoint" ? ColumnAttachmentJustification.Midpoint
                          : just == "maximum" ? ColumnAttachmentJustification.Maximum : ColumnAttachmentJustification.Tangent;
        double off = U.Len(p, "offset", 0);

        var pairs = new List<(ElementId Col, ElementId Target)>();
        if (Has(p, "pairs"))
        {
            foreach (var v in NeedArr(p, "pairs", 2000))
            {
                if (!(v is List<object> l) || l.Count != 2) throw new ArgumentException("pairs: list of [column id, target id].");
                pairs.Add((ToId(l[0], "column id"), ToId(l[1], "target id")));
            }
        }
        else
        {
            var cols = Ids(p, "ids", 2000);
            var target = remove && !Has(p, "target") ? ElementId.InvalidElementId : NeedId(p, "target");
            pairs.AddRange(cols.Select(col => (col, target)));
        }

        var done = new List<object>(); var refused = new List<object>();
        foreach (var (colId, targetId) in pairs)
        {
            if (!(Find.Elem(doc, colId) is FamilyInstance col) || !ColumnAttachment.IsValidColumn(col))
            { refused.Add(new { column = colId.Value, reason = "not a column that can be attached" }); continue; }
            if (remove)
            {
                var existing = targetId == ElementId.InvalidElementId ? ColumnAttachment.GetColumnAttachment(col, baseOrTop) : ColumnAttachment.GetColumnAttachment(col, targetId);
                if (existing == null) { refused.Add(new { column = colId.Value, reason = $"no {end} attachment" }); continue; }
                if (targetId == ElementId.InvalidElementId) ColumnAttachment.RemoveColumnAttachment(col, baseOrTop);
                else ColumnAttachment.RemoveColumnAttachment(col, targetId);
                doc.Regenerate();
                // as in Revit's own Detach, the column stays at its attached height (the offset Revit wrote while attached)
                var lvl = Find.Builtin(col, baseOrTop == 1 ? "FAMILY_TOP_LEVEL_PARAM" : "FAMILY_BASE_LEVEL_PARAM")?.AsElementId();
                var offP = Find.Builtin(col, baseOrTop == 1 ? "FAMILY_TOP_LEVEL_OFFSET_PARAM" : "FAMILY_BASE_LEVEL_OFFSET_PARAM");
                done.Add(new { column = colId.Value, removed = end, level = (doc.GetElement(lvl ?? ElementId.InvalidElementId) as Level)?.Name, offset = offP == null ? (double?)null : U.Out(offP.AsDouble()) });
                continue;
            }
            var target = Find.Elem(doc, targetId);
            if (!ColumnAttachment.IsValidTarget(col, target))
            { refused.Add(new { column = colId.Value, target = targetId.Value, reason = $"Revit does not accept {target.Category?.Name ?? "this element"} as a {end} target for this column" }); continue; }
            ColumnAttachment.AddColumnAttachment(doc, col, target, baseOrTop, cutStyle, justification, off);
            done.Add(new { column = colId.Value, target = targetId.Value, targetCategory = target.Category?.Name });
        }
        if (done.Count == 0 && refused.Count > 0)
            throw new ArgumentException("No column was attached: " + string.Join("; ", refused.Take(5).Select(r => Json.Write(r))));
        return new { end, cut = remove ? null : cut, justification = remove ? null : just, offset = U.Out(off), attached = remove ? 0 : done.Count, removed = remove ? done.Count : 0, done, refused,
                     note = remove && done.Count > 0 ? "As with Revit's Detach, the columns keep their attached height; change the level offset with set_parameters if needed." : null };
    }

    // ---------------------------------------------------------------- wall attachment (Revit 2027)

#if REVIT2024 || REVIT2025 || REVIT2026
    private static object WallAttach(EditContext c, Obj p) =>
        throw new InvalidOperationException("Attaching walls to floors / roofs needs Revit 2027 (Wall.AddAttachment does not exist before). " +
                                            "In Revit 2024 use Attach Top/Base in Revit itself.");
    // parameters read on Revit 2027 only: ids, target, end, remove
#else
    /// <summary>Attach wall tops or bases to floors, roofs, ceilings, ... (Revit 2027 Wall.AddAttachment), or remove it.</summary>
    private static object WallAttach(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string end = Choice(p, "end", "top", "top", "base");
        var loc = end == "base" ? AttachmentLocation.Base : AttachmentLocation.Top;
        bool remove = Flag(p, "remove", false);
        var walls = Ids(p, "ids", 2000);
        var targetId = remove && !Has(p, "target") ? ElementId.InvalidElementId : NeedId(p, "target");
        if (!remove && !Wall.IsValidTargetAttachment(doc, targetId))
            throw new ArgumentException($"Element {targetId.Value} ({Find.Elem(doc, targetId).Category?.Name}) is not a valid wall attachment target (floors, roofs, ceilings, ...).");
        var done = new List<object>(); var refused = new List<object>();
        foreach (var id in walls)
        {
            if (!(Find.Elem(doc, id) is Wall w)) { refused.Add(new { wall = id.Value, reason = "not a wall" }); continue; }
            try
            {
                var before = w.get_BoundingBox(null);
                if (remove)
                {
                    var current = w.GetAttachmentIds(loc);
                    if (current.Count == 0) { refused.Add(new { wall = id.Value, reason = $"no {end} attachment" }); continue; }
                    foreach (var t in targetId == ElementId.InvalidElementId ? current.ToList() : new List<ElementId> { targetId }) w.RemoveAttachment(t, loc);
                }
                else w.AddAttachment(targetId, loc);
                doc.Regenerate();
                var after = w.get_BoundingBox(null);
                double? zb = before == null ? (double?)null : (loc == AttachmentLocation.Top ? before.Max.Z : before.Min.Z);
                double? za = after == null ? (double?)null : (loc == AttachmentLocation.Top ? after.Max.Z : after.Min.Z);
                var now = w.GetAttachmentIds(loc).Select(x => x.Value).ToList();
                if (!remove && zb != null && za != null && Math.Abs(za.Value - zb.Value) < U.Mm(0.5))
                    c.Warn($"wall {id.Value}: attached to {targetId.Value}, but its {end} did not move ({U.Out(za.Value)}).");
                done.Add(new { wall = id.Value, before = zb is double b1 ? U.Out(b1) : (double?)null, after = za is double a1 ? U.Out(a1) : (double?)null, attachedTo = now });
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) { refused.Add(new { wall = id.Value, reason = ex.Message }); }
        }
        if (done.Count == 0 && refused.Count > 0)
            throw new ArgumentException("No wall was changed: " + string.Join("; ", refused.Take(5).Select(r => Json.Write(r))));
        return new { end, target = targetId == ElementId.InvalidElementId ? (long?)null : targetId.Value, attached = remove ? 0 : done.Count, removed = remove ? done.Count : 0, walls = done, refused };
    }
#endif

    // ---------------------------------------------------------------- trusses

    /// <summary>Trusses of a loaded truss type along lines on a level.</summary>
    private static object TrussCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var type = Find.Symbol(doc, NeedStr(p, "type"), BuiltInCategory.OST_Truss);
        var level = Find.NeedLevel(doc, p);
        double z = level.ProjectElevation + U.Len(p, "offset", 0);
        if (!type.IsActive) { type.Activate(); doc.Regenerate(); }
        var plane = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, z)));
        var ids = new List<long>();
        foreach (var (seg, i) in ObjList(p, "lines", 500).Select((o, i) => (o, i)))
        {
            var a = U.NeedPt(seg, "start", z); var b = U.NeedPt(seg, "end", z);
            var line = U.Segment(new XYZ(a.X, a.Y, z), new XYZ(b.X, b.Y, z), $"lines item {i + 1}");
            var t = RStruct.Truss.Create(doc, type.Id, plane.Id, line);
            if (Dbl(p, "height") != null) c.SetBuiltin(t, "TRUSS_HEIGHT", U.Len(p, "height", 0));
            ids.Add(t.Id.Value);
        }
        return new { created = ids.Count, type = Find.TypeLabel(type), level = level.Name, ids };
    }

    // ---------------------------------------------------------------- DirectShape markers and shapes

    private const string AppId = "RevitMcpBridge";

    /// <summary>
    /// DirectShape elements: spheres or cubes at points (clash points from link_clashes / find_overlaps, issues), boxes by
    /// min / max corners, or a triangle mesh (vertices + faces, e.g. from an IFC or survey shape). Named so they can be
    /// found and replaced; category default Generic Models.
    /// </summary>
    private static object MarkerCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = Str(p, "name") ?? "Claude marker";
        var cat = Has(p, "category") ? Find.Cat(doc, NeedStr(p, "category")) : BuiltInCategory.OST_GenericModel;
        var catId = new ElementId(cat);
        if (!DirectShape.IsValidCategoryId(catId, doc)) throw new ArgumentException($"DirectShape cannot use the category {cat}.");
        string shape = Choice(p, "shape", "sphere", "sphere", "cube");
        double size = U.LenMm(p, "size", 300);
        if (size <= 0) throw new ArgumentException("size must be positive.");
        string comment = Str(p, "comment");
        int given = new[] { "points", "boxes", "mesh" }.Count(k => Has(p, k));
        if (given != 1) throw new ArgumentException("Give one of: points (markers), boxes ({min, max}), mesh ({vertices, faces}).");

        int replaced = 0;
        if (Flag(p, "replace", false))
        {
            var old = new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>()
                .Where(d => d.ApplicationId == AppId && d.ApplicationDataId == name).Select(d => d.Id).ToList();
            if (old.Count > 0) { doc.Delete(old); replaced = old.Count; }
        }

        var ids = new List<long>();
        DirectShape Make(IList<GeometryObject> geo, string label)
        {
            var ds = DirectShape.CreateElement(doc, catId);
            ds.ApplicationId = AppId; ds.ApplicationDataId = name;
            ds.SetShape(geo);
            ds.SetName(label);
            if (comment != null) c.SetBuiltinText(ds, "ALL_MODEL_INSTANCE_COMMENTS", comment);
            ids.Add(ds.Id.Value);
            return ds;
        }

        if (Has(p, "points"))
        {
            double z0 = Has(p, "level") ? Find.NeedLevel(doc, p).ProjectElevation : 0;
            var items = NeedArr(p, "points", 5000);
            for (int i = 0; i < items.Count; i++)
            {
                object v = items[i];
                string label = $"{name} {i + 1}";
                if (v is Obj o)   // an item of a clash list: {point | where | at, label?}
                {
                    label = Str(o, "label") ?? label;
                    v = o.TryGetValue("point", out var pv) ? pv : o.TryGetValue("where", out var wv) ? wv : o.TryGetValue("at", out var av) ? av
                        : throw new ArgumentException($"points item {i + 1}: an object needs point (or where / at).");
                }
                var pt = U.Pt(v, $"points item {i + 1}", z0);
                Make(new List<GeometryObject> { shape == "sphere" ? Sphere(pt, size / 2) : Box(pt - new XYZ(size, size, size) / 2, pt + new XYZ(size, size, size) / 2) }, label);
            }
        }
        else if (Has(p, "boxes"))
        {
            foreach (var (b, i) in ObjList(p, "boxes", 2000).Select((o, i) => (o, i)))
            {
                var a = U.NeedPt(b, "min"); var d = U.NeedPt(b, "max");
                var lo = new XYZ(Math.Min(a.X, d.X), Math.Min(a.Y, d.Y), Math.Min(a.Z, d.Z));
                var hi = new XYZ(Math.Max(a.X, d.X), Math.Max(a.Y, d.Y), Math.Max(a.Z, d.Z));
                if (hi.X - lo.X < 1e-4 || hi.Y - lo.Y < 1e-4 || hi.Z - lo.Z < 1e-4) throw new ArgumentException($"boxes item {i + 1} is flat.");
                Make(new List<GeometryObject> { Box(lo, hi) }, Str(b, "label") ?? $"{name} {i + 1}");
            }
        }
        else
        {
            var m = Sub(p, "mesh");
            var verts = NeedArr(m, "vertices", 200000).Select((v, i) => U.Pt(v, $"mesh vertex {i + 1}")).ToList();
            var faces = NeedArr(m, "faces", 400000);
            var tsb = new TessellatedShapeBuilder { Target = TessellatedShapeBuilderTarget.AnyGeometry, Fallback = TessellatedShapeBuilderFallback.Mesh };
            tsb.OpenConnectedFaceSet(Flag(m, "closed", true));
            int bad = 0;
            foreach (var (f, i) in faces.Select((f, i) => (f, i)))
            {
                if (!(f is List<object> l) || l.Count < 3) throw new ArgumentException($"mesh face {i + 1}: a list of 3 or more vertex indexes (0-based).");
                var loop = l.Select(x => { int k = IntegerValue(Number(x, "vertex index"), "vertex index"); if (k < 0 || k >= verts.Count) throw new ArgumentException($"mesh face {i + 1}: vertex {k} does not exist."); return verts[k]; }).ToList();
                var tf = new TessellatedFace(loop, ElementId.InvalidElementId);
                if (!tsb.DoesFaceHaveEnoughLoopsAndVertices(tf)) { bad++; continue; }
                tsb.AddFace(tf);
            }
            tsb.CloseConnectedFaceSet();
            tsb.Build();
            var res = tsb.GetBuildResult();
            if (res.Outcome == TessellatedShapeBuilderOutcome.Nothing) throw new ArgumentException("Revit made no geometry from this mesh.");
            Make(res.GetGeometricalObjects(), Str(m, "label") ?? name);
            if (bad > 0) c.Warn($"{bad} degenerate mesh faces were skipped.");
            if (res.Outcome != TessellatedShapeBuilderOutcome.Solid) c.Warn($"the mesh was built as {res.Outcome} (not a closed solid): it shows but does not cut or schedule volume.");
        }
        return new { created = ids.Count, replaced, name, category = cat.ToString(), shape = Has(p, "points") ? shape : Has(p, "boxes") ? "box" : "mesh", ids };
    }

    private static Solid Sphere(XYZ center, double r)
    {
        var frame = new Frame(center, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ);
        var top = center + XYZ.BasisZ * r; var bottom = center - XYZ.BasisZ * r;
        var loop = new CurveLoop();
        loop.Append(Arc.Create(top, bottom, center + XYZ.BasisX * r));
        loop.Append(Line.CreateBound(bottom, top));
        return GeometryCreationUtilities.CreateRevolvedGeometry(frame, new List<CurveLoop> { loop }, 0, 2 * Math.PI);
    }

    private static Solid Box(XYZ lo, XYZ hi)
    {
        var a = new XYZ(lo.X, lo.Y, lo.Z); var b = new XYZ(hi.X, lo.Y, lo.Z); var cc = new XYZ(hi.X, hi.Y, lo.Z); var d = new XYZ(lo.X, hi.Y, lo.Z);
        var loop = CurveLoop.Create(new List<Curve> { Line.CreateBound(a, b), Line.CreateBound(b, cc), Line.CreateBound(cc, d), Line.CreateBound(d, a) });
        return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, hi.Z - lo.Z);
    }
}
