using Autodesk.Revit.DB.Electrical;

namespace RevitMcpBridge;

/// <summary>Phase 25 (gaps G16, G17): cable standards (Revit 2027: conductor materials, insulation, temperature ratings,
/// conductor sizes, cable sizes, cable types), cable type / size on circuits, and circuit naming schemes. Every name, size
/// and count is the office standard's, as given; nothing is sized or chosen here.</summary>
internal static class CableOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["cable_standards_create"] = CableStandardsCreate;
        ops["circuit_cable_set"] = CircuitCableSet;
        ops["circuit_naming_scheme_set"] = CircuitNamingSchemeSet;
    }

    // ------------------------------------------------------------------ circuit naming (2024, 2027)

    /// <summary>The parameters a circuit naming scheme can combine: those of the Electrical Circuits category.</summary>
    internal static List<(ElementId id, string name, string builtin)> NamingParameters(Document doc)
    {
        var cat = new ElementId(BuiltInCategory.OST_ElectricalCircuit);
        var ids = ParameterFilterUtilities.GetFilterableParametersInCommon(doc, new List<ElementId> { cat });
        var rows = new List<(ElementId, string, string)>();
        foreach (var id in ids)
        {
            if (id.Value < 0)
            {
                var bip = (BuiltInParameter)id.Value;
                string label;
                try { label = LabelUtils.GetLabelFor(bip); } catch { label = bip.ToString(); }
                rows.Add((id, label, bip.ToString()));
            }
            else if (doc.GetElement(id) is ParameterElement pe) rows.Add((id, pe.Name, null));
        }
        return rows.OrderBy(r => r.Item2, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static string ParamName(Document doc, ElementId id)
    {
        if (id == null || id == ElementId.InvalidElementId) return null;
        if (id.Value < 0) { try { return LabelUtils.GetLabelFor((BuiltInParameter)id.Value); } catch { return ((BuiltInParameter)id.Value).ToString(); } }
        return doc.GetElement(id)?.Name;
    }

    private static ElementId NamingParam(Document doc, string spec, List<(ElementId id, string name, string builtin)> all)
    {
        var hit = all.Where(a => string.Equals(a.name, spec, StringComparison.OrdinalIgnoreCase)
                              || string.Equals(a.builtin, spec, StringComparison.OrdinalIgnoreCase)).ToList();
        if (hit.Count == 1) return hit[0].id;
        if (hit.Count > 1) throw new ArgumentException($"'{spec}' matches {hit.Count} parameters ({string.Join(", ", hit.Select(h => h.builtin ?? h.name))}): give the built-in name.");
        if (Enum.TryParse(spec, true, out BuiltInParameter bip) && Enum.IsDefined(typeof(BuiltInParameter), bip)) return new ElementId(bip);
        throw new ArgumentException($"No electrical circuit parameter '{spec}'. Parameters: {string.Join(", ", all.Select(a => a.name).Distinct().Take(120))}.");
    }

    internal static object SchemeRow(Document doc, CircuitNamingScheme s, ElementId defaultId) => new
    {
        id = s.Id.Value, name = s.Name, isDefault = s.Id == defaultId,
        parts = s.GetCombinedParameters().Select(d => new { parameter = ParamName(doc, d.ParamId), builtin = d.ParamId.Value < 0 ? ((BuiltInParameter)d.ParamId.Value).ToString() : null,
                                                    category = d.CategoryId == null || d.CategoryId == ElementId.InvalidElementId ? null : d.CategoryId.Value.ToString(CultureInfo.InvariantCulture),
                                                    prefix = d.Prefix, suffix = d.Suffix, separator = d.Separator }).ToList(),
    };

    private static TableCellCombinedParameterData Copy(TableCellCombinedParameterData d, ElementId cat)
    {
        var x = TableCellCombinedParameterData.Create();
        x.ParamId = d.ParamId; x.CategoryId = cat; x.Prefix = d.Prefix; x.Suffix = d.Suffix; x.Separator = d.Separator;
        return x;
    }

    internal static List<CircuitNamingScheme> Schemes(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(CircuitNamingScheme)).Cast<CircuitNamingScheme>().OrderBy(s => s.Name).ToList();

    /// <summary>A circuit naming scheme from the engineer's parts (create, or replace an existing one's parts with
    /// if_exists: update); optionally the project default and / or used by given panels.</summary>
    private static object CircuitNamingSchemeSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        string ifExists = Choice(p, "if_exists", "fail", "fail", "skip", "update");
        var existing = Schemes(doc).FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        CircuitNamingScheme scheme = existing;
        string action;
        if (existing != null && ifExists == "fail") throw new ArgumentException($"A circuit naming scheme '{name}' exists. Give if_exists: skip or update.");
        if (existing != null && ifExists == "skip") action = "skipped";
        else
        {
            var parts = ObjList(p, "parts", 20, required: existing == null);
            var data = new List<TableCellCombinedParameterData>();
            if (parts != null)
            {
                var all = NamingParameters(doc);
                var cat = new ElementId(BuiltInCategory.OST_ElectricalCircuit);
                foreach (var part in parts)
                {
                    var d = TableCellCombinedParameterData.Create();
                    d.ParamId = NamingParam(doc, NeedStr(part, "parameter"), all);
                    d.CategoryId = cat;
                    d.Prefix = Str(part, "prefix") ?? "";
                    d.Suffix = Str(part, "suffix") ?? "";
                    d.Separator = Str(part, "separator") ?? "";
                    data.Add(d);
                }
                if (data.Count == 0) throw new ArgumentException("'parts' needs at least one {parameter, prefix?, suffix?, separator?}.");
                if (!CircuitNamingScheme.IsValidCombinedParameters(doc, data))
                {
                    // Revit's own schemes carry no category on their parts; try that before refusing.
                    foreach (var d in data) d.CategoryId = ElementId.InvalidElementId;
                    if (!CircuitNamingScheme.IsValidCombinedParameters(doc, data))
                    {
                        var bad = data.Where(d => !CircuitNamingScheme.IsValidCombinedParameters(doc, new List<TableCellCombinedParameterData> { Copy(d, ElementId.InvalidElementId) })
                                               && !CircuitNamingScheme.IsValidCombinedParameters(doc, new List<TableCellCombinedParameterData> { Copy(d, cat) }))
                                      .Select(d => ParamName(doc, d.ParamId)).ToList();
                        throw new ArgumentException("Revit does not accept these parts for a circuit naming scheme"
                            + (bad.Count > 0 ? $": not accepted on their own: {string.Join(", ", bad)}" : " together (each parameter once)") + ".");
                    }
                }
            }
            if (existing == null)
            {
                if (!CircuitNamingScheme.IsNameUnique(doc, name)) throw new ArgumentException($"Revit says the name '{name}' is taken.");
                scheme = CircuitNamingScheme.Create(doc, name, data);
                action = "created";
            }
            else
            {
                if (data.Count > 0) ((CircuitNamingScheme)c.Editable(existing)).SetCombinedParameters(data);
                action = "updated";
            }
        }
        var settings = CircuitNamingSchemeSettings.GetCircuitNamingSchemeSettings(doc);
        if (Flag(p, "make_default", false))
        {
            if (!CircuitNamingSchemeSettings.IsValidCircuitNamingSchemeId(doc, scheme.Id)) throw new InvalidOperationException("Revit does not accept this scheme as the project default.");
            settings.CircuitNamingSchemeId = scheme.Id;
        }
        var panelsDone = new List<object>();
        if (Has(p, "panels"))
        {
            foreach (var spec in StrList(p, "panels", 200))
            {
                var panel = ElectricalOps.Panel(c, spec, "'panels'");
                var eq = panel.MEPModel as ElectricalEquipment ?? throw new ArgumentException($"'{spec}' is not electrical equipment.");
                if (!ElectricalEquipment.IsValidCircuitNamingSchemeId(doc, scheme.Id)) throw new ArgumentException($"Panel '{spec}' does not accept scheme '{scheme.Name}'.");
                eq.CircuitNamingSchemeId = scheme.Id;
                panelsDone.Add(new { id = panel.Id.Value, panel = ElectricalRead.Shown(panel, "RBS_ELEC_PANEL_NAME") });
            }
        }
        return new { action, scheme = SchemeRow(doc, scheme, settings.CircuitNamingSchemeId), panels = panelsDone };
    }

#if REVIT2024
    private static object CableStandardsCreate(EditContext c, Obj p) =>
        throw new InvalidOperationException("cable_standards_create needs Revit 2027 (cable types and sizes do not exist before).");
    // parameters read on Revit 2027 only: conductor_materials, insulation_materials, temperature_ratings, conductor_sizes, cable_sizes, cable_types, if_exists

    private static object CircuitCableSet(EditContext c, Obj p) =>
        throw new InvalidOperationException("circuit_cable_set needs Revit 2027 (circuits have no cable type or size before).");
    // parameters read on Revit 2027 only: circuits, cable_type, cable_size
#else
    // ------------------------------------------------------------------ cable standards (2027)

    /// <summary>Cable standards from the office standard: conductor materials, insulation materials, temperature ratings,
    /// conductor sizes (diameter), cable sizes (conductor sizes and counts) and cable types (materials, rating, core,
    /// the sizes it may use). Names that exist are failed, skipped or updated (if_exists).</summary>
    private static object CableStandardsCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string ifExists = Choice(p, "if_exists", "fail", "fail", "skip", "update");
        var made = new List<object>();
        void Note(string kind, string name, string action) => made.Add(new { kind, name, action });
        bool any = false;

        // Simple named lists: materials, insulation, temperature ratings.
        void Named(string key, string kind, Func<Document, string, ElementId> byName, Func<Document, object> create, Action<object, string> setName)
        {
            if (!Has(p, key)) return;
            any = true;
            foreach (var n in StrList(p, key, 100))
            {
                var id = byName(doc, n);
                if (id != null && id != ElementId.InvalidElementId)
                {
                    if (ifExists == "fail") throw new ArgumentException($"A {kind} '{n}' exists. Give if_exists: skip or update.");
                    Note(kind, n, "exists");
                    continue;
                }
                var o = create(doc);
                setName(o, n);
                Note(kind, n, "created");
            }
        }
        Named("conductor_materials", "conductor material", ConductorMaterial.GetConductorMaterialIdByName, d => ConductorMaterial.Create(d), (o, n) => ((ConductorMaterial)o).Name = n);
        Named("insulation_materials", "insulation material", InsulationMaterial.GetInsulationMaterialIdByName, d => InsulationMaterial.Create(d), (o, n) => ((InsulationMaterial)o).Name = n);
        Named("temperature_ratings", "temperature rating", TemperatureRating.GetTemperatureRatingIdByName, d => TemperatureRating.Create(d), (o, n) => ((TemperatureRating)o).Name = n);

        if (Has(p, "conductor_sizes"))
        {
            any = true;
            foreach (var row in ObjList(p, "conductor_sizes", 200))
            {
                string n = NeedStr(row, "name");
                double dia = U.In(NeedDbl(row, "diameter"));
                if (dia <= 0) throw new ArgumentException($"Conductor size '{n}': diameter must be > 0.");
                var id = ConductorSize.GetConductorSizeIdByName(doc, n);
                ConductorSize cs;
                if (id != null && id != ElementId.InvalidElementId)
                {
                    if (ifExists == "fail") throw new ArgumentException($"A conductor size '{n}' exists. Give if_exists: skip or update.");
                    if (ifExists == "skip") { Note("conductor size", n, "skipped"); continue; }
                    cs = ConductorSize.GetConductorSize(doc, id);
                    cs.Diameter = dia;
                    Note("conductor size", n, "updated");
                    continue;
                }
                cs = ConductorSize.Create(doc);
                cs.Name = n;
                cs.Diameter = dia;
                Note("conductor size", n, "created");
            }
        }

        if (Has(p, "cable_sizes"))
        {
            any = true;
            foreach (var row in ObjList(p, "cable_sizes", 200))
            {
                string n = NeedStr(row, "name");
                var id = CableSize.GetCableSizeIdByName(doc, n);
                CableSize cs;
                string action;
                if (id != null && id != ElementId.InvalidElementId)
                {
                    if (ifExists == "fail") throw new ArgumentException($"A cable size '{n}' exists. Give if_exists: skip or update.");
                    if (ifExists == "skip") { Note("cable size", n, "skipped"); continue; }
                    cs = CableSize.GetCableSize(doc, id);
                    action = "updated";
                }
                else { cs = CableSize.Create(doc); cs.Name = n; action = "created"; }
                ElementId Cond(string key)
                {
                    string s = Str(row, key);
                    if (s == null) return null;
                    var cid = ConductorSize.GetConductorSizeIdByName(doc, s);
                    if (cid == null || cid == ElementId.InvalidElementId)
                        throw new ArgumentException($"Cable size '{n}': no conductor size '{s}' (cable_standards lists them; conductor_sizes makes them).");
                    return cid;
                }
                int? Count(string key) => Has(row, key) ? Int(row, key, 0, 0, 50) : (int?)null;
                if (Cond("hot_size") is ElementId h) cs.HotConductorSize = h;
                if (Count("hot_count") is int hc) cs.NumberOfHotConductors = hc;
                if (Cond("neutral_size") is ElementId ne) cs.NeutralConductorSize = ne;
                if (Count("neutral_count") is int nc) cs.NumberOfNeutralConductors = nc;
                if (Cond("ground_size") is ElementId g) cs.GroundConductorSize = g;
                if (Count("ground_count") is int gc) cs.NumberOfGroundConductors = gc;
                if (Cond("other_size") is ElementId o) cs.OtherConductorSize = o;
                if (Count("other_count") is int oc) cs.NumberOfOtherConductors = oc;
                if (Str(row, "comments") is string cm) cs.Comments = cm;
                Note("cable size", n, action);
            }
        }

        if (Has(p, "cable_types"))
        {
            any = true;
            foreach (var row in ObjList(p, "cable_types", 100))
            {
                string n = NeedStr(row, "name");
                var id = CableType.GetCableTypeId(doc, n);
                CableType ct;
                string action;
                if (id != null && id != ElementId.InvalidElementId)
                {
                    if (ifExists == "fail") throw new ArgumentException($"A cable type '{n}' exists. Give if_exists: skip or update.");
                    if (ifExists == "skip") { Note("cable type", n, "skipped"); continue; }
                    ct = (CableType)doc.GetElement(id);
                    c.Editable(ct);
                    action = "updated";
                }
                else { ct = CableType.Create(doc); ct.Name = n; action = "created"; }
                ElementId Need(string key, Func<Document, string, ElementId> byName, string kind)
                {
                    string s = Str(row, key);
                    if (s == null) return null;
                    var r = byName(doc, s);
                    if (r == null || r == ElementId.InvalidElementId) throw new ArgumentException($"Cable type '{n}': no {kind} '{s}' (cable_standards lists them).");
                    return r;
                }
                if (Need("conductor_material", ConductorMaterial.GetConductorMaterialIdByName, "conductor material") is ElementId cmId) ct.ConductorMaterial = cmId;
                if (Need("insulation", InsulationMaterial.GetInsulationMaterialIdByName, "insulation material") is ElementId inId) ct.InsulationMaterial = inId;
                if (Need("temperature_rating", TemperatureRating.GetTemperatureRatingIdByName, "temperature rating") is ElementId trId) ct.TemperatureRating = trId;
                if (Str(row, "core") is string core)
                    ct.CoreType = core.Equals("single", StringComparison.OrdinalIgnoreCase) ? CoreType.SingleCore
                                : core.Equals("multi", StringComparison.OrdinalIgnoreCase) ? CoreType.MultiCore
                                : throw new ArgumentException($"Cable type '{n}': core must be single or multi.");
                if (Has(row, "sizes"))
                {
                    var want = new HashSet<long>();
                    foreach (var s in StrList(row, "sizes", 200))
                    {
                        var sid = CableSize.GetCableSizeIdByName(doc, s);
                        if (sid == null || sid == ElementId.InvalidElementId) throw new ArgumentException($"Cable type '{n}': no cable size '{s}'.");
                        want.Add(sid.Value);
                    }
                    foreach (var sid in CableSize.GetCableSizeIds(doc)) ct.SetCableSizeUsable(sid, want.Contains(sid.Value));
                }
                Note("cable type", n, action);
            }
        }
        if (!any) throw new ArgumentException("Give at least one of conductor_materials, insulation_materials, temperature_ratings, conductor_sizes, cable_sizes, cable_types.");
        return new { results = made, standards = CableRead.Standards(doc) };
    }

    /// <summary>Cable type and / or cable size on circuits (Revit 2027). The size must be one the cable type may use.</summary>
    private static object CircuitCableSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var ids = c.Elements(p, "circuits", 500);
        string typeName = Str(p, "cable_type"), sizeName = Str(p, "cable_size");
        if (typeName == null && sizeName == null) throw new ArgumentException("Give cable_type and / or cable_size.");
        ElementId typeId = null, sizeId = null;
        if (typeName != null)
        {
            typeId = CableType.GetCableTypeId(doc, typeName);
            if (typeId == null || typeId == ElementId.InvalidElementId)
                throw new ArgumentException($"No cable type '{typeName}'. Cable types: {string.Join(", ", CableType.GetCableTypeIds(doc).Select(i => doc.GetElement(i)?.Name))}.");
        }
        if (sizeName != null)
        {
            sizeId = CableSize.GetCableSizeIdByName(doc, sizeName);
            if (sizeId == null || sizeId == ElementId.InvalidElementId) throw new ArgumentException($"No cable size '{sizeName}' (cable_standards lists them).");
        }
        var rows = new List<object>();
        foreach (var e in ids)
        {
            if (!(c.Editable(e) is ElectricalSystem sys)) throw new ArgumentException($"{e.Id.Value} is not an electrical circuit.");
            if (typeId != null) sys.CableType = typeId;
            if (sizeId != null)
            {
                var ct = doc.GetElement(sys.CableType) as CableType;
                if (ct != null && !ct.IsCableSizeUsable(sizeId))
                    throw new ArgumentException($"Cable type '{ct.Name}' may not use size '{sizeName}'. Usable: {string.Join(", ", ct.GetUsableCableSizeIds().Select(i => CableSize.GetCableSize(doc, i).Name))}.");
                sys.CableSize = sizeId;
            }
            rows.Add(CableRead.CircuitCable(doc, sys));
        }
        doc.Regenerate();
        return new { circuits = rows };
    }
#endif
}
