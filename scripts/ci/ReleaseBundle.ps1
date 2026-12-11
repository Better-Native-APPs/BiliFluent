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

function Invoke-ReleaseSign([string]$SignTool, [string]$Path, [string]$Thumbprint) {
    & $SignTool sign /fd SHA256 /s My /sha1 $Thumbprint $Path 1> "$Path.sign.log" 2>&1
    if ($LASTEXITCODE) { throw "SignTool sign failed ($LASTEXITCODE) for $([IO.Path]::GetFileName($Path))." }
}
