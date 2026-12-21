param(
    [switch]$Overwrite,
    [switch]$WithoutUi,
    [string]$HmiTypeIdentifier = ""
)

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

& (Join-Path $PSScriptRoot "build-scl.ps1")
if ($LASTEXITCODE -ne 0) {
    throw "SCL build failed."
}

& (Join-Path $PSScriptRoot "build-generator.ps1")
if ($LASTEXITCODE -ne 0) {
    throw "Generator build failed."
}

$generator = Join-Path $projectRoot `
    "generator\bin\Release\net48\ModelV15Generator.exe"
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
