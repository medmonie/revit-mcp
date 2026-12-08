# Compile the actual publisher in isolation. All test outputs stay in one temporary folder.
$ErrorActionPreference = 'Stop'
$publisher = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '..\plugin\Edit\ExportPublication.cs')
$fixture = @'
namespace RevitMcpBridge
{
    public static class PublicationCheck
    {
        public static void Run(string folder, bool overwrite, bool blockSecond)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "a.txt"), "original");
            if (blockSecond) Directory.CreateDirectory(Path.Combine(folder, "b.txt"));
            try
            {
                ExportPublication.Write(folder, overwrite, files =>
                {
                    File.WriteAllText(Path.Combine(files, "a.txt"), "new a");
                    File.WriteAllText(Path.Combine(files, "b.txt"), "new b");
                }, message => { throw new Exception(message); }, path => {});
                if (!overwrite || blockSecond) throw new Exception("Expected publication to fail");
                if (Directory.GetDirectories(folder).Length != 0 || File.ReadAllText(Path.Combine(folder, "b.txt")) != "new b")
                    throw new Exception("Incomplete success or stale staging directory");
            }
            catch (IOException error)
            {
                if (overwrite && !blockSecond) throw;
                if (!overwrite)
                {
                    // A target that already exists is refused before anything moves: no staging folder is left.
                    if (!error.Message.Contains("Nothing was published") || Directory.GetDirectories(folder, ".revit-mcp-stage-*").Length != 0
                        || File.Exists(Path.Combine(folder, "b.txt")) || File.ReadAllText(Path.Combine(folder, "a.txt")) != "original")
                        throw new Exception("An existing target must refuse the whole set before publishing and leave no staging folder");
                    return;
                }
                var stage = Directory.GetDirectories(folder, ".revit-mcp-stage-*").Single();
                if (!error.Message.Contains(stage) || File.ReadAllText(Path.Combine(stage, "files", "b.txt")) != "new b")
                    throw new Exception("Missing recovery output or incorrect recovery path");
                if (overwrite && File.ReadAllText(Path.Combine(stage, "previous", "a.txt")) != "original")
                    throw new Exception("Previous version lost");
            }
            if (File.ReadAllText(Path.Combine(folder, "a.txt")) != (overwrite ? "new a" : "original"))
                throw new Exception("Incorrect destination after publication");
        }
    }
}
'@
Add-Type -TypeDefinition ($publisher + [Environment]::NewLine + $fixture)
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$testDir = [IO.Path]::Combine($tempRoot, 'revit-publication-' + [Guid]::NewGuid().ToString('N'))
try {
    [RevitMcpBridge.PublicationCheck]::Run((Join-Path $testDir 'success'), $true, $false)
    [RevitMcpBridge.PublicationCheck]::Run((Join-Path $testDir 'existing'), $false, $false)
    [RevitMcpBridge.PublicationCheck]::Run((Join-Path $testDir 'partial'), $true, $true)
    Write-Output 'Publication, no-overwrite refusal before publishing and partial replacement recovery passed.'
} finally {
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($testDir)) -eq $tempRoot.TrimEnd('\','/') -and (Test-Path -LiteralPath $testDir)) {
        Remove-Item -LiteralPath $testDir -Recurse -Force
    }
}
