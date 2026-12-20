param(
    [switch]$Overwrite,
    [switch]$WithoutUi,
    [string]$HmiTypeIdentifier = ""
)

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

# A regenerated project always reports the encrypted-transfer errors again, so
# keep the previous archive. It may already carry the manual fix.
$archive = Join-Path $projectRoot "output\Tankregelung.zap21"
if (Test-Path $archive) {
    $backup = Join-Path $projectRoot ("output\Tankregelung_{0}.zap21" -f `
        (Get-Date -Format "yyyyMMdd_HHmmss"))
    Copy-Item $archive $backup
    Write-Host "Existing archive backed up to $backup"
}

& (Join-Path $PSScriptRoot "build-scl.ps1")
if (-not $?) {
    throw "SCL build failed."
}

& (Join-Path $PSScriptRoot "build-generator.ps1")
if (-not $? -or ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0)) {
    throw "Generator build failed."
}

$generator = Join-Path $projectRoot `
    "generator\bin\Release\net48\TankregelungGenerator.exe"
$arguments = @("--root", $projectRoot)
if ($Overwrite) { $arguments += "--overwrite" }
if ($WithoutUi) { $arguments += "--without-ui" }
if ($HmiTypeIdentifier) {
    $arguments += @("--hmi-type", $HmiTypeIdentifier)
}

& $generator @arguments
if ($LASTEXITCODE -ne 0) {
    throw "TIA project generation failed with exit code $LASTEXITCODE. See output\generation.log."
}

Write-Host ""
Write-Host "One manual step remains before the archive compiles cleanly:" `
    -ForegroundColor Yellow
Write-Host "  1. Open output\TiaProject\Tankregelung\Tankregelung.ap21."
Write-Host "  2. HMI_Unified_PC > Runtime settings > General > Encrypted transfer."
Write-Host "     Disable encrypted transfer."
Write-Host "  3. Run: .\scripts\finalize-project.ps1"
Write-Host ""
Write-Host "Encrypted transfer is enabled by default and demands a runtime" `
    "password that Openness V21 cannot set. See docs\ASSUMPTIONS.md."
