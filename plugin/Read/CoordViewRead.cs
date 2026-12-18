namespace RevitMcpBridge;

/// <summary>Roadmap phase 24 reads (0.46.0, G1, G3, G6): the state of a 3D view (section box, camera, lock, temporary
/// hide / isolate), workset and link visibility per view, and in-canvas markers (TemporaryGraphicsManager: session
/// graphics, never saved, not part of the model).</summary>
internal static class CoordViewRead
{
    public static object View3dInfo(Rc rc, Obj p)
    {
        var v = CoordViewOps.View3dOf(rc.Doc, p);
        var or = v.GetOrientation();
        var o = new Obj
        {
            ["view"] = v.Name, ["id"] = v.Id.Value, ["perspective"] = v.IsPerspective, ["locked"] = v.IsLocked,
            ["sectionBoxActive"] = v.IsSectionBoxActive,
            ["eye"] = U.Xyz(or.EyePosition),
            ["forward"] = new[] { Math.Round(or.ForwardDirection.X, 6), Math.Round(or.ForwardDirection.Y, 6), Math.Round(or.ForwardDirection.Z, 6) },
            ["up"] = new[] { Math.Round(or.UpDirection.X, 6), Math.Round(or.UpDirection.Y, 6), Math.Round(or.UpDirection.Z, 6) },
            ["temporaryHideIsolate"] = v.IsInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate),
        };
        if (v.IsSectionBoxActive) o["sectionBox"] = CoordViewOps.BoxOut(v.GetSectionBox());
        if (v.ViewTemplateId != ElementId.InvalidElementId) o["template"] = rc.Doc.GetElement(v.ViewTemplateId)?.Name;
        return o;
    }

    public static object ViewVisibilityInfo(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        string given = Ref(p, "view");
        View v = given == null ? Find.ViewOrActive(doc, p)
            : new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => x.IsTemplate && x.Name.Equals(given, StringComparison.OrdinalIgnoreCase))
              ?? Find.ViewOf(doc, given);
        var o = new Obj { ["view"] = v.Name, ["template"] = v.IsTemplate };
        if (doc.IsWorkshared)
        {
            var defaults = WorksetDefaultVisibilitySettings.GetWorksetDefaultVisibilitySettings(doc);
            o["worksets"] = new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).ToWorksets()
                .OrderBy(w => w.Name)
                .Select(w => new { workset = w.Name, inView = v.GetWorksetVisibility(w.Id).ToString(), visibleByDefault = defaults.IsWorksetVisible(w.Id), open = w.IsOpen })
                .ToList();
        }
        else o["worksets"] = new List<object>();
        var links = new List<object>();
        foreach (var inst in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
        {
            string mode = "ByHostView", linkedView = null, level = "default";
            try
            {
                var s = v.GetLinkOverrides(inst.Id);
                if (s != null) level = "instance";
                else { s = v.GetLinkOverrides(inst.GetTypeId()); if (s != null) level = "type"; }
                if (s != null)
                {
                    mode = s.LinkVisibilityType.ToString();
                    if (s.LinkedViewId != ElementId.InvalidElementId) linkedView = inst.GetLinkDocument()?.GetElement(s.LinkedViewId)?.Name;
                }
            }
            catch { /* views that cannot carry link overrides */ }
            links.Add(new { link = inst.Name, id = inst.Id.Value, mode, linkedView, overrideOn = level });
        }
        o["links"] = links;
        return o;
    }

    // ---------------------------------------------------------------- in-canvas markers (G6)

    private static readonly Dictionary<string, List<int>> Markers = new Dictionary<string, List<int>>();

    /// <summary>A 24 x 24 filled circle as a BMP file, made once (no image library needed).</summary>
    private static string DefaultImage()
    {
        string path = IOPath.Combine(IOPath.GetTempPath(), "revit_mcp_marker.bmp");
        if (File.Exists(path)) return path;
        const int n = 24;
        int row = n * 3 + ((4 - n * 3 % 4) % 4);
        var bytes = new byte[54 + row * n];
        void W32(int at, int v) { bytes[at] = (byte)v; bytes[at + 1] = (byte)(v >> 8); bytes[at + 2] = (byte)(v >> 16); bytes[at + 3] = (byte)(v >> 24); }
        bytes[0] = (byte)'B'; bytes[1] = (byte)'M'; W32(2, bytes.Length); W32(10, 54); W32(14, 40); W32(18, n); W32(22, n);
        bytes[26] = 1; bytes[28] = 24; W32(34, row * n);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double dx = x - 11.5, dy = y - 11.5, r = Math.Sqrt(dx * dx + dy * dy);
                int at = 54 + y * row + x * 3;
                (byte b, byte g, byte rr) = r <= 9 ? ((byte)0, (byte)80, (byte)230) : r <= 11 ? ((byte)255, (byte)255, (byte)255) : ((byte)255, (byte)255, (byte)255);
                bytes[at] = b; bytes[at + 1] = g; bytes[at + 2] = rr;
            }
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static object CanvasMarkers(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var v = Find.ViewOrActive(doc, p);
        var pts = U.PtList(p, "points", 1, 200);
        string image = Str(p, "image") is string img ? EditContext.FullPath(img, "image") : DefaultImage();
        if (!File.Exists(image)) throw new ArgumentException($"No image file at {image}.");
        string tooltip = Str(p, "tooltip");
#if REVIT2024
        if (tooltip != null) throw new ArgumentException("Marker tooltips need Revit 2027 (TemporaryGraphicsManager.SetTooltip).");
#endif
        var mgr = TemporaryGraphicsManager.GetTemporaryGraphicsManager(doc);
        if (!Markers.TryGetValue(doc.PathName + "|" + doc.Title, out var list)) Markers[doc.PathName + "|" + doc.Title] = list = new List<int>();
        var made = new List<int>();
        foreach (var pt in pts)
        {
            int idx = mgr.AddControl(new InCanvasControlData(image, pt), v.Id);
#if !REVIT2024
            if (tooltip != null) mgr.SetTooltip(idx, tooltip);
#endif
            made.Add(idx); list.Add(idx);
        }
        rc.UiDoc.RefreshActiveView();
        return new { view = v.Name, markers = made.Count, indexes = made, image,
                     note = "Session graphics only: not saved, not undoable, gone when the model closes. canvas_markers_clear removes them." };
    }

    public static object CanvasMarkersClear(Rc rc, Obj p)
    {
        var doc = rc.Doc;
        var mgr = TemporaryGraphicsManager.GetTemporaryGraphicsManager(doc);
        string key = doc.PathName + "|" + doc.Title;
        int n = Markers.TryGetValue(key, out var list) ? list.Count : 0;
        mgr.Clear();
        Markers.Remove(key);
        rc.UiDoc.RefreshActiveView();
        return new { cleared = n, note = "All temporary in-canvas controls in this model were removed." };
    }
}
