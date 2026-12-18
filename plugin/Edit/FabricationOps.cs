using Autodesk.Revit.DB.Fabrication;

namespace RevitMcpBridge;

/// <summary>Fabrication (0.63, gap G15): set the model's fabrication configuration and load services, convert design
/// ducts / pipes to fabrication parts, place a part from a service button, and place hangers on fabrication straights.
/// Every service, button, size and distance is the engineer's.</summary>
internal static class FabricationOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["fabrication_config_set"] = ConfigSet;
        ops["fabrication_convert"] = Convert;
        ops["fabrication_part_place"] = PartPlace;
        ops["fabrication_hanger_place"] = HangerPlace;
    }

    private static T Revit<T>(string what, Func<T> f)
    {
        try { return f(); }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex) { throw new ArgumentException($"{what}: Revit refused it: {ex.Message}"); }
        catch (InvalidOperationException ex) { throw new ArgumentException($"{what}: Revit refused it: {ex.Message}"); }
    }

    private static object ConfigSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var cfg = FabricationConfiguration.GetFabricationConfiguration(doc)
            ?? throw new ArgumentException("This model cannot hold a fabrication configuration (no fabrication settings element).");
        c.Editable(cfg);
        var done = new List<string>();
        if (Has(p, "configuration"))
        {
            string name = NeedStr(p, "configuration");
            var all = FabricationConfigurationInfo.GetAllFabricationConfigurations();
            var info = all.FirstOrDefault(i => string.Equals(i.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"No fabrication configuration '{name}' installed on this PC. Installed: "
                    + (all.Count == 0 ? "none (install one, e.g. Autodesk's Imperial or Metric content, or point Revit to a configuration)" : string.Join("; ", all.Select(i => i.Name))) + ".");
            string profile = Str(p, "profile");
            if (profile != null && !info.GetProfiles().Contains(profile))
                throw new ArgumentException($"Configuration '{info.Name}' has no profile '{profile}'. Profiles: {string.Join(", ", info.GetProfiles())} (or none for the global one).");
            Revit("configuration", () => { if (profile == null) cfg.SetConfiguration(info); else cfg.SetConfiguration(info, profile); return 0; });
            done.Add("configuration");
        }
        else if (Has(p, "profile")) throw new ArgumentException("'profile' goes with 'configuration'.");
        if (Has(p, "load") || Has(p, "unload"))
        {
            if (!cfg.HasValidConfiguration()) throw new ArgumentException("Set a 'configuration' first.");
            int Id(string spec)
            {
                var s = cfg.GetAllServices().FirstOrDefault(x => x.ServiceId.ToString() == spec.Trim() || string.Equals(x.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"No fabrication service '{spec}' in the configuration. Services: {string.Join("; ", cfg.GetAllServices().Select(x => x.Name).Take(80))}.");
                return s.ServiceId;
            }
            if (Has(p, "load"))
            {
                var ids = StrList(p, "load", 200).Select(Id).ToList();
                var failed = Revit("load", () => cfg.LoadServices(ids));
                if (failed != null && failed.Count > 0) throw new ArgumentException($"Revit could not load services: {string.Join(", ", failed)}.");
                done.Add("load");
            }
            if (Has(p, "unload"))
            {
                var ids = StrList(p, "unload", 200).Select(Id).ToList();
                var used = cfg.GetAllUsedServices().Select(s => s.ServiceId).ToHashSet();
                var busy = ids.Where(used.Contains).ToList();
                if (busy.Count > 0) throw new ArgumentException($"Services in use by parts cannot be unloaded: {string.Join(", ", busy)}.");
                Revit("unload", () => { cfg.UnloadServices(ids); return 0; });
                done.Add("unload");
            }
        }
        if (done.Count == 0) throw new ArgumentException("Give 'configuration' (and 'profile'), 'load' and / or 'unload'.");
        var ci = cfg.HasValidConfiguration() ? cfg.GetFabricationConfigurationInfo() : null;
        return new { done, configuration = ci?.Name, profile = cfg.HasValidConfiguration() ? cfg.GetProfile() : null,
            loaded = cfg.HasValidConfiguration() ? cfg.GetAllLoadedServices().Select(s => s.Name).ToList() : null };
    }

    private static object Convert(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var cfg = FabricationRead.Config(doc, true);
        var svc = FabricationRead.Service(cfg, NeedRef(p, "service"));
        var ids = Ids(p, "elements", 5000).ToList();
        foreach (var id in ids)
        {
            var e = c.Editable(Find.Elem(doc, id));
            if (!(e is MEPCurve) && !(e is FamilyInstance)) throw new ArgumentException($"{id.Value} is not a duct, pipe or MEP fitting.");
        }
        var conv = new DesignToFabricationConverter(doc);
        var result = Revit("convert", () => conv.Convert(new HashSet<ElementId>(ids), svc.ServiceId));
        var made = conv.GetConvertedFabricationParts().Select(i => i.Value).ToList();
        var failed = conv.GetPartialConvertFailureResults().Select(r => r.ToString()).ToList();
        var open = conv.GetConvertedFabricationPartsWithInvalidConnections().Keys.Select(i => i.Value).ToList();
        if (made.Count == 0) throw new ArgumentException("Revit converted nothing" + (failed.Count > 0 ? ": " + string.Join("; ", failed) : "."));
        return new { service = svc.Name, result = result.ToString(), parts = made, failures = failed, openConnections = open };
    }

    private static object PartPlace(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var cfg = FabricationRead.Config(doc, true);
        var svc = FabricationRead.Service(cfg, NeedRef(p, "service"));
        var b = FabricationRead.Button(svc, p);
        if (b.IsAHanger) throw new ArgumentException($"Button '{b.Name}' is a hanger: use fabrication_hanger_place.");
        var level = Find.NeedLevel(doc, p);
        FabricationPart part;
        if (Has(p, "width") || Has(p, "depth"))
        {
            if (Has(p, "condition")) throw new ArgumentException("Give 'condition' or width / depth, not both.");
            double w = U.In(NeedDbl(p, "width")), d = U.In(NeedDbl(p, "depth"));
            if (w <= 0 || d <= 0) throw new ArgumentException("width and depth must be above zero.");
            part = Revit("fabrication_part_place", () => FabricationPart.Create(doc, b, w, d, level.Id));
        }
        else
        {
            int cond = Int(p, "condition", 0, 0, 1000);
            if (!FabricationServiceButton.IsValidConditionIndex(b, cond))
                throw new ArgumentException($"Button '{b.Name}' has conditions 0..{b.ConditionCount - 1} (fabrication_info with buttons: true lists them).");
            part = Revit("fabrication_part_place", () => FabricationPart.Create(doc, b, cond, level.Id));
        }
        var at = U.NeedPt(p, "at", level.Elevation);
        double rot = U.Rad(Dbl(p, "rotation") ?? 0);
        string just = Choice(p, "justification", "middle", "middle", "top", "bottom");
        var j = just == "top" ? FabricationPartJustification.Top : just == "bottom" ? FabricationPartJustification.Bottom : FabricationPartJustification.Middle;
        bool aligned = Revit("align", () => FabricationPart.AlignPartByInsertionPoint(doc, part.Id, at, rot, 0, 0, j, null));
        if (!aligned) c.Warn($"Revit could not move part {part.Id.Value} to the given point; it stays where Revit created it.");
        return new { id = part.Id.Value, service = svc.Name, button = b.Name, level = level.Name, aligned, at = U.Xyz(at) };
    }

    private static object HangerPlace(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var cfg = FabricationRead.Config(doc, true);
        var host = Find.Elem(doc, NeedId(p, "host")) as FabricationPart ?? throw new ArgumentException("'host' must be a fabrication part (a horizontal straight).");
        var svc = FabricationRead.Service(cfg, Ref(p, "service") ?? host.ServiceId.ToString());
        var b = FabricationRead.Button(svc, p);
        if (!b.IsAHanger) throw new ArgumentException($"Button '{b.Name}' is not a hanger.");
        var ends = host.ConnectorManager.Connectors.Cast<Connector>().Where(x => x.ConnectorType == ConnectorType.End).ToList();
        if (ends.Count == 0) throw new ArgumentException("The host has no end connectors.");
        int from = Int(p, "from_end", 0, 0, 1);
        if (from >= ends.Count) throw new ArgumentException($"The host has {ends.Count} end connector(s).");
        var conn = ends[from];
        bool attach = Flag(p, "attach_to_structure", false);
        var made = new List<object>();
        foreach (var v in NeedArr(p, "distances", 200))
        {
            double dist = U.In(Number(v, "distances"));
            if (dist < 0) throw new ArgumentException("distances must be zero or more.");
            var h = Revit($"hanger at {Number(v, "distances")}", () => FabricationPart.CreateHanger(doc, b, host.Id, conn, dist, attach));
            made.Add(new { id = h.Id.Value, distance = U.Out(dist) });
        }
        return new { host = host.Id.Value, service = svc.Name, button = b.Name, fromEnd = from, attachToStructure = attach, hangers = made };
    }
}
