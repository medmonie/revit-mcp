using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RevitMcpBridge
{
    internal static class ExportPublication
    {
        // Each successful replacement has its own backup until the entire export is published.
        // After a failure the caller can recover both versions without racing a second writer to roll back.
        internal static void Write(string folder, bool overwrite, Action<string> export, Action<string> warn, Action<string> checkPath)
        {
            checkPath(folder);
            string stage = Path.Combine(folder, ".revit-mcp-stage-" + Guid.NewGuid().ToString("N"));
            string files = Path.Combine(stage, "files");
            string previous = Path.Combine(stage, "previous");
            Directory.CreateDirectory(files);
            try { new DirectoryInfo(stage).Attributes |= FileAttributes.Hidden; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { /* visible is fine */ }
            bool keep = false;
            try
            {
                export(files);
                var outputs = Directory.GetFiles(files, "*", SearchOption.AllDirectories)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
                if (outputs.Count == 0) throw new InvalidOperationException("The exporter wrote no files.");
                // Nothing is published unless every target is allowed and, without overwrite, free.
                foreach (string source in outputs)
                {
                    string target = Path.Combine(folder, source.Substring(files.Length + 1));
                    checkPath(target);
                    if (!overwrite && File.Exists(target))
                        throw new IOException("'" + Path.GetFileName(target) + "' already exists in " + folder + ". Nothing was published. Pass overwrite: true to replace it.");
                }
                var published = new List<string>();
                foreach (string source in outputs)
                {
                    string relative = source.Substring(files.Length + 1);
                    string target = Path.Combine(folder, relative);
                    keep = true;
                    try
                    {
                        checkPath(target);
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        if (overwrite && File.Exists(target))
                        {
                            string backup = Path.Combine(previous, relative);
                            Directory.CreateDirectory(Path.GetDirectoryName(backup));
                            File.Replace(source, target, backup);
                        }
                        else File.Move(source, target);
                        published.Add(relative);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
                    {
                        throw new IOException("Could not publish " + target + ". " + ex.Message +
                            " Published (" + published.Count + "): " + string.Join(", ", published) +
                            ". Recovery folder: " + stage + ". Remaining outputs are under files; backups of replaced files are under previous.", ex);
                    }
                }
                keep = false;
            }
            finally
            {
                if (!keep)
                {
                    try { Directory.Delete(stage, true); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    { warn("Could not remove export staging folder " + stage + ": " + ex.Message); }
                }
            }
        }
    }
}
