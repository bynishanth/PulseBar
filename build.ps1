param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$projectPath = Join-Path $PSScriptRoot "GlassPulse\GlassPulse.csproj"
$publishDir = Join-Path $PSScriptRoot "publish"

Write-Host "Restoring and publishing GlassPulse ($Configuration, win-x64, single-file)..." -ForegroundColor Cyan

$publishArgs = @(
    "publish", $projectPath,
    "-c", $Configuration,
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true",
    "-o", $publishDir
)

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$exePath = Join-Path $publishDir "GlassPulse.exe"
if (Test-Path $exePath) {
    $sizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
    Write-Host "Published single-file executable: $exePath ($sizeMb MB)" -ForegroundColor Green
}
