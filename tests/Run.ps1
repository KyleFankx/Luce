param([string[]]$RawSamples)
$ErrorActionPreference = 'Stop'
if ($RawSamples) { $RawSamples = (Resolve-Path -LiteralPath $RawSamples).Path }
Push-Location -LiteralPath (Split-Path $PSScriptRoot)
try {
    & .\windows\Build.ps1 -Out .build\Regression.exe -Harness tests\Regression.cs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & .\.build\Regression.exe
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & .\windows\Build.ps1 -Out .build\ImagingChecks.exe -Harness tests\ImagingChecks.cs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & .\.build\ImagingChecks.exe
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & .\windows\Build.ps1 -Out .build\UpdateChecks.exe -Harness tests\UpdateChecks.cs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & .\.build\UpdateChecks.exe
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if ($RawSamples) {
        & .\windows\Build.ps1 -Out .build\RawChecks.exe -Harness tests\RawChecks.cs
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        & .\.build\RawChecks.exe @RawSamples
    }
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
