[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string] $Version
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$manifestPath = Join-Path $repoRoot 'src\GroupsOnTaskbar.App\Package.appxmanifest'
$packagePath = Join-Path $repoRoot "artifacts\package\TaskbarGroups_${Version}.0_x64.msix"
$certificatePath = Join-Path $repoRoot 'artifacts\package\TaskbarGroupsDevelopment.cer'
$releaseRoot = Join-Path $repoRoot 'artifacts\release'
$checksumPath = Join-Path $releaseRoot 'SHA256SUMS.txt'

[xml] $manifest = Get-Content -LiteralPath $manifestPath -Raw
$manifestVersion = $manifest.Package.Identity.Version
if ($manifestVersion -ne "${Version}.0") {
    throw "Package.appxmanifest version '$manifestVersion' does not match release version '$Version'."
}

& (Join-Path $PSScriptRoot 'New-DevelopmentPackage.ps1')
if ($LASTEXITCODE -ne 0) {
    throw "The development package script failed with exit code $LASTEXITCODE."
}

foreach ($requiredPath in @($packagePath, $certificatePath)) {
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Required release artifact was not produced: $requiredPath"
    }
}

New-Item -ItemType Directory -Path $releaseRoot -Force | Out-Null

$checksumLines = foreach ($artifactPath in @($packagePath, $certificatePath)) {
    $hash = (Get-FileHash -LiteralPath $artifactPath -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path $artifactPath -Leaf)"
}

$checksumLines | Set-Content -LiteralPath $checksumPath -Encoding utf8

Write-Output $packagePath
Write-Output $certificatePath
Write-Output $checksumPath
