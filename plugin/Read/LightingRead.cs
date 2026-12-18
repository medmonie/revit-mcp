using Autodesk.Revit.DB.Lighting;

namespace RevitMcpBridge;

/// <summary>Reads for gaps G19 and G24: light groups (and their state in a view), photometric data of lighting fixture
/// types, and the area and volume settings.</summary>
internal static class LightingRead
{
    private static double O(double v, ForgeTypeId unit, int digits = 3) => Math.Round(UnitUtils.ConvertFromInternalUnits(v, unit), digits);
    private static double Deg(double v) => O(v, UnitTypeId.Degrees, 2);

    public static object Lighting(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        using var m = LightGroupManager.GetLightGroupManager(doc);
        var groups = m.GetGroups().Select(g => GroupRow(doc, g)).ToList();
        object viewState = null;
        if (Has(p, "view"))
        {
            var view = Find.ViewOrActive(doc, p);
            var lights = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_LightingFixtures).WhereElementIsNotElementType()
                .Select(e => e.Id).Take(Int(p, "max_lights", 500, 1, 5000)).ToList();
            var lightRows = new List<object>();
            foreach (var id in lights)
            {
                try { lightRows.Add(new { id = id.Value, on = m.IsLightOn(view.Id, id), dimmer = Math.Round(m.GetLightDimmer(view.Id, id), 4) }); }
                catch { /* a fixture without a light source has no rendering state */ }
            }
            viewState = new
            {
                view = view.Name,
                groups = m.GetGroups().Select(g => new { group = g.Name, on = SafeOn(m, view.Id, g.Id) }).ToList(),
                lights = lightRows,
            };
        }
        var types = new List<object>();
        IEnumerable<ElementType> pick = Has(p, "types")
            ? StrList(p, "types", 200).Select(s => Find.TypeOf(doc, s, BuiltInCategory.OST_LightingFixtures))
            : new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_LightingFixtures).WhereElementIsElementType().Cast<ElementType>();
        foreach (var t in pick.Take(Int(p, "max_types", 200, 1, 2000))) types.Add(new { type = Find.TypeLabel(t), id = t.Id.Value, light = TypeRow(doc, t) });
        return new
        {
            groups,
            viewState,
            types,
            units = "flux lm, luminous intensity cd, illuminance lux at distance (model units), wattage W, efficacy lm/W, colour K, angles degrees, shape sizes in model units",
        };
    }

    private static bool? SafeOn(LightGroupManager m, ElementId view, ElementId g)
    {
        try { return m.IsLightGroupOn(view, g); } catch { return null; }
    }

    internal static object GroupRow(Document doc, LightGroup g)
    {
        var ids = g.GetLights().ToList();
        return new { id = g.Id.Value, name = g.Name, count = ids.Count, lights = ids.Select(i => new { id = i.Value, name = doc.GetElement(i)?.Name }).ToList() };
    }

    /// <summary>The photometric data of one lighting fixture type, or hasLightSource false.</summary>
    internal static object TypeRow(Document doc, ElementType t)
    {
        LightType lt;
        try { lt = LightType.GetLightType(doc, t.Id); }
        catch { return new { hasLightSource = false }; }
        using (lt)
        {
            object intensity = lt.GetInitialIntensity() switch
            {
                InitialFluxIntensity f => new { kind = "flux", lumens = O(f.Flux, UnitTypeId.Lumens) },
                InitialLuminousIntensity l => new { kind = "luminous", candela = O(l.Luminosity, UnitTypeId.Candelas) },
                InitialIlluminanceIntensity i => (object)new { kind = "illuminance", lux = O(i.Illuminance, UnitTypeId.Lux), distance = U.Out(i.Distance) },
                InitialWattageIntensity w => new { kind = "wattage", watts = O(w.Wattage, UnitTypeId.Watts), efficacy = O(w.Efficacy, UnitTypeId.LumensPerWatt) },
                var other => new { kind = other?.GetType().Name },
            };
            object color = lt.GetInitialColor() switch
            {
                PresetInitialColor pc => new { preset = pc.Preset.ToString(), temperatureK = O(pc.TemperatureValue, UnitTypeId.Kelvin, 0) },
                var other => (object)new { temperatureK = other == null ? (double?)null : O(other.TemperatureValue, UnitTypeId.Kelvin, 0) },
            };
            object loss = lt.GetLossFactor() switch
            {
                BasicLossFactor b => new { kind = "basic", value = Math.Round(b.LossFactor, 4) },
                AdvancedLossFactor a => (object)new { kind = "advanced", value = Math.Round(a.LossFactorValue, 4), ballast = a.BallastLossFactor, lampLumenDepreciation = a.LampLumenDepreciation,
                                                      lampTilt = a.LampTiltLossFactor, luminaireDirtDepreciation = a.LuminaireDirtDepreciation, surfaceDepreciation = a.SurfaceDepreciationLossFactor,
                                                      temperature = a.TemperatureLossFactor, voltage = a.VoltageLossFactor },
                var other => new { kind = other?.GetType().Name, value = other == null ? 0 : Math.Round(other.LossFactorValue, 4) },
            };
            object distribution = lt.GetLightDistribution() switch
            {
                SpotLightDistribution s => new { kind = "spot", beamAngle = Deg(s.SpotBeamAngle), fieldAngle = Deg(s.SpotFieldAngle), tilt = Deg(s.TiltAngle) },
                PhotometricWebLightDistribution w => (object)new { kind = "photometric_web", file = w.PhotometricWebFile, tilt = Deg(w.TiltAngle) },
                HemisphericalLightDistribution => new { kind = "hemispherical" },
                SphericalLightDistribution => new { kind = "spherical" },
                var other => new { kind = other?.GetType().Name },
            };
            object shape = lt.GetLightShape() switch
            {
                LineLightShape l => new { kind = "line", length = U.Out(l.EmitLength) },
                RectangleLightShape r => (object)new { kind = "rectangle", length = U.Out(r.EmitLength), width = U.Out(r.EmitWidth) },
                CircleLightShape c => new { kind = "circle", diameter = U.Out(c.EmitDiameter) },
                PointLightShape => new { kind = "point" },
                var other => new { kind = other?.GetType().Name },
            };
            var cf = lt.ColorFilter;
            return new
            {
                hasLightSource = true, intensity, color, lossFactor = loss, distribution, shape,
                dimmingColor = lt.DimmingColor == LightDimmingColor.Incandescent ? "incandescent" : "none",
                colorFilter = cf == null || !cf.IsValid ? null : new[] { (int)cf.Red, (int)cf.Green, (int)cf.Blue },
            };
        }
    }

    public static object AreaVolumeSettings(Rc rc, Obj p) => AreaVolumeRow(rc.Doc);

    internal static object AreaVolumeRow(Document doc)
    {
        var s = Autodesk.Revit.DB.AreaVolumeSettings.GetAreaVolumeSettings(doc);
        var b = new Dictionary<string, string>();
        foreach (var (key, type) in LightingOps.BoundaryKinds)
        {
            try { b[key] = LightingOps.BoundaryName(s.GetSpatialElementBoundaryLocation(type)); }
            catch { b[key] = null; }
        }
        return new { computeVolumes = s.ComputeVolumes, roomBoundary = b["room_boundary"], spaceBoundary = b["space_boundary"], areaBoundary = b["area_boundary"] };
    }
}
