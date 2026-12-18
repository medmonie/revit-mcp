using Autodesk.Revit.DB.Lighting;

namespace RevitMcpBridge;

/// <summary>Phase 25 (gaps G19, G24): light groups and their on / off / dimmer state per view, photometric data of light
/// fixture types (intensity, colour, loss factor, distribution, IES file, emit shape), area and volume settings, and
/// recentering rooms, spaces and areas (Revit 2027). Every value is the lighting designer's, as given.</summary>
internal static class LightingOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["light_group_set"] = LightGroupSet;
        ops["light_view_set"] = LightViewSet;
        ops["light_type_set"] = LightTypeSet;
        ops["area_volume_settings_set"] = AreaVolumeSettingsSet;
        ops["spatial_recenter"] = SpatialRecenter;
    }

    // ------------------------------------------------------------------ light groups

    internal static LightGroup GroupOf(LightGroupManager m, string spec, bool required = true)
    {
        var all = m.GetGroups();
        var hit = all.FirstOrDefault(g => string.Equals(g.Name, spec, StringComparison.OrdinalIgnoreCase)
                                       || g.Id.Value.ToString(CultureInfo.InvariantCulture) == spec);
        if (hit == null && required)
            throw new ArgumentException($"No light group '{spec}'. Groups: {(all.Count == 0 ? "none" : string.Join(", ", all.Select(g => g.Name)))}.");
        return hit;
    }

    private static List<ElementId> Lights(Document doc, Obj p, string key)
    {
        var ids = new List<ElementId>();
        foreach (var o in Arr(p, key, 1000))
        {
            string s = Convert.ToString(o, CultureInfo.InvariantCulture);
            if (!Find.IsId(s, out var id)) throw new ArgumentException($"{key}: '{s}' is not an element id.");
            var e = Find.Elem(doc, id);
            if (e is not FamilyInstance || e.Category?.Id.Value != (long)BuiltInCategory.OST_LightingFixtures)
                throw new ArgumentException($"{key}: element {id.Value} is not a lighting fixture instance.");
            ids.Add(id);
        }
        return ids;
    }

    /// <summary>Create, rename, fill, empty or delete a light group.</summary>
    private static object LightGroupSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        using var m = LightGroupManager.GetLightGroupManager(doc);
        var g = GroupOf(m, name, false);
        if (Flag(p, "delete", false))
        {
            if (g == null) throw new ArgumentException($"No light group '{name}' to delete.");
            long gone = g.Id.Value;
            m.DeleteGroup(g.Id);
            return new { action = "deleted", group = name, id = gone };
        }
        string action = "updated";
        if (g == null) { g = m.CreateGroup(name); action = "created"; }
        if (Str(p, "rename") is string nn)
        {
            if (m.GetGroups().Any(x => x.Id != g.Id && string.Equals(x.Name, nn, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"A light group '{nn}' exists.");
            g.Name = nn;
        }
        var add = Lights(doc, p, "add");
        var remove = Lights(doc, p, "remove");
        var have = new HashSet<long>(g.GetLights().Select(i => i.Value));
        foreach (var id in add)
        {
            if (have.Contains(id.Value)) continue;
            try { g.AddLight(id); }
            catch (Exception ex) { throw new ArgumentException($"Light {id.Value} cannot join '{g.Name}': {ex.Message} (the fixture's family needs a light source)."); }
        }
        foreach (var id in remove)
        {
            if (!g.GetLights().Any(i => i == id)) throw new ArgumentException($"Light {id.Value} is not in group '{g.Name}'.");
            g.RemoveLight(id);
        }
        return new { action, group = LightingRead.GroupRow(doc, g) };
    }

    /// <summary>Rendering state per view: a group or single lights on / off, and lights' dimmer.</summary>
    private static object LightViewSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p);
        using var m = LightGroupManager.GetLightGroupManager(doc);
        bool? on = Bool(p, "on");
        double? dim = Dbl(p, "dimmer");
        if (on == null && dim == null) throw new ArgumentException("Give on (true / false) and / or dimmer (0 to 1).");
        if (dim is double dv && (dv < 0 || dv > 1)) throw new ArgumentException("dimmer must be 0 to 1.");
        var groups = new List<object>();
        var lights = new List<object>();
        if (Str(p, "group") is string gs)
        {
            var g = GroupOf(m, gs);
            if (dim != null) throw new ArgumentException("dimmer is per light: give lights, not group.");
            m.SetLightGroupOn(view.Id, g.Id, on.Value);
            groups.Add(new { group = g.Name, on = m.IsLightGroupOn(view.Id, g.Id) });
        }
        var ids = Lights(doc, p, "lights");
        if (ids.Count == 0 && groups.Count == 0) throw new ArgumentException("Give group or lights.");
        foreach (var id in ids)
        {
            if (on is bool b) m.SetLightOn(view.Id, id, b);
            if (dim is double d) m.SetLightDimmer(view.Id, id, d);
            lights.Add(new { id = id.Value, on = m.IsLightOn(view.Id, id), dimmer = Math.Round(m.GetLightDimmer(view.Id, id), 4) });
        }
        return new { view = view.Name, groups, lights };
    }

    // ------------------------------------------------------------------ photometric data of a type

    internal static LightType TypeData(Document doc, ElementType t)
    {
        try { return LightType.GetLightType(doc, t.Id); }
        catch (Exception ex) { throw new ArgumentException($"'{Find.TypeLabel(t)}' has no light source data ({ex.Message}): its family needs Light Source ticked."); }
    }

    private static double Deg(double d) => UnitUtils.ConvertToInternalUnits(d, UnitTypeId.Degrees);

    /// <summary>Photometric data of a lighting fixture type: initial intensity, initial colour, loss factor, light
    /// distribution (spherical, hemispherical, spot, IES photometric web), emit shape, dimming colour and colour filter.</summary>
    private static object LightTypeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var t = (ElementType)c.Editable(Find.TypeOf(doc, NeedRef(p, "type"), BuiltInCategory.OST_LightingFixtures));
        using var lt = TypeData(doc, t);
        var changed = new List<string>();

        if (Sub(p, "intensity") is Obj i)
        {
            string kind = Choice(i, "kind", null, "flux", "luminous", "illuminance", "wattage");
            InitialIntensity v = kind switch
            {
                "flux" => new InitialFluxIntensity(UnitUtils.ConvertToInternalUnits(NeedDbl(i, "lumens"), UnitTypeId.Lumens)),
                "luminous" => new InitialLuminousIntensity(UnitUtils.ConvertToInternalUnits(NeedDbl(i, "candela"), UnitTypeId.Candelas)),
                "illuminance" => new InitialIlluminanceIntensity(U.In(NeedDbl(i, "distance")), UnitUtils.ConvertToInternalUnits(NeedDbl(i, "lux"), UnitTypeId.Lux)),
                "wattage" => new InitialWattageIntensity(UnitUtils.ConvertToInternalUnits(NeedDbl(i, "efficacy"), UnitTypeId.LumensPerWatt),
                                                         UnitUtils.ConvertToInternalUnits(NeedDbl(i, "watts"), UnitTypeId.Watts)),
                _ => throw new ArgumentException("intensity.kind: flux (lumens), luminous (candela), illuminance (lux, distance) or wattage (watts, efficacy)."),
            };
            lt.SetInitialIntensity(v);
            changed.Add("intensity");
        }
        if (Sub(p, "color") is Obj col)
        {
            if (Dbl(col, "temperature") is double k) lt.SetInitialColor(new CustomInitialColor(UnitUtils.ConvertToInternalUnits(k, UnitTypeId.Kelvin)));
            else if (Str(col, "preset") is string ps)
            {
                if (!Enum.TryParse(ps, true, out ColorPreset cp) || !Enum.IsDefined(typeof(ColorPreset), cp))
                    throw new ArgumentException($"color.preset: {string.Join(", ", Enum.GetNames(typeof(ColorPreset)))}.");
                lt.SetInitialColor(new PresetInitialColor(cp));
            }
            else throw new ArgumentException("color: give temperature (K) or preset.");
            changed.Add("color");
        }
        if (Has(p, "loss_factor"))
        {
            if (TryGetObj(p, "loss_factor") is Obj lf)
                lt.SetLossFactor(new AdvancedLossFactor(Dbl(lf, "ballast") ?? 1, Dbl(lf, "lamp_lumen_depreciation") ?? 1, Dbl(lf, "lamp_tilt") ?? 1,
                    Dbl(lf, "luminaire_dirt_depreciation") ?? 1, Dbl(lf, "surface_depreciation") ?? 1, Dbl(lf, "temperature") ?? 1, Dbl(lf, "voltage") ?? 1));
            else
            {
                double f = NeedDbl(p, "loss_factor");
                if (f <= 0 || f > 1) throw new ArgumentException("loss_factor must be > 0 and <= 1 (or an object of the advanced factors).");
                lt.SetLossFactor(new BasicLossFactor(f));
            }
            changed.Add("loss_factor");
        }
        if (Sub(p, "distribution") is Obj d)
        {
            string kind = Choice(d, "kind", null, "spherical", "hemispherical", "spot", "photometric_web");
            LightDistribution v = kind switch
            {
                "spherical" => new SphericalLightDistribution(),
                "hemispherical" => new HemisphericalLightDistribution(),
                "spot" => new SpotLightDistribution(Deg(NeedDbl(d, "beam_angle")), Deg(NeedDbl(d, "field_angle")), Deg(Dbl(d, "tilt") ?? 0)),
                "photometric_web" => Web(d),
                _ => throw new ArgumentException("distribution.kind: spherical, hemispherical, spot or photometric_web."),
            };
            try { lt.SetLightDistribution(v); }
            catch (Exception ex) { throw new ArgumentException($"Revit refused the {kind} distribution: {ex.Message} (the family's light source sets which distribution a type can take)."); }
            changed.Add("distribution");
        }
        if (Sub(p, "shape") is Obj s)
        {
            string kind = Choice(s, "kind", null, "point", "line", "rectangle", "circle");
            LightShape v = kind switch
            {
                "point" => new PointLightShape(),
                "line" => new LineLightShape(U.In(NeedDbl(s, "length"))),
                "rectangle" => new RectangleLightShape(U.In(NeedDbl(s, "length")), U.In(NeedDbl(s, "width"))),
                "circle" => new CircleLightShape(U.In(NeedDbl(s, "diameter"))),
                _ => throw new ArgumentException("shape.kind: point, line, rectangle or circle."),
            };
            try { lt.SetLightShape(v); }
            catch (Exception ex) { throw new ArgumentException($"Revit refused the {kind} shape: {ex.Message} (the family's light source sets the shape)."); }
            changed.Add("shape");
        }
        if (Str(p, "dimming_color") is string dc)
        {
            lt.DimmingColor = Choice(p, "dimming_color", null, "none", "incandescent") == "incandescent" ? LightDimmingColor.Incandescent : LightDimmingColor.None;
            changed.Add("dimming_color");
        }
        if (Has(p, "color_filter"))
        {
            var rgb = Arr(p, "color_filter", 3);
            if (rgb.Count != 3) throw new ArgumentException("color_filter: [r, g, b], 0 to 255.");
            byte B(object o) { int n = Convert.ToInt32(o, CultureInfo.InvariantCulture); if (n < 0 || n > 255) throw new ArgumentException("color_filter values are 0 to 255."); return (byte)n; }
            lt.ColorFilter = new Color(B(rgb[0]), B(rgb[1]), B(rgb[2]));
            changed.Add("color_filter");
        }
        if (changed.Count == 0) throw new ArgumentException("Nothing to set: give intensity, color, loss_factor, distribution, shape, dimming_color or color_filter.");
        return new { type = Find.TypeLabel(t), changed, light = LightingRead.TypeRow(doc, t) };
    }

    private static Obj TryGetObj(Obj p, string name) => Has(p, name) && p[name] is Obj o ? o : null;

    private static PhotometricWebLightDistribution Web(Obj d)
    {
        string file = NeedStr(d, "file");
        if (!System.IO.Path.IsPathRooted(file) || !System.IO.File.Exists(file))
            throw new ArgumentException($"IES file '{file}' not found: give the full path of an .ies file on this computer.");
        return new PhotometricWebLightDistribution(file, Deg(Dbl(d, "tilt") ?? 0));
    }

    // ------------------------------------------------------------------ area and volume settings (G24)

    internal static readonly (string key, SpatialElementType type)[] BoundaryKinds =
        { ("room_boundary", SpatialElementType.Room), ("space_boundary", SpatialElementType.Space), ("area_boundary", SpatialElementType.Area) };

    internal static string BoundaryName(SpatialElementBoundaryLocation b) => b switch
    {
        SpatialElementBoundaryLocation.Finish => "finish",
        SpatialElementBoundaryLocation.Center => "center",
        SpatialElementBoundaryLocation.CoreBoundary => "core_boundary",
        SpatialElementBoundaryLocation.CoreCenter => "core_center",
        _ => b.ToString(),
    };

    /// <summary>Volume computation and the boundary location rooms (and spaces) are measured at.</summary>
    private static object AreaVolumeSettingsSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var s = (AreaVolumeSettings)c.Editable(AreaVolumeSettings.GetAreaVolumeSettings(doc));
        var changed = new List<string>();
        var applied = new List<SpatialElementType>();
        if (Bool(p, "compute_volumes") is bool cv) { s.ComputeVolumes = cv; changed.Add("compute_volumes"); }
        foreach (var (key, type) in BoundaryKinds)
        {
            if (!Has(p, key)) continue;
            string v = Choice(p, key, null, "finish", "center", "core_boundary", "core_center");
            var loc = v switch
            {
                "finish" => SpatialElementBoundaryLocation.Finish,
                "center" => SpatialElementBoundaryLocation.Center,
                "core_boundary" => SpatialElementBoundaryLocation.CoreBoundary,
                _ => SpatialElementBoundaryLocation.CoreCenter,
            };
            applied.Add(type);
            try { s.SetSpatialElementBoundaryLocation(loc, type); }
            catch (Exception ex) { throw new ArgumentException($"{key}: Revit refused {v} ({ex.Message})."); }
            changed.Add(key);
        }
        if (changed.Count == 0) throw new ArgumentException("Nothing to set: give compute_volumes, room_boundary or space_boundary.");
        // Live tests 0.55.0 (Revit 2024 and 2027): after a boundary change new rooms are measured at the new boundary and
        // placed rooms' perimeters follow on 2024, but Revit keeps a placed room's area (on 2027 also its perimeter) at the
        // old boundary until a later boundary change. Nudging base offsets or re-applying the setting in later transactions did not refresh it.
        var result = new Obj
        {
            ["changed"] = changed, ["settings"] = LightingRead.AreaVolumeRow(doc),
            ["note"] = applied.Count > 0 ? "New rooms / spaces are measured at the new boundary now; Revit keeps placed ones' area (on Revit 2027 also perimeter) at the old boundary until it re-measures them." : null,
        };
        return result;
    }

    /// <summary>Move rooms, spaces or areas (their reference point) back to the default location in their region.</summary>
    private static object SpatialRecenter(EditContext c, Obj p)
    {
#if REVIT2024
        throw new InvalidOperationException("spatial_recenter needs Revit 2027 (SpatialElement.Recenter is new in the 2027 API).");
        // parameters read on Revit 2027 only: ids
#else
        var doc = c.Doc;
        var rows = new List<object>();
        foreach (var e in c.Elements(p, "ids", 2000))
        {
            if (e is not SpatialElement se) throw new ArgumentException($"Element {e.Id.Value} is not a room, space or area.");
            var before = (se.Location as LocationPoint)?.Point;
            if (se.Location == null || se.Area <= 0) throw new ArgumentException($"{se.SpatialElementType} {se.Id.Value} is not placed / not enclosed: nothing to recenter.");
            se.Recenter();
            doc.Regenerate();
            var after = (se.Location as LocationPoint)?.Point;
            rows.Add(new { id = se.Id.Value, kind = se.SpatialElementType.ToString(), name = se.Name,
                           from = before == null ? null : U.Xyz(before), to = after == null ? null : U.Xyz(after),
                           moved = before != null && after != null && !before.IsAlmostEqualTo(after) });
        }
        return new { recentered = rows };
#endif
    }
}
