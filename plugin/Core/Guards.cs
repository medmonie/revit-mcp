using Autodesk.Revit.DB.Events;

namespace RevitMcpBridge;

/// <summary>Sync and save quality gates (0.66, gap G44). The engineer's checks run when a model is synchronised with
/// central or saved; mode warn records the findings (and tells the user when they started the save), mode block cancels
/// the sync / save and says why. Settings live in guards.json in the bridge data folder of this PC; off by default.</summary>
internal static class Guards
{
    public static string FilePath => IOPath.Combine(BridgeInfo.DataFolder, "guards.json");
    public static readonly string[] Checks = { "warnings_over", "unplaced_rooms", "not_enclosed_rooms", "unplaced_spaces", "not_enclosed_spaces", "cad_imports", "in_place_over" };
    private static readonly object Sync = new object();
    private static readonly LinkedList<Obj> Log = new LinkedList<Obj>();

    /// <summary>{ "sync": {mode, checks: {name: limit}}, "save": {...} } as stored.</summary>
    public static Obj Load()
    {
        try { return File.Exists(FilePath) ? Json.Parse(File.ReadAllText(FilePath)) as Obj ?? new Obj() : new Obj(); }
        catch (Exception ex) { Audit.Write("guards_unreadable", new { error = ex.Message }); return new Obj(); }
    }

    public static void Save(Obj all)
    {
        Directory.CreateDirectory(BridgeInfo.DataFolder);
        File.WriteAllText(FilePath, Json.Write(all));
    }

    public static List<Obj> Recent() { lock (Sync) return Log.ToList(); }

    private static void Remember(Obj row)
    {
        lock (Sync) { Log.AddFirst(row); while (Log.Count > 50) Log.RemoveLast(); }
    }

    private static int Count(Document doc, BuiltInCategory cat, Func<SpatialElement, bool> test) =>
        new FilteredElementCollector(doc).OfCategory(cat).WhereElementIsNotElementType().OfType<SpatialElement>().Count(test);

    /// <summary>Run the given checks on a model: each finding names the check, what was found and the limit.</summary>
    public static List<string> Run(Document doc, Obj checks)
    {
        var found = new List<string>();
        foreach (var kv in checks)
        {
            if (!(kv.Value is double d) || d < 0 || d != Math.Truncate(d) || d > int.MaxValue)
            {
                Audit.Write("guard_bad_limit", new { check = kv.Key, limit = kv.Value });
                continue;   // a malformed setting must not block saves; guard_status shows the settings as stored
            }
            int limit = (int)d;
            int n;
            switch (kv.Key)
            {
                case "warnings_over": n = doc.GetWarnings().Count; break;
                case "unplaced_rooms": n = Count(doc, BuiltInCategory.OST_Rooms, r => r.Location == null); break;
                case "not_enclosed_rooms": n = Count(doc, BuiltInCategory.OST_Rooms, r => r.Location != null && r.Area <= 0); break;
                case "unplaced_spaces": n = Count(doc, BuiltInCategory.OST_MEPSpaces, r => r.Location == null); break;
                case "not_enclosed_spaces": n = Count(doc, BuiltInCategory.OST_MEPSpaces, r => r.Location != null && r.Area <= 0); break;
                case "cad_imports": n = new FilteredElementCollector(doc).OfClass(typeof(ImportInstance)).Cast<ImportInstance>().Count(i => !i.IsLinked); break;
                case "in_place_over":
                    n = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Count(f => f.Symbol?.Family?.IsInPlace == true); break;
                default: continue;
            }
            if (n > limit) found.Add($"{kv.Key}: {n} (limit {limit})");
        }
        return found;
    }

    public static void Register(UIControlledApplication app)
    {
        app.ControlledApplication.DocumentSynchronizingWithCentral += (s, e) => Check(e.Document, "sync", e);
        app.ControlledApplication.DocumentSaving += (s, e) => Check(e.Document, "save", e);
        app.ControlledApplication.DocumentSavingAs += (s, e) =>
        {
            // model_new saves its scratch copy under the bridge's scratch folder: plumbing, not the user's save.
            // A block gate (the default template alone has warnings) would cancel it and model_new would fail.
            if (IsScratch(e.PathName)) return;
            Check(e.Document, "save", e);
        };
    }

    private static bool IsScratch(string path)
    {
        try
        {
            string folder = IOPath.GetFullPath(DocumentActions.ScratchFolder).TrimEnd(IOPath.DirectorySeparatorChar) + IOPath.DirectorySeparatorChar;
            return !string.IsNullOrEmpty(path) && IOPath.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void Check(Document doc, string on, RevitAPIPreDocEventArgs e)
    {
        try
        {
            if (doc == null || doc.IsFamilyDocument) return;
            var all = Load();
            if (!(all.TryGetValue(on, out var v) && v is Obj g)) return;
            string mode = g.TryGetValue("mode", out var m) ? m as string : "off";
            if (mode != "warn" && mode != "block") return;
            var checks = g.TryGetValue("checks", out var cv) ? cv as Obj : null;
            if (checks == null || checks.Count == 0) return;
            var found = Run(doc, checks);
            bool blocked = found.Count > 0 && mode == "block" && e.Cancellable;
            var row = new Obj { ["at"] = DateTime.Now.ToString("s"), ["model"] = doc.Title, ["on"] = on, ["mode"] = mode,
                ["findings"] = found.Cast<object>().ToList(), ["blocked"] = blocked, ["byMcp"] = MainThread.InRequest };
            Remember(row);
            Activity.Add($"guard {on}", blocked ? "blocked" : found.Count > 0 ? "warned" : "passed", string.Join("; ", found));
            if (found.Count == 0) return;
            Audit.Write("guard_" + on, row);
            if (blocked) e.Cancel();
            if (!MainThread.InRequest)
                TaskDialog.Show("Revit MCP bridge - quality gate",
                    (blocked ? $"The {on} was stopped by the quality gate set for this PC:\n\n" : $"The quality gate for {on} found:\n\n")
                    + string.Join("\n", found) + $"\n\nSettings: {FilePath} (guard_set changes them).");
        }
        catch (Exception ex) { Audit.Write("guard_error", new { on, error = ex.Message }); }   // a guard never breaks a save
    }
}
