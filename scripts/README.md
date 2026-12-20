# BiliFluent 构建、签名与发布

BiliFluent 是采用 Fluent UI 与 WinUI 3 原生控件、专为 Windows 优化的哔哩哔哩第三方桌面客户端。无广告，注重低资源占用与流畅播放。
项目基于 Richasy 的「哔哩助理」([Bili Copilot](https://github.com/Richasy/Bili.Copilot)) 二次开发，遵循 [GPL-3.0 协议](../LICENSE)。

普通用户请直接从 [BiliFluent Releases](https://github.com/Better-Native-APPs/BiliFluent/releases) 下载交付 ZIP 包（或已信任证书后使用 `Update.appinstaller`）并按[安装指南](../docs/install.md)安装；本文档面向开发人员与维护者。

## 构建环境要求

- **操作系统**：Windows 10（Build 19041 及以上）或 Windows 11，x64 架构。
- **PowerShell**：Windows PowerShell 5.1 或 PowerShell 7+（构建、签名与本地包部署必须在原生 Windows 宿主环境下运行，请勿在 WSL Linux 环境中执行）。
- **.NET SDK**：必须使用 `global.json` 固定的 **.NET SDK 11.0.100**，严禁自动滚动到未经测试的更高版本。
- **构建工具链**：
  - Visual Studio 2026（18.12 及以上）/ Build Tools（包含 .NET 桌面开发、通用 Windows 平台开发与 Windows App SDK C# / C++ 组件）。
  - Windows 10/11 SDK（包含 x64 版本的 `makeappx.exe` 与 `signtool.exe`，默认检测 `10.0.26100.0` 路径）。
  - NativeAOT C++ 编译环境（用于 Visor 原生二进制组件编译）。
- **网络访问**：可畅通访问 `nuget.org` 以及固定的原生外部资产下载源。

## 1. 获取源码与内置库说明

```powershell
git clone https://github.com/Better-Native-APPs/BiliFluent.git
cd BiliFluent
```

桌面解决方案为 [`src/BiliFluent.sln`](../src/BiliFluent.sln)，包含以下桌面项目：

- `src/Desktop/BiliFluent.App/`：主应用。
- `src/Desktop/BiliFluent.App.Models/`：主应用模型。
- `src/Desktop/BiliFluent.ResourceGenerator/`：资源生成器。
- `src/Desktop/BiliFluent.Visor/`：Visor。
- `src/Desktop/BiliFluent.Visor.Models/`：Visor 模型。

主应用和 Visor 的输出仍为 `BiliCopilot.UI.exe` 和 `BiliCopilot.Visor.exe`，以保留现有运行与升级契约。

仓库采用单体仓库（Monorepo）结构，所有内置库均通过 `<ProjectReference>` 直接参与解决方案编译，不再需要 Git 子模块或本地 NuGet feed：

- `src/Libs/BiliKernel`：定制 BiliKernel SDK 源码副本（直接项目引用）。
- `src/Libs/BiliFluent.WinUIKernel`：精简并本地化的 WinUI 共享基础库。
- `src/Libs/BiliFluent.Mpv`：基于 `HanumanInstitute.LibMpv` 的 mpv 播放绑定层。
- `src/Libs/Danmaku.Legacy`：内置并修补后的 Win2D 弹幕备选渲染器。

`nuget.config` 仅保留官方 `nuget.org` 源，包版本由 `src/Directory.Packages.props` 集中管理并启用传递依赖固定。

## 2. 准备固定的原生运行时依赖

CI 流程与发布脚本以 [`scripts/native-assets.json`](native-assets.json) 为原生资产的唯一固定来源，下载并核验其中指定的资产。手工编译时请务必使用哈希完全一致的输入，严禁随意替换为其他版本。

可直接运行自动化准备脚本（同时校验下载 libmpv 并 NativeAOT 编译 Visor）：

```powershell
.\scripts\ci\Provision-NativeAssets.ps1
```

### libmpv 运行时

`native-assets.json` 的 `files` 保留资产相对路径到版本标识的映射，路径相对于 `src/Desktop/BiliFluent.App/Assets`；`downloads` 中各字段含义如下：

- **`repository` / `releaseTag`**：下载来源的 GitHub 仓库与固定发布 tag。
- **`archiveName` / `archiveSha256`**：归档文件名与归档 SHA-256。
- **`fileName` / `fileSha256`**：归档中唯一的提取目标文件名与文件 SHA-256。
- **`targetPath`**：资产放置路径，同样相对于应用的 `Assets` 目录；其版本标识由 `files` 中同名路径给出。

`scripts/ci/Provision-NativeAssets.ps1` 读取这些字段，归档或提取文件哈希不匹配时立即失败。

### Visor 原生二进制

Visor 直接基于仓库源码通过 NativeAOT 编译，保证纯原生无外部运行时依赖：

```powershell
dotnet publish .\src\Desktop\BiliFluent.Visor\BiliFluent.Visor.csproj `
  -c Release -r win-x64 -p:PublishAot=true -o .\artifacts\visor
New-Item -ItemType Directory -Force .\src\Desktop\BiliFluent.App\Assets\visor\x64 | Out-Null
Copy-Item .\artifacts\visor\BiliCopilot.Visor.exe .\src\Desktop\BiliFluent.App\Assets\visor\x64\BiliCopilot.Visor.exe
```

构建脚本在打包前会按 `scripts/native-assets.json` 的 `files` 严格核验原生资产文件的存在性。

## 3. 构建与签名 MSIX

```powershell
.\scripts\Build-Release.ps1 -CertificateThumbprint <证书指纹>
```

产物生成至 `artifacts/release/BiliFluent_<version>_x64.msix`，`<version>` 自动读取 `src/Desktop/BiliFluent.App/Package.appxmanifest` 的 `Identity Version`。包名固定为 `BiliFluent`，发布者主体必须精确为 `CN=BiliFluent`。

打包 MSIX 前，`Build-Release.ps1` 会调用 `scripts/ci/New-AppInstaller.ps1` 生成与当前清单版本一致的 `Update.appinstaller` 并嵌入包内（配合清单中的 `uap13:AutoUpdate` 启用 Windows 11 原生自动更新），同时从还原的 `Microsoft.WindowsAppSDK.Runtime` 提取经哈希固定的离线框架包至 `artifacts/release/dependencies`。

正式签名证书指纹为：`6727300457DD924DAD363FDD27C5166E0E62CF32`。本地个人调试开发可使用 PowerShell 创建自签名测试证书进行签名：

```powershell
$cert = New-SelfSignedCertificate -Type Custom `
  -Subject 'CN=BiliFluent' -FriendlyName 'BiliFluent Test' `
  -KeyUsage DigitalSignature -CertStoreLocation 'Cert:\CurrentUser\My' `
  -HashAlgorithm SHA256 `
  -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
.\scripts\Build-Release.ps1 -CertificateThumbprint $cert.Thumbprint
```

## 4. 生成完整交付 ZIP 包与 App Installer 清单

完成 MSIX 构建与签名后，运行交付包制作脚本：

```powershell
.\scripts\local-release\Make-Delivery.ps1 -CertificateThumbprint <证书指纹>
```

脚本从清单读取版本，自动复制经哈希校验的离线框架依赖、计算包与脚本哈希、提取证书公钥、生成 `release-artifacts.json` 清单并内嵌摘要到一键安装包装器，最终压缩为可供用户直接下载的发布包 `artifacts/release/BiliFluent-<version>.zip`。解压目录结构如下：

```text
BiliFluent-<version>/
  安装 BiliFluent.cmd                           # 一键安装入口（调用 Install-BiliFluent.ps1）
  Install-BiliFluent.ps1                        # 内嵌清单 SHA-256 的 UAC 提权安装包装器
  Install.ps1                                   # PowerShell 安装与只读预检主脚本
  Trust-Certificate.ps1                         # 证书导入辅助脚本（仅导入 LocalMachine\TrustedPeople）
  release-artifacts.json                        # 发布包文件清单与 SHA-256 签名摘要
  payload/
    BiliFluent_<version>_x64.msix               # 已签名的应用主包（内嵌 Update.appinstaller）
    BiliFluent.cer                              # 发布者公钥证书（CN=BiliFluent）
    Microsoft.WindowsAppRuntime.2.msix          # 离线分发的 Windows App SDK 运行时框架包
```

用户解压后双击目录中的 `安装 BiliFluent.cmd`，通过 UAC 确认即可完成安装，无需手动键入命令。

如需单独生成面向 GitHub Releases 的外部 `Update.appinstaller` 清单（供 Windows 10 或已信任证书的用户直接触发安装与自动更新），可运行：

```powershell
.\scripts\ci\New-AppInstaller.ps1 -Version <version> -Tag v<version> -OutputPath .\artifacts\release\Update.appinstaller
```

## GitHub Actions 自动构建与发布策略

应用版本只在 `src/Desktop/BiliFluent.App/Package.appxmanifest` 的 `Identity Version` 填写，CI 从清单派生 tag、标题与产物名，不按构建次数自动编号：

- **分支策略**：
  - 日常开发与 Bug 修复在 `dev` 分支进行。
  - 集中完成一批工作后开 `dev` → `main` PR，待 `build` 通过后，在本地 fast-forward 并推送 `main`，不使用 GitHub 网页合并。
- **升级兼容性门禁**：
  - `build` 在解析发布信息和查找可复用产物之前运行 [`Test-UpgradeContract.ps1`](ci/Test-UpgradeContract.ps1)，校验 MSIX 身份、协议和 COM 注册、App Installer 更新入口、已有设置键及编号、桌面程序集与入口点，以及 RelayCheck 的源码引用路径。
- **编译产物复用**：
  - PR 的 `build` 检出实际头 SHA，运行 `Build-Release.ps1`（不传证书），编译未签名 MSIX 并暂存固定版本离线框架。编译 artifact 保留 14 天，仅含这些文件及记录来源、版本、SHA-256 的 `compiled-artifacts.json`。
  - 推送 `main` 或正式 tag 时，只复用本仓库、非 fork、同工作流、同头 SHA、结论为 success 的运行产物。未命中、过期或下载不可用则完整编译；`workflow_dispatch` 总是完整编译。
  - 下载先校验 GitHub artifact 归档 SHA-256，再校验文件清单、来源 SHA 与包身份。完整编译和复用共用 `Complete-ReleasePackage.ps1`：正式证书签名并附带 **RFC 3161 可信时间戳**（按序容错 `timestamp.digicert.com` → `timestamp.sectigo.com` → `timestamp.globalsign.com/tsa/r6advanced1`，确保旧安装包在签名证书到期后仍可验证通过）、平台验签、时间戳校验、签名者与发布者校验、包版本与清单校验。
  - 验签时只在一次性发布 runner 临时信任本次公钥，完成后移除。随后 `Make-Delivery.ps1` 重算已签名 MSIX、`.cer`、交付 JSON 和安装脚本的哈希，不复用旧交付 ZIP；并调用 `New-AppInstaller.ps1` 生成本次发布对应的外部 `Update.appinstaller`。
  - 编译 artifact 未签名，用于流水线复用；安装使用发布阶段生成的交付资产。哈希或来源校验失败会终止发布，不当作缓存未命中。
- **发布附件（4 项）**：
  - 每次预发布或正式发布均同步上传 4 个 GitHub Release 资产：`BiliFluent-<version>.zip`（含一键安装脚本与离线依赖）、`BiliFluent.cer`（发布者公钥）、`BiliFluent_<version>_x64.msix`（直链签名安装包）与 `Update.appinstaller`（指向 `releases/latest/download/Update.appinstaller` 的原生自动更新清单）。
- **四段版本 `a.b.c.d`**：
  - `d = 0` 为正式版，`d > 0` 为预发布版。`a.b.c.0` 正式版后依次发布 `a.b.c.1`、`a.b.c.2`…，下一正式版为 `a.b.(c+1).0`，确保可直接覆盖升级。
  - 清单版本必须严格大于所有已有发布 tag 代表的包版本；旧格式 `v<version>-pre.<run_number>` 的包版本仍按 `<version>` 比较，不能复用。
- **预发布自动构建（Pre-Release）**：
  - 向 `main` 推送代码且清单第四段大于 0 时，复用同 SHA 编译产物或完整编译，然后签名并发布 `v<version>-pre`，标题为 `BiliFluent <version> 预发布版`。CI 创建的 `-pre` tag 不再触发正式版流程。
  - 说明只取 `## [<version>] - YYYY-MM-DD` 小节，只记录相对上一个发布的变化；旧预发布 Release 与 tag 保留。
- **正式版本发布（Release）**：
  - 清单第四段为 0 时，向 `main` 推送且已有同 SHA 成功编译产物则直接跳过；否则只编译并上传未签名产物。推送匹配清单的 `v<version>` 正式 tag 才签名、打包并发布，第四段非 0、版本不匹配或 tag 目标不是本次提交都会失败。
  - 正式版修改版本后通常是新 SHA，未命中时自然完整编译；若该 SHA 的 PR/main 编译已经成功，则继续复用。
  - 说明只取对应正式版小节，汇总上一个正式版之后的全部变化。
- **合并至 main 前检查单**：
  1. 在 `dev` 显式提升清单版本；预发布递增第四段。
  2. 将 `[Unreleased]` 改名为与清单同名、有日期且非空的版本小节，可在日期后加“（预发布）”；重新保留空的 `[Unreleased]` 并更新底部链接。
  3. PR 的 `build` 通过后，执行 `git fetch origin`、`git merge-base --is-ancestor origin/main dev`，确认可快进，再执行 `git push origin dev:main`。
  4. PR 与发布工作流都会先检查远端 tag、版本递增和 CHANGELOG 小节，复用不能跳过门禁；非纯文档 PR 未提升版本会失败，纯文档变更仍跳过构建。不要复用已有 tag。
- **正式版步骤**：
  1. 将清单改为 `a.b.(c+1).0`，将本周期预发布变更及未发布条目整理进正式版小节，并更新底部对比与版本链接。
  2. PR 构建通过后在本地 fast-forward `main`，等待该次复用检查或未签名编译完成。
  3. 在最新 `main` 提交从清单读取版本并打 tag：`[xml]$manifest = Get-Content ./src/Desktop/BiliFluent.App/Package.appxmanifest -Raw; $tag = 'v' + $manifest.Package.Identity.Version; git tag -s $tag; git push origin $tag`。
  4. 校验历史版本时只排除本次已推送且提交匹配的正式 tag 自身，其余 tag 仍参与比较。
- **手动运行与脚本自检**：
  - `workflow_dispatch` 按所选 ref 使用发布规则，但总是完整编译；不要选择预发布 tag 来发布正式版。
  - 运行 `./scripts/ci/Test-ReleaseInfo.ps1` 可离线模拟事件和版本门禁；脚本只修改临时清单副本，注入 tag 列表，不访问远端。
  - 运行 `./scripts/ci/Test-CompileArtifact.ps1` 可离线校验产物选择、SHA-256、包身份和编译回落逻辑；只生成惰性临时 ZIP，不签名或安装应用。
- **密钥管理（Secrets）**：
  - 代码签名私钥由仓库 Actions Secrets 保护：
    - `SIGNING_PFX_BASE64`：PFX 证书二进制的 Base64 编码字符串。
    - `SIGNING_PFX_PASSWORD`：PFX 私钥保护密码。
    - `SIGNING_CERT_THUMBPRINT`：匹配的 SHA-1 证书指纹。
  - 严禁在仓库、提交历史、文档或发布说明中泄露任何私钥、PFX 文件或开发者本地敏感路径。

## 独立测试通道 LocalTest

如需在不影响正式版的情况下进行高频本地模块迭代测试，请参考 [LocalTest 说明](local-test/README.md)。LocalTest 使用独立的包名 `BiliFluent.LocalTest` 与独立的进程实例，可与正式版安全共存。
