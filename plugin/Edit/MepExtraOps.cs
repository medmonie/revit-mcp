using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace RevitMcpBridge;

/// <summary>Roadmap phase 23 (MEP part): flex ducts / pipes, duct and pipe placeholders and their conversion, panel schedules.
/// Sizes, types and systems are the engineer's; nothing is sized here.</summary>
internal static class MepExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["mep_flex_create"] = FlexCreate;
        ops["mep_placeholder_create"] = PlaceholderCreate;
        ops["mep_placeholder_convert"] = PlaceholderConvert;
        ops["panel_schedule_create"] = PanelScheduleCreate;
    }

    private static (ElementId type, string typeName, ElementId system, string systemName) FlexTypes(Document doc, string kind, Obj p)
    {
        if (kind == "duct")
        {
            var t = MepOps.Pick<FlexDuctType>(doc, Str(p, "type"), "flex duct type");
            var s = MepOps.Pick<MechanicalSystemType>(doc, Str(p, "system"), "duct system type");
            return (t.Id, t.Name, s.Id, s.Name);
        }
        var pt = MepOps.Pick<FlexPipeType>(doc, Str(p, "type"), "flex pipe type");
        var ps = MepOps.Pick<PipingSystemType>(doc, Str(p, "system"), "piping system type");
        return (pt.Id, pt.Name, ps.Id, ps.Name);
    }

    private static IEnumerable<Connector> ConnsOf(Element e) =>
        (e is MEPCurve m ? m.ConnectorManager : e is FlexDuct fd ? fd.ConnectorManager : e is FlexPipe fp ? fp.ConnectorManager
         : (e as FamilyInstance)?.MEPModel?.ConnectorManager)?.Connectors.Cast<Connector>() ?? Enumerable.Empty<Connector>();

    /// <summary>The open connector of the element given (of the classification given), nearest the point.</summary>
    private static Connector OpenConnector(EditContext c, Obj spec, Domain domain, string kind, XYZ near)
    {
        var el = c.Editable(Find.Elem(c.Doc, NeedId(spec, "element")));
        var open = ConnsOf(el).Where(x => x.ConnectorType == ConnectorType.End && !x.IsConnected && x.Domain == domain).ToList();
        if (open.Count == 0) throw new ArgumentException($"Element {el.Id.Value} has no open {kind} connector (mep_connectors lists its connectors).");
        if (Str(spec, "classification") is string want)
        {
            open = open.Where(x => string.Equals(MepOps.ConnClass(x), want, StringComparison.OrdinalIgnoreCase)).ToList();
            if (open.Count == 0) throw new ArgumentException($"Element {el.Id.Value} has no open {kind} connector of classification '{want}'.");
        }
        return open.OrderBy(x => x.Origin.DistanceTo(near)).First();
    }

    /// <summary>A flex duct or pipe through the points given (a spline), optionally from / to open connectors: the end
    /// point moves onto the connector, the run leaves along the connector's direction and is connected to it.</summary>
    private static object FlexCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string kind = Choice(p, "kind", null, "duct", "pipe");
        var level = Find.NeedLevel(doc, p);
        var (typeId, typeName, systemId, systemName) = FlexTypes(doc, kind, p);
        var pts = NeedArr(p, "points", 100).Select((o, i) => U.NeedPt(new Obj { ["pt"] = o }, "pt", level.Elevation)).ToList();
        var domain = kind == "duct" ? Domain.DomainHvac : Domain.DomainPiping;
        Connector from = Has(p, "from") ? OpenConnector(c, Sub(p, "from"), domain, kind, pts[0]) : null;
        Connector to = Has(p, "to") ? OpenConnector(c, Sub(p, "to"), domain, kind, pts[pts.Count - 1]) : null;
        if (from != null) { if (pts[0].DistanceTo(from.Origin) < U.Mm(1)) pts[0] = from.Origin; else pts.Insert(0, from.Origin); }
        if (to != null) { if (pts[pts.Count - 1].DistanceTo(to.Origin) < U.Mm(1)) pts[pts.Count - 1] = to.Origin; else pts.Add(to.Origin); }
        if (pts.Count < 2) throw new ArgumentException("A flex run needs at least two points (with from / to, the connectors count).");
        for (int i = 1; i < pts.Count; i++)
            if (pts[i].DistanceTo(pts[i - 1]) < U.Mm(10)) throw new ArgumentException($"Points {i} and {i + 1} are closer than 10 mm.");
        Element flex;
        if (from != null || to != null)
        {
            // tangents: out of the start connector and into the end connector; else along the first / last chord
            var t0 = from != null ? from.CoordinateSystem.BasisZ : (pts[1] - pts[0]).Normalize();
            var t1 = to != null ? to.CoordinateSystem.BasisZ.Negate() : (pts[pts.Count - 1] - pts[pts.Count - 2]).Normalize();
            flex = kind == "duct" ? FlexDuct.Create(doc, systemId, typeId, level.Id, t0, t1, pts) : FlexPipe.Create(doc, systemId, typeId, level.Id, t0, t1, pts);
        }
        else flex = kind == "duct" ? FlexDuct.Create(doc, systemId, typeId, level.Id, pts) : FlexPipe.Create(doc, systemId, typeId, level.Id, pts);
        double? dia = Dbl(p, "diameter"), w = Dbl(p, "width"), h = Dbl(p, "height");
        if (kind == "pipe")
        {
            if (w != null || h != null) throw new ArgumentException("Flex pipes take 'diameter'.");
            MepOps.SetSize(c, flex, "RBS_PIPE_DIAMETER_PARAM", dia);
        }
        else
        {
            var dp = Find.Builtin(flex, "RBS_CURVE_DIAMETER_PARAM");
            bool round = dp != null && !dp.IsReadOnly;
            if (round) { if (w != null || h != null) throw new ArgumentException($"Flex duct type '{typeName}' is round: give 'diameter'."); MepOps.SetSize(c, flex, "RBS_CURVE_DIAMETER_PARAM", dia); }
            else { if (dia != null) throw new ArgumentException($"Flex duct type '{typeName}' is rectangular: give 'width' and 'height'."); MepOps.SetSize(c, flex, "RBS_CURVE_WIDTH_PARAM", w); MepOps.SetSize(c, flex, "RBS_CURVE_HEIGHT_PARAM", h); }
        }
        doc.Regenerate();
        var connected = new List<long>();
        foreach (var (con, label) in new[] { (from, "from"), (to, "to") })
        {
            if (con == null) continue;
            var mine = ConnsOf(flex).Where(x => !x.IsConnected).OrderBy(x => x.Origin.DistanceTo(con.Origin)).FirstOrDefault();
            if (mine == null || mine.Origin.DistanceTo(con.Origin) > U.Mm(5)) { c.Warn($"the flex run's end did not land on the '{label}' connector; not connected."); continue; }
            try { mine.ConnectTo(con); connected.Add(con.Owner.Id.Value); }
            catch (Exception ex) { c.Warn($"could not connect to the '{label}' element {con.Owner.Id.Value}: {ex.Message.Trim()}"); }
        }
        double len = Find.Builtin(flex, "CURVE_ELEM_LENGTH")?.AsDouble() ?? 0;
        return new { id = flex.Id.Value, kind = "flex_" + kind, type = typeName, system = systemName, level = level.Name, points = pts.Count,
                     length = U.Out(len), size = Find.Builtin(flex, "RBS_CALCULATED_SIZE")?.AsString(), connectedTo = connected };
    }

    /// <summary>Duct / pipe placeholders (single lines, no fittings) along a path or between point pairs; consecutive path
    /// segments are joined at elbows so conversion gives a connected run.</summary>
    private static object PlaceholderCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string kind = Choice(p, "kind", null, "duct", "pipe");
        var level = Find.NeedLevel(doc, p);
        ElementId typeId, systemId; string typeName, systemName;
        if (kind == "duct") { var t = MepOps.Pick<DuctType>(doc, Str(p, "type"), "duct type"); var s = MepOps.Pick<MechanicalSystemType>(doc, Str(p, "system"), "duct system type"); typeId = t.Id; typeName = t.Name; systemId = s.Id; systemName = s.Name; }
        else { var t = MepOps.Pick<PipeType>(doc, Str(p, "type"), "pipe type"); var s = MepOps.Pick<PipingSystemType>(doc, Str(p, "system"), "piping system type"); typeId = t.Id; typeName = t.Name; systemId = s.Id; systemName = s.Name; }
        var segs = new List<(XYZ a, XYZ b)>();
        bool path = Has(p, "path");
        if (path == Has(p, "runs")) throw new ArgumentException("Give 'path' (a connected chain of points) or 'runs' (separate start / end pairs).");
        if (path)
        {
            var pts = NeedArr(p, "path", 200).Select(o => U.NeedPt(new Obj { ["pt"] = o }, "pt", level.Elevation)).ToList();
            if (pts.Count < 2) throw new ArgumentException("'path' needs at least two points.");
            for (int i = 1; i < pts.Count; i++) segs.Add((pts[i - 1], pts[i]));
        }
        else foreach (var r in ObjList(p, "runs", 500)) segs.Add((U.NeedPt(r, "start", level.Elevation), U.NeedPt(r, "end", level.Elevation)));
        double? dia = Dbl(p, "diameter"), w = Dbl(p, "width"), h = Dbl(p, "height");
        var made = new List<MEPCurve>();
        int n = 0;
        foreach (var (a, b) in segs)
        {
            n++; U.Segment(a, b, $"segment {n}");
            MEPCurve run = kind == "duct" ? Duct.CreatePlaceholder(doc, systemId, typeId, level.Id, a, b) : Pipe.CreatePlaceholder(doc, systemId, typeId, level.Id, a, b);
            if (kind == "pipe") MepOps.SetSize(c, run, "RBS_PIPE_DIAMETER_PARAM", dia);
            else
            {
                bool round = false;
                try { round = run.Diameter > 0; } catch { /* rectangular or oval */ }
                if (round) MepOps.SetSize(c, run, "RBS_CURVE_DIAMETER_PARAM", dia);
                else { MepOps.SetSize(c, run, "RBS_CURVE_WIDTH_PARAM", w); MepOps.SetSize(c, run, "RBS_CURVE_HEIGHT_PARAM", h); }
            }
            made.Add(run);
        }
        doc.Regenerate();
        int joined = 0;
        if (path)
            for (int i = 1; i < made.Count; i++)
            {
                bool ok;
                try { ok = kind == "duct" ? MechanicalUtils.ConnectDuctPlaceholdersAtElbow(doc, made[i - 1].Id, made[i].Id) : PlumbingUtils.ConnectPipePlaceholdersAtElbow(doc, made[i - 1].Id, made[i].Id); }
                catch (Exception ex) { ok = false; c.Warn($"segments {i} and {i + 1} were not joined: {ex.Message.Trim()}"); }
                if (ok) joined++;
            }
        return new { kind, type = typeName, system = systemName, level = level.Name, created = made.Count, ids = made.Select(m => m.Id.Value).ToList(),
                     joinedAtElbows = path ? joined : (int?)null, note = "Placeholders are single lines; mep_placeholder_convert turns them into ducts / pipes with the fittings of the type's routing preferences." };
    }

    /// <summary>Convert duct / pipe placeholders (the ids given, or every one in the model) into real runs with fittings.</summary>
    private static object PlaceholderConvert(EditContext c, Obj p)
    {
        var doc = c.Doc;
        List<MEPCurve> items;
        if (Has(p, "ids")) items = Ids(p, "ids").Select(id => Find.Elem(doc, id)).OfType<MEPCurve>().ToList();
        else if (Flag(p, "all", false))
            items = new FilteredElementCollector(doc).OfClass(typeof(Duct)).Cast<MEPCurve>()
                .Concat(new FilteredElementCollector(doc).OfClass(typeof(Pipe)).Cast<MEPCurve>()).ToList();
        else throw new ArgumentException("Give 'ids' (placeholders) or all: true.");
        var ducts = items.OfType<Duct>().Where(d => d.IsPlaceholder).Select(d => d.Id).ToList();
        var pipes = items.OfType<Pipe>().Where(d => d.IsPlaceholder).Select(d => d.Id).ToList();
        int? notPlaceholders = Has(p, "ids") ? items.Count - ducts.Count - pipes.Count : (int?)null;
        if (ducts.Count + pipes.Count == 0) throw new ArgumentException("None of these is a duct or pipe placeholder.");
        foreach (var id in ducts.Concat(pipes)) c.Editable(doc.GetElement(id));
        var outDucts = ducts.Count > 0 ? MechanicalUtils.ConvertDuctPlaceholders(doc, ducts).Select(i => i.Value).ToList() : new List<long>();
        var outPipes = pipes.Count > 0 ? PlumbingUtils.ConvertPipePlaceholders(doc, pipes).Select(i => i.Value).ToList() : new List<long>();
        doc.Regenerate();
        var fittings = outDucts.Concat(outPipes).Select(i => doc.GetElement(new ElementId(i))).Where(e => e != null)
            .SelectMany(e => ConnsOf(e).Where(x => x.IsConnected).SelectMany(x => x.AllRefs.Cast<Connector>()))
            .Select(r => r.Owner).OfType<FamilyInstance>().Where(f => f.MEPModel is MechanicalFitting).Select(f => f.Id.Value).Distinct().ToList();
        return new { converted = new { ducts = outDucts, pipes = outPipes }, placeholders = ducts.Count + pipes.Count, skippedNotPlaceholders = notPlaceholders,
                     fittings = fittings, note = "Fittings come from each type's routing preferences." };
    }

    /// <summary>A panel schedule view for each panel given (optionally from a template), optionally placed on a sheet.</summary>
    private static object PanelScheduleCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var templates = new FilteredElementCollector(doc).OfClass(typeof(PanelScheduleTemplate)).Cast<PanelScheduleTemplate>().ToList();
        PanelScheduleTemplate tpl = null;
        if (Str(p, "template") is string tn)
            tpl = templates.FirstOrDefault(t => t.Name.Equals(tn, StringComparison.OrdinalIgnoreCase) || t.Id.Value.ToString(CultureInfo.InvariantCulture) == tn)
                  ?? throw new ArgumentException($"No panel schedule template '{tn}'. Templates: {string.Join(", ", templates.Select(t => t.Name))}.");
        ViewSheet sheet = null;
        if (Str(p, "sheet") is string sn)
            sheet = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                        .FirstOrDefault(s => s.SheetNumber == sn || s.Name == sn || s.Id.Value.ToString(CultureInfo.InvariantCulture) == sn)
                    ?? throw new ArgumentException($"No sheet '{sn}' (number, name or id).");
        var existing = new FilteredElementCollector(doc).OfClass(typeof(PanelScheduleView)).Cast<PanelScheduleView>().Where(v => !v.IsTemplate).ToList();
        var rows = new List<object>();
        double x = 0;
        foreach (var id in Ids(p, "panels"))
        {
            var panel = Find.Elem(doc, id) as FamilyInstance;
            if (panel?.MEPModel is not ElectricalEquipment)
                throw new ArgumentException($"Element {id.Value} is not electrical equipment (a panel, switchboard or data panel).");
            var view = existing.FirstOrDefault(v => v.GetPanel() == panel.Id);
            bool made = view == null;
            if (view == null)
                view = tpl != null ? PanelScheduleView.CreateInstanceView(doc, tpl.Id, panel.Id) : PanelScheduleView.CreateInstanceView(doc, panel.Id);
            else if (tpl != null && view.GetTemplate() != tpl.Id) view.GenerateInstanceFromTemplate(tpl.Id);
            long? placed = null;
            if (sheet != null)
            {
                var inst = PanelScheduleSheetInstance.Create(doc, view.Id, sheet);
                inst.Origin = new XYZ(x, 0, 0);
                x += U.Mm(250);
                placed = inst.Id.Value;
            }
            rows.Add(new { panel = panel.Id.Value, panelName = panel.Name, mark = Find.Builtin(panel, "RBS_ELEC_PANEL_NAME")?.AsString(),
                           view = view.Id.Value, viewName = view.Name, created = made, template = (doc.GetElement(view.GetTemplate()) as Element)?.Name,
                           sheetInstance = placed });
        }
        return new { schedules = rows, sheet = sheet?.SheetNumber, templates = templates.Select(t => t.Name).ToList(),
                     note = "A panel has one schedule: an existing one is kept (and given the template, if one is named)." };
    }
}
