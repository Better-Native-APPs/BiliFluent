$script:DefaultTimestampServers = @(
    'http://timestamp.digicert.com',
    'http://timestamp.sectigo.com',
    'http://timestamp.globalsign.com/tsa/r6advanced1'
)

function New-ReleaseBundle([string]$MakeAppx, [string]$Directory, [string]$Version) {
    $Directory = (Resolve-Path -LiteralPath $Directory).ProviderPath
    $bundle = Join-Path $Directory "BiliFluent_$Version.msixbundle"
    $mapping = Join-Path $Directory 'bundle.map'
    $lines = @('[Files]'; foreach ($arch in 'x64', 'arm64') {
        $name = "BiliFluent_${Version}_$arch.msix"
        $path = Join-Path $Directory $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing bundle slice: $name" }
        '"{0}" "{1}"' -f $path, $name
    })
    $lines | Set-Content -LiteralPath $mapping -Encoding Unicode
    try {
        & $MakeAppx bundle /f $mapping /p $bundle /bv $Version /o 1> (Join-Path $Directory 'bundle.log') 2>&1
        if ($LASTEXITCODE) { throw "MakeAppx bundle failed ($LASTEXITCODE). See bundle.log." }
    } finally { Remove-Item -LiteralPath $mapping }
    return $bundle
}

function Invoke-ReleaseSign(
    [string]$SignTool,
    [string]$Path,
    [string]$Thumbprint,
    [string[]]$TimestampServers = $script:DefaultTimestampServers,
    [switch]$AllowUntimestampedFallback,
    [switch]$SkipTimestamp
) {
    $logPath = "$Path.sign.log"
    $fileName = [IO.Path]::GetFileName($Path)
    if (Test-Path -LiteralPath $logPath) { Remove-Item -LiteralPath $logPath -Force }

    if ($SkipTimestamp) {
        & $SignTool sign /fd SHA256 /s My /sha1 $Thumbprint $Path 1> $logPath 2>&1
        if ($LASTEXITCODE) { throw "SignTool sign failed ($LASTEXITCODE) for $fileName." }
        return [pscustomobject]@{ Timestamped = $false; TimestampServer = $null }
    }

    $servers = @($TimestampServers | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($servers.Count -eq 0) { $servers = $script:DefaultTimestampServers }

    foreach ($tsa in $servers) {
        "=== RFC 3161 TSA: $tsa ===" | Out-File -LiteralPath $logPath -Append -Encoding UTF8
        & $SignTool sign /fd SHA256 /td SHA256 /tr $tsa /s My /sha1 $Thumbprint $Path 2>&1 | Out-File -LiteralPath $logPath -Append -Encoding UTF8
        if ($LASTEXITCODE -eq 0) {
            return [pscustomobject]@{ Timestamped = $true; TimestampServer = $tsa }
        }
        Write-Warning "Timestamp server $tsa failed ($LASTEXITCODE) for $fileName; trying next..."
    }

    if ($AllowUntimestampedFallback) {
        Write-Warning "All timestamp servers failed for $fileName; falling back to untimestamped SHA-256 signature."
        '=== Fallback: untimestamped SHA-256 ===' | Out-File -LiteralPath $logPath -Append -Encoding UTF8
        & $SignTool sign /fd SHA256 /s My /sha1 $Thumbprint $Path 2>&1 | Out-File -LiteralPath $logPath -Append -Encoding UTF8
        if ($LASTEXITCODE) { throw "SignTool fallback sign failed ($LASTEXITCODE) for $fileName." }
        return [pscustomobject]@{ Timestamped = $false; TimestampServer = $null }
    }

    throw "SignTool RFC 3161 timestamped signing failed across all timestamp servers ($($servers -join ', ')) for $fileName. See $logPath."
}
