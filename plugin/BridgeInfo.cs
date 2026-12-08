namespace RevitMcpBridge;

/// <summary>Version and per-user data folder of the bridge.</summary>
internal static class BridgeInfo
{
    /// <summary>Keep server/catalog.py BRIDGE_VERSION in step; the tests check it.</summary>
    public const string Version = "0.43.3";

    /// <summary>%LOCALAPPDATA%\RevitMcpBridge: bridge.json (connection details) and audit.log.</summary>
    public static string DataFolder => IOPath.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "RevitMcpBridge");

    /// <summary>%TEMP%\RevitMcpFamilies: where family_create saves when no folder is given.</summary>
    public static string FamilyFolder => IOPath.Combine(IOPath.GetTempPath(), "RevitMcpFamilies");

    public static readonly int ProcessId = System.Diagnostics.Process.GetCurrentProcess().Id;
}
