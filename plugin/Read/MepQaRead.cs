namespace RevitMcpBridge;

/// <summary>
/// 0.42.0 reads for MEP review: sprinklers (count, system, level, connected, flow set or not) and hosting
/// (hosted families whose host is gone, or that sit on a linked model). Host or a loaded link. Reads only; nothing is
/// designed or checked against a code: spacing, coverage and flows are the engineer's.
/// </summary>
internal static class MepQaRead
{
    private static ConnectorManager Connectors(Element e) =>
        e is MEPCurve c ? c.ConnectorManager : e is FamilyInstance fi ? fi.MEPModel?.ConnectorManager : null;

    private static string S(Element e, string bip) { var p = Find.Builtin(e, bip); return p == null || !p.HasValue ? null : p.AsString() ?? p.AsValueString(); }

    private static List<object> Count(IEnumerable<string> keys) =>
        keys.GroupBy(k => k ?? "(none)").OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => (object)new { key = g.Key, count = g.Count() }).ToList();

    // ---------------------------------------------------------------- sprinklers

    public static object Sprinklers(Rc rc, Obj p)
    {
        var doc = LinkScope.DocOf(rc.Doc, p, out var link);
        int limit = Int(p, "limit", 200, 1, 5000);
        string system = Str(p, "system");
        bool problemsOnly = Flag(p, "problems_only", false);
        var cats = new List<BuiltInCategory> { BuiltInCategory.OST_Sprinklers };
        var all = Find.Scope(doc, p, cats);

        var rows = new List<Obj>();
        var sysKeys = new List<string>(); var levelKeys = new List<string>(); var typeKeys = new List<string>();
        int open = 0, noSystem = 0, noFlow = 0, inScope = 0, matching = 0;
        foreach (var e in all)
        {
            string sys = S(e, "RBS_SYSTEM_NAME_PARAM");
            if (system != null && !string.Equals(sys, system, StringComparison.OrdinalIgnoreCase)) continue;
            inScope++;
            int conns = 0, connected = 0; double flow = 0; bool anyFlow = false;
            var cm = Connectors(e);
            if (cm != null)
                foreach (Connector c in cm.Connectors)
                {
                    if (c.ConnectorType != ConnectorType.End || c.Domain != Domain.DomainPiping) continue;
                    conns++;
                    if (c.IsConnected) connected++;
                    try { if (c.Flow > 0) { anyFlow = true; flow += c.Flow; } } catch { /* no flow on this connector */ }
                }
            bool isOpen = conns > 0 && connected < conns, inNoSystem = string.IsNullOrEmpty(sys);
            if (isOpen) open++;
            if (inNoSystem) noSystem++;
            if (!anyFlow) noFlow++;
            string lvl = Describe.LevelName(doc, e);
            sysKeys.Add(sys); levelKeys.Add(lvl); typeKeys.Add(Describe.TypeLabel(doc, e));
            bool problem = isOpen || inNoSystem || !anyFlow;
            if (problemsOnly && !problem) continue;
            matching++;
            if (rows.Count < limit)
            {
                var elev = Find.Builtin(e, "INSTANCE_ELEVATION_PARAM");
                rows.Add(new Obj
                {
                    ["id"] = e.Id.Value, ["type"] = Describe.TypeLabel(doc, e), ["level"] = lvl, ["system"] = sys,
                    ["elevationFromLevel"] = elev != null && elev.HasValue ? U.Out(elev.AsDouble()) : (double?)null,
                    ["connected"] = conns == 0 ? (bool?)null : connected == conns,
                    ["flowLps"] = anyFlow ? Math.Round(UnitUtils.ConvertFromInternalUnits(flow, UnitTypeId.LitersPerSecond), 3) : (double?)null,
                    ["location"] = Describe.Location(e, link?.Tf),
                });
            }
        }
        return new
        {
            model = doc.Title, link = link?.Info(), units = U.Name, sprinklers = inScope,
            openConnections = open, inNoSystem = noSystem, withoutFlow = noFlow,
            bySystem = Count(sysKeys), byLevel = Count(levelKeys), byType = Count(typeKeys),
            rows, truncated = matching > rows.Count,
            note = "connected: every piping connector of the head is joined. flowLps: the flow on its connectors as the family / engineer set it " +
                   "(Revit computes fire protection flows from these). Spacing, coverage and hydraulics are the engineer's; nothing is checked against a code.",
        };
    }

    // ---------------------------------------------------------------- hosting

    public static object HostingCheck(Rc rc, Obj p)
    {
        var doc = LinkScope.DocOf(rc.Doc, p, out var link);
        int limit = Int(p, "limit", 200, 1, 5000);
        var cats = Has(p, "category") ? Find.Cats(doc, p, "category") : null;
        IEnumerable<Element> scope;
        if (cats != null) scope = Find.Scope(doc, p, cats);
        else
        {
            var level = Has(p, "level") ? Find.LevelOf(doc, Ref(p, "level")).Name : null;
            var col = Has(p, "view") ? new FilteredElementCollector(doc, Find.ViewOf(doc, Ref(p, "view")).Id) : new FilteredElementCollector(doc);
            scope = col.OfClass(typeof(FamilyInstance)).WhereElementIsNotElementType()
                       .Where(e => level == null || Describe.LevelName(doc, e) == level);
        }

        var orphans = new List<Obj>(); var onLinks = new List<Obj>();
        var orphanCats = new List<string>(); var orphanTypes = new List<string>(); var orphanLevels = new List<string>();
        var linkKeys = new List<string>();
        int orphanCount = 0, onLinkCount = 0, unloadedCount = 0, checkedCount = 0;
        foreach (var e in scope)
        {
            if (e is not FamilyInstance fi || fi.Symbol?.Family == null) continue;
            var placement = fi.Symbol.Family.FamilyPlacementType;
            bool hostedKind = placement == FamilyPlacementType.WorkPlaneBased || placement == FamilyPlacementType.OneLevelBasedHosted;
            if (!hostedKind) continue;
            checkedCount++;
            var host = fi.Host;
            string hostParam = S(fi, "INSTANCE_FREE_HOST_PARAM");
            bool orphan = host == null && (placement == FamilyPlacementType.OneLevelBasedHosted || fi.HostFace == null)
                          && fi.SuperComponent == null;
            if (orphan)
            {
                orphanCount++;
                string cat = fi.Category?.Name, type = Describe.TypeLabel(doc, fi), lvl = Describe.LevelName(doc, fi);
                orphanCats.Add(cat); orphanTypes.Add(type); orphanLevels.Add(lvl);
                if (orphans.Count < limit)
                    orphans.Add(new Obj { ["id"] = fi.Id.Value, ["category"] = cat, ["type"] = type, ["level"] = lvl, ["hostParameter"] = hostParam,
                                          ["placement"] = placement.ToString(), ["location"] = Describe.Location(fi, link?.Tf) });
            }
            else if (host is RevitLinkInstance li)
            {
                onLinkCount++;
                var ld = li.GetLinkDocument();
                string key = (doc.GetElement(li.GetTypeId()) as ElementType)?.Name ?? li.Name;
                linkKeys.Add(key + (ld == null ? " (not loaded)" : ""));
                if (ld == null) unloadedCount++;
                if (onLinks.Count < limit && ld == null)
                    onLinks.Add(new Obj { ["id"] = fi.Id.Value, ["category"] = fi.Category?.Name, ["type"] = Describe.TypeLabel(doc, fi), ["link"] = key, ["linkLoaded"] = false });
            }
        }
        return new
        {
            model = doc.Title, link = link?.Info(), units = U.Name, hostedChecked = checkedCount,
            orphaned = orphanCount, orphanedByCategory = Count(orphanCats), orphanedByLevel = Count(orphanLevels), orphanedByType = Count(orphanTypes).Take(30).ToList(),
            orphanedItems = orphans,
            hostedOnLinks = onLinkCount, hostedOnLinksByLink = Count(linkKeys), onUnloadedLinks = onLinks,
            unloadedLinkItems = unloadedCount, truncated = orphanCount > orphans.Count || unloadedCount > onLinks.Count,
            note = "orphaned: a hosted (wall / ceiling / face) family whose host is gone (Revit shows Host = Orphaned); it stays in place but no longer " +
                   "moves with a host. hostedOnLinks: families on a face of a linked model, which lose that host if the link is unloaded or the face changes. " +
                   "Re-hosting is done in Revit (Pick New Host); this read only lists them.",
        };
    }
}
