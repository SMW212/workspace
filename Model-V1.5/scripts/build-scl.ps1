param(
    [string]$OutputPath = (Join-Path $PSScriptRoot "..\output\Model_V1_5.scl")
)

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$sourceRoot = Join-Path $projectRoot "plc"
$sources = @(
    "01_types.scl",
    "02_equipment.scl",
    "03_hmi_db.scl",
    "04_power_free.scl",
    "05_instances_and_main.scl"
)

$outputDirectory = Split-Path $OutputPath -Parent
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null

$content = [System.Collections.Generic.List[string]]::new()
$content.Add("// Model V1.5 - generated combined TIA Portal V21 source")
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
