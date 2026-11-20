param(
    [string]$Root = '',
    [ValidateSet('build', 'all', 'cpu-cost-smoke')][string]$Mode = 'build',
    [string]$Media = '',
    [string]$Out = '',
    [string]$Lease = '',
    [string]$Sample = 'A',
    [string]$Variant = 'baseline',
    [int]$Pass = 1
)
$ErrorActionPreference = 'Stop'
if (!$Root) { $Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path }
Set-Location $Root
if (!$env:NUGET_PACKAGES) { throw 'Set NUGET_PACKAGES to the shared cache before invoking this script.' }
$dotnetRoot = Join-Path $env:ProgramFiles 'dotnet'
$env:DOTNET_ROOT = $dotnetRoot
$env:PATH = $dotnetRoot + ';' + $env:PATH
$env:MSBUILDDISABLENODEREUSE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$dotnet = Join-Path $dotnetRoot 'dotnet.exe'
$buildOut = Join-Path ([IO.Path]::GetTempPath()) 'bf-cpucost-net11\'
$project = 'src\Libs\BiliFluent.Mpv.RelayCheck\BiliFluent.Mpv.RelayCheck.csproj'
if ($Mode -eq 'build') {
    & $dotnet build $project -c Debug '-p:Platform=x64' "-p:BuildOutDir=$buildOut" "-p:SolutionDir=$Root\src\" "-p:PathMap=$Root=/_/%2C$buildOut=/__build/" -nologo -v:minimal 2>&1 |
        ForEach-Object { "$_".Replace($Root, '<repo>').Replace($env:NUGET_PACKAGES, '<nuget>').Replace([IO.Path]::GetTempPath(), '<temp>\') }
    "BUILD_EXIT=$LASTEXITCODE"
    exit $LASTEXITCODE
}
$dll = Join-Path $buildOut 'BiliFluent.Mpv.RelayCheck\bin\BiliFluent.Mpv.RelayCheck.dll'
if ($Mode -eq 'all') {
    & $dotnet $dll all 2>&1 | ForEach-Object { "$_" }
} else {
    $native = Join-Path $Root 'src\Desktop\BiliCopilot.UI\Assets\libmpv\x64\libmpv-2.dll'
    & $dotnet $dll cpu-cost-smoke "dll=$native" "media=$Media" "out=$Out" "lock=$Lease" "sample=$Sample" "variant=$Variant" "pass=$Pass" 2>&1 |
        ForEach-Object { "$_" }
}
"RUN_EXIT=$LASTEXITCODE"
exit $LASTEXITCODE
