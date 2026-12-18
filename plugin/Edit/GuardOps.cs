namespace RevitMcpBridge;

/// <summary>Quality gates on sync and save (0.66, gap G44): guard_set stores the engineer's checks and mode for this PC
/// (written after the batch commits, nothing on a dry run); guard_status reads them, the recent gate results and the
/// MCP activity, and can run the checks on the active model now.</summary>
internal static class GuardOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["guard_set"] = GuardSet;
    }

    private static object GuardSet(EditContext c, Obj p)
    {
        string on = Choice(p, "on", null, "sync", "save");
        string mode = Choice(p, "mode", null, "off", "warn", "block");
        var checks = new Obj();
        if (Has(p, "checks"))
        {
            var given = Sub(p, "checks");
            foreach (var kv in given)
            {
                if (!Guards.Checks.Contains(kv.Key)) throw new ArgumentException($"checks: unknown check '{kv.Key}'. Checks: {string.Join(", ", Guards.Checks)}.");
                double lim = Number(kv.Value, $"checks.{kv.Key}");
                if (lim < 0 || lim != Math.Floor(lim)) throw new ArgumentException($"checks.{kv.Key}: the allowed count, a whole number 0 or more.");
                checks[kv.Key] = lim;
            }
        }
        if (mode != "off" && checks.Count == 0) throw new ArgumentException("Give 'checks' ({name: allowed count}, e.g. {\"warnings_over\": 200, \"unplaced_rooms\": 0}).");
        var entry = new Obj { ["mode"] = mode, ["checks"] = checks };
        // Read the file when the write runs, so several guard_set in one batch all stay.
        c.Defer(() => { var all = Guards.Load(); all[on] = entry; Guards.Save(all); });
        object now = null;
        if (Flag(p, "test", false)) now = Guards.Run(c.Doc, checks);
        return new { on, mode, checks, file = Guards.FilePath, wouldFindNow = now, status = "written after the commit",
            note = "This PC only, every model opened here. 'block' cancels the sync / save when a check is above its count." };
    }

    /// <summary>guard_status: settings, recent gate results and recent MCP activity; run: true runs the checks now.</summary>
    public static object GuardStatus(Rc rc, Obj p)
    {
        var all = Guards.Load();
        object now = null;
        if (Flag(p, "run", false))
        {
            var doc = rc.Doc;
            now = new[] { "sync", "save" }.Where(k => all.TryGetValue(k, out var v) && v is Obj o && (o.TryGetValue("mode", out var m) ? m as string : "off") != "off").Select(k =>
                (object)new { on = k, findings = Guards.Run(doc, (((Obj)all[k]).TryGetValue("checks", out var ch) ? ch as Obj : null) ?? new Obj()) }).ToList();
        }
        return new { file = Guards.FilePath, settings = all, checksAvailable = Guards.Checks, recent = Guards.Recent(), now,
            activity = Activity.Recent(Int(p, "activity", 20, 0, 200)) };
    }
}
