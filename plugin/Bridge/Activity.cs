using Autodesk.Revit.Attributes;
using System.Windows;
using WpfText = System.Windows.Controls.TextBox;
using ScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility;
using System.Windows.Threading;

namespace RevitMcpBridge;

/// <summary>Revit UI hooks (0.66, gap G45): a dockable "MCP Activity" pane that lists what the AI assistant did in this
/// session (each edit batch, worksharing action and quality gate, newest first), a ribbon button to show it, and on
/// Revit 2027 entries in the right-click menu. Revit's toast notification is internal in the 2027 API, so the pane is
/// where a committed batch shows up.</summary>
internal static class Activity
{
    public static readonly DockablePaneId PaneId = new DockablePaneId(new Guid("6c1f3f0e-7d0b-4b8a-9a54-3f7d2b9e6a11"));
    private static readonly object Sync = new object();
    private static readonly LinkedList<string> Lines = new LinkedList<string>();
    private static int _version;

    public static void Add(string what, string state, string detail)
    {
        string line = $"{DateTime.Now:HH:mm:ss}  {what}  {state}" + (string.IsNullOrEmpty(detail) ? "" : "  " + (detail.Length > 300 ? detail.Substring(0, 300) + " ..." : detail));
        lock (Sync) { Lines.AddFirst(line); while (Lines.Count > 200) Lines.RemoveLast(); _version++; }
    }

    public static List<string> Recent(int n) { lock (Sync) return Lines.Take(n).ToList(); }

    private static (int, string) Snapshot() { lock (Sync) return (_version, string.Join("\n", Lines)); }

    /// <summary>One line for an edit request: its operations, or the action name.</summary>
    public static string Describe(string method, Obj args)
    {
        if (method == "edit" && args != null && args.TryGetValue("operations", out var ops) && ops is List<object> list)
        {
            var names = list.OfType<Obj>().Select(o => o.TryGetValue("op", out var n) ? n as string : null).Where(n => n != null).ToList();
            bool dry = args.TryGetValue("dry_run", out var d) && d is bool b && b;
            return (dry ? "dry run: " : "") + string.Join(", ", names.GroupBy(n => n).Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key));
        }
        return method;
    }

    public static void Register(UIControlledApplication app)
    {
        app.RegisterDockablePane(PaneId, "MCP Activity", new PaneProvider());
#if !REVIT2024
        try { app.RegisterContextMenu(typeof(App).FullName, new MenuCreator()); }
        catch (Exception ex) { Audit.Write("context_menu_not_registered", new { error = ex.Message }); }
#endif
    }

    private sealed class PaneProvider : IDockablePaneProvider
    {
        public void SetupDockablePane(DockablePaneProviderData data)
        {
            var text = new WpfText
            {
                IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0),
                Text = "Nothing yet: edits, worksharing actions and quality gates of the AI assistant appear here.",
            };
            int shown = -1;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (s, e) =>
            {
                var (v, t) = Snapshot();
                if (v == shown) return;
                shown = v;
                text.Text = t;
            };
            timer.Start();
            data.FrameworkElement = text;
            data.VisibleByDefault = false;
            data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right };
        }
    }

#if !REVIT2024
    private sealed class MenuCreator : IContextMenuCreator
    {
        public void BuildContextMenu(Autodesk.Revit.UI.ContextMenu menu)
        {
            string dll = typeof(App).Assembly.Location;
            menu.AddItem(new SeparatorItem());
            var sub = new Autodesk.Revit.UI.ContextMenu();
            sub.AddItem(new CommandMenuItem("Show MCP activity", typeof(ActivityCommand).FullName, dll));
            sub.AddItem(new CommandMenuItem("Allow AI editing", typeof(AllowCommand).FullName, dll));
            sub.AddItem(new CommandMenuItem("Stop AI editing", typeof(RevokeCommand).FullName, dll));
            menu.AddItem(new SubMenuItem("MCP bridge", sub));
        }
    }
#endif
}

[Transaction(TransactionMode.Manual)]
public class ActivityCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            var pane = commandData.Application.GetDockablePane(Activity.PaneId);
            if (pane.IsShown()) pane.Hide(); else pane.Show();
        }
        catch (Exception ex) { TaskDialog.Show("Revit MCP bridge", "The MCP Activity pane is not available: " + ex.Message); }
        return Result.Succeeded;
    }
}
