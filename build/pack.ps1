#Requires -Version 7
<#
.SYNOPSIS
  Builds and packs the XmlNext.Text.Xml packages into artifacts/packages.

.EXAMPLE
  ./build/pack.ps1                         # 0.1.0-preview
  ./build/pack.ps1 -VersionSuffix ci.42    # 0.1.0-ci.42
  ./build/pack.ps1 -Version 0.2.0          # a release
#>
param(
    [string] $Configuration = 'Release',
    [string] $Version,
    [string] $VersionSuffix,
    [string] $Output = (Join-Path $PSScriptRoot '..' 'artifacts' 'packages')
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$Output = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null

# PackageOutputPath rather than -o: -o with a solution also redirects every project's build output.
$arguments = @('pack', (Join-Path $root 'XmlNext.Text.Xml.slnx'), '-c', $Configuration, "-p:PackageOutputPath=$Output")
if ($Version) { $arguments += "-p:Version=$Version" }
elseif ($VersionSuffix) { $arguments += "-p:VersionSuffix=$VersionSuffix" }

& dotnet @arguments
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Get-ChildItem $Output -Filter '*.nupkg' | Sort-Object Name | ForEach-Object { Write-Host "  $($_.Name)" }
