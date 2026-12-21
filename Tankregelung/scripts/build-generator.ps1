param(
    [string]$Configuration = "Release",
    [string]$TiaApiPath =
        "C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
)

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$projectFile = Join-Path $projectRoot "generator\TankregelungGenerator.csproj"

if (-not (Test-Path (Join-Path $TiaApiPath "Siemens.Engineering.Base.dll"))) {
    throw "TIA Portal V21 Openness API not found at: $TiaApiPath"
}

dotnet restore $projectFile `
    --source "https://api.nuget.org/v3/index.json" `
    --property:TiaApiPath="$TiaApiPath"

if ($LASTEXITCODE -ne 0) {
    throw "Generator restore failed with exit code $LASTEXITCODE."
}

dotnet build $projectFile `
    --configuration $Configuration `
    --no-restore `
    --property:TiaApiPath="$TiaApiPath"

if ($LASTEXITCODE -ne 0) {
    throw "Generator build failed with exit code $LASTEXITCODE."
}
