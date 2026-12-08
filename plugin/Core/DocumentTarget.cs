using System.Security.Cryptography;

namespace RevitMcpBridge;

internal static class DocumentTarget
{
    private static readonly string Session = Guid.NewGuid().ToString("N");

    // Include the path, since separately saved copies can share the same creation GUID.
    public static string ModelKey(Document doc)
    {
        if (doc == null) return null;
        string location = doc.PathName.ToUpperInvariant();
        if (doc.IsModelInCloud)
        {
            var path = doc.GetCloudModelPath();
            location = path.GetProjectGUID().ToString("N") + ":" + path.GetModelGUID().ToString("N");
        }
        using (var sha = SHA256.Create())
        {
            var identity = doc.CreationGUID.ToString("N") + "\n" + location;
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-", "");
        }
    }

    // ModelKey is stable for the file (workbooks keep it). The live target adds a token for this open Document: copies of
    // one model opened detached (no path, same creation GUID) share a ModelKey but not a token, and a close and reopen is
    // a new Document, so an id handed out before it no longer matches. Called on Revit's main thread only.
    private static readonly List<(Document doc, string token)> Tokens = new List<(Document, string)>();
    private static int next;

    private static string Token(Document doc)
    {
        lock (Tokens)
        {
            Tokens.RemoveAll(t => { try { return !t.doc.IsValidObject; } catch { return true; /* a disposed document */ } });
            foreach (var t in Tokens)
                if (t.doc.Equals(doc)) return t.token;
            string token = (++next).ToString(CultureInfo.InvariantCulture);
            Tokens.Add((doc, token));
            return token;
        }
    }

    public static string SessionId(Document doc)
    {
        string key = ModelKey(doc);
        if (key == null) return null;
        return Session + ":" + key + ":" + Token(doc);
    }

    public static void Verify(Rc rc, Obj args, bool required)
    {
        if (!required && !args.ContainsKey("document_id")) return;
        string expected = NeedStr(args, "document_id");
        var active = rc.App.ActiveUIDocument?.Document;
        if (string.Equals(expected, SessionId(active), StringComparison.Ordinal))
        {
            if (!required) rc.Target = active;   // actions about a named model (model_close) see which one was meant
            return;
        }
        if (!required)
        {
            // Reads may target another open model (not linked): list_documents gives its document_id.
            foreach (Document d in rc.App.Application.Documents)
                if (!d.IsLinked && string.Equals(expected, SessionId(d), StringComparison.Ordinal)) { rc.Target = d; return; }
            throw new InvalidOperationException("No open model matches document_id. See list_documents.");
        }
        throw new InvalidOperationException("The active Revit document does not match document_id. Activate the intended model and check ping before continuing.");
    }
}
