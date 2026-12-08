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
  <a href="#安装"><img src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-blue" alt="Platform" /></a>
  <a href="https://github.com/Better-Native-APPs/BiliFluent/stargazers"><img src="https://img.shields.io/github/stars/Better-Native-APPs/BiliFluent" alt="Stars" /></a>
</p>

<p align="center">
  专为 Windows 优化的哔哩哔哩第三方桌面客户端，采用 Fluent UI 与 WinUI 3 原生控件，流畅省电无广告。
</p>

<p align="center">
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

### 播放与渲染
- **统一内置 mpv 内核**：视频、番剧与直播共用内置 libmpv（`gpu-next`）播放器，关闭播放窗口即时释放解码与显存，支持 WMP 风格全屏（双击 / `F` / `F11` / `Esc`）与系统媒体控件（SMTC）进度拖动。
- **自适应清晰度与无感切换**：默认「自动」按账号权限、实测下载吞吐、显示器分辨率与设备解码能力选择清晰度与音质（Hi-Res / 杜比优先），普通清晰度与音质后台准备后无感衔接；播放中支持备用 CDN 节点静默故障切换与地址过期自动刷新。
- **省电弹幕与硬件自适应**：默认采用基于 libass 的 mpv 内嵌弹幕（保留 Win2D 备选），支持互动弹幕（投票、评分、关注、关联视频）、视频章节分段、多语言声轨与 AI 标签；`--profile` 默认「自动」（专用显存不足 1.5 GB 自动切换 `fast`），默认前向缓冲 64 MiB、后向缓冲 32 MiB，窗口最小化空闲时调度 Windows 效率模式。
- **直播 HDR 支持**：支持 PQ 与 HLG 的 HDR 直播流，画质菜单区分 HDR 与 SDR 档位，主播开播时个人主页提供「正在直播」入口。
- **内置空降助手（SponsorBlock）**：已切换至社区接续项目 `BilibiliSponsorBlock/plugin` 双 HTTPS 节点（`bsb.prts.cc`、`bsb.mugendaimewtype.com`），支持多节点故障切换、OTA 动态清单更新与自定义服务器地址，自动跳过的片段不计入有效缓冲。

### 账号、内容与系统集成
- **Fluent UI 原生体验**：采用 WinUI 3 原生控件、Mica 材质、DevWinUI Store 风格导航与统一全局返回交互，独立包标识可与官方客户端并存。
- **原生登录与凭据加密**：支持原生账号密码登录、短信验证码登录（235 地区旗帜与区号、应用内图形验证码、二次验证）、扫码登录及网页登录兜底；凭据经 Windows DPAPI 加密保存。
- **Windows 原生自动更新**：自 `2.2612.2.0` 起支持 MSIX App Installer 原生自动更新，Windows 11 安装后自动后台检查并差分升级，Windows 10 / 已信任证书用户也可通过 `Update.appinstaller` 启用同一通道。
- **系统后台视频动态通知**：基于 Windows App SDK 进程外 COM 后台任务，应用关闭后不常驻进程，支持检查间隔与省电模式暂停。
- **收藏夹失效视频还原**：结合 Windows 临时缓存、B 站接口与第三方归档（`biliplus`、`jijidown`）找回已失效收藏视频的标题、封面、UP 主与简介。
- **更完整的内容交互**：支持接管 `bilibili://` 协议链接、联合投稿多创作者横滑卡片条、评论投票与站内链接/短链解析、动态页「已看」进度标记以及首页网页/App 推荐流切换。

## 安装

支持 Windows 10（Build 19041 及以上）与 Windows 11（x64）。交付包已内置离线 `Microsoft.WindowsAppRuntime.2 (2.6.5)` 框架包，无需额外下载运行时。

1. 从 [BiliFluent Releases](https://github.com/Better-Native-APPs/BiliFluent/releases) 下载 `BiliFluent-<version>.zip` 并完整解压。
2. 双击解压目录中的 `安装 BiliFluent.cmd`。
3. 在 UAC 提示窗口中确认允许。脚本会自动将公钥证书导入 `LocalMachine\TrustedPeople`（不导入 `Root`）、部署离线依赖并安装应用。

### 自动更新（自 2.2612.2.0 起）

- **Windows 11**：安装正式版后，系统将依据内嵌的 `Update.appinstaller` 在启动时与后台静默检查、验签并完成差分更新，无需每次手动下载 ZIP。
- **Windows 10 / 外部清单安装**：已信任本机证书后，也可直接下载并双击 Release 附件中的 `Update.appinstaller` 启用同一原生自动更新通道。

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

需要 `global.json` 固定的 **.NET SDK 11.0.100**、**Visual Studio 2026（18.12 及以上）** 与 Windows 10/11 SDK 工具。所有内置库（`BiliKernel`、`BiliFluent.WinUIKernel`、`BiliFluent.Mpv`、`Danmaku.Legacy`）均已作为源码项目直接引用，无需额外构建子模块或本地 NuGet 包。

```powershell
git clone https://github.com/Better-Native-APPs/BiliFluent.git
cd BiliFluent
# 准备固定的 libmpv 原生依赖并编译 NativeAOT Visor（详见 scripts/README.md）
.\scripts\ci\Provision-NativeAssets.ps1
# 构建并签名 MSIX，随后生成交付 ZIP
.\scripts\Build-Release.ps1 -CertificateThumbprint <证书指纹>
.\scripts\local-release\Make-Delivery.ps1 -CertificateThumbprint <证书指纹>
```

详细环境配置与原生依赖校验值见[构建说明](scripts/README.md)。

## CI 与自动发布

- **分支策略**：日常开发在 `dev` 分支，集中完成后开 PR 并在本地 fast-forward 合并至受保护的 `main` 分支。
- **预发布构建**：清单版本第四段大于 0 时，向 `main` 推送提交自动构建并发布已签名的预发布版（`v<version>-pre`）。
- **正式发布**：清单版本第四段为 0 时，推送 `main` 仅编译或复用未签名产物；推送匹配的 `v<version>` 标签时签名并发布正式 GitHub Release（同步产出交付 ZIP、`.cer`、`BiliFluent_<version>_x64.msix` 与 `Update.appinstaller`）。
- **代码签名**：由仓库 Secrets（`SIGNING_PFX_BASE64`、`SIGNING_PFX_PASSWORD`、`SIGNING_CERT_THUMBPRINT`）提供。

## 更新日志

版本更新历史记录见 [CHANGELOG.md](CHANGELOG.md)。

## 参与贡献

分支管理、提交规范（Conventional Commits）与发版清单见 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 致谢

- 上游项目：Richasy 的「哔哩助理」([Richasy/Bili.Copilot](https://github.com/Richasy/Bili.Copilot))
- 核心组件与框架：[Windows App SDK](https://github.com/microsoft/windowsappsdk) / [WinUI 3](https://github.com/microsoft/microsoft-ui-xaml) · [CommunityToolkit](https://github.com/CommunityToolkit/Windows) · [WinUIEx](https://github.com/dotMorten/WinUIEx) · [FluentIcons](https://github.com/davidxuang/FluentIcons) · [DevWinUI](https://github.com/ghost1372/DevWinUI) · [mpv](https://mpv.io/) · [HanumanInstitute.LibMpv](https://github.com/mysteryx93/LibMpv-OpenGL) · [Danmaku.Legacy](src/Libs/Danmaku.Legacy/README.md) · [BilibiliSponsorBlock](https://github.com/BilibiliSponsorBlock/plugin)
