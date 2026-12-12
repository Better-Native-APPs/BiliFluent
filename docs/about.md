# 关于 BiliFluent

BiliFluent 是由 [Better Native APPs](https://github.com/Better-Native-APPs) 维护的第三方哔哩哔哩 Windows 桌面客户端。采用 Fluent UI 与 WinUI 3 原生控件，无广告，专注于低资源消耗与流畅播放。

## 特性亮点

- **Fluent UI 原生界面**：采用 WinUI 3 与 CommunityToolkit 标准控件、Mica 材质与 DevWinUI Store 风格导航，支持高 DPI 缩放、深浅色主题、全局一致返回交互与触控手势。
- **统一内置 mpv 播放器**：视频、番剧与直播共用内置 libmpv（`gpu-next`）内核，关闭窗口即时释放解码与显存；支持清晰度/音质「自动」自适应与无感切换、后台自动换 CDN 节点、直播 HDR、互动弹幕、视频章节与 SMTC 进度控制。
- **四种弹幕模式与硬件自适应**：默认「自动」，在 Composition 与 Win2D 间选择，MPV 可手动启用。播放渲染预设按专用显存自动适配，窗口最小化且无播放任务时采用 Windows 效率模式（EcoQoS）。
- **原生互动视频**：在播放画面上选择分支、查看剧情变量，或通过顶栏剧情树返回先前节点。
- **原生登录与安全存储**：支持原生账号密码、短信验证码、扫码与网页兜底登录，凭据采用 Windows DPAPI 加密保存。
- **Windows 集成**：双架构安装包支持 x64 和 ARM64，Windows 11 正式版支持 App Installer 自动更新。可使用系统后台视频动态通知和 `bilibili://` 协议链接接管。
- **实用内容增强**：内置社区多节点空降助手（`BilibiliSponsorBlock/plugin`）、收藏夹失效视频信息还原、联合投稿多创作者卡片条与评论投票/站内短链解析。

## 来源与许可

项目基于 Richasy 开源的「哔哩助理」([Bili Copilot](https://github.com/Richasy/Bili.Copilot)) 二次开发，遵循 [GPL-3.0 许可证](https://github.com/Better-Native-APPs/BiliFluent/blob/main/LICENSE)。保留上游及开源依赖组件的原作者署名与许可协议。

- [BiliFluent 源代码](https://github.com/Better-Native-APPs/BiliFluent)
- 内置库目录：[BiliKernel](https://github.com/Better-Native-APPs/BiliFluent/tree/main/src/Libs/BiliKernel) · [BiliFluent.WinUIKernel](https://github.com/Better-Native-APPs/BiliFluent/tree/main/src/Libs/BiliFluent.WinUIKernel) · [BiliFluent.Mpv](https://github.com/Better-Native-APPs/BiliFluent/tree/main/src/Libs/BiliFluent.Mpv) · [Danmaku.Legacy](https://github.com/Better-Native-APPs/BiliFluent/tree/main/src/Libs/Danmaku.Legacy)
- [安装指南](./install.md) · [源码构建说明](https://better-native-apps.github.io/BiliFluent/guide/development)
