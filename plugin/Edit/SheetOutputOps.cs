namespace RevitMcpBridge;

/// <summary>
/// Roadmap phase 24 (0.49.0, gaps G25 to G28): saved sheet sets, saved PDF / DWG export setups, print settings and
/// printing, images on views and sheets, viewport anchors (Revit 2027), detail draw order and annotation alignment
/// (Revit 2027). Every setting, size and position is the engineer's.
/// </summary>
internal static class SheetOutputOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["sheet_set_create"] = SheetSetCreate;
        ops["export_setup_create"] = ExportSetupCreate;
        ops["print_setting_create"] = PrintSettingCreate;
        ops["print"] = Print;
        ops["image_place"] = ImagePlace;
        ops["draw_order"] = DrawOrder;
        ops["viewport_align"] = ViewportAlign;
        ops["annotation_align"] = AnnotationAlign;
    }

    // ---------------------------------------------------------------- G25 sheet sets

    internal static List<ViewSheetSet> SheetSets(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)).Cast<ViewSheetSet>().ToList();

    private static ViewSheetSet SetNamed(Document doc, string name) =>
        SheetSets(doc).FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    private static object SheetSetCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        if (!Has(p, "sheets") && !Has(p, "views") && !Has(p, "view")) throw new ArgumentException("Give 'sheets' (number or name patterns) or 'views' (names or ids).");
        var views = ExportOps.Views(c, p);
        var bad = views.FirstOrDefault(v => !v.CanBePrinted);
        if (bad != null) throw new ArgumentException($"View '{bad.Name}' cannot be printed, so it cannot be in a sheet set.");
        string ifExists = Choice(p, "if_exists", "fail", "fail", "replace");
        var set = new ViewSet();
        foreach (var v in views) set.Insert(v);
        var pm = doc.PrintManager;
        pm.PrintRange = PrintRange.Select;   // the sheet set settings exist only for a 'selected views' print range
        var vss = pm.ViewSheetSetting;
        var existing = SetNamed(doc, name);
        bool replaced = false;
        if (existing != null)
        {
            if (ifExists != "replace") throw new ArgumentException($"Sheet set '{name}' already exists. Pass if_exists: 'replace' to change its views.");
            vss.CurrentViewSheetSet = existing;
            vss.CurrentViewSheetSet.Views = set;
            vss.Save();
            replaced = true;
        }
        else
        {
            vss.CurrentViewSheetSet = vss.InSession;
            vss.CurrentViewSheetSet.Views = set;
            vss.SaveAs(name);
        }
        var made = SetNamed(doc, name);
        return new { id = made?.Id.Value, name, replaced, views = views.Select(v => v is ViewSheet s ? $"{s.SheetNumber} - {s.Name}" : v.Name).ToList() };
    }

    // ---------------------------------------------------------------- G25 export setups

    private static T EnumOf<T>(Obj p, string name, Dictionary<string, T> map)
    {
        string v = Choice(p, name, null, map.Keys.ToArray());
        return map[v];
    }

    private static object ExportSetupCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string kind = Choice(p, "kind", null, "pdf", "dwg");
        string name = NeedStr(p, "name");
        bool replace = Choice(p, "if_exists", "fail", "fail", "replace") == "replace";
        if (kind == "pdf")
        {
            var o = new PDFExportOptions();
            if (Bool(p, "combine") is bool cb) o.Combine = cb;
            if (Has(p, "paper")) o.PaperFormat = EnumOf(p, "paper", Enum.GetNames(typeof(ExportPaperFormat)).ToDictionary(n => n.ToLowerInvariant(), n => (ExportPaperFormat)Enum.Parse(typeof(ExportPaperFormat), n)));
            if (Has(p, "orientation")) o.PaperOrientation = EnumOf(p, "orientation", new Dictionary<string, PageOrientationType> { ["auto"] = PageOrientationType.Auto, ["landscape"] = PageOrientationType.Landscape, ["portrait"] = PageOrientationType.Portrait });
            if (Has(p, "color")) o.ColorDepth = EnumOf(p, "color", new Dictionary<string, ColorDepthType> { ["color"] = ColorDepthType.Color, ["grayscale"] = ColorDepthType.GrayScale, ["black_white"] = ColorDepthType.BlackLine });
            if (Has(p, "raster_quality")) o.RasterQuality = EnumOf(p, "raster_quality", new Dictionary<string, RasterQualityType> { ["low"] = RasterQualityType.Low, ["medium"] = RasterQualityType.Medium, ["high"] = RasterQualityType.High, ["presentation"] = RasterQualityType.Presentation });
            if (Dbl(p, "zoom") is double z)
            {
                int zi = IntegerValue(z, "'zoom'");
                if (zi < 1 || zi > 1000) throw new ArgumentException("'zoom' is a percentage, 1 to 1000.");
                o.ZoomType = ZoomType.Zoom; o.ZoomPercentage = zi;
            }
            else if (Flag(p, "fit_to_page", false)) o.ZoomType = ZoomType.FitToPage;
            if (Has(p, "placement")) o.PaperPlacement = EnumOf(p, "placement", new Dictionary<string, PaperPlacementType> { ["center"] = PaperPlacementType.Center, ["lower_left"] = PaperPlacementType.LowerLeft });
            if (Bool(p, "hide_crop_boundaries") is bool h1) o.HideCropBoundaries = h1;
            if (Bool(p, "hide_scope_boxes") is bool h2) o.HideScopeBoxes = h2;
            if (Bool(p, "hide_reference_planes") is bool h3) o.HideReferencePlane = h3;
            if (Bool(p, "hide_unreferenced_tags") is bool h4) o.HideUnreferencedViewTags = h4;
            if (Bool(p, "links_in_blue") is bool lb) o.ViewLinksInBlue = lb;
            if (Bool(p, "halftone_thin_lines") is bool ht) o.ReplaceHalftoneWithThinLines = ht;
            if (Bool(p, "always_raster") is bool ar) o.AlwaysUseRaster = ar;
            if (Bool(p, "mask_coincident_lines") is bool mc) o.MaskCoincidentLines = mc;
            var have = ExportPDFSettings.FindByName(doc, name);
            bool existed = have != null;
            if (have != null)
            {
                if (!replace) throw new ArgumentException($"PDF export setup '{name}' already exists. Pass if_exists: 'replace' to overwrite its options.");
                c.Editable(have);
                have.SetOptions(o);
            }
            else
            {
                if (!ExportPDFSettings.IsValidName(doc, name)) throw new ArgumentException($"'{name}' is not a valid PDF setup name.");
                have = ExportPDFSettings.Create(doc, name, o);
            }
            var back = have.GetOptions();
            return new { kind, id = have.Id.Value, name = have.Name, replaced = existed,
                         options = new { combine = back.Combine, paper = back.PaperFormat.ToString(), orientation = back.PaperOrientation.ToString(), color = back.ColorDepth.ToString(),
                                         rasterQuality = back.RasterQuality.ToString(), zoom = back.ZoomType == ZoomType.Zoom ? (object)back.ZoomPercentage : "fit", hideCropBoundaries = back.HideCropBoundaries } };
        }
        var d = new DWGExportOptions();
        if (Has(p, "version")) throw new ArgumentException("A DWG export setup does not keep the AutoCAD version (Revit asks for it when exporting): give version to export_dwg instead.");
        if (Bool(p, "shared_coordinates") is bool sc) d.SharedCoords = sc;
        if (Bool(p, "merged_views") is bool mv) d.MergedViews = mv;
        if (Has(p, "colors")) d.Colors = EnumOf(p, "colors", new Dictionary<string, ExportColorMode> { ["index"] = ExportColorMode.IndexColors, ["true_color"] = ExportColorMode.TrueColor, ["true_color_per_view"] = ExportColorMode.TrueColorPerView });
        if (Has(p, "units")) d.TargetUnit = EnumOf(p, "units", new Dictionary<string, ExportUnit> { ["default"] = ExportUnit.Default, ["mm"] = ExportUnit.Millimeter, ["cm"] = ExportUnit.Centimeter, ["m"] = ExportUnit.Meter, ["inch"] = ExportUnit.Inch, ["foot"] = ExportUnit.Foot });
        if (Has(p, "solids")) d.ExportOfSolids = EnumOf(p, "solids", new Dictionary<string, SolidGeometry> { ["polymesh"] = SolidGeometry.Polymesh, ["acis"] = SolidGeometry.ACIS });
        if (Bool(p, "hide_scope_boxes") is bool hs) d.HideScopeBox = hs;
        if (Bool(p, "hide_reference_planes") is bool hr) d.HideReferencePlane = hr;
        if (Bool(p, "hide_unreferenced_tags") is bool hu) d.HideUnreferenceViewTags = hu;
        if (Str(p, "layer_standard") is string ls)
        {
            string std = Choice(p, "layer_standard", null, "aia", "iso13567", "cp83", "bs1192");
            d.LayerMapping = std == "aia" ? "AIA" : std == "iso13567" ? "ISO13567" : std == "cp83" ? "CP83" : "BS1192";
        }
        var dh = ExportDWGSettings.FindByName(doc, name);
        bool dExisted = dh != null;
        if (dh != null)
        {
            if (!replace) throw new ArgumentException($"DWG export setup '{name}' already exists. Pass if_exists: 'replace' to overwrite its options.");
            c.Editable(dh);
            dh.SetDWGExportOptions(d);
        }
        else dh = ExportDWGSettings.Create(doc, name, d);
        var db = dh.GetDWGExportOptions();
        return new { kind, id = dh.Id.Value, name = dh.Name, replaced = dExisted,
                     options = new { sharedCoordinates = db.SharedCoords, mergedViews = db.MergedViews, colors = db.Colors.ToString(), units = db.TargetUnit.ToString(), layerMapping = db.LayerMapping } };
    }

    // ---------------------------------------------------------------- G25 print settings and printing

    private static object PrintSettingCreate(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string name = NeedStr(p, "name");
        bool replace = Choice(p, "if_exists", "fail", "fail", "replace") == "replace";
        var pm = doc.PrintManager;
        if (Str(p, "printer") is string printer) SelectPrinter(pm, printer);
        pm.PrintRange = PrintRange.Select;
        var setup = pm.PrintSetup;
        var existing = new FilteredElementCollector(doc).OfClass(typeof(PrintSetting)).Cast<PrintSetting>()
            .FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null && !replace) throw new ArgumentException($"Print setting '{name}' already exists. Pass if_exists: 'replace' to change it.");
        setup.CurrentPrintSetting = existing != null ? (IPrintSetting)existing : setup.InSession;
        var pp = setup.CurrentPrintSetting.PrintParameters;
        if (Str(p, "paper") is string paper)
        {
            var sizes = pm.PaperSizes.Cast<PaperSize>().ToList();
            pp.PaperSize = sizes.FirstOrDefault(s => string.Equals(s.Name, paper, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Printer '{pm.PrinterName}' has no paper '{paper}'. Papers: {string.Join(", ", sizes.Select(s => s.Name).Take(40))}.");
        }
        if (Has(p, "orientation")) pp.PageOrientation = EnumOf(p, "orientation", new Dictionary<string, PageOrientationType> { ["landscape"] = PageOrientationType.Landscape, ["portrait"] = PageOrientationType.Portrait });
        if (Dbl(p, "zoom") is double z)
        {
            int zi = IntegerValue(z, "'zoom'");
            if (zi < 1 || zi > 1000) throw new ArgumentException("'zoom' is a percentage, 1 to 1000.");
            pp.ZoomType = ZoomType.Zoom; pp.Zoom = zi;
        }
        else if (Flag(p, "fit_to_page", false)) pp.ZoomType = ZoomType.FitToPage;
        if (Has(p, "placement")) pp.PaperPlacement = EnumOf(p, "placement", new Dictionary<string, PaperPlacementType> { ["center"] = PaperPlacementType.Center, ["lower_left"] = PaperPlacementType.LowerLeft });
        if (Has(p, "color")) pp.ColorDepth = EnumOf(p, "color", new Dictionary<string, ColorDepthType> { ["color"] = ColorDepthType.Color, ["grayscale"] = ColorDepthType.GrayScale, ["black_white"] = ColorDepthType.BlackLine });
        if (Has(p, "raster_quality")) pp.RasterQuality = EnumOf(p, "raster_quality", new Dictionary<string, RasterQualityType> { ["low"] = RasterQualityType.Low, ["medium"] = RasterQualityType.Medium, ["high"] = RasterQualityType.High, ["presentation"] = RasterQualityType.Presentation });
        if (Has(p, "hidden_lines")) pp.HiddenLineViews = EnumOf(p, "hidden_lines", new Dictionary<string, HiddenLineViewsType> { ["vector"] = HiddenLineViewsType.VectorProcessing, ["raster"] = HiddenLineViewsType.RasterProcessing });
        if (Bool(p, "hide_crop_boundaries") is bool h1) pp.HideCropBoundaries = h1;
        if (Bool(p, "hide_scope_boxes") is bool h2) pp.HideScopeBoxes = h2;
        if (Bool(p, "hide_reference_planes") is bool h3) pp.HideReforWorkPlanes = h3;
        if (Bool(p, "hide_unreferenced_tags") is bool h4) pp.HideUnreferencedViewTags = h4;
        if (Bool(p, "links_in_blue") is bool lb) pp.ViewLinksinBlue = lb;
        if (Bool(p, "halftone_thin_lines") is bool ht) pp.ReplaceHalftoneWithThinLines = ht;
        if (existing != null) setup.Save(); else setup.SaveAs(name);
        var made = new FilteredElementCollector(doc).OfClass(typeof(PrintSetting)).Cast<PrintSetting>().FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var mp = made?.PrintParameters;
        return new { id = made?.Id.Value, name, printer = pm.PrinterName, replaced = existing != null,
                     paper = mp?.PaperSize?.Name, orientation = mp?.PageOrientation.ToString(), zoom = mp == null ? null : mp.ZoomType == ZoomType.Zoom ? (object)mp.Zoom : "fit",
                     color = mp?.ColorDepth.ToString(), rasterQuality = mp?.RasterQuality.ToString() };
    }

    private static void SelectPrinter(PrintManager pm, string printer)
    {
        try { pm.SelectNewPrintDriver(printer); }
        catch (Exception ex)
        {
            throw new ArgumentException($"Printer '{printer}' cannot be selected ({ErrorText(ex)}). Give the printer's name exactly as Windows shows it (e.g. Microsoft Print to PDF).");
        }
    }

    /// <summary>
    /// Print a sheet set or the sheets / views given, on a printer, with a saved print setting; to a file in a folder
    /// (to_file) or to the printer. The print runs after the commit, like the exports.
    /// </summary>
    // Driver names that ignore the file name Revit gives and show their own Save As dialog, in case IsVirtual reports None.
    private static readonly string[] DialogDrivers = { "pdf", "xps", "onenote", "fax" };

    internal static bool DialogDriver(string printer) =>
        printer != null && DialogDrivers.Any(d => printer.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0);

    private static object Print(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string printer = NeedStr(p, "printer");
        var pm = doc.PrintManager;
        SelectPrinter(pm, printer);
        List<View> views;
        if (Str(p, "sheet_set") is string setName)
        {
            if (Has(p, "sheets") || Has(p, "views") || Has(p, "view")) throw new ArgumentException("Give a sheet_set, or sheets / views, not both.");
            var set = SetNamed(doc, setName) ?? throw new ArgumentException($"No sheet set '{setName}'. Sets: {string.Join(", ", SheetSets(doc).Select(s => s.Name))}.");
            views = set.Views.Cast<View>().ToList();
        }
        else views = ExportOps.Views(c, p);
        if (views.Count == 0) throw new ArgumentException("Nothing to print.");
        var vs = new ViewSet();
        foreach (var v in views) vs.Insert(v);
        pm.PrintRange = PrintRange.Select;
        pm.ViewSheetSetting.CurrentViewSheetSet.Views = vs;
        if (Str(p, "setting") is string sname)
        {
            var ps = new FilteredElementCollector(doc).OfClass(typeof(PrintSetting)).Cast<PrintSetting>()
                .FirstOrDefault(s => string.Equals(s.Name, sname, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"No print setting '{sname}'. Settings: {string.Join(", ", new FilteredElementCollector(doc).OfClass(typeof(PrintSetting)).Select(s => s.Name))}.");
            pm.PrintSetup.CurrentPrintSetting = ps;
        }
        bool combined = Flag(p, "combined", true);
        string folder = null, file = null;
        // A virtual printer (PDF / XPS writer) cannot print to paper (Revit refuses PrintToFile = false), and printing it to a
        // file opens the driver's own Save dialog, which blocks Revit and this bridge (live tested 0.49.0: Microsoft Print to PDF).
        if (pm.IsVirtual != VirtualPrinterType.None || DialogDriver(pm.PrinterName))
            throw new ArgumentException($"Printer '{pm.PrinterName}' is a virtual (PDF / XPS) printer: it cannot print to paper, and printing it to a file opens its own Save dialog, which blocks Revit and this bridge. "
                + "For PDF use export_pdf (with a PDF export setup made by export_setup_create). 'print' is for real printers and plotters: on paper with confirm: true, or to a file with a driver that writes the file Revit names.");
        if (Has(p, "folder"))
        {
            folder = EditContext.Folder(p);
            string fname = EditContext.SafeName(Str(p, "name") ?? IOPath.GetFileNameWithoutExtension(doc.Title));
            string ext = Str(p, "extension") ?? ".prn";
            if (!ext.StartsWith(".")) ext = "." + ext;
            file = fname + ext;
            c.GuardOverwrite(p, folder, file);
            pm.CombinedFile = combined;
            pm.PrintToFile = true;
        }
        else
        {
            if (!Flag(p, "confirm", false)) throw new ArgumentException("Printing to a printer sends paper jobs: pass confirm: true, or give 'folder' to print to a file.");
            pm.PrintToFile = false;
        }
        pm.Apply();
        string name = file;
        if (folder != null)
            c.DeferOutput(folder, p, stage =>
            {
                pm.PrintToFileName = IOPath.Combine(stage, name);
                if (!pm.SubmitPrint()) throw new InvalidOperationException("Revit did not print.");
            });
        else c.Defer(() => { if (!pm.SubmitPrint()) throw new InvalidOperationException("Revit did not print."); });
        return new { printer = pm.PrinterName, views = views.Select(v => v is ViewSheet s ? $"{s.SheetNumber} - {s.Name}" : v.Name).ToList(),
                     setting = pm.PrintSetup.CurrentPrintSetting is PrintSetting cur ? cur.Name : "<in-session>",
                     file = file == null ? null : IOPath.Combine(folder, file), combined, status = "see postCommit for the execution outcome" };
    }

    // ---------------------------------------------------------------- G26 images

    private static readonly Dictionary<string, BoxPlacement> Boxes = new Dictionary<string, BoxPlacement>
    {
        ["center"] = BoxPlacement.Center, ["top_left"] = BoxPlacement.TopLeft, ["top_right"] = BoxPlacement.TopRight,
        ["bottom_left"] = BoxPlacement.BottomLeft, ["bottom_right"] = BoxPlacement.BottomRight,
    };

    private static object ImagePlace(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string path = EditContext.FullPath(NeedStr(p, "path"), "path");
        if (!File.Exists(path)) throw new ArgumentException($"No file '{path}'.");
        string ext = IOPath.GetExtension(path).ToLowerInvariant();
        if (!new[] { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".pdf" }.Contains(ext))
            throw new ArgumentException("'path' must be an image (.png, .jpg, .bmp, .tif) or a .pdf.");
        var view = Find.ViewOrActive(doc, p);
        if (view is View3D || view is ViewSchedule) throw new ArgumentException($"Images go on 2D views and sheets; '{view.Name}' is not one.");
        var type = new FilteredElementCollector(doc).OfClass(typeof(ImageType)).Cast<ImageType>()
            .FirstOrDefault(t => { try { return string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase); } catch { return false; } });
        bool reused = type != null;
        if (type != null && Flag(p, "reload", false)) { c.Editable(type); type.Reload(); }
        if (type == null)
        {
            var opts = new ImageTypeOptions(path, false, ImageTypeSource.Import);
            if (ext == ".pdf" && Dbl(p, "page") is double pg) opts.PageNumber = IntegerValue(pg, "'page'");
            type = ImageType.Create(doc, opts);
        }
        var at = U.NeedPt(p, "point");
        string anchor = Choice(p, "anchor", "center", Boxes.Keys.ToArray());
        var inst = ImageInstance.Create(doc, view, type.Id, new ImagePlacementOptions(new XYZ(at.X, at.Y, 0), Boxes[anchor]));
        if (Dbl(p, "width") is double w)
        {
            if (w <= 0) throw new ArgumentException("'width' must be positive.");
            inst.LockProportions = !Has(p, "height");
            inst.Width = U.In(w);
        }
        if (Dbl(p, "height") is double h)
        {
            if (h <= 0) throw new ArgumentException("'height' must be positive.");
            if (!Has(p, "width")) inst.LockProportions = true;
            inst.Height = U.In(h);
        }
        if (Has(p, "draw")) inst.DrawLayer = Choice(p, "draw", null, "background", "foreground") == "background" ? DrawLayer.Background : DrawLayer.Foreground;
        return new { id = inst.Id.Value, type = type.Id.Value, typeReused = reused, view = view.Name, width = U.Out(inst.Width), height = U.Out(inst.Height),
                     drawLayer = inst.DrawLayer.ToString() };
    }

    // ---------------------------------------------------------------- G27 draw order, viewport anchors, alignment

    private static object DrawOrder(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p);
        var ids = Ids(p, "ids", 2000);
        string to = Choice(p, "to", null, "front", "back", "forward", "backward");
        if (!DetailElementOrderUtils.AreDetailElements(doc, view, ids))
        {
            var bad = ids.First(id => !DetailElementOrderUtils.IsDetailElement(doc, view, id));
            throw new ArgumentException($"Element {bad.Value} is not a detail element of view '{view.Name}' (draw order is for detail lines, regions, components, images ...).");
        }
        if (to == "front") DetailElementOrderUtils.BringToFront(doc, view, ids);
        else if (to == "back") DetailElementOrderUtils.SendToBack(doc, view, ids);
        else if (to == "forward") DetailElementOrderUtils.BringForward(doc, view, ids);
        else DetailElementOrderUtils.SendBackward(doc, view, ids);
        List<long> order = null;
        try { order = DetailElementOrderUtils.GetDrawOrderForDetails(view, new HashSet<ElementId>(ids)).Select(i => i.Value).ToList(); } catch { }
        return new { view = view.Name, to, ids = ids.Select(i => i.Value).ToList(), order, note = "order: the given elements from back to front" };
    }

    // ---------------------------------------------------------------- box anchors (schedules on sheets; viewports on Revit 2024)

    private static readonly string[] BoxAnchors = { "center", "top_left", "top_right", "bottom_left", "bottom_right" };

    /// <summary>The outline on the sheet: a viewport's box (without its title), a schedule's whole table.</summary>
    private static (XYZ min, XYZ max) SheetBox(Document doc, Element e)
    {
        if (e is Viewport vp) { var o = vp.GetBoxOutline(); return (o.MinimumPoint, o.MaximumPoint); }
        var bb = e.get_BoundingBox(doc.GetElement(e.OwnerViewId) as View) ?? throw new ArgumentException($"Element {e.Id.Value} has no extent on its sheet.");
        return (bb.Min, bb.Max);
    }

    private static XYZ BoxPoint(Document doc, Element e, string anchor)
    {
        var (mn, mx) = SheetBox(doc, e);
        double x = anchor == "center" ? (mn.X + mx.X) / 2 : anchor.EndsWith("left") ? mn.X : mx.X;
        double y = anchor == "center" ? (mn.Y + mx.Y) / 2 : anchor.StartsWith("top") ? mx.Y : mn.Y;
        return new XYZ(x, y, 0);
    }

    /// <summary>Move a viewport or a schedule on its sheet so that its box anchor lands on 'at'.</summary>
    private static void MoveBoxTo(Document doc, Element e, string anchor, XYZ at)
    {
        var d = at - BoxPoint(doc, e, anchor);
        d = new XYZ(d.X, d.Y, 0);
        if (d.GetLength() < 1e-9) return;
        if (e is Viewport vp) vp.SetBoxCenter(vp.GetBoxCenter() + d);
        else ElementTransformUtils.MoveElement(doc, e.Id, d);
    }

    private static Element SheetItem(EditContext c, ElementId id)
    {
        var e = Find.Elem(c.Doc, id);
        if (e is ScheduleSheetInstance ssi && ssi.IsTitleblockRevisionSchedule) throw new ArgumentException($"{id.Value} is a title block's revision schedule; it moves with the title block.");
        if (!(e is Viewport) && !(e is ScheduleSheetInstance)) throw new ArgumentException($"{id.Value} is not a viewport or a schedule on a sheet.");
        return e;
    }

#if REVIT2024
    /// <summary>Revit 2024: line up viewports and schedules by their box on the sheet (the viewport box without its title).</summary>
    private static object ViewportAlign(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string anchor = Choice(p, "anchor", "center", BoxAnchors.Concat(new[] { "view_origin" }).ToArray());
        if (anchor == "view_origin") throw new ArgumentException("Anchor 'view_origin' needs Revit 2027 (Viewport.SetViewAnchorAndPosition). On 2024 use center or a corner of the viewport box.");
        if (Has(p, "position") == Has(p, "match")) throw new ArgumentException("Give 'position' ([x, y] on the sheet) or 'match' (a viewport or schedule id), one of them.");
        XYZ at;
        if (Has(p, "match")) at = BoxPoint(doc, SheetItem(c, NeedId(p, "match")), anchor);
        else { var q = U.NeedPt(p, "position"); at = new XYZ(q.X, q.Y, 0); }
        var rows = new List<object>();
        foreach (var id in Ids(p, "viewports", 200))
        {
            var e = c.Editable(SheetItem(c, id));
            MoveBoxTo(doc, e, anchor, at);
            rows.Add(new { id = id.Value, kind = e is Viewport ? "viewport" : "schedule", anchor, at = U.Xy(BoxPoint(doc, e, anchor)) });
        }
        return new { aligned = rows.Count, viewports = rows, note = "Revit 2024: anchors are points of the viewport box (crop region plus annotation crop), titles not included." };
    }

    /// <summary>Revit 2024: line up annotations by their extent in the view; tags move their head (leaders stay on their elements), text notes their origin.</summary>
    private static object AnnotationAlign(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string edge = Choice(p, "edge", null, "left", "right", "top", "bottom", "center_h", "center_v");
        var els = Ids(p, "ids", 500).Select(id => c.Editable(Find.Elem(doc, id))).ToList();
        if (els.Count < 1) throw new ArgumentException("Give the annotations to align in 'ids'.");
        var view = doc.GetElement(els[0].OwnerViewId) as View ?? throw new ArgumentException($"{els[0].Id.Value} is not in a view.");
        if (els.Any(e => e.OwnerViewId != view.Id)) throw new ArgumentException("All annotations must be in the same view.");
        var bad = els.FirstOrDefault(e => !(e is IndependentTag) && !(e is TextNote) && !(e is SpatialElementTag) && e.Category?.CategoryType != CategoryType.Annotation);
        if (bad != null) throw new ArgumentException($"Element {bad.Id.Value} is not an annotation (tags, text notes, keynotes and other annotation symbols align).");
        XYZ right = view.RightDirection, up = view.UpDirection;
        bool horiz = edge == "left" || edge == "right" || edge == "center_v";
        XYZ axis = horiz ? right : up;
        double Coord(Element e)
        {
            var bb = e.get_BoundingBox(view) ?? throw new ArgumentException($"Element {e.Id.Value} has no extent in the view.");
            var pts = new[] { bb.Min, bb.Max, new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z) }.Select(q => q.DotProduct(axis)).ToList();
            if (edge == "center_h" || edge == "center_v") return (pts.Min() + pts.Max()) / 2;
            return edge == "left" || edge == "bottom" ? pts.Min() : pts.Max();
        }
        var now = els.ToDictionary(e => e.Id, Coord);
        double target;
        if (Dbl(p, "to") is double t) target = U.In(t);
        else if (edge == "left" || edge == "bottom") target = now.Values.Min();
        else if (edge == "right" || edge == "top") target = now.Values.Max();
        else target = now.Values.Average();
        var rows = new List<object>();
        foreach (var e in els)
        {
            double d = target - now[e.Id];
            if (Math.Abs(d) > 1e-9)
            {
                var v = axis * d;
                if (e is IndependentTag tag) tag.TagHeadPosition = tag.TagHeadPosition + v;
                else if (e is SpatialElementTag st && st.HasLeader) st.TagHeadPosition = st.TagHeadPosition + v;
                else if (e is TextNote tn) tn.Coord = tn.Coord + v;
                else ElementTransformUtils.MoveElement(doc, e.Id, v);
            }
            rows.Add(new { id = e.Id.Value, moved = U.Out(d) });
        }
        return new { view = view.Name, edge, at = U.Out(target), items = rows,
            note = "Revit 2024: edges from each annotation's extent in the view (leaders can widen it); tags keep their leader ends." };
    }
#else
    private static readonly Dictionary<string, ViewAnchor> Anchors = new Dictionary<string, ViewAnchor>
    {
        ["center"] = ViewAnchor.Center, ["top_left"] = ViewAnchor.TopLeft, ["top_right"] = ViewAnchor.TopRight,
        ["bottom_left"] = ViewAnchor.BottomLeft, ["bottom_right"] = ViewAnchor.BottomRight, ["view_origin"] = ViewAnchor.ViewOrigin,
    };

    /// <summary>Put viewports' anchor points at a sheet position, or at the same anchor of another viewport (Revit 2027).</summary>
    private static object ViewportAlign(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string anchor = Choice(p, "anchor", "center", Anchors.Keys.ToArray());
        var a = Anchors[anchor];
        if (Has(p, "position") == Has(p, "match")) throw new ArgumentException("Give 'position' ([x, y] on the sheet) or 'match' (a viewport id), one of them.");
        // Every anchor except view_origin is a point of the crop region, so it needs the view's crop region on.
        void NeedCrop(Viewport vp)
        {
            if (a == ViewAnchor.ViewOrigin) return;
            var v = doc.GetElement(vp.ViewId) as View;
            if (v != null && !v.CropBoxActive)
                throw new ArgumentException($"Anchor '{anchor}' is a point of the crop region, and view '{v.Name}' (viewport {vp.Id.Value}) has its crop region off. "
                    + "Turn it on first (view_set crop_active: true), or use anchor 'view_origin'.");
        }
        XYZ at;
        if (Has(p, "match"))
        {
            var me = SheetItem(c, NeedId(p, "match"));
            if (me is Viewport m) { NeedCrop(m); at = m.GetPositionAtViewAnchor(a); }
            else if (a == ViewAnchor.ViewOrigin) throw new ArgumentException("A schedule has no view origin on the sheet: use center or a corner.");
            else at = BoxPoint(doc, me, anchor);
        }
        else { var q = U.NeedPt(p, "position"); at = new XYZ(q.X, q.Y, 0); }
        var rows = new List<object>();
        foreach (var id in Ids(p, "viewports", 200))
        {
            var item = c.Editable(SheetItem(c, id));
            if (item is ScheduleSheetInstance sch)
            {
                if (a == ViewAnchor.ViewOrigin) throw new ArgumentException($"Schedule {id.Value} has no view origin on the sheet: use center or a corner.");
                MoveBoxTo(doc, sch, anchor, at);
                rows.Add(new { id = id.Value, view = doc.GetElement(sch.ScheduleId)?.Name, anchor, at = U.Xy(BoxPoint(doc, sch, anchor)), kind = "schedule" });
                continue;
            }
            var vp = (Viewport)item;
            NeedCrop(vp);
            vp.SetViewAnchorAndPosition(a, at);
            rows.Add(new { id = id.Value, view = doc.GetElement(vp.ViewId)?.Name, anchor, at = U.Xy(vp.GetPositionAtViewAnchor(a)), kind = "viewport" });
        }
        return new { aligned = rows.Count, viewports = rows };
    }

    /// <summary>Line up annotations (tags, text, keynotes ...) on one edge or centre line, leaders kept on their targets (Revit 2027).</summary>
    private static object AnnotationAlign(EditContext c, Obj p)
    {
        var doc = c.Doc;
        string edge = Choice(p, "edge", null, "left", "right", "top", "bottom", "center_h", "center_v");
        var els = Ids(p, "ids", 500).Select(id => c.Editable(Find.Elem(doc, id))).ToList();
        if (els.Count < 1) throw new ArgumentException("Give the annotations to align in 'ids'.");
        var bad = els.FirstOrDefault(e => !AnnotationMultipleAlignmentUtils.ElementSupportsMultiAlign(e));
        if (bad != null) throw new ArgumentException($"Element {bad.Id.Value} cannot be aligned (Revit aligns tags, text notes, keynotes and similar annotations).");
        var view = doc.GetElement(els[0].OwnerViewId) as View ?? throw new ArgumentException($"{els[0].Id.Value} is not in a view.");
        if (els.Any(e => e.OwnerViewId != view.Id)) throw new ArgumentException("All annotations must be in the same view.");
        XYZ right = view.RightDirection, up = view.UpDirection;
        bool horiz = edge == "left" || edge == "right" || edge == "center_v";
        XYZ axis = horiz ? right : up;
        double Coord(Element e)
        {
            if (edge == "center_h" || edge == "center_v") return AnnotationMultipleAlignmentUtils.GetAnnotationCenter(e).DotProduct(axis);
            var vals = AnnotationMultipleAlignmentUtils.GetAnnotationOutlineWithoutLeaders(e).Select(pt => pt.DotProduct(axis)).ToList();
            return edge == "left" || edge == "bottom" ? vals.Min() : vals.Max();
        }
        var now = els.ToDictionary(e => e.Id, Coord);
        double target;
        if (Dbl(p, "to") is double t) target = U.In(t);
        else if (edge == "left" || edge == "bottom") target = now.Values.Min();
        else if (edge == "right" || edge == "top") target = now.Values.Max();
        else target = now.Values.Average();
        var rows = new List<object>();
        foreach (var e in els)
        {
            double d = target - now[e.Id];
            if (Math.Abs(d) > 1e-9) AnnotationMultipleAlignmentUtils.MoveWithAnchoredLeaders(e, axis * d);
            rows.Add(new { id = e.Id.Value, moved = U.Out(d) });
        }
        return new { view = view.Name, edge, at = U.Out(target), items = rows };
    }
#endif
}
