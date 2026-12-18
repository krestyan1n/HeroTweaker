param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$appPath = Join-Path $ProjectRoot 'frontend\src\App.jsx'
$shellPath = Join-Path $ProjectRoot 'WebShellWindow.xaml.cs'
if (-not (Test-Path -LiteralPath $appPath -PathType Leaf)) { throw "App.jsx not found: $appPath" }
if (-not (Test-Path -LiteralPath $shellPath -PathType Leaf)) { throw "WebShellWindow.xaml.cs not found: $shellPath" }

$app = Get-Content -LiteralPath $appPath -Raw -Encoding UTF8
$shell = Get-Content -LiteralPath $shellPath -Raw -Encoding UTF8

function Get-Slice([string]$Text, [string]$StartMarker, [string]$EndMarker) {
    $start = $Text.IndexOf($StartMarker, [StringComparison]::Ordinal)
    if ($start -lt 0) { throw "Start marker not found: $StartMarker" }
    $end = $Text.IndexOf($EndMarker, $start + $StartMarker.Length, [StringComparison]::Ordinal)
    if ($end -lt 0) { throw "End marker not found: $EndMarker" }
    return $Text.Substring($start, $end - $start)
}

function Get-CaseValues([string]$Text) {
    return @([regex]::Matches($Text, 'case\s+"([^"]+)"\s*:') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
}

function Get-FrontendCommands([string]$Text, [string]$Surface) {
    $values = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $pattern = "send\('" + [regex]::Escape($Surface) + "',\s*\{([^}]*)\}\)"
    foreach ($call in [regex]::Matches($Text, $pattern, [Text.RegularExpressions.RegexOptions]::Singleline)) {
        $command = [regex]::Match($call.Groups[1].Value, 'command:\s*([^,}]+)')
        if (-not $command.Success) { continue }
        foreach ($literal in [regex]::Matches($command.Groups[1].Value, "'([^']+)'")) {
            [void]$values.Add($literal.Groups[1].Value)
        }
    }
    return @($values | Sort-Object)
}

function Compare-Commands([string]$Name, [string[]]$Frontend, [string[]]$Backend) {
    $missing = @($Frontend | Where-Object { $_ -notin $Backend })
    if ($missing.Count -gt 0) {
        Write-Host "FAIL ${Name}: missing backend handlers -> $($missing -join ', ')" -ForegroundColor Red
        return $false
    }
    Write-Host "OK   ${Name}: $($Frontend.Count) commands"
    return $true
}

$ok = $true
$messageSlice = Get-Slice $shell 'private async void OnWebMessageReceived' 'private void QueueUpdateStatePatch'
$backendTypes = Get-CaseValues $messageSlice
$frontendTypes = @([regex]::Matches($app, "send\('([^']+)'") | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
$missingTypes = @($frontendTypes | Where-Object { $_ -notin $backendTypes })
if ($missingTypes.Count -gt 0) {
    Write-Host "FAIL message types: missing handlers -> $($missingTypes -join ', ')" -ForegroundColor Red
    $ok = $false
} else {
    Write-Host "OK   message types: $($frontendTypes.Count) types"
}

$actionSlice = Get-Slice $shell 'private void RunAction(string command)' 'private async Task RunAnalyzeSystemAsync'
$ok = (Compare-Commands 'action' (Get-FrontendCommands $app 'action') (Get-CaseValues $actionSlice)) -and $ok

$moduleSlice = Get-Slice $shell 'private void RunModuleAction(string command, string id)' 'private void ToggleTweakExpansion(string id)'
$ok = (Compare-Commands 'moduleAction' (Get-FrontendCommands $app 'moduleAction') (Get-CaseValues $moduleSlice)) -and $ok

$networkSlice = Get-Slice $shell 'private void RunNetworkAction(string command)' 'private async Task RunBenchmarkOverheadTestAsync'
$ok = (Compare-Commands 'networkAction' (Get-FrontendCommands $app 'networkAction') (Get-CaseValues $networkSlice)) -and $ok

$tweakSlice = Get-Slice $shell 'private void RunTweakAction(string command)' 'private void SelectAdapter(string id)'
$ok = (Compare-Commands 'tweakAction' (Get-FrontendCommands $app 'tweakAction') (Get-CaseValues $tweakSlice)) -and $ok

$gpuSlice = Get-Slice $shell 'private void RunGpuAction(string command)' 'private async Task RunGpuToggleAsync('
$gpuBackend = @()
$gpuBackend += Get-CaseValues $gpuSlice
$gpuBackend += @([regex]::Matches($gpuSlice, 'command\s*==\s*"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
$gpuBackend = @($gpuBackend | Sort-Object -Unique)
$ok = (Compare-Commands 'gpuAction' (Get-FrontendCommands $app 'gpuAction') $gpuBackend) -and $ok

if (-not $ok) { exit 1 }
Write-Host 'MODULE_CONTRACTS_OK'
