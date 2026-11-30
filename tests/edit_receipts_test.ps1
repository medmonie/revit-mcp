# Run with PowerShell 7. Use the production receipt store and JSON writer with minimal Revit type stubs.
$ErrorActionPreference = 'Stop'
$sources = @('..\plugin\Core\Json.cs', '..\plugin\Bridge\EditReceipts.cs') | ForEach-Object {
    (Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot $_)).Replace('namespace RevitMcpBridge;', 'namespace RevitMcpBridge {') + '}'
}
$imports = @'
global using System;
global using System.Text;
global using System.Linq;
global using System.Globalization;
global using System.Collections.Generic;
global using Obj = System.Collections.Generic.Dictionary<string, object>;
global using static RevitMcpBridge.Args;
'@
$checks = @'
namespace RevitMcpBridge {
    internal class ElementId { public long Value => 1; }
    internal class Rc {}
    internal static class Args {
        internal static string NeedStr(Obj p,string key) => (string)p[key];
        internal static string ErrorText(Exception ex) => ex.Message;
    }
    public static class ReceiptCheck {
        public static void Run() {
            int runs = 0;
            object Work(Action started) { started(); runs++; return new Obj { ["applied"] = true }; }
            var a = new Obj { ["operation_id"]="first", ["params"]=new Obj { ["a"]=1d, ["b"]=2d } };
            var b = new Obj { ["params"]=new Obj { ["b"]=2d, ["a"]=1d }, ["operation_id"]="first" };
            EditReceipts.Run("edit", a, Work);
            EditReceipts.Run("edit", b, Work);
            try { EditReceipts.Run("checkout", b, Work); throw new Exception("method mismatch accepted"); }
            catch (ArgumentException) {}
            for (int i = 1; i < 65536; i++) EditReceipts.Run("edit", new Obj { ["operation_id"]=i.ToString() }, Work);
            try { EditReceipts.Run("edit", new Obj { ["operation_id"]="extra" }, Work); throw new Exception("capacity ignored"); }
            catch (InvalidOperationException) {}
            var replay = (Obj)EditReceipts.Run("edit", b, Work);
            if (runs != 65536 || (string)replay["state"] != "result_expired") throw new Exception("old edit replayed");
        }
    }
}
'@
# Put file-level imports inside each namespace before combining the two compilation units.
$units = foreach ($source in $sources) {
    $parts = $source -split 'namespace RevitMcpBridge \{', 2
    'namespace RevitMcpBridge {' + [Environment]::NewLine + $parts[0] + $parts[1]
}
Add-Type -TypeDefinition (($imports, $units[0], $units[1], $checks) -join [Environment]::NewLine)
[RevitMcpBridge.ReceiptCheck]::Run()
Write-Output 'Equivalent parameters, different methods, capacity and expired-result replay passed.'
