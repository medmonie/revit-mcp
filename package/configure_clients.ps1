# Adds (or removes) the "revit" MCP server in the local MCP clients' configuration files.
#   configure_clients.ps1 -Exe <path to revit-mcp-server.exe>     add / update
#   configure_clients.ps1 -Remove                                 remove
# Claude Desktop: claude_desktop_config.json (normal, Microsoft Store, and 6.x installs). Other servers (civil3d ...)
# and settings are kept. Codex / ChatGPT desktop: %CODEX_HOME%\config.toml or ~/.codex/config.toml.
# Gemini CLI: %GEMINI_CLI_HOME%\.gemini\settings.json or ~/.gemini/settings.json ("timeout", milliseconds).
# Google Antigravity: ~/.gemini/config/mcp_config.json and ~/.gemini/antigravity/mcp_config.json ("timeoutSeconds").
# Each file is backed up first and written as UTF-8 without BOM.
# install.bat and uninstall.bat use the server exe for this (server\client_config.py, which is the tested one);
# uninstall.bat falls back to this script with -Remove only when no exe is left.
param(
    [string]$Exe,
    [switch]$Remove
)
$ErrorActionPreference = 'Stop'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$done = @()

function Backup($path) {
    if (Test-Path -LiteralPath $path) {
        $suffix = [Guid]::NewGuid().ToString('N').Substring(0, 6)
        Copy-Item -LiteralPath $path -Destination "$path.bak-$stamp-$suffix" -Force
    }
}

function Update-JsonClient($file, $label, [string]$timeoutKey, [int]$timeoutValue, [bool]$defaultSplit) {
    try {
        $config = $null
        if (Test-Path -LiteralPath $file) {
            $text = [IO.File]::ReadAllText($file)
            if ($text.Trim()) { $config = $text | ConvertFrom-Json }
        }
        if (-not $config) {
            if ($Remove) { return }
            $config = New-Object PSObject
        }
        if (-not ($config.PSObject.Properties.Name -contains 'mcpServers')) {
            if ($Remove) { return }
            $config | Add-Member -NotePropertyName 'mcpServers' -NotePropertyValue (New-Object PSObject)
        }
        $servers = $config.mcpServers
        if ($Remove) {
            if (-not ($servers.PSObject.Properties.Name -contains 'revit')) { return }
            Backup $file
            $servers.PSObject.Properties.Remove('revit')
        } else {
            Backup $file
            $entry = New-Object PSObject
            if ($servers.PSObject.Properties.Name -contains 'revit' -and $servers.revit) {
                foreach ($prop in $servers.revit.PSObject.Properties) {
                    if ($prop.Name -ne 'args' -and $prop.Name -ne 'command') {
                        $entry | Add-Member -NotePropertyName $prop.Name -NotePropertyValue $prop.Value -Force
                    }
                }
            }
            $entry | Add-Member -NotePropertyName 'command' -NotePropertyValue $Exe -Force
            if ($timeoutKey) {
                # keep a longer value the user set (for timeoutSeconds also a negative one: no limit)
                $cur = if ($entry.PSObject.Properties.Name -contains $timeoutKey) { $entry.$timeoutKey } else { $null }
                $isNumber = ($cur -is [int] -or $cur -is [long] -or $cur -is [double])
                $longer = $isNumber -and ($cur -ge $timeoutValue -or ($timeoutKey -eq 'timeoutSeconds' -and $cur -lt 0))
                if (-not $longer) {
                    $entry | Add-Member -NotePropertyName $timeoutKey -NotePropertyValue $timeoutValue -Force
                }
            }
            if ($defaultSplit) {
                $envObj = if ($entry.PSObject.Properties.Name -contains 'env' -and $entry.env) { $entry.env } else { New-Object PSObject }
                if (-not ($envObj.PSObject.Properties.Name -contains 'REVIT_MCP_SPLIT')) {
                    $envObj | Add-Member -NotePropertyName 'REVIT_MCP_SPLIT' -NotePropertyValue '1' -Force
                }
                $entry | Add-Member -NotePropertyName 'env' -NotePropertyValue $envObj -Force
            }
            if ($servers.PSObject.Properties.Name -contains 'revit') { $servers.revit = $entry }
            else { $servers | Add-Member -NotePropertyName 'revit' -NotePropertyValue $entry }
        }
        $parent = Split-Path -Parent $file
        if ($parent -and -not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
        [IO.File]::WriteAllText($file, ($config | ConvertTo-Json -Depth 32) + "`n", $utf8)
        $script:done += "${label}: $file"
    } catch {
        Write-Warning "Could not update $file ($($_.Exception.Message)). Add the revit entry by hand (see INSTALL.txt)."
    }
}

# ---------------------------------------------------------------- Claude Desktop
$claudeFiles = @()
$roaming = Join-Path $env:APPDATA 'Claude'
if (Test-Path -LiteralPath $roaming) { $claudeFiles += (Join-Path $roaming 'claude_desktop_config.json') }
Get-ChildItem -Path (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'Claude_*' -ErrorAction SilentlyContinue | ForEach-Object {
    $store = Join-Path $_.FullName 'LocalCache\Roaming\Claude'
    if (Test-Path -LiteralPath $store) { $claudeFiles += (Join-Path $store 'claude_desktop_config.json') }
}
# Claude Desktop 6.x reads Claude-Data\claude_<profile>\claude_desktop_config.json.
Get-ChildItem -Path (Join-Path $env:LOCALAPPDATA 'Claude-Data') -Directory -Filter 'claude_*' -ErrorAction SilentlyContinue | ForEach-Object {
    $claudeFiles += (Join-Path $_.FullName 'claude_desktop_config.json')
}

foreach ($file in $claudeFiles) {
    Update-JsonClient $file 'Claude Desktop' '' 0 $false
}

# ---------------------------------------------------------------- Codex / ChatGPT desktop
$codexHome = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
$codex = Join-Path $codexHome 'config.toml'
if (Test-Path -LiteralPath $codex) {
    try {
        $lines = [IO.File]::ReadAllLines($codex)
        $kept = New-Object System.Collections.Generic.List[string]
        $inRevit = $false
        $hadRevit = $false
        foreach ($line in $lines) {
            $t = $line.Trim()
            if ($t.StartsWith('[')) {
                $inRevit = ($t -eq '[mcp_servers.revit]' -or $t.StartsWith('[mcp_servers.revit.'))
                if ($inRevit) { $hadRevit = $true }
            }
            if (-not $inRevit) { $kept.Add($line) }
        }
        if ($hadRevit -or -not $Remove) {
            Backup $codex
            while ($kept.Count -gt 0 -and -not $kept[$kept.Count - 1].Trim()) { $kept.RemoveAt($kept.Count - 1) }
            if (-not $Remove) {
                $kept.Add('')
                $kept.Add('[mcp_servers.revit]')
                $kept.Add('command = ' + ($Exe | ConvertTo-Json -Compress))
                $kept.Add('startup_timeout_sec = 30')
                $kept.Add('tool_timeout_sec = 3600')
                $kept.Add('')
                $kept.Add('[mcp_servers.revit.env]')
                $kept.Add('REVIT_MCP_SPLIT = "1"')
            }
            [IO.File]::WriteAllLines($codex, $kept.ToArray(), $utf8)
            $done += "Codex: $codex"
        }
    } catch {
        Write-Warning "Could not update $codex ($($_.Exception.Message))."
    }
}

# ---------------------------------------------------------------- Gemini CLI & Google Antigravity
$geminiHome = if ($env:GEMINI_CLI_HOME) { $env:GEMINI_CLI_HOME } else { $env:USERPROFILE }
$geminiDir = Join-Path $geminiHome '.gemini'
$geminiSettings = Join-Path $geminiDir 'settings.json'
$agDirs = @(
    (Join-Path $env:USERPROFILE '.gemini\config'),
    (Join-Path $env:USERPROFILE '.gemini\antigravity')
)
$onlyAg = ($geminiHome -eq $env:USERPROFILE) -and -not (Test-Path -LiteralPath $geminiSettings) -and -not $env:GEMINI_CLI_HOME -and ($agDirs | Where-Object { Test-Path -LiteralPath $_ }).Count -gt 0
if ((Test-Path -LiteralPath $geminiSettings) -or (-not $Remove -and ($env:GEMINI_CLI_HOME -or ((Test-Path -LiteralPath $geminiDir) -and -not $onlyAg)))) {
    Update-JsonClient $geminiSettings 'Gemini CLI' 'timeout' 3600000 $true
}
foreach ($agDir in $agDirs) {
    $agCfg = Join-Path $agDir 'mcp_config.json'
    if ((Test-Path -LiteralPath $agCfg) -or (-not $Remove -and (Test-Path -LiteralPath $agDir))) {
        Update-JsonClient $agCfg 'Antigravity' 'timeoutSeconds' 3600 $true
    }
}

if ($done.Count -eq 0) {
    if ($Remove) { Write-Output 'No MCP client configuration contained the revit server.' }
    else { Write-Output 'No Claude Desktop, Codex, Gemini CLI or Antigravity configuration was found on this PC. Add the revit entry by hand (see INSTALL.txt).' }
} else {
    foreach ($d in $done) { Write-Output ("  " + $(if ($Remove) { 'removed from ' } else { 'configured ' }) + $d) }
}
