using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitMcpBridge;

/// <summary>
/// Roadmap phase 24 (0.50.0, G32): a provenance stamp inside the model on every element an MCP edit creates or changes.
/// A dynamic model updater runs inside the edit's own transaction (so the stamp is part of the same Undo step) and only
/// while EditEngine has an MCP batch open; user edits are never stamped. The stamp is one extensible storage entity per
/// element: who created it (operation id, operations, user, time) and who changed it last, with a change count. It
/// survives save, sync, copy and paste. The data is the bridge's own record; it holds no design content.
/// </summary>
internal static class Provenance
{
    public static readonly Guid SchemaGuid = new Guid("6E1B7C42-9A3D-4F58-B2C1-3D7E5A9F0C64");
    private const string Vendor = "LOCAL";   // VendorId in RevitMcpBridge.addin: only this add-in may write the stamp
    public const int MaxPerBatch = 20000;

    // The open MCP batch (set on Revit's main thread by EditEngine around its transaction).
    private static string _operationId, _operations, _user;
    private static int _stamped, _skipped;

    public static bool Active => _operationId != null;
    public static int Stamped => _stamped;
    public static int Skipped => _skipped;

    public static void Begin(string operationId, string operations, string user)
    {
        _operationId = operationId; _operations = operations; _user = user; _stamped = 0; _skipped = 0; _touched.Clear();
    }

    private static readonly HashSet<ElementId> _touched = new HashSet<ElementId>();

    /// <summary>Stamp an element an operation changed in a way Revit's updater does not report (e.g. a material's carbon
    /// asset id). Does nothing outside an MCP edit; the updater then leaves the element alone in this batch.</summary>
    public static void Touch(Element e)
    {
        if (!Active || e == null || !Stampable(e) || !_touched.Add(e.Id)) return;
        try { Stamp(e, GetSchema(), false, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)); _stamped++; }
        catch { _skipped++; }
    }

    public static void End() => _operationId = null;

    public static Schema GetSchema()
    {
        var s = Schema.Lookup(SchemaGuid);
        if (s != null) return s;
        var b = new SchemaBuilder(SchemaGuid);
        b.SetSchemaName("RevitMcpProvenance");
        b.SetDocumentation("Revit MCP bridge: which MCP edit created and last changed this element.");
        b.SetReadAccessLevel(AccessLevel.Public);
        b.SetWriteAccessLevel(AccessLevel.Vendor);
        b.SetVendorId(Vendor);
        foreach (var f in new[] { "CreatedOperation", "CreatedOps", "CreatedUser", "CreatedUtc",
                                  "ChangedOperation", "ChangedOps", "ChangedUser", "ChangedUtc", "Bridge" })
            b.AddSimpleField(f, typeof(string));
        b.AddSimpleField("Changes", typeof(int));
        return b.Finish();
    }

    /// <summary>The stamp on an element, or null.</summary>
    public static Obj Read(Element e, Schema s)
    {
        Entity en;
        try { en = e.GetEntity(s); } catch { return null; }
        if (en == null || !en.IsValid()) return null;
        string F(string n) { try { return en.Get<string>(n); } catch { return null; } }
        int changes = 0;
        try { changes = en.Get<int>("Changes"); } catch { }
        return new Obj
        {
            ["created"] = new Obj { ["operationId"] = F("CreatedOperation"), ["operations"] = F("CreatedOps"), ["user"] = F("CreatedUser"), ["utc"] = F("CreatedUtc") },
            ["changed"] = new Obj { ["operationId"] = F("ChangedOperation"), ["operations"] = F("ChangedOps"), ["user"] = F("ChangedUser"), ["utc"] = F("ChangedUtc") },
            ["changes"] = changes, ["bridge"] = F("Bridge"),
        };
    }

    private static void Stamp(Element e, Schema s, bool created, string utc)
    {
        Entity old = null;
        try { old = e.GetEntity(s); } catch { }
        bool had = old != null && old.IsValid();
        var en = new Entity(s);
        string Old(string n) { try { return had ? old.Get<string>(n) : null; } catch { return null; } }
        if (created || !had)
        {
            // An element first touched by a change (made before provenance existed, or by hand) records no creator.
            en.Set("CreatedOperation", created ? _operationId : "");
            en.Set("CreatedOps", created ? _operations : "");
            en.Set("CreatedUser", created ? _user : "");
            en.Set("CreatedUtc", created ? utc : "");
        }
        else
        {
            en.Set("CreatedOperation", Old("CreatedOperation") ?? ""); en.Set("CreatedOps", Old("CreatedOps") ?? "");
            en.Set("CreatedUser", Old("CreatedUser") ?? ""); en.Set("CreatedUtc", Old("CreatedUtc") ?? "");
        }
        int changes = 0;
        if (had) { try { changes = old.Get<int>("Changes"); } catch { } }
        en.Set("ChangedOperation", _operationId); en.Set("ChangedOps", _operations);
        en.Set("ChangedUser", _user); en.Set("ChangedUtc", utc);
        en.Set("Changes", created ? 0 : changes + 1);
        en.Set("Bridge", BridgeInfo.Version);
        e.SetEntity(en);
    }

    // ---------------------------------------------------------------- the updater

    private sealed class Updater : IUpdater
    {
        private readonly UpdaterId _id;
        public Updater(AddInId addin) { _id = new UpdaterId(addin, new Guid("B4E2A9C7-1F36-4D8B-9E05-7C3A6F1D2B98")); }

        public void Execute(UpdaterData data)
        {
            if (!Active) return;
            var doc = data.GetDocument();
            if (doc.IsFamilyDocument) return;
            Schema s;
            try { s = GetSchema(); } catch { return; }
            string utc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            var added = new HashSet<ElementId>(data.GetAddedElementIds());
            foreach (var id in added.Concat(data.GetModifiedElementIds().Where(i => !added.Contains(i))))
            {
                if (_stamped >= MaxPerBatch) { _skipped++; continue; }
                var e = doc.GetElement(id);
                if (e == null || !Stampable(e) || _touched.Contains(id)) continue;
                try { Stamp(e, s, added.Contains(id), utc); _stamped++; }
                catch { _skipped++; }
            }
        }

        public UpdaterId GetUpdaterId() => _id;
        public ChangePriority GetChangePriority() => ChangePriority.Annotations;   // runs late: after the other updaters
        public string GetUpdaterName() => "Revit MCP provenance";
        public string GetAdditionalInformation() => "Records which Revit MCP edit created or changed an element (extensible storage). Optional: models open without the add-in.";
    }

    /// <summary>Model elements, types and annotation; not Revit's internal bookkeeping elements or the stamp's own storage.</summary>
    private static bool Stampable(Element e) =>
        !(e is DataStorage) && (e.Category != null || e is ElementType);

    public static void Register(AddInId addin)
    {
        var u = new Updater(addin);
        if (UpdaterRegistry.IsUpdaterRegistered(u.GetUpdaterId())) return;
        UpdaterRegistry.RegisterUpdater(u, true);   // optional: no warning when a model is opened without the add-in
        var all = new LogicalOrFilter(new ElementIsElementTypeFilter(false), new ElementIsElementTypeFilter(true));
        UpdaterRegistry.AddTrigger(u.GetUpdaterId(), all, Element.GetChangeTypeElementAddition());
        UpdaterRegistry.AddTrigger(u.GetUpdaterId(), all, Element.GetChangeTypeAny());
    }
}
