using Autodesk.Revit.DB.Electrical;

namespace RevitMcpBridge;

/// <summary>Reads for phase 25 electrical standards: cable standards (Revit 2027) and circuit naming schemes.</summary>
internal static class CableRead
{
    /// <summary>Circuit naming schemes with their parts, the project default, and the parameters a scheme can use.</summary>
    public static object CircuitNamingSchemes(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var defaultId = CircuitNamingSchemeSettings.GetCircuitNamingSchemeSettings(doc).CircuitNamingSchemeId;
        var panels = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_ElectricalEquipment).OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>().Where(f => f.MEPModel is ElectricalEquipment).Take(500)
            .Select(f =>
            {
                var eq = (ElectricalEquipment)f.MEPModel;
                string scheme;
                try { scheme = doc.GetElement(eq.CircuitNamingSchemeId)?.Name; } catch { scheme = null; }
                string kind;
                try { kind = eq.GetCircuitNamingSchemeType().ToString(); } catch { kind = null; }
                return new { id = f.Id.Value, panel = ElectricalRead.Shown(f, "RBS_ELEC_PANEL_NAME"), scheme, kind };
            }).ToList();
        object parameters = Flag(p, "parameters", false)
            ? CableOps.NamingParameters(doc).Select(a => new { name = a.name, builtin = a.builtin }).ToList()
            : null;
        return new
        {
            defaultScheme = doc.GetElement(defaultId)?.Name,
            schemes = CableOps.Schemes(doc).Select(s => CableOps.SchemeRow(doc, s, defaultId)).ToList(),
            panels, parameters,
            note = parameters == null ? "parameters: true lists the circuit parameters a scheme can combine." : null,
        };
    }

#if REVIT2024
    public static object CableStandards(Rc rc, Obj p) =>
        throw new InvalidOperationException("cable_standards needs Revit 2027 (cable types and sizes do not exist before).");
#else
    public static object CableStandards(Rc rc, Obj p) => Standards(rc.Doc);

    private static double Mm(double feet) => Math.Round(feet * 304.8, 3);

    internal static object Standards(Document doc)
    {
        string Cond(ElementId id) => id == null || id == ElementId.InvalidElementId ? null : ConductorSize.GetConductorSize(doc, id)?.Name;
        return new
        {
            conductorMaterials = ConductorMaterial.GetConductorMaterialIds(doc).Select(i => ConductorMaterial.GetConductorMaterial(doc, i).Name).ToList(),
            insulationMaterials = InsulationMaterial.GetInsulationMaterialIds(doc).Select(i => InsulationMaterial.GetInsulationMaterial(doc, i).Name).ToList(),
            temperatureRatings = TemperatureRating.GetTemperatureRatingIds(doc).Select(i => TemperatureRating.GetTemperatureRating(doc, i).Name).ToList(),
            conductorSizes = ConductorSize.GetConductorSizeIds(doc).Select(i => ConductorSize.GetConductorSize(doc, i))
                .Select(s => new { name = s.Name, diameterMm = Mm(s.Diameter) }).ToList(),
            cableSizes = CableSize.GetCableSizeIds(doc).Select(i => CableSize.GetCableSize(doc, i)).Select(s => new
            {
                name = s.Name, hot = Cond(s.HotConductorSize), hotCount = s.NumberOfHotConductors,
                neutral = Cond(s.NeutralConductorSize), neutralCount = s.NumberOfNeutralConductors,
                ground = Cond(s.GroundConductorSize), groundCount = s.NumberOfGroundConductors,
                other = Cond(s.OtherConductorSize), otherCount = s.NumberOfOtherConductors, comments = s.Comments,
            }).ToList(),
            cableTypes = CableType.GetCableTypeIds(doc).Select(i => doc.GetElement(i) as CableType).Where(t => t != null).Select(t => new
            {
                id = t.Id.Value, name = t.Name, core = t.CoreType.ToString(),
                conductorMaterial = Named(t.ConductorMaterial, x => ConductorMaterial.GetConductorMaterial(doc, x).Name),
                insulation = Named(t.InsulationMaterial, x => InsulationMaterial.GetInsulationMaterial(doc, x).Name),
                temperatureRating = Named(t.TemperatureRating, x => TemperatureRating.GetTemperatureRating(doc, x).Name),
                sizes = t.GetUsableCableSizeIds().Select(x => CableSize.GetCableSize(doc, x).Name).ToList(),
            }).ToList(),
            units = "conductor diameters in mm",
        };
    }

    private static string Named(ElementId id, Func<ElementId, string> name)
    {
        if (id == null || id == ElementId.InvalidElementId) return null;
        try { return name(id); } catch { return null; }
    }

    internal static object CircuitCable(Document doc, ElectricalSystem s)
    {
        string Cond(ElementId id) => Named(id, x => ConductorSize.GetConductorSize(doc, x).Name);
        return new
        {
            id = s.Id.Value, circuit = s.CircuitNumber, panel = s.PanelName,
            cableType = doc.GetElement(s.CableType)?.Name,
            cableSize = Named(s.CableSize, x => CableSize.GetCableSize(doc, x).Name),
            runs = s.RunsNumber, hot = Cond(s.HotConductorSize), hotCount = s.HotConductorsNumber,
            neutral = Cond(s.NeutralConductorSize), neutralCount = s.NeutralConductorsNumber,
            ground = Cond(s.GroundConductorSize), groundCount = s.GroundConductorsNumber,
        };
    }
#endif
}
