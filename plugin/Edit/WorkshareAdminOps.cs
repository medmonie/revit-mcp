namespace RevitMcpBridge;

/// <summary>Workshare administration (0.64, gap G38): enable worksharing, rename and delete worksets (elements moved to
/// another workset or deleted with it, the engineer's choice). The new local file is its own action (local_create in
/// WorkshareActions): it reads the central model outside any transaction.</summary>
internal static class WorkshareAdminOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["worksharing_enable"] = WorksharingEnable;
        ops["workset_rename"] = WorksetRename;
        ops["workset_delete"] = WorksetDelete;
    }

    private static Workset Named(Document doc, string name) =>
        new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).ToWorksets()
            .FirstOrDefault(w => w.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"No workset '{name}'. Worksets: "
            + string.Join(", ", new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).ToWorksets().Select(w => w.Name)) + ".");

    private static void NeedWorkshared(Document doc)
    {
        if (!doc.IsWorkshared) throw new InvalidOperationException("This model is not workshared, so it has no worksets (worksharing_enable turns it on).");
    }

    /// <summary>Worksharing on, with the engineer's names for the two first worksets. Runs after the commit (Revit refuses it inside a transaction).</summary>
    private static object WorksharingEnable(EditContext c, Obj p)
    {
        var doc = c.Doc;
        if (doc.IsWorkshared) throw new ArgumentException($"'{doc.Title}' is already workshared.");
        if (doc.IsFamilyDocument) throw new ArgumentException("A family cannot be workshared.");
        string levels = Str(p, "levels_workset") ?? "Shared Levels and Grids", other = Str(p, "default_workset") ?? "Workset1";
        if (string.Equals(levels, other, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("The two worksets need different names.");
        c.Defer(() => doc.EnableWorksharing(levels, other));
        return new { model = doc.Title, levelsWorkset = levels, defaultWorkset = other, status = "after the commit",
            note = "Worksharing cannot be turned off again. Saving the model then makes it a central model." };
    }

    private static object WorksetRename(EditContext c, Obj p)
    {
        var doc = c.Doc;
        NeedWorkshared(doc);
        var w = Named(doc, NeedStr(p, "workset"));
        string name = NeedStr(p, "name").Trim();
        if (!WorksetTable.IsWorksetNameUnique(doc, name)) throw new ArgumentException($"A workset named '{name}' exists already.");
        string old = w.Name;
        try { WorksetTable.RenameWorkset(doc, w.Id, name); }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex) { throw new ArgumentException("Revit refused the rename: " + ex.Message); }
        return new { id = w.Id.IntegerValue, from = old, to = name };
    }

    /// <summary>Delete a workset; its elements move to 'move_to', or are deleted with it when delete_elements: true.</summary>
    private static object WorksetDelete(EditContext c, Obj p)
    {
        var doc = c.Doc;
        NeedWorkshared(doc);
        var w = Named(doc, NeedStr(p, "workset"));
        bool deleteElements = Flag(p, "delete_elements", false);
        if (deleteElements == Has(p, "move_to"))
            throw new ArgumentException("Give 'move_to' (the workset that receives its elements) or delete_elements: true, one of them.");
        DeleteWorksetSettings settings;
        string target = null;
        if (deleteElements) settings = new DeleteWorksetSettings(DeleteWorksetOption.DeleteAllElements, WorksetId.InvalidWorksetId);
        else
        {
            var to = Named(doc, NeedStr(p, "move_to"));
            if (to.Id == w.Id) throw new ArgumentException("'move_to' is the workset being deleted.");
            settings = new DeleteWorksetSettings(DeleteWorksetOption.MoveElementsToWorkset, to.Id);
            target = to.Name;
        }
        if (!WorksetTable.CanDeleteWorkset(doc, w.Id, settings))
            throw new ArgumentException($"Revit says workset '{w.Name}' cannot be deleted now: it must be a user workset you own (checkout), with no element "
                + "held by another user, and the target must be a user workset. It also cannot be the active workset.");
        int count = new FilteredElementCollector(doc).WherePasses(new ElementWorksetFilter(w.Id)).GetElementCount();
        string name = w.Name;
        var id = w.Id;
        // DeleteWorkset needs an open transaction: it runs inside the batch (one Undo step with the rest).
        WorksetTable.DeleteWorkset(doc, id, settings);
        return new { workset = name, elements = count, movedTo = target, elementsDeleted = deleteElements ? count : 0, status = "deleted" };
    }
}
