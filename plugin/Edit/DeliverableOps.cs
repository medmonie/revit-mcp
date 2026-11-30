namespace RevitMcpBridge;

/// <summary>
/// Phase 20, deliverables and ISO 19650 information: drawing registers (sheet / view lists, revision schedule, keynote
/// legend, note block), placeholder sheets, revision numbering sequences, keynote / assembly-code (classification) files,
/// shared coordinates (acquire / publish / project position, each confirmed by name), IFC export templates (Revit 2027).
/// </summary>
internal static class DeliverableOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["register_schedule_create"] = RegisterScheduleCreate;
        ops["sheet_placeholder_create"] = PlaceholderCreate;
        ops["sheet_placeholder_convert"] = PlaceholderConvert;
        ops["revision_numbering_create"] = RevisionNumberingCreate;
        ops["keynote_table_load"] = KeyTableLoad;
        ops["shared_coordinates"] = SharedCoordinates;
        ops["ifc_template_set"] = IfcTemplateSet;
    }

    private static void Rename(Element e, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var doc = e.Document;
        if (new FilteredElementCollector(doc).OfClass(e.GetType()).Any(x => x.Id != e.Id && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A view named '{name}' already exists.");
        e.Name = name;
    }

    // ---------------------------------------------------------------- drawing registers

    /// <summary>Sheet list, view list, revision schedule, keynote legend or note block, with the fields asked for.</summary>
    private static object RegisterScheduleCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string kind = Choice(p, "kind", null, "sheet_list", "view_list", "revision_schedule", "keynote_legend", "note_block");
        ViewSchedule vs;
        switch (kind)
        {
            case "sheet_list": vs = ViewSchedule.CreateSheetList(doc); break;
            case "view_list": vs = ViewSchedule.CreateViewList(doc); break;
            case "revision_schedule":
                if (!doc.IsFamilyDocument || doc.OwnerFamily?.FamilyCategory?.Id.Value != (long)BuiltInCategory.OST_TitleBlocks)
                    throw new ArgumentException("A revision schedule belongs in a title block family: open the title block family (model_open) and run this there. In a project, use a sheet list with the revision fields.");
                vs = ViewSchedule.CreateRevisionSchedule(doc); break;
            case "keynote_legend": vs = ViewSchedule.CreateKeynoteLegend(doc); break;
            default:
                var fam = Find.FamilyNamed(doc, NeedStr(p, "family"));
                if (fam.FamilyCategory?.Id.Value != (long)BuiltInCategory.OST_GenericAnnotation)
                    throw new ArgumentException($"A note block schedules a generic annotation family; '{fam.Name}' is {fam.FamilyCategory?.Name}.");
                vs = ViewSchedule.CreateNoteBlock(doc, fam.Id);
                break;
        }
        Rename(vs, Str(p, "name"));
        var def = vs.Definition;
        var available = new Dictionary<string, SchedulableField>(StringComparer.OrdinalIgnoreCase);
        foreach (var sf in def.GetSchedulableFields())
        {
            string fn = sf.GetName(doc);
            if (!string.IsNullOrEmpty(fn) && !available.ContainsKey(fn)) available[fn] = sf;
        }
        var have = Enumerable.Range(0, def.GetFieldCount()).Select(i => def.GetField(i)).ToList();
        var added = new List<string>(); var ids = new Dictionary<string, ScheduleFieldId>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in have) ids[f.GetName()] = f.FieldId;
        if (Has(p, "fields"))
        {
            foreach (var f in have.ToList()) def.RemoveField(f.FieldId);
            ids.Clear();
            foreach (var name in StrList(p, "fields", 60))
            {
                if (!available.TryGetValue(name, out var sf))
                    throw new ArgumentException($"No field '{name}' in a {kind.Replace('_', ' ')}. Available: {string.Join(", ", available.Keys.OrderBy(k => k).Take(120))}");
                ids[name] = def.AddField(sf).FieldId; added.Add(name);
            }
        }
        if (Str(p, "sort_by") is string sortBy)
        {
            if (!ids.TryGetValue(sortBy, out var fid)) throw new ArgumentException($"'sort_by' must be one of the fields: {string.Join(", ", ids.Keys)}.");
            def.AddSortGroupField(new ScheduleSortGroupField(fid, ScheduleSortOrder.Ascending));
        }
        return new
        {
            id = vs.Id.Value, name = vs.Name, kind,
            fields = Enumerable.Range(0, def.GetFieldCount()).Select(i => def.GetField(i).GetName()).ToList(),
            sortedBy = Str(p, "sort_by"),
        };
    }

    // ---------------------------------------------------------------- placeholder sheets

    private static void SheetNumber(Document doc, ViewSheet s, string number)
    {
        if (string.IsNullOrWhiteSpace(number)) return;
        if (new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Any(x => x.Id != s.Id && string.Equals(x.SheetNumber, number, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Sheet number '{number}' is already used.");
        s.SheetNumber = number;
    }

    /// <summary>Placeholder sheets (sheet register entries without a drawing yet): number and name each.</summary>
    private static object PlaceholderCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var rows = new List<object>();
        foreach (var it in ObjList(p, "sheets", 500))
        {
            var s = ViewSheet.CreatePlaceholder(doc);
            SheetNumber(doc, s, NeedStr(it, "number"));
            if (Str(it, "name") is string n) s.Name = n;
            rows.Add(new { id = s.Id.Value, number = s.SheetNumber, name = s.Name });
        }
        return new { created = rows.Count, placeholders = rows };
    }

    /// <summary>Turn placeholder sheets into real sheets with a title block.</summary>
    private static object PlaceholderConvert(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var tb = Find.Symbol(doc, NeedStr(p, "title_block"), BuiltInCategory.OST_TitleBlocks);
        var rows = new List<object>();
        foreach (var id in Ids(p, "ids", 500))
        {
            if (!(Find.Elem(doc, id) is ViewSheet s) || !s.IsPlaceholder) throw new ArgumentException($"Element {id.Value} is not a placeholder sheet.");
            s.ConvertToRealSheet(tb.Id);
            rows.Add(new { id = s.Id.Value, number = s.SheetNumber, name = s.Name, placeholder = s.IsPlaceholder });
        }
        return new { converted = rows.Count, titleBlock = Find.TypeLabel(tb), sheets = rows };
    }

    // ---------------------------------------------------------------- revision numbering

    /// <summary>A revision numbering sequence: numeric (start, digits, prefix, suffix) or alphanumeric (the sequence given).</summary>
    private static object RevisionNumberingCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        string kind = Choice(p, "kind", "numeric", "numeric", "alphanumeric");
        string prefix = Str(p, "prefix") ?? "", suffix = Str(p, "suffix") ?? "";
        var existing = RevisionNumberingSequence.GetAllRevisionNumberingSequences(doc).Select(id => doc.GetElement(id) as RevisionNumberingSequence)
            .FirstOrDefault(s => s != null && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        string ifExists = Choice(p, "if_exists", "fail", "fail", "update");
        if (existing != null && ifExists == "fail") throw new ArgumentException($"A revision numbering sequence '{name}' exists (if_exists: update changes it).");
        RevisionNumberingSequence seq;
        if (kind == "numeric")
        {
            var st = new NumericRevisionSettings { StartNumber = Int(p, "start", 1, 0, 100000), MinimumDigits = Int(p, "min_digits", 1, 1, 10), Prefix = prefix, Suffix = suffix };
            if (existing != null) { if (existing.NumberType != RevisionNumberType.Numeric) throw new ArgumentException($"'{name}' is alphanumeric."); existing.SetNumericRevisionSettings(st); seq = existing; }
            else seq = RevisionNumberingSequence.CreateNumericSequence(doc, name, st);
        }
        else
        {
            var list = StrList(p, "sequence", 200);
            if (list.Count == 0 || list.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("'sequence' must list the revision values in order, e.g. [\"A\", \"B\", \"C\"].");
            var st = new AlphanumericRevisionSettings(list, prefix, suffix);
            if (existing != null) { if (existing.NumberType != RevisionNumberType.Alphanumeric) throw new ArgumentException($"'{name}' is numeric."); existing.SetAlphanumericRevisionSettings(st); seq = existing; }
            else seq = RevisionNumberingSequence.CreateAlphanumericSequence(doc, name, st);
        }
        return new { id = seq.Id.Value, name = seq.Name, kind = seq.NumberType.ToString(), updated = existing != null, prefix, suffix };
    }

    // ---------------------------------------------------------------- keynote / assembly code (classification) files

    /// <summary>Load or reload the keynote file or the assembly code (classification, e.g. Uniclass) file.</summary>
    private static object KeyTableLoad(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string kind = Choice(p, "kind", "keynote", "keynote", "assembly_code");
        KeyBasedTreeEntryTable table = kind == "keynote" ? (KeyBasedTreeEntryTable)KeynoteTable.GetKeynoteTable(doc) : AssemblyCodeTable.GetAssemblyCodeTable(doc);
        var results = new KeyBasedTreeEntriesLoadResults();
        ExternalResourceLoadStatus status;
        string path = null;
        if (Has(p, "path"))
        {
            path = EditContext.FullPath(NeedStr(p, "path"), "path");
            if (!File.Exists(path)) throw new ArgumentException($"File not found: {path}");
            var type = kind == "keynote" ? ExternalResourceTypes.BuiltInExternalResourceTypes.KeynoteTable : ExternalResourceTypes.BuiltInExternalResourceTypes.AssemblyCodeTable;
            var er = ExternalResourceReference.CreateLocalResource(doc, type, ModelPathUtils.ConvertUserVisiblePathToModelPath(path), PathType.Absolute);
            status = table.LoadFrom(er, results);
        }
        else status = table.Reload(results);
        var syntax = results.GetFileSyntaxErrors().ToList();
        var read = results.GetFileReadErrors().ToList();
        var entryErrors = results.GetKeyBasedTreeEntryErrors().Count;
        if (status != ExternalResourceLoadStatus.Success && status != ExternalResourceLoadStatus.ResourceAlreadyCurrent)
            throw new InvalidOperationException($"Revit did not load the {kind.Replace('_', ' ')} file ({status}). {string.Join(" ", syntax.Concat(read).Take(5))}".Trim());
        return new
        {
            kind, path, status = status.ToString(), entries = table.GetKeyBasedTreeEntries().Count(),
            syntaxErrors = syntax.Take(20).ToList(), readErrors = read.Take(20).ToList(), entryErrors,
        };
    }

    // ---------------------------------------------------------------- shared coordinates

    /// <summary>
    /// Acquire coordinates from a link, publish this model's coordinates to a link, or set the project position (base point
    /// survey values and angle to true north). Each moves how every linked model lines up, so 'confirm' must repeat the action.
    /// </summary>
    private static object SharedCoordinates(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string action = Choice(p, "action", null, "acquire", "publish", "set_position");
        if (!string.Equals(Str(p, "confirm"), action, StringComparison.Ordinal))
            throw new ArgumentException($"Changing shared coordinates moves how every linked model lines up. Send confirm: \"{action}\" to do it.");
        var before = doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero);
        object linkInfo = null;
        object Pos(ProjectPosition pp) => new { east = U.Out(pp.EastWest), north = U.Out(pp.NorthSouth), elevation = U.Out(pp.Elevation), angleToTrueNorth = U.Deg(pp.Angle) };
        switch (action)
        {
            case "acquire":
            {
                var link = Find.Elem(doc, NeedId(p, "link")) as RevitLinkInstance ?? throw new ArgumentException("'link' must be a Revit link instance id (list_links).");
                doc.AcquireCoordinates(link.Id);
                break;
            }
            case "publish":
            {
                var link = Find.Elem(doc, NeedId(p, "link")) as RevitLinkInstance ?? throw new ArgumentException("'link' must be a Revit link instance id (list_links).");
                var ld = link.GetLinkDocument() ?? throw new ArgumentException("The link is not loaded.");
                var locName = Str(p, "location");
                var loc = locName == null ? ld.ActiveProjectLocation
                    : new FilteredElementCollector(ld).OfClass(typeof(ProjectLocation)).Cast<ProjectLocation>().FirstOrDefault(l => string.Equals(l.Name, locName, StringComparison.OrdinalIgnoreCase))
                      ?? throw new ArgumentException($"The link has no location '{locName}'.");
                var lb = loc.GetProjectPosition(XYZ.Zero);
                doc.PublishCoordinates(new LinkElementId(link.Id, loc.Id));
                doc.Regenerate();
                var la = ((ld.GetElement(loc.Id) as ProjectLocation) ?? ld.ActiveProjectLocation).GetProjectPosition(XYZ.Zero);
                linkInfo = new { link = link.Id.Value, location = loc.Name, before = Pos(lb), after = Pos(la) };
                c.Warn("the link's file changes only when the link is saved (Revit asks when it closes or when you manage links).");
                break;
            }
            default:
            {
                var pp = new ProjectPosition(U.Len(p, "east", before.EastWest), U.Len(p, "north", before.NorthSouth), U.Len(p, "elevation", before.Elevation),
                                             Dbl(p, "angle") is double a ? U.Rad(a) : before.Angle);
                doc.ActiveProjectLocation.SetProjectPosition(XYZ.Zero, pp);
                break;
            }
        }
        var after = doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero);
        return new { action, location = doc.ActiveProjectLocation.Name, before = Pos(before), after = Pos(after), linkLocation = linkInfo };
    }

    // ---------------------------------------------------------------- IFC export templates (Revit 2027)

#if REVIT2024 || REVIT2025 || REVIT2026
    private static object IfcTemplateSet(EditContext c, Obj p) =>
        throw new InvalidOperationException("IFC category / parameter templates need Revit 2027 (the API does not exist before). In Revit 2024 use the IFC exporter's own setup.");
    // parameters read on Revit 2027 only: kind, import, name, activate, export, mappings
#else
    private static void DeferTemplateExport(EditContext c, Obj p, List<string> done, Action<string> export)
    {
        string path = EditContext.FullPath(NeedStr(p, "export"), "export");
        string folder = IOPath.GetDirectoryName(path), name = IOPath.GetFileName(path);
        c.GuardOverwrite(p, folder, name);
        done.Add("export scheduled");
        c.DeferOutput(folder, p, stage => export(IOPath.Combine(stage, name)),
            () => { done.Remove("export scheduled"); done.Add("exported"); });
    }

    /// <summary>IFC category or parameter mapping templates: import from a file, make active, export, set category mappings.</summary>
    private static object IfcTemplateSet(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string kind = Choice(p, "kind", "category", "category", "parameter");
        string name = Str(p, "name");
        var done = new List<string>();
        if (kind == "category")
        {
            IFCCategoryTemplate t = null;
            if (Has(p, "import"))
            {
                string file = EditContext.FullPath(NeedStr(p, "import"), "import");
                if (!File.Exists(file)) throw new ArgumentException($"File not found: {file}");
                if (name == null) throw new ArgumentException("Give 'name' for the imported template.");
                t = IFCCategoryTemplate.ImportFromFile(doc, file, name) ?? throw new InvalidOperationException("Revit did not import the template.");
                done.Add("imported");
            }
            t = t ?? (name != null ? IFCCategoryTemplate.FindByName(doc, name) ?? (Flag(p, "create", false) ? IFCCategoryTemplate.Create(doc, name) : null) : IFCCategoryTemplate.GetActiveTemplate(doc));
            if (t == null) throw new ArgumentException($"No IFC category template '{name}'. Templates: {string.Join(", ", IFCCategoryTemplate.ListNames(doc))} (create: true makes one).");
            if (Has(p, "mappings"))
            {
                foreach (var m in ObjList(p, "mappings", 300))
                {
                    var cat = Category.GetCategory(doc, new ElementId(Find.Cat(doc, NeedStr(m, "category"))));
                    var key = new ExportIFCCategoryKey(cat.Name, Str(m, "subcategory") ?? "", CustomSubCategoryId.None);
                    var info = new ExportIFCCategoryInfo(Flag(m, "export", true), NeedStr(m, "entity"), Str(m, "predefined") ?? "", Str(m, "user_defined") ?? "", Str(m, "layer") ?? "");
                    t.SetMappingInfo(key, info);
                }
                done.Add("mapped");
            }
            if (Flag(p, "activate", false)) { t.SetActiveTemplate(); done.Add("activated"); }
            if (Has(p, "export")) DeferTemplateExport(c, p, done, file => t.ExportToFile(doc, file));
            return new { kind, template = t.Name, done, active = IFCCategoryTemplate.GetActiveTemplate(doc)?.Name, templates = IFCCategoryTemplate.ListNames(doc) };
        }
        else
        {
            IFCParameterTemplate t = null;
            if (Has(p, "import"))
            {
                string file = EditContext.FullPath(NeedStr(p, "import"), "import");
                if (!File.Exists(file)) throw new ArgumentException($"File not found: {file}");
                if (name == null) throw new ArgumentException("Give 'name' for the imported template.");
                t = IFCParameterTemplate.ImportFromFile(doc, file, name) ?? throw new InvalidOperationException("Revit did not import the template.");
                done.Add("imported");
            }
            t = t ?? (name != null ? IFCParameterTemplate.FindByName(doc, name) ?? (Flag(p, "create", false) ? IFCParameterTemplate.Create(doc, name) : null) : IFCParameterTemplate.GetActiveTemplate(doc));
            if (t == null) throw new ArgumentException($"No IFC parameter template '{name}'. Templates: {string.Join(", ", IFCParameterTemplate.ListNames(doc))} (create: true makes one).");
            if (Bool(p, "common_property_sets") is bool a) t.ExportIFCCommonPropertySets = a;
            if (Bool(p, "base_quantities") is bool b) t.ExportIFCBaseQuantities = b;
            if (Bool(p, "revit_parameters") is bool r) t.ExportRevitElementParameters = r;
            if (Flag(p, "activate", false)) { t.SetActiveTemplate(); done.Add("activated"); }
            if (Has(p, "export")) DeferTemplateExport(c, p, done, file => t.ExportToFile(file));
            return new
            {
                kind, template = t.Name, done, active = IFCParameterTemplate.GetActiveTemplate(doc)?.Name, templates = IFCParameterTemplate.ListNames(doc),
                commonPropertySets = t.ExportIFCCommonPropertySets, baseQuantities = t.ExportIFCBaseQuantities, revitParameters = t.ExportRevitElementParameters,
            };
        }
    }
#endif
}
