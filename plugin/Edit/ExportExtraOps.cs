namespace RevitMcpBridge;

/// <summary>More export formats (0.64, gap G40): OBJ and STL (mesh, from a 3D view), SAT (ACIS solids, per view set),
/// DWFx and DXF. Written through the staged export publication like the other exports. USD export has no public API
/// in Revit 2027.4 (USDExportOptions is not in RevitAPI.dll), so it is not offered.</summary>
internal static class ExportExtraOps
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
    {
        ops["export_obj"] = ExportObj;
        ops["export_stl"] = ExportStl;
        ops["export_sat"] = ExportSat;
        ops["export_dwfx"] = ExportDwfx;
        ops["export_dxf"] = ExportDxf;
    }

    private const string Queued = "see postCommit for the execution outcome";

    private static View3D View3DOf(EditContext c, string format, Obj p)
    {
        var v3 = (Has(p, "view") ? Find.ViewOf(c.Doc, NeedRef(p, "view")) : c.Doc.ActiveView) as View3D;
        if (Has(p, "view") && (v3 == null || v3.IsTemplate)) throw new ArgumentException($"{format} export needs a 3D view in 'view'.");
        v3 = v3 != null && !v3.IsTemplate ? v3 : new FilteredElementCollector(c.Doc).OfClass(typeof(View3D)).Cast<View3D>()
                 .Where(x => !x.IsTemplate && !x.IsPerspective).OrderBy(x => x.Name == "{3D}" ? 0 : 1).ThenBy(x => x.Name).FirstOrDefault()
             ?? throw new ArgumentException($"{format} export needs a 3D view: give 'view' (a 3D view) or make one.");
        return v3;
    }

    private static ExportUnit Unit(Obj p)
    {
        string u = Choice(p, "unit", "default", "default", "mm", "cm", "m", "inch", "foot");
        return u switch
        {
            "mm" => ExportUnit.Millimeter, "cm" => ExportUnit.Centimeter, "m" => ExportUnit.Meter,
            "inch" => ExportUnit.Inch, "foot" => ExportUnit.Foot, _ => ExportUnit.Default,
        };
    }

    private static ExportResolution Resolution(Obj p)
    {
        string r = Choice(p, "resolution", "medium", "coarse", "medium", "fine");
        return r == "coarse" ? ExportResolution.Coarse : r == "fine" ? ExportResolution.Fine : ExportResolution.Medium;
    }

    private static object ExportObj(EditContext c, Obj p)
    {
        string folder = EditContext.Folder(p), name = ExportOps.BaseName(c, p);
        c.GuardOverwrite(p, folder, name + ".obj");
        var v3 = View3DOf(c, "OBJ", p);
        var o = new OBJExportOptions(Resolution(p)) { TargetUnit = Unit(p) };
        o.ViewId = v3.Id;
        c.DeferOutput(folder, p, stage => { if (!c.Doc.Export(stage, name, o)) throw new InvalidOperationException("OBJ export failed (the view may show no model geometry)."); });
        return new { folder, file = name + ".obj", view = v3.Name, unit = o.TargetUnit.ToString(), status = Queued };
    }

    private static object ExportStl(EditContext c, Obj p)
    {
        string folder = EditContext.Folder(p), name = ExportOps.BaseName(c, p);
        c.GuardOverwrite(p, folder, name + ".stl");
        var v3 = View3DOf(c, "STL", p);
        var o = new STLExportOptions(Resolution(p)) { TargetUnit = Unit(p), ExportBinary = Flag(p, "binary", true), ExportColor = Flag(p, "color", false) };
        o.ViewId = v3.Id;
        c.DeferOutput(folder, p, stage => { if (!c.Doc.Export(stage, name, o)) throw new InvalidOperationException("STL export failed (the view may show no model geometry)."); });
        return new { folder, file = name + ".stl", view = v3.Name, unit = o.TargetUnit.ToString(), binary = o.ExportBinary, status = Queued };
    }

    private static object ExportSat(EditContext c, Obj p)
    {
        string folder = EditContext.Folder(p), name = ExportOps.BaseName(c, p);
        var views = ExportOps.Views(c, p);
        if (views.Any(v => v is ViewSheet)) throw new ArgumentException("SAT exports model views (3D, plans, sections), not sheets.");
        c.GuardOverwrite(p, folder, name + "*.sat");
        var ids = views.Select(v => v.Id).ToList();
        c.DeferOutput(folder, p, stage => { if (!c.Doc.Export(stage, name, ids, new SATExportOptions())) throw new InvalidOperationException("SAT export failed."); });
        return new { folder, name, views = views.Select(v => v.Name).ToList(),
            note = "Revit writes one .sat per view; with several views it adds the view name to each file name.", status = Queued };
    }

    private static object ExportDwfx(EditContext c, Obj p)
    {
        string folder = EditContext.Folder(p);
        var views = ExportOps.Views(c, p);
        if (Flag(p, "merged", true))
        {
            string name = ExportOps.BaseName(c, p);
            c.GuardOverwrite(p, folder, name + ".dwfx");
            c.DeferOutput(folder, p, stage =>
            {
                if (!ExportOps.Rolled(c.Doc, "DWFx export", () => c.Doc.Export(stage, name, ExportOps.SetOf(views), new DWFXExportOptions { MergedViews = true })))
                    throw new InvalidOperationException("DWFx export failed.");
            });
            return new { folder, files = new[] { name + ".dwfx" }, merged = true, views = views.Select(v => v.Name).ToList(), status = Queued };
        }
        var files = ExportOps.Named(c, p, views, folder, ".dwfx");
        c.DeferOutput(folder, p, stage =>
        {
            var failed = files.Where(f => !ExportOps.Rolled(c.Doc, "DWFx export", () => c.Doc.Export(stage, f.file, ExportOps.SetOf(new[] { f.view }), new DWFXExportOptions()))).Select(f => f.file).ToList();
            if (failed.Count > 0) throw new InvalidOperationException("DWFx export failed for: " + string.Join(", ", failed));
        });
        return new { folder, files = files.Select(f => f.file + ".dwfx").ToList(), merged = false, status = Queued };
    }

    private static object ExportDxf(EditContext c, Obj p)
    {
        string folder = EditContext.Folder(p);
        var views = ExportOps.Views(c, p);
        var files = ExportOps.Named(c, p, views, folder, ".dxf");
        var o = new DXFExportOptions();
        if (Has(p, "version"))
        {
            string v = NeedStr(p, "version");
            if (!Enum.TryParse(v, true, out ACADVersion av)) throw new ArgumentException($"'version' must be one of: {string.Join(", ", Enum.GetNames(typeof(ACADVersion)))}.");
            o.FileVersion = av;
        }
        c.DeferOutput(folder, p, stage =>
        {
            var failed = files.Where(f => !c.Doc.Export(stage, f.file, new List<ElementId> { f.view.Id }, o)).Select(f => f.file).ToList();
            if (failed.Count > 0) throw new InvalidOperationException("DXF export failed for: " + string.Join(", ", failed));
        });
        return new { folder, files = files.Select(f => f.file + ".dxf").ToList(), version = o.FileVersion.ToString(), status = Queued };
    }
}
