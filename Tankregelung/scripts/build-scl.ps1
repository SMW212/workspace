param(
    [string]$OutputPath = (Join-Path $PSScriptRoot "..\output\Tankregelung.scl")
)

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$sourceRoot = Join-Path $projectRoot "plc"
$sources = @(
    "02_hmi_db.scl",
    "03_fb_tank_control.scl",
    "04_fb_tank_sim.scl",
    "05_hmi_bridge.scl",
    "06_instances_and_main.scl"
)

$outputDirectory = Split-Path $OutputPath -Parent
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null

$content = [System.Collections.Generic.List[string]]::new()
$content.Add("// Tankregelung - generated combined TIA Portal V21 source")
$content.Add("// Modify plc/*.scl and run scripts/build-scl.ps1.")
$content.Add("")

foreach ($source in $sources) {
    $path = Join-Path $sourceRoot $source
    if (-not (Test-Path $path)) {
        throw "Missing PLC source: $path"
    }

    $content.Add("// --- $source ---")
    $content.Add((Get-Content $path -Raw).TrimEnd())
    $content.Add("")
}

Set-Content -Path $OutputPath -Value ($content -join [Environment]::NewLine) -Encoding UTF8
Write-Host "Built $($sources.Count) PLC modules -> $OutputPath"
