<p align="center">
  <img src="assets/StoreLogo.png" width="48" height="48" alt="BiliFluent" />
</p>

<h1 align="center">BiliFluent</h1>

<p align="center">
  <a href="https://github.com/Better-Native-APPs/BiliFluent/releases"><img src="https://img.shields.io/github/v/release/Better-Native-APPs/BiliFluent" alt="Release" /></a>
  <a href="https://github.com/Better-Native-APPs/BiliFluent/releases"><img src="https://img.shields.io/github/release-date/Better-Native-APPs/BiliFluent" alt="Release Date" /></a>
  <a href="https://github.com/Better-Native-APPs/BiliFluent/releases"><img src="https://img.shields.io/github/downloads/Better-Native-APPs/BiliFluent/total" alt="Downloads" /></a>
  <a href="https://github.com/Better-Native-APPs/BiliFluent/actions/workflows/release.yml"><img src="https://img.shields.io/github/actions/workflow/status/Better-Native-APPs/BiliFluent/release.yml?branch=main" alt="CI Status" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/Better-Native-APPs/BiliFluent" alt="License" /></a>
  <a href="#安装"><img src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64%20%7C%20ARM64-blue" alt="Platform" /></a>
  <a href="https://github.com/Better-Native-APPs/BiliFluent/stargazers"><img src="https://img.shields.io/github/stars/Better-Native-APPs/BiliFluent" alt="Stars" /></a>
</p>

<p align="center">
  专为 Windows 优化的哔哩哔哩第三方桌面客户端，采用 Fluent UI 与 WinUI 3 原生控件，流畅省电无广告。
</p>

<p align="center">
  <strong><a href="https://better-native-apps.github.io/BiliFluent/">演示视频与使用指南</a></strong>
  &nbsp;&bull;&nbsp;
  <a href="#特性">特性</a>
  &nbsp;&bull;&nbsp;
  <a href="#安装">安装</a>
  &nbsp;&bull;&nbsp;
  <a href="#从源码构建">从源码构建</a>
  &nbsp;&bull;&nbsp;
  <a href="#更新日志">更新日志</a>
  &nbsp;&bull;&nbsp;
  <a href="#参与贡献">参与贡献</a>
</p>

<p align="center">
  项目基于 Richasy 的「哔哩助理」（<a href="https://github.com/Richasy/Bili.Copilot">Bili Copilot</a>）二次开发，遵循 <a href="LICENSE">GPL-3.0</a> 许可协议。
</p>

---

## 特性

以下说明以当前源码为准；已发布版本的功能与架构见对应的 [Release 说明](https://github.com/Better-Native-APPs/BiliFluent/releases)。

### 播放与渲染
- **统一播放器**：视频、番剧与直播共用内置 libmpv 0.42，支持 `d3d11va` 硬解、直播 HDR（PQ / HLG）、系统媒体控件和高能进度条。
- **自适应画质**：「自动」按账号权益、网速、显示器分辨率和解码能力选档。普通画质和音质可后台准备后接续播放，并支持备用 CDN 切换。
- **四种弹幕模式**：默认「自动」，按密度和高级弹幕选择 Composition 或 Win2D，MPV 可手动选择。支持高刷弹幕、互动弹幕、本地和云端屏蔽规则。
- **原生互动视频**：在播放器内选剧情、查看变量，在剧情树中回到已走过的分支。
- **空降助手（SponsorBlock）**：按类别自动或提示跳过片段，支持社区 HTTPS 节点切换、动态清单更新与自定义服务器地址。

### 账号、内容与系统集成
- **Fluent UI 原生体验**：采用 WinUI 3 原生控件、Mica 材质、DevWinUI Store 风格导航与统一全局返回交互，独立包标识可与官方客户端并存。
- **登录与隐私**：支持账号密码、短信验证码、扫码及网页登录。Windows DPAPI 加密凭据，匿名错误报告由用户选择开启。
- **Windows 原生自动更新**：一个 `.msixbundle` 包含 x64 和 ARM64。Windows 11 正式版通过 App Installer 自动检查更新。
- **系统后台视频动态通知**：基于 Windows App SDK 进程外 COM 后台任务，应用关闭后不常驻进程，支持检查间隔与省电模式暂停。
- **收藏和观看进度**：动态、稍后再看、收藏、历史和合集卡片可显示进度。收藏夹可从 B 站与公开归档找回失效视频的标题、封面、UP 主与简介。
- **评论、图片和联合投稿**：支持折叠评论分支、横向浏览评论图片、在窗口内打开图片灯箱，以及查看联合投稿的创作者与职能。

## 安装

支持 Windows 10（Build 19041 或更高）和 Windows 11。双架构交付 ZIP 包含 x64、ARM64 应用和对应的离线 Windows App Runtime，无需另行下载运行时。

1. 从 [BiliFluent Releases](https://github.com/Better-Native-APPs/BiliFluent/releases) 下载 `BiliFluent-<version>.zip` 并完整解压。
2. 双击解压目录中的 `安装 BiliFluent.cmd`。
3. 在 UAC 提示窗口中确认允许。脚本会自动将公钥证书导入 `LocalMachine\TrustedPeople`（不导入 `Root`）、部署离线依赖并安装应用。

### 自动更新

- **Windows 11**：正式版内嵌 `Update.appinstaller`，由系统在启动时和后台检查正式版更新。已信任发布者证书且已安装运行时时，也可直接打开正式版附件中的 `Update.appinstaller`。
- **Windows 10 或手动升级**：下载新版 ZIP 后重新运行安装脚本。预发布版从 Releases 手动下载。

### 手动安装（PowerShell）

在解压目录下打开 Windows PowerShell 执行：

```powershell
# 只读预检
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1

# 安装
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 -Install
```

更多安装选项见[安装指南](docs/install.md)。

## 从源码构建

在 Windows 上使用支持 .NET 11 的 Visual Studio 2026 或 Build Tools、Windows SDK 10.0.26100.0 x64 工具和 7-Zip。`.NET SDK` 以 [`global.json`](global.json) 为准（基线 `11.0.101`，允许同一功能带的较新补丁）。桌面解决方案为 [`src/BiliFluent.sln`](src/BiliFluent.sln)，内置库作为源码项目直接引用，无需子模块或本地 NuGet 包。

```powershell
git clone https://github.com/Better-Native-APPs/BiliFluent.git
cd BiliFluent
# 下载并核验 x64、ARM64 的 libmpv
.\scripts\ci\Provision-NativeAssets.ps1
# 构建并签名双架构 MSIXBundle，随后生成交付 ZIP
.\scripts\Build-Release.ps1 -CertificateThumbprint <证书指纹>
.\scripts\local-release\Make-Delivery.ps1 -CertificateThumbprint <证书指纹>
```

证书要求和构建产物见[构建指南](website/docs/guide/development.md)，原生依赖校验值见 [`scripts/native-assets.json`](scripts/native-assets.json)。

## CI 与自动发布

- **分支策略**：日常开发在 `dev` 分支，集中完成后开 PR 并在本地 fast-forward 合并至受保护的 `main` 分支。
- **预发布构建**：清单版本第四段大于 0 时，向 `main` 推送提交自动构建并发布已签名的预发布版（`v<version>-pre`）。
- **正式发布**：清单版本第四段为 0 时，推送 `main` 仅编译或复用未签名产物；推送匹配的 `v<version>` 标签时签名并发布正式 GitHub Release，附件包含交付 ZIP、公钥证书、`BiliFluent_<version>.msixbundle` 和 `Update.appinstaller`。
- **代码签名**：由仓库 Secrets（`SIGNING_PFX_BASE64`、`SIGNING_PFX_PASSWORD`、`SIGNING_CERT_THUMBPRINT`）提供。

## 更新日志

版本更新历史记录见 [CHANGELOG.md](CHANGELOG.md)。

## 参与贡献

分支管理、提交规范（Conventional Commits）与发版清单见 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 致谢

- 上游项目：Richasy 的「哔哩助理」([Richasy/Bili.Copilot](https://github.com/Richasy/Bili.Copilot))
- 核心组件与框架：[Windows App SDK](https://github.com/microsoft/windowsappsdk) / [WinUI 3](https://github.com/microsoft/microsoft-ui-xaml) · [CommunityToolkit](https://github.com/CommunityToolkit/Windows) · [WinUIEx](https://github.com/dotMorten/WinUIEx) · [FluentIcons](https://github.com/davidxuang/FluentIcons) · [DevWinUI](https://github.com/ghost1372/DevWinUI) · [mpv](https://mpv.io/) · [HanumanInstitute.LibMpv](https://github.com/mysteryx93/LibMpv-OpenGL) · [Danmaku.Legacy](src/Libs/Danmaku.Legacy/README.md) · [BilibiliSponsorBlock](https://github.com/BilibiliSponsorBlock/plugin)
