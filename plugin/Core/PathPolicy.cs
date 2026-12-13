namespace RevitMcpBridge;

/// <summary>
/// Where Claude may read and write files on this PC. Optional: without the file every full path is accepted, as before.
/// %LOCALAPPDATA%\RevitMcpBridge\allowed_roots.txt lists one folder per line (# starts a comment); with at least one
/// folder listed, every path a request names must lie inside one of them. The MCP server applies the same file to the
/// workbooks it writes (server/xlsx_util.py). Device paths (\\?\ and \\.\) are never accepted.
/// </summary>
internal static class PathPolicy
{
    public static string FilePath => IOPath.Combine(BridgeInfo.DataFolder, "allowed_roots.txt");

    public static List<string> Roots()
    {
        var roots = new List<string>();
        try
        {
            foreach (string raw in File.ReadAllLines(FilePath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                roots.Add(WithSeparator(IOPath.GetFullPath(System.Environment.ExpandEnvironmentVariables(line))));
            }
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
        {
            // An unreadable or malformed list must not open everything up.
            throw new InvalidOperationException($"The allowed folders list {FilePath} cannot be read: {ex.Message}");
        }
        return roots;
    }

    private static string WithSeparator(string folder) =>
        folder.EndsWith(IOPath.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? folder : folder + IOPath.DirectorySeparatorChar;

    /// <summary>fullPath as given, or an error naming the argument when it is a device path or outside the allowed folders.</summary>
    public static string Check(string fullPath, string argument, List<string> roots = null)
    {
        if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new ArgumentException($"'{argument}' must be an ordinary file path, not a device path.");
        roots = roots ?? Roots();
        if (roots.Count == 0) return fullPath;
        string candidate = WithSeparator(fullPath);
        if (roots.Any(root => candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            || candidate.StartsWith(WithSeparator(DocumentActions.ScratchFolder), StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith(WithSeparator(BridgeInfo.FamilyFolder), StringComparison.OrdinalIgnoreCase))
        {
            for (string part = fullPath; part != null; part = IOPath.GetDirectoryName(part))
            {
                if (IsLink(part))
                    throw new ArgumentException($"'{argument}' passes through a link ({part}). Use the physical path inside an allowed folder.");
            }
            return fullPath;
        }
        throw new ArgumentException($"'{argument}' is outside the folders the MCP bridge may use on this PC. Allowed: " +
            string.Join("; ", roots.Select(r => r.TrimEnd(IOPath.DirectorySeparatorChar))) +
            $". To allow another folder, add it to {FilePath}.");
    }

    /// <summary>
    /// True for a symbolic link, junction or mount point: a name that stands for another location. Cloud placeholders
    /// (OneDrive Files On-Demand and other Windows Cloud Files providers) are reparse points too but stay where they
    /// are, so they are not links. A reparse point whose tag cannot be read counts as a link.
    /// </summary>
    public static bool IsLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0) return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException) { return false; }
        try
        {
            IntPtr handle = FindFirstFileW(path.TrimEnd(IOPath.DirectorySeparatorChar, IOPath.AltDirectorySeparatorChar), out var data);
            if (handle == new IntPtr(-1)) return true;
            FindClose(handle);
            const uint nameSurrogate = 0x20000000;   // IsReparseTagNameSurrogate
            return (data.dwReserved0 & nameSurrogate) != 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) { return true; }
    }

    // WIN32_FIND_DATAW packs its FILETIMEs at 4 bytes. Without Pack = 4 the CLR aligns the longs at 8, every field after
    // dwFileAttributes moves by 4 and dwReserved0 (the reparse tag) reads dwReserved1, so a junction looked like no link.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode, Pack = 4)]
    private struct FindData
    {
        public uint dwFileAttributes;
        public long ftCreationTime, ftLastAccessTime, ftLastWriteTime;
        public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileW(string fileName, out FindData data);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool FindClose(IntPtr handle);
}
