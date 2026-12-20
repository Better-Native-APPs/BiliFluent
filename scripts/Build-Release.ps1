[CmdletBinding()]
param(
    [string]$MSBuildPath,
    [string]$WindowsSdkBin,
    [string]$CertificateThumbprint,
    [ValidateSet('x64', 'arm64')][string[]]$Architectures = @('x64', 'arm64'),
    [string[]]$TimestampServers,
    [switch]$AllowUntimestampedFallback,
    [switch]$SkipTimestamp
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ci/ReleaseBundle.ps1')
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts/release'
$Architectures = @($Architectures | ForEach-Object { $_.ToLowerInvariant() } | Select-Object -Unique)
if (-not $env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $root '.nuget-clean' }
if (-not $MSBuildPath) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    $MSBuildPath = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\amd64\MSBuild.exe' | Select-Object -First 1
}
if (-not $MSBuildPath -or -not (Test-Path $MSBuildPath)) { throw 'Visual Studio MSBuild is required; pass -MSBuildPath.' }
if (-not $WindowsSdkBin) { $WindowsSdkBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin/10.0.26100.0/x64' }
$makeAppx = Join-Path $WindowsSdkBin 'makeappx.exe'
if (-not (Test-Path $makeAppx)) { throw 'Windows SDK 10.0.26100.0 x64 tools required; pass -WindowsSdkBin.' }
$native = Get-Content (Join-Path $PSScriptRoot 'native-assets.json') -Raw | ConvertFrom-Json
foreach ($file in $native.files.PSObject.Properties) {
    if ($file.Name.Split('/')[1] -notin $Architectures) { continue }
    $path = Join-Path $root ('src/Desktop/BiliFluent.App/Assets/' + $file.Name)
    if (-not (Test-Path $path)) {
        throw "Missing native asset: $($file.Name) ($($file.Value)). Run scripts/ci/Provision-NativeAssets.ps1."
    }
}
foreach ($architecture in $Architectures) {
    if (Test-Path (Join-Path $out "$architecture/layout")) { throw "Existing release layout for $architecture. Remove artifacts/release before rebuilding." }
}
New-Item -ItemType Directory -Force -Path $out | Out-Null
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
$env:VSLANG = '1033'
$common = @(
    (Join-Path $root 'src/Desktop/BiliFluent.App/BiliFluent.App.csproj'),
    '/nologo', '/nr:false', '/p:Configuration=Release',
    ('/p:SolutionDir=' + $root.Replace('\', '/') + '/src/'),
    ('/p:CustomBeforeDirectoryBuildProps=' + (Join-Path $PSScriptRoot 'build-config/release.props')),
    ('/p:CustomAfterMicrosoftCommonTargets=' + (Join-Path $PSScriptRoot 'build-config/runtime-pin.targets')),
    '/p:GenerateAppxPackageOnBuild=false', '/p:AppxPackageSigningEnabled=false', '/p:UseSharedCompilation=false',
    '/p:PublishAot=false', '/p:PublishTrimmed=false', '/p:PublishReadyToRun=true', '/p:PublishReadyToRunShowWarnings=true',
    '/p:SelfContained=true', '/p:Optimize=true',
    '/p:DebugType=none', '/p:DebugSymbols=false', ('/p:PathMap=' + $root + '=/_/'),
    '/p:RunAnalyzers=true', '/p:RunAnalyzersDuringBuild=true', '/p:EnableNETAnalyzers=true', '/p:TreatWarningsAsErrors=true',
    '/p:AnalysisLevel=latest', '/p:AnalysisMode=AllEnabledByDefault',
    ('/p:RestoreConfigFile=' + (Join-Path $root 'nuget.config')), ('/p:RestorePackagesPath=' + $env:NUGET_PACKAGES),
    '/p:RestoreFallbackFolders=', '/p:RestoreAdditionalProjectFallbackFolders=', '/p:RestoreAdditionalProjectSources=',
    '/p:RestoreIgnoreFailedSources=false', '/p:NuGetInteractive=false'
)
function Invoke-BuildStep([string]$Name, [string]$Exe, [string[]]$Arguments) {
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    & $Exe @Arguments 1> (Join-Path $out "$Name.stdout.log") 2> (Join-Path $out "$Name.stderr.log")
    Write-Host ("{0}: {1:n0} s" -f $Name, $watch.Elapsed.TotalSeconds)
    if ($LASTEXITCODE) { throw "$Name failed ($LASTEXITCODE). See $out/$Name.stdout.log" }
    $log = Get-Content (Join-Path $out "$Name.stdout.log") -Raw
    if ($log -notmatch '0 Warning\(s\)\s+0 Error\(s\)') { throw "$Name did not report zero warnings and errors." }
}
Push-Location $root
try {
    [xml]$sourceManifest = Get-Content (Join-Path $root 'src/Desktop/BiliFluent.App/Package.appxmanifest') -Raw
    $version = [string]$sourceManifest.Package.Identity.Version
    $signTool = Join-Path $WindowsSdkBin 'signtool.exe'
    if ($CertificateThumbprint) {
        $cert = Get-Item "Cert:/CurrentUser/My/$CertificateThumbprint"
        if (-not $cert.HasPrivateKey -or $cert.Subject -cne $sourceManifest.Package.Identity.Publisher) {
            throw 'Signing certificate must have a private key and match the manifest Publisher.'
        }
    }
    $packages = @(foreach ($architecture in $Architectures) {
    $archOut = Join-Path $out $architecture
    New-Item -ItemType Directory -Force -Path $archOut | Out-Null
    $publish = Join-Path $archOut 'publish'
    $layout = Join-Path $archOut 'layout'
    $build = (Join-Path $archOut 'build').Replace('\', '/') + '/'
    $platform = if ($architecture -ceq 'arm64') { 'ARM64' } else { 'x64' }
    $rid = "win-$architecture"
    $arguments = $common + @("/p:Platform=$platform", "/p:RuntimeIdentifier=$rid", "/p:BuildOutDir=$build",
        "/p:PublishDir=$publish\", "/p:AppxPackageDir=$archOut\package\")
    Invoke-BuildStep "$architecture-restore" 'dotnet' (@('msbuild') + $arguments + @('/t:Restore', '/v:normal'))
    Invoke-BuildStep "$architecture-publish" $MSBuildPath ($arguments + @('/t:Publish', "/p:PublishProfile=$rid.pubxml", '/v:normal'))
    New-Item -ItemType Directory -Path $layout | Out-Null
    [xml]$recipe = Get-Content (Join-Path $build 'BiliFluent.App/bin/BiliFluent.App.build.appxrecipe') -Raw
    $ns = New-Object System.Xml.XmlNamespaceManager($recipe.NameTable)
    $ns.AddNamespace('m', 'http://schemas.microsoft.com/developer/msbuild/2003')
    $files = foreach ($item in $recipe.SelectNodes('//m:AppxPackagedFile|//m:AppXManifest', $ns)) {
        $relative = [string]$item.PackagePath
        if ([IO.Path]::IsPathRooted($relative) -or $relative.Split('\') -contains '..') { throw 'Invalid recipe path.' }
        $from = [string]$item.Include
        $published = Join-Path $publish $relative
        if (Test-Path -LiteralPath $published -PathType Leaf) { $from = $published }
        $to = Join-Path $layout $relative
        New-Item -ItemType Directory -Path (Split-Path $to -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $from -Destination $to
        [pscustomobject]@{ path = $relative.Replace('\', '/'); sha256 = (Get-FileHash $to -Algorithm SHA256).Hash.ToLowerInvariant() }
    }
    [xml]$manifest = Get-Content (Join-Path $layout 'AppxManifest.xml') -Raw
    $identity = $manifest.Package.Identity
    if ($identity.Name -cne $sourceManifest.Package.Identity.Name -or $identity.Publisher -cne $sourceManifest.Package.Identity.Publisher -or
        $identity.Version -cne $version -or $identity.ProcessorArchitecture -cne $architecture) { throw 'Package identity differs from source.' }
    $ns = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
    $ns.AddNamespace('c', 'http://schemas.microsoft.com/appx/manifest/com/windows10')
    $com = $manifest.SelectSingleNode('//c:ExeServer', $ns)
    if (-not (Test-Path (Join-Path $layout ([string]$com.Executable)))) { throw 'COM executable is missing from layout.' }
    $packed = @(Get-ChildItem $layout -Recurse -File -Filter 'libmpv-2.dll')
    $targetPath = "libmpv/$architecture/libmpv-2.dll"
    $pin = @($native.downloads | Where-Object targetPath -CEQ $targetPath)
    if ($packed.Count -ne 1 -or $pin.Count -ne 1 -or
        $packed[0].FullName -ine (Join-Path $layout "Assets\libmpv\$architecture\libmpv-2.dll") -or
        (Get-FileHash -LiteralPath $packed[0].FullName -Algorithm SHA256).Hash.ToLowerInvariant() -cne $pin[0].fileSha256) {
        throw "Layout must contain exactly the pinned $architecture libmpv-2.dll."
    }
    $embeddedAppInstaller = Join-Path $layout 'Update.appinstaller'
    & (Join-Path $PSScriptRoot 'ci/New-AppInstaller.ps1') -Version ([string]$identity.Version) -OutputPath $embeddedAppInstaller `
        -Name ([string]$identity.Name) -Publisher ([string]$identity.Publisher)
    if (-not (Test-Path -LiteralPath $embeddedAppInstaller -PathType Leaf)) { throw 'Embedded Update.appinstaller is missing from layout.' }
    $msix = Join-Path $out "BiliFluent_${version}_$architecture.msix"
    & $makeAppx pack /d $layout /p $msix /h SHA256 /o 1> (Join-Path $out "$architecture-makeappx.log") 2>&1
    if ($LASTEXITCODE) { throw "MakeAppx failed ($LASTEXITCODE) for $architecture." }
    $signParams = @{
        AllowUntimestampedFallback = $AllowUntimestampedFallback
        SkipTimestamp              = $SkipTimestamp
    }
    if ($TimestampServers) { $signParams.TimestampServers = $TimestampServers }
    if ($CertificateThumbprint) { [void](Invoke-ReleaseSign -SignTool $signTool -Path $msix -Thumbprint $CertificateThumbprint @signParams) }
    # The restored Windows App SDK Runtime NuGet contains Microsoft's signed redistributable MSIX.
    $assets = Get-Content (Join-Path $build 'BiliFluent.App/obj/project.assets.json') -Raw | ConvertFrom-Json
    $runtime = @($assets.libraries.PSObject.Properties | Where-Object { $_.Name -like 'Microsoft.WindowsAppSDK.Runtime/*' })
    if ($runtime.Count -ne 1) { throw 'Expected exactly one restored Microsoft.WindowsAppSDK.Runtime package.' }
    $runtimeDirectories = @(foreach ($folder in $assets.packageFolders.PSObject.Properties) {
        $directory = Join-Path $folder.Name $runtime[0].Value.path
        if (Test-Path -LiteralPath $directory -PathType Container) { $directory }
    })
    if ($runtimeDirectories.Count -ne 1) { throw 'Cannot uniquely locate the restored Windows App SDK Runtime redistributables.' }
    $dependencies = @(& (Join-Path $PSScriptRoot 'local-release/Copy-ReleaseDependencies.ps1') -PackagePath $msix `
        -Architecture $architecture -SourceDirectory (Join-Path $runtimeDirectories[0] "tools/MSIX/win10-$architecture") `
        -DestinationDirectory (Join-Path $out 'dependencies'))
    $files | ConvertTo-Json | Set-Content (Join-Path $archOut 'layout-files.json') -Encoding UTF8
    Write-Host "Release MSIX: $([IO.Path]::GetFileName($msix)) (0 warnings, 0 errors)"
    [ordered]@{ msix = [IO.Path]::GetFileName($msix); sha256 = (Get-FileHash $msix -Algorithm SHA256).Hash.ToLowerInvariant(); dependencies = $dependencies; architecture = $architecture; warnings = 0; errors = 0 }
    })
    $bundle = $null
    if ($Architectures.Count -eq 2) {
        $bundlePath = New-ReleaseBundle $makeAppx $out $version
        $signParams = @{
            AllowUntimestampedFallback = $AllowUntimestampedFallback
            SkipTimestamp              = $SkipTimestamp
        }
        if ($TimestampServers) { $signParams.TimestampServers = $TimestampServers }
        if ($CertificateThumbprint) { [void](Invoke-ReleaseSign -SignTool $signTool -Path $bundlePath -Thumbprint $CertificateThumbprint @signParams) }
        $bundle = [IO.Path]::GetFileName($bundlePath)
        Write-Host "Release bundle: $bundle"
    }
    [ordered]@{ packages = $packages; bundle = $bundle; signed = [bool]$CertificateThumbprint } |
        ConvertTo-Json -Depth 6 | Set-Content (Join-Path $out 'result.json') -Encoding UTF8
} finally { Pop-Location }
