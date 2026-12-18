namespace RevitMcpBridge;

/// <summary>Fabrication (0.63, gap G15): the fabrication configurations installed on this PC, the one the model uses,
/// its services with palettes and buttons, part statuses, and the fabrication parts already in the model.</summary>
internal static class FabricationRead
{
    internal static FabricationConfiguration Config(Document doc, bool need)
    {
        var cfg = FabricationConfiguration.GetFabricationConfiguration(doc);
        if (need && (cfg == null || !cfg.HasValidConfiguration()))
            throw new ArgumentException("The model has no fabrication configuration loaded. Set one with fabrication_config_set "
                + "(fabrication_info lists the configurations installed on this PC).");
        return cfg;
    }

    /// <summary>A loaded service by name, abbreviation or id.</summary>
    internal static FabricationService Service(FabricationConfiguration cfg, string spec)
    {
        var loaded = cfg.GetAllLoadedServices();
        var hit = loaded.FirstOrDefault(s => s.ServiceId.ToString() == spec.Trim()
                || string.Equals(s.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Abbreviation, spec.Trim(), StringComparison.OrdinalIgnoreCase));
        if (hit != null) return hit;
        bool exists = cfg.GetAllServices().Any(s => string.Equals(s.Name, spec.Trim(), StringComparison.OrdinalIgnoreCase));
        throw new ArgumentException($"No loaded fabrication service '{spec}'." + (exists ? " It exists in the configuration: load it with fabrication_config_set load." : "")
            + $" Loaded: {string.Join("; ", loaded.Select(s => s.Name))}.");
    }

    /// <summary>A button by palette (name or index) and button (name, code or index).</summary>
    internal static FabricationServiceButton Button(FabricationService svc, Obj p)
    {
        int pal = -1;
        string ps = NeedRef(p, "palette");
        for (int i = 0; i < svc.PaletteCount; i++)
            if (i.ToString() == ps.Trim() || string.Equals(svc.GetPaletteName(i), ps.Trim(), StringComparison.OrdinalIgnoreCase)) { pal = i; break; }
        if (pal < 0) throw new ArgumentException($"Service '{svc.Name}' has no palette '{ps}'. Palettes: "
            + string.Join("; ", Enumerable.Range(0, svc.PaletteCount).Select(i => $"{i} {svc.GetPaletteName(i)}")));
        string bs = NeedRef(p, "button");
        int n = svc.GetButtonCount(pal);
        for (int i = 0; i < n; i++)
        {
            var b = svc.GetButton(pal, i);
            if (i.ToString() == bs.Trim() || string.Equals(b.Name, bs.Trim(), StringComparison.OrdinalIgnoreCase) || string.Equals(b.Code, bs.Trim(), StringComparison.OrdinalIgnoreCase)) return b;
        }
        throw new ArgumentException($"Palette '{svc.GetPaletteName(pal)}' has no button '{bs}'. Buttons: "
            + string.Join("; ", Enumerable.Range(0, n).Select(i => $"{i} {svc.GetButton(pal, i).Name}")));
    }

    private static object ButtonRow(FabricationServiceButton b) => new
    {
        index = b.ButtonIndex, name = b.Name, code = b.Code, straight = b.IsStraight, hanger = b.IsAHanger, excluded = b.IsExcluded(),
        conditions = Enumerable.Range(0, b.ConditionCount).Select(k => (object)new
        {
            index = k, name = b.GetConditionName(k), unrestricted = b.IsUnrestrictedCondition(k),
            from = b.IsUnrestrictedCondition(k) ? (double?)null : U.Out(b.GetConditionLowerValue(k)),
            to = b.IsUnrestrictedCondition(k) ? (double?)null : U.Out(b.GetConditionUpperValue(k)),
        }).ToList(),
    };

    public static object FabricationInfo(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var installed = new List<object>();
        try
        {
            foreach (var info in FabricationConfigurationInfo.GetAllFabricationConfigurations())
                installed.Add(new { name = info.Name, version = info.Version, path = info.Path, description = info.Description,
                    cloud = info.IsCloudConfiguration, locked = info.IsLocked, units = info.UnitSystem.ToString(), profiles = info.GetProfiles().ToList() });
        }
        catch (Exception ex) { installed.Add(new { error = ErrorText(ex) }); }
        var cfg = Config(doc, false);
        var parts = new FilteredElementCollector(doc).OfClass(typeof(FabricationPart)).Cast<FabricationPart>().ToList();
        object current = null;
        if (cfg != null && cfg.HasValidConfiguration())
        {
            var ci = cfg.GetFabricationConfigurationInfo();
            string only = Str(p, "service");
            bool buttons = Flag(p, "buttons", only != null);
            var loaded = cfg.GetAllLoadedServices().Where(s => only == null || string.Equals(s.Name, only, StringComparison.OrdinalIgnoreCase)
                || s.ServiceId.ToString() == only).Select(s => (object)new
            {
                id = s.ServiceId, name = s.Name, abbreviation = s.Abbreviation, system = s.FabricationSystemName,
                palettes = Enumerable.Range(0, s.PaletteCount).Select(i => (object)new
                {
                    index = i, name = s.GetPaletteName(i), buttonCount = s.GetButtonCount(i),
                    buttons = buttons ? Enumerable.Range(0, s.GetButtonCount(i)).Select(k => ButtonRow(s.GetButton(i, k))).ToList() : null,
                }).ToList(),
            }).ToList();
            current = new
            {
                name = ci.Name, version = ci.Version, path = ci.Path, profile = cfg.GetProfile(), canSwap = cfg.CanBeSwapped(),
                services = cfg.GetAllServices().Select(s => (object)new { id = s.ServiceId, name = s.Name }).ToList(),
                loaded,
                statuses = cfg.GetAllPartStatuses().Select(id => (object)new { id, name = cfg.GetPartStatusDescription(id) }).ToList(),
            };
        }
        return new
        {
            installed, current,
            parts = new { count = parts.Count, byService = parts.GroupBy(x => x.ServiceName ?? "").Select(g => new { service = g.Key, count = g.Count() }).ToList() },
            note = current == null ? "No fabrication configuration in the model: fabrication_config_set sets one of the installed ones." : null,
        };
    }
}
