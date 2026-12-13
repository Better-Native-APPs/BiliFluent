[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Version,
    [Parameter(Mandatory)] [string]$OutputPath,
    [string]$Tag,
    [string]$Repository = 'Better-Native-APPs/BiliFluent',
    [string]$Name = 'BiliFluent',
    [string]$Publisher = 'CN=BiliFluent',
    [int]$HoursBetweenUpdateChecks = 4
)
# Generates a Windows MSIX App Installer manifest (2021 schema) pointing to GitHub Releases.
# Used both for embedding Update.appinstaller inside the MSIX (uap13:AutoUpdate on Windows 11)
# and for publishing Update.appinstaller alongside the signed MSIX on GitHub Releases.
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot '../local-release/ReleaseMetadata.psm1') -Force

if ($Version -cnotmatch '^\d+\.\d+\.\d+\.\d+$') {
    throw "Invalid package version: $Version"
}

$parts = $Version.Split('.')
$isPrerelease = ([int]$parts[3]) -gt 0
if (-not $Tag) {
    $Tag = if ($isPrerelease) { "v$Version-pre" } else { "v$Version" }
}

$repo = $Repository.Trim().Trim('/')
$msixName = "${Name}_${Version}.msixbundle"
$appInstallerUri = "https://github.com/$repo/releases/latest/download/Update.appinstaller"
$packageUri = "https://github.com/$repo/releases/download/$Tag/$msixName"

$template = Get-ReleaseArtifactsTemplate $Version
$depLines = New-Object System.Collections.Generic.List[string]
foreach ($dep in @($template.dependencies)) {
    $depFile = [IO.Path]::GetFileName([string]$dep.relativePath)
    $depUri = "https://github.com/$repo/releases/download/$Tag/$depFile"
    $depName = [Security.SecurityElement]::Escape([string]$dep.name)
    $depPub = [Security.SecurityElement]::Escape([string]$dep.publisher)
    $depVer = [Security.SecurityElement]::Escape([string]$dep.version)
    $depArch = [Security.SecurityElement]::Escape([string]$dep.architecture)
    $depUriEsc = [Security.SecurityElement]::Escape($depUri)
    $depLines.Add(@"
    <Package
        Name="$depName"
        Publisher="$depPub"
        Version="$depVer"
        ProcessorArchitecture="$depArch"
        Uri="$depUriEsc" />
"@)
}

$dependenciesBlock = if ($depLines.Count -gt 0) {
    "  <Dependencies>`n" + ($depLines -join "`n") + "`n  </Dependencies>`n"
} else {
    ''
}

$xml = @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller
    xmlns="http://schemas.microsoft.com/appx/appinstaller/2021"
    Version="$Version"
    Uri="$appInstallerUri">
  <MainBundle
      Name="$Name"
      Publisher="$Publisher"
      Version="$Version"
      Uri="$packageUri" />
$dependenciesBlock  <UpdateSettings>
    <OnLaunch
        HoursBetweenUpdateChecks="$HoursBetweenUpdateChecks"
        ShowPrompt="false" />
    <AutomaticBackgroundTask />
  </UpdateSettings>
</AppInstaller>
"@

$parent = Split-Path -Path $OutputPath -Parent
if ($parent) {
    [void][IO.Directory]::CreateDirectory($parent)
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText($OutputPath, $xml.Replace("`r`n", "`n").Replace("`n", "`r`n") + "`r`n", $utf8NoBom)
Write-Host "Generated AppInstaller manifest: $([IO.Path]::GetFileName($OutputPath)) (version=$Version, tag=$Tag, uri=$appInstallerUri)"
