[CmdletBinding()]
param(
    [string]$SevenZipPath,
    [ValidateSet('x64', 'arm64')][string[]]$Architectures = @('x64', 'arm64')
)
# Provisions the untracked native assets required by scripts/Build-Release.ps1.
# Download metadata is pinned in scripts/native-assets.json; both the archive and the extracted file are SHA-256 verified.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$assets = Join-Path $root 'src/Desktop/BiliFluent.App/Assets'
$native = Get-Content (Join-Path $root 'scripts/native-assets.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$work = Join-Path $(if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }) ('bilifluent-native-' + [guid]::NewGuid().ToString('N'))

function Get-Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

try {
foreach ($pin in $native.downloads) {
    if ($pin.targetPath.Split('/')[1] -notin $Architectures) { continue }
    $url = "https://github.com/$($pin.repository)/releases/download/$($pin.releaseTag)/$($pin.archiveName)"
    $destination = Join-Path $assets $pin.targetPath
    if ((Test-Path -LiteralPath $destination) -and (Get-Sha $destination) -ceq $pin.FileSha256) {
        Write-Host "Already provisioned: $($pin.targetPath)"
        continue
    }
    if (-not $SevenZipPath) {
        $cmd = Get-Command 7z -ErrorAction SilentlyContinue
        if ($cmd) { $SevenZipPath = $cmd.Source } else { $SevenZipPath = Join-Path $env:ProgramFiles '7-Zip/7z.exe' }
    }
    if (-not (Test-Path -LiteralPath $SevenZipPath)) { throw "7-Zip not found: $SevenZipPath" }
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    $archive = Join-Path $work $pin.archiveName
    Write-Host "Downloading $url"
    for ($attempt = 1; ; $attempt++) {
        try { Invoke-WebRequest -Uri $url -OutFile $archive -UseBasicParsing -MaximumRedirection 10; break }
        catch { if ($attempt -ge 6) { throw }; Write-Warning "Download failed (attempt $attempt): $($_.Exception.Message)"; Start-Sleep -Seconds (15 * $attempt) }
    }
    $actual = Get-Sha $archive
    if ($actual -cne $pin.ArchiveSha256) { throw "Archive SHA-256 mismatch for $url`: expected $($pin.ArchiveSha256), got $actual" }

    $extract = Join-Path $work ([IO.Path]::GetFileNameWithoutExtension($archive))
    & $SevenZipPath x $archive ("-o" + $extract) -y -bso0 -bsp0
    if ($LASTEXITCODE) { throw "7-Zip failed to extract $archive ($LASTEXITCODE)" }
    $found = @(Get-ChildItem -LiteralPath $extract -Recurse -File -Filter $pin.fileName)
    if ($found.Count -ne 1) { throw "Expected exactly one $($pin.fileName) in $archive, found $($found.Count)" }
    $actual = Get-Sha $found[0].FullName
    if ($actual -cne $pin.FileSha256) { throw "Extracted $($pin.fileName) SHA-256 mismatch: expected $($pin.FileSha256), got $actual" }

    New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null
    Copy-Item -LiteralPath $found[0].FullName -Destination $destination -Force
    Write-Host "Provisioned $($pin.targetPath) ($actual)"
}

# Same check Build-Release.ps1 performs, so failures surface here with a clear message.
foreach ($file in $native.files.PSObject.Properties) {
    if ($file.Name.Split('/')[1] -notin $Architectures) { continue }
    if (-not (Test-Path (Join-Path $assets $file.Name))) { throw "Native asset still missing: $($file.Name)" }
}
} finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
Write-Host 'Native assets ready.'
