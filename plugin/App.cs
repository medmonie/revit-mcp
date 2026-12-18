using Autodesk.Revit.Attributes;

namespace RevitMcpBridge;

/// <summary>
/// Entry point. Revit calls OnStartup on its main thread when the add-in is loaded and OnShutdown on exit.
/// </summary>
public class App : IExternalApplication
{
    public Result OnStartup(UIControlledApplication application)
    {
        try
        {
            MainThread.Init();
            BridgeServer.Start(application.ControlledApplication.VersionNumber);
        }
        catch (Exception ex)
        {
            BridgeServer.Stop();
            MainThread.Shutdown();
            TaskDialog.Show("Revit MCP bridge", "The bridge failed to start: " + ex.Message);
            return Result.Succeeded;   // never stop Revit from starting
        }

        try { Provenance.Register(application.ActiveAddInId); }
        catch (Exception ex) { Audit.Write("provenance_not_registered", new { error = ex.Message }); }   // edits still work, unstamped

        try { Guards.Register(application); }
        catch (Exception ex) { Audit.Write("guards_not_registered", new { error = ex.Message }); }
        try { Activity.Register(application); }
        catch (Exception ex) { Audit.Write("activity_pane_not_registered", new { error = ex.Message }); }

        try
        {
            string dll = typeof(App).Assembly.Location;
            var panel = application.CreateRibbonPanel("MCP Bridge");   // on the Add-Ins tab
            Button(panel, dll, "McpStatus", "MCP\nStatus", typeof(StatusCommand),
                "Shows the bridge state. With several Revit windows open, makes THIS one the one the AI assistant talks to.");
            Button(panel, dll, "McpAllow", "Allow\nEditing", typeof(AllowCommand),
                "Allow the AI assistant (Claude, Codex, Gemini ...) to edit for the rest of this Revit session without the one-time dialog.");
            Button(panel, dll, "McpRevoke", "Stop\nEditing", typeof(RevokeCommand),
                "Withdraw the edit permission; the next edit request asks again. Reading keeps working.");
            Button(panel, dll, "McpActivity", "MCP\nActivity", typeof(ActivityCommand),
                "Show or hide the MCP Activity pane: what the AI assistant did in this session, newest first.");
        }
        catch { /* the buttons are a convenience; the bridge works without them */ }
        return Result.Succeeded;
    }

    private static void Button(RibbonPanel panel, string dll, string name, string text, Type command, string tip)
    {
        var data = new PushButtonData(name, text, dll, command.FullName) { ToolTip = tip };
        panel.AddItem(data);
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        BridgeServer.Stop();
        MainThread.Shutdown();
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class StatusCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        string note = "";
        if (!BridgeServer.Running)
        {
            // The bridge stopped (its listener failed): start it again here instead of needing a Revit restart.
            try
            {
                BridgeServer.Start(commandData.Application.Application.VersionNumber);
                Audit.Write("bridge_restarted", new { by = "MCP Status button" });
                note = "\n\nThe bridge had stopped and was started again.";
            }
            catch (Exception ex) { note = "\n\nThe bridge had stopped and could not be started again: " + ex.Message; }
        }
        try { BridgeServer.WriteBridgeFile(); }
        catch (Exception ex) { note = "\n\nCould not make this Revit the default for the AI assistant: " + ex.Message; }
        TaskDialog.Show("Revit MCP bridge", BridgeServer.Describe() + note);
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class AllowCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        WriteGate.Grant("Allow Editing button");
        TaskDialog.Show("Revit MCP bridge", "The AI assistant may now edit models in this Revit session.\nPress Stop Editing to switch it off.");
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class RevokeCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        WriteGate.Revoke("Stop Editing button");
        TaskDialog.Show("Revit MCP bridge", "Editing by the AI assistant is switched off. Reading still works.");
        return Result.Succeeded;
    }
}
