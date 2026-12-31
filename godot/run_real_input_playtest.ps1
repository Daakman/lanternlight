# Real-input Game2D playtest runner for Windows PowerShell.
# Fast headless mode is the default. Pass -Visual to open a window and capture PNGs.
param(
    [switch]$Visual,
    [switch]$Deep,
    [switch]$BothResolutions,
    [string]$Mode = "all",
    [int]$Seed = 42,
    [int]$Width = 1280,
    [int]$Height = 720,
    [int]$FuzzSeeds = 2,
    [int]$FuzzSteps = 36,
    [string]$ArtifactDir = "",
    [string]$ScreenshotDir = "",
    [string]$Report = ""
)

$ErrorActionPreference = "Stop"

# VESPER_ names win; the pre-rename prefix is a fallback when a VESPER_
# name is unset or empty, so existing settings keep working. Explicit
# parameters always override both.
function Get-EnvOrLegacy {
    param([string]$Suffix)
    $newValue = [System.Environment]::GetEnvironmentVariable("VESPER_$Suffix")
    if ($newValue) { return $newValue }
    $legacyValue = [System.Environment]::GetEnvironmentVariable("LANTERNFALL_$Suffix")
    if ($legacyValue) { return $legacyValue }
    return ""
}
function Get-EnvIntOrLegacy {
    param([string]$Suffix, [int]$Default)
    $value = Get-EnvOrLegacy $Suffix
    if ($value) { return [int]$value }
    return $Default
}
if (-not $PSBoundParameters.ContainsKey("Width")) { $Width = Get-EnvIntOrLegacy "PLAYTEST_WIDTH" $Width }
if (-not $PSBoundParameters.ContainsKey("Height")) { $Height = Get-EnvIntOrLegacy "PLAYTEST_HEIGHT" $Height }
if (-not $PSBoundParameters.ContainsKey("FuzzSeeds")) { $FuzzSeeds = Get-EnvIntOrLegacy "FUZZ_SEEDS" $FuzzSeeds }
if (-not $PSBoundParameters.ContainsKey("FuzzSteps")) { $FuzzSteps = Get-EnvIntOrLegacy "FUZZ_STEPS" $FuzzSteps }
if (-not $PSBoundParameters.ContainsKey("ArtifactDir")) { $ArtifactDir = Get-EnvOrLegacy "ARTIFACT_DIR" }
if (-not $PSBoundParameters.ContainsKey("ScreenshotDir")) { $ScreenshotDir = Get-EnvOrLegacy "SCREENSHOT_DIR" }
if (-not $PSBoundParameters.ContainsKey("Report")) { $Report = Get-EnvOrLegacy "REPORT" }
if ($args -contains "--visual" -or $args -contains "-Visual") { $Visual = $true }
if ($args -contains "--deep" -or $args -contains "-Deep") { $Deep = $true }
if ($args -contains "--both-resolutions" -or $args -contains "-BothResolutions") { $BothResolutions = $true }
for ($i = 0; $i -lt $args.Count; $i++) {
    $arg = [string]$args[$i]
    if ($arg -eq "--artifact-dir" -and $i + 1 -lt $args.Count) { $ArtifactDir = [string]$args[$i + 1] }
    elseif ($arg.StartsWith("--artifact-dir=")) { $ArtifactDir = $arg.Substring("--artifact-dir=".Length) }
    elseif ($arg -eq "--screenshot-dir" -and $i + 1 -lt $args.Count) { $ScreenshotDir = [string]$args[$i + 1] }
    elseif ($arg.StartsWith("--screenshot-dir=")) { $ScreenshotDir = $arg.Substring("--screenshot-dir=".Length) }
    elseif ($arg -eq "--report" -and $i + 1 -lt $args.Count) { $Report = [string]$args[$i + 1] }
    elseif ($arg.StartsWith("--report=")) { $Report = $arg.Substring("--report=".Length) }
    elseif ($arg -eq "--mode" -and $i + 1 -lt $args.Count) { $Mode = [string]$args[$i + 1] }
    elseif ($arg.StartsWith("--mode=")) { $Mode = $arg.Substring("--mode=".Length) }
}
$Root = Split-Path -Parent $PSScriptRoot
if (-not $Root) { $Root = (Resolve-Path "$PSScriptRoot\..").Path }
$Proj = Join-Path $Root "godot"
if (-not $ArtifactDir) { $ArtifactDir = Join-Path $Root "playtest-artifacts" }
if (-not $ScreenshotDir) { $ScreenshotDir = Join-Path $ArtifactDir "screenshots" }
if (-not $Report) { $Report = Join-Path $ArtifactDir "report.json" }
if ($Mode -notin @("walk", "fuzz", "all")) { throw "Invalid -Mode '$Mode'; expected walk, fuzz, or all." }
if ($Mode -eq "fuzz" -and $FuzzSeeds -le 0) { throw "-FuzzSeeds must be at least 1 in fuzz mode." }

function Find-Godot {
    if ($env:GODOT_EXE -and (Test-Path $env:GODOT_EXE)) { return $env:GODOT_EXE }
    $roots = @()
    if ($env:USERPROFILE) { $roots += (Join-Path $env:USERPROFILE "Godot") }
    if ($env:ProgramFiles) { $roots += (Join-Path $env:ProgramFiles "Godot") }
    foreach ($root in $roots) {
        if (-not (Test-Path $root)) { continue }
        $match = Get-ChildItem -Path $root -Recurse -Filter "Godot*_mono_win64_console.exe" -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($match) { return $match.FullName }
        $match = Get-ChildItem -Path $root -Recurse -Filter "Godot*_console.exe" -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($match) { return $match.FullName }
    }
    throw "Could not find a Godot Mono executable. Set GODOT_EXE."
}

$Godot = Find-Godot
New-Item -ItemType Directory -Force -Path $ArtifactDir, $ScreenshotDir, (Split-Path -Parent $Report) | Out-Null
if (Test-Path $Report) { Remove-Item -Force $Report }
if (Test-Path $ScreenshotDir) { Get-ChildItem -Path $ScreenshotDir -Filter *.png -File | Remove-Item -Force }

dotnet build (Join-Path $Proj "VesperInquest.csproj") -warnaserror -v minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$godotArgs = @(
    "--path", $Proj,
    "res://Game2DRealInputSuite.tscn",
    "--",
    "--mode=$Mode",
    "--seed=$Seed",
    "--width=$Width",
    "--height=$Height",
    "--fuzz-seeds=$FuzzSeeds",
    "--fuzz-steps=$FuzzSteps",
    "--screenshot-dir=$ScreenshotDir",
    "--report=$Report",
    "--artifact-dir=$ArtifactDir"
)
if ($BothResolutions) { $godotArgs += "--both-resolutions" }
if ($Deep) { $godotArgs += "--deep" }
if (-not $Visual) { $godotArgs = @("--headless") + $godotArgs }
elseif ($Visual) { $godotArgs = @("--audio-driver", "Dummy", "--rendering-driver", "opengl3") + $godotArgs }

$log = Join-Path $ArtifactDir "godot-real-input.log"
& $Godot @godotArgs 2>&1 | Tee-Object -FilePath $log
$status = $LASTEXITCODE
$errorCount = @(Select-String -Path $log -Pattern "ERROR:|SCRIPT ERROR|Unhandled exception|Failed to load script|ERR_CANT_OPEN" -ErrorAction SilentlyContinue).Count

if (-not (Test-Path $Report)) {
    @{ status = "fail"; errors = @{ godot = $errorCount; messages = @("report.json missing") } } |
        ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8 $Report
    exit 1
}

$reportObj = Get-Content -Raw -Encoding utf8 $Report | ConvertFrom-Json
if (-not $reportObj.errors) { $reportObj | Add-Member -NotePropertyName errors -NotePropertyValue (@{}) }
$reportObj.errors.godot = $errorCount
if ($errorCount -gt 0 -or $status -ne 0) { $reportObj.status = "fail" }
$reportObj | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 $Report
Write-Host "Updated $Report (godot errors: $errorCount, exit: $status)"
if ($reportObj.status -ne "pass" -or $status -ne 0 -or $errorCount -gt 0) { exit 1 }
exit 0
