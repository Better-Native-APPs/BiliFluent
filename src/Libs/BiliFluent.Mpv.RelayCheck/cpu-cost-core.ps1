param(
    [Parameter(Mandatory=$true)][string]$Root,
    [Parameter(Mandatory=$true)][string]$Media,
    [Parameter(Mandatory=$true)][string]$Out,
    [Parameter(Mandatory=$true)][string]$Lease,
    [Parameter(Mandatory=$true)][string]$State,
    [Parameter(Mandatory=$true)][string]$CheckDll,
    [int]$MaxSeconds = 5400,
    [switch]$DryRun,
    [switch]$PreflightOnly,
    [switch]$InjectEmptyFailure
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
if (!(Test-Path -LiteralPath $CheckDll)) { throw 'The prepared standalone RelayCheck bundle is missing.' }
$native = Join-Path $Root 'src\Desktop\BiliFluent.App\Assets\libmpv\x64\libmpv-2.dll'
$analysis = Join-Path $PSScriptRoot 'cpu-cost-analyze.ps1'
$arguments = @($CheckDll, 'cpu-cost-core', "dll=$native", "media=$Media", "out=$Out", "lock=$Lease", "state=$State", "analysis=$analysis", "max-seconds=$MaxSeconds")
if ($DryRun) { $arguments += 'dry-run=1' }
if ($PreflightOnly) { $arguments += 'preflight-only=1' }
if ($InjectEmptyFailure) { $arguments += 'inject-empty-failure=1' }
& $dotnet @arguments 2>&1 | ForEach-Object { "$_".Replace($Root, '<repo>').Replace([IO.Path]::GetTempPath(), '<temp>\') }
exit $LASTEXITCODE
