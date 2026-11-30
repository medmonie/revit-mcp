using Autodesk.Revit.DB.Structure;
#if !REVIT2024
using Autodesk.Revit.DB.ExternalData;
#endif

namespace RevitMcpBridge;

/// <summary>Roadmap phase 14 (steel connections: place and change connection elements of types the engineer chooses; the
/// connection design stays the engineer's) and phase 21 (Revit 2027 Navisworks coordination models: link, reload,
/// unload, overrides).</summary>
internal static class SteelCoordOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["steel_connection_create"] = SteelConnectionCreate;
        ops["steel_connection_edit"] = SteelConnectionEdit;
        ops["coordination_model_link"] = CoordModelLink;
        ops["coordination_model_manage"] = CoordModelManage;
        ops["coordination_model_override"] = CoordModelOverride;
    }

    // ------------------------------------------------------------------ steel connections

    internal static StructuralConnectionHandlerType ConnType(Document doc, string spec)
    {
        var all = new FilteredElementCollector(doc).OfClass(typeof(StructuralConnectionHandlerType)).Cast<StructuralConnectionHandlerType>().ToList();
        return all.FirstOrDefault(t => string.Equals(t.Name, spec, StringComparison.OrdinalIgnoreCase) || t.Id.Value.ToString(CultureInfo.InvariantCulture) == spec)
               ?? throw new ArgumentException(all.Count == 0
                   ? $"No steel connection type '{spec}'. The model has none: load them with the Steel Connections add-in / Connection Settings first."
                   : $"No steel connection type '{spec}'. Closest of the {all.Count} types in the model: {string.Join("; ", Closest(spec, all.Select(t => t.Name), 8))}. The steel_connections read lists them all.");
    }

    // Names ranked by shared words with the request (then substring match), best first.
    internal static IEnumerable<string> Closest(string spec, IEnumerable<string> names, int take)
    {
        var want = Words(spec);
        string s = (spec ?? "").Trim().ToLowerInvariant();
        return names.Distinct()
            .Select(n => new { n, score = Words(n).Count(want.Contains) * 2 + (s.Length > 0 && n.ToLowerInvariant().Contains(s) ? 3 : 0) })
            .OrderByDescending(x => x.score).ThenBy(x => x.n, StringComparer.OrdinalIgnoreCase)
            .Take(take).Select(x => x.n);
    }

    private static HashSet<string> Words(string s) =>
        new HashSet<string>(((s ?? "").ToLowerInvariant()).Split(new[] { ' ', ',', '-', '(', ')', '&', '/' }, StringSplitOptions.RemoveEmptyEntries));

    private static ElementId Approval(Document doc, string spec)
    {
        StructuralConnectionApprovalType.GetAllStructuralConnectionApprovalTypes(doc, out ICollection<ElementId> ids);
        return ids.FirstOrDefault(i => string.Equals(doc.GetElement(i)?.Name, spec, StringComparison.OrdinalIgnoreCase))
               ?? throw new ArgumentException($"No approval type '{spec}'. Approval types: {string.Join(", ", ids.Select(i => doc.GetElement(i)?.Name))}.");
    }

    private static object SteelConnectionCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var rows = new List<object>();
        int i = 0;
        foreach (var it in ObjList(p, "connections", 500))
        {
            i++;
            var members = Ids(it, "members");
            if (members.Count < 1) throw new ArgumentException($"Connection {i}: give the members to connect.");
            foreach (var m in members)
            {
                var e = c.Editable(Find.Elem(doc, m));
                bool steelish = e.Category?.BuiltInCategory is BuiltInCategory.OST_StructuralFraming or BuiltInCategory.OST_StructuralColumns
                                or BuiltInCategory.OST_StructuralFoundation or BuiltInCategory.OST_Floors or BuiltInCategory.OST_Walls or BuiltInCategory.OST_StructConnectionPlates;
                if (!steelish) throw new ArgumentException($"Connection {i}: element {m.Value} ({e.Category?.Name}) cannot take part in a steel connection.");
            }
            StructuralConnectionHandler h;
            string typeName;
            if (Flag(it, "generic", false)) { h = StructuralConnectionHandler.CreateGenericConnection(doc, members); typeName = "generic"; }
            else
            {
                var t = ConnType(doc, NeedStr(it, "type"));
                h = StructuralConnectionHandler.Create(doc, members, t.Id);
                typeName = t.Name;
            }
            if (Str(it, "approval") is string ap) h.ApprovalTypeId = Approval(doc, ap);
            XYZ o = null;
            try { o = h.GetOrigin(); } catch { /* not yet regenerated */ }
            rows.Add(new { id = h.Id.Value, type = typeName, members = h.GetConnectedElementIds().Select(x => x.Value).ToList(), origin = o == null ? null : U.Xyz(o) });
        }
        return new { created = rows.Count, connections = rows,
                     note = "The connection type (its plates, bolts and welds) is the engineer's choice; nothing is designed or checked here. Detailing parameters are edited in Revit's connection settings." };
    }

    private static object SteelConnectionEdit(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var rows = new List<object>();
        foreach (var id in Ids(p, "ids"))
        {
            var h = c.Editable(Find.Elem(doc, id)) as StructuralConnectionHandler ?? throw new ArgumentException($"{id.Value} is not a steel connection (steel_connections lists them).");
            var changed = new List<string>();
            if (Str(p, "type") is string t) { h.ChangeTypeId(ConnType(doc, t).Id); changed.Add("type"); }
            if (Str(p, "approval") is string ap) { h.ApprovalTypeId = Approval(doc, ap); changed.Add("approval"); }
            if (Has(p, "add_members")) { h.AddElementIds(Ids(p, "add_members")); changed.Add("members added"); }
            if (Has(p, "remove_members")) { h.RemoveElementIds(Ids(p, "remove_members")); changed.Add("members removed"); }
            if (Str(p, "code_checking") is string cc)
            {
                h.CodeCheckingStatus = Choice(p, "code_checking", null, "not_calculated", "ok", "failed") switch
                {
                    "ok" => StructuralConnectionCodeCheckingStatus.OkChecked, "failed" => StructuralConnectionCodeCheckingStatus.CheckingFailed,
                    _ => StructuralConnectionCodeCheckingStatus.NotCalculated,
                };
                changed.Add("code checking status");
            }
            if (changed.Count == 0) throw new ArgumentException("Give type, approval, add_members, remove_members or code_checking.");
            rows.Add(new { id = h.Id.Value, type = doc.GetElement(h.GetTypeId())?.Name, approval = doc.GetElement(h.ApprovalTypeId)?.Name, changed,
                           members = h.GetConnectedElementIds().Select(x => x.Value).ToList() });
        }
        return new { edited = rows.Count, connections = rows, note = "The code checking status records the engineer's own check result; nothing is checked here." };
    }

    // ------------------------------------------------------------------ coordination models (Revit 2027)

#if REVIT2024
    private static object NeedsRevit2027(EditContext c, Obj p) =>
        throw new InvalidOperationException("Navisworks coordination models (NWC / NWD) have an API from Revit 2027; Revit 2024 cannot link or manage them.");
    private static object CoordModelLink(EditContext c, Obj p) => NeedsRevit2027(c, p);
    private static object CoordModelManage(EditContext c, Obj p) => NeedsRevit2027(c, p);
    private static object CoordModelOverride(EditContext c, Obj p) => NeedsRevit2027(c, p);
#else
    internal static ElementType CoordType(Document doc, string spec)
    {
        var ids = CoordinationModelLinkUtils.GetAllCoordinationModelTypeIds(doc);
        var types = ids.Select(i => doc.GetElement(i) as ElementType).Where(t => t != null).ToList();
        return types.FirstOrDefault(t => string.Equals(t.Name, spec, StringComparison.OrdinalIgnoreCase) || t.Id.Value.ToString(CultureInfo.InvariantCulture) == spec)
               ?? (CoordinationModelLinkUtils.GetAllCoordinationModelInstanceIds(doc).Select(i => doc.GetElement(i)).FirstOrDefault(e => e?.Id.Value.ToString(CultureInfo.InvariantCulture) == spec) is Element inst
                   ? doc.GetElement(inst.GetTypeId()) as ElementType : null)
               ?? throw new ArgumentException($"No coordination model '{spec}'. Coordination models: {string.Join(", ", types.Select(t => t.Name))}.");
    }

    private static object CoordModelLink(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string path = EditContext.FullPath(NeedStr(p, "path"), "path");
        if (!System.IO.File.Exists(path)) throw new ArgumentException($"File not found: {path}");
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".nwc" && ext != ".nwd") throw new ArgumentException("Coordination models are .nwc or .nwd files.");
        var opt = new CoordinationModelLinkOptions
        {
            Positioning = Choice(p, "positioning", "shared", "shared", "origin") == "origin" ? CoordinationModelPositioning.OriginToInternalOrigin : CoordinationModelPositioning.BySharedCoordinates,
        };
        var el = CoordinationModelLinkUtils.LinkCoordinationModelFromLocalPath(doc, path, opt);
        var type = doc.GetElement(el.GetTypeId()) as ElementType;
        return new { id = el.Id.Value, type = type?.Name, typeId = type?.Id.Value, positioning = opt.Positioning.ToString(),
                     categories = type == null ? null : CoordinationModelLinkUtils.GetCoordinationModelTypeData(doc, type).GetCategoryNames() };
    }

    private static object CoordModelManage(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var type = (ElementType)c.Editable(CoordType(doc, NeedStr(p, "model")));
        string action = Choice(p, "action", null, "reload", "reload_from", "unload");
        switch (action)
        {
            case "reload": CoordinationModelLinkUtils.Reload(doc, type); break;
            case "unload": CoordinationModelLinkUtils.Unload(doc, type); break;
            default:
                string path = EditContext.FullPath(NeedStr(p, "path"), "path");
                if (!System.IO.File.Exists(path)) throw new ArgumentException($"File not found: {path}");
                CoordinationModelLinkUtils.ReloadLocalCoordinationModelFrom(doc, type, path);
                break;
        }
        var data = CoordinationModelLinkUtils.GetCoordinationModelTypeData(doc, type);
        return new { model = type.Name, action, path = data.DisplayPath, version = data.VersionLabel };
    }

    private static object CoordModelOverride(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = (View)c.Editable(Find.ViewOrActive(doc, p));
        var type = CoordType(doc, NeedStr(p, "model"));
        string cat = Str(p, "category");
        if (cat != null && !CoordinationModelLinkUtils.ContainsCategory(doc, type, cat))
            throw new ArgumentException($"'{type.Name}' has no category '{cat}'. Categories: {string.Join(", ", CoordinationModelLinkUtils.GetCoordinationModelTypeData(doc, type).GetCategoryNames().Take(80))}.");
        var changed = new List<string>();
        if (Bool(p, "visible") is bool vis)
        {
            if (cat != null) CoordinationModelLinkUtils.SetVisibilityOverrideForCategory(doc, view, type, cat, vis);
            else CoordinationModelLinkUtils.SetVisibilityOverride(doc, view, type, vis);
            changed.Add("visible");
        }
        if (Has(p, "color"))
        {
            var col = DocOps.ColorOf(p["color"], "color");
            if (cat != null) CoordinationModelLinkUtils.SetColorOverrideForCategory(doc, view, type, cat, col);
            else CoordinationModelLinkUtils.SetColorOverride(doc, view, type, col);
            changed.Add("color");
        }
        if (Has(p, "transparency"))
        {
            if (cat != null) throw new ArgumentException("Transparency applies to the whole coordination model, not to one category.");
            CoordinationModelLinkUtils.SetTransparencyOverride(doc, view, type, Int(p, "transparency", 0, 0, 100));
            changed.Add("transparency");
        }
        if (changed.Count == 0) throw new ArgumentException("Give visible, color and / or transparency.");
        return new { model = type.Name, view = view.Name, category = cat, changed };
    }
#endif
}
