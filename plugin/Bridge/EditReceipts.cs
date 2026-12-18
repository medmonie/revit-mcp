using System.Security.Cryptography;

namespace RevitMcpBridge;

/// <summary>
/// Operation IDs are unique within one Revit process. Old results expire, but their IDs stay reserved so a replay can
/// never edit twice. At capacity, ids whose result expired more than a day ago are released; if none can be, new IDs are
/// refused for the rest of this process.
/// </summary>
internal static class EditReceipts
{
    private sealed class Receipt
    {
        public string Id, Digest, State, Error;   // State: queued, running, completed, not_applied, failed, outcome_unknown, result_expired
        public object Result;
        public bool Retained;                     // in the Completed queue
        public DateTime FinishedUtc = DateTime.MaxValue;
    }

    private const int RetainedResults = 128;
    private const int MaxReservedIds = 65536;
    private static readonly object Sync = new object();
    private static readonly Dictionary<string, Receipt> ById = new Dictionary<string, Receipt>(StringComparer.Ordinal);
    private static readonly Queue<Receipt> Completed = new Queue<Receipt>();

    private static string OperationId(Obj p)
    {
        string id = NeedStr(p, "operation_id");
        if (id.Length > 128 || id.Any(c => !char.IsLetterOrDigit(c) && c != '-' && c != '_' && c != '.'))
            throw new ArgumentException("operation_id must use letters, digits, hyphens, underscores or dots and be at most 128 characters.");
        return id;
    }

    private static Obj Snapshot(Receipt receipt) => new Obj
    {
        ["operationId"] = receipt.Id, ["state"] = receipt.State,
        ["result"] = receipt.Result, ["error"] = receipt.Error,
    };

    public static object Status(Rc rc, Obj p)
    {
        string id = OperationId(p);
        lock (Sync)
            return ById.TryGetValue(id, out var receipt) ? Snapshot(receipt) : new Obj { ["operationId"] = id, ["state"] = "unknown" };
    }

    /// <summary>The edit ran but its result could not be written as JSON: keep the receipt readable (state and error,
    /// no result) and the id reserved, so a replay does not run the edit again.</summary>
    public static void MarkOutcomeUnknown(string id, string error)
    {
        if (string.IsNullOrEmpty(id)) return;
        lock (Sync)
        {
            if (!ById.TryGetValue(id, out var receipt)) return;
            receipt.State = "outcome_unknown";
            receipt.Result = null;
            receipt.Error = error;
        }
    }

    /// <summary>
    /// Retry pre-dispatch failures and permission requests. Once execution has started, an unhandled exception
    /// cannot establish whether a model or post-commit side effect occurred.
    /// </summary>
    private static bool Rerunnable(string state) => state == "failed" || state == "not_applied";

    private static bool NotApplied(object result) =>
        result is Obj o && o.TryGetValue("permission", out var v) && v is string s && s == "not granted";

    private static object Canonical(object value)
    {
        if (value is Obj obj)
        {
            var sorted = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var pair in obj) sorted.Add(pair.Key, Canonical(pair.Value));
            return sorted;
        }
        return value is List<object> list ? list.Select(Canonical).ToList() : value;
    }

    public static object Run(string method, Obj args, Func<Action, object> execute)
    {
        string id = OperationId(args);
        string digest;
        using (var sha = SHA256.Create())
            digest = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(method + "\n" + Json.Write(Canonical(args)))));

        Receipt receipt;
        lock (Sync)
        {
            if (ById.TryGetValue(id, out receipt))
            {
                if (receipt.Digest != digest) throw new ArgumentException("operation_id is already in use for a different request.");
                if (!Rerunnable(receipt.State))
                    return receipt.State == "completed" ? receipt.Result : Snapshot(receipt);
                receipt.State = "queued";
                receipt.Result = null;
                receipt.Error = null;
            }
            else
            {
                if (ById.Count >= MaxReservedIds) EvictOld();
                if (ById.Count >= MaxReservedIds)
                    throw new InvalidOperationException("The session receipt limit was reached. Restart Revit before submitting new edit IDs.");
                receipt = new Receipt { Id = id, Digest = digest, State = "queued" };
                ById.Add(id, receipt);
            }
        }

        object result;
        try
        {
            result = execute(() => { lock (Sync) receipt.State = "running"; });
        }
        catch (Exception ex)
        {
            bool started;
            lock (Sync) started = receipt.State == "running";
            if (started)
            {
                string error = $"Edit {id} stopped after dispatch. Inspect the model and get_operation_status. {ErrorText(ex)}";
                Finish(receipt, "outcome_unknown", null, error);
                Note(method, args, "outcome unknown", ErrorText(ex));
                lock (Sync) return Snapshot(receipt);
            }
            Finish(receipt, "failed", null, ErrorText(ex));
            Note(method, args, "failed", ErrorText(ex));
            throw;
        }
        // Outside the try: once the receipt says completed, nothing may send it back through the catch above, which
        // would mark it failed (re-runnable) and let a retry with the same operation_id apply the edit a second time.
        string state = NotApplied(result) ? "not_applied" : "completed";
        Finish(receipt, state, result, null);
        Note(method, args, state, null);
        return result;
    }

    /// <summary>The activity pane is a display: a failure there never changes what the receipt says.</summary>
    private static void Note(string method, Obj args, string state, string detail)
    {
        try { Activity.Add(Activity.Describe(method, args), state, detail); }
        catch { /* display only */ }
    }

    /// <summary>At the id limit, forget ids whose result expired (or that never ran) more than a day ago: a replay of
    /// such an old request is not a realistic retry, and keeping every id stopped all edits after 65,536 of them in one
    /// Revit session. Ids whose outcome is unknown are kept. Called with Sync held.</summary>
    private static void EvictOld()
    {
        var cutoff = DateTime.UtcNow.AddDays(-1);
        foreach (var old in ById.Values.Where(r => !r.Retained && r.FinishedUtc < cutoff &&
                                                   (r.State == "result_expired" || Rerunnable(r.State))).Select(r => r.Id).ToList())
            ById.Remove(old);
    }

    private static void Finish(Receipt receipt, string state, object result, string error)
    {
        lock (Sync)
        {
            receipt.FinishedUtc = DateTime.UtcNow;
            receipt.State = state;
            receipt.Result = result;
            receipt.Error = error;
            if (!receipt.Retained)
            {
                receipt.Retained = true;
                Completed.Enqueue(receipt);
            }
            while (Completed.Count > RetainedResults)
            {
                var old = Completed.Dequeue();
                old.Retained = false;
                if (old.State == "completed")
                {
                    // the id stays reserved: replaying a committed request must never edit twice
                    old.State = "result_expired";
                    old.Result = null;
                }
                else if (Rerunnable(old.State))
                    ById.Remove(old.Id);   // nothing was applied, so the id need not stay reserved
                // queued / running: a re-run is in progress; Finish retains it again when it ends
            }
        }
    }
}
