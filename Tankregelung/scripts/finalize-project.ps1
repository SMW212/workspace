<#
    Compiles the generated project and writes a fresh .zap21 archive without
    regenerating it. Run this after disabling "Encrypted transfer" in the
    Unified runtime settings, which Openness V21 cannot do.

    Works either against a project that is currently open in TIA Portal or,
    if none is open, against the saved project on disk.
#>
param(
    [switch]$ForceHmi
)

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$generator = Join-Path $projectRoot `
    "generator\bin\Release\net48\TankregelungGenerator.exe"

if (-not (Test-Path $generator)) {
    & (Join-Path $PSScriptRoot "build-generator.ps1")
    if ($LASTEXITCODE -ne 0) {
        throw "Generator build failed."
    }
}

$projectFile = Join-Path $projectRoot `
    "output\TiaProject\Tankregelung\Tankregelung.ap21"

$arguments = @("--root", $projectRoot, "--attach-compile")
if (Test-Path $projectFile) {
    $arguments += @("--open", $projectFile)
}
if ($ForceHmi) {
    $arguments += "--force-hmi"
}

& $generator @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Finalization failed with exit code $LASTEXITCODE. See output\attach-compile.log."
}

Write-Host ""
Write-Host "Check output\attach-compile.log. RESULT HMI errors=0 means the" `
    "archive output\Tankregelung.zap21 is clean."
