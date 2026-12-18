using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace RevitMcpBridge;

/// <summary>
/// Modify-tab tools the bridge lacked: offset, trim / extend, split (with gap), scale, paint, cut geometry,
/// copy to levels (Paste Aligned to selected levels), copy to views, wall join type.
/// </summary>
internal static class ModifyExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["offset"] = Offset;
        ops["trim_extend"] = TrimExtend;
        ops["split"] = Split;
        ops["scale"] = Scale;
        ops["paint"] = Paint;
        ops["cut_geometry"] = CutGeometry;
        ops["copy_to_levels"] = CopyToLevels;
        ops["copy_to_views"] = CopyToViews;
        ops["wall_join_type"] = WallJoinType;
    }

    private const double Tol = 1e-6;

    // ---------------------------------------------------------------- curves of line-based elements

    private static Curve CurveOf(Element e) =>
        e is CurveElement ce ? ce.GeometryCurve : (e.Location as LocationCurve)?.Curve;

    private static Line LineOf(Element e, string what)
    {
        var cv = CurveOf(e) ?? throw new ArgumentException($"{what} {e.Id.Value} ({e.Category?.Name}) is not line-based (wall, beam, brace, pipe, duct, tray, conduit, model or detail line).");
        return cv as Line ?? throw new ArgumentException($"{what} {e.Id.Value} is curved: only straight elements can be used here.");
    }

    private static void SetCurve(Element e, Curve cv)
    {
        if (e is CurveElement ce) ce.SetGeometryCurve(cv, true);
        else ((LocationCurve)e.Location).Curve = cv;
    }

    private static XYZ Flat(XYZ v) => new XYZ(v.X, v.Y, 0);

    /// <summary>Plan intersection of two unbounded lines, as a point on line a (keeps a's slope).</summary>
    private static XYZ Cross(Line a, Line b, string what)
    {
        XYZ p = a.GetEndPoint(0), d = a.GetEndPoint(1) - p, q = b.GetEndPoint(0), e = b.GetEndPoint(1) - q;
        double den = d.X * e.Y - d.Y * e.X;
        if (Flat(d).GetLength() < Tol || Flat(e).GetLength() < Tol) throw new ArgumentException($"{what}: a vertical element has no plan direction.");
        if (Math.Abs(den) < 1e-9 * Flat(d).GetLength() * Flat(e).GetLength()) throw new ArgumentException($"{what}: the two are parallel and never meet.");
        double s = ((q.X - p.X) * e.Y - (q.Y - p.Y) * e.X) / den;
        return p + d * s;
    }

    /// <summary>A boundary to trim or extend to: an element id, or a grid / reference plane / level-free name.</summary>
    private static Line Boundary(Document doc, string spec)
    {
        if (Find.IsId(spec, out var id) && doc.GetElement(id) is Element be)
        {
            if (be is Grid g) return g.Curve as Line ?? throw new ArgumentException($"Grid '{g.Name}' is curved.");
            if (be is ReferencePlane rp) return Line.CreateBound(rp.BubbleEnd, rp.FreeEnd);
            return LineOf(be, "boundary");
        }
        var grid = new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>().FirstOrDefault(x => string.Equals(x.Name, spec, StringComparison.OrdinalIgnoreCase));
        if (grid != null) return grid.Curve as Line ?? throw new ArgumentException($"Grid '{grid.Name}' is curved.");
        var plane = TemplatePlaneOps.PlaneOf(doc, spec);
        return Line.CreateBound(plane.BubbleEnd, plane.FreeEnd);
    }

    /// <summary>The line cut / stretched so one end is at x. Crossing lines keep the side of 'keep' (else the longer part).</summary>
    private static Line To(Line l, XYZ x, XYZ keep, out string action)
    {
        XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1), d = b - a;
        double t = (x - a).DotProduct(d) / d.DotProduct(d);
        bool keepStart;
        if (t >= 1 - 1e-9) { keepStart = true; action = t > 1 + 1e-9 ? "extended" : "unchanged"; }
        else if (t <= 1e-9) { keepStart = false; action = t < -1e-9 ? "extended" : "unchanged"; }
        else
        {
            action = "trimmed";
            keepStart = keep != null ? (Flat(keep - x).DotProduct(Flat(d)) < 0) : t >= 0.5;
        }
        var from = keepStart ? a : b;
        if (from.DistanceTo(x) < 1e-3) throw new ArgumentException("The result would have no length: the boundary passes through the kept end.");
        return keepStart ? Line.CreateBound(a, x) : Line.CreateBound(x, b);
    }

    // ---------------------------------------------------------------- offset

    private static object Offset(EditContext c, Obj p)
    {
        var doc = c.Doc;
        double dist = U.In(NeedDbl(p, "distance"));
        if (Math.Abs(dist) < Tol) throw new ArgumentException("distance must not be zero.");
        bool copy = Flag(p, "copy", true);
        XYZ toward = Has(p, "toward") ? U.NeedPt(p, "toward") : null;
        string side = Str(p, "side");
        if (toward == null && side == null) throw new ArgumentException("Give 'side' (left | right of the element's direction) or 'toward' (a point on the side to offset to).");
        var made = new List<long>();
        var moved = new List<long>();
        foreach (var e in c.Elements(p))
        {
            var cv = CurveOf(e) ?? throw new ArgumentException($"{e.Id.Value} ({e.Category?.Name}) is not line-based.");
            XYZ normal = e is CurveElement ce0 && ce0.SketchPlane != null ? ce0.SketchPlane.GetPlane().Normal : XYZ.BasisZ;
            if (cv is Line ln)
            {
                var dir = ln.Direction;
                var left = normal.CrossProduct(dir);
                if (left.GetLength() < Tol) throw new ArgumentException($"{e.Id.Value} runs along its own plane's normal: no offset direction.");
                left = left.Normalize();
                double sgn = toward != null ? Math.Sign((toward - ln.GetEndPoint(0)).DotProduct(left)) : (string.Equals(side, "right", StringComparison.OrdinalIgnoreCase) ? -1 : 1);
                if (sgn == 0) throw new ArgumentException($"'toward' lies on element {e.Id.Value}'s line: pick a point to one side.");
                var v = left * (sgn * Math.Abs(dist));
                if (copy) made.AddRange(EditContext.Values(ElementTransformUtils.CopyElement(doc, e.Id, v)));
                else { ElementTransformUtils.MoveElement(doc, e.Id, v); moved.Add(e.Id.Value); }
            }
            else if (e is CurveElement ce)
            {
                // arcs and splines: a true offset curve (concentric), drawn as a new line of the same kind
                var o1 = cv.CreateOffset(Math.Abs(dist), normal);
                var o2 = cv.CreateOffset(-Math.Abs(dist), normal);
                Curve off = toward != null ? (o1.Distance(toward) <= o2.Distance(toward) ? o1 : o2)
                          : (string.Equals(side, "right", StringComparison.OrdinalIgnoreCase) ? o2 : o1);
                CurveElement n = ce.ViewSpecific
                    ? doc.Create.NewDetailCurve(doc.GetElement(ce.OwnerViewId) as View, off)
                    : doc.Create.NewModelCurve(off, ce.SketchPlane);
                n.LineStyle = ce.LineStyle;
                made.Add(n.Id.Value);
                if (!copy) { doc.Delete(ce.Id); moved.Add(ce.Id.Value); }
            }
            else throw new ArgumentException($"{e.Id.Value} is curved: offset handles curved model and detail lines, not curved {e.Category?.Name}.");
        }
        return new { copy, created = made, moved = copy ? null : moved, note = copy ? null : "Curved lines are redrawn: their old ids are gone." };
    }

    // ---------------------------------------------------------------- trim / extend

    private static object TrimExtend(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string mode = Choice(p, "mode", "to", "corner", "to");
        var elems = c.Elements(p);
        var keeps = Has(p, "keep") ? U.PtList(p, "keep", 1, elems.Count) : new List<XYZ>();
        var rows = new List<object>();
        if (mode == "corner")
        {
            if (elems.Count != 2) throw new ArgumentException("mode corner needs exactly two ids.");
            Line a = LineOf(elems[0], "element"), b = LineOf(elems[1], "element");
            var xa = Cross(a, b, "corner");
            var xb = Cross(b, a, "corner");
            var na = To(a, xa, keeps.ElementAtOrDefault(0), out var aa);
            var nb = To(b, xb, keeps.ElementAtOrDefault(1), out var ab);
            SetCurve(elems[0], na); SetCurve(elems[1], nb);
            rows.Add(new { id = elems[0].Id.Value, action = aa, length = U.Out(na.Length) });
            rows.Add(new { id = elems[1].Id.Value, action = ab, length = U.Out(nb.Length) });
            if (elems.All(e => e is Wall))
                foreach (var w in elems.Cast<Wall>())
                    for (int i = 0; i < 2; i++) if (!WallUtils.IsWallJoinAllowedAtEnd(w, i)) WallUtils.AllowWallJoinAtEnd(w, i);
        }
        else
        {
            var bound = Boundary(doc, Ref(p, "boundary") ?? throw new ArgumentException("mode to needs 'boundary': an element id, grid name or reference plane name."));
            for (int i = 0; i < elems.Count; i++)
            {
                var l = LineOf(elems[i], "element");
                var x = Cross(l, bound, $"element {elems[i].Id.Value}");
                var nl = To(l, x, keeps.Count == 1 ? keeps[0] : keeps.ElementAtOrDefault(i), out var act);
                SetCurve(elems[i], nl);
                rows.Add(new { id = elems[i].Id.Value, action = act, length = U.Out(nl.Length) });
            }
        }
        return new { mode, items = rows };
    }

    // ---------------------------------------------------------------- split

    private static object Split(EditContext c, Obj p)
    {
        var doc = c.Doc;
        double gap = U.In(Dbl(p, "gap") ?? 0);
        if (gap < 0) throw new ArgumentException("gap cannot be negative.");
        var rows = new List<object>();
        foreach (var e in c.Elements(p, "ids", 500))
        {
            var l = LineOf(e, "element");
            XYZ a = l.GetEndPoint(0), d = l.GetEndPoint(1) - a;
            double len = l.Length;
            // split positions: points projected onto the element, or distances from its start
            var at = new List<double>();
            if (Has(p, "points")) foreach (var pt in U.PtList(p, "points", 1, 200)) at.Add((pt - a).DotProduct(d) / d.DotProduct(d) * len);
            else if (Has(p, "at")) at.AddRange(DblList(p, "at").Select(U.In));
            else if (IntStrict(p, "parts", 0, 0, 200) is int parts && parts >= 2) for (int k = 1; k < parts; k++) at.Add(len * k / parts);
            else throw new ArgumentException("Give points, at (distances from the start) or parts (equal pieces).");
            at = at.Where(s => s > gap / 2 + 1e-3 && s < len - gap / 2 - 1e-3).Distinct().OrderBy(s => s).ToList();
            if (at.Count == 0) throw new ArgumentException($"No split position lies inside element {e.Id.Value} (length {U.Out(len)}).");

            // pipes and ducts with no gap: Revit's own break keeps the system and connectors
            if (gap < Tol && e is MEPCurve mc && (mc is Pipe || mc is Duct))
            {
                var ids = new List<long> { e.Id.Value };
                Element cur = e;
                foreach (var s in at.OrderByDescending(s => s))
                {
                    var pt = a + d.Normalize() * s;
                    var nid = mc is Pipe ? PlumbingUtils.BreakCurve(doc, e.Id, pt) : MechanicalUtils.BreakCurve(doc, e.Id, pt);
                    ids.Add(nid.Value);
                }
                rows.Add(new { id = e.Id.Value, pieces = ids, gap = 0.0, method = "break" });
                continue;
            }

            // pieces between split positions, shortened by half the gap at each cut
            var cuts = new List<(double s0, double s1)>();
            double prev = 0;
            foreach (var s in at) { cuts.Add((prev, s - gap / 2)); prev = s + gap / 2; }
            cuts.Add((prev, len));
            XYZ u = d.Normalize();
            Line Piece((double s0, double s1) r) => Line.CreateBound(a + u * r.s0, a + u * r.s1);
            bool Within(XYZ pt, (double s0, double s1) r) { double s = (pt - a).DotProduct(u); return s >= r.s0 - 1e-6 && s <= r.s1 + 1e-6; }

            var pieces = new List<long> { e.Id.Value };
            var deleted = new List<long>();
            var copies = new List<Element>();
            // copies are made beside the element (an overlapping copy joins the original and holds its ends), then put in place
            var aside = XYZ.BasisZ.CrossProduct(u);
            aside = (aside.GetLength() < Tol ? XYZ.BasisX : aside.Normalize()) * 100;
            for (int k = 1; k < cuts.Count; k++)
            {
                var made = ElementTransformUtils.CopyElement(doc, e.Id, aside * k);
                var main = made.Select(doc.GetElement).FirstOrDefault(x => x.GetType() == e.GetType() && x.GetTypeId() == e.GetTypeId())
                           ?? throw new InvalidOperationException($"Revit did not copy element {e.Id.Value}.");
                copies.Add(main);
            }
            // a wall's doors and windows belong to the piece they stand in
            void DropInserts(Element w, (double, double) r)
            {
                if (!(w is Wall wall)) return;
                foreach (var iid in wall.FindInserts(true, false, false, false))
                    if (doc.GetElement(iid) is FamilyInstance fi && fi.Location is LocationPoint lp && !Within(lp.Point, r))
                    { deleted.Add(iid.Value); doc.Delete(iid); }
            }
            DropInserts(e, cuts[0]);
            for (int k = 0; k < copies.Count; k++) DropInserts(copies[k], cuts[k + 1]);
            var walls = new[] { e }.Concat(copies).OfType<Wall>().ToList();
            var allowed = walls.Count > 0 ? new[] { WallUtils.IsWallJoinAllowedAtEnd((Wall)e, 0), WallUtils.IsWallJoinAllowedAtEnd((Wall)e, 1) } : null;
            foreach (var w in walls) { WallUtils.DisallowWallJoinAtEnd(w, 0); WallUtils.DisallowWallJoinAtEnd(w, 1); }
            SetCurve(e, Piece(cuts[0]));
            for (int k = 0; k < copies.Count; k++) { SetCurve(copies[k], Piece(cuts[k + 1])); pieces.Add(copies[k].Id.Value); }
            if (allowed != null)
            {
                doc.Regenerate();
                var ordered = new[] { e }.Concat(copies).Cast<Wall>().ToList();
                for (int k = 0; k < ordered.Count; k++)
                {
                    // the outer ends keep what the original had; inner ends join their neighbour when there is no gap
                    bool startOk = k == 0 ? allowed[0] : gap < Tol, endOk = k == ordered.Count - 1 ? allowed[1] : gap < Tol;
                    if (startOk) WallUtils.AllowWallJoinAtEnd(ordered[k], 0);
                    if (endOk) WallUtils.AllowWallJoinAtEnd(ordered[k], 1);
                }
            }
            rows.Add(new { id = e.Id.Value, pieces, gap = U.Out(gap), method = "copy", insertsRemovedFromOtherPieces = deleted.Count == 0 ? null : deleted });
        }
        return new { items = rows, note = "Each piece keeps the original's type and parameters. A wall's doors and windows stay only on the piece they stand in." };
    }

    private static List<double> DblList(Obj p, string name)
    {
        if (!(p.TryGetValue(name, out var v) && v is System.Collections.IEnumerable list) || v is string)
            throw new ArgumentException($"'{name}' must be a list of numbers.");
        return list.Cast<object>().Select(x => Convert.ToDouble(x, System.Globalization.CultureInfo.InvariantCulture)).ToList();
    }

    // ---------------------------------------------------------------- scale

    private static object Scale(EditContext c, Obj p)
    {
        double f = NeedDbl(p, "factor");
        if (f <= 0) throw new ArgumentException("factor must be positive.");
        var at = U.NeedPt(p, "center");
        XYZ S(XYZ q) => new XYZ(at.X + (q.X - at.X) * f, at.Y + (q.Y - at.Y) * f, q.Z);
        var done = new List<long>();
        foreach (var e in c.Elements(p))
        {
            var cv = CurveOf(e) ?? throw new ArgumentException($"{e.Id.Value} ({e.Category?.Name}): scale works on lines and line-based elements (as Revit's Scale does on lines and walls).");
            Curve scaled = cv is Line ? Line.CreateBound(S(cv.GetEndPoint(0)), S(cv.GetEndPoint(1)))
                         : cv is Arc ? Arc.Create(S(cv.GetEndPoint(0)), S(cv.GetEndPoint(1)), S(cv.Evaluate(0.5, true)))
                         : throw new ArgumentException($"{e.Id.Value}: only straight and arc lines can be scaled.");
            SetCurve(e, scaled);
            done.Add(e.Id.Value);
        }
        return new { scaled = done.Count, ids = done, factor = f, note = "Scales the element's location line in plan; heights and type sizes are unchanged." };
    }

    // ---------------------------------------------------------------- paint

    private static IEnumerable<PlanarFace> FacesOf(Element e)
    {
        var geo = e.get_Geometry(new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine });
        if (geo == null) yield break;
        foreach (var o in geo)
        {
            IEnumerable<GeometryObject> parts = o is GeometryInstance gi ? gi.GetInstanceGeometry().Cast<GeometryObject>() : new[] { o };
            foreach (var g in parts)
                if (g is Solid s && s.Volume > 0)
                    foreach (Face f in s.Faces) if (f is PlanarFace pf) yield return pf;
        }
    }

    private static object Paint(EditContext c, Obj p)
    {
        var doc = c.Doc;
        bool remove = Flag(p, "remove", false);
        var mat = remove ? null : Materials.Named(doc, NeedStr(p, "material"), "material");
        string which = Choice(p, "faces", "all", "all", "top", "bottom", "sides");
        XYZ near = Has(p, "near") ? U.NeedPt(p, "near") : null;
        var rows = new List<object>();
        foreach (var e in c.Elements(p))
        {
            var faces = FacesOf(e).Where(f =>
                which == "top" ? f.FaceNormal.Z > 0.9 : which == "bottom" ? f.FaceNormal.Z < -0.9 : which == "sides" ? Math.Abs(f.FaceNormal.Z) < 0.1 : true).ToList();
            if (near != null) faces = faces.OrderBy(f => f.Project(near)?.Distance ?? double.MaxValue).Take(1).ToList();
            int ok = 0; string why = null;
            foreach (var f in faces)
            {
                try { if (remove) { if (doc.IsPainted(e.Id, f)) { doc.RemovePaint(e.Id, f); ok++; } } else { doc.Paint(e.Id, f, mat.Id); ok++; } }
                catch (Exception ex) { why = ex.Message; }
            }
            rows.Add(new { id = e.Id.Value, faces = ok, of = faces.Count, error = ok == 0 ? why ?? (faces.Count == 0 ? "no matching planar face" : null) : null });
        }
        if (rows.All(r => (int)r.GetType().GetProperty("faces").GetValue(r) == 0))
            throw new InvalidOperationException((remove ? "Nothing was unpainted: " : "Nothing could be painted: ") + Json.Write(rows));
        return new { material = mat?.Name, remove, items = rows };
    }

    // ---------------------------------------------------------------- cut geometry

    private static object CutGeometry(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var cutter = Find.Elem(doc, new ElementId((long)NeedDbl(p, "cutter")));
        bool uncut = Flag(p, "uncut", false);
        var rows = new List<object>();
        foreach (var e in c.Elements(p))
        {
            string how = null, error = null;
            try
            {
                bool voidCut = cutter is FamilyInstance && InstanceVoidCutUtils.CanBeCutWithVoid(e) && InstanceVoidCutUtils.IsVoidInstanceCuttingElement(cutter);
                if (uncut)
                {
                    if (voidCut && InstanceVoidCutUtils.InstanceVoidCutExists(e, cutter)) { InstanceVoidCutUtils.RemoveInstanceVoidCut(doc, e, cutter); how = "void"; }
                    else { bool firstCuts = false; if (SolidSolidCutUtils.CutExistsBetweenElements(e, cutter, out firstCuts)) { SolidSolidCutUtils.RemoveCutBetweenSolids(doc, e, cutter); how = "solid"; } else error = "no cut between them"; }
                }
                else if (voidCut) { InstanceVoidCutUtils.AddInstanceVoidCut(doc, e, cutter); how = "void"; }
                else
                {
                    var reason = CutFailureReason.CutAllowed;
                    if (!SolidSolidCutUtils.CanElementCutElement(cutter, e, out reason)) error = "Revit refuses: " + reason;
                    else { SolidSolidCutUtils.AddCutBetweenSolids(doc, e, cutter); how = "solid"; }
                }
            }
            catch (Exception ex) { error = ex.Message; }
            rows.Add(new { id = e.Id.Value, cut = how, error });
        }
        if (rows.All(r => r.GetType().GetProperty("cut").GetValue(r) == null))
            throw new InvalidOperationException("No element was " + (uncut ? "uncut" : "cut") + ": " + Json.Write(rows));
        return new { cutter = cutter.Id.Value, uncut, items = rows };
    }

    // ---------------------------------------------------------------- copy to levels (Paste Aligned > Selected Levels)

    private static readonly (BuiltInParameter level, BuiltInParameter[] offsets)[] LevelPairs =
    {
        // tops first, so a base never ends above its top while moving
        (BuiltInParameter.WALL_HEIGHT_TYPE, new[] { BuiltInParameter.WALL_TOP_OFFSET }),
        (BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, new[] { BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM }),
        (BuiltInParameter.WALL_BASE_CONSTRAINT, new[] { BuiltInParameter.WALL_BASE_OFFSET }),
        (BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, new[] { BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM }),
        (BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM, new[] { BuiltInParameter.STRUCTURAL_BEAM_END0_ELEVATION, BuiltInParameter.STRUCTURAL_BEAM_END1_ELEVATION }),
        (BuiltInParameter.FAMILY_LEVEL_PARAM, new[] { BuiltInParameter.INSTANCE_ELEVATION_PARAM, BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM }),
        (BuiltInParameter.ROOF_BASE_LEVEL_PARAM, new[] { BuiltInParameter.ROOF_LEVEL_OFFSET_PARAM }),
        (BuiltInParameter.RBS_START_LEVEL_PARAM, new[] { BuiltInParameter.RBS_OFFSET_PARAM }),
        (BuiltInParameter.LEVEL_PARAM, new[] { BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM }),
    };

    private static double? Z(Element e) => e.get_BoundingBox(null)?.Min.Z;

    /// <summary>Moves a copied element's level references up by delta, keeping where it is (so it sits on the new levels with its old offsets).</summary>
    private static List<string> Relevel(Document doc, Element e, double delta, List<Level> levels)
    {
        var done = new List<string>();
        if (e is FamilyInstance fi && fi.Host is Element h && !(h is Level)) return done;   // hosted: follows its host
        foreach (var (lp, offs) in LevelPairs)
        {
            var prm = e.get_Parameter(lp);
            if (prm == null || prm.IsReadOnly || prm.StorageType != StorageType.ElementId) continue;
            if (!(doc.GetElement(prm.AsElementId()) is Level l0)) continue;
            var lt = levels.FirstOrDefault(l => Math.Abs(l.Elevation - (l0.Elevation + delta)) < 1e-4);
            if (lt == null || lt.Id == l0.Id) continue;
            double? z0 = Z(e);
            try { prm.Set(lt.Id); } catch { continue; }
            doc.Regenerate();
            double? z1 = Z(e);
            if (z0 is double a && z1 is double b && Math.Abs(b - a) > 1e-6)
                foreach (var ob in offs)
                {
                    var op = e.get_Parameter(ob);
                    if (op == null || op.IsReadOnly || op.StorageType != StorageType.Double) continue;
                    op.Set(op.AsDouble() - (b - a));
                }
            done.Add(LabelUtils.GetLabelFor(lp));
        }
        return done;
    }

    private static object CopyToLevels(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var elems = c.Elements(p);
        if (elems.Any(e => e.ViewSpecific)) throw new ArgumentException("View-specific elements (text, tags, detail items) go with copy_to_views.");
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
        Level from = Has(p, "from_level") ? Find.LevelOf(doc, Str(p, "from_level"))
                   : doc.GetElement(elems.Select(e => e.LevelId).FirstOrDefault(id => id != null && id != ElementId.InvalidElementId) ?? ElementId.InvalidElementId) as Level
                     ?? throw new ArgumentException("Cannot tell which level the elements are on: give from_level.");
        var targets = StrList(p, "levels", 200).Select(n => Find.LevelOf(doc, n)).ToList();
        var ids = elems.Select(e => e.Id).ToList();
        var rows = new List<object>();
        foreach (var lt in targets)
        {
            if (lt.Id == from.Id) throw new ArgumentException($"'{lt.Name}' is the source level.");
            double delta = lt.Elevation - from.Elevation;
            var made = ElementTransformUtils.CopyElements(doc, ids, new XYZ(0, 0, delta));
            var relevelled = new SortedDictionary<string, int>();
            foreach (var nid in made)
            {
                var ne = doc.GetElement(nid);
                if (ne == null) continue;
                foreach (var k in Relevel(doc, ne, delta, levels)) relevelled[k] = relevelled.TryGetValue(k, out int n) ? n + 1 : 1;
            }
            rows.Add(new { level = lt.Name, created = made.Count, ids = EditContext.Values(made), relevelled });
        }
        return new { from = from.Name, items = rows,
                     note = "Copies sit on the target levels with the original offsets (as Paste Aligned to Selected Levels). An element whose matching level does not exist keeps its original level with a bigger offset." };
    }

    // ---------------------------------------------------------------- copy to views (Paste Aligned > Selected Views)

    private static object CopyToViews(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var elems = c.Elements(p);
        var notSpecific = elems.Where(e => !e.ViewSpecific).Select(e => e.Id.Value).ToList();
        if (notSpecific.Count > 0) throw new ArgumentException($"Only view-specific elements (text, tags, dimensions, detail lines and components, regions) copy between views; not {string.Join(", ", notSpecific.Take(10))}. Use copy_to_levels for model elements.");
        var targets = StrList(p, "views", 500).Select(v => Find.ViewOf(doc, v)).ToList();
        var rows = new List<object>();
        foreach (var grp in elems.GroupBy(e => e.OwnerViewId))
        {
            var src = doc.GetElement(grp.Key) as View;
            foreach (var tv in targets)
            {
                if (tv.Id == src.Id) continue;
                try
                {
                    var made = ElementTransformUtils.CopyElements(src, grp.Select(e => e.Id).ToList(), tv, Transform.Identity, new CopyPasteOptions());
                    rows.Add(new { from = src.Name, to = tv.Name, created = made.Count, ids = EditContext.Values(made) });
                }
                catch (Exception ex) { rows.Add(new { from = src.Name, to = tv.Name, created = 0, error = ex.Message }); }
            }
        }
        return new { items = rows };
    }

    // ---------------------------------------------------------------- wall join type

    private static object WallJoinType(EditContext c, Obj p)
    {
        string t = Choice(p, "join", "miter", "butt", "miter", "square_off");
        var jt = t == "miter" ? JoinType.Miter : t == "square_off" ? JoinType.SquareOff : JoinType.Abut;
        string end = Choice(p, "end", "both", "start", "end", "both");
        var ends = end == "both" ? new[] { 0, 1 } : end == "start" ? new[] { 0 } : new[] { 1 };
        var rows = new List<object>();
        foreach (var e in c.Elements(p))
        {
            if (!(e is Wall w) || !(w.Location is LocationCurve lc)) throw new ArgumentException($"{e.Id.Value} is not a wall.");
            var set = new List<string>();
            foreach (int i in ends)
            {
                if (lc.get_ElementsAtJoin(i).Size < 2) continue;   // only the wall itself: no join at this end
                try { lc.set_JoinType(i, jt); set.Add(i == 0 ? "start" : "end"); } catch (Exception ex) { set.Add((i == 0 ? "start" : "end") + ": " + ex.Message); }
            }
            rows.Add(new { id = e.Id.Value, ends = set });
        }
        return new { join = t, items = rows, note = "Only ends where walls actually join can change; a square-off or miter needs two walls at the corner." };
    }
}
