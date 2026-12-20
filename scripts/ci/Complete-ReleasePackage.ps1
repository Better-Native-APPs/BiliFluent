[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Version,
    [Parameter(Mandatory)] [string]$CertificateThumbprint,
    [string]$CompileDirectory,
    [string]$OutputDirectory,
    [string]$SignToolPath,
    [string]$MakeAppxPath,
    [string[]]$TimestampServers,
    [switch]$AllowUntimestampedFallback,
    [switch]$SkipTimestamp
)
# Both fresh and reused builds pass through this same signing and final-identity verification path.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'CompileArtifact.ps1')
. (Join-Path $PSScriptRoot 'ReleaseBundle.ps1')
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (-not $CompileDirectory) { $CompileDirectory = Join-Path $root 'artifacts/compiled' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/release' }
$identity = Get-CiSourceIdentity -ManifestPath (Join-Path $root 'src/Desktop/BiliFluent.App/Package.appxmanifest') -Version $Version
$metadata = Assert-CiCompileArtifact -Directory $CompileDirectory -SourceSha $env:GITHUB_SHA -Repository $env:GITHUB_REPOSITORY -Identity $identity
$thumbprint = ($CertificateThumbprint -replace '\s', '').ToUpperInvariant()
$cert = Get-Item "Cert:/CurrentUser/My/$thumbprint"
if (-not $cert.HasPrivateKey -or $cert.Subject -cne $identity.Publisher -or (Get-Date) -lt $cert.NotBefore -or (Get-Date) -gt $cert.NotAfter) {
    throw 'Release signing certificate must have a private key, be currently valid, and match the manifest Publisher.'
}
if (-not $SignToolPath) {
    $command = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($command) { $SignToolPath = $command.Source }
    else {
        $sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
        $versions = @(Get-ChildItem -LiteralPath $sdk -Directory | Where-Object { $_.Name -match '^\d+(\.\d+){3}$' } | Sort-Object { [version]$_.Name } -Descending)
        foreach ($directory in $versions) {
            $candidate = Join-Path $directory.FullName 'x64/signtool.exe'
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { $SignToolPath = $candidate; break }
        }
    }
}
if (-not $SignToolPath -or -not (Test-Path -LiteralPath $SignToolPath -PathType Leaf)) { throw 'Windows SDK SignTool is required; pass -SignToolPath or install the x64 signing tools.' }
if (-not $MakeAppxPath) { $MakeAppxPath = Join-Path (Split-Path $SignToolPath -Parent) 'makeappx.exe' }
if (-not (Test-Path -LiteralPath $MakeAppxPath -PathType Leaf)) { throw 'Windows SDK MakeAppx is required; pass -MakeAppxPath.' }
[void][IO.Directory]::CreateDirectory($OutputDirectory)
foreach ($file in $metadata.files) {
    $destination = Join-Path $OutputDirectory $file.relativePath
    [void][IO.Directory]::CreateDirectory((Split-Path $destination -Parent))
    Copy-Item -LiteralPath (Join-Path $CompileDirectory $file.relativePath) -Destination $destination -Force
}
$signParams = @{
    AllowUntimestampedFallback = $AllowUntimestampedFallback
    SkipTimestamp              = $SkipTimestamp
}
if ($TimestampServers) { $signParams.TimestampServers = $TimestampServers }
foreach ($architecture in 'x64', 'arm64') {
    $slice = Join-Path $OutputDirectory "BiliFluent_${Version}_$architecture.msix"
    [void](Invoke-ReleaseSign -SignTool $SignToolPath -Path $slice -Thumbprint $thumbprint @signParams)
}
$packagePath = New-ReleaseBundle $MakeAppxPath $OutputDirectory $Version
$bundleSignResult = Invoke-ReleaseSign -SignTool $SignToolPath -Path $packagePath -Thumbprint $thumbprint @signParams
$packageName = [IO.Path]::GetFileName($packagePath)

# TrustedPeople is the same trust store used by the offline deployment, scoped to the exact leaf certificate.
$publicCert = [Security.Cryptography.X509Certificates.X509Certificate2]::new($cert.RawData)
$store = [Security.Cryptography.X509Certificates.X509Store]::new('TrustedPeople', 'LocalMachine')
$expanded = Join-Path $OutputDirectory ('bundle-verify-' + [guid]::NewGuid().ToString('N'))
$added = $false
try {
    # SignTool may rewrite the embedded signatures when signing the bundle. Verify
    # the two delivered slices, not just the standalone inputs used by MakeAppx.
    & $MakeAppxPath unbundle /p $packagePath /d $expanded 1> (Join-Path $OutputDirectory 'bundle-unbundle.log') 2>&1
    if ($LASTEXITCODE) { throw "MakeAppx unbundle failed ($LASTEXITCODE). See bundle-unbundle.log." }
    $slices = @(foreach ($architecture in 'x64', 'arm64') {
        $slice = Join-Path $expanded "BiliFluent_${Version}_$architecture.msix"
        Assert-CiPackageIdentity -PackagePath $slice -Expected (Get-CiSliceIdentity $identity $architecture)
        $slice
    })
    $extractedPackages = @(Get-ChildItem -LiteralPath $expanded -File | Where-Object { $_.Extension -in '.msix', '.appx' })
    if ($extractedPackages.Count -ne $slices.Count) { throw 'Signed bundle must contain exactly two application slices.' }
    $store.Open([Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
    if ($store.Certificates.Find([Security.Cryptography.X509Certificates.X509FindType]::FindByThumbprint, $thumbprint, $false).Count -eq 0) {
        $store.Close()
        $store.Open([Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $store.Add($publicCert)
        $added = $true
    }
    $bundleTimestamper = $null
    foreach ($path in ($slices + $packagePath)) {
        $log = Join-Path $OutputDirectory ([IO.Path]::GetFileName($path) + '.sign-verify.log')
        & $SignToolPath verify /pa $path 1> $log 2>&1
        if ($LASTEXITCODE) { throw "SignTool verify failed ($LASTEXITCODE) for $([IO.Path]::GetFileName($path))." }
        $signature = Get-AuthenticodeSignature -LiteralPath $path
        if ($signature.Status -ne 'Valid' -or -not $signature.SignerCertificate -or
            $signature.SignerCertificate.Thumbprint.ToUpperInvariant() -cne $thumbprint -or $signature.SignerCertificate.Subject -cne $identity.Publisher) {
            throw 'Release package signature is not Valid or its signer differs from the release certificate/manifest Publisher.'
        }
        if ($bundleSignResult.Timestamped -and -not $signature.TimeStamperCertificate) {
            throw "Release package is missing an RFC 3161 trusted timestamp: $([IO.Path]::GetFileName($path))."
        }
        if ($path -eq $packagePath -and $signature.TimeStamperCertificate) {
            $bundleTimestamper = $signature.TimeStamperCertificate.Subject
        }
    }
} finally {
    if ($added) { $store.Remove($publicCert) }
    $store.Close(); $publicCert.Dispose()
    if (Test-Path -LiteralPath $expanded) { Remove-Item -LiteralPath $expanded -Recurse -Force }
}
$sha = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
[ordered]@{
    package          = $packageName
    version          = $Version
    sourceSha        = $env:GITHUB_SHA
    sha256           = $sha
    signerThumbprint = $thumbprint
    signature        = 'Valid'
    timestamped      = [bool]$bundleSignResult.Timestamped
    timestampServer  = $bundleSignResult.TimestampServer
    timestamper      = $bundleTimestamper
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'signed-package.json') -Encoding UTF8
$tsSummary = if ($bundleSignResult.Timestamped) { "RFC3161 TSA=$($bundleSignResult.TimestampServer)" } else { 'untimestamped' }
Write-Host "Signed and verified $packageName (SHA-256 $sha, $tsSummary)."
