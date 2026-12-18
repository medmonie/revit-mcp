namespace RevitMcpBridge;

/// <summary>Roadmap phase 24 read (0.49.0, G25): saved sheet sets, PDF and DWG export setups and print settings, and the
/// printer Revit has selected. Read only.</summary>
internal static class SheetOutputRead
{
    public static object OutputSetups(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        string Label(View v) => v is ViewSheet s ? $"{s.SheetNumber} - {s.Name}" : v.Name;
        var sets = SheetOutputOps.SheetSets(doc).Select(s => new { id = s.Id.Value, name = s.Name, views = s.Views.Cast<View>().Select(Label).ToList() }).ToList();
        var pdf = ExportPDFSettings.ListNames(doc).Select(n =>
        {
            var o = ExportPDFSettings.FindByName(doc, n)?.GetOptions();
            return o == null ? (object)new { name = n } : new
            {
                name = n, combine = o.Combine, paper = o.PaperFormat.ToString(), orientation = o.PaperOrientation.ToString(), color = o.ColorDepth.ToString(),
                rasterQuality = o.RasterQuality.ToString(), zoom = o.ZoomType == ZoomType.Zoom ? (object)o.ZoomPercentage : "fit",
                hideCropBoundaries = o.HideCropBoundaries, hideScopeBoxes = o.HideScopeBoxes, hideReferencePlanes = o.HideReferencePlane,
            };
        }).ToList();
        var dwg = ExportDWGSettings.ListNames(doc).Select(n =>
        {
            var o = ExportDWGSettings.FindByName(doc, n)?.GetDWGExportOptions();
            return o == null ? (object)new { name = n } : new
            {
                name = n, sharedCoordinates = o.SharedCoords, mergedViews = o.MergedViews, colors = o.Colors.ToString(),
                units = o.TargetUnit.ToString(), layerMapping = o.LayerMapping,
            };
        }).ToList();
        var prints = new FilteredElementCollector(doc).OfClass(typeof(PrintSetting)).Cast<PrintSetting>().Select(s =>
        {
            var pp = s.PrintParameters;
            return new
            {
                name = s.Name, paper = Try(() => pp.PaperSize?.Name), orientation = pp.PageOrientation.ToString(), zoom = pp.ZoomType == ZoomType.Zoom ? (object)pp.Zoom : "fit",
                placement = pp.PaperPlacement.ToString(), color = pp.ColorDepth.ToString(), rasterQuality = pp.RasterQuality.ToString(), hiddenLines = pp.HiddenLineViews.ToString(),
            };
        }).ToList();
        return new { printer = Try(() => doc.PrintManager.PrinterName), sheetSets = sets, pdfSetups = pdf, dwgSetups = dwg, printSettings = prints };
    }

    private static string Try(Func<string> f) { try { return f(); } catch { return null; } }
}
