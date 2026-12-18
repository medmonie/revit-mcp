namespace RevitMcpBridge;

/// <summary>Reads for gaps G21, G22: a curtain wall's (or system's) panels and mullions, and wall types' layer wrapping
/// and priorities.</summary>
internal static class CurtainWallRead
{
    public static object CurtainLayout(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var host = Find.Elem(doc, NeedId(p, "host"));
        var grids = new List<CurtainGrid>();
        if (host is CurtainSystem cs) foreach (CurtainGrid g in cs.CurtainGrids) grids.Add(g); else grids.Add(CurtainWallOps.GridOf(host));
        var panels = new List<object>();
        var mullions = new List<object>();
        foreach (var g in grids)
        {
            foreach (var id in g.GetPanelIds())
            {
                var e = doc.GetElement(id);
                // a panel changed to a wall type keeps its Panel; the wall shown instead is its host panel
                if (e is Panel pn && pn.FindHostPanel() is ElementId hp && hp != ElementId.InvalidElementId && doc.GetElement(hp) is Wall hw) { e = hw; }
                panels.Add(new { id = e?.Id.Value ?? id.Value, type = e == null ? null : Find.TypeLabel((ElementType)doc.GetElement(e.GetTypeId())), pinned = e?.Pinned, kind = e is Wall ? "wall" : e?.Category?.Name });
            }
            foreach (var id in g.GetMullionIds())
                if (doc.GetElement(id) is Mullion m)
                    mullions.Add(new { id = id.Value, type = m.MullionType?.Name, pinned = m.Pinned, lockable = m.Lockable, locked = m.Lockable ? m.Lock : (bool?)null });
        }
        return new { host = host.Id.Value, grids = grids.Count, panelCount = panels.Count, mullionCount = mullions.Count, panels, mullions };
    }

    public static object WallLayers(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        IEnumerable<WallType> types = Has(p, "types")
            ? StrList(p, "types", 200).Select(s => (WallType)Find.TypeOf(doc, s, null, typeof(WallType)))
            : new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().Where(t => t.Kind == WallKind.Basic);
        return new { types = types.Take(Int(p, "max", 200, 1, 2000)).Select(t => LayersRow(doc, t)).ToList(), units = "thickness in model units" };
    }

    internal static object LayersRow(Document doc, WallType t)
    {
        var cs = t.GetCompoundStructure();
        if (cs == null) return new { id = t.Id.Value, name = t.Name, layers = (object)null };
        var layers = new List<object>();
        for (int i = 0; i < cs.LayerCount; i++)
        {
            int? priority = null;
#if !REVIT2024
            priority = cs.GetLayerPriority(i);
#endif
            layers.Add(new
            {
                layer = i + 1, function = cs.GetLayerFunction(i).ToString(), material = doc.GetElement(cs.GetMaterialId(i))?.Name,
                thickness = U.Out(cs.GetLayerWidth(i)), wraps = cs.ParticipatesInWrapping(i), priority,
                core = i >= cs.GetFirstCoreLayerIndex() && i <= cs.GetLastCoreLayerIndex(),
            });
        }
        return new { id = t.Id.Value, name = t.Name, atInserts = CurtainWallOps.Wrap(cs.OpeningWrapping), atEnds = CurtainWallOps.Cap(cs.EndCap), layers };
    }
}
