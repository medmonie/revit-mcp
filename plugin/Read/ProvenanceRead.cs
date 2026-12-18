using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitMcpBridge;

/// <summary>Roadmap phase 24 reads (0.50.0, G32, G33): the MCP provenance stamps in the model; on Revit 2027 the
/// materials' embodied carbon assets and the extended properties links. Read only.</summary>
internal static class ProvenanceRead
{
    private static object Row(Document doc, Element e, Obj stamp) => new
    {
        id = e.Id.Value, category = e.Category?.Name, name = SafeName(e), stamp,
    };

    private static string SafeName(Element e) { try { return e.Name; } catch { return null; } }

    public static object ProvenanceList(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        int limit = Int(p, "limit", 200, 1, 5000);
        var s = Schema.Lookup(Provenance.SchemaGuid);
        if (Has(p, "ids"))
        {
            var rows = new List<object>();
            foreach (var id in Ids(p, "ids", 5000))
            {
                var e = doc.GetElement(id) ?? throw new ArgumentException($"No element {id.Value}.");
                rows.Add(Row(doc, e, s == null ? null : Provenance.Read(e, s)));
            }
            return new { elements = rows, note = s == null ? "No element in this model has an MCP provenance stamp yet (the schema is not in the model)." : null };
        }
        if (s == null)
            return new { stamped = 0, operations = Array.Empty<object>(), elements = Array.Empty<object>(),
                         note = "No element in this model has an MCP provenance stamp yet (the schema is not in the model)." };
        string op = Str(p, "operation_id");
        var stamped = new FilteredElementCollector(doc).WherePasses(new ExtensibleStorageFilter(Provenance.SchemaGuid))
            .Select(e => (e, st: Provenance.Read(e, s))).Where(x => x.st != null).ToList();
        string Of(Obj st, string part, string key) => (st[part] as Obj)?[key] as string;
        if (op != null)
        {
            var hits = stamped.Where(x => Of(x.st, "created", "operationId") == op || Of(x.st, "changed", "operationId") == op).ToList();
            return new
            {
                operationId = op, count = hits.Count,
                created = hits.Count(x => Of(x.st, "created", "operationId") == op),
                elements = hits.Take(limit).Select(x => Row(doc, x.e, x.st)).ToList(), truncated = hits.Count > limit,
                note = "An element changed again by a later MCP edit shows only that later change; its creator stays recorded.",
            };
        }
        var ops = stamped.SelectMany(x => new[] { (id: Of(x.st, "created", "operationId"), x.st, created: true), (id: Of(x.st, "changed", "operationId"), x.st, created: false) })
            .Where(x => !string.IsNullOrEmpty(x.id))
            .GroupBy(x => x.id)
            .Select(g => new
            {
                operationId = g.Key,
                operations = g.Select(x => Of(x.st, x.created ? "created" : "changed", "operations")).FirstOrDefault(),
                user = g.Select(x => Of(x.st, x.created ? "created" : "changed", "user")).FirstOrDefault(),
                utc = g.Select(x => Of(x.st, x.created ? "created" : "changed", "utc")).Max(),
                created = g.Count(x => x.created),
                lastChanged = g.Count(x => !x.created && Of(x.st, "created", "operationId") != g.Key),
            })
            .OrderByDescending(x => x.utc).Take(limit).ToList();
        return new { stamped = stamped.Count, operations = ops,
                     note = "Pass operation_id for that edit's elements, or ids for single elements. created: elements the edit made; lastChanged: elements it changed that no later MCP edit changed again." };
    }

#if REVIT2024
    public static object MaterialCarbon(Rc rc, Obj p) =>
        throw new InvalidOperationException("material_carbon needs Revit 2027 (embodied carbon assets do not exist before).");
    // parameters read on Revit 2027 only: materials, used_only

    public static object ExtendedProperties(Rc rc, Obj p) =>
        throw new InvalidOperationException("extended_properties needs Revit 2027 (extended properties links do not exist before).");
    // parameters read on Revit 2027 only: limit
#else
    internal static object Carbon(Document doc, Material m)
    {
        var pse = m.EmbodiedCarbonAssetId == ElementId.InvalidElementId ? null : doc.GetElement(m.EmbodiedCarbonAssetId) as PropertySetElement;
        if (pse == null) return null;
        var a = CarbonOps.AssetOf(pse);
        if (a == null) return new { assetId = pse.Id.Value, asset = pse.Name };
        bool has = a.CarbonCoefficientUnitType != EmbodiedCarbonCoefficientUnitType.Undefined;
        return new
        {
            assetId = pse.Id.Value, asset = a.Name,
            coefficient = has ? CarbonOps.ToUser(a.CarbonCoefficient, a.CarbonCoefficientUnitType) : (double?)null,
            unit = has ? CarbonOps.UnitName(a.CarbonCoefficientUnitType) : null, unitLabel = has ? CarbonOps.UnitLabel(a.CarbonCoefficientUnitType) : null,
            provider = a.ProviderName, category = a.CategoryName,
            source = pse.get_Parameter(BuiltInParameter.MATERIAL_ASSET_PARAM_SOURCE)?.AsString(),
        };
    }

    public static object MaterialCarbon(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        bool all = Flag(p, "include_without", false);
        var want = StrList(p, "materials", 500, false);
        var mats = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
            .Where(m => want == null || want.Any(w => string.Equals(w, m.Name, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(m => m.Name).ToList();
        var rows = mats.Select(m => new { id = m.Id.Value, material = m.Name, carbon = Carbon(doc, m) })
            .Where(r => all || want != null || r.carbon != null).ToList();
        return new { materials = rows, withCarbon = rows.Count(r => r.carbon != null),
                     note = "coefficient is kgCO2e per unit (kg, m3, m2, m, item or kWh) as the asset stores it; values come from the EPD or database the engineer names." };
    }

    public static object ExtendedProperties(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        int limit = Int(p, "limit", 200, 1, 5000);
        var links = new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.ExternalData.ExtendedPropertiesLink))
            .Cast<Autodesk.Revit.DB.ExternalData.ExtendedPropertiesLink>().ToList();
        var parms = new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.ExternalData.ExtendedParameterElement))
            .Cast<Autodesk.Revit.DB.ExternalData.ExtendedParameterElement>().ToList();
        return new
        {
            links = links.Take(limit).Select(l =>
            {
                int count = -1;
                try { count = l.GetAllAssociatedPropertyIds().Count; } catch { }
                return new { id = l.Id.Value, name = l.Name, properties = count };
            }).ToList(),
            parameters = parms.Take(limit).Select(x => new { id = x.Id.Value, name = x.Name, link = x.LinkId.Value }).ToList(),
            note = links.Count == 0 ? "No extended properties link in this model (Revit 2027 links them from Autodesk Data Exchange / cloud datasets in the Revit UI)." : null,
        };
    }
#endif
}
