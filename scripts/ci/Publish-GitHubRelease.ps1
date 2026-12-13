[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Tag,
    [Parameter(Mandatory)] [string]$Title,
    [Parameter(Mandatory)] [string]$Version,
    [Parameter(Mandatory)] [string[]]$Assets,
    [string]$ManifestSha256,
    [switch]$Prerelease
)
# CI: publishes the delivery ZIP, certificate, signed bundle and App Installer.
# Requires the gh CLI with GH_TOKEN (contents: write) and GITHUB_REPOSITORY / GITHUB_SHA.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $PSScriptRoot 'ReleaseVersion.ps1')
Import-Module (Join-Path $PSScriptRoot '../local-release/ReleaseMetadata.psm1') -Force
$changelogPath = Join-Path $root 'CHANGELOG.md'
$getChangelogNotes = Join-Path $PSScriptRoot 'Get-ChangelogNotes.ps1'
$repo = $env:GITHUB_REPOSITORY
if (-not $repo) { throw 'GITHUB_REPOSITORY is not set.' }
foreach ($asset in $Assets) { if (-not (Test-Path -LiteralPath $asset)) { throw "Release asset not found: $asset" } }
$depAssetNames = @((Get-ReleaseArtifactsTemplate $Version).dependencies | ForEach-Object { [IO.Path]::GetFileName([string]$_.relativePath) })
$expected = @("BiliFluent-$Version.zip", 'BiliFluent.cer', "BiliFluent_$Version.msixbundle", 'Update.appinstaller') + $depAssetNames
$names = @($Assets | ForEach-Object { Split-Path $_ -Leaf })
if ($names.Count -ne $expected.Count -or @($expected | Where-Object { $_ -cnotin $names }).Count) {
    throw "Release assets must be the versioned ZIP and MSIXBundle, BiliFluent.cer, Update.appinstaller, and pinned framework packages ($($depAssetNames -join ', '))."
}

function Invoke-Gh([string[]]$GhArgs) {
    & gh @GhArgs
    if ($LASTEXITCODE) { throw "gh $($GhArgs -join ' ') failed ($LASTEXITCODE)" }
}

$tags = @(& git -C $root tag --list 'v*')
if ($LASTEXITCODE) { throw 'git tag failed.' }
$releaseTags = @(ConvertFrom-ReleaseTags $tags)
$previousReleaseTag = Get-PreviousReleaseTag -Version (ConvertTo-PackageVersion $Version) -ReleaseTags $releaseTags -IncludePrereleases:$Prerelease
$changelogNotes = & $getChangelogNotes -Path $changelogPath -Version $Version

$notesParts = @()
if ($Prerelease) {
    $notesParts += '> [!WARNING]' + "`n" + '> 这是由 `main` 分支自动构建的**预发布版**，可能不稳定。正式版请使用标记为 Latest 的 Release。'
    $notesParts += $changelogNotes
    # Before the first release, list only this project's commits (upstream base = last Bili Copilot commit).
    $range = if ($previousReleaseTag) { "$previousReleaseTag..HEAD" } else { '896a06290ba440cb17776d292dff119bbd3383d6..HEAD' }
    $commits = @(& git -C $root log --no-merges --format='- %s (%h)' --max-count=100 $range)
    if ($LASTEXITCODE) { throw 'git log failed.' }
    $notesParts += (@('### 提交记录') + $commits) -join "`n"
} else {
    $notesParts += $changelogNotes
}

$zipName = Split-Path ($Assets | Where-Object { $_ -like '*.zip' } | Select-Object -First 1) -Leaf
$installGuide = @"
## 安装与自动更新

### 首次安装（或手动更新）
1. 下载 ``$zipName``，右键 →「全部解压」到一个普通文件夹（不要在压缩包里直接运行）。
2. 双击 **``安装 BiliFluent.cmd``**，按窗口中的中文提示操作。
   - 首次安装会弹出一次 UAC（管理员）确认，用于把 BiliFluent 的公钥证书加入「受信任的人」；
   - 应用本身以当前用户身份安装，不需要管理员权限。
3. 安装完成后，在「开始」菜单搜索 **BiliFluent** 启动。

### Windows 原生在线安装与自动更新（含框架依赖一起自动更新）
- **自动更新**：安装本版本后，包内已嵌入 Windows 原生 **App Installer（`Update.appinstaller`）** 更新通道，且清单内通过 `<Dependencies>` 一并声明了各架构所需的微软原签 `WindowsAppRuntime` 框架包。后续新正式版发布时（即使升级了 Windows App SDK 运行时），Windows 也会在启动或后台静默检查签名、按需同步拉取对应架构的框架依赖与应用差分包并完成升级，无需再手动下载离线 ZIP。
- **已信任证书的 Windows 11 用户（最轻量在线安装）**：直接下载本页附件中的 **`Update.appinstaller`**（不到 2 KB）并双击安装，Windows 会按本机架构（x64 或 ARM64）自动只下载所需框架依赖（已有则跳过）和对应切片，省去下载全量离线 ZIP。
- **离线安装 / Windows 10 用户**：使用上面的离线 ZIP（解压后双击 `安装 BiliFluent.cmd`），首次自动信任证书并完成离线安装，之后同样接入 Windows 原生自动更新。

> 若提示“已是最新版本”，说明相同版本号（$Version）已安装。
"@
$notesParts += $installGuide
$notes = ($notesParts | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) -join "`n`n"
if ($ManifestSha256) { $notes += "`n`n``release-artifacts.json`` SHA-256: ``$ManifestSha256``" }
if (-not $Prerelease -and $previousReleaseTag) {
    $notes += "`n`n**完整变更**：https://github.com/$repo/compare/$previousReleaseTag...v$Version"
}
$notesFile = Join-Path $(if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }) 'release-notes.md'
[IO.File]::WriteAllText($notesFile, $notes, (New-Object System.Text.UTF8Encoding($false)))

& gh release view $Tag --repo $repo --json tagName 1>$null 2>$null
if ($LASTEXITCODE -eq 0) {
    Write-Host "Release $Tag exists; updating assets and metadata."
    Invoke-Gh (@('release', 'upload', $Tag) + $Assets + @('--repo', $repo, '--clobber'))
    Invoke-Gh @('release', 'edit', $Tag, '--repo', $repo, '--title', $Title, '--notes-file', $notesFile, ('--prerelease=' + $Prerelease.IsPresent.ToString().ToLowerInvariant()))
} else {
    $createArgs = @('release', 'create', $Tag) + $Assets + @('--repo', $repo, '--title', $Title, '--notes-file', $notesFile)
    if ($Prerelease) { $createArgs += @('--target', $env:GITHUB_SHA, '--prerelease', '--latest=false') }
    else { $createArgs += @('--verify-tag', '--latest') }
    Invoke-Gh $createArgs
}

Write-Host "Published $Tag"
