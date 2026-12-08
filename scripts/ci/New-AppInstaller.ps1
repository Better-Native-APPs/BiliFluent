[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Version,
    [Parameter(Mandatory)] [string]$OutputPath,
    [string]$Tag,
    [string]$Repository = 'Better-Native-APPs/BiliFluent',
    [string]$Name = 'BiliFluent',
    [string]$Publisher = 'CN=BiliFluent',
    [string]$Architecture = 'x64',
    [int]$HoursBetweenUpdateChecks = 4
)
# Generates a Windows MSIX App Installer manifest (2021 schema) pointing to GitHub Releases.
# Used both for embedding Update.appinstaller inside the MSIX (uap13:AutoUpdate on Windows 11)
# and for publishing Update.appinstaller alongside the signed MSIX on GitHub Releases.
$ErrorActionPreference = 'Stop'

if ($Version -cnotmatch '^\d+\.\d+\.\d+\.\d+$') {
    throw "Invalid package version: $Version"
}

$parts = $Version.Split('.')
$isPrerelease = ([int]$parts[3]) -gt 0
if (-not $Tag) {
    $Tag = if ($isPrerelease) { "v$Version-pre" } else { "v$Version" }
}

$repo = $Repository.Trim().Trim('/')
$msixName = "${Name}_${Version}_${Architecture}.msix"
$appInstallerUri = "https://github.com/$repo/releases/latest/download/Update.appinstaller"
$packageUri = "https://github.com/$repo/releases/download/$Tag/$msixName"

$xml = @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller
    xmlns="http://schemas.microsoft.com/appx/appinstaller/2021"
    Version="$Version"
    Uri="$appInstallerUri">
  <MainPackage
      Name="$Name"
      Publisher="$Publisher"
      Version="$Version"
      ProcessorArchitecture="$Architecture"
      Uri="$packageUri" />
  <UpdateSettings>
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
Write-Host "Generated AppInstaller manifest: $OutputPath (version=$Version, tag=$Tag, uri=$appInstallerUri)"
