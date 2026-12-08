namespace RevitMcpBridge;

/// <summary>0.42.0: re-slope existing straight pipes / ducts (a drainage run, a sloped duct) at the engineer's slope. The runs
/// are given in flow order; the first one's upstream end keeps its height (or takes start_elevation) and every later end falls by
/// the slope times the plan distance along the path. Connected fittings follow; the result reports which connections held.</summary>
internal static class MepSlopeOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["mep_slope_set"] = SlopeSet;
    }

    private static double Plan(XYZ a, XYZ b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

    private static List<Connector> Ends(MEPCurve m) =>
        m.ConnectorManager.Connectors.Cast<Connector>().Where(x => x.ConnectorType == ConnectorType.End).ToList();

    private static IEnumerable<Connector> Peers(Connector end) =>
        end.AllRefs.Cast<Connector>().Where(r => r.ConnectorType == ConnectorType.End && r.Domain == end.Domain
                                            && r.Owner.Id != end.Owner.Id && end.IsConnectedTo(r));

    // Walk fittings only. A path through an unlisted pipe or duct belongs to a different run sequence.
    private static bool LeadsTo(Connector from, Connector target)
    {
        var pending = new Queue<Connector>();
        var fittings = new HashSet<ElementId>();
        pending.Enqueue(from);
        while (pending.Count > 0)
            foreach (var peer in Peers(pending.Dequeue()))
            {
                if (peer.Owner.Id == target.Owner.Id && peer.Id == target.Id) return true;
                if (peer.Owner is not FamilyInstance fi || fi.MEPModel?.ConnectorManager == null) continue;
                long? cat = fi.Category?.Id.Value;
                if (cat != (long)BuiltInCategory.OST_PipeFitting && cat != (long)BuiltInCategory.OST_DuctFitting
                    && cat != (long)BuiltInCategory.OST_PipeAccessory && cat != (long)BuiltInCategory.OST_DuctAccessory) continue;
                if (!fittings.Add(fi.Id)) continue;
                if (fittings.Count > 64) throw new ArgumentException("Could not verify the path within 64 fittings and accessories. Supply a shorter chain.");
                foreach (Connector end in fi.MEPModel.ConnectorManager.Connectors)
                    if (end.ConnectorType == ConnectorType.End && end.Domain == from.Domain && end.Id != peer.Id)
                        pending.Enqueue(end);
            }
        return false;
    }

    private static HashSet<(int end, long owner, int peer)> Connections(MEPCurve m) =>
        new HashSet<(int, long, int)>(Ends(m).SelectMany(end => Peers(end).Select(r => (end.Id, r.Owner.Id.Value, r.Id))));

    private static double SlopePct(Line l)
    {
        XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1);
        double pl = Plan(a, b);
        return pl < 1e-9 ? double.PositiveInfinity : Math.Abs(b.Z - a.Z) / pl * 100;
    }

    private static object SlopeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var ids = Ids(p, "ids", 500);
        if (ids.Distinct().Count() != ids.Count) throw new ArgumentException("Give each run ID only once.");
        double slope = Dbl(p, "slope") ?? throw new ArgumentException("Give slope: percent, the engineer's (2 = 2 %); negative rises along the path.");
        if (Math.Abs(slope) > 100) throw new ArgumentException("slope is a percent; more than 100 % (45 degrees) is not a slope run.");
        bool reverse = Flag(p, "reverse", false);
        if (reverse && ids.Count > 1) throw new ArgumentException("reverse applies to a single run. Reverse the ID order for a chain.");

        var runs = new List<(MEPCurve m, Line l, List<Connector> ends)>();
        foreach (var id in ids)
        {
            var el = c.Editable(Find.Elem(doc, id));
            if (el is not MEPCurve m || (m is not Autodesk.Revit.DB.Plumbing.Pipe && m is not Autodesk.Revit.DB.Mechanical.Duct)
                || m.Location is not LocationCurve lc || lc.Curve is not Line ln)
                throw new ArgumentException($"Element {id.Value} is not a straight pipe or duct (fittings follow the runs; give the runs only).");
            if (Plan(ln.GetEndPoint(0), ln.GetEndPoint(1)) < U.Mm(1))
                throw new ArgumentException($"Element {id.Value} is vertical; leave risers out of a slope run.");
            var ends = Ends(m).OrderBy(x => x.Origin.DistanceTo(ln.GetEndPoint(0))).ToList();
            if (ends.Count != 2) throw new ArgumentException($"Run {id.Value} needs exactly two physical ends.");
            runs.Add((m, ln, ends));
        }

        var flipped = new bool[runs.Count];
        flipped[0] = reverse;
        for (int i = 1; i < runs.Count; i++)
        {
            var matches = (from a in Enumerable.Range(0, 2) from b in Enumerable.Range(0, 2)
                           where LeadsTo(runs[i - 1].ends[a], runs[i].ends[b]) select (a, b)).ToList();
            if (matches.Count != 1 || (i > 1 && flipped[i - 1] != (matches[0].a == 0)))
                throw new ArgumentException($"Runs {runs[i - 1].m.Id.Value} and {runs[i].m.Id.Value} must continue one unambiguous connected path in flow order.");
            flipped[i - 1] = matches[0].a == 0;
            flipped[i] = matches[0].b == 1;
        }
        var oriented = new List<(MEPCurve m, XYZ up, XYZ down, bool flipped)>();
        for (int i = 0; i < runs.Count; i++)
        {
            XYZ a = runs[i].l.GetEndPoint(0), b = runs[i].l.GetEndPoint(1);
            bool flip = flipped[i];
            oriented.Add((runs[i].m, flip ? b : a, flip ? a : b, flip));
            if (i > 0 && Plan(oriented[i].up, oriented[i - 1].down) > U.Mm(3000))
                throw new ArgumentException($"Run {runs[i].m.Id.Value} does not continue run {runs[i - 1].m.Id.Value} (its nearest end is more than 3 m away): give the runs in flow order along one path.");
        }

        var first = oriented[0];
        double z0 = first.up.Z;
        if (Dbl(p, "start_elevation") is double se)
        {
            var lv = first.m.ReferenceLevel ?? throw new ArgumentException("start_elevation needs the first run's reference level, and it has none.");
            z0 = lv.ProjectElevation + U.In(se);
        }

        // Moving the upstream end itself (start_elevation) only works when what it is connected to can follow.
        if (Math.Abs(z0 - first.up.Z) > U.Mm(1))
        {
            var upConn = first.m.ConnectorManager.Connectors.Cast<Connector>()
                .Where(x => x.ConnectorType == ConnectorType.End && x.IsConnected && x.Origin.DistanceTo(first.up) < U.Mm(50)).ToList();
            if (upConn.Count > 0)
                c.Warn($"start_elevation moves the connected upstream end of run {first.m.Id.Value} by {U.Out(z0 - first.up.Z)}: Revit keeps the " +
                       "connection only if the fitting and the run beyond it can follow; if it cannot, the whole edit is refused " +
                       "(revitErrors: 'can no longer keep the connectivity'). Include the upstream runs in ids, or leave start_elevation out.");
        }

        var before = oriented.Select(o => new { slope = SlopePct((Line)((LocationCurve)o.m.Location).Curve), peers = Connections(o.m) }).ToList();
        double s = slope / 100, d = 0;
        XYZ lastDown = null;
        var rows = new List<Obj>();
        var targets = new List<(double up, double down)>();
        for (int i = 0; i < oriented.Count; i++)
        {
            var o = oriented[i];
            if (lastDown != null) d += Plan(lastDown, o.up);
            double zUp = z0 - s * d;
            d += Plan(o.up, o.down);
            targets.Add((zUp, z0 - s * d));
            lastDown = o.down;
        }
        // Set each run's line; Revit moves the fittings between them. (0.43.0 tested moving the fittings instead: Revit 2027
        // translates the connected runs with them and the slope does not change, so the run lines are set on both versions.)
        for (int i = 0; i < oriented.Count; i++)
        {
            var o = oriented[i];
            XYZ up = new XYZ(o.up.X, o.up.Y, targets[i].up), down = new XYZ(o.down.X, o.down.Y, targets[i].down);
            var lc = (LocationCurve)o.m.Location;
            try { lc.Curve = o.flipped ? Line.CreateBound(down, up) : Line.CreateBound(up, down); }
            catch (Exception ex) { throw new InvalidOperationException($"Revit refused to move run {o.m.Id.Value}: {ex.Message}"); }
        }
        doc.Regenerate();

        int lost = 0;
        for (int i = 0; i < oriented.Count; i++)
        {
            var m = oriented[i].m;
            var ln = (Line)((LocationCurve)m.Location).Curve;
            var peers = Connections(m);
            int lostHere = before[i].peers.Except(peers).Count();
            lost += lostHere;
            XYZ up = oriented[i].flipped ? ln.GetEndPoint(1) : ln.GetEndPoint(0), down = oriented[i].flipped ? ln.GetEndPoint(0) : ln.GetEndPoint(1);
            rows.Add(new Obj
            {
                ["id"] = m.Id.Value, ["slopeBeforePercent"] = Math.Round(before[i].slope, 3), ["slopeAfterPercent"] = Math.Round(SlopePct(ln), 3),
                ["upstreamZ"] = U.Out(up.Z), ["downstreamZ"] = U.Out(down.Z),
                ["connectedEnds"] = peers.Select(x => x.end).Distinct().Count(),
                ["connectedEndsBefore"] = before[i].peers.Select(x => x.end).Distinct().Count(), ["lostConnections"] = lostHere,
            });
        }
        if (lost > 0)
            c.Warn($"{lost} original run-end connections changed. Inspect mep_connectivity before continuing.");
        return new
        {
            runs = rows.Count, slopePercent = slope, startZ = U.Out(z0), fallTotal = U.Out(s * d), pathLength = U.Out(d), lostConnections = lost, items = rows,
            note = "The slope is the engineer's. Heights are from the internal origin; the first run's upstream end keeps its height unless start_elevation " +
                   "(from its reference level) is given. Revit can move connected elements when it maintains constraints.",
        };
    }
}
